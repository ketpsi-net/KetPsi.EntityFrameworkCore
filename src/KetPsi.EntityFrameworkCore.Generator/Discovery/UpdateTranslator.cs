using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Translates the setters of <c>ExecuteUpdate</c>: each <c>SetProperty</c> becomes the property it sets and a value
/// template the database computes, from the row's columns and the values the call captures.
/// </summary>
/// <remarks>
/// EF Core 9 takes the setters as an expression, a chain of <c>SetProperty</c> calls, which is translated as a whole.
/// EF Core 10 and later take a delegate, which can set properties in <c>if</c> statements and loops, so each
/// <c>SetProperty</c> call in it is translated and intercepted on its own.
/// </remarks>
internal static class UpdateTranslator
{
    public const string SetPropertyCallsType = "Microsoft.EntityFrameworkCore.Query.SetPropertyCalls<TSource>";
    public const string SettersBuilderType = "Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<TSource>";

    private const string Templates = "global::KetPsi.EntityFrameworkCore.Infrastructure.Templates";
    private const string ReasonChain = "the setters must be SetProperty calls chained on the lambda's parameter";
    private const string ReasonProperty =
        "the set property must be a mapped property of the updated entity itself, such as o => o.Name, of a complex or owned type in its row, such as o => o.Address.City, or of an entity it references, such as o => o.Customer.Name";
    private const string ReasonLambda = "the property must be a lambda written at the call, such as o => o.Name";
    private const string ReasonProjectedProperty =
        "after Select, the set property must be a mapped property of an entity the projection selects, such as x => x.Post.Title or x => x.Blog.Name";

    /// <summary>The setters of EF Core 9's <c>s =&gt; s.SetProperty(...).SetProperty(...)</c>, in order.</summary>
    /// <param name="lambda">The setters.</param>
    /// <param name="entity">The updated entity.</param>
    /// <param name="model">The semantic model of the lambda's tree.</param>
    /// <param name="location">Where diagnostics about the entity point.</param>
    /// <param name="cancellationToken">Cancels the translation.</param>
    /// <param name="aliases">
    /// After a <c>Select</c>, what the projection's members stand for: the setters read and set the entities through
    /// them. <see langword="null"/> for the entity query itself.
    /// </param>
    public static (EquatableArray<SetterModel> Setters, DiagnosticInfo? Diagnostic) TranslateExpression(
        LambdaExpressionSyntax lambda,
        INamedTypeSymbol entity,
        SemanticModel model,
        LocationInfo location,
        CancellationToken cancellationToken,
        IReadOnlyList<Alias>? aliases = null)
    {
        if (Parameter(lambda, model, cancellationToken) is not { } parameter || lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation)
        {
            return (default, Diagnostic(lambda, ReasonChain));
        }

        // The calls from the parameter outwards.
        var calls = new List<IInvocationOperation>();
        while (Unwrapped(operation) is IInvocationOperation { TargetMethod.Name: "SetProperty", Instance: { } instance } call
            && call.TargetMethod.ContainingType.OriginalDefinition.ToDisplayString() == SetPropertyCallsType)
        {
            calls.Insert(0, call);
            operation = instance;
        }

        if (Unwrapped(operation) is not IParameterReferenceOperation { Parameter: var root } || !SymbolEqualityComparer.Default.Equals(root, parameter)
            || calls.Count == 0)
        {
            return (default, Diagnostic(lambda, ReasonChain));
        }

        var properties = aliases is null ? EntityShapeBuilder.Build(entity, model.Compilation, location).Properties : default;
        var writer = new CapturedValueWriter(model, parameter, cancellationToken);
        var setters = new List<SetterModel>();
        try
        {
            foreach (var call in calls)
            {
                var name = PropertyName(call.Arguments[0].Value, properties, model, cancellationToken, aliases);
                var value = call.Arguments[1].Value;

                // A value lambda is computed in SQL; any other value is computed in C#, in the property's type.
                string template;
                List<string> codes;
                if (Lambda(value) is { } valueLambda)
                {
                    codes = [];
                    var valueParameter = Parameter(valueLambda, model, cancellationToken)!;
                    template = PredicateTranslator.TranslateProjectedValue(
                        (ExpressionSyntax)valueLambda.Body, valueParameter, model, codes, cancellationToken, Operands(valueParameter, aliases, model, cancellationToken));
                }
                else
                {
                    template = $"new {Templates}.SlotValueTemplate(0)";
                    codes = [writer.Write((ExpressionSyntax)Unwrapped(value).Syntax, call.TargetMethod.Parameters[1].Type)];
                }

                // The values are numbered among the variables the whole expression captures, as ReadAll reads them.
                var resolved = codes.Select(code => writer.ResolveCaptures(code, body)).ToList();
                setters.Add(new SetterModel(name, template, resolved.ToEquatableArray(), resolved.Exists(IsCapturing)));
            }
        }
        catch (TranslationException exception)
        {
            return (default, exception.Diagnostic);
        }

        return (setters.ToEquatableArray(), null);
    }

    /// <summary>
    /// One <c>SetProperty</c> call of EF Core 10's setters builder: a value lambda is computed in SQL, its values read
    /// from the variables it captures; any other value is the call's argument.
    /// </summary>
    /// <param name="call">The <c>SetProperty</c> call.</param>
    /// <param name="entity">The updated entity.</param>
    /// <param name="valueParameter">The name of the interceptor's value parameter.</param>
    /// <param name="model">The semantic model of the call's tree.</param>
    /// <param name="location">Where diagnostics about the entity point.</param>
    /// <param name="cancellationToken">Cancels the translation.</param>
    /// <param name="aliases">After a <c>Select</c>, what the projection's members stand for; otherwise <see langword="null"/>.</param>
    public static (SetterModel? Setter, DiagnosticInfo? Diagnostic) TranslateCall(
        IInvocationOperation call,
        INamedTypeSymbol entity,
        string valueParameter,
        SemanticModel model,
        LocationInfo location,
        CancellationToken cancellationToken,
        IReadOnlyList<Alias>? aliases = null)
    {
        var properties = aliases is null ? EntityShapeBuilder.Build(entity, model.Compilation, location).Properties : default;
        try
        {
            var name = PropertyName(call.Arguments[0].Value, properties, model, cancellationToken, aliases);
            if (Lambda(call.Arguments[1].Value) is { } valueLambda && IsExpression(call.TargetMethod.Parameters[1].Type))
            {
                var operands = Parameter(valueLambda, model, cancellationToken) is { } lambdaParameter
                    ? Operands(lambdaParameter, aliases, model, cancellationToken)
                    : null;
                var value = PredicateTranslator.TranslateSetterValue(valueLambda, model, cancellationToken, operands);
                return (new SetterModel(name, value.TemplateCode, value.ValueCodes, value.ReadsCaptures), null);
            }

            return (new SetterModel(name, $"new {Templates}.SlotValueTemplate(0)", new[] { valueParameter }.ToEquatableArray(), ReadsCaptures: false), null);
        }
        catch (TranslationException exception)
        {
            return (null, exception.Diagnostic);
        }
    }

    // The operands a value lambda after a Select reads: the columns its parameter's members stand for.
    private static Func<ExpressionSyntax, PredicateOperand?>? Operands(
        IParameterSymbol parameter, IReadOnlyList<Alias>? aliases, SemanticModel model, CancellationToken cancellationToken)
    {
        if (aliases is null)
        {
            return null;
        }

        var parameters = new Dictionary<IParameterSymbol, IReadOnlyList<Alias>>(SymbolEqualityComparer.Default) { [parameter] = aliases };
        return node => model.GetOperation(node, cancellationToken) is { } read && Alias.Resolve(read, parameters) is { } path
            && CallSiteAnalyzer.ColumnOf(path) is var (column, type)
                ? new PredicateOperand(column, type)
                : null;
    }

    // The property a selector such as o => o.Name sets: a mapped property of the entity, of an object stored in its row,
    // or of an entity it references, such as o => o.Customer.Name; after a Select, of an entity the projection selects.
    private static string PropertyName(
        IOperation selector, EquatableArray<PropertyShape> properties, SemanticModel model, CancellationToken cancellationToken, IReadOnlyList<Alias>? aliases)
    {
        if (Lambda(selector) is not { } lambda)
        {
            throw new TranslationException(Diagnostic(selector.Syntax, ReasonLambda));
        }

        var parameter = Parameter(lambda, model, cancellationToken);
        if (lambda.Body is not ExpressionSyntax body
            || model.GetOperation(body, cancellationToken) is not { } operation
            || Unwrapped(operation) is not IPropertyReferenceOperation { Instance: var instance, Property: var property })
        {
            throw new TranslationException(Diagnostic(lambda, ReasonProperty));
        }

        if (aliases is not null)
        {
            var parameters = new Dictionary<IParameterSymbol, IReadOnlyList<Alias>>(SymbolEqualityComparer.Default) { [parameter!] = aliases };
            return Alias.Resolve(Unwrapped(operation), parameters) is { IsColumn: false, Rest.Count: > 0 } aliased
                && CallSiteAnalyzer.ColumnOf(aliased) is var (path, _)
                    ? path
                    : throw new TranslationException(Diagnostic(lambda, ReasonProjectedProperty));
        }

        // A member of a complex or owned object stored in the row, such as o.Address.City, is a column of the entity: the
        // runtime checks the model stores it there.
        var names = new List<string> { property.Name };
        var current = Unwrapped(instance!);
        while (current is IPropertyReferenceOperation { Instance: { } outer, Property: var nested }
            && !EntityShapeBuilder.IsCollectionNavigation(nested.Type)
            && (EntityShapeBuilder.NavigationTarget(nested.Type) is not null || EntityShapeBuilder.IsComplexStructCandidate(nested.Type)))
        {
            names.Insert(0, nested.Name);
            current = Unwrapped(outer);
        }

        if (current is not IParameterReferenceOperation { Parameter: var root }
            || !SymbolEqualityComparer.Default.Equals(root, parameter)
            || names.Count == 1 && !properties.Any(p => p.Name == property.Name)
            || names.Count > 1 && !EntityShapeBuilder.IsReadableScalar(property.Type))
        {
            throw new TranslationException(Diagnostic(lambda, ReasonProperty));
        }

        return string.Join(".", names);
    }

    private static LambdaExpressionSyntax? Lambda(IOperation value)
        => Unwrapped(value) switch
        {
            IDelegateCreationOperation { Target: IAnonymousFunctionOperation { Syntax: LambdaExpressionSyntax lambda } } => lambda,
            IAnonymousFunctionOperation { Syntax: LambdaExpressionSyntax lambda } => lambda,
            _ => null,
        };

    private static IParameterSymbol? Parameter(LambdaExpressionSyntax lambda, SemanticModel model, CancellationToken cancellationToken)
        => lambda switch
        {
            SimpleLambdaExpressionSyntax simple => model.GetDeclaredSymbol(simple.Parameter, cancellationToken) as IParameterSymbol,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized
                => model.GetDeclaredSymbol(parenthesized.ParameterList.Parameters[0], cancellationToken) as IParameterSymbol,
            _ => null,
        };

    private static bool IsExpression(ITypeSymbol type)
        => type.OriginalDefinition.ToDisplayString() == "System.Linq.Expressions.Expression<TDelegate>";

    private static bool IsCapturing(string code) => code.Contains(CapturedValueWriter.Captures + "[");

    private static IOperation Unwrapped(IOperation operation)
    {
        while (operation is IConversionOperation { IsImplicit: true } conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private static DiagnosticInfo Diagnostic(SyntaxNode syntax, string reason)
        => DiagnosticInfo.Create(DiagnosticDescriptors.SetterNotSupported, LocationInfo.From(syntax.GetLocation()), syntax.ToString(), reason);
}
