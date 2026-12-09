using System.Data.Common;
using System.Runtime.CompilerServices;
using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Filters;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Sql;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// Runs a query that reads entities, the queried one or those a projection selects, with their included navigations:
/// the statement that reads the entities with their joined references, then one statement per included collection
/// with the keys of the parents already read, and connects the entities the way EF Core's own queries do.
/// </summary>
/// <remarks>
/// <para>
/// Tracking queries attach every entity, which runs EF Core's navigation fixup, and mark each included navigation
/// as loaded. An entity the context already tracks is returned as it is, without being refreshed.
/// </para>
/// <para>
/// No-tracking queries create one instance per row and set the navigations, inverse navigations included, with
/// the generated <see cref="INavigationAccessor"/>s; a reference shared by several rows is a separate instance in
/// each. With identity resolution, every entity is one instance per key across the whole query, and, as the change
/// tracker would, the navigations between any two entities the query read are fixed up too.
/// </para>
/// </remarks>
internal sealed class IncludeLoader
{
    private readonly DbContext _context;
    private readonly ISqlDialect _dialect;
    private readonly QueryTrackingBehavior _tracking;
    private readonly Func<BoundEntity, IReadOnlyList<ResolvedQueryFilter>> _filtersFor;
    private readonly Func<Type, BoundEntity> _bindEntity;
    private readonly Dictionary<Type, Dictionary<object?[], object>> _identities = [];
    private readonly HashSet<(object Owner, object Item)> _addedToCollections = new(PairComparer.Instance);
    private readonly List<(object Entity, BoundForeignKey ForeignKey, object?[] Values)> _foreignKeys = [];
    private readonly Dictionary<BoundSkipNavigation, EntityMaterializer> _joinMaterializers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Type, Dictionary<object?[], object>> _trackedOwned = [];

    public IncludeLoader(
        DbContext context,
        ISqlDialect dialect,
        QueryTrackingBehavior tracking,
        Func<BoundEntity, IReadOnlyList<ResolvedQueryFilter>> filtersFor,
        Func<Type, BoundEntity> bindEntity)
    {
        _context = context;
        _dialect = dialect;
        _tracking = tracking;
        _filtersFor = filtersFor;
        _bindEntity = bindEntity;
    }

    /// <summary>Whether the query tracks the entities it reads.</summary>
    public bool IsTracking => _tracking == QueryTrackingBehavior.TrackAll;

    /// <summary>Runs <paramref name="statement"/> and its collection loads, and returns the read entities in row order.</summary>
    public List<object> Load(IncludeStatement statement)
        => Load(statement, QueriedEntity(statement));

    /// <summary>Runs <paramref name="statement"/> and its collection loads, and returns the read entities in row order.</summary>
    public ValueTask<List<object>> LoadAsync(IncludeStatement statement, CancellationToken cancellationToken)
        => LoadAsync(statement, QueriedEntity(statement), cancellationToken);

    /// <summary>
    /// Runs <paramref name="statement"/> and its collection loads, and returns what <paramref name="read"/> builds from
    /// each row and the entities of its <see cref="IncludeStatement.Roots"/>, in row order. The entities' collections
    /// are loaded after every row is read, before this returns.
    /// </summary>
    public List<T> Load<T>(IncludeStatement statement, Func<DbDataReader, object?[], T> read)
        => LoadAsync(statement, read, isAsync: false, CancellationToken.None).AsTask().GetAwaiter().GetResult();

    /// <summary>The async form of <see cref="Load{T}(IncludeStatement, Func{DbDataReader, object[], T})"/>.</summary>
    public ValueTask<List<T>> LoadAsync<T>(IncludeStatement statement, Func<DbDataReader, object?[], T> read, CancellationToken cancellationToken)
        => LoadAsync(statement, read, isAsync: true, cancellationToken);

    /// <summary>The form of <see cref="Load(IncludeStatement)"/> that runs synchronously or not.</summary>
    public ValueTask<List<object>> LoadAsync(IncludeStatement statement, bool isAsync, CancellationToken cancellationToken)
        => LoadAsync(statement, QueriedEntity(statement), isAsync, cancellationToken);

    private static Func<DbDataReader, object?[], object> QueriedEntity(IncludeStatement statement)
    {
        var root = statement.Roots[0];
        return (_, entities) => entities[root]!;
    }

    /// <summary>
    /// Runs <paramref name="statement"/> and its collection loads, synchronously or not, and returns what
    /// <paramref name="read"/> builds from each row and its root entities, in row order.
    /// </summary>
    public ValueTask<List<T>> LoadAsync<T>(
        IncludeStatement statement, Func<DbDataReader, object?[], T> read, bool isAsync, CancellationToken cancellationToken)
        => LoadAsync(statement, read, accept: null, isAsync, cancellationToken);

    /// <summary>
    /// The form of <see cref="LoadAsync{T}(IncludeStatement, Func{DbDataReader, object[], T}, bool, CancellationToken)"/>
    /// that skips the rows <paramref name="accept"/> rejects before reading their entities, which are then never tracked.
    /// </summary>
    public async ValueTask<List<T>> LoadAsync<T>(
        IncludeStatement statement, Func<DbDataReader, object?[], T> read, Func<DbDataReader, bool>? accept, bool isAsync, CancellationToken cancellationToken)
    {
        var plan = new StatementPlan(statement);
        var results = new List<T>();
        await ReadAsync(statement.Statement, row =>
        {
            if (accept is not null && !accept(row))
            {
                return;
            }

            var entities = ReadRow(plan, row);
            var roots = new object?[statement.Roots.Count];
            for (var i = 0; i < roots.Length; i++)
            {
                roots[i] = entities[statement.Roots[i]];
            }

            results.Add(read(row, roots));
            plan.CollectParents(row, entities);
        }, isAsync, cancellationToken).ConfigureAwait(false);

        await LoadCollectionsAsync(plan, isAsync, cancellationToken).ConfigureAwait(false);
        FixUpResolvedIdentities();
        return results;
    }

    private async ValueTask LoadCollectionsAsync(StatementPlan plan, bool isAsync, CancellationToken cancellationToken)
    {
        foreach (var load in plan.Loads)
        {
            if (load.Parents.Count == 0)
            {
                continue;
            }

            var navigation = load.Branch.Navigation;
            var keys = new Dictionary<object?[], List<object>>(KeyReader.Comparer);
            foreach (var (parent, key) in load.Parents)
            {
                if (!IsTracking)
                {
                    // EF Core gives every parent of an included collection a collection, empty or not.
                    Accessor(parent, navigation).EnsureCollection(parent);
                }

                if (key.Any(static value => value is null))
                {
                    continue;
                }

                if (!keys.TryGetValue(key, out var parents))
                {
                    keys.Add(key, parents = []);
                }

                parents.Add(parent);
            }

            if (keys.Count > 0)
            {
                var statement = SqlBuilder.BuildCollection(load.Branch, [.. keys.Keys], _dialect, _filtersFor, _bindEntity);
                var childPlan = new StatementPlan(statement);

                // A many-to-many navigation's targets name their parents through the join entity's columns.
                var skip = navigation.Skip;
                var foreignKey = skip is null
                    ? new KeyReader(load.Branch.Target.Entity, ForeignKeyProperties(load.Branch), offset: 0)
                    : new KeyReader(skip.Join, [.. skip.JoinSourceKey.Select(skip.Join.GetProperty)], statement.JoinOffset);
                // A filtered include's Skip and Take keep a window of each parent's children, in their order.
                var filter = load.Branch.Filter is { IsPaged: true } paged ? paged : null;
                var counts = filter is null ? null : new Dictionary<object?[], int>(KeyReader.Comparer);
                await ReadAsync(statement.Statement, row =>
                {
                    if (counts is not null)
                    {
                        var parentKey = foreignKey.Read(row);
                        counts.TryGetValue(parentKey, out var index);
                        counts[parentKey] = index + 1;
                        if (index < (filter!.Skip ?? 0) || filter.Take is { } take && index >= (filter.Skip ?? 0) + take)
                        {
                            return;
                        }
                    }

                    var entities = ReadRow(childPlan, row);
                    var child = entities[0]!;
                    childPlan.CollectParents(row, entities);
                    if (skip is not null && IsTracking)
                    {
                        // As EF Core does, the join row is tracked too, which fixes up both sides' collections.
                        TrackJoinRow(skip, row, statement.JoinOffset);
                    }

                    // SQL Server can match string keys that differ in case; EF Core's fixup compares them exactly.
                    if (keys.TryGetValue(foreignKey.Read(row), out var parents))
                    {
                        for (var i = 0; i < parents.Count; i++)
                        {
                            if (i > 0 && _tracking == QueryTrackingBehavior.NoTracking)
                            {
                                // Without identity resolution, each instance of the parent, such as a club two rows
                                // project, gets children of its own, as EF Core reads them for each.
                                var copies = ReadRow(childPlan, row);
                                child = copies[0]!;
                                childPlan.CollectParents(row, copies);
                            }

                            AddChild(parents[i], navigation, child);
                        }
                    }
                }, isAsync, cancellationToken).ConfigureAwait(false);

                await LoadCollectionsAsync(childPlan, isAsync, cancellationToken).ConfigureAwait(false);
            }

            if (IsTracking)
            {
                foreach (var (parent, _) in load.Parents)
                {
                    // Fixup filled the collections that have children; the others are created empty, as EF Core does.
                    Accessor(parent, navigation).EnsureCollection(parent);
                    MarkLoaded(parent, navigation);
                }
            }
        }
    }

    /// <summary>
    /// Attaches a many-to-many join row, unless the context already tracks it: an instance of its class, read with its
    /// generated reader, or a property bag for a shared-type join entity.
    /// </summary>
    private void TrackJoinRow(BoundSkipNavigation skip, DbDataReader row, int offset)
    {
        var join = skip.Join;
        var key = new KeyReader(join, offset).Read(row);
        if (skip.JoinClrType is null)
        {
            var set = _context.Set<Dictionary<string, object>>(skip.JoinEntityName);
            if (set.Local.FindEntryUntyped(key) is not null)
            {
                return;
            }

            var bag = new Dictionary<string, object>(StringComparer.Ordinal);
            for (var i = 0; i < join.Properties.Count; i++)
            {
                var property = join.Properties[i];
                bag[property.Name] = KeyReader.ToClrValue(row.GetValue(offset + i), property.ClrType)!;
            }

            set.Attach(bag);
            return;
        }

        if (!_joinMaterializers.TryGetValue(skip, out var materializer))
        {
            _joinMaterializers.Add(skip, materializer = new EntityMaterializer(join, offset));
        }

        if (materializer.FindTracked(row, _context, key) is not null)
        {
            return;
        }

        var entity = materializer.Read(row);
        var entry = _context.Entry(entity);
        foreach (var shadow in join.ShadowProperties)
        {
            entry.Property(shadow.Name).CurrentValue = KeyReader.ToClrValue(row.GetValue(offset + IndexOf(join, shadow)), shadow.ClrType);
        }

        entry.State = EntityState.Unchanged;
        EntityTracker.MarkNotLoaded(entry, join);
    }

    private static int IndexOf(BoundEntity entity, BoundProperty property)
    {
        for (var i = 0; i < entity.Properties.Count; i++)
        {
            if (ReferenceEquals(entity.Properties[i], property))
            {
                return i;
            }
        }

        return -1;
    }

    private IReadOnlyList<BoundProperty> ForeignKeyProperties(IncludeBranch branch)
    {
        var target = branch.Target.Entity;
        return [.. branch.Navigation.TargetKey.Select(target.GetProperty)];
    }

    private object?[] ReadRow(StatementPlan plan, DbDataReader row)
    {
        var entities = new object?[plan.Segments.Count];
        for (var i = 0; i < entities.Length; i++)
        {
            var segment = plan.Segments[i];
            if (segment.Parent is not { } parentIndex)
            {
                // A projected entity reached through an optional navigation can be missing.
                entities[i] = segment.IsPresent(row) ? Resolve(segment, row) : null;
                continue;
            }

            if (entities[parentIndex] is not { } parent)
            {
                continue;
            }

            var target = segment.IsPresent(row) ? Resolve(segment, row) : null;
            entities[i] = target;
            LinkReference(parent, segment.Navigation!, target);
        }

        return entities;
    }

    private object Resolve(SegmentReader segment, DbDataReader row)
    {
        if (segment.Key is not { } keyReader)
        {
            // A complex object is part of its owner; an owned one can't be tracked without it, as EF Core says.
            if (segment.Entity.IsOwned && IsTracking)
            {
                throw new InvalidOperationException(ExceptionMessages.OwnedProjectedWhenTracking);
            }

            return segment.Materialize(row);
        }

        var key = keyReader.Read(row);
        if (IsTracking)
        {
            if ((segment.Entity.IsOwned ? FindTrackedOwned(segment.Entity, key) : segment.FindTracked(row, _context, key)) is { } existing)
            {
                return existing;
            }

            var entity = segment.Materialize(row);
            var entry = _context.Entry(entity);
            if (segment.Entity.IsOwned)
            {
                _trackedOwned[segment.Entity.ClrType].Add(key, entity);
            }

            // Shadow values must be in place before attaching, so EF Core snapshots them as original values.
            foreach (var (name, ordinal, clrType) in segment.ShadowProperties)
            {
                // A shadow property of another type of the hierarchy is not the row's.
                if (entry.Metadata.FindProperty(name) is not null)
                {
                    entry.Property(name).CurrentValue = KeyReader.ToClrValue(row.GetValue(ordinal), clrType);
                }
            }

            entry.State = EntityState.Unchanged;
            EntityTracker.MarkNotLoaded(entry, segment.Entity);
            EntityTracker.AttachOwned(entry, segment.Entity);

            return entity;
        }

        if (_tracking == QueryTrackingBehavior.NoTrackingWithIdentityResolution)
        {
            var type = segment.IdentityType;
            if (!_identities.TryGetValue(type, out var identities))
            {
                _identities.Add(type, identities = new Dictionary<object?[], object>(KeyReader.Comparer));
            }

            if (!identities.TryGetValue(key, out var existing))
            {
                identities.Add(key, existing = segment.Materialize(row));
                foreach (var (foreignKey, reader) in segment.ForeignKeys)
                {
                    _foreignKeys.Add((existing, foreignKey, reader.Read(row)));
                }
            }

            return existing;
        }

        return segment.Materialize(row);
    }

    /// <summary>
    /// The tracked owned entity with <paramref name="key"/>: an owned type has no set to look it up in, so the entries of
    /// its type are read once per query.
    /// </summary>
    private object? FindTrackedOwned(BoundEntity entity, object?[] key)
    {
        if (!_trackedOwned.TryGetValue(entity.ClrType, out var tracked))
        {
            tracked = new Dictionary<object?[], object>(KeyReader.Comparer);
            foreach (var entry in _context.ChangeTracker.Entries())
            {
                // A type owned in an owner's row too has entries keyed alike: only those of this table are this owned type's.
                if (entry.Entity.GetType() == entity.ClrType && entry.Metadata.GetTableName() == entity.Table && entry.Metadata.GetSchema() == entity.Schema)
                {
                    tracked[[.. entity.PrimaryKey!.Select(p => entry.Property(p.Name).CurrentValue)]] = entry.Entity;
                }
            }

            _trackedOwned.Add(entity.ClrType, tracked);
        }

        return tracked.TryGetValue(key, out var existing) ? existing : null;
    }

    private void LinkReference(object parent, BoundNavigation navigation, object? target)
    {
        if (!navigation.IsDeclaredBy(parent))
        {
            return;
        }

        if (IsTracking)
        {
            // Attaching ran EF Core's fixup; what remains is recording that the navigation was loaded.
            MarkLoaded(parent, navigation);
            return;
        }

        if (target is null)
        {
            return;
        }

        Accessor(parent, navigation).SetReference(parent, target);
        LinkInverse(target, navigation, parent);
    }

    private void AddChild(object parent, BoundNavigation navigation, object child)
    {
        if (IsTracking)
        {
            return;
        }

        if (_addedToCollections.Add((parent, child)))
        {
            Accessor(parent, navigation).AddToCollection(parent, child);
        }

        LinkInverse(child, navigation, parent);
    }

    // The navigation back from a loaded entity to the entity it was loaded from, as EF Core's no-tracking queries set it.
    private void LinkInverse(object target, BoundNavigation navigation, object source)
    {
        if (navigation.InverseName is not { } inverseName)
        {
            return;
        }

        var inverse = _bindEntity(navigation.TargetClrType).GetNavigation(inverseName);
        var accessor = EntityNavigations.Get(target.GetType(), inverseName);
        if (!inverse.IsCollection)
        {
            accessor.SetReference(target, source);
        }
        else if (_addedToCollections.Add((target, source)))
        {
            accessor.AddToCollection(target, source);
        }
    }

    /// <summary>
    /// With identity resolution, connects every entity the query read to the principals it read, as the change tracker
    /// does: the reference to the principal, and the principal's reference or collection back.
    /// </summary>
    private void FixUpResolvedIdentities()
    {
        foreach (var (dependent, foreignKey, values) in _foreignKeys)
        {
            if (values.Any(static value => value is null)
                || !_identities.TryGetValue(foreignKey.PrincipalClrType, out var principals)
                || !principals.TryGetValue(values, out var principal))
            {
                continue;
            }

            if (foreignKey.DependentToPrincipal is { } reference)
            {
                EntityNavigations.Get(dependent.GetType(), reference).SetReference(dependent, principal);
            }

            if (foreignKey.PrincipalToDependent is { } inverse)
            {
                var accessor = EntityNavigations.Get(principal.GetType(), inverse);
                if (foreignKey.IsUnique)
                {
                    accessor.SetReference(principal, dependent);
                }
                else if (_addedToCollections.Add((principal, dependent)))
                {
                    accessor.AddToCollection(principal, dependent);
                }
            }
        }

        _foreignKeys.Clear();
    }

    private void MarkLoaded(object entity, BoundNavigation navigation)
    {
        var entry = _context.Entry(entity);
        if (entry.State != EntityState.Detached)
        {
            entry.Navigation(navigation.Name).IsLoaded = true;
        }
    }

    private static INavigationAccessor Accessor(object entity, BoundNavigation navigation)
        => EntityNavigations.Get(entity.GetType(), navigation.Name);

    private async ValueTask ReadAsync(SqlStatement statement, Action<DbDataReader> readRow, bool isAsync, CancellationToken cancellationToken)
    {
        if (!isAsync)
        {
            foreach (var _ in QueryExecutor.Stream(_context, _dialect, statement, row => { readRow(row); return true; }))
            {
            }

            return;
        }

        await foreach (var _ in QueryExecutor
            .StreamAsync(_context, _dialect, statement, row => { readRow(row); return true; }, cancellationToken)
            .ConfigureAwait(false))
        {
        }
    }

    /// <summary>How to read the entities of one statement's rows, and the parents each of its collections loads for.</summary>
    private sealed class StatementPlan
    {
        public StatementPlan(IncludeStatement statement)
        {
            Segments = [.. statement.Segments.Select(static s => new SegmentReader(s))];
            Loads = [.. statement.Collections.Select(load => new PendingLoad(
                load.Branch,
                load.Parent,
                new KeyReader(Segments[load.Parent].Entity, load.Branch.Navigation.SourceKey, Segments[load.Parent].Offset)))];
        }

        public IReadOnlyList<SegmentReader> Segments { get; }

        public IReadOnlyList<PendingLoad> Loads { get; }

        /// <summary>Records each entity of the row that a collection is loaded for, once per instance.</summary>
        public void CollectParents(DbDataReader row, object?[] entities)
        {
            foreach (var load in Loads)
            {
                // A navigation of a derived type loads for the entities of that type only.
                if (entities[load.Segment] is { } parent && load.Branch.Navigation.IsDeclaredBy(parent) && load.Seen.Add(parent))
                {
                    load.Parents.Add((parent, load.SourceKey.Read(row)));
                }
            }
        }
    }

    private sealed class PendingLoad(IncludeBranch branch, int segment, KeyReader sourceKey)
    {
        public IncludeBranch Branch { get; } = branch;

        public int Segment { get; } = segment;

        public KeyReader SourceKey { get; } = sourceKey;

        public List<(object Entity, object?[] Key)> Parents { get; } = [];

        public HashSet<object> Seen { get; } = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>Reads one entity from its columns in a row.</summary>
    private sealed class SegmentReader
    {
        private readonly EntityMaterializer _materializer;

        public SegmentReader(EntitySegment segment)
        {
            Entity = segment.Entity;
            Offset = segment.Offset;
            Parent = segment.Parent;
            Navigation = segment.Navigation;
            _materializer = new EntityMaterializer(Entity, Offset);
            Key = Entity.PrimaryKey is null ? null : new KeyReader(Entity, Offset);
            ShadowProperties = [.. Entity.ShadowProperties.Select(p => (p.Name, Offset + KeyReader.Ordinal(Entity, p), p.ClrType))];
            ForeignKeys = [.. Entity.ForeignKeys.Select(fk => (fk, new KeyReader(Entity, fk.Properties, Offset)))];
        }

        public BoundEntity Entity { get; }

        public int Offset { get; }

        public int? Parent { get; }

        public BoundNavigation? Navigation { get; }

        /// <summary>The type identities are resolved by: a hierarchy's root, whose types share one key space.</summary>
        public Type IdentityType => Entity.Hierarchy?.RootClrType ?? Entity.ClrType;

        public KeyReader? Key { get; }

        public IReadOnlyList<(string Name, int Ordinal, Type ClrType)> ShadowProperties { get; }

        /// <summary>The entity's foreign keys, each with the reader of its values.</summary>
        public IReadOnlyList<(BoundForeignKey ForeignKey, KeyReader Reader)> ForeignKeys { get; }

        /// <summary>
        /// Whether a left join found the entity: a missing one has null key columns. A complex or owned object read on its
        /// own is missing when its presence column is null.
        /// </summary>
        public bool IsPresent(DbDataReader row)
            => Key is not null
                ? !row.IsDBNull(Key.FirstOrdinal)
                : Entity.Presence.Count == 0 || !row.IsDBNull(Offset + KeyReader.Ordinal(Entity, Entity.Presence[0]));

        public object Materialize(DbDataReader row) => _materializer.Read(row);

        public object? FindTracked(DbDataReader row, DbContext context, object?[] key) => _materializer.FindTracked(row, context, key);
    }

    private sealed class PairComparer : IEqualityComparer<(object Owner, object Item)>
    {
        public static PairComparer Instance { get; } = new();

        public bool Equals((object Owner, object Item) x, (object Owner, object Item) y)
            => ReferenceEquals(x.Owner, y.Owner) && ReferenceEquals(x.Item, y.Item);

        public int GetHashCode((object Owner, object Item) obj)
            => HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Owner), RuntimeHelpers.GetHashCode(obj.Item));
    }
}
