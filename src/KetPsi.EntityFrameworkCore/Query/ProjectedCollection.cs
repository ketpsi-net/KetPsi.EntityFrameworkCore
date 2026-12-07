using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>A collection a projection selects, bound to the model.</summary>
/// <param name="Projection">What the generated code asked for.</param>
/// <param name="Navigation">
/// The collection navigation, of the entity at the end of the path's references; <see langword="null"/> for a collection
/// stored as JSON.
/// </param>
/// <param name="KeyPaths">
/// The property paths of the parent's key that the collection's foreign key matches, such as <c>Id</c> or
/// <c>Blog.Id</c>, or of the key of the entity that stores a collection stored as JSON; the projection selects them too.
/// </param>
/// <param name="Owner">For a collection stored as JSON, the entity whose row stores it.</param>
/// <param name="Json">For a collection stored as JSON, the collection.</param>
internal sealed record ProjectedCollection(
    CollectionProjection Projection,
    BoundNavigation? Navigation,
    IReadOnlyList<string> KeyPaths,
    BoundEntity? Owner = null,
    BoundJson? Json = null)
{
    /// <summary>The name of the property of a collection stored as JSON's elements that holds a key part of the owner.</summary>
    public static string OwnerKeyName(BoundProperty key) => "<owner>" + key.Name;

    /// <summary>The name of the property of a collection stored as JSON's elements that holds the element's index.</summary>
    public const string IndexName = "<index>";

    /// <summary>The CLR types of the parent's key parts.</summary>
    public IEnumerable<Type> KeyTypes => Navigation?.SourceKey.Select(static k => k.ClrType) ?? Owner!.PrimaryKey!.Select(static k => k.ClrType);
}
