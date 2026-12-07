namespace KetPsi.EntityFrameworkCore.Generator.Model;

/// <summary>What a generated reader needs to know about an entity type.</summary>
/// <param name="TypeName">The fully qualified entity type.</param>
/// <param name="ReaderName">The generated reader class name.</param>
/// <param name="Construction">How the reader creates the entity.</param>
/// <param name="Properties">The properties the reader sets, in declaration order.</param>
/// <param name="Diagnostics">Why the entity, or some of its properties, cannot be read.</param>
/// <param name="Navigations">
/// The properties that can be navigations: references to classes and collections of them. Which ones EF Core maps
/// is decided at runtime from the model, so accessors are generated for every candidate of an included entity.
/// </param>
/// <param name="Nested">
/// The properties that can be complex types or owned types stored in the entity's row: classes and structs that are
/// not scalars or collections. Which ones EF Core maps is decided at runtime from the model.
/// </param>
/// <param name="OwnedCollections">
/// How to read the element types of its collection navigations, which can be owned collections: EF Core loads those
/// with their owner, so they need readers without being entities of their own. Elements that are entities are skipped.
/// </param>
/// <param name="NestedCollections">The collection navigations whose elements can be stored as a JSON array.</param>
/// <param name="PrimitiveCollections">The collections of scalars, which EF Core stores as JSON arrays.</param>
/// <param name="IsValue">
/// Whether the type is a mutable struct, which the model can map as a complex type or store in one column through a
/// value converter: its reader reads it whole from that column when the runtime asks for it.
/// </param>
/// <param name="IsAbstract">
/// Whether the type is abstract: the base of a hierarchy whose derived entities are read instead, or an error when no
/// entity derives from it.
/// </param>
internal sealed record EntityShape(
    string TypeName,
    string ReaderName,
    Construction Construction,
    EquatableArray<PropertyShape> Properties,
    EquatableArray<DiagnosticInfo> Diagnostics,
    EquatableArray<NavigationShape> Navigations = default,
    bool IsAbstract = false,
    EquatableArray<NestedShape> Nested = default,
    EquatableArray<EntityShape> OwnedCollections = default,
    EquatableArray<NestedCollectionShape> NestedCollections = default,
    EquatableArray<PrimitiveCollectionShape> PrimitiveCollections = default,
    bool IsValue = false)
{
    /// <summary>Whether a reader can be generated: the entity can be constructed and every property read.</summary>
    public bool CanRead => Construction != Construction.None && Diagnostics.Count == 0;
}

/// <summary>
/// An entity type derived from other entity types, as a table-per-hierarchy mapping has: a query of any of its base
/// types can read rows of it, so it gets a reader and accessors whenever a base type does.
/// </summary>
/// <param name="BaseTypeNames">The fully qualified entity types it derives from, nearest first.</param>
/// <param name="Shape">How to read it.</param>
/// <param name="Inferred">
/// Whether no model call or <c>DbSet</c> the generator sees names it: a class derived from an entity, which a model in
/// another project can map. It gets a reader when it can have one, and reports nothing, since it may not be mapped.
/// </param>
internal sealed record DerivedEntity(EquatableArray<string> BaseTypeNames, EntityShape Shape, bool Inferred = false);

/// <summary>The entity types, and those of them that derive from other entity types.</summary>
/// <param name="Names">Every entity type, the inferred derived ones included, sorted.</param>
/// <param name="Derived">The entity types that derive from other entity types.</param>
internal sealed record EntityModel(EquatableArray<string> Names, EquatableArray<DerivedEntity> Derived);

internal enum Construction
{
    /// <summary>No parameterless constructor, or the type is abstract.</summary>
    None,

    /// <summary><c>new T()</c>.</summary>
    New,

    /// <summary>A parameterless constructor the generated code cannot call directly, called through <c>UnsafeAccessor</c>.</summary>
    Accessor,
}

/// <summary>One entity property the reader sets.</summary>
/// <param name="Name">The property name, which is also the EF Core property name.</param>
/// <param name="TypeName">The fully qualified property type.</param>
/// <param name="DeclaringTypeName">The fully qualified type that declares the setter, used by accessor signatures.</param>
/// <param name="Read">The data reader call that reads the value, such as <c>GetInt32</c>.</param>
/// <param name="ValueTypeName">For enums and <c>GetFieldValue</c>, the type read before converting to the property type.</param>
/// <param name="CanBeNull">Whether the reader must check for DBNull first.</param>
/// <param name="Setter">How the reader assigns the property.</param>
internal sealed record PropertyShape(
    string Name,
    string TypeName,
    string DeclaringTypeName,
    ReadMethod Read,
    string? ValueTypeName,
    bool CanBeNull,
    Setter Setter);

/// <summary>
/// A property that can be a complex type or an owned type stored in its owner's row, and how a reader builds it: from
/// the owner's columns named with its path, such as <c>Home.City</c>.
/// </summary>
/// <param name="Name">The property name.</param>
/// <param name="TypeName">The fully qualified type, without nullable annotation.</param>
/// <param name="DeclaringTypeName">The fully qualified type that declares the setter, used by accessor signatures.</param>
/// <param name="IsValueType">Whether the type is a struct, which is built in a local and assigned whole.</param>
/// <param name="Setter">How the reader assigns the property.</param>
/// <param name="Properties">Its scalar properties the reader sets.</param>
/// <param name="Nested">The complex or owned objects nested in it.</param>
/// <param name="Collections">The collections of objects in it, which a JSON document stores as arrays.</param>
internal sealed record NestedShape(
    string Name,
    string TypeName,
    string DeclaringTypeName,
    bool IsValueType,
    Setter Setter,
    EquatableArray<PropertyShape> Properties,
    EquatableArray<NestedShape> Nested,
    EquatableArray<NestedCollectionShape> Collections = default);

/// <summary>A collection of scalars, such as <c>List&lt;string&gt;</c>, which EF Core stores as a JSON array.</summary>
/// <param name="Name">The property name, which is also its column's.</param>
/// <param name="TypeName">The fully qualified collection type.</param>
/// <param name="DeclaringTypeName">The fully qualified type that declares the setter, used by accessor signatures.</param>
/// <param name="Element">How to read an element, as the property <c>value</c>.</param>
/// <param name="CreateTypeName">The collection type to construct and fill, or <see langword="null"/> for an array.</param>
/// <param name="Setter">How the reader assigns the collection.</param>
internal sealed record PrimitiveCollectionShape(
    string Name, string TypeName, string DeclaringTypeName, PropertyShape Element, string? CreateTypeName, Setter Setter);

/// <summary>A collection of objects that can be stored as a JSON array: an owned or complex collection.</summary>
/// <param name="Name">The property name.</param>
/// <param name="DeclaringTypeName">The fully qualified type that declares the setter, used by accessor signatures.</param>
/// <param name="TypeName">The fully qualified collection type.</param>
/// <param name="CreateTypeName">The collection type to construct, or <see langword="null"/> when none can be.</param>
/// <param name="Setter">How the reader assigns the collection; <see cref="Setter.None"/> adds to the existing one.</param>
/// <param name="Element">How to read an element.</param>
internal sealed record NestedCollectionShape(
    string Name, string DeclaringTypeName, string TypeName, string? CreateTypeName, Setter Setter, NestedShape Element);

/// <summary>A property that can be a navigation, and how a generated accessor reads and sets it.</summary>
/// <param name="Name">The property name.</param>
/// <param name="TypeName">The fully qualified property type, such as <c>List&lt;Post&gt;</c>.</param>
/// <param name="DeclaringTypeName">The fully qualified type that declares the property's accessors.</param>
/// <param name="ElementTypeName">For a collection, the fully qualified element type; <see langword="null"/> for a reference.</param>
/// <param name="CreateTypeName">
/// For a collection, the fully qualified type to create when the property is <see langword="null"/>, chosen as EF Core
/// does; <see langword="null"/> when no collection can be created.
/// </param>
/// <param name="Getter">How the accessor reads the property.</param>
/// <param name="Setter">How the accessor assigns the property, or <see langword="null"/> when it cannot.</param>
internal sealed record NavigationShape(
    string Name,
    string TypeName,
    string DeclaringTypeName,
    string? ElementTypeName,
    string? CreateTypeName,
    Setter Getter,
    Setter? Setter)
{
    public bool IsCollection => ElementTypeName is not null;
}

internal enum ReadMethod
{
    GetBoolean,
    GetByte,
    GetInt16,
    GetInt32,
    GetInt64,
    GetFloat,
    GetDouble,
    GetDecimal,
    GetString,
    GetGuid,
    GetDateTime,

    /// <summary><c>GetFieldValue&lt;T&gt;</c> with <see cref="PropertyShape.ValueTypeName"/>.</summary>
    GetFieldValue,
}

internal enum Setter
{
    /// <summary><c>entity.P = value</c>.</summary>
    Direct,

    /// <summary>An <c>init</c> accessor, assigned in the object initializer.</summary>
    Init,

    /// <summary>A setter the generated code cannot call directly, called through <c>UnsafeAccessor</c>.</summary>
    Accessor,

    /// <summary>No setter: a collection is read through its getter and added to.</summary>
    None,
}
