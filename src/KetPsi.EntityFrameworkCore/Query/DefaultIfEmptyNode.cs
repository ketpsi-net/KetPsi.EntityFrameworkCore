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

    /// <summary>
    /// Whether the chain ending at <paramref name="tail"/> has a <c>DefaultIfEmpty</c> that other operators follow: its
    /// row of nulls is read by them, as EF Core reads it, so a missing entity is null.
    /// </summary>
    public static bool IsFollowed(QueryNode tail)
    {
        if (EndsChain(tail))
        {
            return false;
        }

        for (var node = tail; node is not null; node = node.Parent)
        {
            if (node is DefaultIfEmptyNode)
            {
                return true;
            }
        }

        return false;
    }
}
