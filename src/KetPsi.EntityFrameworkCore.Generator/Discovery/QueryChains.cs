using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Finds the query a call belongs to: the whole fluent expression it is part of, from its source to its last call,
/// and whether that source is a <c>DbSet</c> or <c>Database</c>, so EF Core can run the whole query in its place.
/// </summary>
internal static class QueryChains
{
    private const string DatabaseFacade = "Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade";

    /// <summary>The query that <paramref name="node"/>, a call or a query expression, is part of.</summary>
    public static QueryChain Of(ExpressionSyntax node, SemanticModel model, CancellationToken cancellationToken)
    {
        var top = Climb(node, model, cancellationToken);

        // A query in a lambda of another query, such as an ExecuteUpdate setter, or passed to one of its operators, such
        // as the inner sequence of a Join or Concat, belongs to that query when it is one: EF Core runs them together.
        while (OuterCall(top) is { } outer
            && Climb(outer, model, cancellationToken) is var outerTop
            && IsRooted(outerTop, model, cancellationToken))
        {
            top = outerTop;
        }

        return new QueryChain(LocationInfo.From(top.GetLocation()), IsRooted(top, model, cancellationToken));
    }

    // The call whose argument the query is, directly or through the lambda it is in.
    private static InvocationExpressionSyntax? OuterCall(ExpressionSyntax top)
        => top.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax direct } }
            ? direct
            : top.FirstAncestorOrSelf<LambdaExpressionSyntax>() is { Parent: ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax outer } } }
                ? outer
                : null;

    // The outermost expression the calls after node make: node.Where(...).ToList(), through parentheses and operators
    // called as static methods, such as Queryable.Reverse(node).
    private static ExpressionSyntax Climb(ExpressionSyntax node, SemanticModel model, CancellationToken cancellationToken)
    {
        while (true)
        {
            switch (node.Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    node = parenthesized;
                    continue;
                case MemberAccessExpressionSyntax access when access.Expression == node && access.Parent is InvocationExpressionSyntax invocation && invocation.Expression == access:
                    node = invocation;
                    continue;
                case ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call } arguments } argument
                    when arguments.Arguments[0] == argument && model.GetSymbolInfo(access.Expression, cancellationToken).Symbol is ITypeSymbol:
                    node = call;
                    continue;
                default:
                    return node;
            }
        }
    }

    // Whether the calls of the expression start at a DbSet or at Database, and not at a variable, a parameter or a
    // method that returns a query, whose operators may have run elsewhere.
    private static bool IsRooted(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
    {
        while (true)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized)
            {
                expression = parenthesized.Expression;
            }

            if (model.GetTypeInfo(expression, cancellationToken).Type is INamedTypeSymbol type
                && (IsType(type.OriginalDefinition, KnownTypes.DbSet) || IsType(type, DatabaseFacade)))
            {
                return true;
            }

            // A table-valued function's method of the context, which EF Core runs through FromExpression.
            if (expression is InvocationExpressionSyntax && model.GetSymbolInfo(expression, cancellationToken).Symbol is IMethodSymbol method
                && CallSiteAnalyzer.IsTableValuedFunction(method, cancellationToken))
            {
                return true;
            }

            switch (expression)
            {
                // An operator called as a static method, such as Queryable.Reverse(source), takes its source first.
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access, ArgumentList.Arguments: { Count: > 0 } arguments }
                    when model.GetSymbolInfo(access.Expression, cancellationToken).Symbol is ITypeSymbol:
                    expression = arguments[0].Expression;
                    continue;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }:
                    expression = access.Expression;
                    continue;
                case QueryExpressionSyntax query:
                    expression = query.FromClause.Expression;
                    continue;
                default:
                    return false;
            }
        }
    }

    private static bool IsType(INamedTypeSymbol type, string metadataName)
        => string.Equals(type.ContainingNamespace.ToDisplayString() + "." + type.MetadataName, metadataName, StringComparison.Ordinal);
}
