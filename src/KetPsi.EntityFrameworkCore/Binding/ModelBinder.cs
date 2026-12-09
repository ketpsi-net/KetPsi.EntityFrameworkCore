using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using KetPsi.EntityFrameworkCore.Filters;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>
/// Binds entity types to tables and columns from EF Core's model, so the fluent configuration stays the
/// single source of truth. Results are cached per model instance.
/// </summary>
internal static class ModelBinder
{
    private static readonly ConditionalWeakTable<IModel, ConcurrentDictionary<Type, BoundEntity>> Cache = new();

    /// <exception cref="InvalidOperationException">The type is not an entity in the model, or a property has no column.</exception>
    /// <exception cref="NotSupportedException">The entity uses a mapping KetPsi.EntityFrameworkCore does not support yet.</exception>
    public static BoundEntity GetEntity(IModel model, Type clrType)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(clrType);

        var entities = Cache.GetValue(model, static _ => new ConcurrentDictionary<Type, BoundEntity>());
        return entities.GetOrAdd(clrType, static (type, m) => Bind(m, type), model);
    }

    private static BoundEntity Bind(IModel model, Type clrType)
    {
        // FindEntityType(Type) carries trimming annotations that a runtime Type cannot satisfy.
        // An owned type in a table of its own is named after its owner's navigation; it is found by its CLR type when
        // only one owner has it in a table of its own. Owned types in their owners' rows are read with them.
        var entityType = model.GetEntityTypes().FirstOrDefault(e => e.ClrType == clrType && !e.HasSharedClrType)
            ?? (model.GetEntityTypes().Where(e => e.ClrType == clrType && e.IsOwned() && IsOwnedInOwnTable(e.FindOwnership()!.PrincipalToDependent!)).ToList() switch
            {
                [var owned] => owned,
                [] => null,
                var several => throw new NotSupportedException(Format(ExceptionMessages.OwnedTypeInSeveralTables, clrType, string.Join(", ", several.Select(static e => e.Name)))),
            })
            ?? throw new InvalidOperationException(Format(ExceptionMessages.EntityNotInModel, clrType));
        return Bind(entityType);
    }

    /// <summary>Binds an entity type of the model, a shared-type one too, such as a many-to-many join's property bag.</summary>
    private static BoundEntity Bind(IEntityType entityType)
    {
        var clrType = entityType.ClrType;

        // Table-per-hierarchy maps a hierarchy to one table; table-per-type and table-per-concrete-type to a table per
        // type, which a query reads through a derived table with the columns one table would have.
        var isHierarchy = entityType.BaseType is not null || entityType.GetDerivedTypes().Any();
        var strategy = (entityType.GetRootType().GetMappingStrategy() ?? RelationalAnnotationNames.TphMappingStrategy) switch
        {
            _ when !isHierarchy => HierarchyStrategy.Tph,
            RelationalAnnotationNames.TptMappingStrategy => HierarchyStrategy.Tpt,
            RelationalAnnotationNames.TpcMappingStrategy => HierarchyStrategy.Tpc,
            _ => HierarchyStrategy.Tph,
        };

        // An owned type is read through its owner, as EF Core queries it: an owned type in a table of its own is loaded
        // with it, an owned type in the owner's row is part of the owner's.
        if (entityType.IsOwned() && !IsOwnedInOwnTable(entityType.FindOwnership()!.PrincipalToDependent!))
        {
            throw new NotSupportedException(Format(ExceptionMessages.OwnedEntityNotSupported, clrType));
        }

        // An abstract type of a table-per-concrete-type mapping has no table: its rows are in its derived types' tables.
        // An entity mapped to SQL, a table-valued function or a view is read from it, as EF Core queries it.
        var byTable = strategy != HierarchyStrategy.Tph;
        var (table, schema, storeObject, source, isView) = QuerySource(entityType, byTable);
        var functionWithParameters = entityType.GetFunctionName() is { } mappedFunction
            && entityType.Model.FindDbFunction(mappedFunction) is { Parameters.Count: > 0 } ? mappedFunction : null;

        // The entity's properties, inherited ones included, then those of the types derived from it, whose columns its
        // rows can have; a property of two sibling types can have a column of its own each, such as Dog_Color. With a
        // table per type, each property's column is in a table of its own type, and is named in the derived table that
        // joins them with a name of its own, such as Color and Color0.
        var bound = new Dictionary<IProperty, BoundProperty>(ReferenceEqualityComparer.Instance);
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in entityType.GetProperties().Concat(entityType.GetDerivedTypes().SelectMany(static t => t.GetDeclaredProperties())))
        {
            if (!byTable)
            {
                bound.Add(property, BindProperty(property, storeObject, clrType, table));
                continue;
            }

            var owner = TableOf(entityType, property, strategy);
            var column = BindProperty(property, StoreObjectIdentifier.Table(owner.GetTableName()!, owner.GetSchema()), clrType, owner.GetTableName()!);
            bound.Add(property, column with
            {
                ColumnName = Alias(aliases, column.ColumnName),
                IsNullable = column.IsNullable || !entityType.GetProperties().Contains(property),
            });
        }

        // Complex types and owned types in the entity's table are columns of its row, named with their path; so are
        // those of the types derived from it, which only their rows have. With a table per type or per concrete type,
        // they are columns of the table of the type that declares them, or of each concrete type's table.
        var nested = new List<BoundNested>();
        var nestedTypes = new Dictionary<BoundNested, Type>(ReferenceEqualityComparer.Instance);
        var nestedOwners = new Dictionary<BoundNested, IEntityType>(ReferenceEqualityComparer.Instance);
        foreach (var type in new[] { entityType }.Concat(entityType.GetDerivedTypes()))
        {
            var complexes = type == entityType ? type.GetComplexProperties() : type.GetDeclaredComplexProperties();
            foreach (var complex in complexes.Where(static c => !c.IsCollection && !IsMappedToJson(c.ComplexType)))
            {
                var owner = (IEntityType)complex.DeclaringType.ContainingEntityType;
                var (ownerTable, ownerSchema, ownerStore) = byTable ? TableOfMember(entityType, owner) : (table, schema, storeObject);
                AddNested(BindComplex(complex, prefix: "", ownerStore, clrType, ownerTable), type.ClrType, owner);
            }

            var navigations = type == entityType ? type.GetNavigations() : type.GetDeclaredNavigations();
            foreach (var owned in navigations.Where(static n => n.TargetEntityType.IsOwned() && !IsOwnedInOwnTable(n) && !IsMappedToJson(n.TargetEntityType)))
            {
                var (ownerTable, ownerSchema, ownerStore) = byTable ? TableOfMember(entityType, owned.DeclaringEntityType) : (table, schema, storeObject);
                AddNested(BindOwned(owned, prefix: "", ownerStore, clrType, ownerTable, ownerSchema), type.ClrType, owned.DeclaringEntityType);
            }
        }

        void AddNested(BoundNested bound, Type declaringType, IEntityType owner)
        {
            // Sibling types' objects of the same name would be columns of the same names.
            if (nested.Any(n => n.Path == bound.Path))
            {
                throw new NotSupportedException(Format(ExceptionMessages.HierarchyNestedNameAmbiguous, clrType, bound.Path));
            }

            // In the derived table of a table per type, each column needs a name of its own.
            if (byTable && bound.AllProperties.Any(p => !aliases.Add(p.ColumnName)))
            {
                throw new NotSupportedException(Format(ExceptionMessages.HierarchyNestedNameAmbiguous, clrType, bound.Path));
            }

            nested.Add(bound);
            nestedTypes.Add(bound, declaringType);
            nestedOwners.Add(bound, owner);
        }

        // Owned types and complex types stored as JSON in a column of the row.
        var json = new List<BoundJson>();
        var members = new List<(BoundProperty Property, IEntityType Owner)>();
        foreach (var owned in entityType.GetNavigations().Where(static n => n.TargetEntityType.IsOwned() && IsMappedToJson(n.TargetEntityType)))
        {
            json.Add(BindJsonOwned(owned, prefix: "", jsonPath: "$", container: null));
            members.Add((json[^1].Container, owned.DeclaringEntityType));
        }

        foreach (var complex in entityType.GetComplexProperties().Where(static c => c.IsCollection || IsMappedToJson(c.ComplexType)))
        {
            json.Add(BindJsonComplex(complex, prefix: "", jsonPath: "$", container: null));
            members.Add((json[^1].Container, (IEntityType)complex.DeclaringType.ContainingEntityType));
        }

        // A primitive collection, such as List<string>, is a JSON array of values in its column, read by the generated
        // reader and queried with OPENJSON.
        foreach (var (property, column) in bound.ToList())
        {
            if (property.DeclaringType != property.DeclaringType.ContainingEntityType || PrimitiveCollection(property) is not var (elementType, storeType))
            {
                continue;
            }

            var primitive = column with { Converter = null };
            bound[property] = primitive;
            json.Add(new BoundJson(
                primitive.Name,
                elementType,
                IsCollection: true,
                IsOwned: false,
                EntityTypeName: null,
                primitive,
                "$",
                [new BoundProperty(BoundJson.ValueName, "value", storeType, IsNullable: true, elementType, IsShadow: false, Converter: null, JsonPath: "$")],
                [],
                [],
                null));
        }

        // A primitive collection's column is its own property; other JSON documents' columns are added once each.
        var columns = new HashSet<BoundProperty>(bound.Values, ReferenceEqualityComparer.Instance);
        var notLoaded = NotLoaded(bound);
        var properties = bound.Values
            .Where(p => !notLoaded.Contains(p))
            .Concat(nested.SelectMany(static n => n.AllProperties))
            .Concat(json.Select(static j => j.Container).Where(columns.Add))
            .ToArray();
        BoundHierarchy? hierarchy = null;
        if (byTable)
        {
            // The columns of complex, owned and JSON members, in the tables of the types that declare them; a JSON
            // column needs a name of its own in the derived table of a table per type.
            if (members.Any(m => !aliases.Add(m.Property.ColumnName)))
            {
                throw new NotSupportedException(Format(ExceptionMessages.HierarchyNestedNotSupported, clrType));
            }

            var nestedMembers = nested.SelectMany(n => n.AllProperties.Select(p => (p, nestedOwners[n]))).ToList();
            members.InsertRange(0, nestedMembers);
            hierarchy = BindTableHierarchy(entityType, strategy, bound, Alias(aliases, "Discriminator"), members, nestedMembers.Count);
            properties = [.. properties, hierarchy.Discriminator];
        }
        else if (isHierarchy)
        {
            hierarchy = BindHierarchy(entityType, bound, nested, nestedTypes);
        }

        return new BoundEntity(
            clrType,
            table,
            schema,
            properties,
            GetPrimaryKey(entityType, properties),
            GetFilterKeys(entityType.GetRootType()),
            [.. entityType.GetNavigations().Where(static n => !n.TargetEntityType.IsOwned() || IsOwnedInOwnTable(n)).Select(navigation => BindNavigation(navigation, bound, derived: false)),
                .. entityType.GetDerivedTypes().SelectMany(static t => t.GetDeclaredNavigations()).Where(static n => !n.TargetEntityType.IsOwned() || IsOwnedInOwnTable(n)).Select(navigation => BindNavigation(navigation, bound, derived: true))],
            [.. entityType.GetSkipNavigations().Select(navigation => BindSkipNavigation(navigation, properties, derived: false)),
                .. entityType.GetDerivedTypes().SelectMany(static t => t.GetDeclaredSkipNavigations()).Select(navigation => BindSkipNavigation(navigation, properties, derived: true))],
            [.. entityType.GetForeignKeys().Concat(entityType.GetDerivedTypes().SelectMany(static t => t.GetDeclaredForeignKeys()))
                .Where(static fk => fk.PrincipalKey.IsPrimaryKey() && (fk.DependentToPrincipal ?? fk.PrincipalToDependent) is not null)
                .Select(fk => BindForeignKey(fk, bound))],
            hierarchy,
            nested,
            isOwned: entityType.IsOwned(),
            json: json,
            source: source,
            isView: isView,
            functionWithParameters: functionWithParameters,
            notLoaded: [.. notLoaded]);
    }

    // The properties EF Core leaves out of the entity's row: from EF Core 11 on, those whose IsAutoLoaded is false, such
    // as a vector. Earlier versions load every property.
    private static HashSet<BoundProperty> NotLoaded(Dictionary<IProperty, BoundProperty> bound)
    {
        var notLoaded = new HashSet<BoundProperty>(ReferenceEqualityComparer.Instance);
#if NET11_0_OR_GREATER
        foreach (var (property, column) in bound)
        {
            if (!property.IsAutoLoaded)
            {
                notLoaded.Add(column);
            }
        }
#endif
        return notLoaded;
    }

    /// <summary>
    /// Where EF Core reads the entity's rows from, in its order: the SQL of <c>ToSqlQuery</c>, the table-valued function
    /// of <c>ToFunction</c>, the view of <c>ToView</c>, or the table; with the store object its columns are named in, and,
    /// for SQL or a function, the source a query selects from instead of a table.
    /// </summary>
    private static (string Table, string? Schema, StoreObjectIdentifier StoreObject, string? Source, bool IsView) QuerySource(IEntityType entityType, bool byTable)
    {
        if (entityType.GetSqlQuery() is { } sql)
        {
            return ("", null, StoreObjectIdentifier.SqlQuery(entityType), "(\n" + sql + "\n)", false);
        }

        if (entityType.GetFunctionName() is { } functionName)
        {
            // A function with parameters is read only from a query that starts at its method on the context, which
            // passes its arguments; its source is never selected from.
            var function = entityType.Model.FindDbFunction(functionName)
                ?? throw new NotSupportedException(Format(ExceptionMessages.FunctionWithParameters, entityType.ClrType, functionName));
            var name = "[" + (function.Schema ?? "dbo").Replace("]", "]]", StringComparison.Ordinal) + "].["
                + function.Name.Replace("]", "]]", StringComparison.Ordinal) + "]"
                + (function.Parameters.Count == 0 ? "()" : "");
            return (function.Name, function.Schema, StoreObjectIdentifier.DbFunction(functionName), name, false);
        }

        // An entity mapped to a view and a table is queried from the view and saved to the table, as in EF Core.
        if (entityType.GetViewName() is { } view)
        {
            return (view, entityType.GetViewSchema(), StoreObjectIdentifier.View(view, entityType.GetViewSchema()), null, entityType.GetTableName() is null);
        }

        if (entityType.GetTableName() is { } table)
        {
            return (table, entityType.GetSchema(), StoreObjectIdentifier.Table(table, entityType.GetSchema()), null, false);
        }

        return byTable
            ? ("", entityType.GetSchema(), StoreObjectIdentifier.Table("", entityType.GetSchema()), null, false)
            : throw new NotSupportedException(Format(ExceptionMessages.EntityNotMappedToTable, entityType.ClrType));
    }

    /// <summary>
    /// An owned type stored as JSON and the owned types nested in it: an object's properties are read from its owner's
    /// row with <c>JSON_VALUE</c>, a collection's from its elements with <c>OPENJSON</c>.
    /// </summary>
    private static BoundJson BindJsonOwned(INavigation navigation, string prefix, string jsonPath, BoundProperty? container)
    {
        var owned = navigation.TargetEntityType;
        var path = prefix + navigation.Name;
        container ??= new BoundProperty(path + "." + BoundJson.JsonName, owned.GetContainerColumnName()!, "nvarchar(max)", IsNullable: true, typeof(string), IsShadow: false);
        var location = prefix.Length == 0 ? "$" : jsonPath + "." + JsonName(owned, navigation.Name);
        var key = owned.FindPrimaryKey()!.Properties;
        var foreignKey = navigation.ForeignKey;
        RegisterJsonNames(owned);

        // A collection's elements are read on their own, the objects nested in an element as members of it named with
        // their path, such as Device.Name; nested collections are not queried yet.
        var members = navigation.IsCollection
            ? ElementMembers(owned, "", "$", container).ToArray()
            : [.. owned.GetProperties().Where(static p => !p.IsPrimaryKey()).Select(p => JsonMember(p, path + "." + p.Name, location + "." + JsonName(p, p.Name), container))];
        var children = navigation.IsCollection
            ? []
            : owned.GetNavigations().Where(static n => n.TargetEntityType.IsOwned()).Select(n => BindJsonOwned(n, path + ".", location, container)).ToArray();
        return new BoundJson(
            path,
            owned.ClrType,
            navigation.IsCollection,
            IsOwned: true,
            owned.Name,
            container,
            location,
            members,
            children,
            [.. foreignKey.Properties.Select((p, i) => (p.Name, foreignKey.PrincipalKey.Properties[i].Name))],
            navigation.IsCollection ? key.Single(k => !foreignKey.Properties.Contains(k)).Name : null,
            navigation.IsCollection
                ? [.. owned.GetNavigations().Where(static n => n.TargetEntityType.IsOwned()).Select(n => BindJsonOwned(n, "", "$", container))]
                : null);
    }

    /// <summary>A complex type or complex collection stored as JSON, and the complex types nested in it.</summary>
    private static BoundJson BindJsonComplex(IComplexProperty complex, string prefix, string jsonPath, BoundProperty? container)
    {
        var type = complex.ComplexType;
        var path = prefix + complex.Name;
        container ??= new BoundProperty(
            path + "." + BoundJson.JsonName,
            (string)type.FindAnnotation(RelationalAnnotationNames.ContainerColumnName)!.Value!,
            "nvarchar(max)",
            IsNullable: true,
            typeof(string),
            IsShadow: false);
        var location = prefix.Length == 0 ? "$" : jsonPath + "." + JsonName(type, complex.Name);
        RegisterJsonNames(type);
        var members = complex.IsCollection
            ? ElementMembers(type, "", "$", container).ToArray()
            : [.. type.GetProperties().Select(p => JsonMember(p, path + "." + p.Name, location + "." + JsonName(p, p.Name), container))];
        var children = complex.IsCollection
            ? []
            : type.GetComplexProperties().Select(c => BindJsonComplex(c, path + ".", location, container)).ToArray();
        return new BoundJson(path, type.ClrType, complex.IsCollection, IsOwned: false, null, container, location, members, children, [], null);
    }

    /// <summary>
    /// The element type and store type of a primitive collection, which EF Core stores as a JSON array; null for any other
    /// property. EF Core 9's compiled models leave the element type out, so the collection type and its JSON converter
    /// tell it there.
    /// </summary>
    private static (Type ElementType, string StoreType)? PrimitiveCollection(IProperty property)
    {
        if (property.GetElementType() is { } element)
        {
            return (element.ClrType, ((Microsoft.EntityFrameworkCore.Storage.RelationalTypeMapping)element.GetTypeMapping()).StoreType);
        }

        // A collection: an array, or an enumerable generic type such as List<string>, not Nullable<T> of a converted enum.
        var clrType = property.ClrType;
        // EF Core's own JSON converter makes a primitive collection; another converter stores the collection as it says.
        if (clrType == typeof(string) || clrType == typeof(byte[])
            || property.GetTypeMapping().Converter is not { ProviderClrType: var provider } converter || provider != typeof(string)
            || !converter.GetType().Name.StartsWith("CollectionToJsonStringConverter", StringComparison.Ordinal)
            || !clrType.IsArray && (Nullable.GetUnderlyingType(clrType) is not null || !typeof(System.Collections.IEnumerable).IsAssignableFrom(clrType)))
        {
            return null;
        }

        var elementType = clrType.IsArray ? clrType.GetElementType() : clrType.IsGenericType && clrType.GetGenericArguments() is [var argument] ? argument : null;
        var storeType = (Nullable.GetUnderlyingType(elementType ?? typeof(void)) ?? elementType) switch
        {
            { } t when t == typeof(string) => "nvarchar(max)",
            { } t when t == typeof(int) => "int",
            { } t when t == typeof(long) => "bigint",
            { } t when t == typeof(short) => "smallint",
            { } t when t == typeof(byte) => "tinyint",
            { } t when t == typeof(bool) => "bit",
            { } t when t == typeof(double) => "float",
            { } t when t == typeof(float) => "real",
            { } t when t == typeof(decimal) => "decimal(18,2)",
            { } t when t == typeof(DateTime) => "datetime2",
            { } t when t == typeof(Guid) => "uniqueidentifier",
            _ => null,
        };
        return elementType is not null && storeType is not null ? (elementType, storeType) : null;
    }

    // A property of an object stored as JSON: its column is the JSON document, read at its path.
    private static BoundProperty JsonMember(IProperty property, string name, string jsonPath, BoundProperty container)
        => new(
            name,
            container.ColumnName,
            property.GetRelationalTypeMapping().StoreType,
            IsNullable: true,
            property.ClrType,
            IsShadow: false,
            Converter(property),
            jsonPath);

    /// <summary>
    /// The scalar properties of an element of an owned collection stored as JSON, and those of the owned objects nested
    /// in it, named with their path in the element and read at their place in it.
    /// </summary>
    private static IEnumerable<BoundProperty> ElementMembers(IEntityType owned, string prefix, string jsonPath, BoundProperty container)
        => owned.GetProperties()
            .Where(static p => !p.IsPrimaryKey())
            .Select(p => JsonMember(p, prefix + p.Name, jsonPath + "." + JsonName(p, p.Name), container))
            .Concat(owned.GetNavigations()
                .Where(static n => n is { IsCollection: false, TargetEntityType: var target } && target.IsOwned())
                .SelectMany(n =>
                {
                    RegisterJsonNames(n.TargetEntityType);
                    return ElementMembers(n.TargetEntityType, prefix + n.Name + ".", jsonPath + "." + JsonName(n.TargetEntityType, n.Name), container);
                }));

    /// <summary>The scalar properties of an element of a complex collection stored as JSON, and those of the complex objects nested in it.</summary>
    private static IEnumerable<BoundProperty> ElementMembers(IComplexType type, string prefix, string jsonPath, BoundProperty container)
        => type.GetProperties()
            .Select(p => JsonMember(p, prefix + p.Name, jsonPath + "." + JsonName(p, p.Name), container))
            .Concat(type.GetComplexProperties()
                .Where(static c => !c.IsCollection)
                .SelectMany(c =>
                {
                    RegisterJsonNames(c.ComplexType);
                    return ElementMembers(c.ComplexType, prefix + c.Name + ".", jsonPath + "." + JsonName(c.ComplexType, c.Name), container);
                }));

    // The names an owned type's properties and nested objects have in its JSON documents, which the generated readers look up.
    private static void RegisterJsonNames(IEntityType owned)
        => JsonNames.Register(owned.ClrType, owned.GetProperties().Where(static p => !p.IsShadowProperty()).Select(static p => (JsonName(p, p.Name), p.Name))
            .Concat(owned.GetNavigations().Where(static n => n.TargetEntityType.IsOwned()).Select(static n => (JsonName(n.TargetEntityType, n.Name), n.Name))));

    private static void RegisterJsonNames(IComplexType type)
        => JsonNames.Register(type.ClrType, type.GetProperties().Select(static p => (JsonName(p, p.Name), p.Name))
            .Concat(type.GetComplexProperties().Select(static c => (JsonName(c.ComplexType, c.Name), c.Name))));

    // The name a property or a nested object has in the JSON document.
    private static string JsonName(Microsoft.EntityFrameworkCore.Infrastructure.IReadOnlyAnnotatable annotatable, string name)
        => annotatable.FindAnnotation(RelationalAnnotationNames.JsonPropertyName)?.Value as string ?? name;

    /// <summary>
    /// An owned type in a table of its own (<c>OwnsMany</c> without <c>ToJson</c>, or <c>OwnsOne</c> with <c>ToTable</c>),
    /// which loads with its owner, joined by the owner's key, as EF Core loads it.
    /// </summary>
    private static bool IsOwnedInOwnTable(INavigation navigation)
        => navigation is { TargetEntityType: var owned }
            && owned.IsOwned()
            && !IsMappedToJson(owned)
            && (owned.GetTableName() != navigation.DeclaringEntityType.GetTableName() || owned.GetSchema() != navigation.DeclaringEntityType.GetSchema());

    /// <summary>A complex property and the complex properties nested in it, as columns of the owner's table.</summary>
    private static BoundNested BindComplex(IComplexProperty complex, string prefix, StoreObjectIdentifier storeObject, Type clrType, string table)
    {
        var type = complex.ComplexType;
        if (complex.IsCollection || IsMappedToJson(type))
        {
            throw new NotSupportedException(Format(ExceptionMessages.ComplexPropertyNotSupported, clrType, prefix + complex.Name));
        }

        var path = prefix + complex.Name;
        var properties = type.GetProperties().ToDictionary(p => p, p => BindProperty(p, storeObject, clrType, table) with { Name = path + "." + p.Name });
        return new BoundNested(
            path,
            complex.ClrType,
            IsOwned: false,
            EntityTypeName: null,
            complex.IsNullable ? [.. properties.Where(static p => !p.Key.IsNullable).Select(static p => p.Value)] : [],
            [.. properties.Values],
            [.. type.GetComplexProperties().Select(c => BindComplex(c, path + ".", storeObject, clrType, table))],
            []);
    }

    /// <summary>
    /// An owned type in the owner's table and the owned types nested in it, as columns of that table. Its key is the
    /// owner's, so only its other properties are columns of its own.
    /// </summary>
    private static BoundNested BindOwned(
        INavigation navigation, string prefix, StoreObjectIdentifier storeObject, Type clrType, string table, string? schema)
    {
        var owned = navigation.TargetEntityType;
        var path = prefix + navigation.Name;
        if (navigation.IsCollection || IsMappedToJson(owned) || owned.GetTableName() != table || owned.GetSchema() != schema)
        {
            throw new NotSupportedException(Format(ExceptionMessages.OwnedNavigationNotSupported, clrType, path));
        }

        var properties = owned.GetProperties()
            .Where(static p => !p.IsPrimaryKey())
            .ToDictionary(p => p, p => BindProperty(p, storeObject, clrType, table) with { Name = path + "." + p.Name });
        var foreignKey = navigation.ForeignKey;
        return new BoundNested(
            path,
            owned.ClrType,
            IsOwned: true,
            owned.Name,
            foreignKey.IsRequiredDependent ? [] : [.. properties.Where(static p => !p.Key.IsNullable).Select(static p => p.Value)],
            [.. properties.Values],
            [.. owned.GetNavigations().Where(static n => n.TargetEntityType.IsOwned()).Select(n => BindOwned(n, path + ".", storeObject, clrType, table, schema))],
            [.. foreignKey.Properties.Select((p, i) => (p.Name, foreignKey.PrincipalKey.Properties[i].Name))]);
    }

    // A type stored as JSON in a column of its owner's table.
    private static bool IsMappedToJson(ITypeBase type)
        => type.FindAnnotation(RelationalAnnotationNames.ContainerColumnName)?.Value is not null;

    /// <summary>
    /// The discriminator and the concrete types of a table-per-hierarchy entity, and the condition EF Core adds to keep
    /// their rows: for a derived type, its own value and those of the types derived from it; for the root, only when its
    /// discriminator mapping is not complete.
    /// </summary>
    private static BoundHierarchy BindHierarchy(
        IEntityType entityType, Dictionary<IProperty, BoundProperty> bound, List<BoundNested> nested, Dictionary<BoundNested, Type> nestedTypes)
    {
        var root = entityType.GetRootType();
        var discriminator = entityType.FindDiscriminatorProperty()
            ?? throw new NotSupportedException(Format(ExceptionMessages.EntityInheritanceNotSupported, entityType.ClrType));
        var types = entityType.GetDerivedTypesInclusive()
            .Where(static t => !t.ClrType.IsAbstract)
            .Select(t => new BoundConcreteType(
                t.ClrType,
                t.GetDiscriminatorValue(),
                t.GetProperties().Select(p => bound[p])
                    .Concat(nested.Where(n => nestedTypes[n].IsAssignableFrom(t.ClrType)).SelectMany(static n => n.AllProperties))
                    .ToDictionary(static p => p.Name, StringComparer.Ordinal)))
            .ToArray();

        ResolvedQueryFilter? filter = null;
        if (entityType != root || !root.GetIsDiscriminatorMappingComplete())
        {
            var values = types.Select(static t => t.DiscriminatorValue).ToArray();
            var predicate = Enumerable.Range(1, values.Length - 1).Aggregate(
                (PredicateTemplate)new ComparisonTemplate(discriminator.Name, ComparisonOperator.Equal, 0),
                (any, i) => new OrTemplate(any, new ComparisonTemplate(discriminator.Name, ComparisonOperator.Equal, i)));
            filter = new ResolvedQueryFilter(Key: null, predicate, values);
        }

        return new BoundHierarchy(root.ClrType, bound[discriminator], types, filter);
    }

    /// <summary>
    /// The tables of a table-per-type or table-per-concrete-type entity, and the discriminator the derived table computes
    /// from them, valued with the type names EF Core gives them.
    /// </summary>
    /// <remarks>
    /// Table-per-type joins the tables of the entity and its base types, which every row has, then those of its derived
    /// types, which a row of such a type has too. Table-per-concrete-type unions the tables of its concrete types, each
    /// with every column of its type.
    /// </remarks>
    private static BoundHierarchy BindTableHierarchy(
        IEntityType entityType,
        HierarchyStrategy strategy,
        Dictionary<IProperty, BoundProperty> bound,
        string discriminatorColumn,
        IReadOnlyList<(BoundProperty Property, IEntityType Owner)> members,
        int nestedCount)
    {
        // Each type's properties, those of its complex and owned members included, as a table-per-hierarchy type's are.
        var types = entityType.GetDerivedTypesInclusive()
            .Where(static t => !t.ClrType.IsAbstract)
            .Select(t => new BoundConcreteType(
                t.ClrType,
                t.GetDiscriminatorValue(),
                t.GetProperties().Select(p => bound[p])
                    .Concat(members.Take(nestedCount).Where(m => m.Owner.IsAssignableFrom(t)).Select(static m => m.Property))
                    .ToDictionary(static p => p.Name, StringComparer.Ordinal)))
            .ToArray();
        var discriminator = new BoundProperty(
            BoundHierarchy.ComputedDiscriminatorName, discriminatorColumn, "nvarchar(max)", IsNullable: true, typeof(string), IsShadow: false);
        var key = entityType.FindPrimaryKey()?.Properties ?? [];

        BoundTable Table(IEntityType type, bool isRequired, IEnumerable<IProperty> properties)
        {
            var storeObject = StoreObjectIdentifier.Table(type.GetTableName()!, type.GetSchema());
            return new BoundTable(
                type.GetTableName()!,
                type.GetSchema(),
                type.ClrType,
                isRequired,
                type.ClrType.IsAbstract ? null : type.GetDiscriminatorValue(),
                [.. key.Select(k => k.GetColumnName(storeObject)!)],
                [.. properties.Select(p => (bound[p], p.GetColumnName(storeObject)!)),
                    .. members.Where(m => strategy == HierarchyStrategy.Tpt ? m.Owner == type : m.Owner.IsAssignableFrom(type))
                        .Select(static m => (m.Property, m.Property.ColumnName))]);
        }

        IReadOnlyList<BoundTable> tables;
        if (strategy == HierarchyStrategy.Tpt)
        {
            var bases = new List<IEntityType>();
            for (var type = entityType; type is not null; type = type.BaseType)
            {
                bases.Insert(0, type);
            }

            tables = [.. bases.Where(static t => t.GetTableName() is not null).Select(t => Table(t, isRequired: true, t.GetDeclaredProperties())),
                .. entityType.GetDerivedTypes().Where(static t => t.GetTableName() is not null).Select(t => Table(t, isRequired: false, t.GetDeclaredProperties()))];
        }
        else
        {
            tables = [.. entityType.GetDerivedTypesInclusive()
                .Where(static t => !t.ClrType.IsAbstract && t.GetTableName() is not null)
                .Select(t => Table(t, isRequired: false, t.GetProperties()))];
        }

        return new BoundHierarchy(entityType.GetRootType().ClrType, discriminator, types, Filter: null, strategy, tables);
    }

    /// <summary>
    /// The table of a complex or owned member that <paramref name="owner"/> declares: its own table for table-per-type,
    /// or the first concrete type's with it for table-per-concrete-type, whose tables all name its columns alike.
    /// </summary>
    private static (string Table, string? Schema, StoreObjectIdentifier StoreObject) TableOfMember(IEntityType entityType, IEntityType owner)
    {
        var type = owner.GetTableName() is not null
            ? owner
            : entityType.GetDerivedTypesInclusive().First(t => t.GetTableName() is not null && owner.IsAssignableFrom(t));
        return (type.GetTableName()!, type.GetSchema(), StoreObjectIdentifier.Table(type.GetTableName()!, type.GetSchema()));
    }

    // The type whose table has the property's column: for table-per-type the type that declares it, for
    // table-per-concrete-type the first concrete type with it, whose table has every column of its type.
    private static IEntityType TableOf(IEntityType entityType, IProperty property, HierarchyStrategy strategy)
        => strategy == HierarchyStrategy.Tpt
            ? (IEntityType)property.DeclaringType
            : entityType.GetDerivedTypesInclusive().First(t => !t.ClrType.IsAbstract && t.GetTableName() is not null && t.GetProperties().Contains(property));

    // A name no other column of the derived table has: the column's own, or with a number after it, as EF Core names them.
    private static string Alias(HashSet<string> aliases, string column)
    {
        var alias = column;
        for (var i = 0; !aliases.Add(alias); i++)
        {
            alias = column + i.ToString(CultureInfo.InvariantCulture);
        }

        return alias;
    }

    private static BoundForeignKey BindForeignKey(IForeignKey foreignKey, Dictionary<IProperty, BoundProperty> bound)
        => new(
            [.. foreignKey.Properties.Select(key => bound[key])],
            foreignKey.PrincipalEntityType.GetRootType().ClrType,
            foreignKey.DependentToPrincipal?.Name,
            foreignKey.PrincipalToDependent?.Name,
            foreignKey.IsUnique);

    // A navigation of a derived type is optional from the base: a row of another type has no related entity, so it is
    // joined with LEFT JOIN, as EF Core does.
    private static BoundNavigation BindNavigation(INavigation navigation, Dictionary<IProperty, BoundProperty> bound, bool derived)
    {
        var foreignKey = navigation.ForeignKey;
        var (sourceKey, targetKey) = navigation.IsOnDependent
            ? (foreignKey.Properties, foreignKey.PrincipalKey.Properties)
            : (foreignKey.PrincipalKey.Properties, foreignKey.Properties);

        // A reference from the dependent is required when the foreign key is; one from the principal of a one-to-one
        // is required only when the dependent is configured as required.
        var isRequired = !derived && !navigation.IsCollection && (navigation.IsOnDependent ? foreignKey.IsRequired : foreignKey.IsRequiredDependent);

        return new BoundNavigation(
            navigation.Name,
            navigation.ClrType,
            navigation.TargetEntityType.ClrType,
            navigation.IsCollection,
            navigation.IsOnDependent,
            isRequired,
            navigation.Inverse?.Name,
            [.. sourceKey.Select(key => bound[key])],
            [.. targetKey.Select(static key => key.Name)],
            DeclaringClrType: derived ? navigation.DeclaringEntityType.ClrType : null,
            IsOwned: navigation.TargetEntityType.IsOwned(),
            IsAutoIncluded: navigation.IsEagerLoaded && !foreignKey.IsOwnership);
    }

    private static BoundSkipNavigation BindSkipNavigation(ISkipNavigation navigation, BoundProperty[] properties, bool derived)
    {
        // The join entity's foreign key to this entity, and its other one, to the target.
        var toSource = navigation.ForeignKey;
        var toTarget = navigation.Inverse?.ForeignKey ?? navigation.JoinEntityType.GetForeignKeys().First(fk => fk != toSource);
        return new BoundSkipNavigation(
            navigation.Name,
            navigation.TargetEntityType.ClrType,
            navigation.JoinEntityType.HasSharedClrType ? null : navigation.JoinEntityType.ClrType,
            [.. toSource.PrincipalKey.Properties.Select(key => properties.First(p => p.Name == key.Name))],
            [.. toSource.Properties.Select(static key => key.Name)],
            [.. toTarget.Properties.Select(static key => key.Name)],
            [.. toTarget.PrincipalKey.Properties.Select(static key => key.Name)],
            Bind(navigation.JoinEntityType),
            navigation.JoinEntityType.Name,
            navigation.Inverse?.Name,
            derived ? navigation.DeclaringEntityType.ClrType : null,
            navigation.IsEagerLoaded);
    }

    // In key order, which is the order EF Core's identity map expects key values in. Keyless types have none.
    private static BoundProperty[]? GetPrimaryKey(IEntityType entityType, BoundProperty[] properties)
        => entityType.FindPrimaryKey()?.Properties
            .Select(key => properties.First(p => p.Name == key.Name))
            .ToArray();

    // EF Core 10 added named filters; earlier versions allow one unnamed filter per entity.
    private static string?[] GetFilterKeys(IEntityType entityType)
#if NET10_0_OR_GREATER
        => entityType.GetDeclaredQueryFilters().Select(static f => f.IsAnonymous ? null : f.Key).ToArray();
#else
        => entityType.GetQueryFilter() is null ? [] : [null];
#endif

    private static BoundProperty BindProperty(IProperty property, StoreObjectIdentifier storeObject, Type entityClrType, string table)
    {
        var column = property.GetColumnName(storeObject);
        var storeType = property.GetColumnType(storeObject);
        if (column is null || storeType is null)
        {
            throw new InvalidOperationException(string.Format(
                CultureInfo.InvariantCulture, ExceptionMessages.PropertyColumnMissing, entityClrType, property.Name, table));
        }

        return new BoundProperty(
            property.Name,
            column,
            storeType,
            property.IsColumnNullable(storeObject),
            property.ClrType,
            property.IsShadowProperty(),
            Converter(property));
    }

    // The converter is on the type mapping: HasConversion<string>() on an enum sets no converter on the property itself.
    // An enum stored as its underlying number needs none, since KetPsi reads and sends those natively.
    private static ValueConverter? Converter(IProperty property)
    {
        var converter = property.GetTypeMapping().Converter;
        if (converter is null)
        {
            return null;
        }

        var model = Nullable.GetUnderlyingType(converter.ModelClrType) ?? converter.ModelClrType;
        var provider = Nullable.GetUnderlyingType(converter.ProviderClrType) ?? converter.ProviderClrType;
        return model.IsEnum && provider == Enum.GetUnderlyingType(model) ? null : converter;
    }

    private static string Format(string format, Type clrType) => string.Format(CultureInfo.InvariantCulture, format, clrType);

    private static string Format(string format, Type clrType, string member)
        => string.Format(CultureInfo.InvariantCulture, format, clrType, member);
}
