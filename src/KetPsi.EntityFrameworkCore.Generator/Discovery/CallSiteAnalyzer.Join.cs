using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

// Join, and the operators that read through a projection's members: the pair of a query-syntax join, or any
// projection whose members are entities or columns.
internal static partial class CallSiteAnalyzer
{
    private const string ReasonInner =
        "the inner sequence must be a DbSet of the same context or FromSql on one, optionally with Where, WhereIf, the tracking operators and IgnoreQueryFilters";
    private const string ReasonInnerEntity = "the inner sequence must be of an entity class";
    private const string ReasonKey =
        "a key must be a property of the entity, or one through reference navigations on the outer side, or an anonymous type of them";
    private const string ReasonInnerKey = "an inner key must be a property of the inner entity itself, or an anonymous type of them";
    private const string ReasonAliasAfterPaging = "filter, order, project and join before Skip, Take and Distinct";
    private const string ReasonGroupJoinResult =
        "the result selector of a GroupJoin must make an anonymous type of the outer row and its group, such as (b, posts) => new { b, posts }";
    private const string ReasonGroupJoinInnerVariables =
        "the inner query of a GroupJoin whose group is aggregated or listed can't read variables yet; filter the group in the result selector, such as posts.Where(p => p.Id > id).Count()";
    private const string ReasonGroupJoinFollowedBy =
        "a GroupJoin must be followed by SelectMany over its group, such as SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => ...)";
    private const string ReasonSelectManyRow =
        "the collection selector must be a collection navigation, such as b => b.Posts, or another set of the context, optionally with Where and DefaultIfEmpty()";
    private const string ReasonSelectManyCorrelated =
        "a Where on the collection can read the row's columns and entities, not its computed members";
    private const string ReasonSelectManyOperators =
        "the collection takes Where, then OrderBy and ThenBy, then Skip and Take, then DefaultIfEmpty(), such as b => b.Posts.Where(p => p.IsPublic).OrderBy(p => p.Title).Take(3)";
    private const string ReasonSelectManyOrdering = "an ordering of the collection must read a property of its entity, or a path through its references";
    private const string ReasonRightJoinOuter =
        "the outer sequence of a RightJoin is joined to the inner one, so it must be a DbSet of the context, optionally with Where, WhereIf, the tracking operators and IgnoreQueryFilters";
    private const string ReasonSelectManyCollection =
        "the collection selector after a GroupJoin must read its group, optionally through DefaultIfEmpty(), such as x => x.posts.DefaultIfEmpty()";

    /// <summary>
    /// What the calls after <c>Database.SqlQuery</c> are projected from instead of an entity type: their sites are kept
    /// although no entity is involved.
    /// </summary>
    internal const string SqlQueryRoot = "<SqlQuery>";

    /// <summary>
    /// <c>Database.SqlQuery</c> or <c>SqlQueryRaw</c>: a query of a scalar or an unmapped type from SQL, read through its
    /// result's columns. A result type that cannot be read is KP1004.
    /// </summary>
    private static CallSite ClassifySqlQuery(
        IInvocationOperation operation, InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        var method = operation.TargetMethod;
        var result = method.TypeArguments[0];
        var location = LocationInfo.From(((MemberAccessExpressionSyntax)invocation.Expression).Name.Identifier.GetLocation());
        var (rows, reason) = SqlQueryTranslator.Translate(result, model.Compilation, location);
        if (rows is not { } translation)
        {
            return new CallSite(
                EntityDiscovery.TypeName(result),
                location,
                Operator: null,
                IsAsync: false,
                HasPredicate: false,
                DiagnosticInfo.Create(DiagnosticDescriptors.RawSqlNotSupported, location, result.ToDisplayString(), method.Name, reason!),
                ProjectedFrom: SqlQueryRoot);
        }

        var declared = method.ReducedFrom is null ? method : method.GetConstructedReducedFrom() ?? method;
        return new CallSite(
            EntityDiscovery.TypeName(result),
            location,
            method.Name == "SqlQuery" ? OperatorKind.SqlQuery : OperatorKind.SqlQueryRaw,
            IsAsync: false,
            HasPredicate: false,
            Diagnostic: null,
            Interception: model.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
            Signature: new InterceptorSignature(
                declared.Name,
                EntityDiscovery.TypeName(declared.ContainingType),
                declared.ReturnType.ToDisplayString(SignatureFormat),
                declared.Parameters.Select(static p => new ParameterSignature(p.Type.ToDisplayString(SignatureFormat), p.Name)).ToEquatableArray()),
            Projection: translation.Projection,
            ProjectedFrom: SqlQueryRoot,
            SqlQuery: translation.Model);
    }

    /// <summary>The operator a call on a projection is when it reads through the projection's members, or null.</summary>
    private static OperatorKind? AliasOperator(IMethodSymbol method)
    {
        var parameters = method.Parameters;
        return method.Name switch
        {
            "Where" when IsPredicate(parameters[1].Type) => OperatorKind.Where,
            "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" when parameters.Length == 2 => OrderKind(method.Name),
            "Select" when IsSelector(parameters[1].Type) => OperatorKind.Select,
            "Join" or "LeftJoin" or "RightJoin" when parameters.Length == 5 => OperatorKind.Join,
            "GroupJoin" when parameters.Length == 5 => OperatorKind.GroupJoin,
            "SelectMany" when IsRowSelectMany(method) => OperatorKind.SelectMany,
            _ => null,
        };
    }

    /// <summary>
    /// The projection a <c>Join</c> makes: the joined entity is at the join path <c>"$"</c> followed by
    /// <paramref name="index"/>, and the result selector reads both sides through what they stand for.
    /// </summary>
    private static (JoinTranslation? Join, DiagnosticInfo? Diagnostic) TranslateJoin(
        IInvocationOperation join, IReadOnlyList<Alias> outer, int index, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        // .NET 10's LeftJoin keeps the outer rows without a match, with the inner entity missing; RightJoin keeps the inner
        // ones, as the left join of the inner set to the outer one, which must then be a filtered set itself.
        var kind = join.TargetMethod.Name switch
        {
            "LeftJoin" => "Left",
            "RightJoin" => "Right",
            _ => "Inner",
        };
        var innerArgument = join.Arguments.First(static a => a.Parameter?.Ordinal == 1).Value;
        if (join.TargetMethod.TypeArguments[1] is not INamedTypeSymbol { TypeKind: TypeKind.Class } inner)
        {
            return (null, JoinDiagnostic(innerArgument.Syntax, ReasonInnerEntity));
        }

        if (!IsFilteredSet(innerArgument, model, cancellationToken))
        {
            return (null, JoinDiagnostic(innerArgument.Syntax, ReasonInner));
        }

        if (LambdaAt(join, 2) is not { } outerKey || LambdaAt(join, 3) is not { } innerKey || LambdaAt(join, 4) is not { } result)
        {
            return (null, null);
        }

        var isRight = kind == "Right";
        if (isRight && (index != 0 || !IsQueriedEntity(outer) || !IsFilteredSet(GetSource(join), model, cancellationToken)))
        {
            return (null, JoinDiagnostic(join.Syntax, ReasonRightJoinOuter));
        }

        var innerAliases = Alias.At("", inner);
        if (KeyPaths(outerKey, outer, innerSide: isRight, model, cancellationToken) is not { } outerKeys)
        {
            return (null, JoinDiagnostic(outerKey.Body, isRight ? ReasonInnerKey : ReasonKey));
        }

        if (KeyPaths(innerKey, innerAliases, innerSide: !isRight, model, cancellationToken) is not { } innerKeys)
        {
            return (null, JoinDiagnostic(innerKey.Body, isRight ? ReasonKey : ReasonInnerKey));
        }

        // A right join's inner entity is the query's root, and its outer one is joined at the join path.
        var joinPath = JoinPathPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        IReadOnlyList<Alias>[] sides = isRight
            ? [Alias.At(joinPath, outer[0].Entity), innerAliases]
            : [outer, Alias.At(joinPath, inner)];
        var (projection, aliases, diagnostic) = ProjectionTranslator.Translate(result, sides, model, location, cancellationToken);
        if (projection is null)
        {
            return (null, diagnostic);
        }

        var keys = new JoinModel(outerKeys.ToEquatableArray(), innerKeys.ToEquatableArray(), EntityDiscovery.TypeName(inner), kind);
        return (new JoinTranslation(keys, projection, aliases ?? []), null);
    }

    /// <summary>
    /// The keys of a <c>GroupJoin</c> and what its result's members stand for: the outer row's, and the group, which is
    /// the inner entity at the join path <c>"$"</c> followed by <paramref name="index"/>.
    /// </summary>
    private static (GroupJoinTranslation? GroupJoin, DiagnosticInfo? Diagnostic) TranslateGroupJoin(
        IInvocationOperation groupJoin, IReadOnlyList<Alias> outer, int index, SemanticModel model, CancellationToken cancellationToken)
    {
        var innerArgument = groupJoin.Arguments.First(static a => a.Parameter?.Ordinal == 1).Value;
        if (groupJoin.TargetMethod.TypeArguments[1] is not INamedTypeSymbol { TypeKind: TypeKind.Class } inner)
        {
            return (null, JoinDiagnostic(innerArgument.Syntax, ReasonInnerEntity));
        }

        if (!IsFilteredSet(innerArgument, model, cancellationToken))
        {
            return (null, JoinDiagnostic(innerArgument.Syntax, ReasonInner));
        }

        if (LambdaAt(groupJoin, 2) is not { } outerKey || LambdaAt(groupJoin, 3) is not { } innerKey || LambdaAt(groupJoin, 4) is not { } result)
        {
            return (null, null);
        }

        if (KeyPaths(outerKey, outer, innerSide: false, model, cancellationToken) is not { } outerKeys)
        {
            return (null, JoinDiagnostic(outerKey.Body, ReasonKey));
        }

        if (KeyPaths(innerKey, Alias.At("", inner), innerSide: true, model, cancellationToken) is not { } innerKeys)
        {
            return (null, JoinDiagnostic(innerKey.Body, ReasonInnerKey));
        }

        var path = JoinPathPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (GroupJoinAliases(result, outer, path, inner, model, cancellationToken) is not { } aliases)
        {
            return (null, JoinDiagnostic(result, ReasonGroupJoinResult));
        }

        return (new GroupJoinTranslation(new JoinModel(outerKeys.ToEquatableArray(), innerKeys.ToEquatableArray(), EntityDiscovery.TypeName(inner)), aliases), null);
    }

    /// <summary>
    /// A <c>GroupJoin</c> of the entity query whose result selector reads its group through counts, aggregates, tests
    /// or collections of it, such as <c>(b, posts) =&gt; new { b.Id, Count = posts.Count() }</c>: a <c>Select</c> of
    /// the outer entity, with the group as the rows of the inner query whose key matches the row's, as EF Core
    /// translates it. Null when its keys or inner query don't translate.
    /// </summary>
    private static (ProjectionModel? Projection, IReadOnlyList<Alias>? Aliases, DiagnosticInfo? Diagnostic)? TranslateGroupJoinSelect(
        IInvocationOperation groupJoin, INamedTypeSymbol outer, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        const string Templates = "global::KetPsi.EntityFrameworkCore.Infrastructure.Templates";
        var innerArgument = groupJoin.Arguments.First(static a => a.Parameter?.Ordinal == 1).Value;
        if (groupJoin.TargetMethod.TypeArguments[1] is not INamedTypeSymbol { TypeKind: TypeKind.Class } inner
            || innerArgument.Syntax is not ExpressionSyntax innerSyntax
            || !IsFilteredSet(innerArgument, model, cancellationToken)
            || LambdaAt(groupJoin, 2) is not { } outerKey || LambdaAt(groupJoin, 3) is not { } innerKey || LambdaAt(groupJoin, 4) is not { } result
            || KeyPaths(outerKey, Alias.At("", outer), innerSide: false, model, cancellationToken) is not { } outerKeys
            || KeyPaths(innerKey, Alias.At("", inner), innerSide: true, model, cancellationToken) is not { } innerKeys
            || outerKeys.Count != innerKeys.Count)
        {
            return null;
        }

        // The result selector's variables are the only ones the interceptor reads; the inner query's conditions can't read others.
        if (ReadsVariables(innerSyntax, model, cancellationToken))
        {
            return (null, null, JoinDiagnostic(innerSyntax, ReasonGroupJoinInnerVariables));
        }

        // Each inner key equals the outer row's, which the inner rows' condition reads one level out.
        var correlation = outerKeys
            .Select((outerPath, i) => $"new {Templates}.ValueComparisonTemplate(new {Templates}.PropertyValueTemplate(\"{innerKeys[i]}\"), " +
                $"{Templates}.ComparisonOperator.Equal, new {Templates}.PropertyValueTemplate(\"^{outerPath}\"))")
            .Aggregate((left, right) => $"new {Templates}.AndTemplate({left}, {right})");
        var group = new Alias("", JoinPathPrefix + "0", inner, IsGroup: true, Set: new GroupSet(innerSyntax, correlation, outerKeys, innerKeys));
        return ProjectionTranslator.Translate(result, [Alias.At("", outer), [group]], model, location, cancellationToken);
    }

    private static readonly System.Text.RegularExpressions.Regex OuterName = new(
        "\"\\^(?!\\^)([^\"]*)\"", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// A correlated condition over a projected row, whose names of the row are its member paths, such as <c>"^b.Name"</c>,
    /// with each renamed to the query path its alias stands for, such as <c>"^$0.Name"</c>; null when a member stands
    /// for no column or entity.
    /// </summary>
    private static string? OuterNamesThrough(string template, IReadOnlyList<Alias> aliases)
    {
        var failed = false;
        var renamed = OuterName.Replace(template, match =>
        {
            var member = match.Groups[1].Value;
            foreach (var alias in aliases.OrderByDescending(static a => a.MemberPath.Length))
            {
                var isPrefix = alias.MemberPath.Length == 0 || member.StartsWith(alias.MemberPath + ".", StringComparison.Ordinal);
                if (alias.IsEntity && (member == alias.MemberPath || isPrefix))
                {
                    var rest = member == alias.MemberPath ? "" : alias.MemberPath.Length == 0 ? member : member.Substring(alias.MemberPath.Length + 1);
                    return "\"^" + Alias.Combine(alias.Path, rest.Length == 0 ? [] : [rest]) + "\"";
                }

                if (!alias.IsEntity && !alias.IsGroup && member == alias.MemberPath)
                {
                    return "\"^" + alias.Path + "\"";
                }
            }

            failed = true;
            return match.Value;
        });
        return failed ? null : renamed;
    }

    // Whether an inner query reads a local or a parameter of the enclosing method, other than the context it starts from.
    private static bool ReadsVariables(ExpressionSyntax inner, SemanticModel model, CancellationToken cancellationToken)
    {
        var lambdas = inner.DescendantNodes().OfType<LambdaExpressionSyntax>().ToList();
        return lambdas.SelectMany(static l => l.DescendantNodes().OfType<IdentifierNameSyntax>()).Any(identifier =>
            model.GetSymbolInfo(identifier, cancellationToken).Symbol switch
            {
                ILocalSymbol => true,
                IParameterSymbol parameter => !lambdas.Any(l => parameter.DeclaringSyntaxReferences.Any(r => l.Span.Contains(r.Span))),
                _ => false,
            });
    }

    // The members of a GroupJoin's result: the outer row, members of it, and the group; null for anything else.
    private static List<Alias>? GroupJoinAliases(
        LambdaExpressionSyntax result, IReadOnlyList<Alias> outer, string path, INamedTypeSymbol inner, SemanticModel model, CancellationToken cancellationToken)
    {
        if (result is not ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 2 } lambda
            || model.GetDeclaredSymbol(lambda.ParameterList.Parameters[0], cancellationToken) is not { } outerParameter
            || model.GetDeclaredSymbol(lambda.ParameterList.Parameters[1], cancellationToken) is not { } groupParameter
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not IAnonymousObjectCreationOperation anonymous)
        {
            return null;
        }

        var parameters = new Dictionary<IParameterSymbol, IReadOnlyList<Alias>>(SymbolEqualityComparer.Default) { [outerParameter] = outer };
        var aliases = new List<Alias>();
        foreach (var initializer in anonymous.Initializers)
        {
            if (initializer is not ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Property.Name: var member }, Value: var value })
            {
                return null;
            }

            while (value is IConversionOperation { IsImplicit: true } conversion)
            {
                value = conversion.Operand;
            }

            switch (value)
            {
                case IParameterReferenceOperation { Parameter: var parameter } when SymbolEqualityComparer.Default.Equals(parameter, groupParameter):
                    aliases.Add(new Alias(member, path, inner, IsGroup: true));
                    break;
                case IParameterReferenceOperation { Parameter: var parameter } when SymbolEqualityComparer.Default.Equals(parameter, outerParameter):
                    aliases.AddRange(outer.Select(a => a with { MemberPath = Alias.Combine(member, [a.MemberPath]) }));
                    break;
                default:
                    if (Alias.Resolve(value, parameters) is not { } resolved)
                    {
                        return null;
                    }

                    if (!resolved.IsColumn && resolved.Rest.Count == 0)
                    {
                        aliases.Add(new Alias(member, resolved.Prefix, resolved.Owner));
                    }
                    else if (resolved.IsColumn)
                    {
                        aliases.Add(new Alias(member, resolved.Prefix, resolved.Owner, resolved.Column, resolved.ScalarType));
                    }
                    else if (ColumnOf(resolved) is var (column, _))
                    {
                        aliases.Add(new Alias(member, column, resolved.Owner, resolved.Rest[resolved.Rest.Count - 1]));
                    }
                    else
                    {
                        return null;
                    }

                    break;
            }
        }

        return aliases.Any(static a => a.IsGroup) ? aliases : null;
    }

    /// <summary>
    /// <c>SelectMany</c> over the groups of a <c>GroupJoin</c>: an inner join of its group, or a left join when the group is
    /// read through <c>DefaultIfEmpty()</c>, whose result selector is a projection of the row and the joined entity.
    /// </summary>
    private static (JoinTranslation? Join, DiagnosticInfo? Diagnostic) TranslateSelectMany(
        IInvocationOperation selectMany, IReadOnlyList<Alias> aliases, int index, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        if (LambdaAt(selectMany, 1) is not { } collection || LambdaAt(selectMany, 2) is not { } result)
        {
            return (null, null);
        }

        var path = JoinPathPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (ParameterOf(collection, model, cancellationToken) is not { } parameter
            || collection.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } read)
        {
            return (null, JoinDiagnostic(collection, ReasonSelectManyCollection));
        }

        while (read is IConversionOperation conversion)
        {
            read = conversion.Operand;
        }

        var kind = "Inner";
        if (read is IInvocationOperation { TargetMethod: { Name: "DefaultIfEmpty", Parameters.Length: 1 } method } defaultIfEmpty
            && method.ContainingType.ToDisplayString() == KnownTypes.Enumerable)
        {
            kind = "Left";
            read = defaultIfEmpty.Arguments[0].Value;
            while (read is IConversionOperation conversion)
            {
                read = conversion.Operand;
            }
        }

        // The group itself: a member of the parameter that is the group's alias.
        var chain = new List<string>();
        while (read is IPropertyReferenceOperation { Instance: { } instance, Property.Name: var name })
        {
            chain.Insert(0, name);
            read = instance;
        }

        var member = string.Join(".", chain);
        if (read is not IParameterReferenceOperation { Parameter: var reference } || !SymbolEqualityComparer.Default.Equals(reference, parameter)
            || aliases.FirstOrDefault(a => a.IsGroup && a.MemberPath == member) is not { } group || group.Path != path)
        {
            return (null, JoinDiagnostic(collection.Body, ReasonSelectManyCollection));
        }

        var row = aliases.Where(static a => !a.IsGroup).ToList();
        var (projection, resultAliases, diagnostic) = ProjectionTranslator.Translate(
            result, [row, Alias.At(path, group.Entity)], model, location, cancellationToken);
        if (projection is null)
        {
            return (null, diagnostic);
        }

        return (new JoinTranslation(new JoinModel([], [], EntityDiscovery.TypeName(group.Entity), kind), projection, resultAliases ?? []), null);
    }

    /// <summary>Whether a <c>SelectMany</c> is the overload over the row, not the indexed one, with or without a result selector.</summary>
    private static bool IsRowSelectMany(IMethodSymbol method)
        => method.Parameters.Length is 2 or 3
            && method.Parameters[1].Type is INamedTypeSymbol { TypeArguments.Length: 1 } expression
            && expression.TypeArguments[0] is INamedTypeSymbol { TypeArguments.Length: 2 };

    /// <summary>
    /// <c>SelectMany</c> over the row: a collection navigation, joined on its keys, or another set of the context, a cross
    /// join; with <c>Where</c> calls on it, and <c>DefaultIfEmpty()</c> for a left join. The joined entity is at the join
    /// path <c>"$"</c> followed by <paramref name="index"/>.
    /// </summary>
    private static (JoinTranslation? Join, PredicateModel? Predicate, DiagnosticInfo? Diagnostic) TranslateRowSelectMany(
        IInvocationOperation selectMany, IReadOnlyList<Alias> aliases, int index, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        if (LambdaAt(selectMany, 1) is not { } collection
            || ParameterOf(collection, model, cancellationToken) is not { } parameter
            || collection.Body is not ExpressionSyntax body
            || model.GetOperation(PredicateTranslator.StripParentheses(body), cancellationToken) is not { } read)
        {
            return (null, null, null);
        }

        static IOperation Unwrapped(IOperation operation)
        {
            while (operation is IConversionOperation conversion)
            {
                operation = conversion.Operand;
            }

            return operation;
        }

        read = Unwrapped(read);
        var kind = "Inner";
        if (read is IInvocationOperation { TargetMethod: { Name: "DefaultIfEmpty", Parameters.Length: 1 } method } defaultIfEmpty
            && method.ContainingType.ToDisplayString() is KnownTypes.Enumerable or KnownTypes.Queryable)
        {
            kind = "Left";
            read = Unwrapped(defaultIfEmpty.Arguments[0].Value);
        }

        // OrderBy, ThenBy, Skip and Take on the collection, innermost first.
        var operators = new List<IInvocationOperation>();
        while (read is IInvocationOperation { TargetMethod: { Parameters.Length: 2 } pagingMethod } pagingCall
            && pagingMethod.ContainingType.ToDisplayString() is KnownTypes.Enumerable or KnownTypes.Queryable
            && (pagingMethod.Name is "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending"
                || pagingMethod.Name is "Skip" or "Take" && pagingMethod.Parameters[1].Type.SpecialType == SpecialType.System_Int32))
        {
            operators.Insert(0, pagingCall);
            read = Unwrapped(pagingCall.Arguments[0].Value);
        }

        // The Where calls on the collection, innermost first.
        var conditions = new List<LambdaExpressionSyntax>();
        while (read is IInvocationOperation { TargetMethod: { Name: "Where", Parameters.Length: 2 } where } call
            && where.ContainingType.ToDisplayString() is KnownTypes.Enumerable or KnownTypes.Queryable
            && where.Parameters[1].Type is INamedTypeSymbol whereType
            && (whereType.Name == "Expression" ? whereType.TypeArguments[0] : whereType) is INamedTypeSymbol { TypeArguments.Length: 2 }
            && StripLambda(call.Arguments[1].Value.Syntax) is { } condition)
        {
            conditions.Insert(0, condition);
            read = Unwrapped(call.Arguments[0].Value);
        }

        var parameters = new Dictionary<IParameterSymbol, IReadOnlyList<Alias>>(SymbolEqualityComparer.Default) { [parameter] = aliases };
        var path = JoinPathPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        INamedTypeSymbol inner;
        string? navigationPath = null;
        string? innerSet = null;
        if (Alias.Resolve(read, parameters) is { IsColumn: false, Rest.Count: > 0 } navigation
            && EntityShapeBuilder.IsCollectionNavigation(navigation.Rest[navigation.Rest.Count - 1].Type)
            && navigation.Rest.Take(navigation.Rest.Count - 1).All(static p => !EntityShapeBuilder.IsCollectionNavigation(p.Type) && EntityShapeBuilder.NavigationTarget(p.Type) is not null)
            && EntityShapeBuilder.NavigationTarget(navigation.Rest[navigation.Rest.Count - 1].Type) is { } element)
        {
            (inner, navigationPath) = (element, navigation.Path);
        }
        else if (read.Type is INamedTypeSymbol { TypeArguments.Length: 1 } setType && IsDbSet(setType)
            && setType.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Class } entity
            && !ReadsParameter(read.Syntax, parameter, model, cancellationToken))
        {
            var writer = new CapturedValueWriter(model, parameter, cancellationToken);
            try
            {
                (inner, innerSet) = (entity, writer.ResolveCaptures(writer.Write((ExpressionSyntax)read.Syntax), body));
            }
            catch (TranslationException exception)
            {
                return (null, null, exception.Diagnostic);
            }
        }
        else
        {
            return (null, null, JoinDiagnostic(collection.Body, ReasonSelectManyRow));
        }

        // A condition that reads the row, a correlated one, names its properties one level out, such as "^Rating".
        PredicateModel? predicate = null;
        if (conditions.Count > 0)
        {
            var correlated = conditions.Any(c => ReadsParameter(c, parameter, model, cancellationToken));

            var slots = new List<string>();
            string? template = null;
            try
            {
                foreach (var condition in conditions)
                {
                    var translated = correlated
                        ? PredicateTranslator.TranslateCorrelatedPredicate(condition, parameter, model, slots, cancellationToken)
                        : PredicateTranslator.TranslateElementPredicate(condition, model, slots, cancellationToken);

                    // The row's members are named by what they stand for, such as "^$0.Name" for x.b.Name of a pair.
                    if (correlated && !IsQueriedEntity(aliases))
                    {
                        if (OuterNamesThrough(translated, aliases) is not { } renamed)
                        {
                            return (null, null, JoinDiagnostic(collection.Body, ReasonSelectManyCorrelated));
                        }

                        translated = renamed;
                    }

                    template = template is null ? translated : $"new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.AndTemplate({template}, {translated})";
                }
            }
            catch (TranslationException exception)
            {
                return (null, null, exception.Diagnostic);
            }

            var resolver = new CapturedValueWriter(model, parameter, cancellationToken);
            predicate = new PredicateModel(
                template!, slots.Select(s => resolver.ResolveCaptures(s, body)).ToEquatableArray(), ReadsBody: false, ReadsCaptures: slots.Count > 0);
        }

        ProjectionModel projection;
        IReadOnlyList<Alias> resultAliases;
        if (LambdaAt(selectMany, 2) is { } result)
        {
            var (translated, translatedAliases, diagnostic) = ProjectionTranslator.Translate(
                result, [aliases, Alias.At(path, inner)], model, location, cancellationToken);
            if (translated is null)
            {
                return (null, null, diagnostic);
            }

            (projection, resultAliases) = (translated, translatedAliases ?? []);
        }
        else
        {
            // Without a result selector, each result is the joined entity.
            var shape = EntityShapeBuilder.Build(inner, model.Compilation, location);
            projection = new ProjectionModel(
                EquatableArray<string>.Empty,
                new[] { path }.ToEquatableArray(),
                $"static (reader, ordinals, entities) => (({EntityDiscovery.TypeName(inner)})entities[0]!)",
                new[] { shape }.ToEquatableArray());
            resultAliases = Alias.At(path, inner);
        }

        var (orderings, skip, take, pagingDiagnostic) = TranslatePaging(operators, inner, parameter, body, model, cancellationToken);
        if (pagingDiagnostic is not null)
        {
            return (null, null, pagingDiagnostic);
        }

        var join = new JoinModel([], [], EntityDiscovery.TypeName(inner), kind, navigationPath, innerSet, orderings.ToEquatableArray(), skip, take);
        return (new JoinTranslation(join, projection, resultAliases), predicate, null);
    }

    // Whether a parameter stands for the queried entity itself, not a projection of it or a joined one.
    private static bool IsQueriedEntity(IReadOnlyList<Alias> aliases)
        => aliases.Count == 1 && aliases[0] is { MemberPath: "", Path: "", IsEntity: true };

    /// <summary>
    /// The orderings and paging of a <c>SelectMany</c>'s collection: <c>OrderBy</c>, then <c>ThenBy</c>, then <c>Skip</c>
    /// and <c>Take</c>, each optional, with C# that computes each count from the collection selector's captures.
    /// </summary>
    private static (List<CollectionOrderingModel> Orderings, string? Skip, string? Take, DiagnosticInfo? Diagnostic) TranslatePaging(
        List<IInvocationOperation> operators, INamedTypeSymbol inner, IParameterSymbol parameter, ExpressionSyntax body, SemanticModel model, CancellationToken cancellationToken)
    {
        var orderings = new List<CollectionOrderingModel>();
        string? skip = null;
        string? take = null;
        var writer = new CapturedValueWriter(model, parameter, cancellationToken);
        try
        {
            foreach (var call in operators)
            {
                var argument = call.Arguments[1].Value.Syntax;
                var name = call.TargetMethod.Name;
                switch (name)
                {
                    case "OrderBy" or "OrderByDescending" when orderings.Count == 0 && skip is null && take is null:
                    case "ThenBy" or "ThenByDescending" when orderings.Count > 0 && skip is null && take is null:
                        if (StripLambda(argument) is not { } key
                            || ProjectionTranslator.TranslatePropertyPath(key, inner, model, cancellationToken) is not { } path)
                        {
                            return (orderings, null, null, JoinDiagnostic(argument, ReasonSelectManyOrdering));
                        }

                        orderings.Add(new CollectionOrderingModel(path, name.EndsWith("Descending", StringComparison.Ordinal)));
                        break;
                    case "Skip" when skip is null && take is null:
                        skip = writer.ResolveCaptures(writer.Write((ExpressionSyntax)argument), body);
                        break;
                    case "Take" when take is null:
                        take = writer.ResolveCaptures(writer.Write((ExpressionSyntax)argument), body);
                        break;
                    default:
                        return (orderings, null, null, JoinDiagnostic(call.Syntax, ReasonSelectManyOperators));
                }
            }
        }
        catch (TranslationException exception)
        {
            return (orderings, null, null, exception.Diagnostic);
        }

        return (orderings, skip, take, null);
    }

    private static LambdaExpressionSyntax? StripLambda(SyntaxNode syntax)
    {
        while (syntax is ParenthesizedExpressionSyntax parenthesized)
        {
            syntax = parenthesized.Expression;
        }

        return syntax as LambdaExpressionSyntax;
    }

    // Whether a node reads the lambda parameter.
    private static bool ReadsParameter(SyntaxNode node, IParameterSymbol parameter, SemanticModel model, CancellationToken cancellationToken)
        => node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(identifier => SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier, cancellationToken).Symbol, parameter));

    private const string JoinPathPrefix = "$";

    private static DiagnosticInfo JoinDiagnostic(SyntaxNode syntax, string reason)
        => DiagnosticInfo.Create(DiagnosticDescriptors.JoinNotSupported, LocationInfo.From(syntax.GetLocation()), syntax.ToString(), reason);

    private static LambdaExpressionSyntax? LambdaAt(IInvocationOperation invocation, int ordinal)
    {
        var syntax = invocation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == ordinal)?.Value.Syntax;
        while (syntax is ParenthesizedExpressionSyntax parenthesized)
        {
            syntax = parenthesized.Expression;
        }

        return syntax as LambdaExpressionSyntax;
    }

    /// <summary>
    /// The paths a key selector reads, one per key part: a column, or an anonymous type of columns. Outer keys can read
    /// through reference navigations; inner keys are properties of the inner entity itself, which its join reads.
    /// </summary>
    private static List<string>? KeyPaths(
        LambdaExpressionSyntax lambda, IReadOnlyList<Alias> aliases, bool innerSide, SemanticModel model, CancellationToken cancellationToken)
    {
        if (ParameterOf(lambda, model, cancellationToken) is not { } parameter
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return null;
        }

        var parameters = new Dictionary<IParameterSymbol, IReadOnlyList<Alias>>(SymbolEqualityComparer.Default) { [parameter] = aliases };
        var parts = operation is IAnonymousObjectCreationOperation anonymous
            ? anonymous.Initializers.Select(static i => (i as ISimpleAssignmentOperation)?.Value)
            : [operation];

        var paths = new List<string>();
        foreach (var part in parts)
        {
            var value = part;
            while (value is IConversionOperation conversion)
            {
                value = conversion.Operand;
            }

            if (value is null || Alias.Resolve(value, parameters) is not { } path || ColumnOf(path) is not var (column, _)
                || innerSide && (path.IsColumn || path.Rest.Count != 1))
            {
                return null;
            }

            paths.Add(column);
        }

        return paths;
    }

    /// <summary>The column path a resolved member chain reads and its type, or null when it reads an entity or past a column.</summary>
    internal static (string Path, ITypeSymbol Type)? ColumnOf(AliasedPath path)
    {
        if (path.Column is { } column)
        {
            return (path.Prefix, column.Type);
        }

        if (path.ScalarType is { } scalar)
        {
            return (path.Prefix, scalar);
        }

        var rest = path.Rest;
        if (rest.Count == 0 || !EntityShapeBuilder.IsReadableScalar(rest[rest.Count - 1].Type))
        {
            return null;
        }

        for (var i = 0; i < rest.Count - 1; i++)
        {
            if (EntityShapeBuilder.IsCollectionNavigation(rest[i].Type) || EntityShapeBuilder.NavigationTarget(rest[i].Type) is null)
            {
                return null;
            }
        }

        return (path.Path, rest[rest.Count - 1].Type);
    }

    private static IParameterSymbol? ParameterOf(LambdaExpressionSyntax lambda, SemanticModel model, CancellationToken cancellationToken)
    {
        var syntax = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Parameter,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized => parenthesized.ParameterList.Parameters[0],
            _ => null,
        };

        return syntax is null ? null : model.GetDeclaredSymbol(syntax, cancellationToken);
    }

    /// <summary>
    /// Whether the inner sequence of a join is a set of the context, through filters and tracking operators and local
    /// variables, which the runtime reads the inner query from.
    /// </summary>
    private static bool IsFilteredSet(IOperation? source, SemanticModel model, CancellationToken cancellationToken)
    {
        for (var steps = 0; source is not null && steps < 64; steps++)
        {
            switch (source)
            {
                case IConversionOperation conversion:
                    source = conversion.Operand;
                    break;
                case IInvocationOperation invocation when IsDbSet(invocation.Type!):
                    return true;

                // SQL of FromSql, which only a set has, is the inner query's root.
                case IInvocationOperation invocation when GetFamily(invocation.TargetMethod.ContainingType) == Family.Relational
                    && invocation.TargetMethod.Name is "FromSql" or "FromSqlInterpolated" or "FromSqlRaw":
                    return true;
                case IInvocationOperation invocation:
                    var method = invocation.TargetMethod;
                    var family = GetFamily(method.ContainingType);
                    var filters = family == Family.Queryable && method.Name == "Where" && IsPredicate(method.Parameters[1].Type)
                        || family == Family.KetPsi && method.Name == WhereIfMethod
                        || family == Family.EntityFramework
                            && method.Name is "AsNoTracking" or "AsTracking" or "AsNoTrackingWithIdentityResolution" or "IgnoreQueryFilters";
                    if (!filters)
                    {
                        return false;
                    }

                    source = GetSource(invocation);
                    break;
                case ILocalReferenceOperation local:
                    source = local.Local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is VariableDeclaratorSyntax
                        {
                            Initializer.Value: { } value,
                        } && value.SyntaxTree == model.SyntaxTree
                        ? model.GetOperation(value, cancellationToken)
                        : null;
                    break;
                default:
                    return source.Type is { } type && IsDbSet(type);
            }
        }

        return false;
    }

    private sealed partial class SiteBuilder
    {
        /// <summary>A <c>Join</c> of the entity query, whose own parameter is the queried entity.</summary>
        public CallSite JoinOnEntity() => JoinOn(Alias.At("", elementSymbol), index: 0);

        /// <summary>A <c>SelectMany</c> over the entity query's rows.</summary>
        public CallSite SelectManyOnEntity() => SelectManyOnRow(Alias.At("", elementSymbol), index: 0);

        /// <summary>A <c>GroupJoin</c> of the entity query.</summary>
        public CallSite GroupJoinOnEntity() => GroupJoinOn(Alias.At("", elementSymbol), index: 0);

        public LocationInfo Location => location;

        /// <summary>A <c>GroupJoin</c> whose outer parameter stands for <paramref name="outer"/>, as the chain's join number <paramref name="index"/>.</summary>
        public CallSite GroupJoinOn(IReadOnlyList<Alias> outer, int index)
        {
            foreach (var ordinal in new[] { 2, 3, 4 })
            {
                if (RequireLambda(ordinal) is (null, { } lambdaDiagnostic))
                {
                    return Failed(lambdaDiagnostic);
                }
            }

            var (translation, diagnostic) = TranslateGroupJoin(operation, outer, index, semanticModel, cancellationToken);
            if (translation is not { } groupJoin)
            {
                // A result selector that reads the group's rows rather than the group selects from the outer entity.
                if (index == 0 && projectedFrom is null
                    && TranslateGroupJoinSelect(operation, elementSymbol, semanticModel, location, cancellationToken) is var (selected, _, selectDiagnostic))
                {
                    return selected is null
                        ? Failed(selectDiagnostic ?? diagnostic!)
                        : new CallSite(
                            _elementType,
                            location,
                            OperatorKind.Select,
                            IsAsync: false,
                            HasPredicate: false,
                            Diagnostic: null,
                            Entity: elementSymbol.TypeKind == TypeKind.Class ? EntityShapeBuilder.Build(elementSymbol, semanticModel.Compilation, location) : null,
                            Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                            Signature: GetGenericSignature(operation.TargetMethod),
                            Projection: selected);
                }

                return diagnostic is null ? Unsupported() : Failed(diagnostic);
            }

            return new CallSite(
                _elementType,
                location,
                OperatorKind.GroupJoin,
                IsAsync: false,
                HasPredicate: false,
                Diagnostic: null,
                Entity: projectedFrom is null && elementSymbol.TypeKind == TypeKind.Class
                    ? EntityShapeBuilder.Build(elementSymbol, semanticModel.Compilation, location)
                    : null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: GetGenericSignature(operation.TargetMethod),
                ProjectedFrom: projectedFrom,
                Join: groupJoin.Join);
        }

        /// <summary>
        /// <c>SelectMany</c> over the row, whose parameter stands for <paramref name="aliases"/>: a collection navigation
        /// or another set, as the chain's join number <paramref name="index"/>.
        /// </summary>
        public CallSite SelectManyOnRow(IReadOnlyList<Alias> aliases, int index)
        {
            foreach (var ordinal in operation.TargetMethod.Parameters.Length == 3 ? new[] { 1, 2 } : [1])
            {
                if (RequireLambda(ordinal) is (null, { } lambdaDiagnostic))
                {
                    return Failed(lambdaDiagnostic);
                }
            }

            var (translation, predicate, diagnostic) = TranslateRowSelectMany(operation, aliases, index, semanticModel, location, cancellationToken);
            if (translation is not { } join)
            {
                return diagnostic is null ? Unsupported() : Failed(diagnostic);
            }

            return new CallSite(
                _elementType,
                location,
                OperatorKind.SelectMany,
                IsAsync: false,
                HasPredicate: false,
                Diagnostic: null,
                Entity: projectedFrom is null && elementSymbol.TypeKind == TypeKind.Class
                    ? EntityShapeBuilder.Build(elementSymbol, semanticModel.Compilation, location)
                    : null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Predicate: predicate,
                Signature: GetGenericSignature(operation.TargetMethod),
                Projection: join.Projection,
                ProjectedFrom: projectedFrom,
                Join: join.Join);
        }

        /// <summary>The <c>SelectMany</c> over the groups of a <c>GroupJoin</c>, whose members are <paramref name="aliases"/>.</summary>
        public CallSite SelectManyOn(IReadOnlyList<Alias> aliases, int index)
        {
            foreach (var ordinal in new[] { 1, 2 })
            {
                if (RequireLambda(ordinal) is (null, { } lambdaDiagnostic))
                {
                    return Failed(lambdaDiagnostic);
                }
            }

            var (translation, diagnostic) = TranslateSelectMany(operation, aliases, index, semanticModel, location, cancellationToken);
            if (translation is not { } join)
            {
                return diagnostic is null ? Unsupported() : Failed(diagnostic);
            }

            return new CallSite(
                _elementType,
                location,
                OperatorKind.SelectMany,
                IsAsync: false,
                HasPredicate: false,
                Diagnostic: null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: GetGenericSignature(operation.TargetMethod),
                Projection: join.Projection,
                ProjectedFrom: projectedFrom,
                Join: join.Join);
        }

        /// <summary>A <c>Join</c> whose outer parameter stands for <paramref name="outer"/>, as the chain's join number <paramref name="index"/>.</summary>
        public CallSite JoinOn(IReadOnlyList<Alias> outer, int index)
        {
            foreach (var ordinal in new[] { 2, 3, 4 })
            {
                if (RequireLambda(ordinal) is (null, { } lambdaDiagnostic))
                {
                    return Failed(lambdaDiagnostic);
                }
            }

            var (translation, diagnostic) = TranslateJoin(operation, outer, index, semanticModel, location, cancellationToken);
            if (translation is not { } join)
            {
                return diagnostic is null ? Unsupported() : Failed(diagnostic);
            }

            return new CallSite(
                _elementType,
                location,
                OperatorKind.Join,
                IsAsync: false,
                HasPredicate: false,
                Diagnostic: null,
                Entity: projectedFrom is null && elementSymbol.TypeKind == TypeKind.Class
                    ? EntityShapeBuilder.Build(elementSymbol, semanticModel.Compilation, location)
                    : null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Signature: GetGenericSignature(operation.TargetMethod),
                Projection: join.Projection,
                ProjectedFrom: projectedFrom,
                Join: join.Join);
        }

        /// <summary>
        /// <c>Where</c>, an ordering, <c>Select</c> or a terminal with a predicate on a projection, reading its members
        /// through what they stand for, so the predicate, the key and the selected paths are the queried entity's and the
        /// joined ones'.
        /// </summary>
        public CallSite OnAliases(OperatorKind kind, IReadOnlyList<Alias> aliases, bool hasPredicate = false, bool isAsync = false)
        {
            var (lambda, lambdaDiagnostic) = RequireLambda(1);
            if (lambdaDiagnostic is not null)
            {
                return Failed(lambdaDiagnostic);
            }

            if (lambda is null || ParameterOf(lambda, semanticModel, cancellationToken) is not { } parameter)
            {
                return Unsupported();
            }

            var parameters = new Dictionary<IParameterSymbol, IReadOnlyList<Alias>>(SymbolEqualityComparer.Default) { [parameter] = aliases };
            PredicateModel? predicate = null;
            string? orderProperty = null;
            ProjectionModel? projection = null;
            switch (kind)
            {
                case var _ when hasPredicate || kind == OperatorKind.Where:
                    // A column, or a joined entity itself, which a left join's null check reads through its key.
                    PredicateOperand? Operand(ExpressionSyntax node)
                        => semanticModel.GetOperation(node, cancellationToken) is not { } read || Alias.Resolve(read, parameters) is not { } path
                            ? null
                            : ColumnOf(path) is var (column, type)
                                ? new PredicateOperand(column, type)
                                : path is { IsColumn: false, Rest.Count: 0, IsThroughJoin: true }
                                    ? new PredicateOperand(path.Prefix, path.Owner)
                                    : null;

                    var (translated, predicateDiagnostic) = PredicateTranslator.Translate(lambda, semanticModel, cancellationToken, operands: Operand);
                    if (translated is null)
                    {
                        return Failed(predicateDiagnostic!);
                    }

                    predicate = translated;
                    break;

                case OperatorKind.Select:
                    var (selected, _, projectionDiagnostic) = ProjectionTranslator.Translate(lambda, [aliases], semanticModel, location, cancellationToken);
                    if (selected is null)
                    {
                        return Failed(projectionDiagnostic!);
                    }

                    projection = selected;
                    break;

                default:
                    var key = lambda.Body is ExpressionSyntax body ? semanticModel.GetOperation(body, cancellationToken) : null;
                    while (key is IConversionOperation conversion)
                    {
                        key = conversion.Operand;
                    }

                    if (key is null || Alias.Resolve(key, parameters) is not { } keyPath || ColumnOf(keyPath) is not var (keyColumn, _))
                    {
                        var node = lambda.Body as ExpressionSyntax ?? (SyntaxNode)lambda;
                        return Failed(DiagnosticInfo.Create(
                            DiagnosticDescriptors.OrderKeyNotSupported, LocationInfo.From(node.GetLocation()), node.ToString()));
                    }

                    orderProperty = keyColumn;
                    break;
            }

            return new CallSite(
                _elementType,
                location,
                kind,
                isAsync,
                hasPredicate,
                Diagnostic: null,
                Interception: semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
                Predicate: predicate,
                Signature: GetGenericSignature(operation.TargetMethod),
                OrderProperty: orderProperty,
                UsesDecimalOperators: predicate is not null && DecimalOperators.AreUsedIn(lambda, semanticModel, cancellationToken),
                Projection: projection,
                ProjectedFrom: projectedFrom);
        }
    }
}

/// <summary>A translated <c>GroupJoin</c>: its keys, and what its result's members stand for, its group included.</summary>
internal readonly record struct GroupJoinTranslation(JoinModel Join, IReadOnlyList<Alias> Aliases);

/// <summary>A translated <c>Join</c>: its keys, its result selector, and what the result's members stand for.</summary>
internal readonly record struct JoinTranslation(JoinModel Join, ProjectionModel Projection, IReadOnlyList<Alias> Aliases);
