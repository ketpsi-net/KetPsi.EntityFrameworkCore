using System.Collections.Immutable;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Finds the entity types: the types a query operator must be intercepted for. Entity types are recognized by
/// how EF Core models are written, so the set is the same whether the model lives in this project or a reference.
/// </summary>
internal static class EntityDiscovery
{
    private const string EntityMethod = "Entity";
    private const string SetMethod = "Set";
    private const string HasValueMethod = "HasValue";
    private const string GlobalPrefix = "global::";
    private const string DiscriminatorBuilder = "Microsoft.EntityFrameworkCore.Metadata.Builders.DiscriminatorBuilder";

    // Derived entities of referenced assemblies have no source location; their diagnostics are reported without one.
    private static readonly LocationInfo NoLocation = new("", default, default);

    /// <summary>
    /// Entity types declared through types: <c>DbSet&lt;T&gt;</c> properties of DbContext types and
    /// <c>IEntityTypeConfiguration&lt;T&gt;</c> implementations, in this compilation and in referenced assemblies
    /// that use EF Core.
    /// </summary>
    public static EquatableArray<string> FromSymbols(Compilation compilation, CancellationToken cancellationToken)
    {
        var dbContext = compilation.GetTypeByMetadataName(KnownTypes.DbContext);
        var dbSet = compilation.GetTypeByMetadataName(KnownTypes.DbSet);
        var configuration = compilation.GetTypeByMetadataName(KnownTypes.EntityTypeConfiguration);
        if (dbContext is null || dbSet is null)
        {
            return EquatableArray<string>.Empty;
        }

        var names = new SortedSet<string>(StringComparer.Ordinal);
        var walker = new Walker(dbContext, dbSet, configuration, names, cancellationToken);

        walker.Visit(compilation.Assembly.GlobalNamespace);
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (UsesEntityFrameworkCore(assembly))
            {
                walker.Visit(assembly.GlobalNamespace);
            }
        }

        return names.ToEquatableArray();
    }

    /// <summary>
    /// Whether <paramref name="node"/> may be <c>modelBuilder.Entity&lt;T&gt;()</c>, <c>Set&lt;T&gt;()</c> or a
    /// discriminator's <c>HasValue&lt;T&gt;(value)</c>.
    /// </summary>
    public static bool IsModelCall(SyntaxNode node, CancellationToken cancellationToken)
        => node is InvocationExpressionSyntax invocation && GetGenericName(invocation) is
        {
            Identifier.ValueText: EntityMethod or SetMethod or HasValueMethod,
            TypeArgumentList.Arguments.Count: 1,
        };

    /// <summary>
    /// The entity type of a <c>ModelBuilder.Entity&lt;T&gt;</c>, <c>DbContext.Set&lt;T&gt;</c> or
    /// <c>DiscriminatorBuilder.HasValue&lt;T&gt;</c> call, or <see langword="null"/>.
    /// </summary>
    public static string? GetModelCallEntity(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        if (context.SemanticModel.GetSymbolInfo(context.Node, cancellationToken).Symbol is not IMethodSymbol method
            || method.TypeArguments.Length != 1
            || method.TypeArguments[0] is not INamedTypeSymbol entityType)
        {
            return null;
        }

        var owner = method.ContainingType.OriginalDefinition.ToDisplayString();
        var isModelCall = (method.Name == EntityMethod && owner == KnownTypes.ModelBuilder)
            || (method.Name == SetMethod && owner == KnownTypes.DbContext)
            || (method.Name == HasValueMethod && owner.StartsWith(DiscriminatorBuilder, StringComparison.Ordinal));
        return isModelCall ? TypeName(entityType) : null;
    }

    /// <summary>Whether <paramref name="node"/> may be a many-to-many's <c>UsingEntity&lt;TJoin&gt;(...)</c>.</summary>
    public static bool IsUsingEntityCall(SyntaxNode node, CancellationToken cancellationToken)
        => node is InvocationExpressionSyntax invocation && GetGenericName(invocation) is
        {
            Identifier.ValueText: "UsingEntity",
            TypeArgumentList.Arguments.Count: 1,
        };

    /// <summary>
    /// The join entity class of a many-to-many's <c>UsingEntity&lt;TJoin&gt;</c>, with the shape it is read with: tracking
    /// queries that include the many-to-many navigation track its rows, so it needs a reader even though no query reads
    /// it; <see langword="null"/> for any other call.
    /// </summary>
    public static EntityShape? GetJoinEntity(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        if (context.SemanticModel.GetSymbolInfo(context.Node, cancellationToken).Symbol is not IMethodSymbol { Name: "UsingEntity", TypeArguments.Length: 1 } method
            || method.TypeArguments[0] is not INamedTypeSymbol { TypeKind: TypeKind.Class } join
            || !method.ContainingType.ToDisplayString().StartsWith("Microsoft.EntityFrameworkCore.Metadata.Builders.", StringComparison.Ordinal))
        {
            return null;
        }

        using var converted = ConvertedTypes.Enter(context.SemanticModel.Compilation);
        return EntityShapeBuilder.Build(join, context.SemanticModel.Compilation, LocationInfo.From(context.Node.GetLocation()));
    }

    /// <summary>Combines the entity types found from symbols and from model calls, sorted and without duplicates.</summary>
    public static EquatableArray<string> Merge(EquatableArray<string> fromSymbols, ImmutableArray<string?> fromModelCalls)
    {
        var names = new SortedSet<string>(fromSymbols, StringComparer.Ordinal);
        foreach (var name in fromModelCalls)
        {
            if (name is not null)
            {
                names.Add(name);
            }
        }

        return names.ToEquatableArray();
    }

    /// <summary>
    /// The entities with those that derive from other entities, as a table-per-hierarchy mapping's types do, and the
    /// shape each derived one is read with. A class derived from an entity is one too when a model the generator can't
    /// see, such as one in a referenced project, may map it: it is inferred.
    /// </summary>
    public static EntityModel Model(Compilation compilation, EquatableArray<string> entities, CancellationToken cancellationToken)
    {
        using var converted = ConvertedTypes.Enter(compilation);
        var named = new HashSet<string>(entities, StringComparer.Ordinal);
        var classes = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        CollectDerivedClasses(compilation.Assembly.GlobalNamespace, classes, cancellationToken);
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (UsesEntityFrameworkCore(assembly))
            {
                CollectDerivedClasses(assembly.GlobalNamespace, classes, cancellationToken);
            }
        }

        foreach (var name in entities)
        {
            if (!classes.ContainsKey(name) && Resolve(compilation, name) is { BaseType: { SpecialType: not SpecialType.System_Object } } type)
            {
                classes.Add(name, type);
            }
        }

        // The classes with an entity among their bases are entities of its hierarchy.
        var hierarchy = new HashSet<string>(
            classes.Where(c => Bases(c.Value).Any(named.Contains)).Select(static c => c.Key),
            StringComparer.Ordinal);
        var derived = new List<DerivedEntity>();
        foreach (var name in hierarchy.OrderBy(static n => n, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var type = classes[name];
            var bases = Bases(type).Where(b => named.Contains(b) || hierarchy.Contains(b)).ToEquatableArray();
            derived.Add(new DerivedEntity(bases, EntityShapeBuilder.Build(type, compilation, NoLocation), Inferred: !named.Contains(name)));
        }

        named.UnionWith(hierarchy);
        return new EntityModel(named.OrderBy(static n => n, StringComparer.Ordinal).ToEquatableArray(), derived.ToEquatableArray());
    }

    /// <summary>
    /// The non-generic classes with a base class other than <see langword="object"/>, of the compilation and of the
    /// referenced assemblies that use EF Core: the classes that can derive from an entity.
    /// </summary>
    public static IReadOnlyCollection<INamedTypeSymbol> DerivedClasses(Compilation compilation, CancellationToken cancellationToken)
    {
        var classes = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        CollectDerivedClasses(compilation.Assembly.GlobalNamespace, classes, cancellationToken);
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (UsesEntityFrameworkCore(assembly))
            {
                CollectDerivedClasses(assembly.GlobalNamespace, classes, cancellationToken);
            }
        }

        return classes.Values;
    }

    // The names of a type's base classes, nearest first, object excluded.
    private static IEnumerable<string> Bases(INamedTypeSymbol type)
    {
        for (var baseType = type.BaseType; baseType is not null && baseType.SpecialType != SpecialType.System_Object; baseType = baseType.BaseType)
        {
            yield return TypeName(baseType);
        }
    }

    // Non-generic classes with a base class other than object, nested ones included.
    private static void CollectDerivedClasses(INamespaceOrTypeSymbol container, Dictionary<string, INamedTypeSymbol> classes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (container is INamespaceSymbol @namespace)
        {
            foreach (var member in @namespace.GetNamespaceMembers())
            {
                CollectDerivedClasses(member, classes, cancellationToken);
            }
        }

        foreach (var type in container.GetTypeMembers())
        {
            if (type is { TypeKind: TypeKind.Class, IsStatic: false, IsGenericType: false, BaseType: { SpecialType: not SpecialType.System_Object } })
            {
                classes[TypeName(type)] = type;
            }

            CollectDerivedClasses(type, classes, cancellationToken);
        }
    }

    // The type with a fully qualified name; nested types' names separate them with '+' in metadata. Generic entities
    // are not resolved, and cannot be part of a hierarchy here.
    private static INamedTypeSymbol? Resolve(Compilation compilation, string name)
    {
        if (!name.StartsWith(GlobalPrefix, StringComparison.Ordinal) || name.IndexOf('<') >= 0)
        {
            return null;
        }

        var metadataName = name.Substring(GlobalPrefix.Length);
        while (true)
        {
            if (compilation.GetTypeByMetadataName(metadataName) is { } type && TypeName(type) == name)
            {
                return type;
            }

            var dot = metadataName.LastIndexOf('.');
            if (dot < 0)
            {
                return null;
            }

            metadataName = metadataName.Substring(0, dot) + "+" + metadataName.Substring(dot + 1);
        }
    }

    /// <summary>The name entity types are compared by.</summary>
    public static string TypeName(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static GenericNameSyntax? GetGenericName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax { Name: GenericNameSyntax name } => name,
        GenericNameSyntax name => name,
        _ => null,
    };

    // EF Core's own assemblies and KetPsi's declare no application entities.
    private static bool UsesEntityFrameworkCore(IAssemblySymbol assembly)
        => !assembly.Name.StartsWith(KnownTypes.EntityFrameworkCoreAssembly, StringComparison.Ordinal)
            && !KnownTypes.KetPsiAssemblies.Contains(assembly.Name)
            && assembly.Modules.Any(static m => m.ReferencedAssemblies.Any(static r => r.Name == KnownTypes.EntityFrameworkCoreAssembly));

    private sealed class Walker(
        INamedTypeSymbol dbContext,
        INamedTypeSymbol dbSet,
        INamedTypeSymbol? configuration,
        SortedSet<string> names,
        CancellationToken cancellationToken)
    {
        public void Visit(INamespaceSymbol @namespace)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var member in @namespace.GetNamespaceMembers())
            {
                Visit(member);
            }

            foreach (var type in @namespace.GetTypeMembers())
            {
                Visit(type);
            }
        }

        private void Visit(INamedTypeSymbol type)
        {
            if (DerivesFrom(type, dbContext))
            {
                AddDbSetProperties(type);
            }

            if (configuration is not null)
            {
                foreach (var implemented in type.AllInterfaces)
                {
                    if (SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, configuration)
                        && implemented.TypeArguments[0] is INamedTypeSymbol entity)
                    {
                        names.Add(TypeName(entity));
                    }
                }
            }

            foreach (var nested in type.GetTypeMembers())
            {
                Visit(nested);
            }
        }

        private void AddDbSetProperties(INamedTypeSymbol contextType)
        {
            for (var type = contextType; type is not null && !SymbolEqualityComparer.Default.Equals(type, dbContext); type = type.BaseType)
            {
                foreach (var member in type.GetMembers())
                {
                    if (member is IPropertySymbol { Type: INamedTypeSymbol { IsGenericType: true } propertyType }
                        && SymbolEqualityComparer.Default.Equals(propertyType.OriginalDefinition, dbSet)
                        && propertyType.TypeArguments[0] is INamedTypeSymbol entity)
                    {
                        names.Add(TypeName(entity));
                    }
                }
            }
        }

        private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
        {
            for (var current = type.BaseType; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current, baseType))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
