namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>
/// An object stored in its owner's row: a complex type, or an owned type in the owner's table (<c>OwnsOne</c> with
/// table splitting). Its properties are columns of the owner, named with their path, such as <c>Home.City</c>.
/// </summary>
/// <param name="Path">Its path from the owner, such as <c>Home</c> or <c>Home.Country</c>.</param>
/// <param name="ClrType">Its CLR type.</param>
/// <param name="IsOwned">
/// Whether it is an owned entity, which the change tracker tracks as an entry of its own; a complex type's values are
/// part of their owner's entry.
/// </param>
/// <param name="EntityTypeName">For an owned type, the name of its entity type in the model.</param>
/// <param name="Presence">
/// The columns whose nulls tell that an optional object is missing, as EF Core tests them: its required properties.
/// Empty for a required object, which is always there.
/// </param>
/// <param name="Properties">Its own properties, named with their path.</param>
/// <param name="Children">The objects nested in it.</param>
/// <param name="OwnerKey">
/// For an owned type, the names of its key properties, each paired with the owner's property whose value it holds.
/// </param>
internal sealed record BoundNested(
    string Path,
    Type ClrType,
    bool IsOwned,
    string? EntityTypeName,
    IReadOnlyList<BoundProperty> Presence,
    IReadOnlyList<BoundProperty> Properties,
    IReadOnlyList<BoundNested> Children,
    IReadOnlyList<(string Dependent, string Principal)> OwnerKey)
{
    /// <summary>The name of the presence marker a generated reader asks the ordinal of, such as <c>Home.&lt;present&gt;</c>.</summary>
    public const string PresentName = "<present>";

    /// <summary>The ordinal a presence marker maps to for a required object, which is always there.</summary>
    public const int AlwaysPresent = -2;

    /// <summary>The name within the owner's path, such as <c>Country</c> for <c>Home.Country</c>.</summary>
    public string Name => Path[(Path.LastIndexOf('.') + 1)..];

    /// <summary>Its properties and those of the objects nested in it, in order.</summary>
    public IEnumerable<BoundProperty> AllProperties => Properties.Concat(Children.SelectMany(static c => c.AllProperties));

    /// <summary>It and the objects nested in it.</summary>
    public IEnumerable<BoundNested> SelfAndDescendants => new[] { this }.Concat(Children.SelectMany(static c => c.SelfAndDescendants));

    /// <summary>This object with its paths relative to <paramref name="prefix"/>, which it starts with.</summary>
    public BoundNested RelativeTo(string prefix)
        => this with
        {
            Path = Path.Length == prefix.Length ? "" : Path[(prefix.Length + 1)..],
            Presence = [.. Presence.Select(p => p with { Name = p.Name[(prefix.Length + 1)..] })],
            Properties = [.. Properties.Select(p => p with { Name = p.Name[(prefix.Length + 1)..] })],
            Children = [.. Children.Select(c => c.RelativeTo(prefix))],
        };
}
