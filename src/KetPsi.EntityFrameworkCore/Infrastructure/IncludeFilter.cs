using System.ComponentModel;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;

namespace KetPsi.EntityFrameworkCore.Infrastructure;

/// <summary>
/// The operators of a filtered include, such as <c>Include(b =&gt; b.Posts.Where(p =&gt; p.IsPublic).OrderBy(p =&gt; p.Title).Take(3))</c>:
/// they choose and order the related entities of each parent, as EF Core applies them.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class IncludeFilter
{
    /// <summary>Creates the filter.</summary>
    /// <param name="text">
    /// The filter as written, which tells two filters of the same navigation apart: EF Core allows one filter per
    /// navigation, written again as it is.
    /// </param>
    /// <param name="predicate">The condition of the <c>Where</c> calls, or <see langword="null"/>.</param>
    /// <param name="values">The predicate's value slots.</param>
    /// <param name="orderings">The orderings, first the <c>OrderBy</c>, then each <c>ThenBy</c>.</param>
    /// <param name="skip">How many of each parent's entities <c>Skip</c> skips, or <see langword="null"/>.</param>
    /// <param name="take">How many of each parent's entities <c>Take</c> keeps, or <see langword="null"/>.</param>
    public IncludeFilter(string text, PredicateTemplate? predicate, object?[] values, IReadOnlyList<CollectionOrdering> orderings, int? skip, int? take)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(orderings);

        Text = text;
        Predicate = predicate;
        Values = values;
        Orderings = orderings;
        Skip = skip is { } skipped ? Math.Max(skipped, 0) : null;
        Take = take is { } taken ? Math.Max(taken, 0) : null;
    }

    /// <summary>The filter as written.</summary>
    public string Text { get; }

    /// <summary>The condition of the <c>Where</c> calls, or <see langword="null"/>.</summary>
    public PredicateTemplate? Predicate { get; }

    /// <summary>The predicate's value slots.</summary>
    public IReadOnlyList<object?> Values { get; }

    /// <summary>The orderings, first the <c>OrderBy</c>, then each <c>ThenBy</c>.</summary>
    public IReadOnlyList<CollectionOrdering> Orderings { get; }

    /// <summary>How many of each parent's entities are skipped, or <see langword="null"/>.</summary>
    public int? Skip { get; }

    /// <summary>How many of each parent's entities are kept, or <see langword="null"/>.</summary>
    public int? Take { get; }

    /// <summary>Whether each parent keeps a window of its entities.</summary>
    internal bool IsPaged => Skip is not null || Take is not null;

    /// <summary>Whether <paramref name="other"/> is the same filter: written the same, with the same values.</summary>
    internal bool IsSameAs(IncludeFilter other)
        => Text == other.Text && Skip == other.Skip && Take == other.Take && Values.SequenceEqual(other.Values);
}
