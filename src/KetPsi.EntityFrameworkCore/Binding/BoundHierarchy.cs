using KetPsi.EntityFrameworkCore.Filters;

namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>
/// The table-per-hierarchy mapping of an entity type: the discriminator column that tells each row's type, and the
/// concrete types a query of the entity can read, as EF Core maps them.
/// </summary>
/// <param name="RootClrType">The hierarchy's root type, which declares its query filters.</param>
/// <param name="Discriminator">The discriminator property, usually the shadow <c>Discriminator</c>.</param>
/// <param name="Types">
/// The entity type and the types derived from it that rows can be, with the discriminator value of each; abstract types
/// have no rows.
/// </param>
/// <param name="Filter">
/// The condition that keeps the rows of these types, as EF Core adds it: for a derived type, or for a root whose
/// discriminator mapping is not complete; <see langword="null"/> for a root that reads every row.
/// </param>
internal sealed record BoundHierarchy(Type RootClrType, BoundProperty Discriminator, IReadOnlyList<BoundConcreteType> Types, ResolvedQueryFilter? Filter)
{
    /// <summary>The concrete type of a row with <paramref name="value"/>, or <see langword="null"/> when no type has it.</summary>
    public BoundConcreteType? Find(object? value)
    {
        foreach (var type in Types)
        {
            if (Equals(type.DiscriminatorValue, value))
            {
                return type;
            }
        }

        return null;
    }
}

/// <summary>A concrete type of a hierarchy: its discriminator value, and its properties, inherited ones included.</summary>
/// <param name="ClrType">The type.</param>
/// <param name="DiscriminatorValue">The value its rows have in the discriminator column, as a CLR value.</param>
/// <param name="Properties">Its properties by name, among the entity's <see cref="BoundEntity.Properties"/>.</param>
internal sealed record BoundConcreteType(Type ClrType, object? DiscriminatorValue, IReadOnlyDictionary<string, BoundProperty> Properties);
