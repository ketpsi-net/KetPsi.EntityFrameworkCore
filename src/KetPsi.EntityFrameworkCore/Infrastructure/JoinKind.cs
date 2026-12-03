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
    /// an outer row without a match is kept once, with the joined entity missing.
    /// </summary>
    Left,

    /// <summary><c>CROSS JOIN</c>: <c>SelectMany</c> of another set; every pair of rows, with no keys.</summary>
    Cross,
}
