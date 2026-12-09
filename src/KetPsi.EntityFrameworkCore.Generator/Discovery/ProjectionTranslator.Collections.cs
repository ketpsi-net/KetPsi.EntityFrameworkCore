using System.Globalization;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Collections a projection selects, such as <c>x.Posts</c> or
/// <c>x.Posts.Where(p =&gt; p.IsPublic).OrderBy(p =&gt; p.Title).Select(p =&gt; p.Title).ToList()</c>: each becomes a
/// <c>CollectionProjection</c> the runtime loads with one more statement, by the keys of the rows' parents.
/// </summary>
/// <remarks>
/// The reader of a projection with collections reads the row into locals and returns what builds the result, which
/// the runtime calls once the collections are loaded; each collection's elements reach it as a <c>List&lt;T&gt;</c>
/// after the entities.
/// </remarks>
internal sealed partial class ProjectionTranslator
{
    public const string BuildHelper = "Build";
    public const string CollectionHelper = "Collection";
    public const string SetCollectionHelper = "SetCollection";
    public const string ItemsHelper = "Items";
    public const string NoValueHelper = "NoValue";
    public const string CollectionLocal = "__kpcollection";
    private const string PrimitiveValue = "<value>";

    private const string Infrastructure = "global::KetPsi.EntityFrameworkCore.Infrastructure";
    private const string Templates = Infrastructure + ".Templates";

    // The name the rows of a group read the value its element selector computes by, as the runtime knows it.
    private const string GroupElementName = "<element>";
    private const string ReasonCollectionShape =
        "a projected collection is the navigation itself, or Where, OrderBy, ThenBy and one Select on it, optionally followed by ToList() or ToArray()";
    private const string ReasonCollectionOuterRow =
        "the lambdas of a projected collection cannot read the projected row yet; use the collection's own elements";
    private const string ReasonCollectionOrder =
        "a projected collection is ordered by a property of its elements, or one through reference navigations";
    private const string ReasonGroupRowsShape =
        "the rows of a group are read with Where, OrderBy, ThenBy, one Select, Skip and Take on it, ending in ToList(), ToArray(), " +
        "First(), FirstOrDefault(), Last(), LastOrDefault(), ElementAt(n) or ElementAtOrDefault(n)";
    private const string ReasonGroupRowsLast =
        "Last reads the group's last row in an order, before any paging, such as g.OrderBy(x => x.Id).Last()";
    private const string ReasonGroupRowsElement =
        "with an element selector, the rows of a group are filtered, ordered and selected by the element or its members " +
        "when it selects columns, such as GroupBy(x => x.Key, x => x.Name) or GroupBy(x => x.Key, x => new { x.Name, x.Price }), " +
        "and filtered, ordered and selected by the element when it computes one value from the grouped entity's own columns, such as GroupBy(x => x.Key, x => x.Price * factor)";
    private const string ReasonCollectionSet =
        "a projected collection of an entity set first matches its keys with the queried entity's, such as db.Posts.Where(p => p.BlogId == b.Id), or is the group of a GroupJoin over a whole set";
    private const string ReasonCollectionType = "end the projected collection with ToList() or ToArray() to give it this type";
    private const string ReasonCollectionCreate =
        "the navigation's collection type cannot be created; declare it as List<T>, HashSet<T> or an interface they implement";

    // The construction of each collection the projection selects.
    private readonly List<string> _collections = [];

    // With collections: what the reader reads from the row, in order, which the result is built from later.
    private readonly List<string> _hoisted = [];
    private bool _deferred;

    // Whether this translates the Select of a projected collection's elements, which can't select collections.
    private bool _isElement;

    private static string CollectionIndexPlaceholder(int index) => "__kpcollectionindex" + index.ToString(CultureInfo.InvariantCulture) + "_";

    /// <summary>
    /// A collection navigation of the queried entity, with the operators on it, as a projection selects it; null for
    /// any other expression, and for one an operator after it continues.
    /// </summary>
    /// <exception cref="TranslationException">The collection's operators cannot be translated.</exception>
    private string? ProjectedCollection(IOperation operation)
    {
        if (!AllowsValues || operation.Syntax is not ExpressionSyntax expression || operation.Type is not { } type || IsContinued(expression))
        {
            return null;
        }

        // The calls on the navigation, first to last.
        var calls = new List<IInvocationOperation>();
        var source = operation;
        while (source is IInvocationOperation invocation && (IsEnumerable(invocation.TargetMethod) || IsQueryable(invocation.TargetMethod)) && invocation.Arguments.Length > 0)
        {
            calls.Insert(0, invocation);
            source = Unwrapped(invocation.Arguments[0].Value);
        }

        // The rows of an entity set matched to the row by key, or the group of a GroupJoin.
        if (SetOf(source, calls, expression) is var (setElement, setHead))
        {
            return CollectionOf(expression, type, calls, setElement, Alias.At("", setElement), primitive: null, $"{SetCollectionHelper}({setHead}");
        }

        if (calls.Exists(static c => IsQueryable(c.TargetMethod))
            || source is not IPropertyReferenceOperation || MemberPath(source) is not { IsColumn: false, Rest.Count: > 0 } path)
        {
            return null;
        }

        // A primitive collection, such as x.Labels, is read whole from its column; with operators, its elements are rows.
        var collectionProperty = path.Rest[path.Rest.Count - 1];
        var primitive = EntityShapeBuilder.PrimitiveElement(collectionProperty.Type);
        if (primitive is null
            ? !EntityShapeBuilder.IsCollectionNavigation(collectionProperty.Type)
            : calls.Count == 0 || !calls.TrueForAll(static c => c.TargetMethod.Name is "Where" or "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" or "Select" or "ToList" or "ToArray"))
        {
            return null;
        }

        for (var i = 0; i < path.Rest.Count - 1; i++)
        {
            if (EntityShapeBuilder.IsCollectionNavigation(path.Rest[i].Type) || EntityShapeBuilder.NavigationTarget(path.Rest[i].Type) is null)
            {
                return null;
            }
        }

        // A primitive element is read as the value of its row, named <value>.
        var element = primitive is null ? EntityShapeBuilder.NavigationTarget(collectionProperty.Type)! : collectionProperty.ContainingType;
        var elementAliases = primitive is null ? Alias.At("", element) : [new Alias("", PrimitiveValue, element, ScalarType: primitive)];
        var navigationPath = string.Join(".", path.RestNames);
        return CollectionOf(expression, type, calls, element, elementAliases, primitive, $"{CollectionHelper}(\"{navigationPath}\"");
    }

    /// <summary>
    /// The collection a projection selects of <paramref name="element"/>, with the operators <paramref name="calls"/>
    /// on it, created by the helper call <paramref name="head"/> and the arguments that follow its first ones.
    /// </summary>
    private string CollectionOf(
        ExpressionSyntax expression,
        ITypeSymbol type,
        List<IInvocationOperation> calls,
        INamedTypeSymbol element,
        IReadOnlyList<Alias> elementAliases,
        ITypeSymbol? primitive,
        string head)
    {
        foreach (var call in calls)
        {
            foreach (var argument in call.Arguments.Skip(1))
            {
                if (argument.Syntax.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                    .Any(name => SymbolEqualityComparer.Default.Equals(_model.GetSymbolInfo(name, _cancellationToken).Symbol, _parameter)))
                {
                    throw Fail(argument.Syntax, ReasonCollectionOuterRow);
                }
            }
        }

        var slots = new List<string>();
        string? predicate = null;
        var orderings = new List<string>();
        LambdaExpressionSyntax? selector = null;
        ITypeSymbol? selected = null;
        var stage = 0;
        foreach (var call in calls)
        {
            var lambda = call.Arguments.Length == 2 ? LambdaOf(call.Arguments[1].Value) : null;
            switch (call.TargetMethod.Name)
            {
                case "Where" when stage == 0 && lambda is not null && IsElementLambda(call):
                    var condition = PredicateTranslator.TranslateElementPredicate(lambda, _model, slots, _cancellationToken);
                    predicate = predicate is null ? condition : $"new {Templates}.AndTemplate({predicate}, {condition})";
                    break;
                case "OrderBy" or "OrderByDescending" when stage == 0 && lambda is not null:
                    orderings.Clear();
                    orderings.Add(Ordering(lambda, element, call.TargetMethod.Name == "OrderByDescending", primitive is not null));
                    break;
                case "ThenBy" or "ThenByDescending" when stage == 0 && lambda is not null && orderings.Count > 0:
                    orderings.Add(Ordering(lambda, element, call.TargetMethod.Name == "ThenByDescending", primitive is not null));
                    break;
                case "Select" when stage == 0 && lambda is not null && IsElementLambda(call):
                    (selector, selected, stage) = (lambda, call.TargetMethod.TypeArguments[1], 1);
                    break;
                case "ToList" or "ToArray" when stage < 2 && call.Arguments.Length == 1:
                    stage = 2;
                    break;
                default:
                    throw Fail(call.Syntax, ReasonCollectionShape);
            }
        }

        ClaimSlotCaptures(slots, firstSlot: 0);
        var (propertyNames, entityPaths, reader) = selector is not null ? ProjectedElement(selector, elementAliases, selected!)
            : primitive is not null ? PrimitiveElement(primitive, element, expression)
            : EntityElement(element, expression);

        var index = _collections.Count;
        _collections.Add(
            $"{head}, {predicate ?? "null"}, {ObjectArray(slots)}, " +
            $"{(orderings.Count == 0 ? $"global::System.Array.Empty<{Infrastructure}.CollectionOrdering>()" : $"new {Infrastructure}.CollectionOrdering[] {{ {string.Join(", ", orderings)} }}")}, " +
            $"{StringArray(propertyNames)}, {StringArray(entityPaths)}, {reader})");

        var items = Hoist($"{ItemsHelper}({Entities}[{CollectionIndexPlaceholder(index)}], {CollectionLocal}{index.ToString(CultureInfo.InvariantCulture)})");
        return Converted(items, type, calls.Count == 0 ? element : null, expression);
    }

    /// <summary>
    /// The rows of the group a <c>Select</c> on groups reads, such as <c>g.ToList()</c>,
    /// <c>g.OrderBy(x =&gt; x.Name).Select(x =&gt; x.Name).ToList()</c> or <c>g.OrderBy(x =&gt; x.Id).First()</c>: a
    /// collection of the grouped entity the runtime loads after the groups, matched to them by key, as EF Core joins
    /// them; null for any other expression.
    /// </summary>
    /// <exception cref="TranslationException">The operators on the group cannot be translated.</exception>
    private string? GroupRows(IInvocationOperation operation, IReadOnlyList<IPropertySymbol>? member = null, IOperation? memberRead = null)
    {
        if (_group is not { } group || !group.Element.IsEntity && group.Element.Selector is null
            || operation.Syntax is not ExpressionSyntax expression || operation.Type is not { } type || IsContinued(expression))
        {
            return null;
        }

        var calls = new List<IInvocationOperation>();
        IOperation source = operation;
        while (source is IInvocationOperation invocation && IsEnumerable(invocation.TargetMethod) && invocation.Arguments.Length > 0)
        {
            calls.Insert(0, invocation);
            source = Unwrapped(invocation.Arguments[0].Value);
        }

        if (source is not IParameterReferenceOperation { Parameter: var parameter } || !SymbolEqualityComparer.Default.Equals(parameter, _groupParameter)
            || calls.Count == 0)
        {
            return null;
        }

        // First and FirstOrDefault read the first row of the group in its order, Last and LastOrDefault the first in the
        // reverse order, and ElementAt the one at its index; a group always has one, unless a Where or paging before
        // them left none, when the value is the default, as EF Core's left join reads it.
        var last = calls[calls.Count - 1];
        var first = last is { TargetMethod.Name: "First" or "FirstOrDefault" or "Last" or "LastOrDefault", Arguments.Length: 1 }
            || last is { TargetMethod.Name: "ElementAt" or "ElementAtOrDefault", Arguments.Length: 2 } && last.TargetMethod.Parameters[last.TargetMethod.Parameters.Length - 1].Type.SpecialType == SpecialType.System_Int32;
        var reversed = last.TargetMethod.Name is "Last" or "LastOrDefault";
        var skipCode = last.TargetMethod.Name is "ElementAt" or "ElementAtOrDefault" ? ValueCode((ExpressionSyntax)last.Arguments[1].Value.Syntax) : null;
        if (first)
        {
            calls.RemoveAt(calls.Count - 1);
        }
        else if (last.TargetMethod.Name is not ("ToList" or "ToArray"))
        {
            return null;
        }

        foreach (var call in calls)
        {
            foreach (var argument in call.Arguments.Skip(1))
            {
                if (argument.Syntax.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                    .Any(name => _model.GetSymbolInfo(name, _cancellationToken).Symbol is IParameterSymbol read && IsGroupParameter(read)))
                {
                    throw Fail(argument.Syntax, ReasonCollectionOuterRow);
                }
            }
        }

        // With an element selector, the rows are the entities it selects from, filtered, ordered and selected by what it
        // selects, as Where and Select after a Select read the projection's members.
        var element = group.Entity;
        var elementSelector = group.Element.IsEntity ? null : group.Element.Selector;
        var elementAliases = elementSelector is null ? null : ElementAliases(group.Element, element);
        var slots = new List<string>();

        // An element selector that computes one value, such as x => x.Price * 2, is compared as the database computes it.
        // One the GroupBy sends is read as a value of the rows, which Select reads too.
        var computedElement = group.Element.HasValue ? GroupElementTemplate
            : elementSelector is not null && elementAliases is null ? ComputedElement(elementSelector, slots) : null;
        var elementType = group.Element.HasValue ? ((INamedTypeSymbol)_groupParameter!.Type).TypeArguments[1] : null;
        if (elementType is not null)
        {
            elementAliases = [new Alias("", GroupElementName, element, ScalarType: elementType)];
        }

        string? predicate = null;
        var orderings = new List<string>();
        LambdaExpressionSyntax? selector = null;
        ITypeSymbol? selected = null;
        string? takeCode = null;
        var stage = 0;
        var paged = false;
        foreach (var call in calls)
        {
            var lambda = call.Arguments.Length == 2 ? LambdaOf(call.Arguments[1].Value) : null;
            var counted = call.Arguments.Length == 2 && call.TargetMethod.Parameters[call.TargetMethod.Parameters.Length - 1].Type.SpecialType == SpecialType.System_Int32;
            switch (call.TargetMethod.Name)
            {
                case "Where" when computedElement is not null && stage == 0 && !paged && lambda is not null && IsElementLambda(call):
                    var computed = PredicateTranslator.TranslateElementPredicate(lambda, _model, slots, _cancellationToken, ComputedOperand(lambda, computedElement));
                    predicate = predicate is null ? computed : $"new {Templates}.AndTemplate({predicate}, {computed})";
                    break;
                case "Where" or "Select" when elementSelector is not null && (elementAliases is null || lambda is null || !IsElementLambda(call)):
                    throw Fail(call.Syntax, ReasonGroupRowsElement);
                case "Where" when elementAliases is not null && stage == 0 && !paged:
                    var aliased = PredicateTranslator.TranslateElementPredicate(lambda!, _model, slots, _cancellationToken, AliasOperands(lambda!, elementAliases));
                    predicate = predicate is null ? aliased : $"new {Templates}.AndTemplate({predicate}, {aliased})";
                    break;
                case "Where" when stage == 0 && !paged && lambda is not null && IsElementLambda(call):
                    var condition = PredicateTranslator.TranslateElementPredicate(lambda, _model, slots, _cancellationToken);
                    predicate = predicate is null ? condition : $"new {Templates}.AndTemplate({predicate}, {condition})";
                    break;
                case "OrderBy" or "OrderByDescending" when stage == 0 && !paged && lambda is not null:
                    orderings.Clear();
                    orderings.Add(GroupOrdering(lambda, element, elementSelector, (call.TargetMethod.Name == "OrderByDescending") != reversed, computedElement));
                    break;
                case "ThenBy" or "ThenByDescending" when stage == 0 && !paged && lambda is not null && orderings.Count > 0:
                    orderings.Add(GroupOrdering(lambda, element, elementSelector, (call.TargetMethod.Name == "ThenByDescending") != reversed, computedElement));
                    break;
                case "Select" when stage == 0 && lambda is not null && IsElementLambda(call):
                    (selector, selected, stage) = (lambda, call.TargetMethod.TypeArguments[1], 1);
                    break;
                case "Skip" when counted && skipCode is null && takeCode is null && !reversed:
                    skipCode = ValueCode((ExpressionSyntax)call.Arguments[1].Value.Syntax);
                    paged = true;
                    break;
                case "Take" when counted && takeCode is null && !first:
                    takeCode = ValueCode((ExpressionSyntax)call.Arguments[1].Value.Syntax);
                    paged = true;
                    break;
                case "ToList" or "ToArray" when !first && stage < 2 && call.Arguments.Length == 1:
                    stage = 2;
                    break;
                default:
                    throw Fail(call.Syntax, ReasonGroupRowsShape);
            }
        }

        // A member read after the first row, g.First().Title, is read as that column alone, as EF Core reads it, so the
        // entity is neither loaded nor tracked.
        if (member is not null && (!first || selector is not null || elementSelector is not null))
        {
            return null;
        }

        // Last is First in the reverse order, which needs an order to reverse.
        if (reversed && orderings.Count == 0)
        {
            throw Fail(expression, ReasonGroupRowsLast);
        }

        ClaimSlotCaptures(slots, firstSlot: 0);
        var groupElement = elementSelector is null ? null : ((INamedTypeSymbol)_groupParameter!.Type).TypeArguments[1];
        var (propertyNames, entityPaths, reader) = member is not null ? MemberElement(element, member, memberRead!)
            : selector is not null
            ? elementAliases is not null ? ProjectedElement(selector, elementAliases, selected!) : ProjectedElement(selector, element, selected!)
            : elementType is not null ? ComputedValueElement(elementType, element, expression)
            : elementSelector is not null ? ProjectedElement(elementSelector, element, groupElement!)
            : EntityElement(element, expression);

        var index = _collections.Count;
        var path = first ? "<group:first>" : "<group>";
        var paging = (skipCode is null ? "" : $", skip: {skipCode}") + (takeCode is null ? "" : $", take: {takeCode}");
        _collections.Add(
            $"{CollectionHelper}(\"{path}\", {predicate ?? "null"}, {ObjectArray(slots)}, " +
            $"{(orderings.Count == 0 ? $"global::System.Array.Empty<{Infrastructure}.CollectionOrdering>()" : $"new {Infrastructure}.CollectionOrdering[] {{ {string.Join(", ", orderings)} }}")}, " +
            $"{StringArray(propertyNames)}, {StringArray(entityPaths)}, {reader}{paging})");

        var items = Hoist($"{ItemsHelper}({Entities}[{CollectionIndexPlaceholder(index)}], {CollectionLocal}{index.ToString(CultureInfo.InvariantCulture)})");
        if (!first)
        {
            return Converted(items, type, null, expression);
        }

        // A value-type member of a row that isn't there is a null EF Core can't read into it, as Nullable<T>.Value.
        var missing = memberRead?.Type is { IsValueType: true, OriginalDefinition.SpecialType: not SpecialType.System_Nullable_T }
            ? $"{NoValueHelper}<{memberRead.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>()"
            : "default!";
        return $"({items}.Count > 0 ? {items}[0] : {missing})";
    }

    /// <summary>
    /// A member of the first row of a group, such as <c>g.OrderBy(p =&gt; p.Id).First().Title</c>: the column the
    /// group's first row has, read like <c>g.OrderBy(p =&gt; p.Id).Select(p =&gt; p.Title).First()</c>; null for
    /// anything else.
    /// </summary>
    private string? FirstRowMember(IOperation operation)
    {
        var chain = new List<IPropertySymbol>();
        var read = operation;
        while (read is IPropertyReferenceOperation { Instance: { } instance, Property: { IsIndexer: false } property })
        {
            chain.Insert(0, property);
            read = instance;
        }

        return chain.Count > 0 && read is IInvocationOperation
            {
                TargetMethod.Name: "First" or "FirstOrDefault" or "Last" or "LastOrDefault" or "ElementAt" or "ElementAtOrDefault",
            } rows
            && EntityShapeBuilder.IsReadableScalar(chain[chain.Count - 1].Type)
                ? GroupRows(rows, chain, operation)
                : null;
    }

    // A column of the related entity, through its reference navigations, as the collection's element.
    private (List<string> PropertyNames, List<string> EntityPaths, string Reader) MemberElement(
        INamedTypeSymbol element, IReadOnlyList<IPropertySymbol> member, IOperation read)
    {
        var translator = new ProjectionTranslator(_model, [_parameter], [Alias.At("", element)], _location, _cancellationToken) { _isElement = true };
        var code = translator.Member(new AliasedPath("", element, [.. member], Column: null), read.Syntax, asNullable: false);
        return (translator._propertyPaths, [], $"static ({Reader}, {Ordinals}, {Entities}) => {code}");
    }

    // The value template of an element selector that computes one value over the grouped entity; null when it can't be
    // translated, or selects an object.
    private string? ComputedElement(LambdaExpressionSyntax elementSelector, List<string> slots)
    {
        if (ParameterOf(elementSelector) is not { } parameter || elementSelector.Body is not ExpressionSyntax body
            || _model.GetTypeInfo(body, _cancellationToken).Type is not { } type || !EntityShapeBuilder.IsReadableScalar(type)
            || CapturesVariables(elementSelector, parameter))
        {
            return null;
        }

        var count = slots.Count;
        try
        {
            return PredicateTranslator.TranslateProjectedValue(body, parameter, _model, slots, _cancellationToken);
        }
        catch (TranslationException)
        {
            slots.RemoveRange(count, slots.Count - count);
            return null;
        }
    }

    // Whether a lambda reads a variable from outside it, which the interceptors of the later calls don't capture.
    private bool CapturesVariables(LambdaExpressionSyntax lambda, IParameterSymbol parameter)
        => _model.AnalyzeDataFlow(lambda.Body) is { Succeeded: true } flow
            && flow.ReadInside.Any(symbol => !SymbolEqualityComparer.Default.Equals(symbol, parameter) && symbol is ILocalSymbol or IParameterSymbol);

    // The element of a condition on a group's rows, read as the computed value of the element selector.
    private Func<ExpressionSyntax, PredicateOperand?> ComputedOperand(LambdaExpressionSyntax lambda, string computed)
    {
        var parameter = ParameterOf(lambda);
        return node => parameter is not null && _model.GetSymbolInfo(node, _cancellationToken).Symbol is IParameterSymbol read
            && SymbolEqualityComparer.Default.Equals(read, parameter)
                ? new PredicateOperand("", parameter.Type, computed)
                : null;
    }

    // What an element selector's element stands for, as Where and Select on the group's rows read it: the column it
    // selects, or the column of each member of an anonymous type; null when it computes anything.
    private static IReadOnlyList<Alias>? ElementAliases(GroupElement element, INamedTypeSymbol entity)
    {
        if (element.Path is { Count: > 0 } path)
        {
            return [ColumnAlias("", path, entity)];
        }

        if (element.Members is not { Count: > 0 } members
            || element.Selector?.Body is not AnonymousObjectCreationExpressionSyntax { Initializers.Count: var count } || count != members.Count)
        {
            return null;
        }

        return [.. members.Select(m => ColumnAlias(m.Key, m.Value, entity))];

        static Alias ColumnAlias(string member, IReadOnlyList<IPropertySymbol> path, INamedTypeSymbol entity)
        {
            var owner = entity;
            for (var i = 0; i < path.Count - 1; i++)
            {
                owner = EntityShapeBuilder.NavigationTarget(path[i].Type) ?? owner;
            }

            return new Alias(member, string.Join(".", path.Select(static p => p.Name)), owner, path[path.Count - 1]);
        }
    }

    // The columns a condition on the rows of a group with an element selector compares, read through its aliases.
    private Func<ExpressionSyntax, PredicateOperand?> AliasOperands(LambdaExpressionSyntax lambda, IReadOnlyList<Alias> aliases)
    {
        var parameter = ParameterOf(lambda);
        var parameters = new Dictionary<IParameterSymbol, IReadOnlyList<Alias>>(SymbolEqualityComparer.Default);
        if (parameter is not null)
        {
            parameters[parameter] = aliases;
        }

        return node => _model.GetOperation(node, _cancellationToken) is { } read && Alias.Resolve(read, parameters) is { } path
            && CallSiteAnalyzer.ColumnOf(path) is var (column, type)
                ? new PredicateOperand(column, type)
                : null;
    }

    // An ordering of a group's rows: by a property of the entity, or with an element selector, by the element or a
    // member of it, as the property it selects.
    private string GroupOrdering(
        LambdaExpressionSyntax lambda, INamedTypeSymbol element, LambdaExpressionSyntax? elementSelector, bool descending, string? computedElement = null)
    {
        if (elementSelector is null)
        {
            return Ordering(lambda, element, descending);
        }

        var groupElement = _group!.Element;
        var operation = lambda.Body is ExpressionSyntax body ? _model.GetOperation(body, _cancellationToken) : null;
        var path = operation switch
        {
            IParameterReferenceOperation => groupElement.Path,
            IPropertyReferenceOperation { Instance: IParameterReferenceOperation, Property.Name: var name }
                when groupElement.Members is { } members && members.TryGetValue(name, out var member) => member,
            _ => null,
        };

        if (computedElement is not null && operation is IParameterReferenceOperation)
        {
            // The element the selector computes, ordered as the database computes it.
            return $"new {Infrastructure}.CollectionOrdering(\"\", {(descending ? "true" : "false")}, {computedElement})";
        }

        return path is { Count: > 0 }
            ? $"new {Infrastructure}.CollectionOrdering(\"{string.Join(".", path.Select(static p => p.Name))}\", {(descending ? "true" : "false")})"
            : throw Fail(lambda, ReasonGroupRowsElement);
    }

    // Whether the expression is the source of a further call of Enumerable, such as x.Posts in x.Posts.Skip(1).
    private bool IsContinued(ExpressionSyntax expression)
        => expression.Parent is MemberAccessExpressionSyntax access && access.Expression == expression
            && access.Parent is InvocationExpressionSyntax invocation
            && _model.GetSymbolInfo(invocation, _cancellationToken).Symbol is IMethodSymbol method
            && IsEnumerable(method);

    private static bool IsEnumerable(IMethodSymbol method)
        => (method.ReducedFrom ?? method).ContainingType.ToDisplayString() == "System.Linq.Enumerable";

    private static bool IsQueryable(IMethodSymbol method)
        => (method.ReducedFrom ?? method).ContainingType.ToDisplayString() == "System.Linq.Queryable";

    /// <summary>
    /// The rows of an entity set a projected collection reads, matched to the row by key, as EF Core loads them: the
    /// group of a <c>GroupJoin</c> over an entity set, or a set whose first <c>Where</c> matches its keys with the
    /// row's, such as <c>db.Posts.Where(p =&gt; p.BlogId == b.Id)</c>, which is taken off <paramref name="calls"/>. The
    /// element entity, and the first arguments of the helper that creates the collection; null for any other source.
    /// </summary>
    /// <exception cref="TranslationException">The set is matched to the row other than by key.</exception>
    private (INamedTypeSymbol Element, string Head)? SetOf(IOperation source, List<IInvocationOperation> calls, ExpressionSyntax expression)
    {
        if (source is IParameterReferenceOperation { Parameter: var parameter } && _groupSets is not null && _groupSets.TryGetValue(parameter, out var group))
        {
            // The inner query's own conditions would be the collection's; only a whole set is loaded by key yet.
            if (_model.GetOperation(group.Inner, _cancellationToken) is not { } inner || SetElement(inner) is not { } groupElement
                || group.OuterKeys.Any(static k => k.IndexOf('.') >= 0))
            {
                throw Fail(group.Inner, ReasonCollectionSet);
            }

            return (groupElement, Head(groupElement, group.OuterKeys, group.InnerKeys));
        }

        if (SetElement(source) is not { } element)
        {
            return null;
        }

        // The first Where matches the set's keys with the row's; the operators after it read only the rows.
        if (calls.Count == 0 || calls[0].TargetMethod.Name != "Where" || calls[0].Arguments.Length != 2 || LambdaOf(calls[0].Arguments[1].Value) is not { } where
            || where.Body is not ExpressionSyntax body || _model.GetOperation(body, _cancellationToken) is not { } condition
            || ParameterOf(where) is not { } row)
        {
            throw Fail(expression, ReasonCollectionSet);
        }

        var outerKeys = new List<string>();
        var innerKeys = new List<string>();
        if (!KeyEqualities(condition, row, outerKeys, innerKeys))
        {
            throw Fail(where, ReasonCollectionSet);
        }

        calls.RemoveAt(0);
        return (element, Head(element, outerKeys, innerKeys));

        string Head(INamedTypeSymbol entity, IReadOnlyList<string> outer, IReadOnlyList<string> inner)
            => $"typeof({NameOf(entity, expression)}), {StringArray([.. outer])}, {StringArray([.. inner])}";
    }

    // The entity of a context's set, such as db.Posts, through AsNoTracking or AsTracking; null for anything else.
    private INamedTypeSymbol? SetElement(IOperation source)
    {
        while (Unwrapped(source) is IInvocationOperation { TargetMethod.Name: "AsNoTracking" or "AsTracking" or "AsNoTrackingWithIdentityResolution", Arguments.Length: 1 } tracking
            && tracking.TargetMethod.ContainingType.ToDisplayString() == "Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions")
        {
            source = tracking.Arguments[0].Value;
        }

        source = Unwrapped(source);
        if (source.Type is not INamedTypeSymbol { Name: "DbSet", TypeArguments.Length: 1 } set
            || set.ContainingNamespace.ToDisplayString() != "Microsoft.EntityFrameworkCore"
            || set.TypeArguments[0] is not INamedTypeSymbol { TypeKind: TypeKind.Class } element)
        {
            return null;
        }

        // A set read through the row is no set of the context.
        foreach (var identifier in source.Syntax.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (_model.GetSymbolInfo(identifier, _cancellationToken).Symbol is IParameterSymbol read && _parameters.ContainsKey(read))
            {
                return null;
            }
        }

        return element;
    }

    // Equalities of the set's properties with the queried entity's own, joined by &&, such as p.BlogId == b.Id.
    private bool KeyEqualities(IOperation condition, IParameterSymbol row, List<string> outerKeys, List<string> innerKeys)
    {
        switch (Unwrapped(condition))
        {
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd } and:
                return KeyEqualities(and.LeftOperand, row, outerKeys, innerKeys) && KeyEqualities(and.RightOperand, row, outerKeys, innerKeys);
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Equals } equals:
                var left = StripConversions(equals.LeftOperand);
                var right = StripConversions(equals.RightOperand);
                if (InnerKey(left, row) is { } leftInner && OuterKey(right) is { } rightOuter)
                {
                    innerKeys.Add(leftInner);
                    outerKeys.Add(rightOuter);
                    return true;
                }

                if (InnerKey(right, row) is { } rightInner && OuterKey(left) is { } leftOuter)
                {
                    innerKeys.Add(rightInner);
                    outerKeys.Add(leftOuter);
                    return true;
                }

                return false;
            default:
                return false;
        }

        static IOperation StripConversions(IOperation operation)
        {
            while (operation is IConversionOperation conversion)
            {
                operation = conversion.Operand;
            }

            return operation;
        }

        static string? InnerKey(IOperation operation, IParameterSymbol row)
            => operation is IPropertyReferenceOperation { Instance: IParameterReferenceOperation { Parameter: var parameter }, Property: var property }
                && SymbolEqualityComparer.Default.Equals(parameter, row) && EntityShapeBuilder.IsReadableScalar(property.Type)
                ? property.Name
                : null;
    }

    // A property of the queried entity itself, such as b.Id.
    private string? OuterKey(IOperation operation)
        => operation is IPropertyReferenceOperation { Instance: IParameterReferenceOperation { Parameter: var parameter }, Property: var property }
            && SymbolEqualityComparer.Default.Equals(parameter, _parameter)
            && _parameters[parameter] is { Count: 1 } aliases && aliases[0] is { IsEntity: true, Path: "", MemberPath: "" }
            && EntityShapeBuilder.IsReadableScalar(property.Type)
            ? property.Name
            : null;

    private IParameterSymbol? ParameterOf(LambdaExpressionSyntax lambda)
        => lambda switch
        {
            SimpleLambdaExpressionSyntax simple => _model.GetDeclaredSymbol(simple.Parameter, _cancellationToken) as IParameterSymbol,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized
                => _model.GetDeclaredSymbol(parenthesized.ParameterList.Parameters[0], _cancellationToken) as IParameterSymbol,
            _ => null,
        };

    private static IOperation Unwrapped(IOperation operation)
    {
        while (operation is IConversionOperation { IsImplicit: true } conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private static LambdaExpressionSyntax? LambdaOf(IOperation argument)
        => Unwrapped(argument) switch
        {
            IDelegateCreationOperation { Target: IAnonymousFunctionOperation { Syntax: LambdaExpressionSyntax lambda } } => lambda,

            // A lambda quoted as an expression tree, as Queryable's operators take it.
            IConversionOperation { Operand: IAnonymousFunctionOperation { Syntax: LambdaExpressionSyntax quoted } } => quoted,
            IAnonymousFunctionOperation { Syntax: LambdaExpressionSyntax bare } => bare,
            _ => null,
        };

    // Whether the call takes a lambda over the element alone, not the overload that also takes its index.
    private static bool IsElementLambda(IInvocationOperation call)
        => call.TargetMethod.Parameters[call.TargetMethod.Parameters.Length - 1].Type switch
        {
            INamedTypeSymbol { Name: "Expression", TypeArguments.Length: 1 } quoted => quoted.TypeArguments[0] is INamedTypeSymbol { TypeArguments.Length: 2 },
            var type => type is INamedTypeSymbol { TypeArguments.Length: 2 },
        };

    private string Ordering(LambdaExpressionSyntax lambda, INamedTypeSymbol element, bool descending, bool isPrimitive = false)
    {
        var path = (isPrimitive ? PrimitiveOrdering(lambda) : TranslatePropertyPath(lambda, element, _model, _cancellationToken))
            ?? throw Fail(lambda, ReasonCollectionOrder);
        return $"new {Infrastructure}.CollectionOrdering(\"{path}\", {(descending ? "true" : "false")})";
    }

    // An element of a primitive collection ordered by itself, s => s: its value.
    private string? PrimitiveOrdering(LambdaExpressionSyntax lambda)
        => lambda.Body is ExpressionSyntax body && _model.GetOperation(body, _cancellationToken) is IParameterReferenceOperation ? PrimitiveValue : null;

    // The element of a primitive collection itself: its value.
    private (List<string> PropertyNames, List<string> EntityPaths, string Reader) PrimitiveElement(ITypeSymbol primitive, INamedTypeSymbol owner, SyntaxNode syntax)
    {
        var translator = new ProjectionTranslator(_model, [_parameter], [[new Alias("", PrimitiveValue, owner, ScalarType: primitive)]], _location, _cancellationToken)
        {
            _isElement = true,
        };
        var code = translator.ScalarColumn(primitive, PrimitiveValue, syntax, asNullable: false);
        return (translator._propertyPaths, [], $"static ({Reader}, {Ordinals}, {Entities}) => {code}");
    }

    // The value a group's element selector computes, read as the database computes it.
    private (List<string> PropertyNames, List<string> EntityPaths, string Reader) ComputedValueElement(ITypeSymbol type, INamedTypeSymbol owner, SyntaxNode syntax)
    {
        var translator = new ProjectionTranslator(_model, [_parameter], [[new Alias("", GroupElementName, owner, ScalarType: type)]], _location, _cancellationToken)
        {
            _isElement = true,
        };
        var code = translator.ScalarColumn(type, GroupElementName, syntax, asNullable: false);
        return (translator._propertyPaths, [], $"static ({Reader}, {Ordinals}, {Entities}) => {code}");
    }

    // The related entity itself, which the runtime reads with its tracking and identity resolution.
    private (List<string> PropertyNames, List<string> EntityPaths, string Reader) EntityElement(INamedTypeSymbol element, SyntaxNode syntax)
    {
        AddShape(Shape(element));
        return ([], [""], $"static ({Reader}, {Ordinals}, {Entities}) => (({NameOf(element, syntax)}){Entities}[0]!)");
    }

    // The Select of the collection, translated over the related entity like a projection of its own.
    private (List<string> PropertyNames, List<string> EntityPaths, string Reader) ProjectedElement(
        LambdaExpressionSyntax selector, INamedTypeSymbol element, ITypeSymbol selected)
        => ProjectedElement(selector, Alias.At("", element), selected);

    private (List<string> PropertyNames, List<string> EntityPaths, string Reader) ProjectedElement(
        LambdaExpressionSyntax selector, IReadOnlyList<Alias> element, ITypeSymbol selected)
    {
        var parameterSyntax = selector switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Parameter,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized => parenthesized.ParameterList.Parameters[0],
            _ => null,
        };

        if (parameterSyntax is null || _model.GetDeclaredSymbol(parameterSyntax, _cancellationToken) is not IParameterSymbol parameter
            || selector.Body is not ExpressionSyntax body || _model.GetOperation(body, _cancellationToken) is not { } operation)
        {
            throw Fail(selector, ReasonLambda);
        }

        var translator = new ProjectionTranslator(_model, [parameter], [element], _location, _cancellationToken) { _isElement = true };
        var code = translator.Translate(operation);
        if (!selected.IsAnonymousType && !SymbolEqualityComparer.Default.Equals(selected, operation.Type))
        {
            code = $"(({NameOf(selected, body)})({code}))";
        }

        // Captured values are numbered with the projection's own, in source order.
        _captureSpans.UnionWith(translator._captureSpans);
        foreach (var shape in translator._entities)
        {
            AddShape(shape);
        }

        var reader = $"{(translator.CaptureCount == 0 ? "static " : "")}({Reader}, {Ordinals}, {Entities}) => {code}";
        return (translator._propertyPaths, translator._entityPaths, reader);
    }

    private void AddShape(EntityShape shape)
    {
        if (!_entities.Contains(shape))
        {
            _entities.Add(shape);
        }
    }

    /// <summary>
    /// The elements as the expression's type: the list itself, an array, a set the navigation's type needs, or the list
    /// as an interface it implements.
    /// </summary>
    /// <param name="items">The C# of the elements' <c>List&lt;T&gt;</c>.</param>
    /// <param name="type">The expression's type.</param>
    /// <param name="navigationElement">For the navigation itself, its element type; null after operators.</param>
    /// <param name="syntax">Where a diagnostic points.</param>
    private string Converted(string items, ITypeSymbol type, INamedTypeSymbol? navigationElement, SyntaxNode syntax)
    {
        if (type is IArrayTypeSymbol)
        {
            return $"global::System.Linq.Enumerable.ToArray({items})";
        }

        if (type is not INamedTypeSymbol named || ElementOf(named) is not { } elementType)
        {
            throw Fail(syntax, ReasonCollectionType);
        }

        var list = Compilation.GetTypeByMetadataName("System.Collections.Generic.List`1")!.Construct(elementType);
        if (SymbolEqualityComparer.Default.Equals(named, list))
        {
            return items;
        }

        // A type with an anonymous element can't be named: it is the list, or the list as a sequence.
        if (ContainsAnonymous(named))
        {
            return named.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
                ? $"global::System.Linq.Enumerable.AsEnumerable({items})"
                : throw Fail(syntax, ReasonCollectionType);
        }

        // The navigation itself is the collection EF Core creates for it: a set when its type can hold one.
        if (navigationElement is not null)
        {
            var set = Compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1")!.Construct(elementType);
            if (SymbolEqualityComparer.Default.Equals(named, set) || named.TypeKind == TypeKind.Interface && IsImplicit(set, named))
            {
                return $"(({NameOf(named, syntax)})new global::System.Collections.Generic.HashSet<{NameOf(elementType, syntax)}>({items}))";
            }

            if (named.TypeKind != TypeKind.Interface)
            {
                throw Fail(syntax, ReasonCollectionCreate);
            }
        }

        return IsImplicit(list, named) ? $"(({NameOf(named, syntax)}){items})" : throw Fail(syntax, ReasonCollectionType);
    }

    private bool IsImplicit(ITypeSymbol from, ITypeSymbol to) => Compilation.ClassifyCommonConversion(from, to).IsImplicit;

    private static ITypeSymbol? ElementOf(INamedTypeSymbol type)
    {
        var enumerable = type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
            ? type
            : type.AllInterfaces.FirstOrDefault(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);
        return enumerable?.TypeArguments[0];
    }

    private static bool ContainsAnonymous(ITypeSymbol type) => type switch
    {
        { IsAnonymousType: true } => true,
        IArrayTypeSymbol array => ContainsAnonymous(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsAnonymous),
        _ => false,
    };

    // The variables the slots capture are numbered with the projection's own, in source order.
    private void ClaimSlotCaptures(List<string> slots, int firstSlot)
    {
        for (var i = firstSlot; i < slots.Count; i++)
        {
            slots[i] = SlotCapture.Replace(slots[i], match =>
            {
                var span = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                _captureSpans.Add(span);
                return CapturePlaceholder(span);
            });
        }
    }

    private static string ObjectArray(List<string> values)
        => values.Count == 0 ? "global::System.Array.Empty<object?>()" : $"new object?[] {{ {string.Join(", ", values)} }}";

    private static string StringArray(List<string> values)
        => values.Count == 0
            ? "global::System.Array.Empty<string>()"
            : "new string[] { " + string.Join(", ", values.Select(static v => "\"" + v + "\"")) + " }";
}
