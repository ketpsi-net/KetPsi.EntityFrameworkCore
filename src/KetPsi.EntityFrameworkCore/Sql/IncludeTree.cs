using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Query;

namespace KetPsi.EntityFrameworkCore.Sql;

/// <summary>
/// An entity and the navigations included from it, each leading to the included entity's own tree. Unless the query
/// calls <c>IgnoreAutoIncludes()</c>, each entity also includes the navigations the model configures with
/// <c>AutoInclude()</c>, as in EF Core.
/// </summary>
internal sealed class IncludeTree(BoundEntity entity)
{
    private readonly List<IncludeBranch> _branches = [];

    // Binds the target of an auto-included navigation; null when the query ignores them.
    private Func<Type, BoundEntity>? _autoIncludes;

    // The trees of entities a projection reads that this tree doesn't include, by path, with their auto-includes.
    private Dictionary<string, IncludeTree?>? _projected;

    public BoundEntity Entity { get; } = entity;

    /// <summary>The included navigations, in the order they were first included.</summary>
    public IReadOnlyList<IncludeBranch> Branches => _branches;

    public bool HasCollections => _branches.Exists(static b => b.Navigation.IsCollection);

    /// <summary>
    /// The tree included below a navigation path, such as <c>"Blog"</c> for the includes after <c>Include(p =&gt; p.Blog)</c>;
    /// <c>""</c> is this tree. Returns <see langword="null"/> when nothing is included along the path. An entity that a
    /// projection reads along a path this tree doesn't include, such as <c>p.Blog</c>, gets the navigations its
    /// type auto-includes, without them being included here.
    /// </summary>
    public IncludeTree? Find(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var tree = this;
        if (path.Length == 0)
        {
            return tree;
        }

        var names = path.Split('.');
        for (var i = 0; i < names.Length; i++)
        {
            if (tree._branches.Find(b => b.Navigation.PathName == names[i]) is not { } branch)
            {
                return _autoIncludes is null ? null : Projected(path, tree.Entity, names.AsSpan(i));
            }

            tree = branch.Target;
        }

        return tree;
    }

    // The auto-includes of the entity at the end of a path through navigations; null when it has none, or the path
    // is not one, such as that of a joined query.
    private IncludeTree? Projected(string path, BoundEntity entity, ReadOnlySpan<string> names)
    {
        _projected ??= new(StringComparer.Ordinal);
        if (_projected.TryGetValue(path, out var cached))
        {
            return cached;
        }

        IncludeTree? tree = null;
        foreach (var name in names)
        {
            if (entity.ResolveIncludedName(name) != name)
            {
                _projected[path] = null;
                return null;
            }

            entity = _autoIncludes!(entity.GetNavigation(name).TargetClrType);
        }

        if (entity.AutoIncludedNames.Count > 0)
        {
            tree = new IncludeTree(entity) { _autoIncludes = _autoIncludes };
            tree.AddAutoIncludes([], []);
        }

        _projected[path] = tree;
        return tree;
    }

    /// <summary>
    /// Merges the include paths of a chain into one tree, as EF Core does: repeating a path, or a prefix of one,
    /// includes it once.
    /// </summary>
    /// <param name="root">The queried entity.</param>
    /// <param name="tail">The last node of the chain.</param>
    /// <param name="bindEntity">Binds the target entity of a navigation.</param>
    /// <param name="reportInvalidPath">
    /// Reports a name of a string path that is no navigation, with the path, as EF Core's <c>InvalidIncludePathError</c>
    /// warning does; the rest of the path is then ignored. Without it, such a name throws.
    /// </param>
    /// <param name="autoIncludes">
    /// Whether the query includes the navigations the model configures with <c>AutoInclude()</c>, unless the chain
    /// calls <c>IgnoreAutoIncludes()</c>; <c>ExecuteDelete</c> and <c>ExecuteUpdate</c> include none.
    /// </param>
    /// <param name="projectedPaths">
    /// The paths of the entities a projection reads, whose auto-includes the tree finds even when the chain includes
    /// nothing.
    /// </param>
    /// <returns>The tree, or <see langword="null"/> when the chain includes nothing.</returns>
    /// <exception cref="InvalidOperationException">
    /// A path names a navigation the entity does not have, or the auto-included navigations form a cycle.
    /// </exception>
    /// <exception cref="NotSupportedException">A path names a many-to-many navigation.</exception>
    public static IncludeTree? FromChain(
        BoundEntity root,
        QueryNode tail,
        Func<Type, BoundEntity> bindEntity,
        Action<string, string>? reportInvalidPath = null,
        bool autoIncludes = false,
        IReadOnlyList<string>? projectedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(tail);
        ArgumentNullException.ThrowIfNull(bindEntity);

        var paths = new List<(IReadOnlyList<string> Path, IncludeFilter? Filter, string? Text)>();
        for (var node = tail; node is not null; node = node.Parent)
        {
            if (node is IncludeNode include)
            {
                paths.Add((include.Path, include.Filter, include.IsStringPath ? string.Join(".", include.Path) : null));
            }
            else if (node is IgnoreAutoIncludesNode)
            {
                autoIncludes = false;
            }
        }

        // The navigations the root auto-includes come first, then the ones the query includes, as in EF Core.
        var tree = new IncludeTree(root) { _autoIncludes = autoIncludes ? bindEntity : null };
        tree.AddAutoIncludes([], []);

        // An owned collection loads with its owner, which takes the include path whether or not it includes anything.
        if (paths.Count == 0)
        {
            return tree._branches.Count > 0
                || root.Navigations.Any(static n => n.IsOwned)
                || (projectedPaths?.Any(path => path.Length > 0 && tree.Find(path) is not null) ?? false)
                    ? tree
                    : null;
        }

        paths.Reverse();
        foreach (var (path, filter, text) in paths)
        {
            var current = tree;
            for (var i = 0; i < path.Count; i++)
            {
                var name = text is null ? path[i] : current.Entity.ResolveIncludedName(path[i]);
                if (name is null)
                {
                    if (reportInvalidPath is null)
                    {
                        throw new InvalidOperationException(string.Format(
                            System.Globalization.CultureInfo.InvariantCulture, ExceptionMessages.IncludeStringPathNotFound, path[i], text));
                    }

                    reportInvalidPath(text!, path[i]);
                    break;
                }

                current = current.GetOrAdd(name, bindEntity, i == path.Count - 1 ? filter : null);
            }
        }

        return tree;
    }

    /// <summary>
    /// Throws when a navigation is included and then its inverse right after it, which EF Core rejects in no-tracking
    /// queries: without identity resolution, the entities could not point back at each other.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tree includes a navigation and then its inverse.</exception>
    public void EnsureNoCycle()
    {
        foreach (var branch in _branches)
        {
            if (branch.Navigation.InverseName is { } inverse && branch.Target._branches.Exists(b => b.Navigation.Name == inverse))
            {
                throw new InvalidOperationException(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture, ExceptionMessages.IncludeWithCycle, branch.Navigation.Name, inverse));
            }

            branch.Target.EnsureNoCycle();
        }
    }

    /// <summary>
    /// Drops each reference navigation included right after its inverse, with what is included after it, as EF Core
    /// ignores it in queries that track or resolve identities, where fix-up sets it anyway; a collection included back
    /// loads, as in EF Core. <paramref name="report"/> reports each one first, as EF Core's
    /// <c>NavigationBaseIncludeIgnored</c> warning, an error by default.
    /// </summary>
    /// <param name="report">Reports the navigation, declared on the entity it is included from.</param>
    public void IgnoreWalkBacks(Action<BoundEntity, BoundNavigation> report)
    {
        ArgumentNullException.ThrowIfNull(report);

        foreach (var branch in _branches)
        {
            var target = branch.Target;
            if (branch.Navigation.InverseName is { } inverse
                && target._branches.FindIndex(b => b.Navigation.Name == inverse && !b.Navigation.IsCollection) is var index and >= 0)
            {
                report(target.Entity, target._branches[index].Navigation);
                target._branches.RemoveAt(index);
            }

            target.IgnoreWalkBacks(report);
        }
    }

    /// <summary>
    /// Includes the navigations the entity auto-includes, and theirs in turn; throws when they lead back to an entity
    /// on the way, as EF Core does.
    /// </summary>
    /// <param name="visited">The entities on the way, which auto-include the navigations of <paramref name="chain"/>.</param>
    /// <param name="chain">The auto-included navigations on the way, as EF Core names them in its message.</param>
    private void AddAutoIncludes(HashSet<Type> visited, List<string> chain)
    {
        if (_autoIncludes is null || Entity.AutoIncludedNames.Count == 0)
        {
            return;
        }

        if (!visited.Add(Entity.ClrType))
        {
            throw new InvalidOperationException(string.Format(
                System.Globalization.CultureInfo.InvariantCulture, ExceptionMessages.AutoIncludeNavigationCycle, string.Join(", ", chain)));
        }

        foreach (var name in Entity.AutoIncludedNames)
        {
            var navigation = Entity.GetNavigation(name);
            chain.Add("'" + (navigation.DeclaringClrType ?? Entity.ClrType).Name + "." + navigation.Name + "'");
            GetOrAdd(name, _autoIncludes, filter: null, visited, chain);
            chain.RemoveAt(chain.Count - 1);
        }

        visited.Remove(Entity.ClrType);
    }

    // A navigation's filter is set by the first include that has one; another one must be the same, as in EF Core. A
    // new branch's entity gets its auto-includes.
    private IncludeTree GetOrAdd(
        string navigationName, Func<Type, BoundEntity> bindEntity, IncludeFilter? filter, HashSet<Type>? visited = null, List<string>? chain = null)
    {
        var navigation = Entity.GetNavigation(navigationName);
        var index = _branches.FindIndex(b => ReferenceEquals(b.Navigation, navigation));
        if (index >= 0)
        {
            var existing = _branches[index];
            if (filter is not null)
            {
                if (existing.Filter is { } current && !current.IsSameAs(filter))
                {
                    throw new InvalidOperationException(string.Format(
                        System.Globalization.CultureInfo.InvariantCulture, ExceptionMessages.MultipleIncludeFilters, filter.Text, current.Text));
                }

                _branches[index] = existing with { Filter = filter };
            }

            return existing.Target;
        }

        if (filter is not null && !navigation.IsCollection)
        {
            throw new InvalidOperationException(string.Format(
                System.Globalization.CultureInfo.InvariantCulture, ExceptionMessages.IncludeFilterOnReference, Entity.ClrType, navigationName));
        }

        var branch = new IncludeBranch(navigation, new IncludeTree(bindEntity(navigation.TargetClrType)) { _autoIncludes = _autoIncludes }, filter);
        _branches.Add(branch);
        branch.Target.AddAutoIncludes(visited ?? [], chain ?? []);
        return branch.Target;
    }
}

/// <summary>An included navigation, the tree of the entity it leads to, and its filter, if any.</summary>
internal sealed record IncludeBranch(BoundNavigation Navigation, IncludeTree Target, IncludeFilter? Filter = null);
