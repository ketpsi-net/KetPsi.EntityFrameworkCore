using System.Data.Common;
using System.Globalization;
using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// Creates entities from the columns of an entity in a row, with the generated reader of the type each row is: the
/// entity's own for a type outside a hierarchy, or, for a table-per-hierarchy mapping, the one of the concrete type its
/// discriminator names, as EF Core materializes it.
/// </summary>
internal sealed class EntityMaterializer
{
    private readonly BoundEntity _entity;
    private readonly int _offset;
    private readonly (EntityOperations Operations, int[] Ordinals)? _single;
    private readonly Dictionary<BoundConcreteType, (EntityOperations Operations, int[] Ordinals)> _types = new(ReferenceEqualityComparer.Instance);
    private readonly int _discriminator;

    /// <param name="entity">The bound entity, whose <see cref="BoundEntity.Properties"/> the row selects in order.</param>
    /// <param name="offset">The ordinal of the entity's first column in the row.</param>
    public EntityMaterializer(BoundEntity entity, int offset = 0)
    {
        _entity = entity;
        _offset = offset;
        if (entity.Hierarchy is not { } hierarchy)
        {
            var operations = EntityReaders.GetOperations(entity.ClrType);
            _single = (operations, Shift(entity.GetOrdinals(operations.PropertyNames)));
            return;
        }

        _discriminator = offset + KeyReader.Ordinal(entity, hierarchy.Discriminator);
    }

    /// <summary>Creates the entity of the current row.</summary>
    /// <exception cref="InvalidOperationException">The discriminator names no concrete type, as EF Core reports.</exception>
    public object Read(DbDataReader row)
    {
        var (operations, ordinals) = Resolve(row);
        return operations.Read(row, ordinals);
    }

    /// <summary>Returns the entity the context already tracks under <paramref name="key"/>, for the current row's type.</summary>
    public object? FindTracked(DbDataReader row, DbContext context, object?[] key) => Resolve(row).Operations.FindTracked(context, key);

    private (EntityOperations Operations, int[] Ordinals) Resolve(DbDataReader row)
    {
        if (_single is { } single)
        {
            return single;
        }

        var hierarchy = _entity.Hierarchy!;
        var value = KeyReader.ToClrValue(row.GetValue(_discriminator), hierarchy.Discriminator.ClrType);
        var type = hierarchy.Find(value)
            ?? throw new InvalidOperationException(string.Format(
                CultureInfo.InvariantCulture, ExceptionMessages.DiscriminatorNotMatched, _entity.ClrType.Name, value));

        if (!_types.TryGetValue(type, out var resolved))
        {
            var operations = EntityReaders.GetOperations(type.ClrType);
            _types.Add(type, resolved = (operations, Shift(_entity.GetOrdinals(operations.PropertyNames, type))));
        }

        return resolved;
    }

    private int[] Shift(int[] ordinals) => _offset == 0 ? ordinals : [.. ordinals.Select(o => o < 0 ? o : o + _offset)];
}
