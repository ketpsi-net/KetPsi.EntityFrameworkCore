using KetPsi.EntityFrameworkCore.Infrastructure;

using KetPsi.EntityFrameworkCore.Binding;

namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// A join of another entity query, the inner one: on keys of both, or every pair of rows for a cross join. The joined
/// entity is read at the join path <c>"$0"</c> for the chain's first join, <c>"$1"</c> for the next, and so on, which
/// the paths after it start with, such as <c>"$0.Name"</c>.
/// </summary>
/// <param name="parent">The node before it.</param>
/// <param name="inner">The tail of the inner query: a root and its <c>Where</c> and tracking nodes.</param>
/// <param name="outerKeys">The paths of the outer key parts, which read the queried entity or an earlier join.</param>
/// <param name="innerKeys">The inner entity's key properties, one for each outer key part, in the same order.</param>
/// <param name="kind">How the rows combine; a left join keeps an outer row without a match, with the inner entity missing.</param>
/// <param name="innerEntity">
/// The inner entity, already bound, for one a CLR type can't name, such as a many-to-many join's property bag;
/// <see langword="null"/> to bind the inner root's type.
/// </param>
/// <param name="hiddenPath">The path of a join no operator reads, which takes no join number; <see langword="null"/> otherwise.</param>
/// <param name="through">
/// For a paged many-to-many navigation, the navigation whose join table the inner rows are joined through, inside the
/// derived table applied to each outer row: the inner keys are then the join table's.
/// </param>
internal sealed class JoinNode(
    QueryNode parent,
    QueryNode inner,
    IReadOnlyList<string> outerKeys,
    IReadOnlyList<string> innerKeys,
    JoinKind kind = JoinKind.Inner,
    BoundEntity? innerEntity = null,
    string? hiddenPath = null,
    BoundSkipNavigation? through = null)
    : QueryNode(parent)
{
    /// <summary>For a paged many-to-many navigation, the navigation whose join table the inner rows are joined through.</summary>
    public BoundSkipNavigation? Through { get; } = through;

    /// <summary>The prefix of the path of a join the query's own operators never read, such as a many-to-many's join table.</summary>
    public const string HiddenPrefix = "$m";

    public JoinKind Kind { get; } = kind;

    public BoundEntity? InnerEntity { get; } = innerEntity;

    /// <summary>
    /// The path of a join no operator reads, which takes no join number: a many-to-many's join table, which the join of
    /// its targets reads through. <see langword="null"/> for a numbered join.
    /// </summary>
    public string? HiddenPath { get; } = hiddenPath;

    /// <summary>
    /// The join of a many-to-many navigation's join entity to its target, the queried entity, on the target's key:
    /// its rows tell which parents each target belongs to.
    /// </summary>
    public static JoinNode ToJoinEntity(QueryNode parent, BoundSkipNavigation skip)
        => new(parent, new RootNode(skip.Join.ClrType), skip.TargetKey, skip.JoinTargetKey, JoinKind.Inner, skip.Join);

    /// <summary>The prefix of a join path.</summary>
    public const char PathPrefix = '$';

    public QueryNode Inner { get; } = inner;

    public IReadOnlyList<string> OuterKeys { get; } = outerKeys;

    public IReadOnlyList<string> InnerKeys { get; } = innerKeys;

    /// <summary>Whether a path is a join path itself, such as <c>"$0"</c>, rather than one that reads through it.</summary>
    public static bool IsJoinPath(string path) => path.Length > 1 && path[0] == PathPrefix && !path.Contains('.', StringComparison.Ordinal);
}
