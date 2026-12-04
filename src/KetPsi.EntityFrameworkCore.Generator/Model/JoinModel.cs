namespace KetPsi.EntityFrameworkCore.Generator.Model;

/// <summary>A <c>Join</c>'s keys, as the runtime's join node takes them; its result selector is the call's projection.</summary>
/// <param name="OuterKeys">The paths of the outer key parts, of the queried entity or an earlier join's.</param>
/// <param name="InnerKeys">The inner entity's key properties, one for each outer key part.</param>
/// <param name="InnerType">The fully qualified inner entity type.</param>
/// <param name="Kind">
/// The runtime's <c>JoinKind</c> member: <c>Inner</c>, or <c>Left</c> for a <c>SelectMany</c> of <c>DefaultIfEmpty()</c>.
/// </param>
/// <param name="NavigationPath">
/// For <c>SelectMany</c> over a collection navigation, its path, such as <c>"Posts"</c> or <c>"$0.Posts"</c>; the runtime
/// joins on its keys.
/// </param>
/// <param name="InnerSet">
/// For <c>SelectMany</c> of another set, a cross join, C# that computes the set from the collection selector's captures.
/// </param>
internal sealed record JoinModel(
    EquatableArray<string> OuterKeys,
    EquatableArray<string> InnerKeys,
    string InnerType,
    string Kind = "Inner",
    string? NavigationPath = null,
    string? InnerSet = null);
