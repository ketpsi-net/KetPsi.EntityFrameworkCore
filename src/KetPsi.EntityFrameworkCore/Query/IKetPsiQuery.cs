using KetPsi.EntityFrameworkCore.Execution;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// A query KetPsi runs, of entities or of projected values, seen from code that doesn't constrain its element type,
/// such as a query batch.
/// </summary>
internal interface IKetPsiQuery<T> : IQueryable<T>
{
    DbContext Context { get; }

    QueryNode Tail { get; }

    /// <summary>Returns the same query with its chain ending at <paramref name="tail"/>.</summary>
    IKetPsiQuery<T> Continue(QueryNode tail);

    /// <summary>Prepares reading the query's results, at most <paramref name="rowLimit"/> of them.</summary>
    PreparedQuery<List<T>> PrepareList(int? rowLimit);
}
