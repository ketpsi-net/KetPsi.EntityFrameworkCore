using KetPsi.EntityFrameworkCore.Filters;

namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>
/// The inheritance mapping of an entity type: the discriminator column that tells each row's type, and the concrete
/// types a query of the entity can read, as EF Core maps them. A table-per-type or table-per-concrete-type hierarchy is
/// read through a derived table built from <see cref="Tables"/>, which has every column a table-per-hierarchy table
/// would, its discriminator computed from the tables a row has, so the rest of the query reads it as one table.
/// </summary>
/// <param name="RootClrType">The hierarchy's root type, which declares its query filters.</param>
/// <param name="Discriminator">The discriminator property, usually the shadow <c>Discriminator</c>.</param>
/// <param name="Types">
/// The entity type and the types derived from it that rows can be, with the discriminator value of each; abstract types
/// have no rows.
/// </param>
/// <param name="Filter">
/// The condition that keeps the rows of these types, as EF Core adds it: for a derived type, or for a root whose
/// discriminator mapping is not complete; <see langword="null"/> for a root that reads every row, and for the tables of
/// a table-per-type or table-per-concrete-type mapping, which only have the rows of their types.
/// </param>
/// <param name="Strategy">How the hierarchy is mapped to tables.</param>
/// <param name="Tables">
/// For a table-per-type or table-per-concrete-type mapping, the tables a query of the entity reads, in the order the
/// derived table joins or unions them; <see langword="null"/> for table-per-hierarchy.
/// </param>
internal sealed record BoundHierarchy(
    Type RootClrType,
    BoundProperty Discriminator,
    IReadOnlyList<BoundConcreteType> Types,
    ResolvedQueryFilter? Filter,
    HierarchyStrategy Strategy = HierarchyStrategy.Tph,
    IReadOnlyList<BoundTable>? Tables = null)
{
    /// <summary>The name of the discriminator KetPsi computes for a mapping without a discriminator column.</summary>
    public const string ComputedDiscriminatorName = "<discriminator>";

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

/// <summary>How an inheritance hierarchy is mapped to tables.</summary>
internal enum HierarchyStrategy
{
    /// <summary>Table-per-hierarchy: one table, with a discriminator column.</summary>
    Tph,

    /// <summary>Table-per-type: a table for each type, with the columns its type declares, joined on the key.</summary>
    Tpt,

    /// <summary>Table-per-concrete-type: a table for each concrete type, with every column of its type.</summary>
    Tpc,
}

/// <summary>A table of a table-per-type or table-per-concrete-type hierarchy, and the properties it stores.</summary>
/// <param name="Table">The table name.</param>
/// <param name="Schema">The table's schema, or <see langword="null"/>.</param>
/// <param name="ClrType">The type the table belongs to.</param>
/// <param name="IsRequired">
/// For table-per-type, whether every row of the queried entity has a row in it, as the tables of the entity and its base
/// types do; the tables of derived types are joined to them as optional.
/// </param>
/// <param name="DiscriminatorValue">
/// The discriminator value of the rows it marks: for table-per-type, a row of a derived type's table is of that type
/// unless a table derived from it has the row too; <see langword="null"/> for an abstract type, whose rows are of a
/// derived type.
/// </param>
/// <param name="KeyColumns">The columns of the primary key in this table, in key order.</param>
/// <param name="Columns">Each property it stores, with its column in this table.</param>
internal sealed record BoundTable(
    string Table,
    string? Schema,
    Type ClrType,
    bool IsRequired,
    object? DiscriminatorValue,
    IReadOnlyList<string> KeyColumns,
    IReadOnlyList<(BoundProperty Property, string Column)> Columns)
{
    /// <summary>The column of <paramref name="property"/> in this table, or <see langword="null"/> when it isn't stored here.</summary>
    public string? ColumnOf(BoundProperty property)
    {
        foreach (var (stored, column) in Columns)
        {
            if (ReferenceEquals(stored, property))
            {
                return column;
            }
        }

        return null;
    }
}
