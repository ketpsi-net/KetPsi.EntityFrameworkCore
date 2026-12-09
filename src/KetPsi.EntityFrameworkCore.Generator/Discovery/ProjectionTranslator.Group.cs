using System.Globalization;
using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Translates <c>GroupBy</c> and the lambdas over its groups. A group is read through the values the statement
/// computes for it, each a <c>GroupValue</c>: a part of the key, or an aggregate of the group's rows. A <c>Select</c>
/// on groups reads value <c>i</c> at ordinal <c>i</c>, and computes anything else in C# from them, as projections do.
/// </summary>
internal sealed partial class ProjectionTranslator
{
    private const string GroupValueType = "global::KetPsi.EntityFrameworkCore.Infrastructure.GroupValue";
    private const string AggregateFunctionType = "global::KetPsi.EntityFrameworkCore.Sql.AggregateFunction";
    private const string AggregateValueTypeType = "global::KetPsi.EntityFrameworkCore.Sql.AggregateValueType";
    private const string GroupingType = "System.Linq.IGrouping<TKey, TElement>";

    private const string ReasonKey =
        "a key must be a property, one through reference navigations, a value the database can compute from them, or an " +
        "anonymous type of those";
    private const string ReasonKeyType = "a computed key must be a number, a string, a boolean, a date or a time, not an enum or a converted type";
    private const string KeyCaptures = "keyCaptures";

    /// <summary>The local of a <c>GroupBy</c> interceptor that holds the values its element selector captures.</summary>
    internal const string ElementCaptures = "elementCaptures";

    // The template a group's computed element is read by, with the values the GroupBy sent.
    private const string GroupElementTemplate = "new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.GroupElementValueTemplate()";
    private const string ReasonProjectedElement =
        "after Select, an element selector reads the members the Select selects, such as x => x.Price";
    private const string ReasonTupleKey = "EF Core cannot translate a ValueTuple.Create key; use an anonymous type, such as x => new { x.A, x.B }";
    private const string ReasonGroupItself =
        "the group itself cannot be read; select its key and aggregates, such as g.Key and g.Count()";
    private const string ReasonGroupOperator =
        "only Count, LongCount, Sum, Average, Min and Max of a group, Count with a predicate or after Where, and " +
        "Select(x => x.Property).Distinct().Count() can be translated; EF Core reads other uses of a group, such as " +
        "g.First() or g.ToList(), with joins that KetPsi.EntityFrameworkCore does not support yet";
    private const string ReasonGroupSelector =
        "an aggregate of a group must read one property of the element, such as x => x.Price";
    private const string ReasonGroupNavigation =
        "an aggregate through a navigation is a correlated subquery in EF Core, which KetPsi.EntityFrameworkCore does not support yet";
    private const string ReasonGroupElementSelector =
        "an aggregate without a selector needs an element selector that reads one property, such as GroupBy(x => x.Key, x => x.Price)";
    private const string ReasonGroupPredicate = "a count predicate reads the grouped entity, or the element of an element selector that selects one column or computes one value from the grouped entity's own columns, such as GroupBy(x => x.Key, x => x.Price * factor)";
    private const string ReasonGroupCorrelated = "a predicate over the group's rows can only compare them with values, not with the group's key or aggregates";
    private const string ReasonGroupSelect = "a Select on groups must read the key or an aggregate";
    private const string ReasonGroupOrder = "an ordering of groups must read the key, a part of it, or an aggregate";
    private const string ReasonCompositeKey = "a composite key is compared one part at a time, such as g.Key.Status";
    private const string ReasonMembersKey =
        "a key that is an entity or a complex type is read by its members, such as g.Key.Name, not as a whole";
    private const string ReasonProjectedMember =
        "only members that are a key part or an aggregate as they are, without a predicate, can be read after Select; " +
        "filter and order the groups before the Select instead";

    private readonly List<string> _groupValues = [];
    private readonly Dictionary<string, int> _groupValueIndexes = new(StringComparer.Ordinal);
    private readonly List<string> _predicateValues = [];
    private readonly List<GroupMember> _groupMembers = [];
    private GroupShape? _group;
    private IParameterSymbol? _groupParameter;
    private IParameterSymbol? _keyParameter;
    private EquatableArray<GroupMember> _projectedMembers;
    private bool _readsNoMembers;
    private IOperation? _lastLeaf;
    private string? _lastLeafValue;
    private int _lastValueIndex;

    /// <summary>
    /// Translates a <c>GroupBy</c> call: its key, its element and, for the overloads with one, its result selector.
    /// </summary>
    /// <param name="invocation">The <c>GroupBy</c> call.</param>
    /// <param name="entity">The grouped entity.</param>
    /// <param name="model">The semantic model of the call's tree.</param>
    /// <param name="location">Where diagnostics about the entities point when they have no source.</param>
    /// <param name="cancellationToken">Cancels the translation.</param>
    /// <param name="projectedSelect">
    /// For a <c>GroupBy</c> right after a <c>Select</c> of the entity query, that <c>Select</c>'s lambda: it selects the
    /// elements of the groups, as an element selector does, and the key reads its members.
    /// </param>
    public static (GroupShape? Group, DiagnosticInfo? Diagnostic) TranslateGroupBy(
        IInvocationOperation invocation,
        INamedTypeSymbol entity,
        SemanticModel model,
        LocationInfo location,
        CancellationToken cancellationToken,
        LambdaExpressionSyntax? projectedSelect = null)
    {
        var lambdas = invocation.Arguments
            .Where(static a => a.Parameter?.Ordinal > 0)
            .OrderBy(static a => a.Parameter!.Ordinal)
            .Select(static a => (Lambda: Lambda(a.Value), Arity: FuncArity(a.Parameter!.Type)))
            .ToList();
        if (lambdas.Count == 0 || lambdas.Any(static l => l.Lambda is null))
        {
            return (null, null);
        }

        var keyLambda = lambdas[0].Lambda!;
        var elementLambda = lambdas.Count > 1 && lambdas[1].Arity == 2 ? lambdas[1].Lambda : null;
        var resultLambda = lambdas[lambdas.Count - 1].Arity == 3 ? lambdas[lambdas.Count - 1].Lambda : null;

        // After a Select, the Select is the element selector, and the key reads the members it selects. An element
        // selector of its own reads them too, through what they select.
        GroupElement? projected = null;
        LambdaExpressionSyntax? projectedElement = null;
        if (projectedSelect is not null)
        {
            projectedElement = elementLambda;
            elementLambda = projectedSelect;
            projected = ElementOf(projectedSelect, entity, model, cancellationToken);
        }

        var (key, keyDiagnostic) = TranslateKey(keyLambda, entity, model, location, cancellationToken, projected);
        if (keyDiagnostic is not null)
        {
            return (null, keyDiagnostic);
        }

        var (keyParts, keyKind, keyProjection, keySlots) = key!.Value;
        string? elementValue = null;
        var elementSlots = new List<string>();
        GroupElement element;
        ProjectionModel elementProjection;
        if (elementLambda is null)
        {
            element = new GroupElement(IsEntity: true);
            elementProjection = new ProjectionModel(
                default,
                new[] { "" }.ToEquatableArray(),
                $"static ({Reader}, {Ordinals}, {Entities}) => (({EntityDiscovery.TypeName(entity)}){Entities}[0]!)",
                new[] { EntityShapeBuilder.Build(entity, model.Compilation, location) }.ToEquatableArray());
        }
        else if (projectedElement is not null)
        {
            var (_, selectedAliases, selectDiagnostic) = Translate(elementLambda, [Alias.At("", entity)], model, location, cancellationToken);
            if (selectDiagnostic is not null || selectedAliases is not { Count: > 0 })
            {
                return (null, selectDiagnostic ?? KeyNotSupported(projectedElement, ReasonProjectedElement));
            }

            var (projection, _, elementDiagnostic) = Translate(projectedElement, [selectedAliases], model, location, cancellationToken);
            if (elementDiagnostic is not null)
            {
                return (null, elementDiagnostic);
            }

            elementProjection = projection!;
            element = ProjectedElementOf(projectedElement, entity, projected!, model, cancellationToken);
        }
        else
        {
            var (projection, elementDiagnostic) = Translate(elementLambda, entity, model, location, cancellationToken);
            if (elementDiagnostic is not null)
            {
                return (null, elementDiagnostic);
            }

            elementProjection = projection!;
            element = ElementOf(elementLambda, entity, model, cancellationToken);
            (elementValue, elementSlots) = ElementValueOf(elementLambda, element, model, cancellationToken);
            if (elementValue is not null)
            {
                element = element with { HasValue = true };
            }
        }

        var groupBy = new GroupByModel(
            EntityDiscovery.TypeName(entity),
            keyParts.Select(static p => string.Join(".", p.Path.Select(static s => s.Name))).ToEquatableArray(),
            keyProjection.ReaderCode,
            elementProjection.PropertyPaths,
            elementProjection.EntityPaths,
            elementProjection.ReaderCode,
            elementProjection.CaptureCount,
            keyKind == GroupKeyKind.Members
                ? elementProjection.Entities.Concat(keyProjection.Entities.Where(s => !elementProjection.Entities.Contains(s))).ToEquatableArray()
                : elementProjection.Entities,
            KeyValues: keyParts.Any(static p => p.IsComputed) ? keyParts.Select(static p => p.TemplateCode ?? "null").ToEquatableArray() : default,
            KeySlots: keySlots.ToEquatableArray(),
            KeyEntityPaths: keyKind == GroupKeyKind.Members ? keyProjection.EntityPaths : default,
            ElementValue: elementValue,
            ElementSlots: elementSlots.ToEquatableArray());
        var group = new GroupShape(entity, keyParts, keyKind, element, groupBy);
        if (resultLambda is null)
        {
            return (group, null);
        }

        var (result, resultDiagnostic) = TranslateGroupSelect(resultLambda, group, model, location, cancellationToken);
        if (resultDiagnostic is not null)
        {
            return (null, resultDiagnostic);
        }

        return (group.WithResult(SelectCall(result!, GroupCallKind.Select), result!), null);
    }

    /// <summary>
    /// Translates a <c>Select</c> on groups, <c>g =&gt; ...</c>, or a result selector, <c>(key, g) =&gt; ...</c>, into
    /// the values it reads and a reader over them.
    /// </summary>
    public static (ProjectionModel? Projection, DiagnosticInfo? Diagnostic) TranslateGroupSelect(
        LambdaExpressionSyntax lambda, GroupShape group, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        if (ForGroup(lambda, group, model, location, cancellationToken) is not { } translator
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return (null, Unsupported(lambda, ReasonLambda));
        }

        try
        {
            var code = translator.Translate(operation);

            // A Select that reads the rows of its groups is built once they load: it is translated again, reading the
            // values first, and reads every part of the key, which the rows are matched by.
            if (translator._collections.Count > 0)
            {
                translator = ForGroup(lambda, group, model, location, cancellationToken)!;
                translator._deferred = true;
                code = translator.Translate(operation);
                for (var i = 0; i < group.KeyParts.Count; i++)
                {
                    translator.Register($"{GroupValueType}.Key({i.ToString(CultureInfo.InvariantCulture)})", hasPredicate: false);
                }
            }

            translator.RecordGroupMember("", operation);
            if (translator._groupValues.Count == 0)
            {
                throw FailGroup(body, ReasonGroupSelect);
            }

            var typeInfo = model.GetTypeInfo(body, cancellationToken);
            if (typeInfo.ConvertedType is { IsAnonymousType: false } converted && !SymbolEqualityComparer.Default.Equals(converted, typeInfo.Type))
            {
                code = $"({translator.NameOf(converted, body)})({code})";
            }

            return (
                new ProjectionModel(
                    default,
                    default,
                    translator.ReaderLambda(code),
                    default,
                    translator._hasComputedValues,
                    translator.CaptureCount,
                    translator.Resolved(translator._groupValues),
                    translator.Resolved(translator._predicateValues),
                    translator._groupMembers.ToEquatableArray(),
                    Collections: translator._collections.Select(translator.ResolveCaptures).ToEquatableArray()),
                null);
        }
        catch (TranslationException exception)
        {
            return (null, exception.Diagnostic);
        }
    }

    /// <summary>Translates a predicate on groups, <c>g =&gt; g.Count() &gt; 1</c>, into a <c>HAVING</c> template over group values.</summary>
    public static (GroupCallModel? Call, DiagnosticInfo? Diagnostic) TranslateGroupPredicate(
        LambdaExpressionSyntax lambda, GroupShape group, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        if (ForGroup(lambda, group, model, location, cancellationToken) is not { } translator)
        {
            return (null, Unsupported(lambda, ReasonLambda));
        }

        return translator.TranslatePredicate(lambda, translator.GroupOperand);
    }

    /// <summary>Translates the key selector of an ordering on groups, which reads one group value.</summary>
    public static (GroupCallModel? Call, DiagnosticInfo? Diagnostic) TranslateGroupOrder(
        LambdaExpressionSyntax lambda, GroupShape group, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        if (ForGroup(lambda, group, model, location, cancellationToken) is not { } translator
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return (null, Unsupported(lambda, ReasonLambda));
        }

        try
        {
            if (translator.IsWholeKey(operation) && group.KeyKind != GroupKeyKind.Single)
            {
                throw FailGroup(body, ReasonCompositeKey);
            }

            if (!translator.TryGroupLeaf(operation, out _, out _))
            {
                throw FailGroup(body, ReasonGroupOrder);
            }

            return (translator.Call(GroupCallKind.Order, templateCode: null), null);
        }
        catch (TranslationException exception)
        {
            return (null, exception.Diagnostic);
        }
    }

    /// <summary>
    /// Translates a predicate after a <c>Select</c> on groups, over the members that are group values, into a
    /// <c>HAVING</c> template.
    /// </summary>
    public static (GroupCallModel? Call, DiagnosticInfo? Diagnostic) TranslateProjectedPredicate(
        LambdaExpressionSyntax lambda, ProjectionModel projection, INamedTypeSymbol entity, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        if (ForProjected(lambda, projection, entity, model, location, cancellationToken) is not { } translator)
        {
            return (null, Unsupported(lambda, ReasonLambda));
        }

        return translator.TranslatePredicate(lambda, translator.ProjectedOperand);
    }

    /// <summary>Translates the key selector of an ordering after a <c>Select</c> on groups, which reads one member that is a group value.</summary>
    public static (GroupCallModel? Call, DiagnosticInfo? Diagnostic) TranslateProjectedOrder(
        LambdaExpressionSyntax lambda, ProjectionModel projection, INamedTypeSymbol entity, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        if (ForProjected(lambda, projection, entity, model, location, cancellationToken) is not { } translator
            || lambda.Body is not ExpressionSyntax body)
        {
            return (null, Unsupported(lambda, ReasonLambda));
        }

        try
        {
            _ = translator.ProjectedOperand(body);
            return (translator.Call(GroupCallKind.ProjectedOrder, templateCode: null), null);
        }
        catch (TranslationException exception)
        {
            return (null, exception.Diagnostic);
        }
    }

    // A Select or result selector on groups, as an interceptor passes it.
    private static GroupCallModel SelectCall(ProjectionModel projection, GroupCallKind kind)
        => new(
            kind,
            Values: projection.GroupValues,
            PredicateValues: projection.PredicateValues,
            ReaderCode: projection.ReaderCode,
            CaptureCount: projection.CaptureCount,
            Collections: projection.Collections);

    /// <summary>The model of a <c>Select</c> on groups, as an interceptor passes it.</summary>
    public static GroupCallModel SelectCall(ProjectionModel projection) => SelectCall(projection, GroupCallKind.Select);

    private (GroupCallModel? Call, DiagnosticInfo? Diagnostic) TranslatePredicate(LambdaExpressionSyntax lambda, Func<ExpressionSyntax, PredicateOperand?> operands)
    {
        var (predicate, diagnostic) = PredicateTranslator.Translate(lambda, _model, _cancellationToken, ValueCode, operands, _predicateValues);
        if (diagnostic is not null)
        {
            return (null, diagnostic);
        }

        var kind = _group is null ? GroupCallKind.ProjectedWhere : GroupCallKind.Where;
        return (Call(kind, predicate!.TemplateCode), null);
    }

    private GroupCallModel Call(GroupCallKind kind, string? templateCode)
        => new(kind, Values: Resolved(_groupValues), PredicateValues: Resolved(_predicateValues), TemplateCode: templateCode, CaptureCount: CaptureCount);

    private EquatableArray<string> Resolved(List<string> codes) => codes.Select(ResolveCaptures).ToEquatableArray();

    private static ProjectionTranslator? ForGroup(
        LambdaExpressionSyntax lambda, GroupShape group, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        var parameters = Parameters(lambda, model, cancellationToken);
        if (parameters is not ({ Count: 1 } or { Count: 2 }))
        {
            return null;
        }

        return new ProjectionTranslator(model, parameters[0], group.Entity, location, cancellationToken)
        {
            _group = group,
            _keyParameter = parameters.Count == 2 ? parameters[0] : null,
            _groupParameter = parameters[parameters.Count - 1],
        };
    }

    private static ProjectionTranslator? ForProjected(
        LambdaExpressionSyntax lambda, ProjectionModel projection, INamedTypeSymbol entity, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
        => Parameters(lambda, model, cancellationToken) is { Count: 1 } parameters
            ? new ProjectionTranslator(model, parameters[0], entity, location, cancellationToken)
            {
                _readsNoMembers = true,
                _projectedMembers = projection.GroupMembers,
            }
            : null;

    private static List<IParameterSymbol>? Parameters(LambdaExpressionSyntax lambda, SemanticModel model, CancellationToken cancellationToken)
    {
        IEnumerable<ParameterSyntax> syntax = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => [simple.Parameter],
            ParenthesizedLambdaExpressionSyntax parenthesized => parenthesized.ParameterList.Parameters,
            _ => [],
        };

        var parameters = new List<IParameterSymbol>();
        foreach (var parameter in syntax)
        {
            if (model.GetDeclaredSymbol(parameter, cancellationToken) is not IParameterSymbol symbol)
            {
                return null;
            }

            parameters.Add(symbol);
        }

        return parameters;
    }

    private static ((IReadOnlyList<KeyPart> Parts, GroupKeyKind Kind, ProjectionModel Projection, List<string> Slots)? Key, DiagnosticInfo? Diagnostic) TranslateKey(
        LambdaExpressionSyntax lambda,
        INamedTypeSymbol entity,
        SemanticModel model,
        LocationInfo location,
        CancellationToken cancellationToken,
        GroupElement? projected = null)
    {
        var node = lambda.Body as SyntaxNode ?? lambda;
        if (Parameters(lambda, model, cancellationToken) is not { Count: 1 } parameters
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return (null, KeyNotSupported(node));
        }

        var parameter = parameters[0];
        var parts = new List<KeyPart>();
        var slots = new List<string>();
        var writer = new CapturedValueWriter(model, parameter, cancellationToken);

        (IReadOnlyList<IPropertySymbol> Path, INamedTypeSymbol Owner)? KeyPath(IOperation value)
            => projected is null ? PathOf(value, parameter, entity) : ProjectedPath(value, parameter, entity, projected);

        // After a Select, a computed key reads the members of the projection as the properties they select.
        Func<ExpressionSyntax, PredicateOperand?>? Operands()
            => projected is null
                ? null
                : node => model.GetOperation(node, cancellationToken) is { } read && ProjectedPath(read, parameter, entity, projected) is { } member
                    ? new PredicateOperand(string.Join(".", member.Path.Select(static p => p.Name)), member.Path[member.Path.Count - 1].Type)
                    : null;

        // A part that is not a property is computed by the database, as EF Core groups by it. A constant, or a value that
        // reads a collection, is computed in a derived table first, which the rows are grouped from, as EF Core does.
        KeyPart? Computed(string? memberName, IOperation value)
        {
            if (value.Type is not { } type || value.Syntax is not ExpressionSyntax syntax)
            {
                return null;
            }

            var underlying = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;
            if (EntityShapeBuilder.NeedsConverter(underlying) || EntityShapeBuilder.ScalarShape(type, "") is null)
            {
                throw new TranslationException(KeyNotSupported(syntax, ReasonKeyType));
            }

            var first = slots.Count;
            string template;
            try
            {
                template = PredicateTranslator.TranslateProjectedValue(syntax, parameter, model, slots, cancellationToken, Operands());
            }
            catch (TranslationException)
            {
                return null;
            }

            for (var i = first; i < slots.Count; i++)
            {
                slots[i] = writer.ResolveCaptures(slots[i], body).Replace(Captures + "[", KeyCaptures + "[");
            }

            // A count predicate compares its rows with the part as the same value computed from them, translated again
            // with the predicate's values; a captured variable is read from the key's lambda, which the predicate's
            // interceptor doesn't have.
            var captures = false;
            for (var i = first; i < slots.Count; i++)
            {
                captures |= slots[i].Contains(KeyCaptures + "[");
            }

            return new KeyPart(memberName, [], entity, template, type)
            {
                InPredicate = captures ? null : predicateSlots => PredicateTranslator.TranslateProjectedValue(syntax, parameter, model, predicateSlots, cancellationToken, Operands()),
            };
        }

        GroupKeyKind kind;
        try
        {
        switch (operation)
        {
            case IAnonymousObjectCreationOperation anonymous:
                kind = GroupKeyKind.Anonymous;
                foreach (var initializer in anonymous.Initializers)
                {
                    if (initializer is not ISimpleAssignmentOperation { Target: IPropertyReferenceOperation target, Value: var value })
                    {
                        return (null, KeyNotSupported(initializer.Syntax));
                    }

                    if (KeyPath(value) is { } path)
                    {
                        parts.Add(new KeyPart(target.Property.Name, path.Path, path.Owner));
                    }
                    else if (Computed(target.Property.Name, value) is { } computed)
                    {
                        parts.Add(computed);
                    }
                    else
                    {
                        return (null, KeyNotSupported(initializer.Syntax));
                    }
                }

                break;

            case IInvocationOperation { TargetMethod: { IsStatic: true, Name: "Create" } method }
                when method.ContainingType.ToDisplayString() == "System.ValueTuple":
                // EF Core cannot translate a tuple key, so it is not one KetPsi translates either.
                return (null, KeyNotSupported(node, ReasonTupleKey));

            default:
                kind = GroupKeyKind.Single;
                // A struct that can be a complex type is grouped by its members when the model maps it as one.
                if (projected is null && (operation.Type is null || EntityShapeBuilder.IsComplexStructCandidate(operation.Type) || KeyPath(operation) is null)
                    && MemberParts(operation, parameter, entity, model.Compilation, location) is { } members)
                {
                    kind = GroupKeyKind.Members;
                    parts.AddRange(members);
                }
                else if (KeyPath(operation) is { } single)
                {
                    parts.Add(new KeyPart(null, single.Path, single.Owner));
                }
                else if (Computed(null, operation) is { } computed)
                {
                    parts.Add(computed);
                }
                else
                {
                    return (null, KeyNotSupported(node));
                }

                break;
        }
        }
        catch (TranslationException exception)
        {
            return (null, exception.Diagnostic);
        }

        if (parts.Count == 0)
        {
            return (null, KeyNotSupported(node));
        }

        // After a Select, the key reads the projection's members, which only the reader below reads.
        var (projection, diagnostic) = projected is null
            ? Translate(lambda, entity, model, location, cancellationToken)
            : (new ProjectionModel(default, default, "", default), null);
        if (diagnostic is not null)
        {
            return (null, diagnostic);
        }

        // The key of groups returned directly: EF Core cannot read a null into a nullable value-type key there, and
        // throws, so the reader does too. A Select on the groups reads the key itself, null included.
        var translator = new ProjectionTranslator(model, parameter, entity, location, cancellationToken);
        string code;
        if (kind == GroupKeyKind.Members)
        {
            // An entity or complex key is read whole, as a projection reads it, at its own path; its columns, the key
            // parts, tell the groups apart.
            try
            {
                code = translator.Member(new AliasedPath("", entity, MemberChain(operation), Column: null), node, asNullable: false);
            }
            catch (TranslationException exception)
            {
                return (null, exception.Diagnostic);
            }
        }
        else
        {
            var reads = parts.Select((part, index) => translator.ReadGroupedKey(part, index, node)).ToList();
            code = kind == GroupKeyKind.Single
                ? reads[0]
                : "new { " + string.Join(", ", parts.Select((part, index) => $"{part.MemberName} = {reads[index]}")) + " }";
        }

        var keyProjection = projection! with
        {
            ReaderCode = translator.ReaderLambda(code),
            EntityPaths = translator._entityPaths.ToEquatableArray(),
            Entities = translator._entities.ToEquatableArray(),
        };
        return ((parts, kind, keyProjection, slots), null);
    }

    // The properties a key that is an entity or a complex value reads from the row, such as Blog of p => p.Blog.
    private static List<IPropertySymbol> MemberChain(IOperation operation)
    {
        var chain = new List<IPropertySymbol>();
        while (operation is IPropertyReferenceOperation { Instance: { } instance, Property: var property })
        {
            chain.Insert(0, property);
            operation = instance;
        }

        return chain;
    }

    private string ReadGroupedKey(KeyPart part, int index, SyntaxNode syntax)
    {
        if (part.IsComputed)
        {
            return ReadColumn(EntityShapeBuilder.ScalarShape(part.Type!, "")!, Ordinal(index), throughNavigation: true, asNullable: false);
        }

        var shape = PropertyShape(part.Owner, part.Path[part.Path.Count - 1], syntax);
        var ordinal = Ordinal(index);
        var read = ReadColumn(shape, ordinal, throughNavigation: part.Path.Count > 1, asNullable: false);
        return shape.TypeName.EndsWith("?", StringComparison.Ordinal)
            ? $"({Reader}.IsDBNull({ordinal}) ? throw new global::System.InvalidOperationException(global::KetPsi.EntityFrameworkCore.Infrastructure.NullValue.Message) : {read})"
            : read;
    }

    /// <summary>
    /// The parts of a key that is an entity through reference navigations, such as <c>p.Blog</c>, or a complex type of
    /// the entity, such as <c>c.Home.Country</c>: each of its columns, named by its member path from the key; null for
    /// anything else, or a complex type with a member the database cannot group by as it is.
    /// </summary>
    private static List<KeyPart>? MemberParts(
        IOperation operation, IParameterSymbol parameter, INamedTypeSymbol entity, Compilation compilation, LocationInfo location)
    {
        var chain = new List<IPropertySymbol>();
        while (operation is IPropertyReferenceOperation { Instance: { } instance, Property: var property })
        {
            chain.Insert(0, property);
            operation = instance;
        }

        if (chain.Count == 0 || operation is not IParameterReferenceOperation { Parameter: var reference }
            || !SymbolEqualityComparer.Default.Equals(reference, parameter))
        {
            return null;
        }

        // An entity: the navigations' target, grouped by its mapped columns.
        if (chain.TrueForAll(static p => !EntityShapeBuilder.IsCollectionNavigation(p.Type) && EntityShapeBuilder.NavigationTarget(p.Type) is not null))
        {
            var target = EntityShapeBuilder.NavigationTarget(chain[chain.Count - 1].Type)!;
            var parts = new List<KeyPart>();
            foreach (var shape in EntityShapeBuilder.Build(target, compilation, location).Properties)
            {
                if (SqlQueryTranslator.FindProperty(target, shape.Name) is not { } member || !EntityShapeBuilder.IsReadableScalar(member.Type))
                {
                    continue;
                }

                parts.Add(new KeyPart(member.Name, [.. chain, member], target));
            }

            return parts.Count > 0 ? parts : null;
        }

        // A complex type of the entity: its columns, nested types included, read as values the database groups by.
        var nested = EntityShapeBuilder.Build(entity, compilation, location).Nested.FirstOrDefault(n => n.Name == chain[0].Name);
        for (var i = 1; i < chain.Count && nested is not null; i++)
        {
            nested = nested.Nested.FirstOrDefault(n => n.Name == chain[i].Name);
        }

        if (nested is null || chain[chain.Count - 1].Type is not INamedTypeSymbol complex)
        {
            return null;
        }

        var prefix = string.Join(".", chain.Select(static p => p.Name));
        var complexParts = new List<KeyPart>();
        return ComplexParts(nested, complex, "") ? complexParts : null;

        bool ComplexParts(NestedShape shape, INamedTypeSymbol type, string path)
        {
            foreach (var property in shape.Properties)
            {
                if (SqlQueryTranslator.FindProperty(type, property.Name) is not { } member)
                {
                    return false;
                }

                var underlying = member.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : member.Type;
                if (underlying.TypeKind == TypeKind.Enum || EntityShapeBuilder.NeedsConverter(underlying) || EntityShapeBuilder.ScalarShape(member.Type, "") is null)
                {
                    return false;
                }

                var name = path + member.Name;
                complexParts.Add(new KeyPart(
                    name, [], entity, $"new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.PropertyValueTemplate(\"{prefix}.{name}\")", member.Type));
            }

            foreach (var inner in shape.Nested)
            {
                if (SqlQueryTranslator.FindProperty(type, inner.Name) is not { Type: INamedTypeSymbol innerType }
                    || !ComplexParts(inner, innerType, path + inner.Name + "."))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // A member the Select before GroupBy selects as a property, such as x.CategoryId of new { g.CategoryId, g.Price }.
    private static (IReadOnlyList<IPropertySymbol> Path, INamedTypeSymbol Owner)? ProjectedPath(
        IOperation operation, IParameterSymbol parameter, INamedTypeSymbol entity, GroupElement projected)
    {
        IReadOnlyList<IPropertySymbol>? path = null;
        if (operation is IPropertyReferenceOperation { Instance: IParameterReferenceOperation { Parameter: var member }, Property.Name: var name }
            && SymbolEqualityComparer.Default.Equals(member, parameter) && projected.Members is { } members && members.TryGetValue(name, out var found))
        {
            path = found;
        }
        else if (operation is IParameterReferenceOperation { Parameter: var self } && SymbolEqualityComparer.Default.Equals(self, parameter))
        {
            path = projected.Path;
        }

        if (path is not { Count: > 0 })
        {
            return null;
        }

        var owner = entity;
        for (var i = 0; i < path.Count - 1; i++)
        {
            owner = EntityShapeBuilder.NavigationTarget(path[i].Type) ?? owner;
        }

        return (path, owner);
    }

    private static DiagnosticInfo KeyNotSupported(SyntaxNode syntax, string reason = ReasonKey)
        => DiagnosticInfo.Create(DiagnosticDescriptors.GroupKeyNotSupported, LocationInfo.From(syntax.GetLocation()), syntax.ToString(), reason);

    /// <summary>
    /// The properties a member access reads from <paramref name="parameter"/> to a column, through reference navigations,
    /// and the entity that declares the column; <see langword="null"/> for anything else.
    /// </summary>
    private static (IReadOnlyList<IPropertySymbol> Path, INamedTypeSymbol Owner)? PathOf(IOperation operation, IParameterSymbol parameter, INamedTypeSymbol entity)
    {
        var path = new List<IPropertySymbol>();
        while (operation is IPropertyReferenceOperation { Instance: { } instance, Property: var property })
        {
            path.Insert(0, property);
            operation = instance;
        }

        if (path.Count == 0
            || operation is not IParameterReferenceOperation { Parameter: var reference }
            || !SymbolEqualityComparer.Default.Equals(reference, parameter))
        {
            return null;
        }

        var owner = entity;
        for (var i = 0; i < path.Count - 1; i++)
        {
            if (EntityShapeBuilder.IsCollectionNavigation(path[i].Type) || EntityShapeBuilder.PrimitiveElement(path[i].Type) is not null
                || EntityShapeBuilder.NavigationTarget(path[i].Type) is not { } target)
            {
                return null;
            }

            owner = target;
        }

        return EntityShapeBuilder.IsReadableScalar(path[path.Count - 1].Type) ? (path, owner) : null;
    }

    // What an element selector's elements are, for the aggregates that read them.
    /// <summary>
    /// For an element selector that computes one value of the grouped entity's own columns, such as
    /// <c>x =&gt; x.Rating * factor</c>, its value template and the C# of its slots, which read the selector's captured
    /// values; <see langword="null"/> for anything else.
    /// </summary>
    private static (string? Value, List<string> Slots) ElementValueOf(
        LambdaExpressionSyntax lambda, GroupElement element, SemanticModel model, CancellationToken cancellationToken)
    {
        var slots = new List<string>();
        if (element.IsEntity || element.Path is not null || element.Members is not null
            || Parameters(lambda, model, cancellationToken) is not { Count: 1 } parameters
            || lambda.Body is not ExpressionSyntax body
            || model.GetTypeInfo(body, cancellationToken).Type is not { } type
            || !EntityShapeBuilder.IsReadableScalar(type)
            || EntityShapeBuilder.NeedsConverter(type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type))
        {
            return (null, slots);
        }

        string template;
        try
        {
            template = PredicateTranslator.TranslateProjectedValue(body, parameters[0], model, slots, cancellationToken);
        }
        catch (TranslationException)
        {
            return (null, []);
        }

        // A value read through a navigation would need its join in every query that reads the element.
        if (template.Contains("PropertyValueTemplate(\"") && PropertyThroughNavigation.IsMatch(template))
        {
            return (null, []);
        }

        var writer = new CapturedValueWriter(model, parameters[0], cancellationToken);
        for (var i = 0; i < slots.Count; i++)
        {
            slots[i] = writer.ResolveCaptures(slots[i], body).Replace(Captures + "[", ElementCaptures + "[");
        }

        return (template, slots);
    }

    private static readonly System.Text.RegularExpressions.Regex PropertyThroughNavigation =
        new("PropertyValueTemplate\\(\"[^\"]*\\.", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static GroupElement ElementOf(LambdaExpressionSyntax lambda, INamedTypeSymbol entity, SemanticModel model, CancellationToken cancellationToken)
    {
        if (Parameters(lambda, model, cancellationToken) is not { Count: 1 } parameters
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return new GroupElement(IsEntity: false);
        }

        if (PathOf(operation, parameters[0], entity) is { } single)
        {
            return new GroupElement(IsEntity: false, Path: single.Path, Selector: lambda);
        }

        if (operation is IAnonymousObjectCreationOperation anonymous)
        {
            var members = new Dictionary<string, IReadOnlyList<IPropertySymbol>>(StringComparer.Ordinal);
            foreach (var initializer in anonymous.Initializers)
            {
                if (initializer is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation target, Value: var value }
                    && PathOf(value, parameters[0], entity) is { } path)
                {
                    members[target.Property.Name] = path.Path;
                }
            }

            return new GroupElement(IsEntity: false, Members: members, Selector: lambda);
        }

        return new GroupElement(IsEntity: false, Selector: lambda);
    }

    // What an element selector after a Select selects of the projection's members, as the entity's properties they read.
    private static GroupElement ProjectedElementOf(
        LambdaExpressionSyntax lambda, INamedTypeSymbol entity, GroupElement projected, SemanticModel model, CancellationToken cancellationToken)
    {
        if (Parameters(lambda, model, cancellationToken) is not { Count: 1 } parameters
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return new GroupElement(IsEntity: false);
        }

        if (ProjectedPath(operation, parameters[0], entity, projected) is { } single)
        {
            return new GroupElement(IsEntity: false, Path: single.Path);
        }

        if (operation is IAnonymousObjectCreationOperation anonymous)
        {
            var members = new Dictionary<string, IReadOnlyList<IPropertySymbol>>(StringComparer.Ordinal);
            foreach (var initializer in anonymous.Initializers)
            {
                if (initializer is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation target, Value: var value }
                    && ProjectedPath(value, parameters[0], entity, projected) is { } path)
                {
                    members[target.Property.Name] = path.Path;
                }
            }

            return new GroupElement(IsEntity: false, Members: members);
        }

        return new GroupElement(IsEntity: false);
    }

    private bool IsGroupParameter(IParameterSymbol parameter)
        => SymbolEqualityComparer.Default.Equals(parameter, _groupParameter) || SymbolEqualityComparer.Default.Equals(parameter, _keyParameter);

    /// <summary>
    /// Reads a group value when <paramref name="operation"/> is one: the key, a part of it, or an aggregate of the group.
    /// </summary>
    /// <param name="operation">The expression.</param>
    /// <param name="code">The C# that reads the value from the row.</param>
    /// <param name="valueCode">
    /// The C# of its <c>GroupValue</c>, when another call can read it: not for a count with a predicate, whose value
    /// slots belong to this call, nor for a whole composite key.
    /// </param>
    private bool TryGroupLeaf(IOperation operation, out string code, out string? valueCode)
    {
        valueCode = null;
        if (IsWholeKey(operation))
        {
            code = WholeKey(operation.Syntax, out valueCode);
        }
        else if (KeyPartIndex(operation) is { } part)
        {
            code = ReadKeyPart(part, operation.Syntax, out valueCode);
        }
        else if (FirstRowMember(operation) is { } member)
        {
            // A member of the group's first row, read as that column alone, as EF Core reads it.
            code = member;
            _lastLeaf = operation;
            _lastLeafValue = null;
            return true;
        }
        else if (operation is IInvocationOperation rows && GroupRows(rows) is { } collection)
        {
            // The rows of the group: no group value another call can read.
            code = collection;
            _lastLeaf = operation;
            _lastLeafValue = null;
            return true;
        }
        else if (operation is IInvocationOperation invocation && (IsGroupRooted(SourceOf(invocation)) || IsStatistic(invocation)))
        {
            code = ReadAggregate(invocation, out valueCode);
        }
        else
        {
            code = "";
            return false;
        }

        // With the group's rows, the result is built after they load, so the row is read into locals first.
        code = Hoist(code);
        _lastLeaf = operation;
        _lastLeafValue = valueCode;
        return true;
    }

    // A member that is a group value as it is can be read by a Where or an ordering after the Select.
    private void RecordGroupMember(string name, IOperation value)
    {
        if (_group is not null && ReferenceEquals(_lastLeaf, value) && _lastLeafValue is { } code)
        {
            _groupMembers.Add(new GroupMember(name, ResolveCaptures(code)));
        }
    }

    private bool IsWholeKey(IOperation operation) => operation switch
    {
        IParameterReferenceOperation { Parameter: var parameter } => _keyParameter is not null && SymbolEqualityComparer.Default.Equals(parameter, _keyParameter),
        IPropertyReferenceOperation { Property: { Name: "Key" } property, Instance: IParameterReferenceOperation { Parameter: var parameter } }
            => SymbolEqualityComparer.Default.Equals(parameter, _groupParameter)
                && property.ContainingType.OriginalDefinition.ToDisplayString() == GroupingType,
        _ => false,
    };

    private int? KeyPartIndex(IOperation operation)
    {
        // The member chain after the key, such as Country.Code of g.Key.Country.Code.
        var names = new List<string>();
        var instance = operation;
        while (instance is IPropertyReferenceOperation { Instance: { } target, Property.Name: var member } && !IsWholeKey(instance))
        {
            names.Insert(0, member);
            instance = target;
        }

        var name = string.Join(".", names);
        if (names.Count == 0 || _group!.KeyKind == GroupKeyKind.Single || !IsWholeKey(instance))
        {
            return null;
        }

        for (var i = 0; i < _group.KeyParts.Count; i++)
        {
            if (_group.KeyParts[i].MemberName == name)
            {
                return i;
            }
        }

        return null;
    }

    private string WholeKey(SyntaxNode syntax, out string? valueCode)
    {
        var group = _group!;
        if (group.KeyKind == GroupKeyKind.Single)
        {
            return ReadKeyPart(0, syntax, out valueCode);
        }

        if (group.KeyKind == GroupKeyKind.Members)
        {
            throw FailGroup(syntax, ReasonMembersKey);
        }

        valueCode = null;
        var parts = group.KeyParts.Select((p, i) => (p.MemberName, Code: ReadKeyPart(i, syntax, out _))).ToList();
        return "new { " + string.Join(", ", parts.Select(static p => $"{p.MemberName} = {p.Code}")) + " }";
    }

    private string ReadKeyPart(int index, SyntaxNode syntax, out string? valueCode)
    {
        var part = _group!.KeyParts[index];
        valueCode = $"{GroupValueType}.Key({index.ToString(CultureInfo.InvariantCulture)})";
        var ordinal = Ordinal(Register(valueCode, hasPredicate: false));

        // A computed key's null, read into a non-nullable type, throws, as EF Core's does.
        if (part.IsComputed)
        {
            return ReadColumn(EntityShapeBuilder.ScalarShape(part.Type!, "")!, ordinal, throughNavigation: true, asNullable: false);
        }

        var shape = PropertyShape(part.Owner, part.Path[part.Path.Count - 1], syntax);
        return ReadColumn(shape, ordinal, throughNavigation: part.Path.Count > 1, asNullable: false);
    }

    // The values a lambda reads are selected once each, except counts with a predicate, whose value slots differ.
    private int Register(string valueCode, bool hasPredicate)
    {
        if (hasPredicate || !_groupValueIndexes.TryGetValue(valueCode, out var index))
        {
            index = _groupValues.Count;
            _groupValues.Add(valueCode);
            if (!hasPredicate)
            {
                _groupValueIndexes.Add(valueCode, index);
            }
        }

        _lastValueIndex = index;
        return index;
    }

    private static IOperation? SourceOf(IInvocationOperation invocation)
        => invocation.TargetMethod.ContainingType.ToDisplayString() == KnownTypes.Enumerable
            ? Strip(invocation.Arguments.FirstOrDefault(static a => a.Parameter?.Ordinal == 0)?.Value)
            : null;

    private static IOperation? Strip(IOperation? operation)
    {
        while (operation is IConversionOperation { IsImplicit: true } conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    // Whether a sequence is the group itself, or an Enumerable operator applied to it.
    private bool IsGroupRooted(IOperation? operation) => Strip(operation) switch
    {
        IParameterReferenceOperation { Parameter: var parameter } => SymbolEqualityComparer.Default.Equals(parameter, _groupParameter),
        IInvocationOperation invocation => IsGroupRooted(SourceOf(invocation)),
        _ => false,
    };

    private bool IsGroup(IOperation? operation)
        => Strip(operation) is IParameterReferenceOperation { Parameter: var parameter } && SymbolEqualityComparer.Default.Equals(parameter, _groupParameter);

    // The Enumerable call on the group that the aggregate applies to, such as Where in g.Where(p).Count().
    private static IInvocationOperation? Inner(IInvocationOperation invocation, string name, int arguments)
        => Strip(SourceOf(invocation)) is IInvocationOperation { TargetMethod.Name: var innerName } inner
            && innerName == name && inner.Arguments.Length == arguments
            ? inner
            : null;

    private string ReadAggregate(IInvocationOperation invocation, out string? valueCode)
    {
        var method = invocation.TargetMethod;
        var syntax = invocation.Syntax;
        var arguments = invocation.Arguments.OrderBy(static a => a.Parameter?.Ordinal).ToList();
        var source = SourceOf(invocation);
        valueCode = null;
        switch (method.Name)
        {
            case "Count" or "LongCount":
                var isLong = method.Name == "LongCount" ? "true" : "false";
                string? predicate = null;
                if (arguments.Count == 2 && IsGroup(source))
                {
                    predicate = CountPredicate(arguments[1], syntax);
                }
                else if (arguments.Count == 1 && Inner(invocation, "Where", 2) is { } where && IsGroup(SourceOf(where)))
                {
                    predicate = CountPredicate(where.Arguments.First(static a => a.Parameter?.Ordinal == 1), syntax);
                }
                else if (arguments.Count == 1 && Inner(invocation, "Distinct", 1) is { } distinct
                    && Inner(distinct, "Select", 2) is { } select && IsGroup(SourceOf(select)))
                {
                    var (distinctProperty, _) = ElementProperty(Lambda(select.Arguments.First(static a => a.Parameter?.Ordinal == 1).Value), syntax);
                    var distinctCode = $"{GroupValueType}.DistinctCount(\"{distinctProperty.Name}\", isLong: {isLong})";
                    valueCode = distinctCode;
                    return Count(distinctCode, hasPredicate: false, isLong);
                }
                else if (arguments.Count != 1 || !IsGroup(source))
                {
                    throw FailGroup(syntax, ReasonGroupOperator);
                }

                var countCode = predicate is null
                    ? $"{GroupValueType}.Count(isLong: {isLong})"
                    : $"{GroupValueType}.Count(isLong: {isLong}, {predicate})";
                valueCode = predicate is null ? countCode : null;
                return Count(countCode, predicate is not null, isLong);

            case "Sum" or "Average" or "Min" or "Max":
                LambdaExpressionSyntax? selector;
                ITypeSymbol selected;
                if (arguments.Count == 2 && IsGroup(source))
                {
                    selector = Lambda(arguments[1].Value);
                    selected = ((INamedTypeSymbol)method.Parameters[1].Type).TypeArguments[1];
                }
                else if (arguments.Count == 1 && IsGroup(source))
                {
                    selector = null;
                    selected = ((INamedTypeSymbol)method.Parameters[0].Type).TypeArguments[0];
                }
                else if (arguments.Count == 1 && Inner(invocation, "Select", 2) is { } select && IsGroup(SourceOf(select)))
                {
                    selector = Lambda(select.Arguments.First(static a => a.Parameter?.Ordinal == 1).Value);
                    selected = ((INamedTypeSymbol)method.Parameters[0].Type).TypeArguments[0];
                }
                else
                {
                    throw FailGroup(syntax, ReasonGroupOperator);
                }

                var kind = method.Name switch
                {
                    "Sum" => OperatorKind.Sum,
                    "Average" => OperatorKind.Average,
                    "Min" => OperatorKind.Min,
                    _ => OperatorKind.Max,
                };
                var valueType = $"{AggregateValueTypeType}.{CallSiteAnalyzer.AggregateValueType(kind, selected)}";

                // A selector that computes, or reads through a navigation, is a value the database aggregates, as EF Core does.
                if (ComputedSelector(selector) is { } computedSelector)
                {
                    var computedCode = $"{GroupValueType}.Aggregate({AggregateFunctionType}.{method.Name}, {computedSelector}, {valueType})";
                    var computedOrdinal = Ordinal(Register(computedCode, hasPredicate: true));
                    return kind is OperatorKind.Min or OperatorKind.Max
                        ? ReadColumn(EntityShapeBuilder.ScalarShape(selected, "") ?? throw FailGroup(syntax, ReasonGroupSelector), computedOrdinal, throughNavigation: true, asNullable: false)
                        : ReadNumber(method.ReturnType, computedOrdinal, syntax);
                }

                var (property, owner) = ElementProperty(selector, syntax);
                var aggregateCode =
                    $"{GroupValueType}.Aggregate({AggregateFunctionType}.{method.Name}, \"{property.Name}\", {valueType})";
                valueCode = aggregateCode;
                var ordinal = Ordinal(Register(aggregateCode, hasPredicate: false));
                return kind is OperatorKind.Min or OperatorKind.Max
                    ? ReadColumn(PropertyShape(owner, property, syntax), ordinal, throughNavigation: false, asNullable: false)
                    : ReadNumber(method.ReturnType, ordinal, syntax);

            case "StandardDeviationSample" or "StandardDeviationPopulation" or "VarianceSample" or "VariancePopulation" when IsStatistic(invocation):
                // A statistic of EF.Functions over the group's values: the group itself with an element selector, or
                // a Select of it.
                var statisticValues = Strip(arguments[1].Value);
                LambdaExpressionSyntax? statisticSelector;
                if (IsGroup(statisticValues))
                {
                    statisticSelector = null;
                }
                else if (statisticValues is IInvocationOperation { TargetMethod.Name: "Select", Arguments.Length: 2 } statisticSelect && IsGroup(SourceOf(statisticSelect)))
                {
                    statisticSelector = Lambda(statisticSelect.Arguments.First(static a => a.Parameter?.Ordinal == 1).Value);
                }
                else
                {
                    throw FailGroup(syntax, ReasonGroupOperator);
                }

                var statistic = $"{AggregateFunctionType}.{method.Name}";
                var inDouble = $"{AggregateValueTypeType}.Double";
                if (ComputedSelector(statisticSelector) is { } computedStatistic)
                {
                    return ReadNumber(method.ReturnType, Ordinal(Register($"{GroupValueType}.Aggregate({statistic}, {computedStatistic}, {inDouble})", hasPredicate: true)), syntax);
                }

                var (statisticProperty, _) = ElementProperty(statisticSelector, syntax);
                valueCode = $"{GroupValueType}.Aggregate({statistic}, \"{statisticProperty.Name}\", {inDouble})";
                return ReadNumber(method.ReturnType, Ordinal(Register(valueCode, hasPredicate: false)), syntax);

            default:
                throw FailGroup(syntax, ReasonGroupOperator);
        }
    }

    // A statistical aggregate of EF.Functions, such as EF.Functions.StandardDeviationSample(g.Select(x => x.Price)).
    private static bool IsStatistic(IInvocationOperation invocation)
        => invocation.TargetMethod is { Name: "StandardDeviationSample" or "StandardDeviationPopulation" or "VarianceSample" or "VariancePopulation" } method
            && (method.ReducedFrom ?? method).Parameters.FirstOrDefault()?.Type.ToDisplayString() == "Microsoft.EntityFrameworkCore.DbFunctions"
            && invocation.Arguments.Length == 2;

    private string Count(string valueCode, bool hasPredicate, string isLong)
    {
        var ordinal = Ordinal(Register(valueCode, hasPredicate));
        return isLong == "true" ? $"{Reader}.GetInt64({ordinal})" : $"{Reader}.GetInt32({ordinal})";
    }

    // Sum and Average read the type of their overload's result, nullable when it is.
    private string ReadNumber(ITypeSymbol type, string ordinal, SyntaxNode syntax)
    {
        var underlying = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;
        var read = underlying.SpecialType switch
        {
            SpecialType.System_Int32 => "GetInt32",
            SpecialType.System_Int64 => "GetInt64",
            SpecialType.System_Decimal => "GetDecimal",
            SpecialType.System_Double => "GetDouble",
            SpecialType.System_Single => "GetFloat",
            _ => throw FailGroup(syntax, ReasonGroupSelector),
        };

        var call = $"{Reader}.{read}({ordinal})";
        return ReferenceEquals(underlying, type)
            ? call
            : $"({Reader}.IsDBNull({ordinal}) ? ({NameOf(underlying, syntax)}?)null : {call})";
    }

    // The template of a count's predicate over the grouped entity, whose value slots are this call's.
    private string CountPredicate(IArgumentOperation argument, SyntaxNode syntax)
    {
        var lambda = Lambda(argument.Value) ?? throw FailGroup(syntax, ReasonGroupOperator);
        var operands = _group!.Element.IsEntity ? null : ElementOperands(lambda) ?? throw FailGroup(syntax, ReasonGroupPredicate);
        var (predicate, diagnostic) = PredicateTranslator.Translate(
            lambda, _model, _cancellationToken, ValueCode, operands, _predicateValues, allowNavigations: true, rowValues: KeyValue);
        return diagnostic is null ? predicate!.TemplateCode : throw new TranslationException(diagnostic);
    }

    // How a count predicate reads the element of an element selector: the column it selects, or the value it computes;
    // null for an object, or a selector the GroupBy doesn't send that reads a variable, which the interceptor of the Select
    // doesn't capture.
    private Func<ExpressionSyntax, PredicateOperand?>? ElementOperands(LambdaExpressionSyntax lambda)
    {
        var element = _group!.Element;
        if (ParameterOf(lambda) is not { } parameter || element.Selector is not { Body: ExpressionSyntax body } selector
            || ParameterOf(selector) is not { } selected)
        {
            return null;
        }

        PredicateOperand operand;
        if (element.Path is { Count: 1 } path)
        {
            operand = new PredicateOperand(path[0].Name, path[0].Type);
        }
        else if (element.HasValue && _model.GetTypeInfo(body, _cancellationToken).Type is { } valueType)
        {
            operand = new PredicateOperand("", valueType, GroupElementTemplate);
        }
        else if (CapturesVariables(selector, selected))
        {
            return null;
        }
        else if (element.Path is null && element.Members is null && _model.GetTypeInfo(body, _cancellationToken).Type is { } type
            && EntityShapeBuilder.IsReadableScalar(type))
        {
            var computed = PredicateTranslator.TranslateGroupedValue(body, selected, _model, ValueCode, _predicateValues, _cancellationToken);
            operand = new PredicateOperand("", type, computed);
        }
        else
        {
            return null;
        }

        return node => _model.GetSymbolInfo(node, _cancellationToken).Symbol is IParameterSymbol read
            && SymbolEqualityComparer.Default.Equals(read, parameter)
                ? operand
                : null;
    }

    // The key, or a part of it, that a count predicate compares the rows with: the property of the row it groups by.
    private string? KeyValue(ExpressionSyntax node)
    {
        if (_model.GetOperation(node, _cancellationToken) is not { } operation)
        {
            return null;
        }

        // A computed part is the same value computed from the row, which every row of its group has.
        var index = IsWholeKey(operation) ? _group!.KeyKind == GroupKeyKind.Single ? 0 : (int?)null : KeyPartIndex(operation);
        return index is { } part ? _group!.KeyParts[part] switch
            {
                { IsComputed: false } key =>
                    $"new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.PropertyValueTemplate(\"{string.Join(".", key.Path.Select(static p => p.Name))}\")",
                { InPredicate: { } translate } => translate(_predicateValues),

                // One that reads a variable is written as the query groups by it, whose parameters the GroupBy sent.
                _ => $"new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.GroupKeyValueTemplate({part})",
            }
            : null;
    }

    // The template of an aggregate's selector over the grouped entity when it is not one of its own columns: a computed
    // value, or one through a navigation; null for a column, which the aggregate reads by name.
    private string? ComputedSelector(LambdaExpressionSyntax? selector)
    {
        // The element a selector computes, aggregated as the database computes it.
        if (_group!.Element.HasValue && (selector is null
            || selector.Body is ExpressionSyntax self && ParameterOf(selector) is { } own
                && _model.GetSymbolInfo(self, _cancellationToken).Symbol is IParameterSymbol read && SymbolEqualityComparer.Default.Equals(read, own)))
        {
            return GroupElementTemplate;
        }

        if (selector is null || !_group!.Element.IsEntity
            || Parameters(selector, _model, _cancellationToken) is not { Count: 1 } parameters
            || selector.Body is not ExpressionSyntax body
            || _model.GetOperation(body, _cancellationToken) is not { } operation
            || PathOf(operation, parameters[0], _group.Entity) is { Path.Count: 1 })
        {
            return null;
        }

        return PredicateTranslator.TranslateGroupedValue(body, parameters[0], _model, ValueCode, _predicateValues, _cancellationToken);
    }

    // The property an aggregate of the group reads from its element, which must be a column of the entity itself.
    private (IPropertySymbol Property, INamedTypeSymbol Owner) ElementProperty(LambdaExpressionSyntax? selector, SyntaxNode syntax)
    {
        var element = _group!.Element;
        IReadOnlyList<IPropertySymbol>? path;
        if (selector is null)
        {
            path = element.Path ?? throw FailGroup(syntax, ReasonGroupElementSelector);
        }
        else if (Parameters(selector, _model, _cancellationToken) is not { Count: 1 } parameters
            || selector.Body is not ExpressionSyntax body
            || _model.GetOperation(body, _cancellationToken) is not { } operation)
        {
            throw FailGroup(selector, ReasonGroupSelector);
        }
        else if (element.IsEntity)
        {
            path = PathOf(operation, parameters[0], _group.Entity)?.Path ?? throw FailGroup(selector, NavigationOrSelector(operation));
        }
        else if (element.Members is { } members && operation is IPropertyReferenceOperation
            {
                Instance: IParameterReferenceOperation { Parameter: var parameter },
                Property.Name: var member,
            }
            && SymbolEqualityComparer.Default.Equals(parameter, parameters[0]) && members.TryGetValue(member, out var memberPath))
        {
            path = memberPath;
        }
        else if (element.Path is { } elementPath && operation is IParameterReferenceOperation { Parameter: var self }
            && SymbolEqualityComparer.Default.Equals(self, parameters[0]))
        {
            path = elementPath;
        }
        else
        {
            throw FailGroup(selector, ReasonGroupSelector);
        }

        return path.Count == 1 ? (path[0], _group.Entity) : throw FailGroup(selector ?? syntax, ReasonGroupNavigation);
    }

    // A selector through a navigation gets its own reason; anything else is not a property.
    private static string NavigationOrSelector(IOperation operation)
        => operation is IPropertyReferenceOperation { Instance: IPropertyReferenceOperation } ? ReasonGroupNavigation : ReasonGroupSelector;

    /// <summary>The C# of a value a predicate compares with: a constant or a captured value, read when the query runs.</summary>
    private string ValueCode(ExpressionSyntax value)
    {
        foreach (var identifier in value.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (_model.GetSymbolInfo(identifier, _cancellationToken).Symbol is IParameterSymbol parameter
                && (IsGroupParameter(parameter) || SymbolEqualityComparer.Default.Equals(parameter, _parameter)))
            {
                throw FailGroup(value, ReasonGroupCorrelated);
            }
        }

        var rewritten = new ComputedWriter(this).Visit(value);
        return rewritten!.NormalizeWhitespace().ToFullString();
    }

    // An operand of a predicate on groups: the key, a part of it, or an aggregate.
    private PredicateOperand? GroupOperand(ExpressionSyntax node)
    {
        if (_model.GetOperation(node, _cancellationToken) is not { } operation)
        {
            return null;
        }

        if (IsWholeKey(operation) && _group!.KeyKind != GroupKeyKind.Single)
        {
            throw FailGroup(node, ReasonCompositeKey);
        }

        return TryGroupLeaf(operation, out _, out _) ? Operand(node) : null;
    }

    // An operand of a predicate after a Select on groups: a member that is a group value, or the projection itself.
    private PredicateOperand? ProjectedOperand(ExpressionSyntax node)
    {
        var name = node switch
        {
            MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax identifier, Name.Identifier.ValueText: var memberName } when IsLambdaParameter(identifier) => memberName,
            IdentifierNameSyntax identifier when IsLambdaParameter(identifier) => "",
            _ => null,
        };

        var member = name is null ? null : _projectedMembers.FirstOrDefault(m => m.Name == name);
        if (member is null)
        {
            throw FailGroup(node, ReasonProjectedMember);
        }

        Register(member.ValueCode, hasPredicate: false);
        return Operand(node);
    }

    private bool IsLambdaParameter(IdentifierNameSyntax identifier)
        => SymbolEqualityComparer.Default.Equals(_model.GetSymbolInfo(identifier, _cancellationToken).Symbol, _parameter);

    // The operand of the value just registered, named by its index, typed as the expression.
    private PredicateOperand Operand(ExpressionSyntax node)
        => new(
            _lastValueIndex.ToString(CultureInfo.InvariantCulture),
            _model.GetTypeInfo(node, _cancellationToken).Type ?? throw FailGroup(node, ReasonLambda));

    private static LambdaExpressionSyntax? Lambda(IOperation? operation)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation switch
        {
            IDelegateCreationOperation { Target: IAnonymousFunctionOperation function } => function.Syntax as LambdaExpressionSyntax,
            IAnonymousFunctionOperation function => function.Syntax as LambdaExpressionSyntax,
            { Syntax: var syntax } => PredicateTranslator.StripParentheses((ExpressionSyntax)syntax) as LambdaExpressionSyntax,
            _ => null,
        };
    }

    // The number of type arguments of the Func an Expression<Func<...>> parameter takes.
    private static int FuncArity(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeArguments.Length: 1 } expression && expression.TypeArguments[0] is INamedTypeSymbol func
            ? func.TypeArguments.Length
            : 0;

    private static TranslationException FailGroup(SyntaxNode syntax, string reason)
        => new(DiagnosticInfo.Create(DiagnosticDescriptors.GroupExpressionNotSupported, LocationInfo.From(syntax.GetLocation()), syntax.ToString(), reason));
}
