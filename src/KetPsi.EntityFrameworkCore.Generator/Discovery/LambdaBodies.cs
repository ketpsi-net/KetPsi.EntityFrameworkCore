using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>The expression a lambda's body is, as the translators read it.</summary>
internal static class LambdaBodies
{
    /// <summary>
    /// The lambda's expression body without the null-forgiving operators around it, such as <c>c.Note</c> for
    /// <c>c =&gt; c.Note!</c>: they only silence the compiler, and EF Core translates the expression as it is, while
    /// Roslyn gives the suppression itself no operation. <see langword="null"/> for a block body.
    /// </summary>
    public static ExpressionSyntax? BodyExpression(this AnonymousFunctionExpressionSyntax lambda)
    {
        var body = lambda.Body as ExpressionSyntax;
        while (body is PostfixUnaryExpressionSyntax suppressed && suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression))
        {
            body = suppressed.Operand;
        }

        return body;
    }
}
