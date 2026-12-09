using System.Collections;
using System.ComponentModel;
using System.Data.Common;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;

namespace KetPsi.EntityFrameworkCore.Infrastructure;

/// <summary>
/// A collection navigation a <c>Select</c> projects, such as <c>x.Posts</c> or
/// <c>x.Posts.Where(p =&gt; p.IsPublic).OrderBy(p =&gt; p.Title).Select(p =&gt; p.Title).ToList()</c>. It is loaded with
/// one more statement after the projected rows are read, which matches the keys of their parents, as an included
/// collection is; the related entity's query filters apply.
/// </summary>
/// <remarks>
/// The names in <see cref="Predicate"/>, <see cref="Orderings"/>, <see cref="PropertyNames"/> and
/// <see cref="EntityPaths"/> are property paths of the related entity, such as <c>Title</c> or <c>Author.Name</c>.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CollectionProjection
{
    /// <summary>
    /// The path of the rows of a group, which a <c>Select</c> on groups reads as a collection, such as <c>g.ToList()</c>
    /// or <c>g.OrderBy(x =&gt; x.Name).Select(x =&gt; x.Name).ToList()</c>.
    /// </summary>
    public const string GroupRowsPath = "<group>";

    /// <summary>
    /// The path of one row of a group, in its order, which <c>g.First()</c>, <c>g.FirstOrDefault()</c>, <c>g.Last()</c>
    /// and <c>g.ElementAtOrDefault(n)</c> read: the first after <see cref="Skip"/>.
    /// </summary>
    public const string GroupFirstPath = "<group:first>";

    /// <summary>
    /// The property name the rows of a group read the value its element selector computes by, such as
    /// <c>x.Rating * factor</c>: the database computes it with the <c>GroupBy</c>'s own values.
    /// </summary>
    public const string GroupElementName = "<element>";

    /// <summary>The navigation path of the rows of an entity set matched to the row by key, as <see cref="SetType"/> names them.</summary>
    public const string SetPath = "<set>";

    private protected CollectionProjection(
        string navigationPath,
        PredicateTemplate? predicate,
        object?[] slotValues,
        IReadOnlyList<CollectionOrdering> orderings,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        Type? setType = null,
        IReadOnlyList<string>? outerKeys = null,
        IReadOnlyList<string>? innerKeys = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(navigationPath);
        ArgumentNullException.ThrowIfNull(slotValues);
        ArgumentNullException.ThrowIfNull(orderings);
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(entityPaths);
        if (propertyNames.Count == 0 && entityPaths.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresColumns, nameof(propertyNames));
        }

        NavigationPath = navigationPath;
        SetType = setType;
        OuterKeys = outerKeys ?? [];
        InnerKeys = innerKeys ?? [];
        Predicate = predicate;
        SlotValues = slotValues;
        Orderings = orderings;
        PropertyNames = propertyNames;
        EntityPaths = entityPaths;
    }

    /// <summary>The collection navigation, or a path to one through references, such as <c>Blog.Posts</c>.</summary>
    public string NavigationPath { get; }

    /// <summary>
    /// For the rows of an entity set, such as <c>db.Posts.Where(p =&gt; p.BlogId == b.Id)</c> or the group of a
    /// <c>GroupJoin</c>, its entity type; <see langword="null"/> for a navigation.
    /// </summary>
    public Type? SetType { get; }

    /// <summary>For the rows of an entity set, the property paths of the row its <see cref="InnerKeys"/> match.</summary>
    public IReadOnlyList<string> OuterKeys { get; }

    /// <summary>For the rows of an entity set, their properties that match the row's <see cref="OuterKeys"/>.</summary>
    public IReadOnlyList<string> InnerKeys { get; }

    /// <summary>Whether these are rows of a group: <see cref="GroupRowsPath"/> or <see cref="GroupFirstPath"/>.</summary>
    internal bool IsGroupRows => NavigationPath is GroupRowsPath or GroupFirstPath;

    /// <summary>The condition on the related rows, or <see langword="null"/> for all of them.</summary>
    public PredicateTemplate? Predicate { get; }

    /// <summary>For the rows of a group, how many of each group's rows are skipped, in its order, as <c>Skip</c> does.</summary>
    public int Skip { get; init; }

    /// <summary>
    /// For the rows of a group, how many of each group's rows are read after <see cref="Skip"/>, as <c>Take</c> does;
    /// <see langword="null"/> for all of them.
    /// </summary>
    public int? Take { get; init; }

    /// <summary>The value slots of <see cref="Predicate"/>.</summary>
    public object?[] SlotValues { get; }

    /// <summary>
    /// The orderings of the elements, first to last. The related entity's key orders them last, so elements without an
    /// ordering come in key order.
    /// </summary>
    public IReadOnlyList<CollectionOrdering> Orderings { get; }

    /// <summary>The property paths the element reader reads, in the order of its ordinals.</summary>
    public IReadOnlyList<string> PropertyNames { get; }

    /// <summary>The navigation paths of the entities the element reader uses: <c>""</c> for the related entity itself.</summary>
    public IReadOnlyList<string> EntityPaths { get; }

    /// <summary>Creates the list the elements of one projected row are added to: a <c>List&lt;TElement&gt;</c>.</summary>
    internal abstract IList CreateItems();

    /// <summary>Reads one element from the current row of the collection's statement.</summary>
    internal abstract object? ReadElement(DbDataReader row, ReadOnlySpan<int> ordinals, ReadOnlySpan<object?> entities);
}

/// <summary>A projected collection whose elements are <typeparamref name="TElement"/>.</summary>
/// <typeparam name="TElement">The element type: the related entity, or what the collection's <c>Select</c> builds.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CollectionProjection<TElement> : CollectionProjection
{
    private readonly ProjectionReader<TElement> _reader;

    /// <summary>Creates the projected collection.</summary>
    /// <param name="navigationPath">The collection navigation, or a path to one through references, such as <c>Blog.Posts</c>.</param>
    /// <param name="predicate">The condition on the related rows, or <see langword="null"/> for all of them.</param>
    /// <param name="slotValues">The value slots of <paramref name="predicate"/>.</param>
    /// <param name="orderings">The orderings of the elements, first to last.</param>
    /// <param name="propertyNames">The property paths the element reader reads, in the order of its ordinals.</param>
    /// <param name="entityPaths">The navigation paths of the entities the element reader uses.</param>
    /// <param name="reader">The generated reader that builds one element from a row of the related entity.</param>
    /// <exception cref="ArgumentException">The element reads no property and no entity.</exception>
    public CollectionProjection(
        string navigationPath,
        PredicateTemplate? predicate,
        object?[] slotValues,
        IReadOnlyList<CollectionOrdering> orderings,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TElement> reader)
        : base(navigationPath, predicate, slotValues, orderings, propertyNames, entityPaths)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <summary>Creates the projected collection of the rows of an entity set whose keys match the row's.</summary>
    /// <param name="setType">The entity type of the set.</param>
    /// <param name="outerKeys">The property paths of the row the rows' keys match.</param>
    /// <param name="innerKeys">The rows' properties that match <paramref name="outerKeys"/>, in the same order.</param>
    /// <param name="predicate">The condition on the rows, or <see langword="null"/> for all of them.</param>
    /// <param name="slotValues">The value slots of <paramref name="predicate"/>.</param>
    /// <param name="orderings">The orderings of the elements, first to last.</param>
    /// <param name="propertyNames">The property paths the element reader reads, in the order of its ordinals.</param>
    /// <param name="entityPaths">The navigation paths of the entities the element reader uses.</param>
    /// <param name="reader">The generated reader that builds one element from a row of the set.</param>
    /// <exception cref="ArgumentException">The keys don't pair up, or the element reads no property and no entity.</exception>
    public CollectionProjection(
        Type setType,
        IReadOnlyList<string> outerKeys,
        IReadOnlyList<string> innerKeys,
        PredicateTemplate? predicate,
        object?[] slotValues,
        IReadOnlyList<CollectionOrdering> orderings,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TElement> reader)
        : base(SetPath, predicate, slotValues, orderings, propertyNames, entityPaths, setType, outerKeys, innerKeys)
    {
        ArgumentNullException.ThrowIfNull(setType);
        ArgumentNullException.ThrowIfNull(reader);
        if (outerKeys.Count == 0 || outerKeys.Count != innerKeys.Count)
        {
            throw new ArgumentException(ExceptionMessages.SetKeysMismatch, nameof(innerKeys));
        }

        _reader = reader;
    }

    internal override IList CreateItems() => new List<TElement>();

    internal override object? ReadElement(DbDataReader row, ReadOnlySpan<int> ordinals, ReadOnlySpan<object?> entities)
        => _reader(row, ordinals, entities);
}

/// <summary>An ordering of the elements of a projected collection, on a property path of the related entity.</summary>
/// <param name="PropertyPath">The ordered property, or a path to one through references, such as <c>Author.Name</c>; empty when <paramref name="Key"/> orders.</param>
/// <param name="Descending">Whether the ordering is descending.</param>
/// <param name="Key">
/// A value the database computes to order by, such as the element of a group whose element selector computes it, reading
/// the collection's values; <see langword="null"/> to order by <paramref name="PropertyPath"/>.
/// </param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct CollectionOrdering(string PropertyPath, bool Descending, ValueTemplate? Key = null);
