using System.Collections;
using System.Runtime.CompilerServices;
using KetPsi.EntityFrameworkCore.Query;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// Returns the groups of a <c>GroupBy</c> themselves, as EF Core does: the statement reads each row's key and element
/// ordered by the key, and consecutive rows with the same key form a group. Elements that are entities are tracked,
/// identity-resolved and given their includes like projected entities. The order of the elements within a group is
/// the database's, which EF Core doesn't define either. A key that is an entity or a complex value is read like a
/// projected one, and a group starts where its columns change, as EF Core compares them.
/// </summary>
internal static class GroupRunner
{
    public static IEnumerable<IGrouping<TKey, TElement>> Enumerate<TKey, TElement>(GroupedQueryable<TKey, TElement> query)
        => Group(ProjectionRunner.Enumerate(Rows(query)));

    public static IAsyncEnumerable<IGrouping<TKey, TElement>> EnumerateAsync<TKey, TElement>(
        GroupedQueryable<TKey, TElement> query, CancellationToken cancellationToken)
        => GroupAsync(ProjectionRunner.EnumerateAsync(Rows(query), cancellationToken), cancellationToken);

    public static List<IGrouping<TKey, TElement>> ToList<TKey, TElement>(GroupedQueryable<TKey, TElement> query) => [.. Enumerate(query)];

    public static async Task<List<IGrouping<TKey, TElement>>> ToListAsync<TKey, TElement>(
        GroupedQueryable<TKey, TElement> query, CancellationToken cancellationToken)
    {
        var groups = new List<IGrouping<TKey, TElement>>();
        await foreach (var group in EnumerateAsync(query, cancellationToken).ConfigureAwait(false))
        {
            groups.Add(group);
        }

        return groups;
    }

    /// <summary>
    /// The query that reads each row as its key and element: a projection of the key paths, then the element's
    /// columns and entities, which the statement orders by the key.
    /// </summary>
    private static ProjectedQueryable<Row<TKey, TElement>> Rows<TKey, TElement>(GroupedQueryable<TKey, TElement> query)
    {
        var group = query.Group;
        var projection = new ProjectionNode(
            query.Tail, [.. KeyColumnNames(group), .. group.ElementPropertyNames], [.. group.KeyEntityPaths, .. group.ElementEntityPaths]);
        var keyCount = group.KeyPaths.Count;
        var keyEntityCount = group.KeyEntityPaths.Count;
        var keyReader = query.KeyReader;
        var elementReader = query.ElementReader;
        return new ProjectedQueryable<Row<TKey, TElement>>(
            query.Context,
            projection,
            (reader, ordinals, entities) => new(
                keyReader(reader, ordinals[..keyCount], entities[..keyEntityCount]),
                elementReader(reader, ordinals[keyCount..], entities[keyEntityCount..]),
                keyEntityCount == 0 ? null : Columns(reader, ordinals[..keyCount])));
    }

    // The statement selects the key's columns first, as it groups by them, whatever their names; a computed part, which
    // has no path, or a path read twice gets a name of its own, so the projection's distinct columns keep one per part.
    private static List<string> KeyColumnNames(GroupByNode group)
    {
        var names = new List<string>(group.KeyPaths.Count);
        for (var i = 0; i < group.KeyPaths.Count; i++)
        {
            var path = group.KeyPaths[i];
            names.Add(path.Length == 0 || names.Contains(path) ? "<key:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ">" : path);
        }

        return names;
    }

    // The values of an entity or complex key's columns, which tell its groups apart.
    private static object?[] Columns(System.Data.Common.DbDataReader reader, ReadOnlySpan<int> ordinals)
    {
        var values = new object?[ordinals.Length];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = reader.IsDBNull(ordinals[i]) ? null : reader.GetValue(ordinals[i]);
        }

        return values;
    }

    private static IEnumerable<IGrouping<TKey, TElement>> Group<TKey, TElement>(IEnumerable<Row<TKey, TElement>> rows)
    {
        QueryGrouping<TKey, TElement>? current = null;
        foreach (var row in rows)
        {
            if (Starts(current, row))
            {
                if (current is not null)
                {
                    yield return current;
                }

                current = new QueryGrouping<TKey, TElement>(row.Key, row.Columns);
            }

            current!.Add(row.Element);
        }

        if (current is not null)
        {
            yield return current;
        }
    }

    private static async IAsyncEnumerable<IGrouping<TKey, TElement>> GroupAsync<TKey, TElement>(
        IAsyncEnumerable<Row<TKey, TElement>> rows, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        QueryGrouping<TKey, TElement>? current = null;
        await foreach (var row in rows.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (Starts(current, row))
            {
                if (current is not null)
                {
                    yield return current;
                }

                current = new QueryGrouping<TKey, TElement>(row.Key, row.Columns);
            }

            current!.Add(row.Element);
        }

        if (current is not null)
        {
            yield return current;
        }
    }

    // A new group starts where the key changes, compared as C# compares it, as in EF Core; an entity or complex key by
    // its columns, as an entity read without tracking is a new instance on each row.
    private static bool Starts<TKey, TElement>(QueryGrouping<TKey, TElement>? current, Row<TKey, TElement> row)
        => current is null || (row.Columns is { } columns
            ? !StructuralComparisons.StructuralEqualityComparer.Equals(current.Columns, columns)
            : !EqualityComparer<TKey>.Default.Equals(current.Key, row.Key));

    /// <summary>A row of the statement: its key, its element, and the columns of an entity or complex key.</summary>
    private readonly record struct Row<TKey, TElement>(TKey Key, TElement Element, object?[]? Columns);

    /// <summary>A group a query returned: its key and its elements, in the order they were read.</summary>
    private sealed class QueryGrouping<TKey, TElement>(TKey key, object?[]? columns) : IGrouping<TKey, TElement>
    {
        private readonly List<TElement> _elements = [];

        public TKey Key { get; } = key;

        public object?[]? Columns { get; } = columns;

        public void Add(TElement element) => _elements.Add(element);

        public IEnumerator<TElement> GetEnumerator() => _elements.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
