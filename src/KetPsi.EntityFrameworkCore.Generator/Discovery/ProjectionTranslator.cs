using System.Globalization;
using System.Text.RegularExpressions;
using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Translates a <c>Select</c> lambda into the property paths and entities it reads, and into a reader that rebuilds
/// the lambda's result from a row: the same construction, with each property read from its column and each entity
/// taken from the ones the runtime read. Anonymous types are rebuilt with the same members in the same order, which
/// makes them the same type within the assembly.
/// </summary>
/// <remarks>
/// Any other expression is computed in C# on the values read, as EF Core evaluates a final projection on the client.
/// Its code is the lambda's own, made independent of where it was written: names are fully qualified, extension methods
/// are called as static methods, constants are written out, and each captured value is read from <c>captures</c>, which
/// the interceptor fills from the expression tree in source order.
/// </remarks>
internal sealed partial class ProjectionTranslator
{
    public const string Reader = "reader";
    public const string Ordinals = "ordinals";
    public const string Entities = "entities";
    public const string Captures = "captures";

    private const string ReasonLambda = "the selector must be a lambda with one parameter and an expression body";
    private const string ReasonJoinedNavigation =
        "navigations of an entity joined by Join cannot be projected yet; select its columns or the entity itself";
    private const string ReasonInstanceMethod =
        "methods of the enclosing instance cannot be called from generated code; compute the value before the query";
    private const string ReasonThis = "the enclosing instance itself cannot be projected; capture the values it holds instead";
    private const string ReasonCollection = "collection navigations cannot be projected yet; Include them on a projected entity instead";
    private const string ReasonInitializer = "only property and field assignments are supported in object initializers";
    private const string ReasonValueType =
        "a Min or Max of an enum, or of a type stored through a value converter, cannot be selected yet; select the entities' values instead";
    private static readonly Regex SlotCapture = new(@"__kpvalue(\d+)_", RegexOptions.CultureInvariant);
    private static readonly SymbolDisplayFormat AnnotatedFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private readonly SemanticModel _model;
    private readonly IParameterSymbol _parameter;
    private readonly Dictionary<IParameterSymbol, IReadOnlyList<Alias>> _parameters = new(SymbolEqualityComparer.Default);

    // The groups of a GroupJoin the selector reads, by their parameters: the inner query's rows that match the row.
    private readonly Dictionary<IParameterSymbol, GroupSet>? _groupSets;
    private readonly LocationInfo _location;
    private readonly CancellationToken _cancellationToken;
    private readonly List<string> _propertyPaths = [];
    private readonly List<string> _entityPaths = [];
    private readonly Dictionary<string, EntityShape> _shapes = new(StringComparer.Ordinal);
    private readonly List<EntityShape> _entities = [];

    // The values the database computes, such as counts of collection navigations, and the slots their templates read.
    private readonly List<string> _values = [];

    // The index of each value computed in SQL, by its expression, which the operators after the projection read as =i.
    private readonly Dictionary<SyntaxNode, int> _valueIndexes = [];
    private readonly List<string> _valueSlots = [];

    // Captured values are numbered in source order, which is the order the runtime reads them from the tree, whatever
    // order they are translated in: each is written with a placeholder that ResolveCaptures numbers.
    private readonly SortedSet<int> _captureSpans = [];
    private bool _hasComputedValues;

    private ProjectionTranslator(
        SemanticModel model, IParameterSymbol parameter, INamedTypeSymbol root, LocationInfo location, CancellationToken cancellationToken)
        : this(model, [parameter], [Alias.At("", root)], location, cancellationToken)
    {
    }

    private ProjectionTranslator(
        SemanticModel model,
        IReadOnlyList<IParameterSymbol> parameters,
        IReadOnlyList<IReadOnlyList<Alias>> aliases,
        LocationInfo location,
        CancellationToken cancellationToken)
    {
        _model = model;
        _parameter = parameters[0];
        for (var i = 0; i < parameters.Count; i++)
        {
            _parameters[parameters[i]] = aliases[i];
            if (aliases[i] is { Count: 1 } single && single[0].Set is { } set)
            {
                (_groupSets ??= new Dictionary<IParameterSymbol, GroupSet>(SymbolEqualityComparer.Default))[parameters[i]] = set;
            }
        }

        _location = location;
        _cancellationToken = cancellationToken;
    }

    private Compilation Compilation => _model.Compilation;

    /// <summary>Translates <paramref name="lambda"/>, returning either the projection or why it cannot be translated.</summary>
    /// <param name="lambda">The selector.</param>
    /// <param name="root">The queried entity, the lambda's parameter type.</param>
    /// <param name="model">The semantic model of the lambda's tree.</param>
    /// <param name="location">Where diagnostics about the entities point when they have no source.</param>
    /// <param name="cancellationToken">Cancels the translation.</param>
    public static (ProjectionModel? Projection, DiagnosticInfo? Diagnostic) Translate(
        LambdaExpressionSyntax lambda, INamedTypeSymbol root, SemanticModel model, LocationInfo location, CancellationToken cancellationToken)
    {
        var (projection, _, diagnostic) = Translate(lambda, [Alias.At("", root)], model, location, cancellationToken);
        return (projection, diagnostic);
    }

    /// <summary>
    /// Translates a selector whose parameters stand for <paramref name="parameters"/>, one alias list per parameter,
    /// such as a <c>Join</c> result selector or a <c>Select</c> after a projection the operators read through. Also returns
    /// what the projection's members stand for, for the operators after it.
    /// </summary>
    public static (ProjectionModel? Projection, IReadOnlyList<Alias>? Aliases, DiagnosticInfo? Diagnostic) Translate(
        LambdaExpressionSyntax lambda,
        IReadOnlyList<IReadOnlyList<Alias>> parameters,
        SemanticModel model,
        LocationInfo location,
        CancellationToken cancellationToken)
    {
        var parameterSyntaxes = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => [simple.Parameter],
            ParenthesizedLambdaExpressionSyntax parenthesized => parenthesized.ParameterList.Parameters.ToList(),
            _ => [],
        };

        var symbols = parameterSyntaxes.Select(s => model.GetDeclaredSymbol(s, cancellationToken)).OfType<IParameterSymbol>().ToList();
        if (symbols.Count == 0 || symbols.Count != parameters.Count
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return (null, null, Unsupported(lambda, ReasonLambda));
        }

        var translator = new ProjectionTranslator(model, symbols, parameters, location, cancellationToken);
        try
        {
            var code = translator.Translate(operation);

            // A projection of collections is built once they are loaded: it is translated again, reading every column
            // and entity of the row first.
            if (translator._collections.Count > 0)
            {
                translator = new ProjectionTranslator(model, symbols, parameters, location, cancellationToken) { _deferred = true };
                code = translator.Translate(operation);
            }
            else if (translator._readsInLambda)
            {
                // A lambda inside the projection can't use the reader's spans: the row is read into locals first.
                translator = new ProjectionTranslator(model, symbols, parameters, location, cancellationToken) { _hoistReads = true };
                code = translator.Translate(operation);
            }

            // A lambda whose body converts to the result type, such as x => x.Id for an object result.
            var typeInfo = model.GetTypeInfo(body, cancellationToken);
            if (typeInfo.ConvertedType is { IsAnonymousType: false } converted && !SymbolEqualityComparer.Default.Equals(converted, typeInfo.Type))
            {
                code = $"({translator.NameOf(converted, body)})({code})";
            }

            return (
                new ProjectionModel(
                    translator._propertyPaths.ToEquatableArray(),
                    translator._entityPaths.ToEquatableArray(),
                    translator.ReaderLambda(code),
                    translator._entities.ToEquatableArray(),
                    translator._hasComputedValues,
                    translator.CaptureCount,
                    Values: translator._values.ToEquatableArray(),
                    ValueSlots: translator._valueSlots.Select(translator.ResolveCaptures).ToEquatableArray(),
                    Collections: translator._collections.Select(translator.ResolveCaptures).ToEquatableArray(),
                    Members: translator._values.Count > 0 && translator._collections.Count == 0 && translator.MembersOf(operation) is { } members
                        ? members.ToEquatableArray()
                        : default),
                translator.AliasesOf(operation, memberPath: ""),
                null);
        }
        catch (TranslationException exception)
        {
            return (null, null, exception.Diagnostic);
        }
    }

    /// <summary>
    /// What each member of a projection that computes values reads, in order: the property path of its column, or
    /// <c>=0</c>, <c>=1</c>, ... for a value it computes in SQL, which a set operation matches with the other side's
    /// members by; null when one reads anything else.
    /// </summary>
    private List<string>? MembersOf(IOperation value)
    {
        while (value is IConversionOperation { IsImplicit: true } conversion)
        {
            value = conversion.Operand;
        }

        IReadOnlyList<IOperation>? initializers = value switch
        {
            IAnonymousObjectCreationOperation anonymous => anonymous.Initializers,
            IObjectCreationOperation { Initializer: { } initializer } => initializer.Initializers,
            _ => null,
        };

        if (initializers is null)
        {
            return MemberOf(value) is { } single ? [single] : null;
        }

        var members = new List<string>();
        foreach (var initializer in initializers)
        {
            if (initializer is not ISimpleAssignmentOperation { Value: var member } || MemberOf(member) is not { } name)
            {
                return null;
            }

            members.Add(name);
        }

        return members;
    }

    private string? MemberOf(IOperation value)
    {
        while (value is IConversionOperation { IsImplicit: true } conversion)
        {
            value = conversion.Operand;
        }

        if (value.Syntax is ExpressionSyntax computed && _valueIndexes.TryGetValue(computed, out var index))
        {
            return ProjectedValuePrefix + index.ToString(CultureInfo.InvariantCulture);
        }

        var aliases = AliasesOf(value, memberPath: "");
        return aliases.Count == 1 && !aliases[0].IsEntity && !aliases[0].IsGroup && _propertyPaths.Contains(aliases[0].Path) ? aliases[0].Path : null;
    }

    /// <summary>
    /// What the members of a projected value stand for: the value itself when it is a column or an entity, and the
    /// members of an anonymous type or an object initializer that are, by member path. Computed members stand for nothing.
    /// </summary>
    private List<Alias> AliasesOf(IOperation value, string memberPath)
    {
        while (value is IConversionOperation { IsImplicit: true } conversion)
        {
            value = conversion.Operand;
        }

        // (int?)p.Id still stands for its column, null where a left join's entity is missing, as it reads.
        if (value is IConversionOperation { IsImplicit: false } nullable && IsNullableOf(nullable.Type, nullable.Operand.Type)
            && nullable.Operand is IPropertyReferenceOperation && MemberPath(nullable.Operand) is { } nullablePath
            && IsReadable(nullablePath, nullable.Operand.Syntax))
        {
            return [.. AliasesOf(nullable.Operand, memberPath).Where(static a => !a.IsEntity)];
        }

        if (value is IParameterReferenceOperation { Parameter: var parameter } && _parameters.TryGetValue(parameter, out var aliases))
        {
            return [.. aliases.Select(a => a with { MemberPath = Alias.Combine(memberPath, [a.MemberPath]) })];
        }

        // A member of a parameter that stands for several members, such as the pair of an earlier join.
        if (AliasedGroup(value) is { } group)
        {
            return [.. group.Aliases.Select(a => a with { MemberPath = Alias.Combine(memberPath, [a.MemberPath.Substring(group.Prefix.Length).TrimStart('.')]) })];
        }

        // A value computed in SQL, such as x.Rating * 2 or x.Posts.Count(), is read by the operators after the projection
        // as its value, computed again where they read it, as EF Core does.
        if (value.Syntax is ExpressionSyntax computed && _valueIndexes.TryGetValue(computed, out var valueIndex) && value.Type is { } valueType
            && _parameters[_parameter] is { Count: 1 } rootAliases && rootAliases[0].Entity is var root)
        {
            return [new Alias(memberPath, ProjectedValuePrefix + valueIndex.ToString(CultureInfo.InvariantCulture), root, ScalarType: valueType)];
        }

        // A value computed from a collection navigation stands for nothing an operator could read.
        if (MemberPath(value) is { } collectionPath && collectionPath.Rest.Any(static p => EntityShapeBuilder.IsCollectionNavigation(p.Type)))
        {
            return [];
        }

        if (value is IPropertyReferenceOperation && MemberPath(value) is { } path && IsReadable(path, value.Syntax))
        {
            if (path.IsColumn)
            {
                return [new Alias(memberPath, path.Prefix, path.Owner, path.Column, path.ScalarType)];
            }

            var owner = path.Owner;
            for (var i = 0; i < path.Rest.Count; i++)
            {
                if (EntityShapeBuilder.IsReadableColumn(path.Rest[i]))
                {
                    return i == path.Rest.Count - 1 ? [new Alias(memberPath, path.Path, owner, path.Rest[i])] : [];
                }

                owner = EntityShapeBuilder.NavigationTarget(path.Rest[i].Type)!;
            }

            return [new Alias(memberPath, path.Path, owner)];
        }

        var initializers = value switch
        {
            IAnonymousObjectCreationOperation anonymous => anonymous.Initializers,
            IObjectCreationOperation { Initializer: { } initializer } => initializer.Initializers,
            _ => [],
        };

        var members = new List<Alias>();
        foreach (var initializer in initializers)
        {
            if (initializer is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Property.Name: var name }, Value: var member })
            {
                members.AddRange(AliasesOf(member, Alias.Combine(memberPath, [name])));
            }
        }

        return members;
    }

    /// <summary>
    /// The property path a selector reads, such as <c>"Price"</c> for <c>x =&gt; x.Price</c> or <c>"Blog.Name"</c> for
    /// <c>x =&gt; x.Blog.Name</c>; <see langword="null"/> for anything else.
    /// </summary>
    public static string? TranslatePropertyPath(LambdaExpressionSyntax lambda, INamedTypeSymbol root, SemanticModel model, CancellationToken cancellationToken)
    {
        var parameterSyntax = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Parameter,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized => parenthesized.ParameterList.Parameters[0],
            _ => null,
        };

        if (parameterSyntax is null
            || model.GetDeclaredSymbol(parameterSyntax, cancellationToken) is not IParameterSymbol parameter
            || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return null;
        }

        var translator = new ProjectionTranslator(model, parameter, root, LocationInfo.From(lambda.GetLocation()), cancellationToken);
        try
        {
            return translator.MemberPath(operation) is { Column: null, Rest.Count: > 0 } path
                && IsReadable(path, body)
                && EntityShapeBuilder.IsReadableColumn(path.Rest[path.Rest.Count - 1])
                    ? path.Path
                    : null;
        }
        catch (TranslationException)
        {
            return null;
        }
    }

    private int CaptureCount => _captureSpans.Count;

    // A reader that uses captured values closes over them; one that doesn't is static.
    private string ReaderLambda(string body)
    {
        var modifier = CaptureCount == 0 ? "static " : "";
        if (!_deferred && !_hoistReads)
        {
            return $"{modifier}({Reader}, {Ordinals}, {Entities}) => {ResolveValueOrdinals(ResolveCaptures(body))}";
        }

        // The row is read first, since the reader can't be kept; the result is built from what was read.
        var reads = string.Concat(_hoisted.Select((read, i) => $"var {HoistedName(i)} = {read}; "));
        return _deferred
            ? ResolveValueOrdinals(ResolveCaptures($"({Reader}, {Ordinals}, {Entities}) => {{ {reads}return {BuildHelper}(() => {body}); }}"))
            : ResolveValueOrdinals(ResolveCaptures($"{modifier}({Reader}, {Ordinals}, {Entities}) => {{ {reads}return {body}; }}"));
    }

    // Whether the row is read into locals first, because a lambda inside the projection reads it.
    private bool _hoistReads;

    // Whether a column or entity is read inside a lambda inside the projection.
    private bool _readsInLambda;

    // Notes a read inside a lambda inside the selector, which the reader's spans can't reach.
    private void NoteRead(SyntaxNode syntax)
    {
        for (var node = syntax.Parent; node is not null; node = node.Parent)
        {
            if (node is AnonymousFunctionExpressionSyntax lambda)
            {
                _readsInLambda |= !_parameter.DeclaringSyntaxReferences.Any(r => lambda.Span.Contains(r.Span));
                return;
            }
        }
    }

    // With collections, what the reader reads from the row goes in a local the result is built from later.
    private string Hoist(string read)
    {
        if (!_deferred && !_hoistReads)
        {
            return read;
        }

        _hoisted.Add(read);
        return HoistedName(_hoisted.Count - 1);
    }

    /// <summary>What starts the path of a value the projection computes, <c>=0</c>, as the runtime reads it.</summary>
    public const string ProjectedValuePrefix = "=";

    private static string HoistedName(int index) => "__kp_read" + index.ToString(CultureInfo.InvariantCulture);

    // Values are read after the property paths, whose number is known once the translation is done.
    private string ResolveValueOrdinals(string code)
    {
        for (var i = 0; i < _values.Count; i++)
        {
            code = code.Replace(ValueOrdinalPlaceholder(i), (_propertyPaths.Count + i).ToString(CultureInfo.InvariantCulture));
        }

        // Each collection's elements follow the entities.
        for (var i = 0; i < _collections.Count; i++)
        {
            code = code.Replace(CollectionIndexPlaceholder(i), (_entityPaths.Count + i).ToString(CultureInfo.InvariantCulture));
        }

        return code;
    }

    private static string ValueOrdinalPlaceholder(int index) => "__kpordinal" + index.ToString(CultureInfo.InvariantCulture) + "_";

    // A projection of the queried entity itself can select values of its collections, as the root of the SQL query.
    private bool AllowsValues
        => _group is null && !_readsNoMembers && !_isElement && _parameters.Count - (_groupSets?.Count ?? 0) == 1
            && _parameters[_parameter] is { Count: 1 } aliases && aliases[0] is { MemberPath: "", Path: "", IsEntity: true };

    /// <summary>
    /// A value computed from the row that the database can compute, such as <c>x.Price * x.Quantity</c>,
    /// <c>x.Name.ToUpper()</c> or <c>x.CreatedAt.AddDays(1)</c>: selected as a value computed in SQL, as EF Core
    /// computes a final projection, and read after the property paths; null for anything else, which C# computes.
    /// </summary>
    /// <param name="operation">The value.</param>
    /// <param name="asNullable">Whether it is read as a nullable type, null where SQL computes null, as a cast to one reads it.</param>
    private string? ComputedInSql(IOperation operation, bool asNullable = false)
    {
        if (!AllowsValues || operation.Syntax is not ExpressionSyntax expression || operation.Type is not { } type
            || operation.ConstantValue.HasValue || operation is IParenthesizedOperation
            || IsReadDirectly(operation)
            || !ReadsOnlyTheRow(expression))
        {
            return null;
        }

        // A value of a converted or an enum type would be read as the store's value.
        var underlying = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;
        if (underlying.TypeKind == TypeKind.Enum || EntityShapeBuilder.NeedsConverter(underlying) || EntityShapeBuilder.ScalarShape(type, "") is not { } shape)
        {
            return null;
        }

        var firstSlot = _valueSlots.Count;
        string template;
        try
        {
            template = PredicateTranslator.TranslateProjectedValue(expression, _parameter, _model, _valueSlots, _cancellationToken, groupSets: _groupSets);
        }
        catch (TranslationException)
        {
            _valueSlots.RemoveRange(firstSlot, _valueSlots.Count - firstSlot);
            return null;
        }

        for (var i = firstSlot; i < _valueSlots.Count; i++)
        {
            _valueSlots[i] = SlotCapture.Replace(_valueSlots[i], match =>
            {
                var span = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                _captureSpans.Add(span);
                return CapturePlaceholder(span);
            });
        }

        NoteFunctionReceivers(expression);

        var index = _values.Count;
        _values.Add(template);
        _valueIndexes[expression] = index;
        return Hoist(ReadColumn(shape, $"{Ordinals}[{ValueOrdinalPlaceholder(index)}]", throughNavigation: true, asNullable));
    }

    // A column or an entity, which the reader reads as it is.
    private bool IsReadDirectly(IOperation operation)
    {
        if (operation is not (IParameterReferenceOperation or IPropertyReferenceOperation) || MemberPath(operation) is not { } path)
        {
            return false;
        }

        try
        {
            return IsReadable(path, operation.Syntax);
        }
        catch (TranslationException)
        {
            return true;
        }
    }

    // Whether an expression reads the selector's parameter and no other lambda's, outside any lambda inside the selector.
    private bool ReadsOnlyTheRow(ExpressionSyntax expression)
    {
        for (var node = expression.Parent; node is not null; node = node.Parent)
        {
            if (node is AnonymousFunctionExpressionSyntax lambda)
            {
                if (!_parameter.DeclaringSyntaxReferences.Any(r => lambda.Span.Contains(r.Span)))
                {
                    return false;
                }

                break;
            }
        }

        var readsRow = false;
        foreach (var name in expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (_model.GetSymbolInfo(name, _cancellationToken).Symbol is not IParameterSymbol parameter)
            {
                continue;
            }

            if (!SymbolEqualityComparer.Default.Equals(parameter, _parameter))
            {
                // A parameter of a lambda inside the value, which only C# can run; except the element of a primitive
                // collection, such as s in x.Scores.Where(s => s > 3).Sum(), which the database reads from its array.
                if (parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction }
                    && !EntityShapeBuilder.IsReadableScalar(parameter.Type))
                {
                    return false;
                }

                continue;
            }

            readsRow = true;
        }

        return readsRow;
    }

    /// <summary>
    /// <c>Any</c>, <c>All</c>, a count or an aggregate of a collection navigation, such as <c>x.Posts.Count()</c>: a
    /// value the database computes, as EF Core selects it, which the reader reads after the property paths; null for
    /// any other expression.
    /// </summary>
    /// <param name="operation">The expression.</param>
    /// <param name="asNullable">
    /// Whether the value is read as a nullable type: null when <c>Average</c>, <c>Min</c> or <c>Max</c> has no rows,
    /// where the value type itself throws as in EF Core.
    /// </param>
    private string? CollectionValue(IOperation operation, bool asNullable)
    {
        if (!AllowsValues || operation is not (IInvocationOperation or IPropertyReferenceOperation)
            || operation.Syntax is not ExpressionSyntax expression || operation.Type is not { } type)
        {
            return null;
        }

        var firstSlot = _valueSlots.Count;
        if (PredicateTranslator.TranslateCollectionValue(expression, _parameter, _model, _valueSlots, _cancellationToken, _groupSets) is not { } template)
        {
            return null;
        }

        var underlying = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;
        if (underlying.TypeKind == TypeKind.Enum || EntityShapeBuilder.NeedsConverter(underlying)
            || EntityShapeBuilder.ScalarShape(type, "") is not { } shape)
        {
            throw Fail(expression, ReasonValueType);
        }

        // The variables the slots capture are numbered with the projection's own, in source order.
        for (var i = firstSlot; i < _valueSlots.Count; i++)
        {
            _valueSlots[i] = SlotCapture.Replace(_valueSlots[i], match =>
            {
                var span = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                _captureSpans.Add(span);
                return CapturePlaceholder(span);
            });
        }

        NoteFunctionReceivers(expression);

        var index = _values.Count;
        _values.Add(template);
        _valueIndexes[expression] = index;
        return Hoist(ReadColumn(shape, $"{Ordinals}[{ValueOrdinalPlaceholder(index)}]", throughNavigation: true, asNullable));
    }

    // EF.Functions is a static property, which the runtime reads from the tree as a captured value, in source order,
    // though no slot reads it: it is counted, so the variables after it keep their indexes.
    private void NoteFunctionReceivers(ExpressionSyntax expression)
    {
        foreach (var access in expression.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>())
        {
            if (_model.GetSymbolInfo(access, _cancellationToken).Symbol is IPropertySymbol
                {
                    IsStatic: true, Name: "Functions", ContainingType: { Name: "EF", ContainingNamespace: { Name: "EntityFrameworkCore", ContainingNamespace.Name: "Microsoft" } },
                })
            {
                _captureSpans.Add(access.SpanStart);
            }
        }
    }

    /// <summary>Replaces each capture placeholder in <paramref name="code"/> with its index in source order.</summary>
    private string ResolveCaptures(string code)
    {
        var index = 0;
        foreach (var span in _captureSpans)
        {
            code = code.Replace(CapturePlaceholder(span), index.ToString(CultureInfo.InvariantCulture));
            index++;
        }

        return code;
    }

    private static string CapturePlaceholder(int spanStart) => "__kpcapture" + spanStart.ToString(CultureInfo.InvariantCulture) + "_";

    private string Translate(IOperation operation)
    {
        _cancellationToken.ThrowIfCancellationRequested();

        if (_group is not null && TryGroupLeaf(operation, out var leaf, out _))
        {
            return leaf;
        }

        switch (operation)
        {
            // (int?)x.Posts.Max(p => p.Rating) is null when there are no posts, as in EF Core.
            case IConversionOperation conversion when IsNullableOf(conversion.Type, conversion.Operand.Type)
                && CollectionValue(conversion.Operand, asNullable: true) is { } nullableValue:
                return nullableValue;

            case IInvocationOperation or IPropertyReferenceOperation when CollectionValue(operation, asNullable: false) is { } value:
                return value;

            case IInvocationOperation or IPropertyReferenceOperation when ProjectedCollection(operation) is { } collection:
                return collection;

            // (int?)x.ShippedAt.Value.Year is null where SQL computes null, as in EF Core.
            case IConversionOperation conversion when IsNullableOf(conversion.Type, conversion.Operand.Type)
                && ComputedInSql(conversion.Operand, asNullable: true) is { } nullableComputed:
                return nullableComputed;

            case IConversionOperation conversion when IsNullableOf(conversion.Type, conversion.Operand.Type)
                && MemberPath(conversion.Operand) is { } path && IsReadable(path, conversion.Operand.Syntax):
                // (int?)x.Blog.Id is null when there is no blog, as in EF Core, rather than an error.
                return Member(path, conversion.Operand.Syntax, asNullable: true);

            // x as Cat is null for the rows of other types, as in EF Core, where a cast would throw.
            case IConversionOperation { IsTryCast: true } tryCast:
                return $"(({Translate(tryCast.Operand)}) as {NameOf(tryCast.Type!.WithNullableAnnotation(NullableAnnotation.NotAnnotated), tryCast.Syntax)})";

            case IConversionOperation conversion:
                return $"(({NameOf(conversion.Type!, conversion.Syntax)})({Translate(conversion.Operand)}))";

            case IParenthesizedOperation parenthesized:
                return Translate(parenthesized.Operand);

            case IAnonymousObjectCreationOperation anonymous:
                return "new { " + string.Join(", ", anonymous.Initializers.Select(i => Assignment(i, anonymous.Syntax))) + " }";

            case IObjectCreationOperation creation:
                return Creation(creation);

            case IInvocationOperation { TargetMethod: { IsStatic: true, Name: "Create" } method } invocation
                when method.ContainingType.ToDisplayString() == "System.ValueTuple":
                return $"global::System.ValueTuple.Create({Arguments(invocation.Arguments)})";

            case IParameterReferenceOperation or IPropertyReferenceOperation
                when MemberPath(operation) is { } path && IsReadable(path, operation.Syntax):
                return Member(path, operation.Syntax, asNullable: false);

            case IParameterReferenceOperation or IPropertyReferenceOperation when AliasedGroup(operation) is { } group:
                return Rebuild(group.Type, group.Aliases, group.Prefix, operation.Syntax);

            default:
                return ComputedInSql(operation) ?? Computed(operation.Syntax);
        }
    }

    // An expression computed in C# from the columns, entities and captured values it uses.
    private string Computed(SyntaxNode syntax)
    {
        _hasComputedValues = true;
        var rewritten = new ComputedWriter(this).Visit(syntax);
        return "(" + rewritten!.NormalizeWhitespace().ToFullString() + ")";
    }

    /// <summary>
    /// Whether a member path is read directly: a column or an entity, through reference navigations. A path that goes
    /// on past a column, such as <c>x.Created.Year</c>, is computed from the column instead.
    /// </summary>
    /// <exception cref="TranslationException">The path goes through a collection navigation, or a navigation of a joined entity.</exception>
    private static bool IsReadable(AliasedPath path, SyntaxNode syntax)
    {
        if (path.IsColumn)
        {
            return true;
        }

        var rest = path.Rest;
        for (var i = 0; i < rest.Count; i++)
        {
            var type = rest[i].Type;
            if (ConvertedTypes.ContainsProperty(rest[i]))
            {
                return i == rest.Count - 1;
            }

            if (EntityShapeBuilder.IsCollectionNavigation(type))
            {
                throw Fail(syntax, ReasonCollection);
            }

            var isLast = i == rest.Count - 1;
            if (EntityShapeBuilder.NavigationTarget(type) is null)
            {
                // A member of a complex struct is a column of its owner, and the struct itself is read whole from them.
                if (!isLast && EntityShapeBuilder.IsComplexStructCandidate(type))
                {
                    continue;
                }

                return isLast && (EntityShapeBuilder.IsReadableScalar(type) || EntityShapeBuilder.IsComplexStructCandidate(type));
            }

            // A joined entity is joined before any paging, which its navigations would have to follow.
            if (path.IsThroughJoin)
            {
                throw Fail(syntax, ReasonJoinedNavigation);
            }
        }

        return true;
    }

    // The code that reads a captured value, numbered in source order once the translation is done.
    private string Capture(ExpressionSyntax syntax)
    {
        var type = _model.GetTypeInfo(syntax, _cancellationToken).Type ?? throw Fail(syntax, ReasonLambda);
        _captureSpans.Add(syntax.SpanStart);
        return $"(({NameOf(type, syntax)}){Captures}[{CapturePlaceholder(syntax.SpanStart)}]!)";
    }

    private string Creation(IObjectCreationOperation creation)
    {
        if (creation.Type is not INamedTypeSymbol type || creation.Constructor is not { } constructor || !IsAccessible(constructor))
        {
            throw Fail(creation.Syntax, "the constructor must be accessible to generated code in the same assembly");
        }

        var code = $"new {NameOf(type, creation.Syntax)}({Arguments(creation.Arguments)})";
        if (creation.Initializer is not { Initializers.Length: > 0 } initializer)
        {
            return code;
        }

        return code + " { " + string.Join(", ", initializer.Initializers.Select(i => Assignment(i, creation.Syntax))) + " }";
    }

    // One member of an object or anonymous type initializer: Name = value.
    private string Assignment(IOperation initializer, SyntaxNode owner)
    {
        if (initializer is not ISimpleAssignmentOperation { Target: IMemberReferenceOperation target } assignment)
        {
            throw Fail(initializer.Syntax, ReasonInitializer);
        }

        var settable = target.Member switch
        {
            _ when target.Member.ContainingType.IsAnonymousType => true,
            IPropertySymbol { SetMethod: { } setter } => IsAccessible(setter),
            IFieldSymbol field => IsAccessible(field),
            _ => false,
        };
        if (!settable)
        {
            throw Fail(owner, $"'{target.Member.Name}' must be settable by generated code in the same assembly");
        }

        var code = $"{target.Member.Name} = {Translate(assignment.Value)}";
        RecordGroupMember(target.Member.Name, assignment.Value);
        return code;
    }

    /// <summary>
    /// The members a parameter, or a member chain of one, stands for when it is a value of an anonymous type made of
    /// aliased members, such as the pair <c>x</c> of an earlier join; null for anything else.
    /// </summary>
    private (INamedTypeSymbol Type, IReadOnlyList<Alias> Aliases, string Prefix)? AliasedGroup(IOperation operation)
    {
        if (_group is not null || _readsNoMembers || operation.Type is not INamedTypeSymbol { IsAnonymousType: true } type)
        {
            return null;
        }

        var names = new List<string>();
        while (operation is IPropertyReferenceOperation { Instance: { } instance, Property: var property })
        {
            names.Insert(0, property.Name);
            operation = instance;
        }

        if (operation is not IParameterReferenceOperation { Parameter: var parameter } || !_parameters.TryGetValue(parameter, out var aliases))
        {
            return null;
        }

        var prefix = string.Join(".", names);
        var members = aliases.Where(a => prefix.Length == 0 || a.MemberPath.StartsWith(prefix + ".", StringComparison.Ordinal)).ToList();
        return members.Count == 0 ? null : (type, members, prefix);
    }

    /// <summary>
    /// Rebuilds a value of an anonymous type from what its members stand for: the same anonymous type, since it has the
    /// same members in the same order in the same assembly. A member that stands for nothing, a computed one, cannot be.
    /// </summary>
    private string Rebuild(INamedTypeSymbol type, IReadOnlyList<Alias> aliases, string prefix, SyntaxNode syntax)
    {
        var members = new List<string>();
        foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
        {
            var path = Alias.Combine(prefix, [property.Name]);
            if (aliases.FirstOrDefault(a => a.MemberPath == path) is { } alias)
            {
                members.Add(property.Name + " = " + alias switch
                {
                    { Property: { } column } => Column(alias.Entity, column, alias.Path, syntax, asNullable: false),
                    { ScalarType: { } scalar } => ScalarColumn(scalar, alias.Path, syntax, asNullable: false),
                    _ => Entity(alias.Entity, alias.Path, syntax),
                });
            }
            else if (property.Type is INamedTypeSymbol { IsAnonymousType: true } nested && aliases.Any(a => a.MemberPath.StartsWith(path + ".", StringComparison.Ordinal)))
            {
                members.Add(property.Name + " = " + Rebuild(nested, aliases, path, syntax));
            }
            else
            {
                throw Fail(syntax, $"the member '{property.Name}' is computed, so it cannot be read back; select it again from the entities");
            }
        }

        return "new { " + string.Join(", ", members) + " }";
    }

    private string Arguments(IEnumerable<IArgumentOperation> arguments)
        => string.Join(", ", arguments.Select(a => Translate(a.Value)));

    /// <summary>
    /// The member chain a member access reads from a lambda parameter, such as <c>x.Blog.Name</c>, through what the
    /// parameter and its members stand for; <see langword="null"/> for anything else.
    /// </summary>
    private AliasedPath? MemberPath(IOperation operation)
    {
        // A group, or a query projected from groups, has no entity to read members of.
        if (_group is not null || _readsNoMembers)
        {
            return null;
        }

        return Alias.Resolve(operation, _parameters);
    }

    // A path through reference navigations to a column, which is read, or to an entity, which the runtime reads.
    private string Member(AliasedPath path, SyntaxNode syntax, bool asNullable)
    {
        if (path.Column is { } column)
        {
            return Column(path.Owner, column, path.Prefix, syntax, asNullable);
        }

        if (path.ScalarType is { } scalar)
        {
            return ScalarColumn(scalar, path.Prefix, syntax, asNullable);
        }

        var entity = path.Owner;
        var rest = path.Rest;
        for (var i = 0; i < rest.Count; i++)
        {
            var property = rest[i];
            var isLast = i == rest.Count - 1;

            // A mutable struct can be a complex type or a column with a converter: its reader reads either, as the
            // model says.
            if (isLast && EntityShapeBuilder.IsReadableColumn(property) && !EntityShapeBuilder.IsComplexStructCandidate(property.Type))
            {
                return Column(entity, property, path.Path, syntax, asNullable);
            }

            if (EntityShapeBuilder.IsCollectionNavigation(property.Type))
            {
                throw Fail(syntax, ReasonCollection);
            }

            entity = EntityShapeBuilder.NavigationTarget(property.Type)
                ?? (EntityShapeBuilder.IsComplexStructCandidate(property.Type) ? (INamedTypeSymbol)property.Type : null)
                ?? throw Fail(syntax, $"'{property.Name}' is neither a column nor a navigation that KetPsi.EntityFrameworkCore can read");
        }

        return Entity(entity, path.Path, syntax);
    }

    private string Column(INamedTypeSymbol entity, IPropertySymbol property, string path, SyntaxNode syntax, bool asNullable)
    {
        var shape = PropertyShape(entity, property, syntax);
        var ordinal = Ordinal(_propertyPaths.Count);
        _propertyPaths.Add(path);
        NoteRead(syntax);
        return Hoist(ReadColumn(shape, ordinal, throughNavigation: ThroughNavigation(path), asNullable));
    }

    // The column of a scalar result of SqlQuery: a null in it throws for a value type, as Nullable<T> does in EF Core.
    private string ScalarColumn(ITypeSymbol type, string path, SyntaxNode syntax, bool asNullable)
    {
        var shape = EntityShapeBuilder.ScalarShape(type, path) ?? throw Fail(syntax, $"the type '{type.ToDisplayString()}' cannot be read");
        var ordinal = Ordinal(_propertyPaths.Count);
        _propertyPaths.Add(path);
        NoteRead(syntax);
        return Hoist(ReadColumn(shape, ordinal, throughNavigation: true, asNullable));
    }

    // Whether a column path goes through a navigation or a joined entity, either of which can be missing: a left join's
    // entity is missing for an outer row without a match.
    private static bool ThroughNavigation(string path) => path.IndexOf('.') >= 0;

    /// <summary>
    /// The name a column path ends with to read an entity's key: the runtime reads its first key column, whose null
    /// tells a left join's missing entity, as EF Core tests it.
    /// </summary>
    internal const string KeyName = "<key>";

    // p == null or p != null of a joined entity, as the key column's null; null for any other comparison.
    private string? JoinedEntityNullTest(IBinaryOperation test)
    {
        static IOperation Unwrapped(IOperation operation)
        {
            while (operation is IConversionOperation conversion)
            {
                operation = conversion.Operand;
            }

            return operation;
        }

        var (left, right) = (Unwrapped(test.LeftOperand), Unwrapped(test.RightOperand));
        var entity = right.ConstantValue is { HasValue: true, Value: null } ? left : left.ConstantValue is { HasValue: true, Value: null } ? right : null;
        // A joined entity is missing from a left join's row; the queried one from the row of nulls of DefaultIfEmpty.
        if (entity is not (IParameterReferenceOperation or IPropertyReferenceOperation)
            || MemberPath(entity) is not { IsColumn: false, Rest.Count: 0 } path
            || !path.IsThroughJoin && !(entity is IParameterReferenceOperation && path.Prefix.Length == 0))
        {
            return null;
        }

        var ordinal = Ordinal(_propertyPaths.Count);
        _propertyPaths.Add(path.Prefix.Length == 0 ? KeyName : path.Prefix + "." + KeyName);
        NoteRead(test.Syntax);
        var isNull = $"{Reader}.IsDBNull({ordinal})";
        return Hoist(test.OperatorKind == BinaryOperatorKind.Equals ? $"({isNull})" : $"(!{isNull})");
    }

    private PropertyShape PropertyShape(INamedTypeSymbol entity, IPropertySymbol property, SyntaxNode syntax)
        => Shape(entity).Properties.FirstOrDefault(p => p.Name == property.Name)
            ?? throw Fail(syntax, $"'{property.Name}' is not a mapped property: it has no setter, or it is [NotMapped]");

    private static string Ordinal(int index) => $"{Ordinals}[{index.ToString(CultureInfo.InvariantCulture)}]";

    /// <summary>The code that reads a property's column at <paramref name="ordinal"/>, as the property's type needs it.</summary>
    /// <param name="shape">The property.</param>
    /// <param name="ordinal">The C# of the ordinal.</param>
    /// <param name="throughNavigation">Whether the column is read through a navigation, which can be missing.</param>
    /// <param name="asNullable">Whether the value is read as a nullable type, null for a database null.</param>
    internal static string ReadColumn(PropertyShape shape, string ordinal, bool throughNavigation, bool asNullable)
    {
        var call = shape.Read == ReadMethod.GetFieldValue
            ? $"{Reader}.GetFieldValue<{shape.ValueTypeName}>({ordinal})"
            : $"{Reader}.{shape.Read}({ordinal})";
        var isNullableValue = shape.TypeName.EndsWith("?", StringComparison.Ordinal);
        var valueType = isNullableValue ? shape.TypeName.Substring(0, shape.TypeName.Length - 1) : shape.TypeName;

        // Enums are read as their underlying number.
        if (shape.Read != ReadMethod.GetFieldValue && shape.ValueTypeName is not null)
        {
            call = $"({valueType}){call}";
        }

        if (asNullable)
        {
            return $"({Reader}.IsDBNull({ordinal}) ? ({valueType}?)null : ({valueType}?){call})";
        }

        if (shape.CanBeNull)
        {
            // A non-nullable reference property can still hold a database null, as it does in EF Core.
            return isNullableValue
                ? $"({Reader}.IsDBNull({ordinal}) ? ({valueType}?)null : {call})"
                : $"({Reader}.IsDBNull({ordinal}) ? null! : {call})";
        }

        // A value read through an optional navigation is null when there is no related entity, which EF Core reports.
        return throughNavigation
            ? $"({Reader}.IsDBNull({ordinal}) ? throw new global::System.InvalidOperationException(global::KetPsi.EntityFrameworkCore.Infrastructure.NullValue.Message) : {call})"
            : call;
    }

    private string Entity(INamedTypeSymbol entity, string path, SyntaxNode syntax)
    {
        var index = _entityPaths.Count;
        _entityPaths.Add(path);

        var shape = Shape(entity);
        if (!_entities.Contains(shape))
        {
            _entities.Add(shape);
        }

        NoteRead(syntax);
        return Hoist($"(({NameOf(entity, syntax)}){Entities}[{index.ToString(CultureInfo.InvariantCulture)}]!)");
    }

    private EntityShape Shape(INamedTypeSymbol entity)
    {
        var name = EntityDiscovery.TypeName(entity);
        if (!_shapes.TryGetValue(name, out var shape))
        {
            _shapes.Add(name, shape = EntityShapeBuilder.Build(entity, Compilation, _location));
        }

        return shape;
    }

    // Types the reader names must be accessible to the generated code, which lives in the same assembly. Nullable
    // annotations are kept, so a cast such as (string?) means the same to the generated code's nullable analysis.
    private string NameOf(ITypeSymbol type, SyntaxNode syntax)
        => IsAccessible(type)
            ? type.ToDisplayString(AnnotatedFormat)
            : throw Fail(syntax, $"the type '{type.ToDisplayString()}' must be accessible to generated code in the same assembly");

    private bool IsAccessible(ISymbol symbol) => Compilation.IsSymbolAccessibleWithin(symbol, Compilation.Assembly);

    // A constant written so it keeps its type: literals as they are, enums and narrow numbers with a cast.
    private string Constant(object? value, ITypeSymbol? type, SyntaxNode syntax)
    {
        var name = type is null ? null : NameOf(type, syntax);
        if (value is null)
        {
            return name is null ? "null" : $"(({name})null)";
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum })
        {
            return $"(({name})({Number(value)}))";
        }

        return value switch
        {
            string s => SymbolDisplay.FormatLiteral(s, quote: true),
            char c => SymbolDisplay.FormatLiteral(c, quote: true),
            bool b => b ? "true" : "false",
            int or long or ulong or uint or float or double or decimal => Number(value),
            _ => $"(({name})({Number(value)}))",
        };
    }

    private static string Number(object value) => value switch
    {
        float f when float.IsNaN(f) => "global::System.Single.NaN",
        float f when float.IsPositiveInfinity(f) => "global::System.Single.PositiveInfinity",
        float f when float.IsNegativeInfinity(f) => "global::System.Single.NegativeInfinity",
        double d when double.IsNaN(d) => "global::System.Double.NaN",
        double d when double.IsPositiveInfinity(d) => "global::System.Double.PositiveInfinity",
        double d when double.IsNegativeInfinity(d) => "global::System.Double.NegativeInfinity",
        float f => f.ToString("R", CultureInfo.InvariantCulture) + "F",
        double d => d.ToString("R", CultureInfo.InvariantCulture) + "D",
        decimal m => m.ToString(CultureInfo.InvariantCulture) + "M",
        long l => l.ToString(CultureInfo.InvariantCulture) + "L",
        ulong u => u.ToString(CultureInfo.InvariantCulture) + "UL",
        uint u => u.ToString(CultureInfo.InvariantCulture) + "U",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    private static bool IsNullableOf(ITypeSymbol? type, ITypeSymbol? underlying)
        => type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            && SymbolEqualityComparer.Default.Equals(nullable.TypeArguments[0], underlying);

    private static TranslationException Fail(SyntaxNode syntax, string reason) => new(Unsupported(syntax, reason));

    /// <summary>Rewrites a computed expression so it compiles in the generated code with the same meaning.</summary>
    private sealed class ComputedWriter(ProjectionTranslator translator) : CSharpSyntaxRewriter
    {
        private SemanticModel Model => translator._model;

        private CancellationToken CancellationToken => translator._cancellationToken;

        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            if (node is not ExpressionSyntax expression || IsMemberName(expression))
            {
                return base.Visit(node);
            }

            if (Replacement(expression) is { } code)
            {
                // The type of a cast or a type test stays a type.
                return expression is TypeSyntax && SyntaxFacts.IsInTypeOnlyContext(expression)
                    ? SyntaxFactory.ParseTypeName(code)
                    : SyntaxFactory.ParseExpression(code);
            }

            return base.Visit(node);
        }

        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (Model.GetOperation(node, CancellationToken) is not IInvocationOperation { TargetMethod: var method })
            {
                return base.VisitInvocationExpression(node);
            }

            if (method.IsExtensionMethod && node.Expression is MemberAccessExpressionSyntax extension)
            {
                // Called as a static method, which needs no using directive for the extension's namespace.
                var receiver = Visit(extension.Expression)!.ToFullString();
                var arguments = node.ArgumentList.Arguments.Select(a => Visit(a.Expression)!.ToFullString());
                var reduced = method.ReducedFrom ?? method;
                var typeArguments = extension.Name is GenericNameSyntax generic ? Visit(generic.TypeArgumentList)!.ToFullString() : "";
                return SyntaxFactory.ParseExpression(
                    $"{translator.NameOf(reduced.ContainingType, node)}.{method.Name}{typeArguments}({string.Join(", ", new[] { receiver }.Concat(arguments))})");
            }

            if (!method.IsStatic && node.Expression is IdentifierNameSyntax or GenericNameSyntax)
            {
                throw Fail(node, ReasonInstanceMethod);
            }

            // A method of a string read from a nullable column returns null without it, as the SQL EF Core sends does.
            if (!method.IsStatic && method.ContainingType.SpecialType == SpecialType.System_String && !method.ReturnType.IsValueType
                && node.Expression is MemberAccessExpressionSyntax { Expression: var target, Name: var name } && IsColumn(target))
            {
                return SyntaxFactory.ParseExpression($"{Visit(target)!.ToFullString()}?.{name}{Visit(node.ArgumentList)!.ToFullString()}");
            }

            return base.VisitInvocationExpression(node);
        }

        // The C# that replaces the expression, or null to rewrite its parts.
        private string? Replacement(ExpressionSyntax expression)
        {
            var operation = Model.GetOperation(expression, CancellationToken);

            if (translator._group is not null && operation is not null)
            {
                if (translator.TryGroupLeaf(operation, out var leaf, out _))
                {
                    return leaf;
                }

                if (operation is IParameterReferenceOperation { Parameter: var parameter } && translator.IsGroupParameter(parameter))
                {
                    throw FailGroup(expression, ReasonGroupItself);
                }
            }

            // A value of a collection navigation, which the database computes.
            if (operation is IConversionOperation { IsImplicit: false } valueConversion && IsNullableOf(valueConversion.Type, valueConversion.Operand.Type)
                && translator.CollectionValue(valueConversion.Operand, asNullable: true) is { } nullableValue)
            {
                return nullableValue;
            }

            if (operation is not null && translator.CollectionValue(operation, asNullable: false) is { } value)
            {
                return value;
            }

            if (operation is not null && translator.ProjectedCollection(operation) is { } collection)
            {
                return collection;
            }

            // The largest part the database can compute, as EF Core computes it in SQL; a cast to nullable reads its null.
            if (operation is IConversionOperation { IsImplicit: false } computedConversion && IsNullableOf(computedConversion.Type, computedConversion.Operand.Type)
                && translator.ComputedInSql(computedConversion.Operand, asNullable: true) is { } nullableComputed)
            {
                return nullableComputed;
            }

            if (operation is not null && translator.ComputedInSql(operation) is { } computed)
            {
                return computed;
            }

            // A joined entity tested for null, as a left join's missing one is: its key is read, not the entity.
            if (operation is IBinaryOperation { OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } test
                && translator.JoinedEntityNullTest(test) is { } nullTest)
            {
                return nullTest;
            }

            // A column or entity of the lambda's parameter, read like any projected member.
            if (operation is IParameterReferenceOperation or IPropertyReferenceOperation
                && translator.MemberPath(operation) is { } path && IsReadable(path, expression))
            {
                return translator.Member(path, expression, asNullable: false);
            }

            if (operation is IParameterReferenceOperation or IPropertyReferenceOperation && translator.AliasedGroup(operation) is { } group)
            {
                return translator.Rebuild(group.Type, group.Aliases, group.Prefix, expression);
            }

            if (operation is IConversionOperation { IsImplicit: false } conversion && IsNullableOf(conversion.Type, conversion.Operand.Type)
                && translator.MemberPath(conversion.Operand) is { } nullablePath && IsReadable(nullablePath, expression))
            {
                return translator.Member(nullablePath, expression, asNullable: true);
            }

            if (expression is not LiteralExpressionSyntax && Model.GetConstantValue(expression, CancellationToken) is { HasValue: true } constant)
            {
                return translator.Constant(constant.Value, Model.GetTypeInfo(expression, CancellationToken).Type, expression);
            }

            if (expression is ThisExpressionSyntax or BaseExpressionSyntax)
            {
                throw Fail(expression, ReasonThis);
            }

            var symbol = Model.GetSymbolInfo(expression, CancellationToken).Symbol;
            if (IsCaptured(expression, symbol))
            {
                return translator.Capture(expression);
            }

            return symbol switch
            {
                INamespaceSymbol @namespace when expression is NameSyntax or MemberAccessExpressionSyntax => "global::" + @namespace.ToDisplayString(),
                ITypeSymbol type when expression is NameSyntax or MemberAccessExpressionSyntax => translator.NameOf(type, expression),

                // A static method named without its type, from the same class or a using static directive. Only the
                // name's parts are rewritten, such as its type arguments: the name itself would be replaced again.
                IMethodSymbol { IsStatic: true } method when expression is SimpleNameSyntax name && !IsMemberName(expression)
                    => translator.NameOf(method.ContainingType, expression) + "." + base.Visit(name)!.ToFullString(),
                _ => null,
            };
        }

        // Values the compiler captures in the tree: locals and parameters of the enclosing method, members of the
        // enclosing instance, and static fields and properties.
        private bool IsCaptured(ExpressionSyntax expression, ISymbol? symbol)
        {
            switch (symbol)
            {
                case ILocalSymbol:
                    return true;
                case IParameterSymbol parameter:
                    return !IsDeclaredIn(parameter, translator._parameter);
                case IFieldSymbol { IsConst: false } or IPropertySymbol when symbol.IsStatic:
                    return expression is SimpleNameSyntax or MemberAccessExpressionSyntax;
                case IFieldSymbol { IsConst: false } or IPropertySymbol:
                    return expression is SimpleNameSyntax
                        || expression is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax };
                default:
                    return false;
            }
        }

        // The selector's own parameter, or one of a lambda inside it, is not a captured value.
        private static bool IsDeclaredIn(IParameterSymbol parameter, IParameterSymbol selectorParameter)
        {
            if (SymbolEqualityComparer.Default.Equals(parameter, selectorParameter))
            {
                return true;
            }

            var selector = selectorParameter.ContainingSymbol.DeclaringSyntaxReferences.FirstOrDefault();
            return selector is not null
                && parameter.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == selector.SyntaxTree && selector.Span.Contains(r.Span));
        }

        private bool IsColumn(ExpressionSyntax expression)
            => Model.GetOperation(expression, CancellationToken) is IPropertyReferenceOperation operation
                && translator.MemberPath(operation) is { } path
                && IsReadable(path, expression)
                && (path.IsColumn || path.Rest.Count > 0 && EntityShapeBuilder.IsReadableColumn(path.Rest[path.Rest.Count - 1]));

        // The name after the dot in a member access, which belongs to the expression before it.
        private static bool IsMemberName(ExpressionSyntax expression)
            => expression.Parent is MemberAccessExpressionSyntax access && access.Name == expression
                || expression.Parent is MemberBindingExpressionSyntax;
    }

    private static DiagnosticInfo Unsupported(SyntaxNode syntax, string reason)
        => DiagnosticInfo.Create(DiagnosticDescriptors.ProjectionNotSupported, LocationInfo.From(syntax.GetLocation()), syntax.ToString(), reason);
}
