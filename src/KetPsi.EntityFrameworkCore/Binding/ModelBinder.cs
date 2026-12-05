using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using KetPsi.EntityFrameworkCore.Filters;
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
        var entityType = model.GetEntityTypes().FirstOrDefault(e => e.ClrType == clrType && !e.HasSharedClrType)
            ?? throw new InvalidOperationException(Format(ExceptionMessages.EntityNotInModel, clrType));
        return Bind(entityType);
    }

    /// <summary>Binds an entity type of the model, a shared-type one too, such as a many-to-many join's property bag.</summary>
    private static BoundEntity Bind(IEntityType entityType)
    {
        var clrType = entityType.ClrType;

        // Table-per-hierarchy maps a hierarchy to one table; table-per-type and table-per-concrete-type are not supported.
        var isHierarchy = entityType.BaseType is not null || entityType.GetDerivedTypes().Any();
        if (isHierarchy && (entityType.GetRootType().GetMappingStrategy() ?? RelationalAnnotationNames.TphMappingStrategy) != RelationalAnnotationNames.TphMappingStrategy)
        {
            throw new NotSupportedException(Format(ExceptionMessages.EntityInheritanceNotSupported, clrType));
        }

        if (entityType.IsOwned() || entityType.GetNavigations().Any(static n => n.TargetEntityType.IsOwned()))
        {
            throw new NotSupportedException(Format(ExceptionMessages.OwnedEntityNotSupported, clrType));
        }

        if (entityType.GetComplexProperties().Any())
        {
            throw new NotSupportedException(Format(ExceptionMessages.ComplexPropertyNotSupported, clrType));
        }

        var table = entityType.GetTableName()
            ?? throw new NotSupportedException(Format(ExceptionMessages.EntityNotMappedToTable, clrType));
        var schema = entityType.GetSchema();
        var storeObject = StoreObjectIdentifier.Table(table, schema);

        // The entity's properties, inherited ones included, then those of the types derived from it, whose columns its
        // rows can have; a property of two sibling types can have a column of its own each, such as Dog_Color.
        var bound = new Dictionary<IProperty, BoundProperty>(ReferenceEqualityComparer.Instance);
        foreach (var property in entityType.GetProperties().Concat(entityType.GetDerivedTypes().SelectMany(static t => t.GetDeclaredProperties())))
        {
            bound.Add(property, BindProperty(property, storeObject, clrType, table));
        }

        var properties = bound.Values.ToArray();
        var hierarchy = isHierarchy ? BindHierarchy(entityType, bound) : null;

        return new BoundEntity(
            clrType,
            table,
            schema,
            properties,
            GetPrimaryKey(entityType, properties),
            GetFilterKeys(entityType.GetRootType()),
            [.. entityType.GetNavigations().Select(navigation => BindNavigation(navigation, bound, derived: false)),
                .. entityType.GetDerivedTypes().SelectMany(static t => t.GetDeclaredNavigations()).Select(navigation => BindNavigation(navigation, bound, derived: true))],
            [.. entityType.GetSkipNavigations().Select(navigation => BindSkipNavigation(navigation, properties))],
            [.. entityType.GetForeignKeys().Concat(entityType.GetDerivedTypes().SelectMany(static t => t.GetDeclaredForeignKeys()))
                .Where(static fk => fk.PrincipalKey.IsPrimaryKey() && (fk.DependentToPrincipal ?? fk.PrincipalToDependent) is not null)
                .Select(fk => BindForeignKey(fk, bound))],
            hierarchy);
    }

    /// <summary>
    /// The discriminator and the concrete types of a table-per-hierarchy entity, and the condition EF Core adds to keep
    /// their rows: for a derived type, its own value and those of the types derived from it; for the root, only when its
    /// discriminator mapping is not complete.
    /// </summary>
    private static BoundHierarchy BindHierarchy(IEntityType entityType, Dictionary<IProperty, BoundProperty> bound)
    {
        var root = entityType.GetRootType();
        var discriminator = entityType.FindDiscriminatorProperty()
            ?? throw new NotSupportedException(Format(ExceptionMessages.EntityInheritanceNotSupported, entityType.ClrType));
        var types = entityType.GetDerivedTypesInclusive()
            .Where(static t => !t.ClrType.IsAbstract)
            .Select(t => new BoundConcreteType(
                t.ClrType,
                t.GetDiscriminatorValue(),
                t.GetProperties().ToDictionary(static p => p.Name, p => bound[p], StringComparer.Ordinal)))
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
            DeclaringClrType: derived ? navigation.DeclaringEntityType.ClrType : null);
    }

    private static BoundSkipNavigation BindSkipNavigation(ISkipNavigation navigation, BoundProperty[] properties)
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
            navigation.Inverse?.Name);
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
