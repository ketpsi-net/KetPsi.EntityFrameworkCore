using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

// Table-valued functions with parameters: a method of the context that returns FromExpression of a call to itself.
internal static partial class CallSiteAnalyzer
{
    private const string FromExpressionMethod = "FromExpression";

    /// <summary>
    /// Whether the call can be a table-valued function's method, such as <c>db.ActiveGadgets(min)</c>: a call of a
    /// method that a query operator follows, or that starts a variable.
    /// </summary>
    private static bool IsFunctionCandidate(InvocationExpressionSyntax invocation)
        => invocation.Expression is MemberAccessExpressionSyntax or IdentifierNameSyntax
            && invocation.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Expression == invocation && OperatorNames.Contains(access.Name.Identifier.ValueText),
                EqualsValueClauseSyntax => true,
                _ => false,
            };

    /// <summary>
    /// Whether <paramref name="method"/> is a table-valued function's method of a context, as EF Core maps it with
    /// <c>HasDbFunction</c>: an instance method that returns <c>IQueryable&lt;T&gt;</c> and whose body is
    /// <c>FromExpression(() =&gt; Method(its parameters))</c>.
    /// </summary>
    internal static bool IsTableValuedFunction(IMethodSymbol method, CancellationToken cancellationToken)
        => IsFunctionShaped(method) && IsDeclaredFunction(method, cancellationToken) == true;

    // An instance method of a context that returns IQueryable<T> of a class, as a table-valued function's method does.
    private static bool IsFunctionShaped(IMethodSymbol method)
        => method is { IsStatic: false, IsGenericMethod: false, MethodKind: MethodKind.Ordinary, ReturnType: INamedTypeSymbol { IsGenericType: true } returnType }
            && returnType.MetadataName == "IQueryable`1" && returnType.ContainingNamespace?.ToDisplayString() == "System.Linq"
            && returnType.TypeArguments[0].TypeKind == TypeKind.Class
            && method.Parameters.All(static p => p.RefKind == RefKind.None)
            && DerivesFromContext(method.ContainingType);

    // Whether the method's body, when it is in source, is FromExpression of a call to itself; null for a method of a
    // referenced assembly, whose body can't be read.
    private static bool? IsDeclaredFunction(IMethodSymbol method, CancellationToken cancellationToken)
    {
        if (method.DeclaringSyntaxReferences.Length == 0)
        {
            return method.Locations.Any(static l => l.IsInMetadata) ? null : false;
        }

        if (method.DeclaringSyntaxReferences.Length != 1
            || method.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken) is not MethodDeclarationSyntax declaration)
        {
            return false;
        }

        var body = declaration.ExpressionBody?.Expression
            ?? (declaration.Body?.Statements is { Count: 1 } statements && statements[0] is ReturnStatementSyntax { Expression: { } returned } ? returned : null);
        if (body is not InvocationExpressionSyntax { ArgumentList.Arguments: { Count: 1 } fromArguments } fromExpression
            || fromArguments[0].Expression is not ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 0, Body: InvocationExpressionSyntax call }
            || CalledName(fromExpression) != FromExpressionMethod
            || CalledName(call) != method.Name
            || call.ArgumentList.Arguments.Count != method.Parameters.Length)
        {
            return false;
        }

        // The function's arguments are the method's parameters, in their order.
        for (var i = 0; i < method.Parameters.Length; i++)
        {
            if (call.ArgumentList.Arguments[i] is not { NameColon: null, Expression: IdentifierNameSyntax argument }
                || argument.Identifier.ValueText != method.Parameters[i].Name)
            {
                return false;
            }
        }

        return true;

        static string? CalledName(InvocationExpressionSyntax invocation) => invocation.Expression switch
        {
            IdentifierNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax, Name: var name } => name.Identifier.ValueText,
            _ => null,
        };
    }

    private static bool DerivesFromContext(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (type.ToDisplayString() == KnownTypes.DbContext)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A call of a table-valued function's method, which starts a query at the function.</summary>
    private static CallSite? ClassifyFunction(
        IInvocationOperation operation, InvocationExpressionSyntax invocation, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        // A method of a referenced assembly may be one: the interceptor calls the method itself when the model maps no
        // function to it.
        var method = operation.TargetMethod;
        if (!IsFunctionShaped(method) || IsDeclaredFunction(method, cancellationToken) == false || IsInExpressionTree(invocation, semanticModel, cancellationToken)
            || ((INamedTypeSymbol)method.ReturnType).TypeArguments[0] is not INamedTypeSymbol element)
        {
            return null;
        }

        var nameSyntax = invocation.Expression is MemberAccessExpressionSyntax access ? access.Name : (SimpleNameSyntax)invocation.Expression;
        var location = LocationInfo.From(nameSyntax.Identifier.GetLocation());

        // The interceptor of an instance method takes the instance first.
        ParameterSignature[] parameters =
        [
            new(EntityDiscovery.TypeName(method.ContainingType), "@this"),
            .. method.Parameters.Select(static p => new ParameterSignature(p.Type.ToDisplayString(SignatureFormat), "@" + p.Name)),
        ];

        return new CallSite(
            EntityDiscovery.TypeName(element),
            location,
            OperatorKind.FromFunction,
            IsAsync: false,
            HasPredicate: false,
            Diagnostic: null,
            EntityShapeBuilder.Build(element, semanticModel.Compilation, location),
            semanticModel.GetInterceptableLocation(invocation, cancellationToken)?.GetInterceptsLocationAttributeSyntax(),
            Signature: new InterceptorSignature(
                method.Name, EntityDiscovery.TypeName(method.ContainingType), method.ReturnType.ToDisplayString(SignatureFormat), parameters.ToEquatableArray()));
    }
}
