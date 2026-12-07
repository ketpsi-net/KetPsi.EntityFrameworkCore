using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Translates an <c>Include</c> or <c>ThenInclude</c> lambda, which must read a navigation of its parameter:
/// <c>x =&gt; x.Posts</c>, or of a type derived from it through a cast, <c>x =&gt; ((Dog)x).Collars</c> or
/// <c>x =&gt; (x as Cat)!.Toy</c>, or a chain of them through references, <c>x =&gt; x.Blog.Author</c>.
/// </summary>
internal static class IncludePathTranslator
{
    internal const string ReasonFiltered =
        "a filtered include is Where, then OrderBy and ThenBy, then Skip and Take on the collection, such as x => x.Posts.Where(p => p.IsPublic).OrderBy(p => p.Title).Take(3)";

    internal const string ReasonFilterOrdering = "an ordering of a filtered include must read a property of the related entity, or a path through its references";

    internal const string ReasonNotNavigation = "it must read a navigation of the entity, such as x => x.Posts";

    public static (IncludePath? Path, DiagnosticInfo? Diagnostic) Translate(
        LambdaExpressionSyntax lambda, SemanticModel model, CancellationToken cancellationToken)
    {
        var parameterSyntax = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Parameter,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized => parenthesized.ParameterList.Parameters[0],
            _ => null,
        };

        var body = lambda.Body as ExpressionSyntax;
        var stripped = body is null ? null : PredicateTranslator.StripParentheses(body);
        if (parameterSyntax is not null
            && model.GetDeclaredSymbol(parameterSyntax, cancellationToken) is IParameterSymbol { Type: INamedTypeSymbol } parameter
            && stripped is MemberAccessExpressionSyntax)
        {
            // A navigation, or a chain of them through references, such as x => x.Blog.Author.
            return Chain(stripped, parameter, model, cancellationToken) is { } chain
                ? (Path(chain), null)
                : Reject(lambda, ReasonNotNavigation);
        }

        if (stripped is InvocationExpressionSyntax && parameterSyntax is not null
            && model.GetDeclaredSymbol(parameterSyntax, cancellationToken) is IParameterSymbol { Type: INamedTypeSymbol owner } includeParameter)
        {
            return TranslateFiltered(lambda, stripped, owner, includeParameter, model, cancellationToken);
        }

        return Reject(lambda, ReasonNotNavigation);
    }

    // The path of a chain of navigations; the entities between its first and last are read too.
    private static IncludePath Path(IReadOnlyList<ChainLink> chain, IncludeFilterModel? filter = null)
        => new(
            string.Join(".", chain.Select(static l => l.Name)),
            chain[0].Declaring,
            chain[chain.Count - 1].Target,
            filter,
            chain.Take(chain.Count - 1).Select(static l => l.Target).ToList());

    /// <summary>
    /// The navigations an expression reads from the parameter, in order: <c>x.Blog.Author</c> is <c>Blog</c> then
    /// <c>Author</c>. Each can be read through a cast to a derived type, such as <c>((Dog)x).Collars</c> or
    /// <c>(x.Pet as Cat)!.Toy</c>. <see langword="null"/> when it reads anything else.
    /// </summary>
    private static List<ChainLink>? Chain(ExpressionSyntax expression, IParameterSymbol parameter, SemanticModel model, CancellationToken cancellationToken)
    {
        if (PredicateTranslator.StripParentheses(expression) is not MemberAccessExpressionSyntax member
            || model.GetSymbolInfo(member, cancellationToken).Symbol is not IPropertySymbol property
            || EntityShapeBuilder.NavigationTarget(property.Type) is not { } target)
        {
            return null;
        }

        var (operand, castType) = Cast(PredicateTranslator.StripParentheses(member.Expression), model, cancellationToken);
        List<ChainLink> chain;
        INamedTypeSymbol read;
        if (PredicateTranslator.StripParentheses(operand) is IdentifierNameSyntax identifier
            && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier, cancellationToken).Symbol, parameter))
        {
            chain = [];
            read = (INamedTypeSymbol)parameter.Type;
        }
        else if (Chain(operand, parameter, model, cancellationToken) is { } before && !before[before.Count - 1].IsCollection)
        {
            chain = before;
            read = before[before.Count - 1].Target;
        }
        else
        {
            return null;
        }

        var declaring = read;
        if (castType is not null)
        {
            if (!SymbolEqualityComparer.Default.Equals(castType, read) && !DerivesFrom(castType, read))
            {
                return null;
            }

            declaring = castType;
        }

        chain.Add(new ChainLink(NavigationName(property, read), declaring, target, EntityShapeBuilder.IsCollectionNavigation(property.Type)));
        return chain;
    }

    // A cast to a class, (Cat)x or x as Cat, through a null-forgiving operator: the expression cast and the type;
    // otherwise the expression and null.
    private static (ExpressionSyntax Operand, INamedTypeSymbol? Type) Cast(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
    {
        if (expression is PostfixUnaryExpressionSyntax suppressed && suppressed.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SuppressNullableWarningExpression))
        {
            return Cast(PredicateTranslator.StripParentheses(suppressed.Operand), model, cancellationToken);
        }

        var (operand, typeSyntax) = expression switch
        {
            CastExpressionSyntax cast => (cast.Expression, cast.Type),
            BinaryExpressionSyntax binary when binary.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.AsExpression) && binary.Right is TypeSyntax type => (binary.Left, type),
            _ => (expression, (TypeSyntax?)null),
        };

        return typeSyntax is not null && model.GetTypeInfo(typeSyntax, cancellationToken).Type is INamedTypeSymbol { TypeKind: TypeKind.Class } castType
            ? (operand, castType)
            : (operand, null);
    }

    // x => x.Posts.Where(...).OrderBy(...).ThenBy(...).Skip(n).Take(m): the operators in that order, each optional.
    private static (IncludePath? Path, DiagnosticInfo? Diagnostic) TranslateFiltered(
        LambdaExpressionSyntax lambda, ExpressionSyntax body, INamedTypeSymbol owner, IParameterSymbol parameter, SemanticModel model, CancellationToken cancellationToken)
    {
        // The calls, innermost first, down to the navigation they start from.
        var calls = new List<IInvocationOperation>();
        var operation = model.GetOperation(body, cancellationToken);
        while (operation is IInvocationOperation { TargetMethod: { } method } call
            && (method.ReducedFrom ?? method).ContainingType.ToDisplayString() == KnownTypes.Enumerable
            && method.Name is "Where" or "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" or "Skip" or "Take")
        {
            calls.Insert(0, call);
            operation = call.Arguments[0].Value;
            while (operation is IConversionOperation conversion)
            {
                operation = conversion.Operand;
            }
        }

        // The collection navigation of the parameter, or at the end of a chain of references from it.
        if (operation is not IPropertyReferenceOperation { Property: var navigation, Syntax: ExpressionSyntax navigationSyntax }
            || Chain(navigationSyntax, parameter, model, cancellationToken) is not { } chain
            || !EntityShapeBuilder.IsCollectionNavigation(navigation.Type)
            || EntityShapeBuilder.NavigationTarget(navigation.Type) is not { } target
            || calls.Count == 0)
        {
            return Reject(lambda, ReasonFiltered);
        }

        var writer = new CapturedValueWriter(model, parameter, cancellationToken);
        var slots = new List<string>();
        string? predicate = null;
        var orderings = new List<string>();
        string? skip = null;
        string? take = null;
        var stage = 0;
        try
        {
            foreach (var call in calls)
            {
                var argument = call.Arguments[1].Value.Syntax;
                switch (call.TargetMethod.Name)
                {
                    case "Where" when stage == 0 && Lambda(argument) is { } condition:
                        var translated = PredicateTranslator.TranslateElementPredicate(condition, model, slots, cancellationToken);
                        predicate = predicate is null ? translated : $"new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.AndTemplate({predicate}, {translated})";
                        break;
                    case "OrderBy" or "OrderByDescending" when stage <= 1 && Lambda(argument) is { } key:
                    case "ThenBy" or "ThenByDescending" when stage == 2 && Lambda(argument) is { } thenKey:
                        var keyLambda = Lambda(argument)!;
                        if (ProjectionTranslator.TranslatePropertyPath(keyLambda, target, model, cancellationToken) is not { } path)
                        {
                            return Reject(keyLambda, ReasonFilterOrdering);
                        }

                        var descending = call.TargetMethod.Name.EndsWith("Descending", StringComparison.Ordinal) ? "true" : "false";
                        orderings.Add($"new global::KetPsi.EntityFrameworkCore.Infrastructure.CollectionOrdering(\"{path}\", {descending})");
                        stage = 2;
                        break;
                    case "Skip" when stage <= 2 && skip is null && take is null:
                        skip = Count(writer, (ExpressionSyntax)argument, body);
                        stage = 3;
                        break;
                    case "Take" when take is null:
                        take = Count(writer, (ExpressionSyntax)argument, body);
                        stage = 4;
                        break;
                    default:
                        return Reject(lambda, ReasonFiltered);
                }
            }
        }
        catch (TranslationException exception)
        {
            return (null, exception.Diagnostic);
        }

        var model_ = predicate is null
            ? null
            : new PredicateModel(predicate, slots.Select(s => writer.ResolveCaptures(s, body)).ToEquatableArray(), ReadsBody: false, ReadsCaptures: slots.Count > 0);
        var filter = new IncludeFilterModel(
            string.Join(" ", body.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
            model_,
            orderings.ToEquatableArray(),
            skip,
            take);
        return (Path(chain, filter), null);
    }

    /// <summary>
    /// The entities a string include path can reach from <paramref name="entity"/>: the targets of its navigations and
    /// of those of the types derived from it, and so on from each of them.
    /// </summary>
    internal static IReadOnlyList<INamedTypeSymbol> Reachable(INamedTypeSymbol entity, Compilation compilation, CancellationToken cancellationToken)
    {
        var classes = EntityDiscovery.DerivedClasses(compilation, cancellationToken);
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default) { entity };
        var queue = new Queue<INamedTypeSymbol>();
        queue.Enqueue(entity);
        var reachable = new List<INamedTypeSymbol>();
        while (queue.Count > 0)
        {
            var type = queue.Dequeue();
            var types = classes.Where(c => DerivesFrom(c, type)).Prepend(type);
            foreach (var property in types.SelectMany(static t => Properties(t)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (EntityShapeBuilder.NavigationTarget(property.Type) is { TypeKind: TypeKind.Class } target && seen.Add(target))
                {
                    reachable.Add(target);
                    queue.Enqueue(target);
                }
            }
        }

        return reachable;
    }

    // A type's properties and those of its bases.
    private static IEnumerable<IPropertySymbol> Properties(INamedTypeSymbol type)
    {
        for (var current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>())
            {
                if (!property.IsStatic && !property.IsIndexer)
                {
                    yield return property;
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

    /// <summary>
    /// The name the runtime finds a navigation by: its own name when the included entity has it, or for a navigation of
    /// a derived type, the name with the type that declares it, such as <c>Cat:Toy</c>.
    /// </summary>
    internal static string NavigationName(IPropertySymbol navigation, INamedTypeSymbol entity)
    {
        for (var type = entity; type is not null; type = type.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(type, navigation.ContainingType))
            {
                return navigation.Name;
            }
        }

        return navigation.ContainingType.Name + ":" + navigation.Name;
    }

    // A count of Skip or Take: a constant as it is, anything else computed from the captures.
    private static string Count(CapturedValueWriter writer, ExpressionSyntax count, SyntaxNode body)
        => writer.ResolveCaptures(writer.Write(count), body);

    private static LambdaExpressionSyntax? Lambda(SyntaxNode syntax)
    {
        while (syntax is ParenthesizedExpressionSyntax parenthesized)
        {
            syntax = parenthesized.Expression;
        }

        return syntax as LambdaExpressionSyntax;
    }

    private static (IncludePath? Path, DiagnosticInfo? Diagnostic) Reject(LambdaExpressionSyntax lambda, string reason)
        => (null, DiagnosticInfo.Create(
            DiagnosticDescriptors.IncludePathNotSupported, LocationInfo.From(lambda.GetLocation()), lambda.ToString(), reason));
}

/// <summary>
/// A translated include lambda: the navigation, the entity that declares it, the entity it includes, and the operators
/// of a filtered include.
/// </summary>
internal sealed record IncludePath(
    string Navigation, INamedTypeSymbol Source, INamedTypeSymbol Target, IncludeFilterModel? Filter = null, IReadOnlyList<INamedTypeSymbol>? Between = null);

/// <summary>One navigation of a chain: its name, the type it is read on, the entity it leads to, and whether it is a collection.</summary>
internal sealed record ChainLink(string Name, INamedTypeSymbol Declaring, INamedTypeSymbol Target, bool IsCollection);
