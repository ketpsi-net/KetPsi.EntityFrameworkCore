using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>An entity property bound to its column.</summary>
/// <param name="Name">The property name.</param>
/// <param name="ColumnName">The unquoted column name.</param>
/// <param name="StoreType">The column's store type, such as <c>nvarchar(100)</c>.</param>
/// <param name="IsNullable">Whether the model allows the column to hold <see langword="null"/>.</param>
/// <param name="ClrType">The property's CLR type.</param>
/// <param name="IsShadow">
/// Whether the property exists only in the EF model, such as a foreign key without a CLR property. Generated readers
/// cannot set it, so tracked queries give its value to EF Core's change tracker instead.
/// </param>
/// <param name="Converter">
/// The value converter of the property's type mapping, which EF Core applies to every value sent to or read from the
/// column, such as an enum stored as a string or a strongly typed key stored as a number; <see langword="null"/> when
/// the column holds the CLR value itself, or an enum's underlying number.
/// </param>
/// <param name="JsonPath">
/// For a property of an object stored as JSON, where it is in the document of <paramref name="ColumnName"/>, such as
/// <c>$.Theme</c>, read with <c>JSON_VALUE</c>; <see langword="null"/> for a column.
/// </param>
/// <param name="Through">
/// For a property a query filter reads through a reference navigation, such as <c>Blog.IsDeleted</c>, the navigation
/// and what it reads; <see langword="null"/> for a property of the entity itself.
/// </param>
internal sealed record BoundProperty(
    string Name,
    string ColumnName,
    string StoreType,
    bool IsNullable,
    Type ClrType,
    bool IsShadow,
    ValueConverter? Converter = null,
    string? JsonPath = null,
    BoundReference? Through = null)
{
    /// <summary>The value the column holds for <paramref name="value"/>, as EF Core sends it.</summary>
    public object? ToProvider(object? value)
        => Converter is null || value is null && !Converter.ConvertsNulls ? value : Converter.ConvertToProvider(AsModelValue(value));

    // The compiler writes an enum constant into an expression tree as its number, which the converter must get as the
    // enum: EF Core 10 and later convert it themselves, EF Core 9's converters throw.
    private object? AsModelValue(object? value)
    {
        var model = Nullable.GetUnderlyingType(Converter!.ModelClrType) ?? Converter.ModelClrType;
        return model.IsEnum && value is not null && value.GetType() != model ? Enum.ToObject(model, value) : value;
    }

    /// <summary>The CLR value for a value read from the column, as EF Core materializes it.</summary>
    /// <remarks>A property <see cref="Through"/> a reference reads its target's column.</remarks>
    public object? FromProvider(object? value)
        => Converter is null || value is null or DBNull && !Converter.ConvertsNulls
            ? value
            : Converter.ConvertFromProvider(value is DBNull ? null : value);
}

/// <summary>
/// A property a query filter reads through a reference navigation, such as <c>Blog.IsDeleted</c> of a post's filter: the
/// navigation, its target entity, and the property of the target it reads, which can go through one more.
/// </summary>
/// <param name="Navigation">The reference navigation of the filtered entity.</param>
/// <param name="Target">The navigation's target entity.</param>
/// <param name="Read">The property of the target that is read.</param>
internal sealed record BoundReference(BoundNavigation Navigation, BoundEntity Target, BoundProperty Read);
