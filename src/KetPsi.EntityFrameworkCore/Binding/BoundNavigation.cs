namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>
/// A navigation of an entity, bound to the foreign key that relates it to its target. The target entity is bound on
/// demand with <see cref="ModelBinder.GetEntity"/>, so navigation cycles such as Blog to Post to Blog bind lazily.
/// </summary>
/// <param name="Name">The navigation name.</param>
/// <param name="ClrType">The navigation's CLR type, such as <c>Blog</c> or <c>List&lt;Post&gt;</c>.</param>
/// <param name="TargetClrType">The CLR type of the related entity.</param>
/// <param name="IsCollection">Whether the navigation holds many related entities.</param>
/// <param name="IsOnDependent">
/// Whether this entity holds the foreign key, as <c>Post.Blog</c> does. A collection navigation, such as
/// <c>Blog.Posts</c>, is always on the principal.
/// </param>
/// <param name="IsRequired">
/// For a reference, whether every entity has a related one, which joins the target with <c>INNER JOIN</c> instead of
/// <c>LEFT JOIN</c>, as EF Core does. Always <see langword="false"/> for a collection.
/// </param>
/// <param name="InverseName">The navigation on the target that points back, or <see langword="null"/>.</param>
/// <param name="SourceKey">The properties of this entity that join to <paramref name="TargetKey"/>, in matching order.</param>
/// <param name="TargetKey">
/// The names of the target's properties that join to <paramref name="SourceKey"/>; for a many-to-many navigation, the
/// paths of the join entity's properties that do, through the join at <c>$0</c>, such as <c>$0.PostId</c>.
/// </param>
/// <param name="Skip">For a many-to-many navigation, the join entity it goes through; <see langword="null"/> otherwise.</param>
/// <param name="IsOwned">
/// Whether it is an owned collection in a table of its own, which EF Core always loads with its owner, as if it were
/// included.
/// </param>
/// <param name="DeclaringClrType">
/// For a navigation of a type derived from the entity, such as <c>Cat.Toy</c> of a query of <c>Pet</c>, that type: only
/// its entities have the navigation. <see langword="null"/> for the entity's own and inherited navigations.
/// </param>
/// <param name="IsAutoIncluded">
/// Whether the model configures it with <c>AutoInclude()</c>, so every query includes it unless it calls
/// <c>IgnoreAutoIncludes()</c>, as EF Core does.
/// </param>
internal sealed record BoundNavigation(
    string Name,
    Type ClrType,
    Type TargetClrType,
    bool IsCollection,
    bool IsOnDependent,
    bool IsRequired,
    string? InverseName,
    IReadOnlyList<BoundProperty> SourceKey,
    IReadOnlyList<string> TargetKey,
    BoundSkipNavigation? Skip = null,
    Type? DeclaringClrType = null,
    bool IsOwned = false,
    bool IsAutoIncluded = false)
{
    /// <summary>
    /// The name the entity finds the navigation by, which paths through it use: its name, or for a derived type's
    /// navigation, the name with that type, such as <c>Cat:Toy</c>.
    /// </summary>
    public string PathName { get; } = DeclaringClrType is { } declaring ? BoundEntity.QualifiedName(declaring, Name) : Name;

    /// <summary>Whether <paramref name="entity"/> has the navigation: an entity of another type of the hierarchy has not.</summary>
    public bool IsDeclaredBy(object entity) => DeclaringClrType is null || DeclaringClrType.IsInstanceOfType(entity);

    /// <summary>The join path of a many-to-many navigation's join entity, in the statement that loads its targets.</summary>
    public const string JoinPath = "$0";
}
