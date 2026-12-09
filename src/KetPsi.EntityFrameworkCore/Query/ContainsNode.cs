namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// <c>Contains(value)</c>: keeps the rows whose projected value, or whose entity's key, equals the given values, so
/// <c>Any</c> over them tells whether the query has the value, as EF Core's <c>IN</c> over the query does. A null value
/// matches a null column.
/// </summary>
/// <param name="parent">The node before it.</param>
/// <param name="values">The value of each compared column: the projected value, or each part of the entity's key.</param>
internal sealed class ContainsNode(QueryNode parent, object?[] values) : QueryNode(parent)
{
    public IReadOnlyList<object?> Values { get; } = values;
}
