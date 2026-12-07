using KetPsi.EntityFrameworkCore.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// Loads related entities along a navigation path: <c>Include(b =&gt; b.Posts)</c> is <c>["Posts"]</c>, and a
/// following <c>ThenInclude(p =&gt; p.Comments)</c> is <c>["Posts", "Comments"]</c>.
/// </summary>
internal sealed class IncludeNode(QueryNode parent, IReadOnlyList<string> path, IncludeFilter? filter = null, bool isStringPath = false)
    : QueryNode(parent)
{
    /// <summary>The navigation names from the queried entity, in order. Never empty.</summary>
    public IReadOnlyList<string> Path { get; } = path;

    /// <summary>
    /// Whether the path is the string of <c>Include("Posts.Comments")</c>, whose names are resolved against the model
    /// when the query runs, a derived type's navigation included, as in EF Core.
    /// </summary>
    public bool IsStringPath { get; } = isStringPath;

    /// <summary>The filter of the path's last navigation, a collection, or <see langword="null"/>.</summary>
    public IncludeFilter? Filter { get; } = filter;
}
