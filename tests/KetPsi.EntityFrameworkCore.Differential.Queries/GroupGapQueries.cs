// GroupBy after operators on a projection, element selectors after Select, entity, enum, converted and complex keys,
// rows of a group read by position, and predicates and aggregates of groups that read the key, navigations and
// collections.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object GroupAfterProjectedWhere(DiffDb db, int blogId)
        => db.Posts.Select(p => new { p.BlogId, p.Title }).Where(x => x.BlogId > blogId).GroupBy(x => x.BlogId)
            .Select(g => new { g.Key, Count = g.Count() }).OrderBy(x => x.Key).ToList();

    public static object GroupAfterProjectedOrder(DiffDb db)
        => db.Posts.Select(p => new { p.BlogId, p.Id }).OrderBy(x => x.Id).GroupBy(x => x.BlogId)
            .Select(g => new { g.Key, Max = g.Max(x => x.Id) }).OrderBy(x => x.Key).ToList();

    public static object GroupProjectedElements(DiffDb db)
        => db.Posts.Select(p => new { p.BlogId, p.Id }).GroupBy(x => x.BlogId, x => x.Id)
            .Select(g => new { g.Key, Max = g.Max(), Sum = g.Sum() }).OrderBy(x => x.Key).ToList();

    public static object GroupLastTitles(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Last = g.OrderBy(p => p.Id).Select(p => p.Title).Last() }).OrderBy(x => x.Key).ToList();

    public static object GroupLastOrDefault(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Last = g.OrderBy(p => p.Id).LastOrDefault() }).OrderBy(x => x.Key).ToList();

    public static object GroupTopTwo(DiffDb db)
        => db.Posts.AsNoTracking().GroupBy(p => p.BlogId).Select(g => new { g.Key, Top = g.OrderBy(p => p.Id).Skip(1).Take(2).ToList() }).OrderBy(x => x.Key).ToList();

    public static object GroupElementAt(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Second = g.OrderBy(p => p.Id).Select(p => p.Title).ElementAtOrDefault(1) }).OrderBy(x => x.Key).ToList();

    public static object GroupSelectedRows(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId, p => p.Title).Select(g => new { g.Key, Titles = g.OrderBy(t => t).ToList() }).OrderBy(x => x.Key).ToList();

    public static object GroupsByBlog(DiffDb db)
        => db.Posts.GroupBy(p => p.Blog).Select(g => new { g.Key.Id, g.Key.Name, Count = g.Count() }).OrderBy(x => x.Id).ToList();

    public static object GroupsByCountry(DiffDb db)
        => db.Customers.GroupBy(c => c.Home.Country).Select(g => new { g.Key.Code, Count = g.Count() }).OrderBy(x => x.Code).ToList();

    public static object GroupsByBalance(DiffDb db)
        => db.Customers.GroupBy(c => c.Balance).Select(g => new { g.Key.Currency, g.Key.Amount, Count = g.Count() }).OrderBy(x => x.Currency).ThenBy(x => x.Amount).ToList();

    public static object GroupsByComputedEnum(DiffDb db)
        => db.Blogs.GroupBy(b => b.Rating > 3 ? Status.Published : Status.Draft).Select(g => new { g.Key, Count = g.Count() }).OrderBy(x => x.Key).ToList();

    public static object GroupsByConvertedPriority(DiffDb db)
        => db.Tickets.GroupBy(t => t.IsOpen ? t.Priority : Priority.Low).Select(g => new { g.Key, Count = g.Count() }).OrderBy(x => x.Key).ToList();

    public static object GroupCommentCounts(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Comments = g.Sum(p => p.Comments!.Count) }).OrderBy(x => x.Key).ToList();

    public static object GroupCountsOfActiveBlogs(DiffDb db)
        => db.Posts.GroupBy(p => p.Title.Substring(0, 2)).Select(g => new { g.Key, Count = g.Count(p => p.Blog.IsActive) }).OrderBy(x => x.Key).ToList();

    public static object GroupCountsAboveKey(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Count = g.Count(p => p.Id > g.Key * 100 + 1) }).OrderBy(x => x.Key).ToList();
}
