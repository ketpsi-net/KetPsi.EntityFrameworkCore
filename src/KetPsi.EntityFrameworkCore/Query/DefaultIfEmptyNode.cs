namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// <c>DefaultIfEmpty()</c>: the rows so far, or one row of nulls when there are none, which reads as the default, as
/// EF Core writes it: the rows left joined to a single row on a condition that always holds.
/// </summary>
/// <param name="parent">The node before it.</param>
internal sealed class DefaultIfEmptyNode(QueryNode parent) : QueryNode(parent)
{
    /// <summary>
    /// Whether the chain ending at <paramref name="tail"/> ends in <c>DefaultIfEmpty</c>, with nothing after it that
    /// changes its rows: the rows are read without it, and a query without any returns one default, as EF Core does.
    /// </summary>
    public static bool EndsChain(QueryNode tail)
    {
        var node = tail;
        while (node is TrackingNode or TagNode or IgnoreQueryFiltersNode or IgnoreAutoIncludesNode or IncludeNode or ReverseOrderNode)
        {
            node = node.Parent!;
        }

        return node is DefaultIfEmptyNode;
    }
}
