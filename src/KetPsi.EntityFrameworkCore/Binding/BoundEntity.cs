using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;

namespace KetPsi.EntityFrameworkCore.Binding;

/// <summary>An entity type bound to its table, with the predicates bound against it so far.</summary>
internal sealed class BoundEntity
{
    private readonly Dictionary<string, BoundProperty> _propertiesByName;
    private readonly HashSet<string> _ambiguousNames;
    private readonly ConcurrentDictionary<BoundSkipNavigation, BoundNavigation> _skipCollections = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, BoundNavigation> _navigationsByName;
    private readonly Dictionary<string, BoundSkipNavigation> _skipNavigationsByName;
    private readonly ConcurrentDictionary<PredicateTemplate, BoundPredicate> _predicates = new();
    private readonly ConcurrentDictionary<PredicateTemplate, BoundPredicate> _filters = new();
    private readonly ConcurrentDictionary<ValueTemplate, BoundValue> _values = new();
    private readonly ConcurrentDictionary<IReadOnlyList<string>, int[]> _ordinals = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<(IReadOnlyList<string> Names, BoundConcreteType Type), int[]> _typeOrdinals = new(NamesAndTypeComparer.Instance);
    private readonly Dictionary<string, BoundNested> _nestedByPath;
    private readonly Dictionary<string, BoundJson> _jsonByPath;
    private readonly Dictionary<BoundProperty, int> _indexes;
    private readonly ConcurrentDictionary<BoundJson, BoundEntity> _jsonViews = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<BoundNested, BoundEntity> _nestedViews = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<BoundProperty, BoundEntity> _valueViews = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The name the reader of a struct asks the ordinal of to read the struct whole from one column, as a value
    /// converter stores it, rather than from the columns of a complex type.
    /// </summary>
    public const string ValueName = "<value>";

    public BoundEntity(
        Type clrType,
        string table,
        string? schema,
        IReadOnlyList<BoundProperty> properties,
        IReadOnlyList<BoundProperty>? primaryKey,
        IReadOnlyList<string?> filterKeys,
        IReadOnlyList<BoundNavigation>? navigations = null,
        IReadOnlyList<BoundSkipNavigation>? skipNavigations = null,
        IReadOnlyList<BoundForeignKey>? foreignKeys = null,
        BoundHierarchy? hierarchy = null,
        IReadOnlyList<BoundNested>? nested = null,
        IReadOnlyList<BoundProperty>? presence = null,
        bool isOwned = false,
        IReadOnlyList<BoundJson>? json = null,
        string? source = null,
        bool isView = false,
        string? functionWithParameters = null,
        IReadOnlyList<BoundProperty>? notLoaded = null)
    {
        NotLoaded = notLoaded ?? [];
        Source = source;
        FunctionWithParameters = functionWithParameters;
        IsView = isView;
        ClrType = clrType;
        Table = table;
        Schema = schema;
        Properties = properties;
        PrimaryKey = primaryKey;
        ShadowProperties = [.. properties.Where(static p => p.IsShadow)];
        FilterKeys = filterKeys;
        Navigations = navigations ?? [];
        ForeignKeys = foreignKeys ?? [];
        Hierarchy = hierarchy;
        Nested = nested ?? [];
        Presence = presence ?? [];
        IsOwned = isOwned;
        _nestedByPath = Nested.SelectMany(static n => n.SelfAndDescendants).ToDictionary(static n => n.Path, StringComparer.Ordinal);
        Json = json ?? [];
        _jsonByPath = Json.SelectMany(static j => j.SelfAndDescendants).ToDictionary(static j => j.Path, StringComparer.Ordinal);
        _indexes = new Dictionary<BoundProperty, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < properties.Count; i++)
        {
            _indexes.TryAdd(properties[i], i);
        }

        // The entity's own properties come first; a derived type's property of the same name is read through its type.
        _propertiesByName = new Dictionary<string, BoundProperty>(StringComparer.Ordinal);
        foreach (var property in properties)
        {
            _propertiesByName.TryAdd(property.Name, property);
        }

        // A property EF Core doesn't load with the entity, such as a vector, is still read by name in queries.
        foreach (var property in NotLoaded)
        {
            _propertiesByName.TryAdd(property.Name, property);
        }

        // Sibling types can each have a property of the same name, such as Cat.Color and Dog.Color: the name alone can't
        // tell which one a query of their base means.
        _ambiguousNames = [.. properties.GroupBy(static p => p.Name, StringComparer.Ordinal).Where(static g => g.Count() > 1).Select(static g => g.Key)];

        // A property read through a cast, such as ((Dog)a).Color, is named with the type: two siblings can each have one.
        foreach (var type in hierarchy?.Types ?? [])
        {
            for (var named = type.ClrType; named is not null && named != typeof(object); named = named.BaseType)
            {
                foreach (var (name, property) in type.Properties)
                {
                    _propertiesByName.TryAdd(QualifiedName(named, name), property);
                }
            }
        }

        // A derived type's navigation is named with the type that declares it, as a query reads it through a cast.
        _navigationsByName = Navigations.ToDictionary(static n => n.PathName, StringComparer.Ordinal);

        // A JSON object's properties are read from the document at their path, as JSON_VALUE reads them.
        foreach (var member in Json.SelectMany(static j => j.SelfAndDescendants).Where(static j => !j.IsCollection).SelectMany(static j => j.Members))
        {
            _propertiesByName.TryAdd(member.Name, member);
        }
        _skipNavigationsByName = (skipNavigations ?? []).ToDictionary(static n => n.PathName, StringComparer.Ordinal);

        // In EF Core's order: the entity's own navigations, its many-to-many ones, then those of its derived types.
        AutoIncludedNames =
        [
            .. Navigations.Where(static n => n.IsAutoIncluded && n.DeclaringClrType is null).Select(static n => n.PathName),
            .. (skipNavigations ?? []).Where(static n => n.IsAutoIncluded && n.DeclaringClrType is null).Select(static n => n.PathName),
            .. Navigations.Where(static n => n.IsAutoIncluded && n.DeclaringClrType is not null).Select(static n => n.PathName),
            .. (skipNavigations ?? []).Where(static n => n.IsAutoIncluded && n.DeclaringClrType is not null).Select(static n => n.PathName),
        ];
    }

    /// <summary>
    /// The path names of the navigations the model configures with <c>AutoInclude()</c>, which every query includes
    /// unless it calls <c>IgnoreAutoIncludes()</c>; owned navigations are not among them.
    /// </summary>
    public IReadOnlyList<string> AutoIncludedNames { get; }

    public Type ClrType { get; }

    /// <summary>The complex types and owned types stored in the entity's row, whose properties are among <see cref="Properties"/>.</summary>
    public IReadOnlyList<BoundNested> Nested { get; }

    /// <summary>
    /// For a complex or owned object read on its own, the columns whose nulls tell that it is missing; empty when it is
    /// always there.
    /// </summary>
    public IReadOnlyList<BoundProperty> Presence { get; }

    /// <summary>Whether this is an owned type read on its own, which a tracking query can't return without its owner.</summary>
    public bool IsOwned { get; }

    /// <summary>The owned types and complex types stored as JSON in columns of the entity's row.</summary>
    public IReadOnlyList<BoundJson> Json { get; }

    /// <summary>The object or collection stored as JSON at <paramref name="path"/>, such as <c>Prefs</c>, or <see langword="null"/>.</summary>
    public BoundJson? FindJson(string path) => _jsonByPath.TryGetValue(path, out var json) ? json : null;

    public string Table { get; }

    public string? Schema { get; }

    /// <summary>
    /// For a type of a table-per-hierarchy mapping, the discriminator and the concrete types its rows can be;
    /// <see langword="null"/> for an entity outside a hierarchy.
    /// </summary>
    public BoundHierarchy? Hierarchy { get; }

    /// <summary>
    /// Every mapped property, in model order: the entity's own and inherited ones, then those of the types derived from
    /// it, whose columns its rows can have.
    /// </summary>
    public IReadOnlyList<BoundProperty> Properties { get; }

    /// <summary>
    /// The properties EF Core doesn't load with the entity (<c>IsAutoLoaded</c> is false, as for a vector from EF Core
    /// 11 on): no column of the entity's row, so its reader leaves the default, and the tracker marks them not loaded.
    /// Queries can still filter, order and project them by name.
    /// </summary>
    public IReadOnlyList<BoundProperty> NotLoaded { get; }

    /// <summary>
    /// The primary key properties in key order, or <see langword="null"/> for a keyless entity type, which EF Core
    /// never tracks.
    /// </summary>
    public IReadOnlyList<BoundProperty>? PrimaryKey { get; }

    /// <summary>The shadow properties, in model order.</summary>
    public IReadOnlyList<BoundProperty> ShadowProperties { get; }

    /// <summary>The keys of the query filters the model declares for the entity; <see langword="null"/> for an unnamed filter.</summary>
    public IReadOnlyList<string?> FilterKeys { get; }

    /// <summary>
    /// The navigations to other entity types, in model order: the entity's own and inherited ones, then those of the
    /// types derived from it, named with their type, such as <c>Cat:Toy</c>. Many-to-many navigations are not included.
    /// </summary>
    public IReadOnlyList<BoundNavigation> Navigations { get; }

    /// <summary>
    /// The foreign keys to other entities' primary keys that have a navigation on either side, in model order.
    /// </summary>
    public IReadOnlyList<BoundForeignKey> ForeignKeys { get; }

    /// <summary>
    /// The navigation named <paramref name="navigationName"/>, or one of a derived type named with that type, such as
    /// <c>Cat:Toy</c>; a many-to-many one is a collection whose target key reads through its join entity at
    /// <see cref="BoundNavigation.JoinPath"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entity has no navigation named <paramref name="navigationName"/>.</exception>
    public BoundNavigation GetNavigation(string navigationName)
    {
        if (_navigationsByName.TryGetValue(navigationName, out var navigation))
        {
            return navigation;
        }

        if (_skipNavigationsByName.TryGetValue(navigationName, out var skip))
        {
            return _skipCollections.GetOrAdd(skip, static s => new BoundNavigation(
                s.Name,
                s.TargetClrType,
                s.TargetClrType,
                IsCollection: true,
                IsOnDependent: false,
                IsRequired: false,
                s.InverseName,
                s.SourceKey,
                [.. s.JoinSourceKey.Select(static key => BoundNavigation.JoinPath + "." + key)],
                s,
                s.DeclaringClrType));
        }

        throw new InvalidOperationException(
            string.Format(CultureInfo.InvariantCulture, ExceptionMessages.NavigationNotFound, ClrType, navigationName));
    }

    /// <summary>
    /// What a query selects the entity's rows from instead of its table: the SQL of <c>ToSqlQuery</c> in parentheses, or
    /// the call of the table-valued function of <c>ToFunction</c>; <see langword="null"/> for a table or a view.
    /// </summary>
    public string? Source { get; }

    /// <summary>Whether the entity is mapped to a view and to no table.</summary>
    public bool IsView { get; }

    /// <summary>
    /// The table-valued function with parameters the entity is mapped to, which only a query that starts at the
    /// function's method on the context reads; <see langword="null"/> for any other entity.
    /// </summary>
    public string? FunctionWithParameters { get; }

    /// <summary>
    /// The name a navigation named <paramref name="name"/> in a string include path is found by: the entity's own, or that
    /// of a derived type with the type that declares it, as EF Core looks for it; <see langword="null"/> when there is none.
    /// </summary>
    public string? ResolveIncludedName(string name)
    {
        if (_navigationsByName.ContainsKey(name) || _skipNavigationsByName.ContainsKey(name))
        {
            return name;
        }

        return Navigations.FirstOrDefault(n => n.DeclaringClrType is not null && n.Name == name)?.PathName;
    }

    /// <summary>The navigation named <paramref name="navigationName"/> of the entity itself, or <see langword="null"/>.</summary>
    public BoundNavigation? FindNavigation(string navigationName)
        => _navigationsByName.TryGetValue(navigationName, out var navigation) ? navigation : null;

    /// <summary>The complex or owned object at <paramref name="path"/> in the entity's row, such as <c>Home</c>, or <see langword="null"/>.</summary>
    public BoundNested? FindNested(string path) => _nestedByPath.TryGetValue(path, out var nested) ? nested : null;

    /// <summary>
    /// The complex or owned object <paramref name="nested"/> as an entity of its own, over the same table: its
    /// properties named from it, such as <c>City</c>, which a projection of the object reads through its reader.
    /// </summary>
    public BoundEntity NestedView(BoundNested nested)
        => _nestedViews.GetOrAdd(nested, static (n, owner) =>
        {
            var relative = n.RelativeTo(n.Path);
            var properties = relative.AllProperties.ToArray();
            return new BoundEntity(
                n.ClrType,
                owner.Table,
                owner.Schema,
                properties,
                primaryKey: null,
                filterKeys: [],
                nested: relative.Children,
                presence: [.. relative.Presence.Select(p => properties.First(q => q.Name == p.Name))],
                isOwned: n.IsOwned);
        }, this);

    /// <summary>
    /// The struct property <paramref name="property"/>, stored in one column through a value converter, as an entity of
    /// its own over the same table: a projection of the struct reads it through the struct's reader, which reads a
    /// complex type from its columns instead.
    /// </summary>
    public BoundEntity ValueView(BoundProperty property)
        => _valueViews.GetOrAdd(
            property,
            static (p, owner) => new BoundEntity(p.ClrType, owner.Table, owner.Schema, [p with { Name = ValueName }], primaryKey: null, filterKeys: []),
            this);

    /// <summary>
    /// The object or collection <paramref name="json"/> stored as JSON as an entity of its own: an object reads its
    /// document's column, which its reader parses; a collection's elements are the rows <c>OPENJSON</c> reads, with a
    /// column for each property.
    /// </summary>
    public BoundEntity JsonView(BoundJson json)
        => _jsonViews.GetOrAdd(json, static (j, owner) =>
        {
            if (j.IsCollection)
            {
                return new BoundEntity(
                    j.ClrType,
                    owner.Table,
                    owner.Schema,
                    [.. j.Members.Select(static m => m with { ColumnName = BoundJson.ElementColumn(m), JsonPath = null })],
                    primaryKey: null,
                    filterKeys: []);
            }

            var document = j.Container with { Name = BoundJson.JsonName };
            return new BoundEntity(j.ClrType, owner.Table, owner.Schema, [document], primaryKey: null, filterKeys: [], presence: [document], isOwned: j.IsOwned);
        }, this);

    /// <summary>The many-to-many navigation named <paramref name="navigationName"/>, or <see langword="null"/>.</summary>
    public BoundSkipNavigation? FindSkipNavigation(string navigationName)
        => _skipNavigationsByName.TryGetValue(navigationName, out var navigation) ? navigation : null;

    /// <summary>
    /// The name that reads the entity's first key column, such as <c>$0.&lt;key&gt;</c>, whose null tells a left join's
    /// missing entity, as EF Core tests it.
    /// </summary>
    public const string KeyName = "<key>";

    /// <summary>The name of a property read through a cast to <paramref name="type"/>, such as <c>Dog:Color</c>.</summary>
    public static string QualifiedName(Type type, string propertyName) => type.Name + ":" + propertyName;

    /// <summary>Whether the entity maps a property named <paramref name="propertyName"/>.</summary>
    public bool HasProperty(string propertyName) => _propertiesByName.ContainsKey(propertyName);

    /// <exception cref="InvalidOperationException">The entity has no mapped property named <paramref name="propertyName"/>.</exception>
    /// <exception cref="NotSupportedException">Several types of the hierarchy have a property of that name.</exception>
    public BoundProperty GetProperty(string propertyName)
    {
        if (propertyName == KeyName)
        {
            return PrimaryKey is { Count: > 0 } key
                ? key[0]
                : throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.LeftJoinKeyless, ClrType));
        }

        if (!_propertiesByName.TryGetValue(propertyName, out var property))
        {
            throw new InvalidOperationException(
                string.Format(CultureInfo.InvariantCulture, ExceptionMessages.PropertyNotMapped, ClrType, propertyName));
        }

        return _ambiguousNames.Contains(propertyName)
            ? throw new NotSupportedException(
                string.Format(CultureInfo.InvariantCulture, ExceptionMessages.PropertyAmbiguousInHierarchy, ClrType, propertyName))
            : property;
    }

    /// <summary>
    /// Maps each property name to the ordinal of its column in a statement that selects <see cref="Properties"/>
    /// in order, or -1 when the model does not map the property. Cached per name list instance.
    /// </summary>
    public int[] GetOrdinals(IReadOnlyList<string> propertyNames)
    {
        ArgumentNullException.ThrowIfNull(propertyNames);

        return _ordinals.GetOrAdd(propertyNames, static (names, entity) => entity.MapOrdinals(names), this);
    }

    private int[] MapOrdinals(IReadOnlyList<string> propertyNames) => MapOrdinals(propertyNames, _propertiesByName);

    /// <summary>
    /// Maps the property names of the concrete type <paramref name="type"/>'s reader to the ordinals of their columns, as
    /// <see cref="GetOrdinals(IReadOnlyList{string})"/> does for the entity's own reader.
    /// </summary>
    public int[] GetOrdinals(IReadOnlyList<string> propertyNames, BoundConcreteType type)
    {
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(type);

        return _typeOrdinals.GetOrAdd((propertyNames, type), static (key, entity) => entity.MapOrdinals(key.Names, key.Type.Properties), this);
    }

    // A nested object's presence marker, such as "Home.<present>", maps to the column whose null tells it is missing, or
    // to AlwaysPresent for a required one; -1 when the model doesn't store the object in the entity's row.
    private int[] MapOrdinals(IReadOnlyList<string> propertyNames, IReadOnlyDictionary<string, BoundProperty> properties)
    {
        var ordinals = new int[propertyNames.Count];
        for (var i = 0; i < ordinals.Length; i++)
        {
            var name = propertyNames[i];
            if (name.EndsWith("." + BoundJson.JsonName, StringComparison.Ordinal))
            {
                // A JSON object or collection is read from its document, unless it is nested in another one.
                ordinals[i] = FindJson(name[..^(BoundJson.JsonName.Length + 1)]) is { } json && json.Path.IndexOf('.') < 0
                    ? IndexOf(json.Container)
                    : -1;
                continue;
            }

            if (name.EndsWith("." + BoundNested.PresentName, StringComparison.Ordinal))
            {
                ordinals[i] = FindNested(name[..^(BoundNested.PresentName.Length + 1)]) is not { } nested
                    ? -1
                    : nested.Presence.Count == 0 ? BoundNested.AlwaysPresent : IndexOf(_propertiesByName[nested.Presence[0].Name]);
                continue;
            }

            // A property read from a JSON document is no column of the row.
            ordinals[i] = properties.TryGetValue(name, out var property) && property.JsonPath is null && !NotLoaded.Contains(property)
                ? IndexOf(property)
                : -1;
        }

        return ordinals;
    }

    private int IndexOf(BoundProperty property)
        => _indexes.TryGetValue(property, out var index) ? index : throw new UnreachableException(property.Name);

    // Names lists are cached by instance, as the generated readers keep theirs.
    private sealed class NamesAndTypeComparer : IEqualityComparer<(IReadOnlyList<string> Names, BoundConcreteType Type)>
    {
        public static NamesAndTypeComparer Instance { get; } = new();

        public bool Equals((IReadOnlyList<string> Names, BoundConcreteType Type) x, (IReadOnlyList<string> Names, BoundConcreteType Type) y)
            => ReferenceEquals(x.Names, y.Names) && ReferenceEquals(x.Type, y.Type);

        public int GetHashCode((IReadOnlyList<string> Names, BoundConcreteType Type) obj)
            => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Names), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Type));
    }

    /// <summary>Binds <paramref name="template"/> against this entity, once per template instance.</summary>
    /// <summary>
    /// Binds a query filter, whose names can read through reference navigations, such as <c>Blog.IsDeleted</c>, as EF
    /// Core expands them: each is a property <see cref="BoundProperty.Through"/> the navigation. A required navigation is
    /// an inner join in EF Core, so a row whose target is missing or filtered out is filtered out too.
    /// </summary>
    /// <param name="template">The filter.</param>
    /// <param name="bind">Binds the target entity of a navigation.</param>
    public BoundPredicate BindFilter(PredicateTemplate template, Func<Type, BoundEntity> bind)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(bind);

        return _filters.GetOrAdd(template, t =>
        {
            var required = new List<BoundNavigation>();
            var bound = PredicateBinder.Bind(t, name => ResolveThrough(name, bind, required), ClrType);
            foreach (var navigation in required.Distinct())
            {
                bound = new BoundAnd(bound, new BoundNullCheck(ResolveThrough(navigation.Name, bind, required: null), IsNull: false));
            }

            return bound;
        });
    }

    // A property of the entity, or one read through its reference navigations; the navigation itself reads its target's key.
    private BoundProperty ResolveThrough(string name, Func<Type, BoundEntity> bind, List<BoundNavigation>? required)
    {
        if (HasProperty(name) || name == KeyName)
        {
            return GetProperty(name);
        }

        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (FindNavigation(dot < 0 ? name : name[..dot]) is not { IsCollection: false } navigation)
        {
            return GetProperty(name);
        }

        if (navigation.IsRequired)
        {
            required?.Add(navigation);
        }

        var target = bind(navigation.TargetClrType);
        var read = dot < 0
            ? target.PrimaryKey is { Count: > 0 } key ? key[0] : throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.LeftJoinKeyless, target.ClrType))
            : target.ResolveThrough(name[(dot + 1)..], bind, required: null);
        return read with { Name = name, IsNullable = true, Through = new BoundReference(navigation, target, read) };
    }

    public BoundPredicate BindPredicate(PredicateTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        return _predicates.GetOrAdd(template, static (t, entity) => PredicateBinder.Bind(t, entity), this);
    }

    /// <summary>Binds the computed value <paramref name="template"/> against this entity, once per template instance.</summary>
    public BoundValue BindValue(ValueTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        return _values.GetOrAdd(template, static (t, entity) => PredicateBinder.Bind(t, entity.GetProperty, entity.ClrType), this);
    }
}
