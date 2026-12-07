using System.Globalization;
using KetPsi.EntityFrameworkCore.Execution;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Query;

namespace KetPsi.EntityFrameworkCore;

/// <summary>
/// Queries that run together, in one round trip to the database: each query added returns a
/// <see cref="BatchResult{T}"/>, which is set when <see cref="ExecuteAsync"/> runs them.
/// </summary>
/// <remarks>
/// <para>
/// The statements of the queries KetPsi translated are sent in one command and read in the order they were added.
/// Each query's results are read, tracked and fixed up as if it ran alone; included and projected collections load
/// with one more statement each after the batch, as they need the keys the batch read. Queries KetPsi didn't
/// translate run alone, through EF Core, after the batch.
/// </para>
/// <para>
/// The statements run as written, with the connection's isolation level: in a transaction when the context has one,
/// otherwise each statement sees the data as it is when it runs.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var batch = db.CreateQueryBatch();
/// var count = batch.Count(db.Posts.Where(p => p.BlogId == id));
/// var latest = batch.ToList(db.Posts.Where(p => p.BlogId == id).OrderByDescending(p => p.Date).Take(10));
/// await batch.ExecuteAsync(cancellationToken);
/// return (count.Value, latest.Value);
/// </code>
/// </example>
public sealed class QueryBatch
{
    private readonly DbContext _context;
    private readonly List<Entry> _entries = [];
    private bool _executed;

    internal QueryBatch(DbContext context)
    {
        _context = context;
    }

    /// <summary>Adds <c>ToList</c> of <paramref name="query"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<List<T>> ToList<T>(IQueryable<T> query)
        => AddRows(query, rowLimit: null, static (rows, _) => rows, static (q, isAsync, ct) => isAsync ? q.ToListAsync(ct) : Task.FromResult(Enumerable.ToList(q)));

    /// <summary>Adds <c>ToArray</c> of <paramref name="query"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<T[]> ToArray<T>(IQueryable<T> query)
        => AddRows(query, rowLimit: null, static (rows, _) => rows.ToArray(), static (q, isAsync, ct) => isAsync ? q.ToArrayAsync(ct) : Task.FromResult(Enumerable.ToArray(q)));

    /// <summary>Adds <c>First</c> of <paramref name="query"/>; its value throws when the query has no results.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<T> First<T>(IQueryable<T> query)
        => AddRows(query, QueryRunner.FirstRowLimit, QueryRunner.FirstOf, static (q, isAsync, ct) => isAsync ? q.FirstAsync(ct) : Task.FromResult(Queryable.First(q)));

    /// <summary>Adds <c>FirstOrDefault</c> of <paramref name="query"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<T?> FirstOrDefault<T>(IQueryable<T> query)
        => AddRows(
            query,
            QueryRunner.FirstRowLimit,
            static (rows, _) => QueryRunner.FirstOrDefaultOf(rows),
            static (q, isAsync, ct) => isAsync ? q.FirstOrDefaultAsync(ct) : Task.FromResult(Queryable.FirstOrDefault(q)));

    /// <summary>Adds <c>Single</c> of <paramref name="query"/>; its value throws unless the query has one result.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<T> Single<T>(IQueryable<T> query)
        => AddRows(query, QueryRunner.SingleRowLimit, QueryRunner.SingleOf, static (q, isAsync, ct) => isAsync ? q.SingleAsync(ct) : Task.FromResult(Queryable.Single(q)));

    /// <summary>Adds <c>SingleOrDefault</c> of <paramref name="query"/>; its value throws when the query has several results.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<T?> SingleOrDefault<T>(IQueryable<T> query)
        => AddRows(
            query,
            QueryRunner.SingleRowLimit,
            QueryRunner.SingleOrDefaultOf,
            static (q, isAsync, ct) => isAsync ? q.SingleOrDefaultAsync(ct) : Task.FromResult(Queryable.SingleOrDefault(q)));

    /// <summary>Adds <c>Count</c> of <paramref name="query"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<int> Count<T>(IQueryable<T> query)
        => AddScalar(
            query,
            QueryTerminal.Count,
            aggregate: null,
            static value => Convert.ToInt32(value, CultureInfo.InvariantCulture),
            static (q, isAsync, ct) => isAsync ? q.CountAsync(ct) : Task.FromResult(Queryable.Count(q)));

    /// <summary>Adds <c>LongCount</c> of <paramref name="query"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<long> LongCount<T>(IQueryable<T> query)
        => AddScalar(
            query,
            QueryTerminal.LongCount,
            aggregate: null,
            static value => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            static (q, isAsync, ct) => isAsync ? q.LongCountAsync(ct) : Task.FromResult(Queryable.LongCount(q)));

    /// <summary>Adds <c>Any</c> of <paramref name="query"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<bool> Any<T>(IQueryable<T> query)
        => AddScalar(
            query,
            QueryTerminal.Any,
            aggregate: null,
            static value => Convert.ToBoolean(value, CultureInfo.InvariantCulture),
            static (q, isAsync, ct) => isAsync ? q.AnyAsync(ct) : Task.FromResult(Queryable.Any(q)));

    /// <summary>Adds <c>Min</c> of a query projected to one property, such as <c>Select(x =&gt; x.Price)</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<T> Min<T>(IQueryable<T> query)
        => AddAggregate<T, T>(query, AggregateFunction.Min, AggregateValueType.Column, static (q, isAsync, ct) => isAsync ? q.MinAsync(ct) : Task.FromResult(Queryable.Min(q)!));

    /// <summary>Adds <c>Max</c> of a query projected to one property, such as <c>Select(x =&gt; x.Price)</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<T> Max<T>(IQueryable<T> query)
        => AddAggregate<T, T>(query, AggregateFunction.Max, AggregateValueType.Column, static (q, isAsync, ct) => isAsync ? q.MaxAsync(ct) : Task.FromResult(Queryable.Max(q)!));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<int> Sum(IQueryable<int> query)
        => AddAggregate<int, int>(query, AggregateFunction.Sum, AggregateValueType.Int32, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<long> Sum(IQueryable<long> query)
        => AddAggregate<long, long>(query, AggregateFunction.Sum, AggregateValueType.Int64, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<decimal> Sum(IQueryable<decimal> query)
        => AddAggregate<decimal, decimal>(query, AggregateFunction.Sum, AggregateValueType.Decimal, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double> Sum(IQueryable<double> query)
        => AddAggregate<double, double>(query, AggregateFunction.Sum, AggregateValueType.Double, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; its value throws when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double> Average(IQueryable<int> query)
        => AddAggregate<int, double>(query, AggregateFunction.Average, AggregateValueType.Int32, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; its value throws when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double> Average(IQueryable<long> query)
        => AddAggregate<long, double>(query, AggregateFunction.Average, AggregateValueType.Int64, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; its value throws when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<decimal> Average(IQueryable<decimal> query)
        => AddAggregate<decimal, decimal>(query, AggregateFunction.Average, AggregateValueType.Decimal, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; its value throws when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double> Average(IQueryable<double> query)
        => AddAggregate<double, double>(query, AggregateFunction.Average, AggregateValueType.Double, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<int?> Sum(IQueryable<int?> query)
        => AddAggregate<int?, int?>(query, AggregateFunction.Sum, AggregateValueType.Int32, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<long?> Sum(IQueryable<long?> query)
        => AddAggregate<long?, long?>(query, AggregateFunction.Sum, AggregateValueType.Int64, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<decimal?> Sum(IQueryable<decimal?> query)
        => AddAggregate<decimal?, decimal?>(query, AggregateFunction.Sum, AggregateValueType.Decimal, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double?> Sum(IQueryable<double?> query)
        => AddAggregate<double?, double?>(query, AggregateFunction.Sum, AggregateValueType.Double, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<float> Sum(IQueryable<float> query)
        => AddAggregate<float, float>(query, AggregateFunction.Sum, AggregateValueType.Single, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Sum</c> of a query projected to one property.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<float?> Sum(IQueryable<float?> query)
        => AddAggregate<float?, float?>(query, AggregateFunction.Sum, AggregateValueType.Single, static (q, isAsync, ct) => isAsync ? q.SumAsync(ct) : Task.FromResult(Queryable.Sum(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; null when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double?> Average(IQueryable<int?> query)
        => AddAggregate<int?, double?>(query, AggregateFunction.Average, AggregateValueType.Int32, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; null when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double?> Average(IQueryable<long?> query)
        => AddAggregate<long?, double?>(query, AggregateFunction.Average, AggregateValueType.Int64, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; null when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<decimal?> Average(IQueryable<decimal?> query)
        => AddAggregate<decimal?, decimal?>(query, AggregateFunction.Average, AggregateValueType.Decimal, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; null when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<double?> Average(IQueryable<double?> query)
        => AddAggregate<double?, double?>(query, AggregateFunction.Average, AggregateValueType.Double, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; its value throws when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<float> Average(IQueryable<float> query)
        => AddAggregate<float, float>(query, AggregateFunction.Average, AggregateValueType.Single, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Adds <c>Average</c> of a query projected to one property; null when the query has no rows.</summary>
    /// <exception cref="ArgumentException"><paramref name="query"/> is a query of another context.</exception>
    public BatchResult<float?> Average(IQueryable<float?> query)
        => AddAggregate<float?, float?>(query, AggregateFunction.Average, AggregateValueType.Single, static (q, isAsync, ct) => isAsync ? q.AverageAsync(ct) : Task.FromResult(Queryable.Average(q)));

    /// <summary>Runs the batch's queries and sets their results.</summary>
    /// <exception cref="InvalidOperationException">The batch has already run.</exception>
    /// <exception cref="System.Data.Common.DbException">A statement failed; the results stay unset.</exception>
    public void Execute() => RunAsync(isAsync: false, CancellationToken.None).AsTask().GetAwaiter().GetResult();

    /// <summary>Runs the batch's queries, asynchronously, and sets their results.</summary>
    /// <exception cref="InvalidOperationException">The batch has already run.</exception>
    /// <exception cref="System.Data.Common.DbException">A statement failed; the results stay unset.</exception>
    public Task ExecuteAsync(CancellationToken cancellationToken = default) => RunAsync(isAsync: true, cancellationToken).AsTask();

    /// <summary>Reads one page of <paramref name="source"/> and counts its results in one round trip.</summary>
    internal static async ValueTask<Page<T>> ReadPageAsync<T>(
        IQueryable<T> source, int pageNumber, int pageSize, bool isAsync, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        var skip = (long)(pageNumber - 1) * pageSize;
        if (skip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumber), pageNumber, ExceptionMessages.PageOutOfRange);
        }

        if (AsKetPsi(source) is not { } query)
        {
            // A query KetPsi didn't translate runs through EF Core: the count, then the page.
            var paged = Queryable.Take(Queryable.Skip(source, (int)skip), pageSize);
            var total = isAsync ? await source.CountAsync(cancellationToken).ConfigureAwait(false) : Queryable.Count(source);
            var rows = isAsync ? await paged.ToListAsync(cancellationToken).ConfigureAwait(false) : Enumerable.ToList(paged);
            return new Page<T>(rows, pageNumber, pageSize, total);
        }

        var batch = new QueryBatch(query.Context);
        var count = batch.Count(query);
        var items = batch.ToList(query.Continue(new TakeNode(new SkipNode(query.Tail, (int)skip), pageSize)));
        await batch.RunAsync(isAsync, cancellationToken).ConfigureAwait(false);
        return new Page<T>(items.Value, pageNumber, pageSize, count.Value);
    }

    private BatchResult<TResult> AddRows<T, TResult>(
        IQueryable<T> query,
        int? rowLimit,
        Func<List<T>, bool, TResult> finish,
        Func<IQueryable<T>, bool, CancellationToken, Task<TResult>> alone)
        => Add(query, q => q.PrepareList(rowLimit), finish, alone);

    private BatchResult<TResult> AddScalar<T, TResult>(
        IQueryable<T> query,
        QueryTerminal terminal,
        SqlAggregate? aggregate,
        Func<object?, TResult> convert,
        Func<IQueryable<T>, bool, CancellationToken, Task<TResult>> alone)
        => Add(query, q => QueryRunner.PrepareScalar(q.Context, q.Tail, terminal, aggregate), (value, _) => convert(value), alone);

    private BatchResult<TResult> AddAggregate<T, TResult>(
        IQueryable<T> query,
        AggregateFunction function,
        AggregateValueType valueType,
        Func<IQueryable<T>, bool, CancellationToken, Task<TResult>> alone)
        => AddScalar(
            query,
            QueryTerminal.Aggregate,
            new SqlAggregate(function, PropertyName: null, valueType),
            static value => AggregateExecutor.Convert<TResult>(value, QueryRunner.EfCoreMajorVersion),
            alone);

    private BatchResult<TResult> Add<T, TSource, TResult>(
        IQueryable<T> query,
        Func<IKetPsiQuery<T>, PreparedQuery<TSource>> prepare,
        Func<TSource, bool, TResult> finish,
        Func<IQueryable<T>, bool, CancellationToken, Task<TResult>> alone)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_executed)
        {
            throw new InvalidOperationException(ExceptionMessages.BatchAlreadyExecuted);
        }

        var ketPsi = AsKetPsi(query);
        if (ketPsi is not null && !ReferenceEquals(ketPsi.Context, _context))
        {
            throw new ArgumentException(ExceptionMessages.BatchOtherContext, nameof(query));
        }

        var result = new BatchResult<TResult>();
        _entries.Add(ketPsi is null
            ? new AloneEntry<T, TResult>(query, alone, result)
            : new BatchedEntry<T, TSource, TResult>(ketPsi, prepare, finish, result));
        return result;
    }

    private async ValueTask RunAsync(bool isAsync, CancellationToken cancellationToken)
    {
        if (_executed)
        {
            throw new InvalidOperationException(ExceptionMessages.BatchAlreadyExecuted);
        }

        _executed = true;
        var statements = new List<SqlStatement>(_entries.Count);
        foreach (var entry in _entries)
        {
            if (entry.Prepare() is { } statement)
            {
                statements.Add(statement);
            }
        }

        if (statements.Count > 0)
        {
            var dialect = SqlDialects.Resolve(_context.Database.ProviderName);
            await StatementBatch.ExecuteAsync(_context, dialect, statements, isAsync, cancellationToken).ConfigureAwait(false);
        }

        foreach (var entry in _entries)
        {
            await entry.RunAsync(isAsync, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The query as KetPsi runs it, or <see langword="null"/> for a query KetPsi didn't translate. A <c>DbSet</c> on its
    /// own is a query of its entities when the generated code registered their type.
    /// </summary>
    private static IKetPsiQuery<T>? AsKetPsi<T>(IQueryable<T> query)
    {
        if (query is IKetPsiQuery<T> ketPsi)
        {
            return ketPsi;
        }

        if (query is IInfrastructure<IServiceProvider> set
            && query.Expression is EntityQueryRootExpression { EntityType.HasSharedClrType: false }
            && EntityReaders.CreateQuery(typeof(T), set.GetService<ICurrentDbContext>().Context) is IKetPsiQuery<T> fromSet)
        {
            return fromSet;
        }

        return null;
    }

    private abstract class Entry
    {
        /// <summary>Prepares the query and returns the statement the batch sends for it, or <see langword="null"/> when it runs alone.</summary>
        public abstract SqlStatement? Prepare();

        /// <summary>Reads the query's results, from the batch or running it alone, and sets its result.</summary>
        public abstract ValueTask RunAsync(bool isAsync, CancellationToken cancellationToken);
    }

    private sealed class BatchedEntry<T, TSource, TResult>(
        IKetPsiQuery<T> query,
        Func<IKetPsiQuery<T>, PreparedQuery<TSource>> prepare,
        Func<TSource, bool, TResult> finish,
        BatchResult<TResult> result) : Entry
    {
        private PreparedQuery<TSource>? _prepared;

        public override SqlStatement? Prepare() => (_prepared = prepare(query)).Statement;

        public override async ValueTask RunAsync(bool isAsync, CancellationToken cancellationToken)
        {
            var source = await _prepared!.RunAsync(isAsync, cancellationToken).ConfigureAwait(false);
            TResult value;
            try
            {
                value = finish(source, isAsync);
            }
            catch (InvalidOperationException exception)
            {
                result.Fail(exception);
                return;
            }

            result.Complete(value);
        }
    }

    private sealed class AloneEntry<T, TResult>(
        IQueryable<T> query, Func<IQueryable<T>, bool, CancellationToken, Task<TResult>> run, BatchResult<TResult> result) : Entry
    {
        public override SqlStatement? Prepare() => null;

        public override async ValueTask RunAsync(bool isAsync, CancellationToken cancellationToken)
        {
            TResult value;
            try
            {
                value = await run(query, isAsync, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException exception)
            {
                result.Fail(exception);
                return;
            }

            result.Complete(value);
        }
    }
}
