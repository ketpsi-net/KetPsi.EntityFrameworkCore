using KetPsi.EntityFrameworkCore.Infrastructure.Templates;

namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// <c>GroupBy</c>: the rows the operators before it selected are grouped by the key columns. Operators after it work
/// on the groups; when the groups themselves are returned, each row is read as its key and its element.
/// </summary>
/// <remarks>
/// A path starts at the queried entity and follows reference navigations, as in a projection: <c>"Status"</c> is
/// <c>x.Status</c>, and <c>"Blog.Name"</c> is <c>x.Blog.Name</c>. A composite key has one path per member.
/// </remarks>
/// <param name="parent">The previous node.</param>
/// <param name="keyPaths">The property paths of the key.</param>
/// <param name="elementPropertyNames">The property paths the element reader reads, in the order of its ordinals.</param>
/// <param name="elementEntityPaths">The navigation paths of the entities the element reader uses: <c>""</c> for the grouped entity.</param>
/// <param name="keyValues">
/// For each key part, the value it is computed from, such as <c>x.CreatedAt.Year</c>, or <see langword="null"/> for the
/// property at its path; <see langword="null"/> when every part is a property.
/// </param>
/// <param name="keySlots">The value slots of <paramref name="keyValues"/>.</param>
/// <param name="elementValue">
/// For an element selector that computes one value, such as <c>x.Rating * factor</c>, that value, which conditions,
/// orderings and aggregates over the group's rows read; <see langword="null"/> otherwise.
/// </param>
/// <param name="elementSlots">The value slots of <paramref name="elementValue"/>.</param>
/// <param name="keyEntityPaths">
/// For a key that is an entity or a complex value, such as <c>x =&gt; x.Blog</c>, the path the key reader reads it at,
/// as a projection reads an entity; the key paths are then its columns, which the groups are told apart by.
/// </param>
internal sealed class GroupByNode(
    QueryNode parent,
    IReadOnlyList<string> keyPaths,
    IReadOnlyList<string> elementPropertyNames,
    IReadOnlyList<string> elementEntityPaths,
    IReadOnlyList<ValueTemplate?>? keyValues = null,
    IReadOnlyList<object?>? keySlots = null,
    IReadOnlyList<string>? keyEntityPaths = null,
    ValueTemplate? elementValue = null,
    IReadOnlyList<object?>? elementSlots = null)
    : QueryNode(parent)
{
    /// <summary>The value an element selector computes, or <see langword="null"/>.</summary>
    public ValueTemplate? ElementValue { get; } = elementValue;

    /// <summary>The value slots of <see cref="ElementValue"/>.</summary>
    public IReadOnlyList<object?> ElementSlots { get; } = elementSlots ?? [];

    /// <summary>The path of a key that is an entity or a complex value; empty for any other key.</summary>
    public IReadOnlyList<string> KeyEntityPaths { get; } = keyEntityPaths ?? [];

    public IReadOnlyList<string> KeyPaths { get; } = keyPaths;

    /// <summary>For each key part, its computed value, or <see langword="null"/> for the property at its path.</summary>
    public IReadOnlyList<ValueTemplate?>? KeyValues { get; } = keyValues;

    /// <summary>The value slots of <see cref="KeyValues"/>.</summary>
    public IReadOnlyList<object?> KeySlots { get; } = keySlots ?? [];

    public IReadOnlyList<string> ElementPropertyNames { get; } = elementPropertyNames;

    public IReadOnlyList<string> ElementEntityPaths { get; } = elementEntityPaths;
}
