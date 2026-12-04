using System.Collections;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// The query an intercepted <c>GroupJoin</c> returns: the outer query, the inner one and their keys, waiting for the
/// <c>SelectMany</c> over its groups that makes it a join, as EF Core translates the pair. It can't run by itself.
/// </summary>
/// <param name="context">The context of both queries.</param>
/// <param name="outerTail">The outer query's chain.</param>
/// <param name="innerTail">The inner query's chain: a root and its <c>Where</c> and tracking nodes.</param>
/// <param name="outerKeys">The paths of the outer key parts.</param>
/// <param name="innerKeys">The inner entity's key properties, one for each outer key part.</param>
internal sealed class GroupJoinQueryable<T>(
    DbContext context, QueryNode outerTail, QueryNode innerTail, IReadOnlyList<string> outerKeys, IReadOnlyList<string> innerKeys)
    : IQueryable<T>
{
    public DbContext Context { get; } = context;

    public QueryNode OuterTail { get; } = outerTail;

    public QueryNode InnerTail { get; } = innerTail;

    public IReadOnlyList<string> OuterKeys { get; } = outerKeys;

    public IReadOnlyList<string> InnerKeys { get; } = innerKeys;

    public Type ElementType => typeof(T);

    public Expression Expression => Expression.Constant(this);

    public IQueryProvider Provider => SqlQueryProvider.Instance;

    public IEnumerator<T> GetEnumerator() => throw new NotSupportedException(ExceptionMessages.GroupJoinWithoutSelectMany);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
