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
        EntityTracker.AttachOwned(entry, _entity);
        return entity;
    }
}

/// <summary>Tracks the owned objects stored in a tracked entity's row.</summary>
internal static class EntityTracker
{
    /// <summary>Tracks the owned objects of <paramref name="entity"/>'s row, which <paramref name="owner"/> tracks.</summary>
    public static void AttachOwned(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry owner, BoundEntity entity)
    {
        foreach (var nested in entity.Nested)
        {
            AttachOwned(owner, nested);
        }
    }

    /// <summary>
    /// Tracks an owned object of a tracked entity, and the owned objects in it, as EF Core does: an entry of its own,
    /// keyed by its owner's key. Complex objects are part of their owner's entry.
    /// </summary>
    private static void AttachOwned(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry owner, BoundNested nested)
    {
        if (!nested.IsOwned)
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

