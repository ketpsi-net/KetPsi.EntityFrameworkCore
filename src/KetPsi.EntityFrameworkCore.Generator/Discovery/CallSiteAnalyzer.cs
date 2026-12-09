using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Classifies calls to query operators: each call becomes a supported operator or a diagnostic. Whether the
/// query is an entity query is decided later, once the entity types are known.
/// </summary>
internal static partial class CallSiteAnalyzer
{
    /// <summary>The element type used for internal errors, which are reported whatever the query is.</summary>
    public const string UnknownElementType = "?";

    private const string WhereIfMethod = "WhereIf";
    private const string ReasonIndexedPredicate = "predicates that take the element index are not supported";
    private const string ReasonIndexedSelector = "selectors that take the element index are not supported";
    private const string ReasonComparer = "custom comparers are not supported";
    private const string ReasonRangeCount = "only an int count is supported";
    private const string ReasonDefaultValue = "overloads with a default value are not supported";
    private const string ReasonSetOperationSource =
        "the other sequence must be a query of the context, such as db.Blogs.Where(...), or after a Select of one value a collection of values in memory, and without a comparer, as EF Core translates it";
    private const string ReasonAfterSelect =
        "only Skip, Take, Distinct, aggregates and terminals can follow Select, and Where, orderings, Select, Join and predicates only when they read its entity and column members before any paging; filter and order the entities before it";
    private const string ReasonDistinctComputed =
        "Distinct compares the projected values in SQL, so the projection cannot compute values in C#";
    private const string ReasonDistinctCollections =
        "Distinct cannot follow a projection that selects a collection, as in EF Core";
    private const string ReasonContainsProjection =
        "Contains works on a projection of one value, such as Select(x => x.Id).Contains(id)";
    private const string ReasonAggregateProjection =
        "an aggregate works on a projection of one property, such as Select(x => x.Price).Sum()";
    private const string ReasonAggregateSelector =
        "an aggregate's selector must read one property, such as x => x.Price, or one through reference navigations";
    private const string ReasonSelectorAfterSelect = "select the aggregated property instead, such as Select(x => x.Price).Sum()";
    private const string ReasonAfterGroupPaging = "filter and order the groups before Skip, Take and Distinct";
    private const string ReasonWriteAfterSelect =
        "it writes the entities a projection selects, such as Select(p => new { p, p.Blog }) or Select(p => p.Blog), not groups or computed values";
    private const string ReasonWriteAfterPaging = "page the entity query before Select, as Skip, Take and Distinct after it are not supported here";
    private const string ReasonDeleteAfterSelect = "it deletes the entity a projection selects, such as Select(p => p.Blog), as in EF Core";
    private const string ReasonOnGroups =
        "only Where, OrderBy, ThenBy, Select, Count, LongCount, Any, ToList and ToArray can follow GroupBy; select the key " +
        "and aggregates with Select, then page them or take the first";
    private const string ReasonGroupsAfterFilter =
        "groups filtered or ordered by the database are only read through a Select of their key and aggregates";
    private const string GroupingType = "System.Linq.IGrouping<TKey, TElement>";

    // Names of every method the classification below handles; anything else is not looked at.
    private static readonly HashSet<string> OperatorNames = new(StringComparer.Ordinal)
    {
        // System.Linq.Queryable
        "Aggregate", "AggregateBy", "All", "Any", "Append", "AsQueryable", "Average", "Cast", "Chunk", "Concat", "Contains",
        "Count", "CountBy", "DefaultIfEmpty", "Distinct", "DistinctBy", "ElementAt", "ElementAtOrDefault", "Except", "ExceptBy",
        "First", "FirstOrDefault", "GroupBy", "GroupJoin", "Index", "Intersect", "IntersectBy", "Join", "Last", "LastOrDefault",
        "LeftJoin", "LongCount", "Max", "MaxBy", "Min", "MinBy", "OfType", "Order", "OrderBy", "OrderByDescending",
        "OrderDescending", "Prepend", "Reverse", "RightJoin", "Select", "SelectMany", "SequenceEqual", "Single",
        "SingleOrDefault", "Skip", "SkipLast", "SkipWhile", "Sum", "Take", "TakeLast", "TakeWhile", "ThenBy",
        "ThenByDescending", "Union", "UnionBy", "Where", "Zip",

        // EF Core and providers
        "AllAsync", "AnyAsync", "AsAsyncEnumerable", "AsNoTracking", "AsNoTrackingWithIdentityResolution", "AsSingleQuery",
        "AsSplitQuery", "AsTracking", "AverageAsync", "ContainsAsync", "CountAsync", "ElementAtAsync", "ElementAtOrDefaultAsync",
"ExecuteDelete", "ExecuteDeleteAsync", "ExecuteUpdate", "ExecuteUpdateAsync", "Find", "FindAsync", "FirstAsync", "SetProperty",
        "FirstOrDefaultAsync", "ForEachAsync", "FromSql", "FromSqlInterpolated", "FromSqlRaw", "IgnoreAutoIncludes",
        "IgnoreQueryFilters", "Include", "LastAsync", "LastOrDefaultAsync", "Load", "LoadAsync", "LongCountAsync", "MaxAsync",
        "MinAsync", "SingleAsync", "SingleOrDefaultAsync", "SqlQuery", "SqlQueryRaw", "SumAsync", "TagWith", "TagWithCallSite", "TemporalAll",
        "TemporalAsOf", "TemporalBetween", "TemporalContainedIn", "TemporalFromTo", "ThenInclude", "ToArrayAsync",
        "ToDictionaryAsync", "ToHashSetAsync", "ToListAsync", "ToQueryString",

        // System.Linq.Enumerable on a query
        "AsEnumerable", "ToArray", "ToDictionary", "ToHashSet", "ToList", "ToLookup",

        // KetPsi
        WhereIfMethod,
    };

    private static readonly SymbolDisplayFormat SignatureFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private enum Family
    {
        None,
        Queryable,
        EntityFramework,
        Relational,
        Database,
        SqlServer,
        KetPsi,
        Enumerable,
        DbSet,
    }

    public static bool IsCandidate(SyntaxNode node, CancellationToken cancellationToken)
        => node is InvocationExpressionSyntax invocation
            && (invocation.Expression is MemberAccessExpressionSyntax memberAccess && OperatorNames.Contains(memberAccess.Name.Identifier.ValueText)
                || IsFunctionCandidate(invocation));

    public static CallSite? Analyze(GeneratorSyntaxContext context, CancellationToken cancellationToken)
        => Analyze((InvocationExpressionSyntax)context.Node, context.SemanticModel, cancellationToken);

    /// <summary>Classifies one call; <see langword="null"/> when it is not an operator on a query.</summary>
    public static CallSite? Analyze(InvocationExpressionSyntax invocation, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        using var converted = ConvertedTypes.Enter(semanticModel.Compilation);
        try
        {
            return Classify(invocation, semanticModel, cancellationToken) is { } site
                ? site with { Chain = QueryChains.Of(invocation, semanticModel, cancellationToken) }
                : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return InternalError(invocation, exception);
        }
    }

    /// <summary>
    /// A <c>SetProperty</c> call of EF Core 10's setters builder: the interceptor takes the builder as its
    /// <see langword="this"/> parameter, adds the setter to the <c>ExecuteUpdate</c> being recorded, and otherwise calls
    /// EF Core's own method.
    /// </summary>
    private static CallSite? ClassifySetProperty(
        IInvocationOperation operation, InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        var method = operation.TargetMethod;
        if (method.ContainingType.TypeArguments[0] is not INamedTypeSymbol entity || method.Parameters.Length != 2
            || invocation.Expression is not MemberAccessExpressionSyntax access)
        {
            return null;
        }

        var location = LocationInfo.From(access.Name.Identifier.GetLocation());

        // The setters of an ExecuteUpdate after Select read through the projection's members; its element can be an
        // anonymous type, so the interceptor is generic.
        var (projected, aliases) = ProjectedUpdate(invocation, model, location, cancellationToken);
        if (projected is not null && aliases is null)
        {
            return null;
        }

        var declared = method.OriginalDefinition;
        var elementType = projected?.EntityType ?? EntityDiscovery.TypeName(entity);
        var builder = new ParameterSignature(
            (projected is null ? method.ContainingType : declared.ContainingType).ToDisplayString(SignatureFormat), "builder");
        var parameters = new[] { builder }
            .Concat((projected is null ? method : declared).Parameters.Select(static p => new ParameterSignature(p.Type.ToDisplayString(SignatureFormat), p.Name)))
            .ToEquatableArray();
        var (setter, diagnostic) = UpdateTranslator.TranslateCall(operation, entity, parameters[2].Name, model, location, cancellationToken, aliases);
        if (diagnostic is not null)
        {
            return new CallSite(elementType, location, Operator: null, IsAsync: false, HasPredicate: false, diagnostic);
        }

        return new CallSite(
            elementType,
            location,
            OperatorKind.SetProperty,
            IsAsync: false,
            HasPredicate: false,
            Diagnostic: null,
            Interception: model.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
            Signature: projected is null
                ? new InterceptorSignature(
                    method.Name, EntityDiscovery.TypeName(method.ContainingType), method.ReturnType.ToDisplayString(SignatureFormat), parameters)
                : new InterceptorSignature(
                    method.Name,
                    EntityDiscovery.TypeName(declared.ContainingType),
                    declared.ReturnType.ToDisplayString(SignatureFormat),
                    parameters,
                    declared.ContainingType.TypeParameters.Concat(declared.TypeParameters).Select(static t => t.Name).ToEquatableArray()),
            Setter: setter);
    }

    /// <summary>
    /// For a <c>SetProperty</c> in the setters of an <c>ExecuteUpdate</c> after a <c>Select</c>: the projection, and what
    /// its members stand for when the setters can read through them. Both <see langword="null"/> when the query isn't
    /// projected.
    /// </summary>
    private static (ProjectionSource? Source, IReadOnlyList<Alias>? Aliases) ProjectedUpdate(
        InvocationExpressionSyntax setProperty, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        foreach (var ancestor in setProperty.Ancestors().OfType<InvocationExpressionSyntax>())
        {
            if (model.GetOperation(ancestor, cancellationToken) is not IInvocationOperation { TargetMethod.Name: "ExecuteUpdate" or "ExecuteUpdateAsync" } update
                || GetFamily(update.TargetMethod.ContainingType) != Family.EntityFramework)
            {
                continue;
            }

            if (model.Compilation.GetTypeByMetadataName(KnownTypes.QueryableInterface) is not { } queryable
                || ProjectedFrom(GetSource(update), model, queryable, location, cancellationToken) is not { } source)
            {
                return (null, null);
            }

            var readable = !source.IsPaged && !source.IsGroupJoin && source.Projection is not { IsGrouped: true } && source.Aliases is { Count: > 0 };
            return (source, readable ? source.Aliases : null);
        }

        return (null, null);
    }

    internal static CallSite InternalError(InvocationExpressionSyntax invocation, Exception exception)
        => new(
            UnknownElementType,
            LocationInfo.From(invocation.GetLocation()),
            Operator: null,
            IsAsync: false,
            HasPredicate: false,
            DiagnosticInfo.Create(DiagnosticDescriptors.InternalError, LocationInfo.From(invocation.GetLocation()), exception.Message));

    // Whether a lambda the node is in is converted to an expression tree.
    private static bool IsInExpressionTree(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
        => node.Ancestors().OfType<LambdaExpressionSyntax>().Any(lambda =>
            semanticModel.GetTypeInfo(lambda, cancellationToken).ConvertedType is INamedTypeSymbol
            {
                Name: "Expression",
                ContainingNamespace: { Name: "Expressions", ContainingNamespace: { Name: "Linq", ContainingNamespace.Name: "System" } },
            });

    private static CallSite? Classify(InvocationExpressionSyntax invocation, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (semanticModel.GetOperation(invocation, cancellationToken) is not IInvocationOperation operation)
        {
            return null;
        }

        var method = operation.TargetMethod;

        // A SetProperty of EF Core 10's setters builder, which records its setter when an intercepted ExecuteUpdate runs it.
        if (method.Name == "SetProperty" && method.ContainingType.OriginalDefinition.ToDisplayString() == UpdateTranslator.SettersBuilderType)
        {
            return ClassifySetProperty(operation, invocation, semanticModel, cancellationToken);
        }

        var family = GetFamily(method.ContainingType);
        if (family == Family.None)
        {
            return ClassifyFunction(operation, invocation, semanticModel, cancellationToken);
        }

        // A call inside an expression tree, such as the set of a SelectMany's collection selector, is never run: the
        // operator whose lambda it is in translates it, and nothing can intercept it.
        if (IsInExpressionTree(invocation, semanticModel, cancellationToken))
        {
            return null;
        }

        if (family == Family.Database)
        {
            return method.Name is "SqlQuery" or "SqlQueryRaw" ? ClassifySqlQuery(operation, invocation, semanticModel, cancellationToken) : null;
        }

        var sourceType = GetSourceType(operation);
        var queryableInterface = semanticModel.Compilation.GetTypeByMetadataName(KnownTypes.QueryableInterface);
        if (sourceType is null || queryableInterface is null || GetElementType(sourceType, queryableInterface) is not { } elementType)
        {
            return null;
        }

        var nameSyntax = ((MemberAccessExpressionSyntax)invocation.Expression).Name;
        var location = LocationInfo.From(nameSyntax.Identifier.GetLocation());
        if (IsGrouping(elementType))
        {
            if (GroupedFrom(GetSource(operation), semanticModel, queryableInterface, location, cancellationToken) is not { } grouped)
            {
                return null;
            }

            var groupSite = new SiteBuilder(elementType, location, method.Name, operation, invocation, semanticModel, grouped.EntityType, cancellationToken);
            return ClassifyGrouped(groupSite, method, family, grouped);
        }

        var projectedFrom = ProjectedFrom(GetSource(operation), semanticModel, queryableInterface, location, cancellationToken);
        var site = new SiteBuilder(
            elementType, location, method.Name, operation, invocation, semanticModel, projectedFrom?.EntityType, cancellationToken);

        if (projectedFrom is { } projection)
        {
            return ClassifyProjected(site, method, family, projection);
        }

        return family switch
        {
            Family.Queryable => ClassifyQueryable(site, method),
            Family.EntityFramework => ClassifyEntityFramework(site, method),
            Family.Relational => method.Name switch
            {
                "AsSplitQuery" => site.Supported(OperatorKind.AsSplitQuery),
                "AsSingleQuery" => site.Supported(OperatorKind.AsSingleQuery),

                // The SQL is a value of the call, read when the query runs; the operators after it compose over it.
                "FromSql" or "FromSqlInterpolated" => site.Supported(OperatorKind.FromSql),
                "FromSqlRaw" => site.Supported(OperatorKind.FromSqlRaw),
                _ => site.Unsupported(),
            },
            Family.KetPsi => method.Name == WhereIfMethod ? site.Supported(OperatorKind.WhereIf, lambdaOrdinal: 2) : null,
            Family.Enumerable => ClassifyEnumerable(site, method, sourceType),
            Family.SqlServer => site.Unsupported(),

            // Of DbSet's own methods, only these query the database through EF Core's pipeline.
            Family.DbSet => method.Name switch
            {
                "Find" => site.Find(isAsync: false),
                "FindAsync" => site.Find(isAsync: true),
                "AsAsyncEnumerable" => site.OfSet(OperatorKind.AsAsyncEnumerable, isAsync: false),
                _ => null,
            },
            _ => null,
        };
    }

    private static CallSite ClassifyQueryable(SiteBuilder site, IMethodSymbol method)
    {
        var parameters = method.Parameters;
        switch (method.Name)
        {
            case "Where":
                return IsPredicate(parameters[1].Type)
                    ? site.Supported(OperatorKind.Where, lambdaOrdinal: 1)
                    : site.Overload(ReasonIndexedPredicate);
            case "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending":
                return parameters.Length == 2
                    ? site.Supported(OrderKind(method.Name), lambdaOrdinal: 1)
                    : site.Overload(ReasonComparer);
            case "Skip" or "Take":
                return parameters[1].Type.SpecialType == SpecialType.System_Int32
                    ? site.Supported(method.Name == "Skip" ? OperatorKind.Skip : OperatorKind.Take)
                    : site.Overload(ReasonRangeCount);
            case "Select":
                return IsSelector(parameters[1].Type)
                    ? site.Supported(OperatorKind.Select, lambdaOrdinal: 1)
                    : site.Overload(ReasonIndexedSelector);
            case "Distinct":
                return parameters.Length == 1 ? site.Supported(OperatorKind.Distinct) : site.Overload(ReasonComparer);
            case "OfType":
                // A type of the hierarchy, tested on the discriminator; other types can't be entities of the query.
                return method.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Class } ? site.Supported(OperatorKind.OfType) : site.Unsupported();
            case "GroupBy":
                return parameters.Skip(1).All(static p => IsLambdaParameter(p.Type)) ? site.GroupBy() : site.Overload(ReasonComparer);
            case "Join" or "LeftJoin" or "RightJoin":
                return parameters.Length == 5 ? site.JoinOnEntity() : site.Overload(ReasonComparer);
            case "GroupJoin":
                return parameters.Length == 5 ? site.GroupJoinOnEntity() : site.Overload(ReasonComparer);
            case "SelectMany" when IsRowSelectMany(method):
                return site.SelectManyOnEntity();
            case "Sum" or "Average" or "Min" or "Max" when parameters.Length == 2 && IsSelector(parameters[1].Type):
                return site.Supported(AggregateKind(method.Name), lambdaOrdinal: 1);
            case "First" or "FirstOrDefault" or "Last" or "LastOrDefault" or "Single" or "SingleOrDefault" or "Any" or "Count"
                or "LongCount":
                if (parameters.Length == 1)
                {
                    return site.Supported(TerminalKind(method.Name));
                }

                return parameters.Length == 2 && IsPredicate(parameters[1].Type)
                    ? site.Supported(TerminalKind(method.Name), lambdaOrdinal: 1, hasPredicate: true)
                    : site.Overload(ReasonDefaultValue);
            case "ElementAt" or "ElementAtOrDefault":
                // The row at an index, as EF Core reads it: the first after Skip(n).
                return parameters[1].Type.SpecialType == SpecialType.System_Int32
                    ? site.Supported(ElementAtKind(method.Name))
                    : site.Overload(ReasonRangeCount);
            case "All":
                return site.Supported(OperatorKind.All, lambdaOrdinal: 1, hasPredicate: true);
            case "Reverse":
                return site.Supported(OperatorKind.Reverse);
            case "Union" or "Concat" or "Intersect" or "Except":
                return site.ArgumentIsQuery(1) ? site.Supported(SetOperationKind(method.Name)) : site.Overload(ReasonSetOperationSource);
            case "DefaultIfEmpty":
                return parameters.Length == 1 ? site.Supported(OperatorKind.DefaultIfEmpty) : site.Overload(ReasonDefaultValue);
            case "Contains":
                // An entity is compared by its key, as EF Core compares it.
                return parameters.Length == 2 ? site.Supported(OperatorKind.Contains) : site.Overload(ReasonComparer);
            default:
                return site.Unsupported();
        }
    }

    private static CallSite ClassifyEntityFramework(SiteBuilder site, IMethodSymbol method)
    {
        var parameters = method.Parameters;
        switch (method.Name)
        {
            case "AsNoTracking":
                return site.Supported(OperatorKind.AsNoTracking);
            case "AsNoTrackingWithIdentityResolution":
                return site.Supported(OperatorKind.AsNoTrackingWithIdentityResolution);
            case "AsTracking":
                return site.Supported(OperatorKind.AsTracking);
            case "IgnoreQueryFilters":
                return site.Supported(OperatorKind.IgnoreQueryFilters);
            case "IgnoreAutoIncludes":
                return site.Supported(OperatorKind.IgnoreAutoIncludes);
            case "Include" or "ThenInclude":
                var include = method.Name == "Include" ? OperatorKind.Include : OperatorKind.ThenInclude;
                return parameters[1].Type.SpecialType == SpecialType.System_String
                    ? site.StringInclude()
                    : site.Supported(include, lambdaOrdinal: 1);
            case "ToListAsync" or "ToArrayAsync":
                return site.Supported(method.Name == "ToListAsync" ? OperatorKind.ToList : OperatorKind.ToArray, isAsync: true);
            case "TagWith" when parameters.Length == 2:
                return site.Supported(OperatorKind.TagWith);
            case "TagWithCallSite":
                return site.Supported(OperatorKind.TagWithCallSite);
            case "AsAsyncEnumerable":
                return site.Supported(OperatorKind.AsAsyncEnumerable);
            case "ExecuteDelete":
                return site.Supported(OperatorKind.ExecuteDelete);
            case "ExecuteDeleteAsync":
                return site.Supported(OperatorKind.ExecuteDelete, isAsync: true);
            case "ExecuteUpdate" or "ExecuteUpdateAsync":
                return site.ExecuteUpdate(isAsync: method.Name == "ExecuteUpdateAsync");
            case "SumAsync" or "AverageAsync" or "MinAsync" or "MaxAsync" when parameters.Length == 3 && IsSelector(parameters[1].Type):
                return site.Supported(AggregateKind(method.Name.Substring(0, method.Name.Length - "Async".Length)), lambdaOrdinal: 1, isAsync: true);
            case "FirstAsync" or "FirstOrDefaultAsync" or "LastAsync" or "LastOrDefaultAsync" or "SingleAsync" or "SingleOrDefaultAsync"
                or "AnyAsync" or "CountAsync" or "LongCountAsync":
                var kind = TerminalKind(method.Name.Substring(0, method.Name.Length - "Async".Length));
                return parameters.Length == 3 && IsPredicate(parameters[1].Type)
                    ? site.Supported(kind, lambdaOrdinal: 1, hasPredicate: true, isAsync: true)
                    : site.Supported(kind, isAsync: true);
            case "ElementAtAsync" or "ElementAtOrDefaultAsync":
                return site.Supported(ElementAtKind(method.Name.Substring(0, method.Name.Length - "Async".Length)), isAsync: true);
            case "AllAsync":
                return site.Supported(OperatorKind.All, lambdaOrdinal: 1, hasPredicate: true, isAsync: true);
            case "ContainsAsync":
                return site.Supported(OperatorKind.Contains, isAsync: true);
            default:
                return site.Unsupported();
        }
    }

    // After Select the query is a projection: paging, Distinct, aggregates and terminals run it, anything else is reported.
    // The projection is null when the Select itself is reported.
    private static CallSite? ClassifyProjected(SiteBuilder site, IMethodSymbol method, Family family, ProjectionSource source)
    {
        var (projection, isPaged) = (source.Projection, source.IsPaged);
        var parameters = method.Parameters;
        if (projection is { IsGrouped: true } grouped && family == Family.Queryable
            && (method.Name == "Where" && IsPredicate(parameters[1].Type)
                || method.Name is "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" && parameters.Length == 2))
        {
            return isPaged
                ? site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonAfterGroupPaging)
                : site.AfterGroupSelect(method.Name == "Where" ? OperatorKind.Where : OrderKind(method.Name), grouped);
        }

        // GroupBy right after a Select of the entity query groups the entities, with the Select as their element selector.
        if (family == Family.Queryable && method.Name == "GroupBy" && parameters.Skip(1).All(static p => IsLambdaParameter(p.Type))
            && site.GroupByAfterSelect() is { } groupByAfterSelect)
        {
            return groupByAfterSelect;
        }

        // ExecuteUpdate and ExecuteDelete write the entities the projection selects, through its members.
        if (family == Family.EntityFramework && method.Name is "ExecuteUpdate" or "ExecuteUpdateAsync" or "ExecuteDelete" or "ExecuteDeleteAsync")
        {
            if (projection is { IsGrouped: true } || source.IsGroupJoin || source.Aliases is not { Count: > 0 } writeAliases)
            {
                return site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonWriteAfterSelect);
            }

            if (isPaged)
            {
                return site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonWriteAfterPaging);
            }

            if (method.Name.StartsWith("ExecuteUpdate", StringComparison.Ordinal))
            {
                return site.ExecuteUpdate(isAsync: method.Name == "ExecuteUpdateAsync", writeAliases);
            }

            return writeAliases.FirstOrDefault(static a => a.MemberPath.Length == 0) is { IsEntity: true } deleted
                ? site.ProjectedDelete(deleted.Path, isAsync: method.Name == "ExecuteDeleteAsync")
                : site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonDeleteAfterSelect);
        }

        // A GroupJoin is a join only through the SelectMany over its groups.
        if (source.IsGroupJoin)
        {
            if (source.Aliases is not { Count: > 0 } groupAliases)
            {
                return null;
            }

            return family == Family.Queryable && method.Name == "SelectMany" && parameters.Length == 3
                ? site.SelectManyOn(groupAliases, source.JoinCount - 1)
                : site.Failed(DiagnosticInfo.Create(
                    DiagnosticDescriptors.JoinNotSupported, site.Location, method.Name + "(...)", ReasonGroupJoinFollowedBy));
        }

        // Operators that read through the projection's members, such as the pair of a query-syntax join.
        if (family == Family.Queryable && source.Aliases is { Count: > 0 } aliases && AliasOperator(method) is { } aliasKind)
        {
            if (isPaged)
            {
                return site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonAliasAfterPaging);
            }

            return aliasKind switch
            {
                OperatorKind.Join => site.JoinOn(aliases, source.JoinCount),
                OperatorKind.GroupJoin => site.GroupJoinOn(aliases, source.JoinCount),
                OperatorKind.SelectMany => site.SelectManyOnRow(aliases, source.JoinCount),
                _ => site.OnAliases(aliasKind, aliases),
            };
        }

        // A terminal's predicate reads through the projection's members as Where does.
        if (source.Aliases is { Count: > 0 } terminalAliases && projection is not { IsGrouped: true }
            && PredicateTerminal(method, family) is var (terminal, isAsyncTerminal))
        {
            return isPaged
                ? site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonAliasAfterPaging)
                : site.OnAliases(terminal, terminalAliases, hasPredicate: true, isAsync: isAsyncTerminal);
        }

        switch (family)
        {
            case Family.Queryable when method.Name == "Distinct" && parameters.Length == 1:
                return projection switch
                {
                    { Collections.Count: > 0 } => site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonDistinctCollections),
                    { HasComputedValues: true } => site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonDistinctComputed),
                    _ => site.SupportedAfterSelect(OperatorKind.Distinct),
                };
            case Family.Queryable or Family.EntityFramework when AggregateName(method.Name) is { } aggregate:
                var isAsync = family == Family.EntityFramework;
                if (parameters.Length != (isAsync ? 2 : 1))
                {
                    return site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonSelectorAfterSelect);
                }

                return projection is { IsSingleColumn: false }
                    ? site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonAggregateProjection)
                    : site.SupportedAfterSelect(AggregateKind(aggregate), isAsync);
            case Family.Queryable when method.Name is "Skip" or "Take" && parameters[1].Type.SpecialType == SpecialType.System_Int32:
                return site.SupportedAfterSelect(method.Name == "Skip" ? OperatorKind.Skip : OperatorKind.Take);
            case Family.Queryable when parameters.Length == 1
                && method.Name is "First" or "FirstOrDefault" or "Last" or "LastOrDefault" or "Single" or "SingleOrDefault" or "Any"
                    or "Count" or "LongCount":
                return site.SupportedAfterSelect(TerminalKind(method.Name));
            case Family.Queryable when method.Name is "ElementAt" or "ElementAtOrDefault" && parameters[1].Type.SpecialType == SpecialType.System_Int32:
                return site.SupportedAfterSelect(ElementAtKind(method.Name));
            case Family.Queryable when method.Name == "Reverse":
                return site.SupportedAfterSelect(OperatorKind.Reverse);
            case Family.Queryable when method.Name is "Union" or "Concat" or "Intersect" or "Except":
                return site.ArgumentIsQuery(1) || site.ArgumentIsValues(1)
                    ? site.SupportedAfterSelect(SetOperationKind(method.Name))
                    : site.Overload(ReasonSetOperationSource);
            case Family.Queryable when method.Name == "DefaultIfEmpty":
                return parameters.Length == 1 ? site.SupportedAfterSelect(OperatorKind.DefaultIfEmpty) : site.Overload(ReasonDefaultValue);
            case Family.Queryable or Family.EntityFramework when method.Name is "Contains" or "ContainsAsync":
                // The projected value is compared, as EF Core compares it in IN over the query.
                return parameters.Length != (family == Family.EntityFramework ? 3 : 2)
                    ? site.Overload(ReasonComparer)
                    : projection is { IsSingleValue: true } && IsColumnValue(parameters[1].Type)
                        ? site.SupportedAfterSelect(OperatorKind.Contains, isAsync: family == Family.EntityFramework)
                        : site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonContainsProjection);
            case Family.EntityFramework when method.Name is "ElementAtAsync" or "ElementAtOrDefaultAsync":
                return site.SupportedAfterSelect(ElementAtKind(method.Name.Substring(0, method.Name.Length - "Async".Length)), isAsync: true);
            case Family.EntityFramework when method.Name is "ToListAsync" or "ToArrayAsync":
                return site.SupportedAfterSelect(method.Name == "ToListAsync" ? OperatorKind.ToList : OperatorKind.ToArray, isAsync: true);
            case Family.EntityFramework when method.Name == "TagWith" && parameters.Length == 2:
                return site.SupportedAfterSelect(OperatorKind.TagWith);
            case Family.EntityFramework when method.Name == "TagWithCallSite":
                return site.SupportedAfterSelect(OperatorKind.TagWithCallSite);
            case Family.EntityFramework when method.Name == "AsAsyncEnumerable":
                return site.SupportedAfterSelect(OperatorKind.AsAsyncEnumerable);
            case Family.EntityFramework when parameters.Length == 2
                && method.Name is "FirstAsync" or "FirstOrDefaultAsync" or "LastAsync" or "LastOrDefaultAsync" or "SingleAsync"
                    or "SingleOrDefaultAsync" or "AnyAsync" or "CountAsync" or "LongCountAsync":
                return site.SupportedAfterSelect(TerminalKind(method.Name.Substring(0, method.Name.Length - "Async".Length)), isAsync: true);
            case Family.Enumerable:
                // Enumerating a projected query runs it, so only the terminals that would otherwise copy it are intercepted.
                return parameters.Length == 1 && method.Name is "ToList" or "ToArray"
                    ? site.SupportedAfterSelect(method.Name == "ToList" ? OperatorKind.ToList : OperatorKind.ToArray)
                    : null;
            case Family.DbSet:
                return null;
            default:
                return site.Reject(DiagnosticDescriptors.OperatorAfterSelectNotSupported, method.Name, ReasonAfterSelect);
        }
    }

    /// <summary>
    /// The entity query a projection was made from, the source of the <c>Select</c> that <paramref name="source"/>
    /// comes from through other operators and local variables, with that <c>Select</c>'s projection when it translates.
    /// <see langword="null"/> when the query isn't a projection.
    /// </summary>
    private static ProjectionSource? ProjectedFrom(
        IOperation? source, SemanticModel semanticModel, INamedTypeSymbol queryableInterface, LocationInfo location, CancellationToken cancellationToken)
    {
        // A bound guards against a local initialized from itself through other locals.
        var isPaged = false;
        for (var steps = 0; source is not null && steps < 64; steps++)
        {
            switch (source)
            {
                case IConversionOperation conversion:
                    source = conversion.Operand;
                    break;
                case IParenthesizedOperation parenthesized:
                    source = parenthesized.Operand;
                    break;
                case IInvocationOperation invocation when GetFamily(invocation.TargetMethod.ContainingType) == Family.Database
                    && invocation.TargetMethod.Name is "SqlQuery" or "SqlQueryRaw":
                    // The root of a query of a scalar or an unmapped type, read through its result's columns.
                    var (rows, _) = SqlQueryTranslator.Translate(invocation.TargetMethod.TypeArguments[0], semanticModel.Compilation, location);
                    return new ProjectionSource(SqlQueryRoot, rows?.Projection, isPaged, rows?.Aliases);
                case IInvocationOperation invocation when GetFamily(invocation.TargetMethod.ContainingType) is var family
                    && family is Family.Queryable or Family.EntityFramework or Family.Relational or Family.KetPsi:
                    var name = invocation.TargetMethod.Name;
                    if (family == Family.Queryable && name == "Select")
                    {
                        if (GetSource(invocation)?.Type is not { } selected || GetElementType(selected, queryableInterface) is not { } element)
                        {
                            return null;
                        }

                        var selector = invocation.Arguments.FirstOrDefault(static a => a.Parameter?.Ordinal == 1)?.Value.Syntax;
                        while (selector is ParenthesizedExpressionSyntax parenthesized)
                        {
                            selector = parenthesized.Expression;
                        }

                        if (IsGrouping(element))
                        {
                            // A Select on groups: its projection reads the values of the groups.
                            if (GroupedFrom(GetSource(invocation), semanticModel, queryableInterface, location, cancellationToken) is not { } grouped)
                            {
                                return null;
                            }

                            var groupProjection = grouped.Group is { } group && selector is LambdaExpressionSyntax groupLambda
                                ? ProjectionTranslator.TranslateGroupSelect(groupLambda, group, semanticModel, location, cancellationToken).Projection
                                : null;
                            return new ProjectionSource(grouped.EntityType, groupProjection, isPaged);
                        }

                        // A Select after a projection reads through the members of that projection.
                        if (ProjectedFrom(GetSource(invocation), semanticModel, queryableInterface, location, cancellationToken) is { } upstream)
                        {
                            if (upstream.Aliases is not { Count: > 0 } upstreamAliases || upstream.IsPaged || selector is not LambdaExpressionSyntax aliased)
                            {
                                return new ProjectionSource(upstream.EntityType, null, isPaged);
                            }

                            var (reselected, reselectedAliases, _) = ProjectionTranslator.Translate(
                                aliased, [upstreamAliases], semanticModel, location, cancellationToken);
                            return new ProjectionSource(upstream.EntityType, reselected, isPaged, reselectedAliases, upstream.JoinCount);
                        }

                        if (selector is not LambdaExpressionSyntax lambda)
                        {
                            return new ProjectionSource(EntityDiscovery.TypeName(element), null, isPaged);
                        }

                        var (projection, aliases, _) = ProjectionTranslator.Translate(lambda, [Alias.At("", element)], semanticModel, location, cancellationToken);
                        return new ProjectionSource(EntityDiscovery.TypeName(element), projection, isPaged, aliases);
                    }

                    if (family == Family.Queryable && name == "SelectMany" && IsRowSelectMany(invocation.TargetMethod))
                    {
                        var selectManySource = GetSource(invocation);
                        var upstream = ProjectedFrom(selectManySource, semanticModel, queryableInterface, location, cancellationToken);

                        // SelectMany over the groups of a GroupJoin, which joins its inner query.
                        if (upstream is { IsGroupJoin: true } groupJoin)
                        {
                            if (groupJoin.Aliases is not { } groupAliases || invocation.TargetMethod.Parameters.Length != 3)
                            {
                                return null;
                            }

                            var (selectMany, _) = TranslateSelectMany(invocation, groupAliases, groupJoin.JoinCount - 1, semanticModel, location, cancellationToken);
                            return new ProjectionSource(groupJoin.EntityType, selectMany?.Projection, isPaged, selectMany?.Aliases, groupJoin.JoinCount);
                        }

                        // SelectMany over the row: a collection navigation or another set.
                        IReadOnlyList<Alias> rowAliases;
                        int rowIndex;
                        string rowEntity;
                        if (upstream is { } projectedRow)
                        {
                            if (projectedRow.Aliases is not { Count: > 0 } projectedAliases || projectedRow.IsPaged)
                            {
                                return new ProjectionSource(projectedRow.EntityType, null, isPaged);
                            }

                            (rowAliases, rowIndex, rowEntity) = (projectedAliases, projectedRow.JoinCount, projectedRow.EntityType);
                        }
                        else if (selectManySource?.Type is { } rowType && GetElementType(rowType, queryableInterface) is { } rowElement)
                        {
                            (rowAliases, rowIndex, rowEntity) = (Alias.At("", rowElement), 0, EntityDiscovery.TypeName(rowElement));
                        }
                        else
                        {
                            return null;
                        }

                        var (row, _, _) = TranslateRowSelectMany(invocation, rowAliases, rowIndex, semanticModel, location, cancellationToken);
                        return new ProjectionSource(rowEntity, row?.Projection, isPaged, row?.Aliases, rowIndex + 1);
                    }

                    if (family == Family.Queryable && name is "Join" or "LeftJoin" or "RightJoin" or "GroupJoin" && invocation.TargetMethod.Parameters.Length == 5)
                    {
                        // A join of the entity query, or of a projection whose members the outer key and result read through.
                        var outerSource = GetSource(invocation);
                        IReadOnlyList<Alias> outer;
                        int index;
                        string entityType;
                        INamedTypeSymbol? outerEntity = null;
                        if (ProjectedFrom(outerSource, semanticModel, queryableInterface, location, cancellationToken) is { } projectedOuter)
                        {
                            if (projectedOuter.Aliases is not { Count: > 0 } outerAliases || projectedOuter.IsPaged)
                            {
                                return new ProjectionSource(projectedOuter.EntityType, null, isPaged);
                            }

                            (outer, index, entityType) = (outerAliases, projectedOuter.JoinCount, projectedOuter.EntityType);
                        }
                        else if (outerSource?.Type is { } outerType && GetElementType(outerType, queryableInterface) is { } outerElement)
                        {
                            (outer, index, entityType, outerEntity) = (Alias.At("", outerElement), 0, EntityDiscovery.TypeName(outerElement), outerElement);
                        }
                        else
                        {
                            return null;
                        }

                        if (name == "GroupJoin")
                        {
                            var (groupJoin, _) = TranslateGroupJoin(invocation, outer, index, semanticModel, cancellationToken);
                            if (groupJoin is null && outerEntity is not null
                                && TranslateGroupJoinSelect(invocation, outerEntity, semanticModel, location, cancellationToken) is var (selected, selectedAliases, _))
                            {
                                return new ProjectionSource(entityType, selected, isPaged, selectedAliases);
                            }

                            return new ProjectionSource(entityType, null, isPaged, groupJoin?.Aliases, index + 1, IsGroupJoin: true);
                        }

                        var (join, _) = TranslateJoin(invocation, outer, index, semanticModel, location, cancellationToken);
                        return new ProjectionSource(entityType, join?.Projection, isPaged, join?.Aliases, index + 1);
                    }

                    if (family == Family.Queryable && name == "GroupBy" && HasResultSelector(invocation.TargetMethod))
                    {
                        // GroupBy with a result selector is a Select on its groups.
                        if (GroupOf(invocation, semanticModel, queryableInterface, location, cancellationToken) is not { } grouped)
                        {
                            return null;
                        }

                        return new ProjectionSource(grouped.EntityType, grouped.Group?.ResultProjection, isPaged);
                    }

                    // A set operation's rows are read through the projection's members too, as its derived table names them.
                    isPaged |= family == Family.Queryable && name is "Skip" or "Take" or "Distinct";
                    source = GetSource(invocation);
                    break;
                case ILocalReferenceOperation local:
                    source = local.Local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is VariableDeclaratorSyntax
                        {
                            Initializer.Value: { } value,
                        } && value.SyntaxTree == semanticModel.SyntaxTree
                        ? semanticModel.GetOperation(value, cancellationToken)
                        : null;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    /// <summary>
    /// The <c>GroupBy</c> a grouped query comes from, through the operators on its groups and local variables, with
    /// the translated group when it translates. <see langword="null"/> when the query isn't grouped by a query operator.
    /// </summary>
    private static GroupSource? GroupedFrom(
        IOperation? source, SemanticModel semanticModel, INamedTypeSymbol queryableInterface, LocationInfo location, CancellationToken cancellationToken)
    {
        var isFiltered = false;
        for (var steps = 0; source is not null && steps < 64; steps++)
        {
            switch (source)
            {
                case IConversionOperation conversion:
                    source = conversion.Operand;
                    break;
                case IParenthesizedOperation parenthesized:
                    source = parenthesized.Operand;
                    break;
                case IInvocationOperation invocation when GetFamily(invocation.TargetMethod.ContainingType) is Family.Queryable or Family.EntityFramework:
                    if (invocation.TargetMethod.Name == "GroupBy")
                    {
                        return GroupOf(invocation, semanticModel, queryableInterface, location, cancellationToken) is { } grouped
                            ? grouped with { IsFiltered = isFiltered }
                            : null;
                    }

                    isFiltered |= invocation.TargetMethod.Name is "Where" or "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending";
                    source = GetSource(invocation);
                    break;
                case ILocalReferenceOperation local:
                    source = local.Local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is VariableDeclaratorSyntax
                        {
                            Initializer.Value: { } value,
                        } && value.SyntaxTree == semanticModel.SyntaxTree
                        ? semanticModel.GetOperation(value, cancellationToken)
                        : null;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    // A GroupBy call translated against the entity it groups. A GroupBy of a projection is reported where it is called.
    private static GroupSource? GroupOf(
        IInvocationOperation groupBy, SemanticModel semanticModel, INamedTypeSymbol queryableInterface, LocationInfo location, CancellationToken cancellationToken)
    {
        if (GetSource(groupBy) is not { Type: { } sourceType } source || GetElementType(sourceType, queryableInterface) is not { } entity)
        {
            return null;
        }

        if (SelectBefore(groupBy, semanticModel, queryableInterface, location, cancellationToken) is var (select, root))
        {
            var (selected, _) = ProjectionTranslator.TranslateGroupBy(groupBy, root, semanticModel, location, cancellationToken, select);
            return new GroupSource(EntityDiscovery.TypeName(root), selected);
        }

        if (ProjectedFrom(source, semanticModel, queryableInterface, location, cancellationToken) is { } projected)
        {
            return new GroupSource(projected.EntityType, Group: null);
        }

        var (group, _) = ProjectionTranslator.TranslateGroupBy(groupBy, entity, semanticModel, location, cancellationToken);
        return new GroupSource(EntityDiscovery.TypeName(entity), group);
    }

    /// <summary>
    /// For a <c>GroupBy</c> after a <c>Select</c> of the entity query, and the <c>Where</c> and orderings on its members
    /// between them, that <c>Select</c>'s lambda and the entity; otherwise <see langword="null"/>.
    /// </summary>
    private static (LambdaExpressionSyntax Select, INamedTypeSymbol Entity)? SelectBefore(
        IInvocationOperation groupBy, SemanticModel semanticModel, INamedTypeSymbol queryableInterface, LocationInfo location, CancellationToken cancellationToken)
    {
        var before = GetSource(groupBy);
        while (before is IInvocationOperation { TargetMethod: { Name: "Where" or "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending", Parameters.Length: 2 } filter } between
            && GetFamily(filter.ContainingType) == Family.Queryable)
        {
            before = GetSource(between);
        }

        if (before is not IInvocationOperation { TargetMethod.Name: "Select" } select
            || GetFamily(select.TargetMethod.ContainingType) != Family.Queryable
            || !IsSelector(select.TargetMethod.Parameters[1].Type)
            || GetSource(select) is not { Type: { } sourceType } selectSource
            || GetElementType(sourceType, queryableInterface) is not INamedTypeSymbol entity
            || IsGrouping(entity)
            || ProjectedFrom(selectSource, semanticModel, queryableInterface, location, cancellationToken) is not null)
        {
            return null;
        }

        var lambda = select.Arguments.FirstOrDefault(static a => a.Parameter?.Ordinal == 1)?.Value.Syntax as ExpressionSyntax;
        return lambda is null ? null : PredicateTranslator.StripParentheses(lambda) is LambdaExpressionSyntax selector ? (selector, entity) : null;
    }

    // The operators that can follow GroupBy on its groups; anything else is reported.
    private static CallSite? ClassifyGrouped(SiteBuilder site, IMethodSymbol method, Family family, GroupSource grouped)
    {
        if (grouped.Group is not { } group)
        {
            // The GroupBy itself is reported.
            return site.Silent();
        }

        var parameters = method.Parameters;
        var name = family == Family.EntityFramework && method.Name.EndsWith("Async", StringComparison.Ordinal)
            ? method.Name.Substring(0, method.Name.Length - "Async".Length)
            : method.Name;
        var isAsync = family == Family.EntityFramework;
        switch (family)
        {
            case Family.Queryable when name == "Where" && IsPredicate(parameters[1].Type):
                return site.OnGroups(OperatorKind.Where, group, lambdaOrdinal: 1);
            case Family.Queryable when name is "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" && parameters.Length == 2:
                return site.OnGroups(OrderKind(name), group, lambdaOrdinal: 1);
            case Family.Queryable when name == "Select" && IsSelector(parameters[1].Type):
                return site.OnGroups(OperatorKind.Select, group, lambdaOrdinal: 1);
            case Family.Queryable or Family.EntityFramework when name is "Count" or "LongCount" or "Any":
                var predicateArguments = isAsync ? 3 : 2;
                if (parameters.Length == predicateArguments && IsPredicate(parameters[1].Type))
                {
                    return site.OnGroups(TerminalKind(name), group, lambdaOrdinal: 1, isAsync);
                }

                return parameters.Length == predicateArguments - 1
                    ? site.OnGroups(TerminalKind(name), group, lambdaOrdinal: null, isAsync)
                    : site.Overload(ReasonDefaultValue);
            case Family.EntityFramework when name is "ToList" or "ToArray":
            case Family.Enumerable when parameters.Length == 1 && name is "ToList" or "ToArray":
                return grouped.IsFiltered
                    ? site.Reject(DiagnosticDescriptors.OperatorOnGroupsNotSupported, method.Name, ReasonGroupsAfterFilter)
                    : site.OnGroups(name == "ToList" ? OperatorKind.ToList : OperatorKind.ToArray, group, lambdaOrdinal: null, isAsync);
            case Family.Enumerable or Family.DbSet:
                // Enumerating the groups runs the query.
                return null;
            default:
                return site.Reject(DiagnosticDescriptors.OperatorOnGroupsNotSupported, method.Name, ReasonOnGroups);
        }
    }

    // IGrouping<TKey, TElement>, the element of a grouped query.
    private static bool IsGrouping(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString() == GroupingType;

    // GroupBy's result selector is an Expression<Func<TKey, IEnumerable<TElement>, TResult>>.
    private static bool HasResultSelector(IMethodSymbol method)
        => method.Parameters.Skip(1).Any(static p => p.Type is INamedTypeSymbol { TypeArguments.Length: 1 } expression
            && expression.TypeArguments[0] is INamedTypeSymbol { TypeArguments.Length: 3 });

    // Enumerable.ToList and ToArray execute the query, so they are intercepted like terminals. Other Enumerable
    // methods enumerate a KetPsi query, which executes it; called on a DbSet itself they would run EF Core's pipeline.
    private static CallSite? ClassifyEnumerable(SiteBuilder site, IMethodSymbol method, ITypeSymbol sourceType)
    {
        if (method.Parameters.Length == 1 && method.Name is "ToList" or "ToArray")
        {
            return site.Supported(method.Name == "ToList" ? OperatorKind.ToList : OperatorKind.ToArray);
        }

        return IsDbSet(sourceType) ? site.Unsupported() : null;
    }

    private static Family GetFamily(INamedTypeSymbol type) => type.OriginalDefinition.ToDisplayString() switch
    {
        KnownTypes.Queryable => Family.Queryable,
        KnownTypes.EntityFrameworkQueryableExtensions => Family.EntityFramework,
        KnownTypes.RelationalQueryableExtensions => Family.Relational,
        KnownTypes.RelationalDatabaseFacadeExtensions => Family.Database,
        KnownTypes.SqlServerQueryableExtensions or KnownTypes.SqlServerDbSetExtensions => Family.SqlServer,
        KnownTypes.KetPsiQueryableExtensions => Family.KetPsi,
        KnownTypes.Enumerable => Family.Enumerable,
        KnownTypes.DbSetDefinition => Family.DbSet,
        _ => Family.None,
    };

    // The query the operator is applied to: the receiver of an instance method, otherwise the first argument.
    private static ITypeSymbol? GetSourceType(IInvocationOperation operation) => GetSource(operation)?.Type;

    private static IOperation? GetSource(IInvocationOperation operation)
    {
        var source = operation.TargetMethod.IsStatic
            ? operation.Arguments.FirstOrDefault(static a => a.Parameter?.Ordinal == 0)?.Value
            : operation.Instance;

        while (source is IConversionOperation { IsImplicit: true } conversion)
        {
            source = conversion.Operand;
        }

        return source;
    }

    // The T of IQueryable<T>; null for other types and for type parameters, which generic helpers use.
    private static INamedTypeSymbol? GetElementType(ITypeSymbol type, INamedTypeSymbol queryableInterface)
    {
        if (type is INamedTypeSymbol named && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, queryableInterface))
        {
            return named.TypeArguments[0] as INamedTypeSymbol;
        }

        foreach (var implemented in type.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, queryableInterface))
            {
                return implemented.TypeArguments[0] as INamedTypeSymbol;
            }
        }

        return null;
    }

    private static bool IsDbSet(ITypeSymbol type)
    {
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
        {
            if (current.OriginalDefinition.ToDisplayString() == KnownTypes.DbSetDefinition)
            {
                return true;
            }
        }

        return false;
    }

    // Expression<Func<T, bool>>, as opposed to the index-taking Expression<Func<T, int, bool>>.
    private static bool IsPredicate(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeArguments.Length: 1 } expression
            && expression.TypeArguments[0] is INamedTypeSymbol { TypeArguments.Length: 2 } func
            && func.TypeArguments[1].SpecialType == SpecialType.System_Boolean;

    private static string? AggregateName(string name) => name switch
    {
        "Sum" or "SumAsync" => "Sum",
        "Average" or "AverageAsync" => "Average",
        "Min" or "MinAsync" => "Min",
        "Max" or "MaxAsync" => "Max",
        _ => null,
    };

    private static OperatorKind AggregateKind(string name) => name switch
    {
        "Sum" => OperatorKind.Sum,
        "Average" => OperatorKind.Average,
        "Min" => OperatorKind.Min,
        _ => OperatorKind.Max,
    };

    // The runtime's AggregateValueType: the numeric type of a Sum or Average overload; Min and Max read the column as it is.
    internal static string AggregateValueType(OperatorKind kind, ITypeSymbol type)
    {
        if (kind is OperatorKind.Min or OperatorKind.Max)
        {
            return "Column";
        }

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }

        return type.SpecialType switch
        {
            SpecialType.System_Int32 => "Int32",
            SpecialType.System_Int64 => "Int64",
            SpecialType.System_Decimal => "Decimal",
            SpecialType.System_Double => "Double",
            SpecialType.System_Single => "Single",
            _ => "Column",
        };
    }

    // An async terminal's result is the task's type argument.
    private static ITypeSymbol ResultType(IMethodSymbol method, bool isAsync)
        => isAsync && method.ReturnType is INamedTypeSymbol { TypeArguments.Length: 1 } task ? task.TypeArguments[0] : method.ReturnType;

    // Expression<Func<...>>, as opposed to an IEqualityComparer.
    private static bool IsLambdaParameter(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeArguments.Length: 1 } expression && expression.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Delegate };

    // Expression<Func<T, TResult>>, as opposed to the index-taking Expression<Func<T, int, TResult>>.
    private static bool IsSelector(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeArguments.Length: 1 } expression
            && expression.TypeArguments[0] is INamedTypeSymbol { TypeArguments.Length: 2 };

    private static OperatorKind OrderKind(string name) => name switch
    {
        "OrderBy" => OperatorKind.OrderBy,
        "OrderByDescending" => OperatorKind.OrderByDescending,
        "ThenBy" => OperatorKind.ThenBy,
        _ => OperatorKind.ThenByDescending,
    };

    // First, Count and the other terminals with a predicate, and their async forms: the kind, and whether it is async.
    private static (OperatorKind Kind, bool IsAsync)? PredicateTerminal(IMethodSymbol method, Family family)
    {
        var parameters = method.Parameters;
        var name = family == Family.EntityFramework && method.Name.EndsWith("Async", StringComparison.Ordinal)
            ? method.Name.Substring(0, method.Name.Length - "Async".Length)
            : method.Name;
        var count = family switch
        {
            Family.Queryable when name == method.Name => 2,
            Family.EntityFramework when name != method.Name => 3,
            _ => 0,
        };
        return count > 0 && parameters.Length == count && IsPredicate(parameters[1].Type)
            && name is "First" or "FirstOrDefault" or "Last" or "LastOrDefault" or "Single" or "SingleOrDefault" or "Any" or "Count" or "LongCount"
                or "All"
                ? (TerminalKind(name), family == Family.EntityFramework)
                : null;
    }

    // A value a column holds, rather than an object of several members, such as an anonymous type of one member.
    private static bool IsColumnValue(ITypeSymbol type)
        => type is { IsAnonymousType: false, IsTupleType: false }
            && (type.IsValueType || type.SpecialType == SpecialType.System_String
                || type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte } || ConvertedTypes.Contains(type));

    private static OperatorKind ElementAtKind(string name)
        => name == "ElementAt" ? OperatorKind.ElementAt : OperatorKind.ElementAtOrDefault;

    private static OperatorKind TerminalKind(string name) => name switch
    {
        "First" => OperatorKind.First,
        "FirstOrDefault" => OperatorKind.FirstOrDefault,
        "Last" => OperatorKind.Last,
        "LastOrDefault" => OperatorKind.LastOrDefault,
        "Single" => OperatorKind.Single,
        "SingleOrDefault" => OperatorKind.SingleOrDefault,
        "Any" => OperatorKind.Any,
        "All" => OperatorKind.All,
        "Count" => OperatorKind.Count,
        _ => OperatorKind.LongCount,
    };

    private static OperatorKind SetOperationKind(string name) => name switch
    {
        "Union" => OperatorKind.Union,
        "Concat" => OperatorKind.Concat,
        "Intersect" => OperatorKind.Intersect,
        _ => OperatorKind.Except,
    };

    private sealed partial class SiteBuilder(
        INamedTypeSymbol elementSymbol,
        LocationInfo location,
        string methodName,
        IInvocationOperation operation,
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        string? projectedFrom,
        CancellationToken cancellationToken)
    {
        private readonly string _elementType = EntityDiscovery.TypeName(elementSymbol);

        /// <summary>
        /// An operator on a projected query. Its interceptor is generic, since the element type can be anonymous, and
        /// reads no entity.
        /// </summary>
        public CallSite SupportedAfterSelect(OperatorKind kind, bool isAsync = false)
        {
            var declared = (operation.TargetMethod.ReducedFrom ?? operation.TargetMethod).OriginalDefinition;
            var aggregate = kind is OperatorKind.Sum or OperatorKind.Average or OperatorKind.Min or OperatorKind.Max
                ? new AggregateModel(
                    AggregateValueType(kind, elementSymbol),
                    PropertyPath: null,
                    ResultType(declared, isAsync).ToDisplayString(SignatureFormat))
                : null;
            return new(
                _elementType,
                location,
                kind,
                isAsync,
                HasPredicate: false,
                Diagnostic: null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: GetGenericSignature(operation.TargetMethod),
                ProjectedFrom: projectedFrom,
                Aggregate: aggregate);
        }

        /// <summary>
        /// <c>ExecuteUpdate</c> or <c>ExecuteUpdateAsync</c>: EF Core 9's expression of setters is translated here; EF Core
        /// 10's delegate is run by the interceptor, whose <c>SetProperty</c> calls record their setters.
        /// </summary>
        public CallSite ExecuteUpdate(bool isAsync, IReadOnlyList<Alias>? aliases = null)
        {
            var setters = operation.TargetMethod.Parameters[1].Type;
            UpdateModel update;
            if (setters.OriginalDefinition.ToDisplayString() == "System.Linq.Expressions.Expression<TDelegate>")
            {
                var (lambda, lambdaDiagnostic) = RequireLambda(1);
                if (lambdaDiagnostic is not null || lambda is null)
                {
                    return new CallSite(_elementType, location, Operator: null, isAsync, HasPredicate: false, lambdaDiagnostic);
                }

                var (translated, diagnostic) = UpdateTranslator.TranslateExpression(lambda, elementSymbol, semanticModel, location, cancellationToken, aliases);
                if (diagnostic is not null)
                {
                    return new CallSite(_elementType, location, Operator: null, isAsync, HasPredicate: false, diagnostic);
                }

                update = new UpdateModel(translated, RecordsSetters: false);
            }
            else
            {
                update = new UpdateModel(default, RecordsSetters: true);
            }

            return new CallSite(
                _elementType,
                location,
                OperatorKind.ExecuteUpdate,
                isAsync,
                HasPredicate: false,
                Diagnostic: null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: aliases is null ? GetSignature(operation.TargetMethod) : GetGenericSignature(operation.TargetMethod),
                Update: update,
                ProjectedFrom: aliases is null ? null : projectedFrom);
        }

        /// <summary>
        /// <c>ExecuteDelete</c> or <c>ExecuteDeleteAsync</c> after a <c>Select</c> of an entity, such as
        /// <c>Select(p =&gt; p.Blog)</c>: the rows of the entity at <paramref name="deletedPath"/> are deleted.
        /// </summary>
        public CallSite ProjectedDelete(string deletedPath, bool isAsync)
            => new(
                _elementType,
                location,
                OperatorKind.ExecuteDelete,
                isAsync,
                HasPredicate: false,
                Diagnostic: null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: GetGenericSignature(operation.TargetMethod),
                ProjectedFrom: projectedFrom,
                DeletedPath: deletedPath);

        /// <summary>
        /// <c>Find</c> or <c>FindAsync</c>, which are methods of the set itself: the interceptor takes the set as its
        /// <see langword="this"/> parameter, followed by the method's parameters.
        /// </summary>
        public CallSite Find(bool isAsync) => OfSet(OperatorKind.Find, isAsync);

        /// <summary>
        /// <c>Include("Posts.Comments")</c>: the runtime finds the path's names in the model, so the entities it can reach
        /// through navigations, those of derived types included, get readers.
        /// </summary>
        public CallSite StringInclude()
        {
            var compilation = semanticModel.Compilation;
            var reachable = IncludePathTranslator.Reachable(elementSymbol, compilation, cancellationToken)
                .Select(t => EntityShapeBuilder.Build(t, compilation, location))
                .ToEquatableArray();
            var source = EntityShapeBuilder.Build(elementSymbol, compilation, location);
            var include = new IncludeModel(
                "", _elementType, source, source, Filter: null, Between: reachable, IsStringPath: true);
            return new CallSite(
                _elementType,
                location,
                OperatorKind.Include,
                IsAsync: false,
                HasPredicate: false,
                Diagnostic: null,
                source,
                semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: GetSignature(operation.TargetMethod),
                Include: include);
        }

        /// <summary>
        /// A method of the set itself, such as <c>Find</c> or <c>AsAsyncEnumerable</c>: the interceptor takes the set as its
        /// <see langword="this"/> parameter, followed by the method's parameters.
        /// </summary>
        public CallSite OfSet(OperatorKind kind, bool isAsync)
        {
            var method = operation.TargetMethod;
            var set = new ParameterSignature(method.ContainingType.ToDisplayString(SignatureFormat), "set");
            var parameters = new[] { set }
                .Concat(method.Parameters.Select(static p => new ParameterSignature(p.Type.ToDisplayString(SignatureFormat), p.Name)))
                .ToEquatableArray();
            return new(
                _elementType,
                location,
                kind,
                isAsync,
                HasPredicate: false,
                Diagnostic: null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: new InterceptorSignature(
                    method.Name, EntityDiscovery.TypeName(method.ContainingType), method.ReturnType.ToDisplayString(SignatureFormat), parameters));
        }

        /// <param name="kind">The operator.</param>
        /// <param name="lambdaOrdinal">The parameter that must be a lambda written at the call site.</param>
        /// <param name="hasPredicate">Whether that lambda is a predicate, which is translated here.</param>
        /// <param name="isAsync">Whether the operator is an async terminal.</param>
        public CallSite Supported(OperatorKind kind, int? lambdaOrdinal = null, bool hasPredicate = false, bool isAsync = false)
        {
            PredicateModel? predicate = null;
            string? orderProperty = null;
            PredicateModel? orderKey = null;
            IncludeModel? include = null;
            ProjectionModel? projection = null;
            AggregateModel? aggregate = null;
            var usesDecimalOperators = false;
            if (lambdaOrdinal is { } ordinal)
            {
                var (lambda, lambdaDiagnostic) = RequireLambda(ordinal);
                if (lambdaDiagnostic is not null)
                {
                    return new CallSite(_elementType, location, Operator: null, isAsync, hasPredicate, lambdaDiagnostic);
                }

                usesDecimalOperators = lambda is not null && DecimalOperators.AreUsedIn(lambda, semanticModel, cancellationToken);

                if (lambda is not null && IsPredicate(kind, hasPredicate))
                {
                    var (translated, translationDiagnostic) = PredicateTranslator.Translate(
                        lambda, semanticModel, cancellationToken, allowNavigations: true);
                    if (translationDiagnostic is not null)
                    {
                        return new CallSite(_elementType, location, Operator: null, isAsync, hasPredicate, translationDiagnostic);
                    }

                    predicate = translated;
                }
                else if (lambda is not null && IsOrdering(kind))
                {
                    // A property path is ordered by name; any other key is computed in SQL.
                    var (property, keyDiagnostic) = KeySelectorTranslator.Translate(lambda, semanticModel, cancellationToken);
                    if (keyDiagnostic is not null)
                    {
                        (orderKey, keyDiagnostic) = PredicateTranslator.TranslateKey(lambda, semanticModel, cancellationToken);
                        if (keyDiagnostic is not null)
                        {
                            return new CallSite(_elementType, location, Operator: null, isAsync, hasPredicate, keyDiagnostic);
                        }
                    }

                    orderProperty = property;
                }
                else if (lambda is not null && kind is OperatorKind.Sum or OperatorKind.Average or OperatorKind.Min or OperatorKind.Max)
                {
                    var path = ProjectionTranslator.TranslatePropertyPath(lambda, elementSymbol, semanticModel, cancellationToken);
                    if (path is null)
                    {
                        var diagnostic = DiagnosticInfo.Create(
                            DiagnosticDescriptors.ProjectionNotSupported, LocationInfo.From(lambda.GetLocation()), lambda.ToString(), ReasonAggregateSelector);
                        return new CallSite(_elementType, location, Operator: null, isAsync, hasPredicate, diagnostic);
                    }

                    var selected = ((INamedTypeSymbol)((INamedTypeSymbol)operation.TargetMethod.Parameters[1].Type).TypeArguments[0]).TypeArguments[1];
                    aggregate = new AggregateModel(
                        AggregateValueType(kind, selected), path, ResultType(operation.TargetMethod, isAsync).ToDisplayString(SignatureFormat));
                }
                else if (lambda is not null && kind == OperatorKind.Select)
                {
                    var (translated, projectionDiagnostic) = ProjectionTranslator.Translate(
                        lambda, elementSymbol, semanticModel, location, cancellationToken);
                    if (projectionDiagnostic is not null)
                    {
                        return new CallSite(_elementType, location, Operator: null, isAsync, hasPredicate, projectionDiagnostic);
                    }

                    projection = translated;
                }
                else if (lambda is not null && kind is OperatorKind.Include or OperatorKind.ThenInclude)
                {
                    var (path, pathDiagnostic) = IncludePathTranslator.Translate(lambda, semanticModel, cancellationToken);
                    if (pathDiagnostic is not null)
                    {
                        return new CallSite(_elementType, location, Operator: null, isAsync, hasPredicate, pathDiagnostic);
                    }

                    // The operator's last type argument is TProperty, the navigation property's type.
                    var compilation = semanticModel.Compilation;
                    include = new IncludeModel(
                        path!.Navigation,
                        operation.TargetMethod.TypeArguments[operation.TargetMethod.TypeArguments.Length - 1].ToDisplayString(SignatureFormat),
                        EntityShapeBuilder.Build(path.Source, compilation, location),
                        EntityShapeBuilder.Build(path.Target, compilation, location),
                        path.Filter,
                        (path.Between ?? []).Select(t => EntityShapeBuilder.Build(t, compilation, location)).ToEquatableArray());

                    // A filter's condition is a template of its own, read once like a Where's.
                    predicate = path.Filter?.Predicate;
                }
            }

            // Only classes can be entities; the shape is kept only if the element type turns out to be one.
            var entity = elementSymbol.TypeKind == TypeKind.Class
                ? EntityShapeBuilder.Build(elementSymbol, semanticModel.Compilation, location)
                : null;
            var interception = semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax();

            return new CallSite(
                _elementType,
                location,
                kind,
                isAsync,
                hasPredicate,
                Diagnostic: null,
                entity,
                interception,
                predicate,
                kind == OperatorKind.Select ? GetGenericSignature(operation.TargetMethod) : GetSignature(operation.TargetMethod),
                orderProperty,
                include,
                usesDecimalOperators,
                projection,
                Aggregate: aggregate,
                OrderKey: orderKey);
        }

        private static bool IsPredicate(OperatorKind kind, bool hasPredicate)
            => hasPredicate || kind is OperatorKind.Where or OperatorKind.WhereIf;

        private static bool IsOrdering(OperatorKind kind)
            => kind is OperatorKind.OrderBy or OperatorKind.OrderByDescending or OperatorKind.ThenBy or OperatorKind.ThenByDescending;

        // The interceptor matches the method as declared, with the call's type arguments substituted.
        private static InterceptorSignature GetSignature(IMethodSymbol method)
        {
            var declared = method.ReducedFrom is null ? method : method.GetConstructedReducedFrom() ?? method;
            return new InterceptorSignature(
                declared.Name,
                EntityDiscovery.TypeName(declared.ContainingType),
                declared.ReturnType.ToDisplayString(SignatureFormat),
                declared.Parameters.Select(static p => new ParameterSignature(p.Type.ToDisplayString(SignatureFormat), p.Name)).ToEquatableArray());
        }

        // The method as declared, before its type arguments are substituted, for a generic interceptor.
        private static InterceptorSignature GetGenericSignature(IMethodSymbol method)
        {
            var declared = (method.ReducedFrom ?? method).OriginalDefinition;
            return new InterceptorSignature(
                declared.Name,
                EntityDiscovery.TypeName(declared.ContainingType),
                declared.ReturnType.ToDisplayString(SignatureFormat),
                declared.Parameters.Select(static p => new ParameterSignature(p.Type.ToDisplayString(SignatureFormat), p.Name)).ToEquatableArray(),
                declared.TypeParameters.Select(static t => t.Name).ToEquatableArray());
        }

        /// <summary>
        /// A <c>GroupBy</c> right after a <c>Select</c> of the entity query, which groups the entities with the
        /// <c>Select</c> as the element selector; <see langword="null"/> when the query is not that.
        /// </summary>
        public CallSite? GroupByAfterSelect()
            => semanticModel.Compilation.GetTypeByMetadataName(KnownTypes.QueryableInterface) is { } queryable
                && SelectBefore(operation, semanticModel, queryable, location, cancellationToken) is var (select, entity)
                    ? GroupBy(entity, select)
                    : null;

        /// <summary>A <c>GroupBy</c> of the entity query, with its key, element and result selector translated.</summary>
        public CallSite GroupBy(INamedTypeSymbol? groupedEntity = null, LambdaExpressionSyntax? select = null)
        {
            foreach (var argument in operation.Arguments.Where(static a => a.Parameter?.Ordinal > 0))
            {
                if (RequireLambda(argument.Parameter!.Ordinal).Diagnostic is { } lambdaDiagnostic)
                {
                    return Failed(lambdaDiagnostic);
                }
            }

            var (group, diagnostic) = ProjectionTranslator.TranslateGroupBy(
                operation, groupedEntity ?? elementSymbol, semanticModel, location, cancellationToken, select);
            if (diagnostic is not null || group is null)
            {
                return diagnostic is null ? Unsupported() : Failed(diagnostic);
            }

            var signature = GetGenericSignature(operation.TargetMethod);
            var model = group.Model;
            var hasElementSelector = signature.Parameters.Count == 4 || (signature.Parameters.Count == 3 && model.Result is null);
            model = model with
            {
                ElementParameter = hasElementSelector && model.ElementCaptureCount > 0 ? signature.Parameters[2].Name : null,
                KeyParameter = model.KeySlots.Count > 0 ? signature.Parameters[1].Name : null,
                ElementValueParameter = hasElementSelector && model.ElementSlots.Any(static s => s.Contains(ProjectionTranslator.ElementCaptures + "["))
                    ? signature.Parameters[2].Name
                    : null,
                Result = model.Result is { } result ? result with { CaptureParameter = signature.Parameters[signature.Parameters.Count - 1].Name } : null,
            };

            return Group(OperatorKind.GroupBy, new GroupCallModel(GroupCallKind.GroupBy, GroupBy: model), isAsync: false, hasPredicate: false, groupedEntity);
        }

        /// <summary>An operator on the groups of a <c>GroupBy</c>.</summary>
        public CallSite OnGroups(OperatorKind kind, GroupShape group, int? lambdaOrdinal, bool isAsync = false)
        {
            GroupCallModel call;
            if (lambdaOrdinal is not { } ordinal)
            {
                call = new GroupCallModel(GroupCallKind.Terminal);
            }
            else
            {
                var (lambda, lambdaDiagnostic) = RequireLambda(ordinal);
                if (lambda is null)
                {
                    return lambdaDiagnostic is null ? Unsupported() : Failed(lambdaDiagnostic);
                }

                GroupCallModel? translated;
                DiagnosticInfo? diagnostic;
                if (kind == OperatorKind.Select)
                {
                    var (projection, selectDiagnostic) = ProjectionTranslator.TranslateGroupSelect(lambda, group, semanticModel, location, cancellationToken);
                    (translated, diagnostic) = (projection is null ? null : ProjectionTranslator.SelectCall(projection), selectDiagnostic);
                }
                else
                {
                    (translated, diagnostic) = IsOrdering(kind)
                        ? ProjectionTranslator.TranslateGroupOrder(lambda, group, semanticModel, location, cancellationToken)
                        : ProjectionTranslator.TranslateGroupPredicate(lambda, group, semanticModel, location, cancellationToken);
                }

                if (diagnostic is not null)
                {
                    return Failed(diagnostic);
                }

                call = translated! with { CaptureParameter = GetGenericSignature(operation.TargetMethod).Parameters[ordinal].Name };
            }

            return Group(kind, call, isAsync, hasPredicate: lambdaOrdinal is not null && kind is not (OperatorKind.Where or OperatorKind.Select)
                && !IsOrdering(kind));
        }

        /// <summary>A <c>Where</c> or an ordering after a <c>Select</c> on groups, over the members that are group values.</summary>
        public CallSite AfterGroupSelect(OperatorKind kind, ProjectionModel projection)
        {
            var (lambda, lambdaDiagnostic) = RequireLambda(1);
            if (lambda is null)
            {
                return lambdaDiagnostic is null ? Unsupported() : Failed(lambdaDiagnostic);
            }

            var (call, diagnostic) = kind == OperatorKind.Where
                ? ProjectionTranslator.TranslateProjectedPredicate(lambda, projection, elementSymbol, semanticModel, location, cancellationToken)
                : ProjectionTranslator.TranslateProjectedOrder(lambda, projection, elementSymbol, semanticModel, location, cancellationToken);
            if (diagnostic is not null)
            {
                return Failed(diagnostic);
            }

            return Group(kind, call! with { CaptureParameter = GetGenericSignature(operation.TargetMethod).Parameters[1].Name }, isAsync: false, hasPredicate: false);
        }

        // An intercepted GroupBy or operator on its groups. Its interceptor is generic, since a key can be anonymous.
        private CallSite Group(OperatorKind kind, GroupCallModel call, bool isAsync, bool hasPredicate, INamedTypeSymbol? groupedEntity = null)
        {
            var entity = kind == OperatorKind.GroupBy ? EntityShapeBuilder.Build(groupedEntity ?? elementSymbol, semanticModel.Compilation, location) : null;

            // The caller builds the lambdas' decimal operators by reflection; the interceptor keeps them for it.
            var usesDecimalOperators = operation.Arguments
                .Select(static a => a.Value.Syntax)
                .OfType<ExpressionSyntax>()
                .Select(PredicateTranslator.StripParentheses)
                .OfType<LambdaExpressionSyntax>()
                .Any(lambda => DecimalOperators.AreUsedIn(lambda, semanticModel, cancellationToken));
            return new CallSite(
                _elementType,
                location,
                kind,
                isAsync,
                hasPredicate,
                Diagnostic: null,
                entity,
                semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: GetGenericSignature(operation.TargetMethod),
                UsesDecimalOperators: usesDecimalOperators,
                ProjectedFrom: projectedFrom,
                Group: call);
        }

        /// <summary>An operator whose query is reported elsewhere, such as an operator on the groups of a reported GroupBy.</summary>
        public CallSite Silent() => new(_elementType, location, Operator: null, IsAsync: false, HasPredicate: false, Diagnostic: null, ProjectedFrom: projectedFrom);

        public CallSite Failed(DiagnosticInfo diagnostic)
            => new(_elementType, location, Operator: null, IsAsync: false, HasPredicate: false, diagnostic, ProjectedFrom: projectedFrom);

        public CallSite Unsupported() => Reject(DiagnosticDescriptors.UnsupportedOperator, methodName);

        /// <summary>Rejects the call at the argument with <paramref name="ordinal"/>, quoting it in the message.</summary>
        public CallSite RejectArgument(DiagnosticDescriptor descriptor, int ordinal, string reason)
        {
            var argument = operation.Arguments.First(a => a.Parameter?.Ordinal == ordinal).Value.Syntax;
            var argumentLocation = LocationInfo.From(argument.GetLocation());
            return new(_elementType, argumentLocation, Operator: null, IsAsync: false, HasPredicate: false,
                DiagnosticInfo.Create(descriptor, argumentLocation, argument.ToString(), reason));
        }

        public CallSite Overload(string reason) => Reject(DiagnosticDescriptors.UnsupportedOverload, methodName, reason);

        /// <summary>
        /// Whether the argument of the parameter at <paramref name="ordinal"/> is a query, an <c>IQueryable&lt;T&gt;</c>,
        /// and the method takes nothing else after it, such as a comparer.
        /// </summary>
        public bool ArgumentIsQuery(int ordinal)
        {
            var method = operation.TargetMethod.ReducedFrom ?? operation.TargetMethod;
            if (method.Parameters.Length != ordinal + 1)
            {
                return false;
            }

            var argument = operation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == ordinal)?.Value;
            while (argument is IConversionOperation { IsImplicit: true } conversion)
            {
                argument = conversion.Operand;
            }

            return argument?.Type is { } type
                && (IsQueryable(type) || type.AllInterfaces.Any(IsQueryable));

            static bool IsQueryable(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString() == "System.Linq.IQueryable<T>";
        }

        /// <summary>
        /// Whether the argument of the parameter at <paramref name="ordinal"/> is a collection in memory of values a
        /// column holds, such as a <c>List&lt;int&gt;</c>, and the method takes nothing else after it: EF Core sends it
        /// as a parameter collection.
        /// </summary>
        public bool ArgumentIsValues(int ordinal)
        {
            var method = operation.TargetMethod.ReducedFrom ?? operation.TargetMethod;
            if (method.Parameters.Length != ordinal + 1 || operation.TargetMethod.TypeArguments is not { Length: 1 } typeArguments
                || !EntityShapeBuilder.IsReadableScalar(typeArguments[0]))
            {
                return false;
            }

            var argument = operation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == ordinal)?.Value;
            while (argument is IConversionOperation { IsImplicit: true } conversion)
            {
                argument = conversion.Operand;
            }

            return argument?.Type is { } type && !ArgumentIsQuery(ordinal);
        }

        // A rejected operator on a projection is reported when the projection is of an entity query.
        public CallSite Reject(DiagnosticDescriptor descriptor, params string[] messageArgs)
            => new(
                _elementType,
                location,
                Operator: null,
                IsAsync: false,
                HasPredicate: false,
                DiagnosticInfo.Create(descriptor, location, messageArgs),
                ProjectedFrom: projectedFrom);

        // Lambdas are translated at build time, so the argument must be the lambda itself.
        private (LambdaExpressionSyntax? Lambda, DiagnosticInfo? Diagnostic) RequireLambda(int ordinal)
        {
            var argument = operation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == ordinal);
            if (argument?.Value.Syntax is not { } syntax)
            {
                return (null, null);
            }

            while (syntax is ParenthesizedExpressionSyntax parenthesized)
            {
                syntax = parenthesized.Expression;
            }

            return syntax is LambdaExpressionSyntax lambda
                ? (lambda, null)
                : (null, DiagnosticInfo.Create(
                    DiagnosticDescriptors.LambdaRequired,
                    LocationInfo.From(argument.Value.Syntax.GetLocation()),
                    argument.Parameter!.Name,
                    methodName));
        }
    }
}

/// <summary>
/// The entity query a projection was made from, its <c>Select</c>'s projection when it translates, and whether
/// <c>Skip</c>, <c>Take</c> or <c>Distinct</c> came after the <c>Select</c>.
/// </summary>
/// <param name="EntityType">The queried entity of the chain.</param>
/// <param name="Projection">The projection, when it translates.</param>
/// <param name="IsPaged">Whether <c>Skip</c>, <c>Take</c> or <c>Distinct</c> came after it.</param>
/// <param name="Aliases">What the projection's members stand for, which the operators after it read through.</param>
/// <param name="JoinCount">How many joins the chain has made, which numbers the next one's join path.</param>
/// <param name="IsGroupJoin">Whether it is a <c>GroupJoin</c>, which only a <c>SelectMany</c> over its groups can follow.</param>
internal readonly record struct ProjectionSource(
    string EntityType,
    ProjectionModel? Projection,
    bool IsPaged = false,
    IReadOnlyList<Alias>? Aliases = null,
    int JoinCount = 0,
    bool IsGroupJoin = false);

/// <summary>
/// The entity query a grouped query was grouped from, the translated <c>GroupBy</c> when it translates, and whether a
/// <c>Where</c> or an ordering came after it.
/// </summary>
internal readonly record struct GroupSource(string EntityType, GroupShape? Group, bool IsFiltered = false);
