namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>
/// A many-to-many navigation, such as <c>Post.Tags</c>, through the join entity whose rows pair the entity with its
/// targets. Loading it joins the join entity to the target, as EF Core does, and tracking queries track its rows too.
/// </summary>
/// <param name="Name">The navigation name.</param>
/// <param name="TargetClrType">The CLR type of the related entity.</param>
/// <param name="JoinClrType">
/// The CLR type of the join entity, or <see langword="null"/> when it is a shared-type entity, such as the
/// <c>Dictionary&lt;string, object&gt;</c> EF Core creates when the model maps none.
/// </param>
/// <param name="SourceKey">The properties of this entity the join entity's foreign key to it references.</param>
/// <param name="JoinSourceKey">The names of the join entity's properties that match <paramref name="SourceKey"/>.</param>
/// <param name="JoinTargetKey">The names of the join entity's properties that match <paramref name="TargetKey"/>.</param>
/// <param name="TargetKey">The names of the target's properties the join entity's foreign key to it references.</param>
/// <param name="Join">The join entity, bound: a class of its own, or a shared-type property bag.</param>
/// <param name="JoinEntityName">The join entity type's name in the model, which a shared-type one is tracked by.</param>
/// <param name="InverseName">The many-to-many navigation on the target that points back, or <see langword="null"/>.</param>
/// <param name="DeclaringClrType">
/// For a navigation of a type derived from the entity, such as <c>Car.Drivers</c> of a query of <c>Vehicle</c>, that
/// type. <see langword="null"/> for the entity's own and inherited navigations.
/// </param>
/// <param name="IsAutoIncluded">Whether the model configures it with <c>AutoInclude()</c>.</param>
internal sealed record BoundSkipNavigation(
    string Name,
    Type TargetClrType,
    Type? JoinClrType,
    IReadOnlyList<BoundProperty> SourceKey,
    IReadOnlyList<string> JoinSourceKey,
    IReadOnlyList<string> JoinTargetKey,
    IReadOnlyList<string> TargetKey,
    BoundEntity Join,
    string JoinEntityName,
    string? InverseName,
    Type? DeclaringClrType = null,
    bool IsAutoIncluded = false)
{
    /// <summary>The name the entity finds the navigation by: its name, or for a derived type's, the name with that type, such as <c>Car:Drivers</c>.</summary>
    public string PathName { get; } = DeclaringClrType is { } declaring ? BoundEntity.QualifiedName(declaring, Name) : Name;
}
