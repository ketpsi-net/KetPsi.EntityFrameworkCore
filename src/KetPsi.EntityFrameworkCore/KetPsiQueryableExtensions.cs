using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore;

/// <summary>Query operators and query batches added by KetPsi.EntityFrameworkCore.</summary>
public static class KetPsiQueryableExtensions
{
    /// <summary>
    /// Filters the query with <paramref name="predicate"/> only when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <remarks>
    /// KetPsi.EntityFrameworkCore.Generator translates the predicate at build time. Without the generator, this
    /// is <c>condition ? source.Where(predicate) : source</c>, so queries keep working on plain EF Core.
    /// </remarks>
    public static IQueryable<T> WhereIf<T>(this IQueryable<T> source, bool condition, Expression<Func<T, bool>> predicate)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(predicate);

        return condition ? source.Where(predicate) : source;
    }

    /// <summary>
    /// Reads page <paramref name="pageNumber"/> of the query, <paramref name="pageSize"/> results at most, and counts
    /// the query's results, in one round trip.
    /// </summary>
    /// <remarks>
    /// Order the query first, as for <c>Skip</c> and <c>Take</c>. A query KetPsi didn't translate runs through EF Core,
    /// as two queries.
    /// </remarks>
    /// <param name="source">The query.</param>
    /// <param name="pageNumber">The page to read, from 1.</param>
    /// <param name="pageSize">The most results a page holds, from 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageNumber"/> or <paramref name="pageSize"/> is less than 1, or the page starts past <see cref="int.MaxValue"/> results.</exception>
    public static Page<T> ToPage<T>(this IQueryable<T> source, int pageNumber, int pageSize)
        => QueryBatch.ReadPageAsync(source, pageNumber, pageSize, isAsync: false, CancellationToken.None).AsTask().GetAwaiter().GetResult();

    /// <summary>The async form of <see cref="ToPage{T}(IQueryable{T}, int, int)"/>.</summary>
    /// <param name="source">The query.</param>
    /// <param name="pageNumber">The page to read, from 1.</param>
    /// <param name="pageSize">The most results a page holds, from 1.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageNumber"/> or <paramref name="pageSize"/> is less than 1, or the page starts past <see cref="int.MaxValue"/> results.</exception>
    public static Task<Page<T>> ToPageAsync<T>(this IQueryable<T> source, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
        => QueryBatch.ReadPageAsync(source, pageNumber, pageSize, isAsync: true, cancellationToken).AsTask();

    /// <summary>
    /// Creates a batch of queries that run together, in one round trip: add queries to it, then run them with
    /// <see cref="QueryBatch.ExecuteAsync"/>.
    /// </summary>
    /// <param name="context">The context whose queries the batch runs.</param>
    public static QueryBatch CreateQueryBatch(this DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return new QueryBatch(context);
    }
}
