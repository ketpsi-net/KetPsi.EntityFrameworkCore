using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Query;

namespace KetPsi.EntityFrameworkCore.Sql;

/// <summary>An entity and the navigations included from it, each leading to the included entity's own tree.</summary>
internal sealed class IncludeTree(BoundEntity entity)
{
    private readonly List<IncludeBranch> _branches = [];

    public BoundEntity Entity { get; } = entity;

    /// <summary>The included navigations, in the order they were first included.</summary>
    public IReadOnlyList<IncludeBranch> Branches => _branches;

    public bool HasCollections => _branches.Exists(static b => b.Navigation.IsCollection);

    /// <summary>
    /// The tree included below a navigation path, such as <c>"Blog"</c> for the includes after <c>Include(p =&gt; p.Blog)</c>;
    /// <c>""</c> is this tree. Returns <see langword="null"/> when nothing is included along the path.
    /// </summary>
    public IncludeTree? Find(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var tree = this;
        if (path.Length == 0)
        {
            return tree;
        }

        foreach (var name in path.Split('.'))
        {
            if (tree._branches.Find(b => b.Navigation.PathName == name) is not { } branch)
            {
                return null;
            }

            tree = branch.Target;
        }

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
    /// <returns>The tree, or <see langword="null"/> when the chain includes nothing.</returns>
    /// <exception cref="InvalidOperationException">A path names a navigation the entity does not have.</exception>
    /// <exception cref="NotSupportedException">A path names a many-to-many navigation.</exception>
    public static IncludeTree? FromChain(
        BoundEntity root, QueryNode tail, Func<Type, BoundEntity> bindEntity, Action<string, string>? reportInvalidPath = null)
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
        }

        // An owned collection loads with its owner, which takes the include path whether or not it includes anything.
        if (paths.Count == 0)
        {
            return root.Navigations.Any(static n => n.IsOwned) ? new IncludeTree(root) : null;
        }

        paths.Reverse();
        var tree = new IncludeTree(root);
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

    // A navigation's filter is set by the first include that has one; another one must be the same, as in EF Core.
    private IncludeTree GetOrAdd(string navigationName, Func<Type, BoundEntity> bindEntity, IncludeFilter? filter)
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

        var branch = new IncludeBranch(navigation, new IncludeTree(bindEntity(navigation.TargetClrType)), filter);
        _branches.Add(branch);
        return branch.Target;
    }
}

/// <summary>An included navigation, the tree of the entity it leads to, and its filter, if any.</summary>
internal sealed record IncludeBranch(BoundNavigation Navigation, IncludeTree Target, IncludeFilter? Filter = null);
