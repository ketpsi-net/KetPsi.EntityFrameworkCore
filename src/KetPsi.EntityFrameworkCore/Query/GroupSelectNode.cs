using KetPsi.EntityFrameworkCore.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// <c>Select</c> on groups: the statement selects one column per value, in order, and the generated reader builds each
/// result from them. Operators after it work on the projected groups.
/// </summary>
/// <param name="parent">The previous node.</param>
/// <param name="values">The values the reader reads; its ordinal for value <c>i</c> is <c>i</c>.</param>
/// <param name="predicateValues">The value slots of the values' count predicates.</param>
/// <param name="rows">The rows of each group the reader reads, such as <c>g.ToList()</c>, loaded after the groups.</param>
/// <param name="rowsReader">With <paramref name="rows"/>, the reader that returns what builds each result once they are loaded.</param>
internal sealed class GroupSelectNode(
    QueryNode parent,
    IReadOnlyList<GroupValue> values,
    IReadOnlyList<object?> predicateValues,
    IReadOnlyList<CollectionProjection>? rows = null,
    object? rowsReader = null)
    : QueryNode(parent)
{
    public IReadOnlyList<GroupValue> Values { get; } = values;

    public IReadOnlyList<object?> PredicateValues { get; } = predicateValues;

    public IReadOnlyList<CollectionProjection> Rows { get; } = rows ?? [];

    /// <summary>A <c>ProjectionReader&lt;Func&lt;TResult&gt;&gt;</c> when there are <see cref="Rows"/>.</summary>
    public object? RowsReader { get; } = rowsReader;
}
