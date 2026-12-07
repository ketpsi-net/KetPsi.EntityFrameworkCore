namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>
/// An object or a collection stored as JSON in a column of its owner's row: an owned type mapped with <c>ToJson()</c>, or
/// a complex type or complex collection mapped to JSON (EF Core 10 and later), and those nested in it.
/// </summary>
/// <param name="Path">Its path from the owner, such as <c>Prefs</c> or <c>Prefs.Alerts</c>.</param>
/// <param name="ClrType">Its CLR type, the element type for a collection.</param>
/// <param name="IsCollection">Whether it is a JSON array.</param>
/// <param name="IsOwned">Whether it is owned, which the change tracker tracks as entries of their own.</param>
/// <param name="EntityTypeName">For an owned type, the name of its entity type in the model.</param>
/// <param name="Container">The column that holds the JSON document it is in, named like <c>Prefs.&lt;json&gt;</c>.</param>
/// <param name="JsonPath">Where it is in that document, such as <c>$</c> or <c>$.Alerts</c>.</param>
/// <param name="Members">
/// Its scalar properties: for an object, named with their path from the owner and read with <c>JSON_VALUE</c>; for a
/// collection, named from the element, as the columns <c>OPENJSON</c> reads them as.
/// </param>
/// <param name="Children">The objects and collections nested in it.</param>
/// <param name="OwnerKey">For an owned type, its key properties paired with the properties of its owner they hold.</param>
/// <param name="OrdinalKey">For an owned collection, the key property that numbers the elements from 1.</param>
/// <param name="ElementChildren">
/// For an owned collection, the owned objects and collections nested in each element, which the change tracker tracks
/// with it; their properties are the element's <paramref name="Members"/> named with their path.
/// </param>
internal sealed record BoundJson(
    string Path,
    Type ClrType,
    bool IsCollection,
    bool IsOwned,
    string? EntityTypeName,
    BoundProperty Container,
    string JsonPath,
    IReadOnlyList<BoundProperty> Members,
    IReadOnlyList<BoundJson> Children,
    IReadOnlyList<(string Dependent, string Principal)> OwnerKey,
    string? OrdinalKey,
    IReadOnlyList<BoundJson>? ElementChildren = null)
{
    /// <summary>The name of the marker a generated reader asks the JSON column's ordinal of, such as <c>Prefs.&lt;json&gt;</c>.</summary>
    public const string JsonName = "<json>";

    /// <summary>The name of a primitive collection's element itself, which a condition such as <c>t =&gt; t == "vip"</c> reads.</summary>
    public const string ValueName = "<value>";

    /// <summary>The column <c>OPENJSON</c> reads an element's property as: <c>value</c> for a primitive collection's element.</summary>
    public static string ElementColumn(BoundProperty member) => member.Name == ValueName ? "value" : member.Name;

    /// <summary>The name within the owner's path, such as <c>Alerts</c> for <c>Prefs.Alerts</c>.</summary>
    public string Name => Path[(Path.LastIndexOf('.') + 1)..];

    /// <summary>It and the objects and collections nested in it.</summary>
    public IEnumerable<BoundJson> SelfAndDescendants => new[] { this }.Concat(Children.SelectMany(static c => c.SelfAndDescendants));
}
