namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// <c>TagWith</c> or <c>TagWithCallSite</c>: a tag written as SQL comments before the statement, as EF Core writes it.
/// It changes nothing else.
/// </summary>
internal sealed class TagNode(QueryNode parent, string tag) : QueryNode(parent)
{
    public string Tag { get; } = tag;
}
