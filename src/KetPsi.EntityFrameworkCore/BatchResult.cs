using System.Runtime.ExceptionServices;

namespace KetPsi.EntityFrameworkCore;

/// <summary>The result of one query of a <see cref="QueryBatch"/>, available once the batch has run.</summary>
/// <typeparam name="T">The result's type: a list, an entity, a count.</typeparam>
public sealed class BatchResult<T>
{
    private T _value = default!;
    private ExceptionDispatchInfo? _error;

    internal BatchResult()
    {
    }

    /// <summary>Whether the batch has run and this result is set, to a value or to the exception its query threw.</summary>
    public bool IsCompleted { get; private set; }

    /// <summary>The query's result.</summary>
    /// <exception cref="InvalidOperationException">
    /// The batch hasn't run yet; or the query's terminal failed as it fails when the query runs alone, such as
    /// <c>First</c> of no rows or <c>Single</c> of several.
    /// </exception>
    public T Value
    {
        get
        {
            if (!IsCompleted)
            {
                throw new InvalidOperationException(ExceptionMessages.BatchNotExecuted);
            }

            _error?.Throw();
            return _value;
        }
    }

    internal void Complete(T value)
    {
        _value = value;
        IsCompleted = true;
    }

    internal void Fail(Exception exception)
    {
        _error = ExceptionDispatchInfo.Capture(exception);
        IsCompleted = true;
    }
}
