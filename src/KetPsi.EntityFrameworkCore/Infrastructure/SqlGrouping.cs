using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using KetPsi.EntityFrameworkCore.Execution;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;

namespace KetPsi.EntityFrameworkCore.Infrastructure;

/// <summary>
/// The operators and terminals generated interceptors call for <c>GroupBy</c>: grouping an entity query, filtering and
/// ordering the groups, selecting their keys and aggregates, counting them, and returning the groups themselves.
/// Applications don't call this.
/// </summary>
/// <remarks>
/// The statement groups with <c>GROUP BY</c>, filters groups with <c>HAVING</c> and orders them by key parts and
/// aggregates, as EF Core does. The values a predicate, an ordering or a <c>Select</c> reads are
/// <see cref="GroupValue"/>s; the value slots of their count predicates come with each call, like a <c>Where</c>'s.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SqlGrouping
{
    /// <summary>Whether <paramref name="source"/> is a grouped KetPsi query; otherwise the interceptor calls the original operator.</summary>
    /// <typeparam name="T">The grouping type, <c>IGrouping&lt;TKey, TElement&gt;</c>, which generated code may not be able to name.</typeparam>
    public static bool IsInterceptable<T>(IQueryable<T> source)
    {
        ArgumentNullException.ThrowIfNull(source);

        return source is IGroupedQueryable;
    }

    /// <summary>
    /// Appends <c>GroupBy</c>, with or without an element selector: the rows are grouped by the key paths. When the
    /// groups themselves are returned, each row is read with <paramref name="keyReader"/> and
    /// <paramref name="elementReader"/>.
    /// </summary>
    /// <param name="source">The entity query.</param>
    /// <param name="keyPaths">
    /// The property paths of the key, one per member of a composite key: <c>"Status"</c> for <c>x =&gt; x.Status</c>,
    /// or <c>"Blog.Name"</c> for <c>x =&gt; x.Blog.Name</c> through a reference navigation.
    /// </param>
    /// <param name="keyReader">The generated key reader: its ordinals are those of <paramref name="keyPaths"/>, in order.</param>
    /// <param name="elementPropertyNames">The property paths the element reader reads, in the order of its ordinals.</param>
    /// <param name="elementEntityPaths">
    /// The navigation paths of the entities the element reader uses, in the order of its entities: <c>[""]</c> for
    /// the grouped entity itself when there is no element selector.
    /// </param>
    /// <param name="elementReader">The generated element reader: the element selector's body, or the grouped entity.</param>
    /// <param name="keyEntityPaths">
    /// For a key that is an entity, such as <c>x =&gt; x.Blog</c>, the path the key reader reads it at, with
    /// <paramref name="keyPaths"/> its columns; <see langword="null"/> for any other key.
    /// </param>
    /// <param name="elementValue">For an element selector that computes one value, that value; conditions, orderings and aggregates over the group's rows read it.</param>
    /// <param name="elementSlots">The value slots of <paramref name="elementValue"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="keyPaths"/> is empty or has an empty path.</exception>
    public static IQueryable<IGrouping<TKey, TElement>> GroupBy<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TKey, TElement>(
        IQueryable<TSource> source,
        IReadOnlyList<string> keyPaths,
        ProjectionReader<TKey> keyReader,
        IReadOnlyList<string> elementPropertyNames,
        IReadOnlyList<string> elementEntityPaths,
        ProjectionReader<TElement> elementReader,
        IReadOnlyList<string>? keyEntityPaths = null,
        ValueTemplate? elementValue = null,
        object?[]? elementSlots = null)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(keyPaths);
        ArgumentNullException.ThrowIfNull(keyReader);
        ArgumentNullException.ThrowIfNull(elementPropertyNames);
        ArgumentNullException.ThrowIfNull(elementEntityPaths);
        ArgumentNullException.ThrowIfNull(elementReader);
        if (keyPaths.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.GroupKeyRequired, nameof(keyPaths));
        }

        foreach (var path in keyPaths)
        {
            ArgumentException.ThrowIfNullOrEmpty(path, nameof(keyPaths));
        }

        var query = SqlQuery.ToSqlQueryable(source);
        var group = new GroupByNode(
            query.Tail, [.. keyPaths], [.. elementPropertyNames], [.. elementEntityPaths], keyEntityPaths: keyEntityPaths is null ? null : [.. keyEntityPaths],
            elementValue: elementValue, elementSlots: elementSlots);
        return new GroupedQueryable<TKey, TElement>(query.Context, group, keyReader, elementReader);
    }

    /// <summary>
    /// Appends <c>GroupBy</c> with a computed key, such as <c>x =&gt; x.CreatedAt.Year</c> or
    /// <c>x =&gt; new { x.CreatedAt.Year, Big = x.Price &gt; 100 }</c>: each part is a property path or a value the database
    /// computes, which the rows are grouped by, as EF Core groups them. The groups themselves cannot be returned; select
    /// their key and aggregates.
    /// </summary>
    /// <param name="source">The entity query.</param>
    /// <param name="keyPaths">For each key part, its property path, or an empty string for a computed part.</param>
    /// <param name="keyValues">For each key part, its computed value, or <see langword="null"/> for a property path.</param>
    /// <param name="keySlots">The value slots of <paramref name="keyValues"/>.</param>
    /// <param name="keyReader">The generated key reader: its ordinals are those of the key parts, in order.</param>
    /// <param name="elementPropertyNames">The property paths the element reader reads, in the order of its ordinals.</param>
    /// <param name="elementEntityPaths">The navigation paths of the entities the element reader uses.</param>
    /// <param name="elementReader">The generated element reader.</param>
    /// <param name="keyEntityPaths">
    /// For a key that is a complex value, such as <c>x =&gt; x.Home.Country</c>, the path the key reader reads it at,
    /// with the key parts its columns; <see langword="null"/> for any other key.
    /// </param>
    /// <param name="elementValue">For an element selector that computes one value, that value; conditions, orderings and aggregates over the group's rows read it.</param>
    /// <param name="elementSlots">The value slots of <paramref name="elementValue"/>.</param>
    /// <exception cref="ArgumentException">The key has no part, or a part is neither a path nor a computed value.</exception>
    public static IQueryable<IGrouping<TKey, TElement>> GroupBy<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TKey, TElement>(
        IQueryable<TSource> source,
        IReadOnlyList<string> keyPaths,
        IReadOnlyList<ValueTemplate?> keyValues,
        object?[] keySlots,
        ProjectionReader<TKey> keyReader,
        IReadOnlyList<string> elementPropertyNames,
        IReadOnlyList<string> elementEntityPaths,
        ProjectionReader<TElement> elementReader,
        IReadOnlyList<string>? keyEntityPaths = null,
        ValueTemplate? elementValue = null,
        object?[]? elementSlots = null)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(keyPaths);
        ArgumentNullException.ThrowIfNull(keyValues);
        ArgumentNullException.ThrowIfNull(keySlots);
        ArgumentNullException.ThrowIfNull(keyReader);
        ArgumentNullException.ThrowIfNull(elementPropertyNames);
        ArgumentNullException.ThrowIfNull(elementEntityPaths);
        ArgumentNullException.ThrowIfNull(elementReader);
        if (keyPaths.Count == 0 || keyValues.Count != keyPaths.Count)
        {
            throw new ArgumentException(ExceptionMessages.GroupKeyRequired, nameof(keyPaths));
        }

        for (var i = 0; i < keyPaths.Count; i++)
        {
            if (keyValues[i] is null)
            {
                ArgumentException.ThrowIfNullOrEmpty(keyPaths[i], nameof(keyPaths));
            }
        }

        var query = SqlQuery.ToSqlQueryable(source);
        var group = new GroupByNode(
            query.Tail, [.. keyPaths], [.. elementPropertyNames], [.. elementEntityPaths], [.. keyValues], keySlots, keyEntityPaths is null ? null : [.. keyEntityPaths],
            elementValue, elementSlots);
        return new GroupedQueryable<TKey, TElement>(query.Context, group, keyReader, elementReader);
    }

    /// <summary>
    /// Appends <c>GroupBy</c> right after a <c>Select</c> of the entity query: the entities are grouped, with the
    /// <c>Select</c> as their element selector, as EF Core groups them; the key paths are the entity's, which the
    /// generator wrote through the projected members.
    /// </summary>
    /// <param name="source">
    /// The projected query, whose last operators are the <c>Select</c> and optionally <c>Where</c> and orderings on its
    /// members, written through them: the conditions filter the entities before they are grouped, and the orderings,
    /// which grouping drops, are ignored, as in EF Core.
    /// </param>
    /// <param name="keyPaths">The property paths of the key parts; an empty one for a computed part.</param>
    /// <param name="keyValues">The computed parts of the key, or <see langword="null"/> when none is.</param>
    /// <param name="keySlots">The values the computed parts read.</param>
    /// <param name="keyReader">Builds the key from its columns.</param>
    /// <param name="elementPropertyNames">The columns of the elements.</param>
    /// <param name="elementEntityPaths">The entities of the elements.</param>
    /// <param name="elementReader">Builds an element from its columns and entities.</param>
    /// <exception cref="InvalidOperationException">The query is not a projection right after its <c>Select</c>.</exception>
    public static IQueryable<IGrouping<TKey, TElement>> GroupByProjection<TSource, TKey, TElement>(
        IQueryable<TSource> source,
        IReadOnlyList<string> keyPaths,
        IReadOnlyList<ValueTemplate?>? keyValues,
        object?[]? keySlots,
        ProjectionReader<TKey> keyReader,
        IReadOnlyList<string> elementPropertyNames,
        IReadOnlyList<string> elementEntityPaths,
        ProjectionReader<TElement> elementReader)
    {
        ArgumentNullException.ThrowIfNull(keyPaths);
        ArgumentNullException.ThrowIfNull(keyReader);
        ArgumentNullException.ThrowIfNull(elementPropertyNames);
        ArgumentNullException.ThrowIfNull(elementEntityPaths);
        ArgumentNullException.ThrowIfNull(elementReader);
        if (keyPaths.Count == 0 || keyValues is not null && keyValues.Count != keyPaths.Count)
        {
            throw new ArgumentException(ExceptionMessages.GroupKeyRequired, nameof(keyPaths));
        }

        var query = SqlProjection.ToProjected(source);
        var conditions = new List<WhereNode>();
        var tail = query.Tail;
        while (tail is WhereNode or OrderNode)
        {
            if (tail is WhereNode where)
            {
                conditions.Insert(0, where);
            }

            tail = tail.Parent!;
        }

        if (tail is not ProjectionNode { Parent: { } entities })
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.NotAProjectedQuery, source.GetType()));
        }

        foreach (var condition in conditions)
        {
            entities = new WhereNode(entities, condition.Predicate, [.. condition.Values]);
        }

        var group = new GroupByNode(entities, [.. keyPaths], [.. elementPropertyNames], [.. elementEntityPaths], keyValues is null ? null : [.. keyValues], keySlots);
        return new GroupedQueryable<TKey, TElement>(query.Context, group, keyReader, elementReader);
    }

    /// <summary>Appends <c>Where</c> on the groups: the predicate becomes a <c>HAVING</c> condition.</summary>
    /// <param name="source">The grouped query.</param>
    /// <param name="predicate">The predicate over <paramref name="operands"/>: property name <c>"0"</c> is <c>operands[0]</c>.</param>
    /// <param name="operands">The key parts and aggregates the predicate compares.</param>
    /// <param name="values">The value slots of the predicate and the operands' count predicates. The query takes ownership of the array.</param>
    public static IQueryable<T> Where<T>(IQueryable<T> source, PredicateTemplate predicate, IReadOnlyList<GroupValue> operands, object?[] values)
    {
        var query = ToGrouped(source);
        return (IQueryable<T>)query.WithTail(CreateHaving(query.Tail, predicate, operands, values));
    }

    /// <summary>Appends <c>OrderBy</c> on a key part or aggregate of the groups.</summary>
    public static IOrderedQueryable<T> OrderBy<T>(IQueryable<T> source, GroupValue value, object?[] values)
        => AppendOrder(source, value, values, descending: false, isThenBy: false);

    /// <summary>Appends <c>OrderByDescending</c> on a key part or aggregate of the groups.</summary>
    public static IOrderedQueryable<T> OrderByDescending<T>(IQueryable<T> source, GroupValue value, object?[] values)
        => AppendOrder(source, value, values, descending: true, isThenBy: false);

    /// <summary>Appends <c>ThenBy</c> on a key part or aggregate of the groups.</summary>
    public static IOrderedQueryable<T> ThenBy<T>(IOrderedQueryable<T> source, GroupValue value, object?[] values)
        => AppendOrder(source, value, values, descending: false, isThenBy: true);

    /// <summary>Appends <c>ThenByDescending</c> on a key part or aggregate of the groups.</summary>
    public static IOrderedQueryable<T> ThenByDescending<T>(IOrderedQueryable<T> source, GroupValue value, object?[] values)
        => AppendOrder(source, value, values, descending: true, isThenBy: true);

    /// <summary>
    /// Appends <c>Select</c> on the groups, or stands for the result selector of <c>GroupBy</c>: the query returns
    /// what <paramref name="reader"/> builds from each group's values.
    /// </summary>
    /// <param name="source">The grouped query.</param>
    /// <param name="values">The key parts and aggregates the reader reads; the ordinal of <c>values[i]</c> is <c>i</c>.</param>
    /// <param name="predicateValues">The value slots of the values' count predicates. The query takes ownership of the array.</param>
    /// <param name="reader">The generated reader: the <c>Select</c> lambda's body over the values.</param>
    /// <exception cref="ArgumentException"><paramref name="values"/> is empty, or a predicate reads a missing value slot.</exception>
    public static IQueryable<TResult> Select<T, TResult>(
        IQueryable<T> source, IReadOnlyList<GroupValue> values, object?[] predicateValues, ProjectionReader<TResult> reader)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(predicateValues);
        ArgumentNullException.ThrowIfNull(reader);
        if (values.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.GroupValuesRequired, nameof(values));
        }

        ValidateValues(values, predicateValues);

        var query = ToGrouped(source);
        return new ProjectedQueryable<TResult>(query.Context, new GroupSelectNode(query.Tail, [.. values], predicateValues), reader);
    }

    /// <summary>
    /// Appends <c>Select</c> on groups that reads the rows of each group too, such as <c>g.ToList()</c> or
    /// <c>g.OrderBy(x =&gt; x.Id).First()</c>: the groups are read first, then the rows of the grouped query with one
    /// more statement per collection, each matched to its group by its key, as EF Core joins them.
    /// </summary>
    /// <param name="source">The grouped query.</param>
    /// <param name="values">The values the reader reads, every part of the key among them.</param>
    /// <param name="predicateValues">The value slots of the values' count predicates.</param>
    /// <param name="rows">The rows the reader reads, as collections of the group's entity, which reach it after the values' entities.</param>
    /// <param name="reader">Reads a row of values and returns what builds the result once the rows are loaded.</param>
    /// <exception cref="ArgumentException">A collection is not the rows of a group, or a key part is not among the values.</exception>
    public static IQueryable<TResult> Select<T, TResult>(
        IQueryable<T> source,
        IReadOnlyList<GroupValue> values,
        object?[] predicateValues,
        IReadOnlyList<CollectionProjection> rows,
        ProjectionReader<Func<TResult>> reader)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(predicateValues);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(reader);
        if (values.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.GroupValuesRequired, nameof(values));
        }

        if (rows.Count == 0 || rows.Any(static r => !r.IsGroupRows))
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresCollections, nameof(rows));
        }

        ValidateValues(values, predicateValues);

        var query = ToGrouped(source);
        var select = new GroupSelectNode(query.Tail, [.. values], predicateValues, [.. rows], reader);

        // The results are built by the rows' reader once the rows are loaded.
        return new ProjectedQueryable<TResult>(query.Context, select, static (_, _, _) => throw new System.Diagnostics.UnreachableException());
    }

    /// <summary>Returns the groups: <c>ToList</c>. Rows are read ordered by the key and grouped where it changes.</summary>
    public static List<T> ToList<T>(IQueryable<T> source) => (List<T>)ToGrouped(source).ToList();

    /// <summary>Returns the groups: <c>ToListAsync</c>.</summary>
    public static async Task<List<T>> ToListAsync<T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        => (List<T>)await ToGrouped(source).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Returns the groups: <c>ToArray</c>.</summary>
    public static T[] ToArray<T>(IQueryable<T> source) => [.. ToList(source)];

    /// <summary>Returns the groups: <c>ToArrayAsync</c>.</summary>
    public static async Task<T[]> ToArrayAsync<T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        => [.. await ToListAsync(source, cancellationToken).ConfigureAwait(false)];

    /// <summary>Counts the groups: <c>Count</c>.</summary>
    public static int Count<T>(IQueryable<T> source)
        => Convert.ToInt32(ExecuteScalar(source, QueryTerminal.Count), CultureInfo.InvariantCulture);

    /// <summary>Counts the groups: <c>CountAsync</c>.</summary>
    public static async Task<int> CountAsync<T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        => Convert.ToInt32(await ExecuteScalarAsync(source, QueryTerminal.Count, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

    /// <summary>Counts the groups: <c>LongCount</c>.</summary>
    public static long LongCount<T>(IQueryable<T> source)
        => Convert.ToInt64(ExecuteScalar(source, QueryTerminal.LongCount), CultureInfo.InvariantCulture);

    /// <summary>Counts the groups: <c>LongCountAsync</c>.</summary>
    public static async Task<long> LongCountAsync<T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        => Convert.ToInt64(await ExecuteScalarAsync(source, QueryTerminal.LongCount, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

    /// <summary>Whether there is any group: <c>Any</c>.</summary>
    public static bool Any<T>(IQueryable<T> source)
        => Convert.ToBoolean(ExecuteScalar(source, QueryTerminal.Any), CultureInfo.InvariantCulture);

    /// <summary>Whether there is any group: <c>AnyAsync</c>.</summary>
    public static async Task<bool> AnyAsync<T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        => Convert.ToBoolean(await ExecuteScalarAsync(source, QueryTerminal.Any, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

    /// <summary>Creates the node of a <c>Where</c> on groups, before or after the grouped <c>Select</c>.</summary>
    internal static HavingNode CreateHaving(QueryNode parent, PredicateTemplate predicate, IReadOnlyList<GroupValue> operands, object?[] values)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(operands);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length < predicate.ValueCount)
        {
            throw new ArgumentException(
                string.Format(CultureInfo.InvariantCulture, ExceptionMessages.ValueCountMismatch, predicate.ValueCount, values.Length),
                nameof(values));
        }

        ValidateValues(operands, values);
        return new HavingNode(parent, predicate, [.. operands], values);
    }

    /// <summary>Creates the node of an ordering on groups, before or after the grouped <c>Select</c>.</summary>
    internal static GroupOrderNode CreateOrder(QueryNode parent, GroupValue value, object?[] values, bool descending, bool isThenBy)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(values);

        ValidateValues([value], values);
        return new GroupOrderNode(parent, value, values, descending, isThenBy);
    }

    private static void ValidateValues(IReadOnlyList<GroupValue> groupValues, object?[] values)
    {
        foreach (var value in groupValues)
        {
            ArgumentNullException.ThrowIfNull(value, nameof(groupValues));
            if (value.Predicate is { } predicate && predicate.ValueCount > values.Length)
            {
                throw new ArgumentException(
                    string.Format(CultureInfo.InvariantCulture, ExceptionMessages.ValueCountMismatch, predicate.ValueCount, values.Length),
                    nameof(values));
            }
        }
    }

    private static IOrderedQueryable<T> AppendOrder<T>(IQueryable<T> source, GroupValue value, object?[] values, bool descending, bool isThenBy)
    {
        var query = ToGrouped(source);
        return (IOrderedQueryable<T>)query.WithTail(CreateOrder(query.Tail, value, values, descending, isThenBy));
    }

    private static object? ExecuteScalar<T>(IQueryable<T> source, QueryTerminal terminal)
    {
        var query = ToGrouped(source);
        return QueryRunner.ExecuteScalar(query.Context, query.Tail, terminal);
    }

    private static Task<object?> ExecuteScalarAsync<T>(IQueryable<T> source, QueryTerminal terminal, CancellationToken cancellationToken)
    {
        var query = ToGrouped(source);
        return QueryRunner.ExecuteScalarAsync(query.Context, query.Tail, terminal, cancellationToken);
    }

    private static IGroupedQueryable ToGrouped<T>(IQueryable<T> source)
    {
        ArgumentNullException.ThrowIfNull(source);

        return source as IGroupedQueryable
            ?? throw new InvalidOperationException(
                string.Format(CultureInfo.InvariantCulture, ExceptionMessages.NotAGroupedQuery, source.GetType()));
    }
}
