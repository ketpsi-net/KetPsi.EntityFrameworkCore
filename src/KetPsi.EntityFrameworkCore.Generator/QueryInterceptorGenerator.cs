using System.Collections.Immutable;
using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Discovery;
using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace KetPsi.EntityFrameworkCore.Generator;

/// <summary>
/// Intercepts every query operator called on an entity query, so the query runs through KetPsi.EntityFrameworkCore
/// instead of EF Core's runtime pipeline. Anything it cannot translate is a build error, or with the opt-in EF Core
/// fallback, a query EF Core runs as a whole.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class QueryInterceptorGenerator : IIncrementalGenerator
{
    /// <summary>The namespace of the generated interceptors, which must be listed in <c>InterceptorsNamespaces</c>.</summary>
    public const string GeneratedNamespace = "KetPsi.EntityFrameworkCore.Generated";

    internal const string InterceptorsNamespacesProperty = "build_property.InterceptorsNamespaces";
    internal const string InterceptorsPreviewNamespacesProperty = "build_property.InterceptorsPreviewNamespaces";
    internal const string KetPsiInterceptorsNamespacesProperty = "build_property.KetPsiInterceptorsNamespaces";

    // Set by the package's targets with the namespaces separated by ',', as the analyzer config drops everything from a ';'.
    private const string NamespaceListPrefix = "list:";

    private const string RuntimeReaderRegistry = "KetPsi.EntityFrameworkCore.Infrastructure.EntityReaders";
    private const string SqlServerDialectType = "KetPsi.EntityFrameworkCore.SqlServer.SqlServerDialect";

    private static readonly char[] NamespaceSeparators = [';', ','];

    private const string ConvertedTypesHintName = "KetPsi.ConvertedTypes.g.cs";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var symbolEntities = context.CompilationProvider.Select(static (compilation, ct) => EntityDiscovery.FromSymbols(compilation, ct));
        var modelCallEntities = context.SyntaxProvider
            .CreateSyntaxProvider(EntityDiscovery.IsModelCall, EntityDiscovery.GetModelCallEntity)
            .Where(static name => name is not null)
            .Collect();
        var entityModel = symbolEntities
            .Combine(modelCallEntities)
            .Select(static (pair, _) => EntityDiscovery.Merge(pair.Left, pair.Right))
            .Combine(context.CompilationProvider)
            .Select(static (pair, ct) => EntityDiscovery.Model(pair.Right, pair.Left, ct));
        var entities = entityModel.Select(static (model, _) => model.Names);
        var derivedEntities = entityModel.Select(static (model, _) => model.Derived);
        var joinEntities = context.SyntaxProvider
            .CreateSyntaxProvider(EntityDiscovery.IsUsingEntityCall, EntityDiscovery.GetJoinEntity)
            .Where(static shape => shape is not null)
            .Collect()
            .Select(static (shapes, _) => shapes.Select(static s => s!).ToEquatableArray());

        var invocationSites = context.SyntaxProvider
            .CreateSyntaxProvider(CallSiteAnalyzer.IsCandidate, CallSiteAnalyzer.Analyze)
            .Where(static site => site is not null)
            .Collect();
        var querySyntaxSites = context.SyntaxProvider
            .CreateSyntaxProvider(CallSiteAnalyzer.IsQueryExpression, CallSiteAnalyzer.AnalyzeQueryExpression)
            .Where(static site => site is not null)
            .Collect();
        var callSites = invocationSites
            .Combine(querySyntaxSites)
            .Select(static (pair, _) => pair.Left.AddRange(pair.Right));
        var fallback = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) => EfCoreFallback.ReadOptions(options.GlobalOptions));
        var entitySites = callSites
            .Combine(entities)
            .Select(static (pair, _) => ForEntities(pair.Left, pair.Right))
            .Combine(fallback)
            .Select(static (pair, _) => EfCoreFallback.Apply(pair.Left, pair.Right));

        var interceptorsEnabled = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) => InterceptorsEnabled(options.GlobalOptions));

        var references = context.CompilationProvider.Select(static (compilation, _) => GetReferences(compilation));

        var configurations = context.SyntaxProvider
            .CreateSyntaxProvider(ModelConfigurationAnalyzer.IsCandidate, ModelConfigurationAnalyzer.Analyze)
            .Where(static configuration => configuration is not null)
            .Collect()
            .Select(static (items, _) => items.Select(static c => c!).ToEquatableArray());
        context.RegisterSourceOutput(configurations.Combine(references), static (spc, pair) => EmitQueryFilters(spc, pair.Left, pair.Right));

        context.RegisterSourceOutput(
            entitySites.Combine(interceptorsEnabled).Combine(fallback),
            static (spc, pair) => Report(spc, pair.Left.Left, pair.Left.Right, pair.Right));
        context.RegisterSourceOutput(
            entitySites.Combine(entityModel).Combine(joinEntities).Combine(references),
            static (spc, pair) => EmitReaders(spc, pair.Left.Left.Left, pair.Left.Left.Right, pair.Left.Right, pair.Right));
        context.RegisterSourceOutput(
            entitySites.Combine(interceptorsEnabled).Combine(references).Combine(fallback),
            static (spc, pair) => EmitInterceptors(spc, pair.Left.Left.Left, pair.Left.Left.Right, pair.Left.Right, pair.Right));
    }

    /// <summary>The sites that get an interceptor, in source order so the output is stable.</summary>
    internal static IReadOnlyList<CallSite> InterceptedSites(EquatableArray<CallSite> sites)
        => sites
            .Where(InterceptorEmitter.CanIntercept)
            .OrderBy(static s => s.Location.FilePath, StringComparer.Ordinal)
            .ThenBy(static s => s.Location.Span.Start)
            .ToList();

    private static void EmitQueryFilters(
        SourceProductionContext context, EquatableArray<ModelConfiguration> configurations, GenerationReferences references)
    {
        foreach (var configuration in configurations)
        {
            if (configuration.Diagnostic is { } diagnostic)
            {
                context.ReportDiagnostic(diagnostic.ToDiagnostic());
            }
        }

        var filters = configurations.Where(static c => c.Filter is not null).Select(static c => c.Filter!).ToList();
        if (references.HasRuntime && filters.Count > 0)
        {
            context.AddSource(QueryFilterEmitter.HintName, QueryFilterEmitter.Emit(filters));
        }

        // The classes this assembly's converters store, for the projects that query its model.
        var converted = configurations
            .Select(static c => c.ConvertedType)
            .Where(static t => t is not null)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static t => t, StringComparer.Ordinal)
            .ToList();
        if (references.HasRuntime && converted.Count > 0)
        {
            context.AddSource(
                ConvertedTypesHintName,
                "// <auto-generated/>\n"
                    + string.Concat(converted.Select(static t => "[assembly: global::" + ConvertedTypes.AttributeName + "(typeof("
                        + (t!.IndexOf('|') is var bar and >= 0 ? t.Substring(0, bar) + "), Property = \"" + t.Substring(bar + 1) + "\")]\n" : t + "))]\n"))));
        }
    }

    // Without interceptors enabled the compiler would reject the generated code, and KP0002 already explains why.
    private static void EmitInterceptors(
        SourceProductionContext context, EquatableArray<CallSite> sites, bool interceptorsEnabled, GenerationReferences references, FallbackOptions fallback)
    {
        var intercepted = InterceptedSites(sites);
        if (!interceptorsEnabled || !references.HasRuntime || intercepted.Count == 0)
        {
            return;
        }

        context.AddSource(InterceptorEmitter.HintName, InterceptorEmitter.Emit(intercepted, fallback.Enabled));
    }

    /// <summary>
    /// The entities that get a reader: element types of supported operators, included entities and projected
    /// entities, and the entities derived from any of them, once each.
    /// </summary>
    internal static IReadOnlyList<EntityShape> ReadableEntities(EquatableArray<CallSite> sites, EquatableArray<DerivedEntity> derived = default)
        => Distinct(WithDerived(
            sites
                .Where(static s => s.Operator is not null)
                .SelectMany(static s => new[] { s.Entity, s.Include?.Target }
                    .Concat(s.Include?.Between ?? [])
                    .Concat(s.Projection?.Entities ?? [])
                    .Concat(s.Group?.GroupBy?.Entities ?? [])),
            derived))
            .ToList();

    /// <summary>
    /// The entities whose navigations get accessors: both sides of every include, and every projected entity. The
    /// model decides at runtime which navigations connect the entities a query reads, so every navigation of these
    /// entities can be set.
    /// </summary>
    internal static IReadOnlyList<EntityShape> NavigationEntities(EquatableArray<CallSite> sites, EquatableArray<DerivedEntity> derived = default)
        => Distinct(WithDerived(
            sites
                .Where(static s => s.Operator is not null)
                .SelectMany(static s => (s.Include is { } include ? new[] { include.Source, include.Target }.Concat(include.Between) : [])
                    .Concat(s.Projection?.Entities ?? [])
                    .Concat(s.Group?.GroupBy?.Entities ?? [])),
            derived))
            .Where(static e => e.Navigations.Count > 0)
            .ToList();

    private static bool HasDerived(EntityShape entity, EquatableArray<DerivedEntity> derived)
        => derived.Any(d => d.BaseTypeNames.Contains(entity.TypeName, StringComparer.Ordinal));

    // Each entity, followed by the entities derived from it: a query of a base type reads rows as their own types.
    private static IEnumerable<EntityShape?> WithDerived(IEnumerable<EntityShape?> entities, EquatableArray<DerivedEntity> derived)
    {
        foreach (var entity in entities)
        {
            yield return entity;
            if (entity is null)
            {
                continue;
            }

            foreach (var type in derived)
            {
                if (type.BaseTypeNames.Contains(entity.TypeName, StringComparer.Ordinal))
                {
                    yield return type.Shape;
                }
            }
        }
    }

    private static IEnumerable<EntityShape> Distinct(IEnumerable<EntityShape?> entities)
        => entities
            .Where(static e => e is not null)
            .GroupBy(static e => e!.TypeName, StringComparer.Ordinal)
            .Select(static g => g.First()!)
            .OrderBy(static e => e.TypeName, StringComparer.Ordinal);

    internal static GenerationReferences GetReferences(Compilation compilation)
        => new(
            HasRuntime: compilation.GetTypeByMetadataName(RuntimeReaderRegistry) is not null,
            HasSqlServer: compilation.GetTypeByMetadataName(SqlServerDialectType) is not null);

    private static void EmitReaders(
        SourceProductionContext context,
        EquatableArray<CallSite> sites,
        EntityModel model,
        EquatableArray<EntityShape> joins,
        GenerationReferences references)
    {
        var derived = model.Derived;
        var entities = ReadableEntities(sites, derived);

        // An abstract base with derived entities is read as them, which report their own problems; an inferred derived
        // class may not be mapped, so it reports nothing and is read only when it can be.
        var inferred = new HashSet<string>(derived.Where(static d => d.Inferred).Select(static d => d.Shape.TypeName), StringComparer.Ordinal);
        foreach (var diagnostic in entities
            .Where(e => !(e.IsAbstract && HasDerived(e, derived)) && !inferred.Contains(e.TypeName))
            .SelectMany(static e => e.Diagnostics))
        {
            context.ReportDiagnostic(diagnostic.ToDiagnostic());
        }

        // Many-to-many join entities are read when tracking queries track their rows; one that can't be read stays silent.
        // So are the elements of owned collections, which load with their owner.
        var names = new HashSet<string>(model.Names, StringComparer.Ordinal);
        var owned = entities.SelectMany(static e => e.OwnedCollections).Where(o => o.CanRead && !names.Contains(o.TypeName)).ToList();
        var readable = entities.Where(static e => e.CanRead)
            .Concat(joins.Where(static j => j.CanRead))
            .Concat(owned)
            .GroupBy(static e => e.TypeName, StringComparer.Ordinal)
            .Select(static g => g.First())
            .OrderBy(static e => e.TypeName, StringComparer.Ordinal)
            .ToList();
        if (!references.HasRuntime || readable.Count == 0)
        {
            return;
        }

        // An owner sets its owned collection or its owned object in a table of its own, and an owned element its owner
        // back, through accessors.
        var navigationEntities = NavigationEntities(sites, derived)
            .Concat(entities.Where(e => e.Navigations.Any(n => !names.Contains(n.ElementTypeName ?? n.TypeName))))
            .Concat(owned.Where(static o => o.Navigations.Count > 0))
            .GroupBy(static e => e.TypeName, StringComparer.Ordinal)
            .Select(static g => g.First())
            .OrderBy(static e => e.TypeName, StringComparer.Ordinal)
            .ToList();
        var abstractEntities = entities.Where(e => e.IsAbstract && HasDerived(e, derived)).ToList();
        context.AddSource(ReaderEmitter.HintName, ReaderEmitter.Emit(readable, references.HasSqlServer, navigationEntities, model.Names, abstractEntities));
    }

    /// <summary>
    /// Keeps the calls on entity queries and on projections of them, plus internal errors, which are reported whatever
    /// the query is.
    /// </summary>
    internal static EquatableArray<CallSite> ForEntities(ImmutableArray<CallSite?> sites, EquatableArray<string> entities)
    {
        var entitySet = new HashSet<string>(entities, StringComparer.Ordinal);
        return sites
            .Where(site => site is not null
                && (site.ElementType == CallSiteAnalyzer.UnknownElementType
                    || site.ProjectedFrom == CallSiteAnalyzer.SqlQueryRoot
                    || entitySet.Contains(site.ProjectedFrom ?? site.ElementType)))
            .Select(site => site!.Include is { IsStringPath: true } include
                ? site with { Include = include with { Between = include.Between.Where(e => entitySet.Contains(e.TypeName)).ToEquatableArray() } }
                : site!)
            .ToEquatableArray();
    }

    // The package's targets pass the final namespace lists in KetPsiInterceptorsNamespaces; the MSBuild properties
    // themselves are checked too, for projects that set them without the package.
    internal static bool InterceptorsEnabled(AnalyzerConfigOptions options)
        => ListsGeneratedNamespace(options, KetPsiInterceptorsNamespacesProperty)
            || ListsGeneratedNamespace(options, InterceptorsNamespacesProperty)
            || ListsGeneratedNamespace(options, InterceptorsPreviewNamespacesProperty);

    private static bool ListsGeneratedNamespace(AnalyzerConfigOptions options, string property)
    {
        if (!options.TryGetValue(property, out var value))
        {
            return false;
        }

        if (value.StartsWith(NamespaceListPrefix, StringComparison.Ordinal))
        {
            value = value.Substring(NamespaceListPrefix.Length);
        }

        return value.Split(NamespaceSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Any(static n => string.Equals(n.Trim(), GeneratedNamespace, StringComparison.Ordinal));
    }

    private static void Report(SourceProductionContext context, EquatableArray<CallSite> sites, bool interceptorsEnabled, FallbackOptions fallback)
    {
        if (fallback.IgnoredForAot)
        {
            context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.FallbackIgnoredForAot, Location.None));
        }

        foreach (var site in sites)
        {
            if (site.Diagnostic is { } diagnostic)
            {
                context.ReportDiagnostic(diagnostic.ToDiagnostic());
            }
        }

        if (!interceptorsEnabled && sites.Any(static s => s.Operator is not null))
        {
            context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.InterceptorsNotEnabled, Location.None, GeneratedNamespace));
        }
    }
}
