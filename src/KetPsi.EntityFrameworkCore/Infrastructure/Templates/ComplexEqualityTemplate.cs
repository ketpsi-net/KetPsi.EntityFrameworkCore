using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure.Templates;

/// <summary>
/// <c>x.Home == home</c>: a complex value compared with another, as the comparisons of its members in
/// <see cref="Members"/>. The path must be a complex or owned object stored in its owner's row, or as JSON, or, for a
/// struct, a column a value converter stores it in, compared whole by <see cref="Whole"/>. A navigation to an entity,
/// which EF Core compares by key, is not supported.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ComplexEqualityTemplate : PredicateTemplate
{
    /// <summary>Creates the template.</summary>
    public ComplexEqualityTemplate(string path, PredicateTemplate members, PredicateTemplate? whole = null)
        : base(Math.Max(members?.ValueCount ?? 0, whole?.ValueCount ?? 0))
    {
        ValidatePropertyName(path);
        ArgumentNullException.ThrowIfNull(members);

        Path = path;
        Members = members;
        Whole = whole;
    }

    /// <summary>The path of the compared object, such as <c>Home</c> or <c>Customer.Home.Country</c>.</summary>
    public string Path { get; }

    /// <summary>The comparisons of its members, AND-ed for equality and OR-ed for inequality.</summary>
    public PredicateTemplate Members { get; }

    /// <summary>For a struct, the comparison of the column that stores it whole, when the model maps it so.</summary>
    public PredicateTemplate? Whole { get; }
}
