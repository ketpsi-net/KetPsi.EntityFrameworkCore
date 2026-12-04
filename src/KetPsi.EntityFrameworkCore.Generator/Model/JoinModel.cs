namespace KetPsi.EntityFrameworkCore.Generator.Model;

/// <summary>A <c>Join</c>'s keys, as the runtime's join node takes them; its result selector is the call's projection.</summary>
/// <param name="OuterKeys">The paths of the outer key parts, of the queried entity or an earlier join's.</param>
/// <param name="InnerKeys">The inner entity's key properties, one for each outer key part.</param>
/// <param name="InnerType">The fully qualified inner entity type.</param>
/// <param name="Kind">
/// The runtime's <c>JoinKind</c> member: <c>Inner</c>, <c>Left</c> for <c>LeftJoin</c> or a <c>SelectMany</c> of
/// <c>DefaultIfEmpty()</c>, or <c>Right</c> for <c>RightJoin</c>.
/// </param>
/// <param name="NavigationPath">
/// For <c>SelectMany</c> over a collection navigation, its path, such as <c>"Posts"</c> or <c>"$0.Posts"</c>; the runtime
/// joins on its keys.
/// </param>
/// <param name="InnerSet">
/// For <c>SelectMany</c> of another set, a cross join, C# that computes the set from the collection selector's captures.
/// </param>
/// <param name="Orderings">For a <c>SelectMany</c>, the orderings of its collection, in order.</param>
/// <param name="Skip">For a <c>SelectMany</c>, C# that computes the <c>Skip</c> count of its collection from the captures, or null.</param>
/// <param name="Take">For a <c>SelectMany</c>, C# that computes the <c>Take</c> count of its collection from the captures, or null.</param>
internal sealed record JoinModel(
    EquatableArray<string> OuterKeys,
    EquatableArray<string> InnerKeys,
    string InnerType,
    string Kind = "Inner",
    string? NavigationPath = null,
    string? InnerSet = null,
    EquatableArray<CollectionOrderingModel> Orderings = default,
    string? Skip = null,
    string? Take = null)
{
    /// <summary>Whether the collection of a <c>SelectMany</c> is ordered or paged, which joins it to each outer row.</summary>
    public bool IsPaged => Orderings.Count > 0 || Skip is not null || Take is not null;
}

/// <summary>An ordering of a <c>SelectMany</c>'s collection: the property path of its entity, and its direction.</summary>
internal sealed record CollectionOrderingModel(string Path, bool Descending)
{
    /// <summary>C# that constructs the runtime's <c>CollectionOrdering</c>.</summary>
    public string Code => $"new global::KetPsi.EntityFrameworkCore.Infrastructure.CollectionOrdering(\"{Path}\", {(Descending ? "true" : "false")})";
}
