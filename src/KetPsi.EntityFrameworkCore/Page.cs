namespace KetPsi.EntityFrameworkCore;

/// <summary>One page of a query's results and how many results the whole query has, as <c>ToPageAsync</c> returns them.</summary>
/// <typeparam name="T">The type of the results.</typeparam>
public sealed class Page<T>
{
    /// <summary>Creates a page.</summary>
    /// <param name="items">The page's results.</param>
    /// <param name="pageNumber">The page's number, from 1.</param>
    /// <param name="pageSize">The most results a page holds.</param>
    /// <param name="totalCount">How many results the whole query has.</param>
    public Page(IReadOnlyList<T> items, int pageNumber, int pageSize, int totalCount)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(totalCount);

        Items = items;
        PageNumber = pageNumber;
        PageSize = pageSize;
        TotalCount = totalCount;
    }

    /// <summary>The page's results, in the query's order.</summary>
    public IReadOnlyList<T> Items { get; }

    /// <summary>The page's number, from 1.</summary>
    public int PageNumber { get; }

    /// <summary>The most results a page holds.</summary>
    public int PageSize { get; }

    /// <summary>How many results the whole query has.</summary>
    public int TotalCount { get; }

    /// <summary>How many pages the whole query fills.</summary>
    public int TotalPages => (int)((TotalCount + (long)PageSize - 1) / PageSize);

    /// <summary>Whether a page comes before this one.</summary>
    public bool HasPreviousPage => PageNumber > 1;

    /// <summary>Whether a page comes after this one.</summary>
    public bool HasNextPage => PageNumber < TotalPages;
}
