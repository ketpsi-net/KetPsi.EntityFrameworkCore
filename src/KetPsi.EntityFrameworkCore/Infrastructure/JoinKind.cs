using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure;

/// <summary>How a joined query's rows combine with the outer query's, as EF Core translates each form.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum JoinKind
{
    /// <summary>
    /// <c>INNER JOIN</c>: <c>Join</c>, <c>GroupJoin</c> followed by <c>SelectMany</c>, and <c>SelectMany</c> over a
    /// collection navigation; only the outer rows with a match are kept.
    /// </summary>
    Inner,

    /// <summary>
    /// <c>LEFT JOIN</c>: <c>GroupJoin</c> followed by <c>SelectMany</c> of <c>DefaultIfEmpty()</c>, and <c>LeftJoin</c>;
    /// an outer row without a match is kept once, with the joined entity missing. Without keys, the <c>DefaultIfEmpty()</c>
    /// of another set, whose conditions can read the outer row.
    /// </summary>
    Left,

    /// <summary>
    /// <c>CROSS JOIN</c>: <c>SelectMany</c> of another set; every pair of rows, with no keys, unless a condition of the
    /// set reads the outer row.
    /// </summary>
    Cross,

    /// <summary>
    /// <c>RightJoin</c>: an inner row without a match is kept once, with the outer entity missing. The outer query is the
    /// joined one, filtered before the join as EF Core 11 does.
    /// </summary>
    Right,
}
