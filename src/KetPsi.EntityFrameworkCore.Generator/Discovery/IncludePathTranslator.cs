using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Translates an <c>Include</c> or <c>ThenInclude</c> lambda, which must read one navigation of its parameter:
/// <c>x =&gt; x.Posts</c>, or of a type derived from it through a cast, <c>x =&gt; ((Dog)x).Collars</c> or
/// <c>x =&gt; (x as Cat)!.Toy</c>.
/// </summary>
internal static class IncludePathTranslator
{
    internal const string ReasonFiltered =
        "a filtered include is Where, then OrderBy and ThenBy, then Skip and Take on the collection, such as x => x.Posts.Where(p => p.IsPublic).OrderBy(p => p.Title).Take(3)";

    internal const string ReasonFilterOrdering = "an ordering of a filtered include must read a property of the related entity, or a path through its references";

    internal const string ReasonMultiLevel = "a path is one navigation, such as x => x.Posts; use ThenInclude for the next level";

    internal const string ReasonNotNavigation = "it must read a navigation of the entity, such as x => x.Posts";

    internal const string ReasonStringPath = "string paths are not supported; use Include(x => x.Navigation) and ThenInclude";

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
            && model.GetDeclaredSymbol(parameterSyntax, cancellationToken) is IParameterSymbol { Type: INamedTypeSymbol source } parameter
            && stripped is MemberAccessExpressionSyntax member)
        {
            var receiver = PredicateTranslator.StripParentheses(member.Expression);
            if (Receiver(receiver, parameter, model, cancellationToken) is { } declaring
                && model.GetSymbolInfo(member, cancellationToken).Symbol is IPropertySymbol property
                && EntityShapeBuilder.NavigationTarget(property.Type) is { } target)
            {
                return (new IncludePath(NavigationName(property, source), declaring, target), null);
            }

            if (receiver is MemberAccessExpressionSyntax)
            {
                return Reject(lambda, ReasonMultiLevel);
            }
        }

        if (stripped is InvocationExpressionSyntax && parameterSyntax is not null
            && model.GetDeclaredSymbol(parameterSyntax, cancellationToken) is IParameterSymbol { Type: INamedTypeSymbol owner } includeParameter)
        {
            return TranslateFiltered(lambda, stripped, owner, includeParameter, model, cancellationToken);
        }

        return Reject(lambda, ReasonNotNavigation);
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

        // The navigation of the parameter, or of a type derived from it through a cast.
        var instance = (operation as IPropertyReferenceOperation)?.Instance;
        if (instance is IConversionOperation { Operand: IParameterReferenceOperation, Type: INamedTypeSymbol castType } cast
            && castType.TypeKind == TypeKind.Class && DerivesFrom(castType, owner))
        {
            owner = castType;
            instance = cast.Operand;
        }

        if (operation is not IPropertyReferenceOperation { Property: var navigation }
            || instance is not IParameterReferenceOperation { Parameter: var reference }
            || !SymbolEqualityComparer.Default.Equals(reference, parameter)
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
        return (new IncludePath(NavigationName(navigation, (INamedTypeSymbol)parameter.Type), owner, target, filter), null);
    }

    // The parameter, or the parameter cast to a type derived from its own, (Cat)x or x as Cat: the type whose
    // navigation is read; null for anything else.
    private static INamedTypeSymbol? Receiver(ExpressionSyntax receiver, IParameterSymbol parameter, SemanticModel model, CancellationToken cancellationToken)
    {
        var (operand, typeSyntax) = receiver switch
        {
            CastExpressionSyntax cast => (cast.Expression, cast.Type),
            BinaryExpressionSyntax binary when binary.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.AsExpression) && binary.Right is TypeSyntax type => (binary.Left, type),
            _ => (receiver, (TypeSyntax?)null),
        };

        if (PredicateTranslator.StripParentheses(operand) is not IdentifierNameSyntax identifier
            || !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier, cancellationToken).Symbol, parameter)
            || parameter.Type is not INamedTypeSymbol parameterType)
        {
            return null;
        }

        if (typeSyntax is null)
        {
            return parameterType;
        }

        return model.GetTypeInfo(typeSyntax, cancellationToken).Type is INamedTypeSymbol { TypeKind: TypeKind.Class } derived
            && (SymbolEqualityComparer.Default.Equals(derived, parameterType) || DerivesFrom(derived, parameterType))
                ? derived
                : null;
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
internal sealed record IncludePath(string Navigation, INamedTypeSymbol Source, INamedTypeSymbol Target, IncludeFilterModel? Filter = null);
