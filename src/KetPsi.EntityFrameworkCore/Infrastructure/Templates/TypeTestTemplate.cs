using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace KetPsi.EntityFrameworkCore.Infrastructure.Templates;

/// <summary>
/// A test of a row's type in a table-per-hierarchy mapping: <c>x is Cat</c>, <c>OfType&lt;Cat&gt;()</c>, or
/// <c>x.GetType() == typeof(Cat)</c>. It reads the discriminator, as EF Core does.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TypeTestTemplate : PredicateTemplate
{
    /// <summary>Creates the template.</summary>
    /// <param name="navigationPath">
    /// The reference navigation whose target is tested, such as <c>Pet</c>; empty for the queried entity itself.
    /// </param>
    /// <param name="type">The type tested for.</param>
    /// <param name="exact">
    /// <see langword="true"/> to match only rows of <paramref name="type"/> itself, as <c>GetType() == typeof(T)</c>
    /// does; <see langword="false"/> to match rows of the types derived from it too.
    /// </param>
    public TypeTestTemplate(string navigationPath, Type type, bool exact)
        : base(valueCount: 0)
    {
        ArgumentNullException.ThrowIfNull(navigationPath);
        ArgumentNullException.ThrowIfNull(type);

        NavigationPath = navigationPath;
        Type = type;
        Exact = exact;
    }

    /// <summary>The reference navigation whose target is tested; empty for the queried entity itself.</summary>
    public string NavigationPath { get; }

    /// <summary>The type tested for.</summary>
    public Type Type { get; }

    /// <summary>Whether only rows of <see cref="Type"/> itself match, not those of the types derived from it.</summary>
    public bool Exact { get; }

    /// <summary>Whether a row of <paramref name="rowType"/> passes the test.</summary>
    internal bool Matches([NotNull] Type rowType) => Exact ? rowType == Type : Type.IsAssignableFrom(rowType);
}

/// <summary>
/// A type test resolved against the model: the discriminator values of the matching types, or a constant answer when
/// every type or none of them matches.
/// </summary>
internal sealed class DiscriminatorTemplate : PredicateTemplate
{
    public DiscriminatorTemplate(string? propertyName, IReadOnlyList<object?> values, bool matchesAll)
        : base(valueCount: 0)
    {
        PropertyName = propertyName;
        Values = values;
        MatchesAll = matchesAll;
    }

    /// <summary>The discriminator property, or a path to one; <see langword="null"/> when the answer is constant.</summary>
    public string? PropertyName { get; }

    /// <summary>The discriminator values of the matching types.</summary>
    public IReadOnlyList<object?> Values { get; }

    /// <summary>Whether every row matches.</summary>
    public bool MatchesAll { get; }
}
