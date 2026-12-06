using KetPsi.EntityFrameworkCore.Sql;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// A query ready to run: the statement it sends first, which a batch can send with others, and how it reads its
/// results, from that statement and any it sends after it, such as included collections.
/// </summary>
internal sealed class PreparedQuery<TResult>(SqlStatement statement, Func<bool, CancellationToken, ValueTask<TResult>> run)
{
    /// <summary>The statement the query sends first.</summary>
    public SqlStatement Statement { get; } = statement;

    /// <summary>Runs the query, synchronously or not, and returns its result.</summary>
    public ValueTask<TResult> RunAsync(bool isAsync, CancellationToken cancellationToken) => run(isAsync, cancellationToken);

    /// <summary>Runs the query synchronously.</summary>
    public TResult Run() => run(false, CancellationToken.None).AsTask().GetAwaiter().GetResult();
}
