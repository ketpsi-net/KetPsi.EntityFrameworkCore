using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using KetPsi.EntityFrameworkCore.Binding;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// Hands rows of a tracking query to EF Core's change tracker, the way EF Core's own queries do: an entity already
/// tracked under the row's key is returned as it is, without being refreshed; any other row is materialized, given its
/// shadow values, and attached as <see cref="EntityState.Unchanged"/>, which also runs EF Core's navigation fixup.
/// </summary>
internal sealed class EntityTracker<[DynamicallyAccessedMembers(EntityMembers.Required)] T>
    where T : class
{
    private readonly DbContext _context;
    private readonly KeyReader _key;
    private readonly (string Name, int Ordinal, Type ClrType)[] _shadowProperties;
    private readonly BoundEntity _entity;

    /// <param name="context">The context whose change tracker receives the entities.</param>
    /// <param name="entity">The bound entity; it must have a primary key.</param>
    public EntityTracker(DbContext context, BoundEntity entity)
    {
        _context = context;
        _key = new KeyReader(entity);
        _shadowProperties = [.. entity.ShadowProperties.Select(p => (p.Name, KeyReader.Ordinal(entity, p), p.ClrType))];
        _entity = entity;
    }

    /// <summary>Returns the tracked entity for the current row, materializing and attaching it when it is new.</summary>
    public T Track(DbDataReader row, Func<DbDataReader, T> materialize)
    {
        if (_context.Set<T>().Local.FindEntryUntyped(_key.Read(row)) is { } existing)
        {
            return existing.Entity;
        }

        var entity = materialize(row);
        var entry = _context.Entry(entity);

        // Shadow values must be in place before attaching, so EF Core snapshots them as original values.
        foreach (var (name, ordinal, clrType) in _shadowProperties)
        {
            // A shadow property of another type of the hierarchy is not the row's.
            if (entry.Metadata.FindProperty(name) is not null)
            {
                entry.Property(name).CurrentValue = KeyReader.ToClrValue(row.GetValue(ordinal), clrType);
            }
        }

        entry.State = EntityState.Unchanged;
        EntityTracker.MarkNotLoaded(entry, _entity);
        EntityTracker.AttachOwned(entry, _entity);
        return entity;
    }
}

/// <summary>Tracks the owned objects stored in a tracked entity's row.</summary>
internal static class EntityTracker
{
    /// <summary>Marks the properties the entity's row doesn't hold as not loaded, as EF Core marks them.</summary>
    public static void MarkNotLoaded(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, BoundEntity entity)
    {
#if NET11_0_OR_GREATER
        foreach (var property in entity.NotLoaded)
        {
            if (entry.Metadata.FindProperty(property.Name) is not null)
            {
                entry.Property(property.Name).IsLoaded = false;
            }
        }
#endif
    }

    /// <summary>Tracks the owned objects of <paramref name="entity"/>'s row, which <paramref name="owner"/> tracks.</summary>
    public static void AttachOwned(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry owner, BoundEntity entity)
    {
        foreach (var nested in entity.Nested)
        {
            AttachOwned(owner, nested);
        }

        foreach (var json in entity.Json)
        {
            AttachOwned(owner, json);
        }
    }

    /// <summary>
    /// Tracks an owned object or collection stored as JSON, as EF Core does: entries keyed by the owner's key, and a
    /// collection's elements numbered from 1. Complex types stored as JSON are part of their owner's entry.
    /// </summary>
    private static void AttachOwned(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry owner, BoundJson json)
    {
        if (!json.IsOwned)
        {
            return;
        }

        // EF Core marks an owned JSON object loaded when there is one, and never a collection.
        if (!json.IsCollection)
        {
            var reference = owner.Reference(json.Name);
            if (reference.CurrentValue is not null)
            {
                reference.IsLoaded = true;
            }

            if (reference is { CurrentValue: not null, TargetEntry: { State: EntityState.Detached } entry })
            {
                Attach(owner, entry, json, ordinal: null);
                foreach (var child in json.Children)
                {
                    AttachOwned(entry, child);
                }
            }

            return;
        }

        var collection = owner.Collection(json.Name);
        var ordinal = 0;
        foreach (var item in collection.CurrentValue ?? Array.Empty<object>())
        {
            ordinal++;
            if (owner.Context.Entry(item) is { State: EntityState.Detached } element)
            {
                Attach(owner, element, json, ordinal);
                foreach (var child in json.ElementChildren ?? [])
                {
                    AttachOwned(element, child);
                }
            }
        }
    }

    private static void Attach(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry owner, Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, BoundJson json, int? ordinal)
    {
        foreach (var (dependent, principal) in json.OwnerKey)
        {
            entry.Property(dependent).CurrentValue = owner.Property(principal).CurrentValue;
        }

        if (ordinal is { } number)
        {
            entry.Property(json.OrdinalKey!).CurrentValue = number;
        }

        entry.State = EntityState.Unchanged;
    }

    /// <summary>
    /// Tracks an owned object of a tracked entity, and the owned objects in it, as EF Core does: an entry of its own,
    /// keyed by its owner's key. Complex objects are part of their owner's entry.
    /// </summary>
    private static void AttachOwned(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry owner, BoundNested nested)
    {
        // A derived type's owned object is only on the rows of that type.
        if (!nested.IsOwned || owner.Metadata.FindNavigation(nested.Name) is null)
        {
            return;
        }

        // EF Core loads owned navigations with their owner, missing ones too.
        var reference = owner.Reference(nested.Name);
        reference.IsLoaded = true;
        if (reference is not { CurrentValue: not null, TargetEntry: { } entry } || entry.State != EntityState.Detached)
        {
            return;
        }

        foreach (var (dependent, principal) in nested.OwnerKey)
        {
            entry.Property(dependent).CurrentValue = owner.Property(principal).CurrentValue;
        }

        entry.State = EntityState.Unchanged;
        foreach (var child in nested.Children)
        {
            AttachOwned(entry, child);
        }
    }
}

