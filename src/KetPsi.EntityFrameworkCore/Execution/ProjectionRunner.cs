using System.Collections;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Filters;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// Executes projected queries: the statement selects the projected columns and entities, and the generated reader
/// builds each result. Projected entities are tracked, identity-resolved and given their includes as in EF Core, so
/// a projection with entities reads every row before it returns any; one with only columns streams them.
/// Results and exceptions match LINQ and EF Core.
/// </summary>
internal static class ProjectionRunner
{
    public static IEnumerable<T> Enumerate<T>(ProjectedQueryable<T> query)
    {
        if (HasCollections(query))
        {
            return ReadRows(query, rowLimit: null);
        }

        if (PrepareEntities(query, rowLimit: null) is { } entities)
        {
            return LoadEntities(entities);
        }

        var rows = Prepare(query, rowLimit: null);
        return QueryExecutor.Stream(query.Context, rows.Dialect, rows.Statement, rows.Materialize);
    }

    public static IAsyncEnumerable<T> EnumerateAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
    {
        if (HasCollections(query))
        {
            return ReadAllAsync(query, cancellationToken);
        }

        if (PrepareEntities(query, rowLimit: null) is { } entities)
        {
            return LoadEntitiesAsync(entities, cancellationToken);
        }

        var rows = Prepare(query, rowLimit: null);
        return QueryExecutor.StreamAsync(query.Context, rows.Dialect, rows.Statement, rows.Materialize, cancellationToken);
    }

    public static List<T> ToList<T>(ProjectedQueryable<T> query) => ReadRows(query, rowLimit: null);

    public static Task<List<T>> ToListAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => ReadRowsAsync(query, rowLimit: null, cancellationToken);

    public static T First<T>(ProjectedQueryable<T> query)
        => QueryRunner.FirstOf(ReadRows(query, QueryRunner.FirstRowLimit), isAsync: false);

    public static async Task<T> FirstAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => QueryRunner.FirstOf(await ReadRowsAsync(query, QueryRunner.FirstRowLimit, cancellationToken).ConfigureAwait(false), isAsync: true);

    public static T? FirstOrDefault<T>(ProjectedQueryable<T> query)
        => QueryRunner.FirstOrDefaultOf(ReadRows(query, QueryRunner.FirstRowLimit));

    public static async Task<T?> FirstOrDefaultAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => QueryRunner.FirstOrDefaultOf(await ReadRowsAsync(query, QueryRunner.FirstRowLimit, cancellationToken).ConfigureAwait(false));

    public static T Last<T>(ProjectedQueryable<T> query)
        => QueryRunner.FirstOf(ReadRows(Reversed(query, QueryRunner.LastMethod), QueryRunner.FirstRowLimit), isAsync: false);

    public static async Task<T> LastAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => QueryRunner.FirstOf(
            await ReadRowsAsync(Reversed(query, QueryRunner.LastMethod), QueryRunner.FirstRowLimit, cancellationToken).ConfigureAwait(false),
            isAsync: true);

    public static T? LastOrDefault<T>(ProjectedQueryable<T> query)
        => QueryRunner.FirstOrDefaultOf(ReadRows(Reversed(query, QueryRunner.LastOrDefaultMethod), QueryRunner.FirstRowLimit));

    public static async Task<T?> LastOrDefaultAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => QueryRunner.FirstOrDefaultOf(
            await ReadRowsAsync(Reversed(query, QueryRunner.LastOrDefaultMethod), QueryRunner.FirstRowLimit, cancellationToken).ConfigureAwait(false));

    public static T Single<T>(ProjectedQueryable<T> query)
        => QueryRunner.SingleOf(ReadRows(query, QueryRunner.SingleRowLimit), isAsync: false);

    public static async Task<T> SingleAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => QueryRunner.SingleOf(await ReadRowsAsync(query, QueryRunner.SingleRowLimit, cancellationToken).ConfigureAwait(false), isAsync: true);

    public static T? SingleOrDefault<T>(ProjectedQueryable<T> query)
        => QueryRunner.SingleOrDefaultOf(ReadRows(query, QueryRunner.SingleRowLimit), isAsync: false);

    public static async Task<T?> SingleOrDefaultAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => QueryRunner.SingleOrDefaultOf(await ReadRowsAsync(query, QueryRunner.SingleRowLimit, cancellationToken).ConfigureAwait(false), isAsync: true);

    public static int Count<T>(ProjectedQueryable<T> query)
        => Convert.ToInt32(ExecuteScalar(query, QueryTerminal.Count), CultureInfo.InvariantCulture);

    public static async Task<int> CountAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => Convert.ToInt32(await ExecuteScalarAsync(query, QueryTerminal.Count, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

    public static long LongCount<T>(ProjectedQueryable<T> query)
        => Convert.ToInt64(ExecuteScalar(query, QueryTerminal.LongCount), CultureInfo.InvariantCulture);

    public static async Task<long> LongCountAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => Convert.ToInt64(await ExecuteScalarAsync(query, QueryTerminal.LongCount, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

    public static bool Any<T>(ProjectedQueryable<T> query)
        => Convert.ToBoolean(ExecuteScalar(query, QueryTerminal.Any), CultureInfo.InvariantCulture);

    public static async Task<bool> AnyAsync<T>(ProjectedQueryable<T> query, CancellationToken cancellationToken)
        => Convert.ToBoolean(await ExecuteScalarAsync(query, QueryTerminal.Any, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

    // Contains is Any over the rows whose value is the given one.
    public static bool Contains<T>(ProjectedQueryable<T> query, T value)
        => Any(query.WithTail(new ContainsNode(query.Tail, [value])));

    public static Task<bool> ContainsAsync<T>(ProjectedQueryable<T> query, T value, CancellationToken cancellationToken)
        => AnyAsync(query.WithTail(new ContainsNode(query.Tail, [value])), cancellationToken);

    /// <summary>
    /// For each property name the reader was created with, its ordinal in the statement, which selects
    /// <see cref="ProjectionNode.Columns"/> in order, then for each of its values, its ordinal after them.
    /// </summary>
    internal static int[] Ordinals(ProjectionNode projection)
    {
        var columns = projection.Columns;
        var ordinals = new int[projection.PropertyNames.Count + projection.Values.Count];
        for (var i = 0; i < projection.PropertyNames.Count; i++)
        {
            ordinals[i] = IndexOf(columns, projection.PropertyNames[i]);
        }

        for (var i = 0; i < projection.Values.Count; i++)
        {
            ordinals[projection.PropertyNames.Count + i] = columns.Count + i;
        }

        return ordinals;
    }

    private static int IndexOf(IReadOnlyList<string> columns, string name)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            if (string.Equals(columns[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new ArgumentException(name, nameof(name));
    }

    // Last is the first row of the query read in reverse.
    private static ProjectedQueryable<T> Reversed<T>(ProjectedQueryable<T> query, string method)
        => query.WithTail(new ReverseOrderNode(query.Tail, method));

    private static List<T> ReadRows<T>(ProjectedQueryable<T> query, int? rowLimit) => PrepareList(query, rowLimit).Run();

    private static async Task<List<T>> ReadRowsAsync<T>(ProjectedQueryable<T> query, int? rowLimit, CancellationToken cancellationToken)
        => await PrepareList(query, rowLimit).RunAsync(isAsync: true, cancellationToken).ConfigureAwait(false);

    /// <summary>Prepares reading the query's results, at most <paramref name="rowLimit"/> of them, with their entities and collections.</summary>
    internal static PreparedQuery<List<T>> PrepareList<T>(ProjectedQueryable<T> query, int? rowLimit)
        => QueryRunner.WithDefaultRow(query.Tail, PrepareRowsList(query, rowLimit));

    private static PreparedQuery<List<T>> PrepareRowsList<T>(ProjectedQueryable<T> query, int? rowLimit)
    {
        if (query.Projection is GroupSelectNode { Rows.Count: > 0 })
        {
            return PrepareWithGroupRows(query, rowLimit);
        }

        if (HasCollections(query))
        {
            return PrepareWithCollections(query, rowLimit);
        }

        if (PrepareEntities(query, rowLimit) is { } entities)
        {
            return new PreparedQuery<List<T>>(
                entities.Statement.Statement,
                (isAsync, cancellationToken) => entities.Loader.LoadAsync(entities.Statement, entities.Read, isAsync, cancellationToken));
        }

        var rows = Prepare(query, rowLimit);
        var context = query.Context;
        return new PreparedQuery<List<T>>(
            rows.Statement,
            (isAsync, cancellationToken) => QueryExecutor.ReadAllAsync(context, rows.Dialect, rows.Statement, rows.Materialize, isAsync, cancellationToken));
    }

    private static object? ExecuteScalar<T>(ProjectedQueryable<T> query, QueryTerminal terminal)
        => QueryRunner.ExecuteScalar(query.Context, query.Tail, terminal);

    private static Task<object?> ExecuteScalarAsync<T>(ProjectedQueryable<T> query, QueryTerminal terminal, CancellationToken cancellationToken)
        => QueryRunner.ExecuteScalarAsync(query.Context, query.Tail, terminal, cancellationToken);

    private static PreparedRows<T> Prepare<T>(ProjectedQueryable<T> query, int? rowLimit)
    {
        var (_, dialect, statement) = QueryRunner.PrepareStatement(query.Context, query.Tail, QueryTerminal.Rows, rowLimit);
        var ordinals = Ordinals(query.Projection);
        var reader = query.Reader;
        return new PreparedRows<T>(dialect, statement, row => reader(row, ordinals, []));
    }

    /// <summary>
    /// For each value of a grouped <c>Select</c>, its ordinal in the statement, which selects the values in order.
    /// </summary>
    internal static int[] Ordinals(GroupSelectNode projection) => [.. Enumerable.Range(0, projection.Values.Count)];

    private static int[] Ordinals(QueryNode projection) => projection switch
    {
        ProjectionNode entityProjection => Ordinals(entityProjection),
        GroupSelectNode groupProjection => Ordinals(groupProjection),
        _ => throw new UnreachableException(projection.GetType().ToString()),
    };

    // Included collections load with the keys of every entity read, so every row is read before any is returned.
    private static IEnumerable<T> LoadEntities<T>(ProjectedEntities<T> entities)
    {
        foreach (var result in entities.Loader.Load(entities.Statement, entities.Read))
        {
            yield return result;
        }
    }

    private static async IAsyncEnumerable<T> LoadEntitiesAsync<T>(
        ProjectedEntities<T> entities, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var result in await entities.Loader.LoadAsync(entities.Statement, entities.Read, cancellationToken).ConfigureAwait(false))
        {
            yield return result;
        }
    }

    /// <summary>The statement and loader for a projection that selects entities, or <see langword="null"/> without.</summary>
    private static ProjectedEntities<T>? PrepareEntities<T>(ProjectedQueryable<T> query, int? rowLimit)
    {
        // Groups have no entities: their values are keys and aggregates.
        if (query.Projection is not ProjectionNode { EntityPaths.Count: > 0 } projection)
        {
            return null;
        }

        var context = query.Context;
        var bind = QueryRunner.Binder(context);
        var entity = QueryRunner.RootEntity(bind, QueryRunner.RootOf(query.Tail));
        var includes = IncludeTree.FromChain(
            entity, query.Tail, bind, QueryRunner.InvalidPathReporter(query.Context), autoIncludes: true, projection.EntityPaths);
        var dialect = SqlDialects.Resolve(context.Database.ProviderName);
        var filtersFor = QueryRunner.FiltersFor(context, query.Tail);

        var tracking = QueryRunner.ResolveTracking(query.Tail, context.ChangeTracker.QueryTrackingBehavior);
        if (tracking == QueryTrackingBehavior.NoTracking)
        {
            // Only the includes a projected entity gets are applied, so only they can form a cycle, as in EF Core.
            foreach (var path in projection.EntityPaths)
            {
                includes?.Find(path)?.EnsureNoCycle();
            }
        }
        else
        {
            includes?.IgnoreWalkBacks(QueryRunner.WalkBackReporter(context));
        }

        var statement = SqlBuilder.BuildRows(entity, query.Tail, dialect, includes, filtersFor, rowLimit, bind);
        var ordinals = Ordinals(projection);
        var reader = query.Reader;
        return new ProjectedEntities<T>(
            statement,
            new IncludeLoader(context, dialect, tracking, filtersFor, bind),
            (row, read) => reader(row, ordinals, read));
    }

    private static bool HasCollections<T>(ProjectedQueryable<T> query)
        => query.Projection is ProjectionNode { Collections.Count: > 0 } or GroupSelectNode { Rows.Count: > 0 };

    /// <summary>
    /// Reads a <c>Select</c> on groups that reads their rows: the groups with their keys, then the rows of the grouped
    /// query with one more statement per collection, matched to the groups by key, as EF Core joins them. Only the rows
    /// a group reads are read as entities, so only they are tracked, as in EF Core.
    /// </summary>
    private static PreparedQuery<List<T>> PrepareWithGroupRows<T>(ProjectedQueryable<T> query, int? rowLimit)
    {
        var select = (GroupSelectNode)query.Projection;
        var group = GroupByOf(select);
        var keyOrdinals = Enumerable.Range(0, group.KeyPaths.Count)
            .Select(part => select.Values.ToList().FindIndex(v => v.Kind == GroupValueKind.Key && v.KeyIndex == part))
            .ToArray();
        if (keyOrdinals.Contains(-1))
        {
            throw new UnreachableException("A Select that reads the rows of groups reads every part of their key.");
        }

        var context = query.Context;
        var (_, dialect, statement) = QueryRunner.PrepareStatement(context, query.Tail, QueryTerminal.Rows, rowLimit);
        var ordinals = Ordinals(select);
        var reader = (ProjectionReader<Func<T>>)select.RowsReader!;
        return new PreparedQuery<List<T>>(statement, async (isAsync, cancellationToken) =>
        {
            var groups = new List<(object?[] Key, object?[] Rows)>();
            var builders = await QueryExecutor.ReadAllAsync(context, dialect, statement, row =>
            {
                var rows = new object?[select.Rows.Count];
                for (var i = 0; i < rows.Length; i++)
                {
                    rows[i] = select.Rows[i].CreateItems();
                }

                groups.Add(([.. keyOrdinals.Select(o => GroupKeyValue(row.GetValue(o)))], rows));
                return reader(row, ordinals, rows);
            }, isAsync, cancellationToken).ConfigureAwait(false);

            for (var i = 0; i < select.Rows.Count; i++)
            {
                var byKey = new Dictionary<object?[], List<IList>>(KeyReader.Comparer);
                foreach (var (key, rows) in groups)
                {
                    if (!byKey.TryGetValue(key, out var lists))
                    {
                        byKey.Add(key, lists = []);
                    }

                    lists.Add((IList)rows[i]!);
                }

                await LoadGroupRowsAsync(context, group, select.Rows[i], byKey, dialect, isAsync, cancellationToken).ConfigureAwait(false);
            }

            return builders.ConvertAll(static build => build());
        });
    }

    private static GroupByNode GroupByOf(QueryNode node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (current is GroupByNode group)
            {
                return group;
            }
        }

        throw new UnreachableException("A Select on groups follows GroupBy.");
    }

    // SQL Server compares keys as its default collation does: strings without case and trailing spaces.
    private static object? GroupKeyValue(object value)
        => value switch
        {
            DBNull => null,
            string text => text.TrimEnd(' ').ToUpperInvariant(),
            _ => value,
        };

    // The rows of the grouped query, with their key, in the collection's order; each is added to its group's list.
    private static async ValueTask LoadGroupRowsAsync(
        DbContext context,
        GroupByNode group,
        CollectionProjection rows,
        Dictionary<object?[], List<IList>> byKey,
        ISqlDialect dialect,
        bool isAsync,
        CancellationToken cancellationToken)
    {
        if (byKey.Count == 0)
        {
            return;
        }

        var bind = QueryRunner.Binder(context);
        var entity = QueryRunner.RootEntity(bind, QueryRunner.RootOf(group));
        var filtersFor = QueryRunner.FiltersFor(context, group);
        var tracking = QueryRunner.ResolveTracking(group, context.ChangeTracker.QueryTrackingBehavior);

        var chain = (QueryNode)group.Parent!;
        if (rows.Predicate is { } predicate)
        {
            chain = new WhereNode(chain, predicate, rows.SlotValues);
        }

        // The grouped entity's key orders the rows last, as EF Core orders them.
        var ordered = new HashSet<string>(StringComparer.Ordinal);
        var computedOrderings = 0;
        foreach (var ordering in rows.Orderings)
        {
            var isThenBy = ordered.Count + computedOrderings > 0;
            if (ordering.Key is { } key)
            {
                chain = new OrderNode(chain, key, rows.SlotValues, ordering.Descending, isThenBy);
                computedOrderings++;
                continue;
            }

            chain = new OrderNode(chain, ordering.PropertyPath, ordering.Descending, isThenBy);
            ordered.Add(ordering.PropertyPath);
        }

        foreach (var key in entity.PrimaryKey ?? [])
        {
            if (ordered.Add(key.Name))
            {
                chain = new OrderNode(chain, key.Name, descending: false, isThenBy: ordered.Count + computedOrderings > 1);
            }
        }

        // The element's paths, then the key: its property parts, then its computed ones.
        var keyColumns = new List<string>();
        var keyValues = new List<Infrastructure.Templates.ValueTemplate>();
        var keyPositions = new int[group.KeyPaths.Count];
        for (var i = 0; i < group.KeyPaths.Count; i++)
        {
            if (group.KeyValues?[i] is { } computed)
            {
                keyPositions[i] = -1 - keyValues.Count;
                keyValues.Add(computed);
            }
            else
            {
                keyPositions[i] = keyColumns.Count;
                keyColumns.Add(group.KeyPaths[i]);
            }
        }

        // The value an element selector computes is selected as the database computes it, before the key's.
        var columns = rows.PropertyNames.Where(static n => n != CollectionProjection.GroupElementName).ToList();
        var readsElement = columns.Count != rows.PropertyNames.Count;
        if (readsElement)
        {
            keyValues.Insert(0, new Infrastructure.Templates.GroupElementValueTemplate());
        }

        var propertyNames = columns.Concat(keyColumns).ToList();
        var element = new ProjectionNode(chain, propertyNames, rows.EntityPaths, values: keyValues, valueSlots: group.KeySlots);
        var statement = SqlBuilder.BuildRows(entity, element, dialect, includes: null, filtersFor, rowLimit: null, bind, groupElement: group);
        var selected = Ordinals(element);
        var firstKeyValue = propertyNames.Count + (readsElement ? 1 : 0);
        var keyOrdinals = keyPositions
            .Select(position => position >= 0 ? selected[columns.Count + position] : selected[firstKeyValue - 1 - position])
            .ToArray();

        // The reader's ordinals are in the order of its property names, the computed element's among them.
        var ordinals = new int[rows.PropertyNames.Count];
        for (int i = 0, column = 0; i < rows.PropertyNames.Count; i++)
        {
            ordinals[i] = rows.PropertyNames[i] == CollectionProjection.GroupElementName ? selected[propertyNames.Count] : selected[column++];
        }

        // Only the rows of each group the paging keeps are read, one for First, so the others are never tracked.
        var skip = Math.Max(rows.Skip, 0);
        var take = rows.NavigationPath == CollectionProjection.GroupFirstPath ? 1 : rows.Take is { } count ? Math.Max(count, 0) : (int?)null;
        var positions = skip > 0 || take is not null ? new Dictionary<object?[], int>(KeyReader.Comparer) : null;
        List<IList>? current = null;
        var loader = new IncludeLoader(context, dialect, tracking, filtersFor, bind);
        await loader.LoadAsync(statement, (row, roots) =>
        {
            var item = rows.ReadElement(row, ordinals, roots);
            foreach (var items in current!)
            {
                items.Add(item);
            }

            return true;
        }, row =>
        {
            // EF Core joins the rows by key equality, which a null key part never matches, so a null key's group has none.
            object?[] key = [.. keyOrdinals.Select(o => GroupKeyValue(row.GetValue(o)))];
            if (key.Contains(null) || !byKey.TryGetValue(key, out current))
            {
                return false;
            }

            if (positions is not null)
            {
                positions.TryGetValue(key, out var position);
                positions[key] = position + 1;
                return position >= skip && (take is not { } limit || position < skip + limit);
            }

            return true;
        }, isAsync, cancellationToken).ConfigureAwait(false);
    }

    // The collections load with the keys of every row read, so every row is read before any is returned.
    private static async IAsyncEnumerable<T> ReadAllAsync<T>(ProjectedQueryable<T> query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var result in await ReadRowsAsync(query, rowLimit: null, cancellationToken).ConfigureAwait(false))
        {
            yield return result;
        }
    }

    /// <summary>
    /// Reads a projection that selects collections: the rows with their entities, then each collection with one more
    /// statement that matches the keys of the rows' parents, as an included collection is loaded. Each result is built
    /// once its collections are loaded, so a collection can be an array or a set.
    /// </summary>
    private static PreparedQuery<List<T>> PrepareWithCollections<T>(ProjectedQueryable<T> query, int? rowLimit)
    {
        var projection = (ProjectionNode)query.Projection;
        var context = query.Context;
        var bind = QueryRunner.Binder(context);
        var entity = QueryRunner.RootEntity(bind, QueryRunner.RootOf(query.Tail));
        var includes = IncludeTree.FromChain(
            entity,
            query.Tail,
            bind,
            QueryRunner.InvalidPathReporter(query.Context),
            autoIncludes: true,
            [.. projection.EntityPaths, .. projection.Collections.Where(static c => c.Projection.EntityPaths.Contains("")).Select(static c => c.Projection.NavigationPath)]);
        var dialect = SqlDialects.Resolve(context.Database.ProviderName);
        var filtersFor = QueryRunner.FiltersFor(context, query.Tail);
        var tracking = QueryRunner.ResolveTracking(query.Tail, context.ChangeTracker.QueryTrackingBehavior);
        if (tracking == QueryTrackingBehavior.NoTracking)
        {
            foreach (var path in projection.EntityPaths)
            {
                includes?.Find(path)?.EnsureNoCycle();
            }
        }
        else
        {
            includes?.IgnoreWalkBacks(QueryRunner.WalkBackReporter(context));
        }

        var statement = SqlBuilder.BuildRows(entity, query.Tail, dialect, includes, filtersFor, rowLimit, bind);
        var loader = new IncludeLoader(context, dialect, tracking, filtersFor, bind);
        var ordinals = Ordinals(projection);
        var reader = (ProjectionReader<Func<T>>)projection.CollectionReader!;
        var collections = projection.Collections;
        var parentKeys = new KeyReader[collections.Count];
        for (var i = 0; i < collections.Count; i++)
        {
            var collection = collections[i];
            var keyTypes = collection.KeyTypes.ToArray();
            parentKeys[i] = new KeyReader([.. collection.KeyPaths.Select((path, k) => (IndexOf(projection.Columns, path), keyTypes[k]))]);
        }

        var plan = new CollectionPlan<T>(statement, loader, includes, dialect, filtersFor, bind, ordinals, reader, collections, parentKeys);
        return new PreparedQuery<List<T>>(statement.Statement, (isAsync, cancellationToken) => ReadWithCollectionsAsync(plan, isAsync, cancellationToken));
    }

    private static async ValueTask<List<T>> ReadWithCollectionsAsync<T>(CollectionPlan<T> plan, bool isAsync, CancellationToken cancellationToken)
    {
        var (statement, loader, includes, dialect, filtersFor, bind, ordinals, reader, collections, parentKeys) = plan;
        var parents = new List<(object?[] Key, IList Items)>[collections.Count];
        for (var i = 0; i < collections.Count; i++)
        {
            parents[i] = [];
        }

        var builders = await loader.LoadAsync(statement, (row, roots) =>
        {
            // Each row gets lists of its own, which its reader can keep and its builder converts.
            var entities = new object?[roots.Length + collections.Count];
            roots.CopyTo(entities, 0);
            for (var i = 0; i < collections.Count; i++)
            {
                var items = collections[i].Projection.CreateItems();
                entities[roots.Length + i] = items;
                parents[i].Add((parentKeys[i].Read(row), items));
            }

            return reader(row, ordinals, entities);
        }, isAsync, cancellationToken).ConfigureAwait(false);

        for (var i = 0; i < collections.Count; i++)
        {
            var collectionIncludes = collections[i].Projection.EntityPaths.Contains("")
                ? includes?.Find(collections[i].Projection.NavigationPath)
                : null;
            await LoadCollectionAsync(collections[i], parents[i], collectionIncludes, loader, dialect, filtersFor, bind, isAsync, cancellationToken)
                .ConfigureAwait(false);
        }

        return builders.ConvertAll(static build => build());
    }

    private static async ValueTask LoadCollectionAsync(
        ProjectedCollection collection,
        List<(object?[] Key, IList Items)> parents,
        IncludeTree? includes,
        IncludeLoader loader,
        ISqlDialect dialect,
        Func<BoundEntity, IReadOnlyList<ResolvedQueryFilter>> filtersFor,
        Func<Type, BoundEntity> bind,
        bool isAsync,
        CancellationToken cancellationToken)
    {
        // Owned entities can't be tracked without their owner, as EF Core says.
        if (loader.IsTracking && collection.Projection.EntityPaths.Contains("")
            && (collection.Json?.IsOwned ?? bind(collection.Navigation!.TargetClrType).IsOwned))
        {
            throw new InvalidOperationException(ExceptionMessages.OwnedProjectedWhenTracking);
        }

        // A parent without a key, such as one through a missing optional reference, has no elements.
        var keys = new Dictionary<object?[], List<IList>>(KeyReader.Comparer);
        foreach (var (key, items) in parents)
        {
            if (key.Any(static value => value is null))
            {
                continue;
            }

            if (!keys.TryGetValue(key, out var lists))
            {
                keys.Add(key, lists = []);
            }

            lists.Add(items);
        }

        if (keys.Count == 0)
        {
            return;
        }

        var navigation = collection.Navigation;
        var projected = collection.Projection;

        // The elements of a collection stored as JSON are the rows OPENJSON reads from the owners' rows, as EF Core reads them.
        var target = collection.Json is { } json ? JsonElements(collection.Owner!, json, dialect) : bind(navigation!.TargetClrType);
        var targetKey = navigation?.TargetKey ?? [.. collection.Owner!.PrimaryKey!.Select(ProjectedCollection.OwnerKeyName)];

        // A many-to-many navigation's elements are matched through its join entity.
        QueryNode root = collection.Json is null ? new RootNode(target.ClrType) : new RootNode(target.ClrType, unmapped: target);
        if (navigation?.Skip is { } skip)
        {
            root = JoinNode.ToJoinEntity(root, skip);
        }

        QueryNode chain = new ParentKeysNode(root, targetKey, [.. keys.Keys]);
        if (projected.Predicate is { } predicate)
        {
            chain = new WhereNode(chain, predicate, projected.SlotValues);
        }

        // The related entity's key orders the elements last, as EF Core orders them.
        var ordered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ordering in projected.Orderings)
        {
            chain = new OrderNode(chain, ordering.PropertyPath, ordering.Descending, isThenBy: ordered.Count > 0);
            ordered.Add(ordering.PropertyPath);
        }

        foreach (var key in target.PrimaryKey ?? [])
        {
            if (ordered.Add(key.Name))
            {
                chain = new OrderNode(chain, key.Name, descending: false, isThenBy: ordered.Count > 1);
            }
        }

        // The element reader reads its own paths; the foreign key that matches the parents follows them.
        var element = new ProjectionNode(chain, [.. projected.PropertyNames, .. targetKey], projected.EntityPaths);
        var statement = SqlBuilder.BuildRows(target, element, dialect, includes, filtersFor, rowLimit: null, bind);
        var ordinals = Ordinals(element);
        var foreignKey = new KeyReader([.. targetKey.Select((name, k) =>
            (ordinals[projected.PropertyNames.Count + k], navigation is null ? target.GetProperty(name).ClrType : KeyType(target, navigation, name)))]);

        await loader.LoadAsync(statement, (row, roots) =>
        {
            // SQL Server can match string keys that differ in case; EF Core's fixup compares them exactly.
            if (keys.TryGetValue(foreignKey.Read(row), out var lists))
            {
                var item = projected.ReadElement(row, ordinals, roots);
                foreach (var items in lists)
                {
                    items.Add(item);
                }
            }

            return true;
        }, isAsync, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The elements of a collection stored as JSON as an entity of their own: the rows <c>OPENJSON</c> reads from the
    /// owners' documents, with the owner's key, the element's index, which orders them as stored, and a column for each
    /// property of the element, read with <c>JSON_VALUE</c> and cast to its store type, as EF Core reads them.
    /// </summary>
    private static BoundEntity JsonElements(BoundEntity owner, BoundJson json, ISqlDialect dialect)
    {
        const string ownerAlias = "o";
        const string rowAlias = "j";
        string Quote(string name) => dialect.QuoteIdentifier(name);
        string Cast(string value, string storeType)
            => storeType.Contains("char", StringComparison.OrdinalIgnoreCase) ? value : "CAST(" + value + " AS " + storeType + ")";

        var keys = owner.PrimaryKey!;
        var value = Quote(rowAlias) + "." + Quote("value");

        // An object element is read whole from its document, which its reader parses, nested objects included.
        var isObject = !json.Members.Any(static m => m.Name == BoundJson.ValueName);
        var columns = keys.Select(k => Quote(ownerAlias) + "." + Quote(k.ColumnName) + " AS " + Quote(ProjectedCollection.OwnerKeyName(k)))
            .Append("CAST(" + Quote(rowAlias) + "." + Quote("key") + " AS int) AS " + Quote(ProjectedCollection.IndexName))
            .Concat(isObject ? [value + " AS " + Quote(BoundJson.JsonName)] : [])
            .Concat(json.Members.Select(m => (m.JsonPath == "$" ? Cast(value, m.StoreType)
                : Cast("JSON_VALUE(" + value + ", '" + m.JsonPath!.Replace("'", "''", StringComparison.Ordinal) + "')", m.StoreType))
                + " AS " + Quote(BoundJson.ElementColumn(m))));
        var table = owner.Source ?? dialect.QualifyTable(owner.Table, owner.Schema);
        var source = "(SELECT " + string.Join(", ", columns) + " FROM " + table + " AS " + Quote(ownerAlias)
            + " CROSS APPLY OPENJSON(" + Quote(ownerAlias) + "." + Quote(json.Container.ColumnName) + ", '"
            + json.JsonPath.Replace("'", "''", StringComparison.Ordinal) + "') AS " + Quote(rowAlias) + ")";

        var ownerKeys = keys.Select(static k => k with { Name = ProjectedCollection.OwnerKeyName(k), ColumnName = ProjectedCollection.OwnerKeyName(k) }).ToList();
        var index = new BoundProperty(ProjectedCollection.IndexName, ProjectedCollection.IndexName, "int", IsNullable: false, typeof(int), IsShadow: false);
        var members = json.Members.Select(static m => m with { ColumnName = BoundJson.ElementColumn(m), JsonPath = null });
        BoundProperty[] document = isObject ? [new BoundProperty(BoundJson.JsonName, BoundJson.JsonName, "nvarchar(max)", IsNullable: true, typeof(string), IsShadow: false)] : [];
        return new BoundEntity(json.ClrType, owner.Table, owner.Schema, [.. members, .. ownerKeys, index, .. document], [.. ownerKeys, index], filterKeys: [], source: source);
    }

    // The type of a collection's foreign key part: the target's property, or the join entity's for a many-to-many one.
    private static Type KeyType(BoundEntity target, BoundNavigation navigation, string name)
        => navigation.Skip is { } skip
            ? skip.Join.GetProperty(name[(BoundNavigation.JoinPath.Length + 1)..]).ClrType
            : target.GetProperty(name).ClrType;

    private sealed record PreparedRows<T>(ISqlDialect Dialect, SqlStatement Statement, Func<DbDataReader, T> Materialize);

    private sealed record CollectionPlan<T>(
        IncludeStatement Statement,
        IncludeLoader Loader,
        IncludeTree? Includes,
        ISqlDialect Dialect,
        Func<BoundEntity, IReadOnlyList<ResolvedQueryFilter>> FiltersFor,
        Func<Type, BoundEntity> Bind,
        int[] Ordinals,
        ProjectionReader<Func<T>> Reader,
        IReadOnlyList<ProjectedCollection> Collections,
        KeyReader[] ParentKeys);

    private sealed record ProjectedEntities<T>(IncludeStatement Statement, IncludeLoader Loader, Func<DbDataReader, object?[], T> Read);
}
