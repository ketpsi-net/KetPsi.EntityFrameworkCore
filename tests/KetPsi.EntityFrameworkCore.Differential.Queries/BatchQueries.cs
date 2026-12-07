// Query batches and pages: several queries in one round trip through KetPsi, and each one alone through stock EF Core,
// which runs a batch's queries one after another. Results, exceptions and the change tracker must match.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object PageOfBlogs(DiffDb db, int pageNumber, int pageSize)
        => Describe(db.Blogs.AsNoTracking().OrderBy(b => b.Id).ToPage(pageNumber, pageSize));

    public static async Task<object> PageOfBlogsAsync(DiffDb db, int pageNumber, int pageSize)
        => Describe(await db.Blogs.AsNoTracking().Where(b => b.Rating > 1).OrderByDescending(b => b.Rating).ThenBy(b => b.Id).ToPageAsync(pageNumber, pageSize));

    public static async Task<object> PageOfProjectedPosts(DiffDb db, int pageNumber)
        => Describe(await db.Posts.OrderBy(p => p.Title).ThenBy(p => p.Id).Select(p => new { p.Id, p.Title, Blog = p.Blog.Name }).ToPageAsync(pageNumber, 2));

    public static object PageTracked(DiffDb db) => Describe(db.Blogs.Include(b => b.Posts).OrderBy(b => b.Id).ToPage(1, 2));

    public static async Task<object> BatchOfTerminals(DiffDb db, int rating)
    {
        var batch = db.CreateQueryBatch();
        var count = batch.Count(db.Blogs.Where(b => b.Rating >= rating));
        var longCount = batch.LongCount(db.Posts);
        var any = batch.Any(db.Blogs.Where(b => b.Rating > 100));
        var names = batch.ToList(db.Blogs.Where(b => b.Rating >= rating).OrderBy(b => b.Name).Select(b => b.Name));
        var titles = batch.ToArray(db.Posts.OrderBy(p => p.Id).Select(p => p.Title));
        var first = batch.FirstOrDefault(db.Blogs.AsNoTracking().OrderBy(b => b.Id).Where(b => b.Rating >= rating));
        var none = batch.FirstOrDefault(db.Blogs.AsNoTracking().Where(b => b.Rating > 100));
        var total = batch.Sum(db.Blogs.Select(b => b.Rating));
        var price = batch.Sum(db.Blogs.Select(b => b.Price));
        var top = batch.Max(db.Blogs.Select(b => b.Rating));
        var low = batch.Min(db.Blogs.Select(b => b.Name));
        var average = batch.Average(db.Blogs.Select(b => b.Rating));
        await batch.ExecuteAsync();
        return new
        {
            Count = count.Value,
            LongCount = longCount.Value,
            Any = any.Value,
            Names = names.Value,
            Titles = titles.Value,
            First = first.Value,
            None = none.Value,
            Total = total.Value,
            Price = price.Value,
            Top = top.Value,
            Low = low.Value,
            Average = average.Value,
        };
    }

    // Tracked entities read by two queries of one batch are one instance, as when the queries run one after the other.
    public static object BatchTracked(DiffDb db, int id)
    {
        var batch = db.CreateQueryBatch();
        var single = batch.Single(db.Blogs.Where(b => b.Id == id));
        var withPosts = batch.ToList(db.Blogs.Include(b => b.Posts).Where(b => b.Id <= id));
        var posts = batch.ToList(db.Posts.Where(p => p.BlogId == id));
        batch.Execute();
        return new { Single = single.Value, WithPosts = withPosts.Value, Posts = posts.Value };
    }

    public static async Task<object> BatchWithCollections(DiffDb db)
    {
        var batch = db.CreateQueryBatch();
        var blogs = batch.ToList(db.Blogs.AsNoTracking().OrderBy(b => b.Id).Select(b => new { b.Id, Titles = b.Posts.Select(p => p.Title).ToList() }));
        var customers = batch.ToList(db.Customers.AsNoTracking().OrderBy(c => c.Id));
        var count = batch.Count(db.Customers.Where(c => c.Phones.Any()));
        await batch.ExecuteAsync();
        return new { Blogs = blogs.Value, Customers = customers.Value, Count = count.Value };
    }

    public static object BatchFirstOfNone(DiffDb db)
    {
        var batch = db.CreateQueryBatch();
        var first = batch.First(db.Blogs.AsNoTracking().Where(b => b.Rating > 100));
        var count = batch.Count(db.Blogs);
        batch.Execute();
        return count.Value + ":" + first.Value.Name;
    }

    public static async Task<object> BatchSingleOfMany(DiffDb db)
    {
        var batch = db.CreateQueryBatch();
        var single = batch.SingleOrDefault(db.Blogs.AsNoTracking());
        await batch.ExecuteAsync();
        return single.Value!;
    }

    public static async Task<object> BatchAverageOfNone(DiffDb db)
    {
        var batch = db.CreateQueryBatch();
        var average = batch.Average(db.Blogs.Where(b => b.Rating > 100).Select(b => b.Price));
        await batch.ExecuteAsync();
        return average.Value;
    }

    public static async Task<object> BatchOfNullableAggregates(DiffDb db, int rating)
    {
        var batch = db.CreateQueryBatch();
        var views = batch.Sum(db.Blogs.Where(b => b.Rating >= rating).Select(b => b.Views));
        var averageViews = batch.Average(db.Blogs.Where(b => b.Rating >= rating).Select(b => b.Views));
        var cost = batch.Sum(db.Gadgets.Select(g => g.Cost));
        var averageCost = batch.Average(db.Gadgets.Where(g => g.Price > 1000m).Select(g => g.Cost));
        var discount = batch.Average(db.Gadgets.Select(g => g.Discount));
        await batch.ExecuteAsync();
        return new { Views = views.Value, AverageViews = averageViews.Value, Cost = cost.Value, AverageCost = averageCost.Value, Discount = discount.Value };
    }

    private static object Describe<T>(Page<T> page)
        => new { page.Items, page.PageNumber, page.PageSize, page.TotalCount, page.TotalPages, page.HasPreviousPage, page.HasNextPage };
}
