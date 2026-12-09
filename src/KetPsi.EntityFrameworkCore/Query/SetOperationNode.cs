namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>A set operation of two queries: the SQL operator that combines their rows.</summary>
internal enum SetOperation
{
    /// <summary><c>Union</c>: the distinct rows of both, <c>UNION</c>.</summary>
    Union,

    /// <summary><c>Concat</c>: every row of both, <c>UNION ALL</c>.</summary>
    Concat,

    /// <summary><c>Intersect</c>: the distinct rows both have, <c>INTERSECT</c>.</summary>
    Intersect,

    /// <summary><c>Except</c>: the distinct rows of the first the second doesn't have, <c>EXCEPT</c>.</summary>
    Except,
}

/// <summary>
/// <c>Union</c>, <c>Concat</c>, <c>Intersect</c> or <c>Except</c> of the query so far and another query of the same
/// element: the rows the SQL operator combines, read from a derived table, as EF Core writes it. The other query's
/// <c>IgnoreQueryFilters</c> applies to the whole query, as in EF Core.
/// </summary>
/// <param name="parent">The node before it.</param>
/// <param name="operation">The set operation.</param>
/// <param name="other">The tail of the other query, or <see langword="null"/> for values in memory.</param>
/// <param name="values">
/// For a projection of one value, the values in memory the rows are combined with, enumerated when the query runs, as
/// EF Core sends them.
/// </param>
internal sealed class SetOperationNode(QueryNode parent, SetOperation operation, QueryNode? other, System.Collections.IEnumerable? values = null)
    : QueryNode(parent)
{
    public SetOperation Operation { get; } = operation;

    public QueryNode? Other { get; } = other;

    public System.Collections.IEnumerable? Values { get; } = values;
}
