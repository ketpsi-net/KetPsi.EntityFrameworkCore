using System.Text;
using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Describes how to materialize an entity from its CLR shape. Which properties EF Core actually maps is decided
/// at runtime from the model; the reader skips the ones the model does not map.
/// </summary>
internal static class EntityShapeBuilder
{
    private const string NotMappedAttribute = "System.ComponentModel.DataAnnotations.Schema.NotMappedAttribute";
    private const string ReaderSuffix = "_Reader";

    public static EntityShape Build(INamedTypeSymbol entity, Compilation compilation, LocationInfo fallbackLocation)
        => Build(entity, compilation, fallbackLocation, withOwnedCollections: true);

    private static EntityShape Build(INamedTypeSymbol entity, Compilation compilation, LocationInfo fallbackLocation, bool withOwnedCollections)
    {
        var typeName = EntityDiscovery.TypeName(entity);
        var diagnostics = new List<DiagnosticInfo>();

        var construction = GetConstruction(entity, compilation);
        if (construction == Construction.None)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.EntityNotConstructible, LocationOf(entity, fallbackLocation), entity.ToDisplayString()));
        }

        var properties = new List<PropertyShape>();
        var navigations = new List<NavigationShape>();
        var nested = new List<NestedShape>();
        var ownedCollections = new List<EntityShape>();
        var nestedCollections = new List<NestedCollectionShape>();
        var primitives = new List<PrimitiveCollectionShape>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var type = entity; type is not null && type.SpecialType != SpecialType.System_Object; type = type.BaseType)
        {
            foreach (var member in type.GetMembers())
            {
                // A derived declaration hides a base one with the same name.
                if (member is not IPropertySymbol property || !seen.Add(property.Name))
                {
                    continue;
                }

                if (ConvertedTypes.ContainsProperty(entity, property.Name))
                {
                    // A collection a converter stores in one column, read through it like any converted class.
                    if (!property.IsStatic && !property.IsIndexer && property.SetMethod is { } converted)
                    {
                        properties.Add(new PropertyShape(
                            property.Name,
                            EntityDiscovery.TypeName(property.Type),
                            EntityDiscovery.TypeName(converted.ContainingType),
                            ReadMethod.GetFieldValue,
                            ConvertedTypes.Key(property.Type),
                            CanBeNull: true,
                            GetSetter(converted, compilation)));
                    }
                }
                else if (BuildPrimitiveCollection(property, compilation) is { } primitive)
                {
                    primitives.Add(primitive);
                }
                else if (BuildProperty(entity, property, compilation, construction, fallbackLocation, diagnostics) is { } shape)
                {
                    properties.Add(shape);
                }
                else if (BuildNavigation(property, compilation) is { } navigation)
                {
                    navigations.Add(navigation);

                    // A collection of a class that is no entity is an owned collection, read with its owner.
                    if (withOwnedCollections && IsCollectionNavigation(property.Type) && NavigationTarget(property.Type) is { } element
                        && !SymbolEqualityComparer.Default.Equals(element, entity))
                    {
                        ownedCollections.Add(Build(element, compilation, fallbackLocation, withOwnedCollections: false));
                        if (BuildNestedCollection(property, compilation, [entity], depth: 0) is { } nestedCollection)
                        {
                            nestedCollections.Add(nestedCollection);
                        }
                    }
                }

                // A class can be a navigation or a complex or owned type, and a struct a converted scalar or a complex
                // type: the model decides at runtime, and the reader handles each.
                if (BuildNested(property, compilation, [entity], depth: 0) is { } nestedShape)
                {
                    nested.Add(nestedShape);
                }
            }
        }

        return new EntityShape(
            typeName,
            ReaderName(typeName),
            construction,
            properties.ToEquatableArray(),
            diagnostics.ToEquatableArray(),
            navigations.ToEquatableArray(),
            entity.IsAbstract,
            nested.ToEquatableArray(),
            ownedCollections.ToEquatableArray(),
            nestedCollections.ToEquatableArray(),
            primitives.ToEquatableArray(),
            IsComplexStructCandidate(entity));
    }

    /// <summary>A primitive collection property the reader parses from its JSON column; <see langword="null"/> for anything else.</summary>
    private static PrimitiveCollectionShape? BuildPrimitiveCollection(IPropertySymbol property, Compilation compilation)
    {
        if (property.IsStatic || property.IsIndexer || property.SetMethod is not { IsInitOnly: false } setMethod
            || property.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() == NotMappedAttribute)
            || PrimitiveElement(property.Type) is not { } element
            || Classify(element) is not { Read: { } read } classified)
        {
            return null;
        }

        var setter = GetSetter(setMethod, compilation);
        if (setter is not (Setter.Direct or Setter.Accessor))
        {
            return null;
        }

        // An array is made from the list; another collection type is constructed and filled.
        var type = property.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        var create = type is IArrayTypeSymbol
            ? null
            : type is INamedTypeSymbol named && named.TypeKind == TypeKind.Class && !named.IsAbstract
                ? EntityDiscovery.TypeName(named)
                : compilation.GetTypeByMetadataName("System.Collections.Generic.List`1")!.Construct(element) is var list
                    && compilation.ClassifyCommonConversion(list, type).IsImplicit
                    ? EntityDiscovery.TypeName(list)
                    : null;
        if (type is not IArrayTypeSymbol && create is null)
        {
            return null;
        }

        return new PrimitiveCollectionShape(
            property.Name,
            EntityDiscovery.TypeName(property.Type),
            EntityDiscovery.TypeName(setMethod.ContainingType),
            new PropertyShape("value", EntityDiscovery.TypeName(element), "", read, classified.ValueType, classified.CanBeNull, Setter.Direct),
            create,
            setter);
    }

    /// <summary>
    /// A collection of objects that can be stored as a JSON array, and how to read its elements; <see langword="null"/>
    /// when its element can't be built.
    /// </summary>
    private static NestedCollectionShape? BuildNestedCollection(IPropertySymbol property, Compilation compilation, HashSet<ITypeSymbol> visited, int depth)
    {
        if (depth >= MaxNestedDepth || property.IsStatic || property.IsIndexer || property.GetMethod is null
            || property.Type is not INamedTypeSymbol type || CollectionElement(type) is not { } element || visited.Contains(element)
            || BuildObject(element, element.Name, compilation, visited, depth + 1) is not { } shape)
        {
            return null;
        }

        var setter = property.SetMethod is { IsInitOnly: false } setMethod ? GetSetter(setMethod, compilation) : Setter.None;
        return new NestedCollectionShape(
            property.Name,
            EntityDiscovery.TypeName((property.SetMethod ?? property.GetMethod).ContainingType),
            EntityDiscovery.TypeName(type),
            CollectionToCreate(type, element, compilation),
            setter is Setter.Direct or Setter.Accessor ? setter : Setter.None,
            shape);
    }

    // Nesting deeper than this is not followed; it is also where a cycle of references ends.
    private const int MaxNestedDepth = 3;

    /// <summary>
    /// The shape of a property that can be a complex or owned type: a settable class with a parameterless constructor,
    /// or a struct, with scalar properties or nested objects of its own; <see langword="null"/> otherwise.
    /// </summary>
    /// <summary>The shape of a property that can be a complex type, with its members; <see langword="null"/> otherwise.</summary>
    internal static NestedShape? ComplexShape(IPropertySymbol property, Compilation compilation)
        => BuildNested(property, compilation, [property.ContainingType], depth: 0);

    private static NestedShape? BuildNested(IPropertySymbol property, Compilation compilation, HashSet<ITypeSymbol> visited, int depth)
    {
        if (depth >= MaxNestedDepth || property.IsStatic || property.IsIndexer
            || property.SetMethod is not { IsInitOnly: false } setMethod
            || property.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() == NotMappedAttribute)
            || property.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated) is not INamedTypeSymbol type
            || type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            || visited.Contains(type))
        {
            return null;
        }

        var isClass = type.TypeKind == TypeKind.Class && !type.IsAbstract && type.SpecialType != SpecialType.System_String
            && CollectionElement(type) is null && !Classify(type).IsScalar
            && type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && compilation.IsSymbolAccessibleWithin(c, compilation.Assembly));
        var isStruct = type.TypeKind == TypeKind.Struct && ClassifyNative(type).Read is null && !type.IsRefLikeType
            && type.OriginalDefinition.SpecialType == SpecialType.None;
        if (!isClass && !isStruct)
        {
            return null;
        }

        var setter = GetSetter(setMethod, compilation);
        if (setter is not (Setter.Direct or Setter.Accessor) || isStruct && setter != Setter.Direct)
        {
            return null;
        }

        return BuildObject(type, property.Name, compilation, visited, depth) is { } shape
            ? shape with { DeclaringTypeName = EntityDiscovery.TypeName(setMethod.ContainingType), Setter = setter }
            : null;
    }

    /// <summary>How to build an object of <paramref name="type"/> from its scalar properties, nested objects and collections.</summary>
    private static NestedShape? BuildObject(INamedTypeSymbol type, string name, Compilation compilation, HashSet<ITypeSymbol> visited, int depth)
    {
        var isStruct = type.TypeKind == TypeKind.Struct;
        if (!isStruct && (type.IsAbstract || !type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && compilation.IsSymbolAccessibleWithin(c, compilation.Assembly))))
        {
            return null;
        }

        var inner = new HashSet<ITypeSymbol>(visited, SymbolEqualityComparer.Default) { type };
        var collections = new List<NestedCollectionShape>();
        var properties = new List<PropertyShape>();
        var children = new List<NestedShape>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var current = type; current is not null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType); current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is not IPropertySymbol nestedProperty || !seen.Add(nestedProperty.Name)
                    || nestedProperty.IsStatic || nestedProperty.IsIndexer
                    || nestedProperty.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() == NotMappedAttribute))
                {
                    continue;
                }

                // A collection can be read through its getter; anything else needs a setter.
                if (nestedProperty.SetMethod is not { IsInitOnly: false } nestedSetter)
                {
                    if (!isStruct && IsCollectionNavigation(nestedProperty.Type) && BuildNestedCollection(nestedProperty, compilation, inner, depth + 1) is { } readOnly)
                    {
                        collections.Add(readOnly);
                    }

                    continue;
                }

                if (Classify(nestedProperty.Type) is { IsScalar: true, Read: { } read } classified)
                {
                    // A struct's members are set on a local copy, so only direct setters.
                    var nestedSetterKind = GetSetter(nestedSetter, compilation);
                    if (nestedSetterKind == Setter.Direct || nestedSetterKind == Setter.Accessor && !isStruct)
                    {
                        properties.Add(new PropertyShape(
                            nestedProperty.Name,
                            EntityDiscovery.TypeName(nestedProperty.Type),
                            EntityDiscovery.TypeName(nestedSetter.ContainingType),
                            read,
                            classified.ValueType,
                            classified.CanBeNull,
                            nestedSetterKind));
                    }
                }

                if (BuildNested(nestedProperty, compilation, inner, depth + 1) is { } child)
                {
                    children.Add(child);
                }
                else if (!isStruct && IsCollectionNavigation(nestedProperty.Type) && BuildNestedCollection(nestedProperty, compilation, inner, depth + 1) is { } collection)
                {
                    collections.Add(collection);
                }
            }
        }

        return properties.Count == 0 && children.Count == 0 && collections.Count == 0
            ? null
            : new NestedShape(
                name,
                EntityDiscovery.TypeName(type),
                EntityDiscovery.TypeName(type),
                isStruct,
                Setter.Direct,
                properties.ToEquatableArray(),
                children.ToEquatableArray(),
                collections.ToEquatableArray());
    }

    /// <summary>
    /// The type an <c>Include</c> lambda's property leads to: a collection's element type, or the property type for a
    /// reference; <see langword="null"/> when the property cannot be a navigation.
    /// </summary>
    internal static INamedTypeSymbol? NavigationTarget(ITypeSymbol type)
    {
        if (Classify(type).IsScalar || type is not INamedTypeSymbol named)
        {
            return null;
        }

        if (CollectionElement(named) is { } element)
        {
            return element;
        }

        return named.TypeKind == TypeKind.Class ? named : null;
    }

    /// <summary>
    /// The element type of a primitive collection, such as <c>string</c> for <c>List&lt;string&gt;</c> or <c>int</c> for
    /// <c>int[]</c>: a collection of scalars, which EF Core stores as a JSON array; <see langword="null"/> otherwise.
    /// </summary>
    internal static ITypeSymbol? PrimitiveElement(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_String || Classify(type).IsScalar || type is not INamedTypeSymbol and not IArrayTypeSymbol)
        {
            return null;
        }

        var element = type is IArrayTypeSymbol array
            ? array.ElementType
            : (type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
                ? (INamedTypeSymbol)type
                : type.AllInterfaces.FirstOrDefault(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T))?.TypeArguments[0];
        return element is not null && Classify(element) is { IsScalar: true, Read: not null } && ClassifyNative(element).Read is not null ? element : null;
    }

    /// <summary>Whether a property of this type is a collection navigation.</summary>
    internal static bool IsCollectionNavigation(ITypeSymbol type)
        => !Classify(type).IsScalar && type is INamedTypeSymbol named && CollectionElement(named) is not null;

    private static NavigationShape? BuildNavigation(IPropertySymbol property, Compilation compilation)
    {
        if (property.IsStatic || property.IsIndexer || property.GetMethod is null
            || property.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() == NotMappedAttribute)
            || NavigationTarget(property.Type) is null)
        {
            return null;
        }

        var type = (INamedTypeSymbol)property.Type;
        var element = CollectionElement(type);
        Setter? setter = property.SetMethod is not { IsInitOnly: false } setMethod ? null : GetSetter(setMethod, compilation);
        return new NavigationShape(
            property.Name,
            EntityDiscovery.TypeName(type),
            EntityDiscovery.TypeName(property.ContainingType),
            element is null ? null : EntityDiscovery.TypeName(element),
            element is null ? null : CollectionToCreate(type, element, compilation),
            compilation.IsSymbolAccessibleWithin(property.GetMethod, compilation.Assembly) ? Setter.Direct : Setter.Accessor,
            setter);
    }

    // The element type of a collection of entities: IEnumerable<T> where T is a class.
    private static INamedTypeSymbol? CollectionElement(INamedTypeSymbol type)
    {
        var enumerable = type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
            ? type
            : type.AllInterfaces.FirstOrDefault(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);
        return enumerable?.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Class } element && !Classify(element).IsScalar
            ? element
            : null;
    }

    // As EF Core does: a concrete collection type is constructed; an interface or abstract type gets a HashSet<T> when it
    // can hold one, otherwise a List<T>.
    private static string? CollectionToCreate(INamedTypeSymbol type, INamedTypeSymbol element, Compilation compilation)
    {
        if (type.TypeKind == TypeKind.Class && !type.IsAbstract)
        {
            var constructor = type.InstanceConstructors.FirstOrDefault(static c => c.Parameters.Length == 0);
            return constructor is not null && compilation.IsSymbolAccessibleWithin(constructor, compilation.Assembly)
                ? EntityDiscovery.TypeName(type)
                : null;
        }

        foreach (var candidate in new[] { "System.Collections.Generic.HashSet`1", "System.Collections.Generic.List`1" })
        {
            if (compilation.GetTypeByMetadataName(candidate)?.Construct(element) is { } constructed
                && compilation.ClassifyCommonConversion(constructed, type).IsImplicit)
            {
                return EntityDiscovery.TypeName(constructed);
            }
        }

        return null;
    }

    internal static string ReaderName(string typeName)
    {
        var name = new StringBuilder();
        foreach (var character in typeName.Replace("global::", ""))
        {
            name.Append(char.IsLetterOrDigit(character) ? character : '_');
        }

        return name.Append(ReaderSuffix).ToString();
    }

    private static Construction GetConstruction(INamedTypeSymbol entity, Compilation compilation)
    {
        // A complex struct read whole is built in a local, so its properties are set directly.
        if (IsComplexStructCandidate(entity))
        {
            return entity.GetMembers().OfType<IPropertySymbol>().All(p => p.IsStatic || p.SetMethod is null
                || p.SetMethod is { IsInitOnly: false } set && GetSetter(set, compilation) == Setter.Direct)
                ? Construction.New
                : Construction.None;
        }

        if (entity.IsAbstract || entity.IsStatic || entity.TypeKind != TypeKind.Class)
        {
            return Construction.None;
        }

        var constructor = entity.InstanceConstructors.FirstOrDefault(static c => c.Parameters.Length == 0);
        if (constructor is null)
        {
            return Construction.None;
        }

        return compilation.IsSymbolAccessibleWithin(constructor, compilation.Assembly) ? Construction.New : Construction.Accessor;
    }

    private static PropertyShape? BuildProperty(
        INamedTypeSymbol entity,
        IPropertySymbol property,
        Compilation compilation,
        Construction construction,
        LocationInfo fallbackLocation,
        List<DiagnosticInfo> diagnostics)
    {
        // EF Core maps settable instance properties by convention; [NotMapped] opts out.
        if (property.IsStatic || property.IsIndexer || property.SetMethod is null
            || property.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() == NotMappedAttribute))
        {
            return null;
        }

        var (read, valueType, canBeNull, isScalar) = Classify(property.Type);
        if (!isScalar)
        {
            // Navigations, collections and complex types are not columns of the entity's table.
            return null;
        }

        if (read is null)
        {
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.PropertyTypeNotSupported,
                LocationOf(property, fallbackLocation),
                entity.ToDisplayString(),
                property.Name,
                property.Type.ToDisplayString()));
            return null;
        }

        var setter = GetSetter(property.SetMethod, compilation);
        if (setter == Setter.Init && construction == Construction.Accessor)
        {
            // Init accessors can only be called from an object initializer, which needs an accessible constructor.
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.EntityNotConstructible, LocationOf(entity, fallbackLocation), entity.ToDisplayString()));
            return null;
        }

        return new PropertyShape(
            property.Name,
            EntityDiscovery.TypeName(property.Type),
            EntityDiscovery.TypeName(property.SetMethod.ContainingType),
            read.Value,
            valueType,
            canBeNull,
            setter);
    }

    /// <summary>The shape of a column of a scalar type that no property declares, such as a scalar result's; null when it can't be read.</summary>
    internal static PropertyShape? ScalarShape(ITypeSymbol type, string name)
        => Classify(type) is { IsScalar: true, Read: { } read } classified
            ? new PropertyShape(name, EntityDiscovery.TypeName(type), "", read, classified.ValueType, classified.CanBeNull, Setter.Direct)
            : null;

    /// <summary>Whether a property of this type is a column the reader can read: a scalar, not a navigation.</summary>
    internal static bool IsReadableScalar(ITypeSymbol type) => Classify(type) is { IsScalar: true, Read: not null };

    /// <summary>
    /// Whether the property is a column the reader can read: one of a scalar type, or a collection a converter of the
    /// property stores in one column.
    /// </summary>
    internal static bool IsReadableColumn(IPropertySymbol property) => IsReadableScalar(property.Type) || ConvertedTypes.ContainsProperty(property);

    /// <summary>
    /// Whether the type is a struct only a value converter can store, such as a strongly typed key: it is read with
    /// <c>GetFieldValue&lt;T&gt;</c>, and the runtime converts the column's value through the property's converter.
    /// </summary>
    internal static bool NeedsConverter(ITypeSymbol type) => ClassifyNative(type).Read is null && Classify(type).Read is not null;

    /// <summary>
    /// Whether a member of the type can be read through it as a column of its owner: a mutable struct with a settable
    /// property, which can be a complex type, such as <c>x.Balance.Amount</c>. A read-only struct, such as a strongly
    /// typed key, is a converted scalar whose members EF Core can't read either.
    /// </summary>
    internal static bool IsComplexStructCandidate(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsReadOnly: false } named && NeedsConverter(type)
            && named.GetMembers().OfType<IPropertySymbol>().Any(static p => !p.IsStatic && p.SetMethod is { IsInitOnly: false });

    private static Setter GetSetter(IMethodSymbol setMethod, Compilation compilation)
    {
        if (!compilation.IsSymbolAccessibleWithin(setMethod, compilation.Assembly))
        {
            return Setter.Accessor;
        }

        return setMethod.IsInitOnly ? Setter.Init : Setter.Direct;
    }

    /// <summary>How to read a property type: the reader call, the value type it reads, and whether DBNull is possible.</summary>
    /// <returns><c>isScalar</c> is false for types that are not columns; <c>read</c> is null for scalar types that cannot be read yet.</returns>
    private static (ReadMethod? Read, string? ValueType, bool CanBeNull, bool IsScalar) Classify(ITypeSymbol type)
    {
        var native = ClassifyNative(type);
        if (native.Read is null && !native.IsScalar && type.IsReferenceType && ConvertedTypes.Contains(type))
        {
            // A class a value converter stores, such as a value object or a Uri, is a column read through it.
            return (ReadMethod.GetFieldValue, ConvertedTypes.Key(type), true, true);
        }

        if (native.Read is not null || !native.IsScalar)
        {
            return native;
        }

        // A struct of the application's, such as a strongly typed key, is stored through a value converter: EF Core
        // cannot map it otherwise. Primitives and enums the provider can't read stay unsupported.
        var underlying = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;
        return underlying is INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None }
            ? (ReadMethod.GetFieldValue, EntityDiscovery.TypeName(underlying), native.CanBeNull, true)
            : native;
    }

    // The types a provider reads as they are.
    private static (ReadMethod? Read, string? ValueType, bool CanBeNull, bool IsScalar) ClassifyNative(ITypeSymbol type)
    {
        var canBeNull = !type.IsValueType;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
            canBeNull = true;
        }

        if (type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte })
        {
            return (ReadMethod.GetFieldValue, "byte[]", canBeNull, true);
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType)
        {
            return (IntegerRead(enumType.EnumUnderlyingType!), EntityDiscovery.TypeName(enumType.EnumUnderlyingType!), canBeNull, true);
        }

        var simple = type.SpecialType switch
        {
            SpecialType.System_Boolean => ReadMethod.GetBoolean,
            SpecialType.System_Byte => ReadMethod.GetByte,
            SpecialType.System_Int16 => ReadMethod.GetInt16,
            SpecialType.System_Int32 => ReadMethod.GetInt32,
            SpecialType.System_Int64 => ReadMethod.GetInt64,
            SpecialType.System_Single => ReadMethod.GetFloat,
            SpecialType.System_Double => ReadMethod.GetDouble,
            SpecialType.System_Decimal => ReadMethod.GetDecimal,
            SpecialType.System_String => ReadMethod.GetString,
            SpecialType.System_DateTime => ReadMethod.GetDateTime,
            _ => (ReadMethod?)null,
        };
        if (simple is not null)
        {
            return (simple, null, canBeNull, true);
        }

        switch (type.ToDisplayString())
        {
            case "System.Guid":
                return (ReadMethod.GetGuid, null, canBeNull, true);
            case "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan":
                return (ReadMethod.GetFieldValue, EntityDiscovery.TypeName(type), canBeNull, true);
        }

        // Other value types are scalar columns a provider cannot read as they are; reference types are navigations.
        return (null, null, canBeNull, type.IsValueType);
    }

    private static ReadMethod? IntegerRead(ITypeSymbol underlying) => underlying.SpecialType switch
    {
        SpecialType.System_Byte => ReadMethod.GetByte,
        SpecialType.System_Int16 => ReadMethod.GetInt16,
        SpecialType.System_Int32 => ReadMethod.GetInt32,
        SpecialType.System_Int64 => ReadMethod.GetInt64,
        _ => null,
    };

    private static LocationInfo LocationOf(ISymbol symbol, LocationInfo fallback)
        => symbol.Locations.FirstOrDefault(static l => l.IsInSource) is { } location ? LocationInfo.From(location) : fallback;
}
