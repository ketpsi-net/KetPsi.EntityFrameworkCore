using System.Collections.Concurrent;
using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure;

/// <summary>
/// The names properties have in JSON documents where the model renames them with <c>HasJsonPropertyName</c>, which
/// the generated JSON readers look properties up by. Code emitted by KetPsi.EntityFrameworkCore.Generator calls this;
/// applications don't.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class JsonNames
{
    // For each type stored as JSON with renamed properties, the CLR name of each renamed property by its JSON name.
    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, string>> Names = new();

    /// <summary>
    /// The CLR name of the property of <paramref name="type"/> named <paramref name="jsonName"/> in a JSON document:
    /// the name the model gives it, or <paramref name="jsonName"/> itself.
    /// </summary>
    public static string? ClrName(Type type, string? jsonName)
        => jsonName is not null && !Names.IsEmpty && Names.TryGetValue(type, out var names) && names.TryGetValue(jsonName, out var clrName)
            ? clrName
            : jsonName;

    /// <summary>Records the renamed properties of <paramref name="type"/>, as pairs of JSON and CLR names; the others are left out.</summary>
    internal static void Register(Type type, IEnumerable<(string JsonName, string ClrName)> names)
    {
        var renamed = names.Where(static n => !string.Equals(n.JsonName, n.ClrName, StringComparison.Ordinal))
            .GroupBy(static n => n.JsonName, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.First().ClrName, StringComparer.Ordinal);
        if (renamed.Count > 0)
        {
            Names[type] = renamed;
        }
    }
}
