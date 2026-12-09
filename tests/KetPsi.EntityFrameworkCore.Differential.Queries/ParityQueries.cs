// The last shapes EF Core translates that KetPsi didn't: ElementAt on a query, rows of groups with an element selector,
// computed keys in count predicates, groups of entity and complex keys, auto-included navigations and class converters.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static Blog ElementAtByName(DiffDb db, int index) => db.Blogs.AsNoTracking().OrderBy(b => b.Name).ElementAt(index);

    public static Blog? ElementAtOrDefaultById(DiffDb db, int index) => db.Blogs.AsNoTracking().OrderBy(b => b.Id).ElementAtOrDefault(index);

    public static Blog ElementAtTracked(DiffDb db) => db.Blogs.Where(b => b.Rating > 1).OrderBy(b => b.Id).ElementAt(1);

    public static Task<string> ElementAtProjectedAsync(DiffDb db, int index)
        => db.Blogs.OrderByDescending(b => b.Rating).ThenBy(b => b.Id).Select(b => b.Name).ElementAtAsync(index);

    public static Task<int> ElementAtOrDefaultProjectedAsync(DiffDb db, int index)
        => db.Posts.OrderBy(p => p.Id).Select(p => p.Id).ElementAtOrDefaultAsync(index);

    public static object ElementAtOfPage(DiffDb db) => db.Posts.OrderBy(p => p.Id).Skip(1).Select(p => new { p.Id, p.Title }).ElementAt(2);

    public static object GroupElementsFiltered(DiffDb db, int minId)
        => db.Posts.GroupBy(p => p.BlogId, p => p.Id).Select(g => new { g.Key, Ids = g.Where(id => id > minId).OrderBy(id => id).ToList() }).OrderBy(x => x.Key).ToList();

    public static object GroupElementsSelected(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId, p => new { p.Id, p.Title })
            .Select(g => new { g.Key, Titles = g.Where(x => x.Title != "p102").OrderByDescending(x => x.Id).Select(x => x.Title).ToList() })
            .OrderBy(x => x.Key).ToList();

    public static object GroupElementsFirstSelected(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId, p => new { p.Id, p.Title, p.Blog.Name })
            .Select(g => new { g.Key, First = g.OrderBy(x => x.Id).Select(x => new { x.Title, x.Name }).FirstOrDefault() })
            .OrderBy(x => x.Key).ToList();

    public static object GroupCountsOfComputedKey(DiffDb db)
        => db.Blogs.GroupBy(b => b.Rating % 3).Select(g => new { g.Key, Matching = g.Count(b => b.Rating - 1 == g.Key), Above = g.Count(b => b.Id > g.Key) })
            .OrderBy(x => x.Key).ToList();

    public static object GroupCountsOfComputedKeyPart(DiffDb db)
        => db.Posts.GroupBy(p => new { p.BlogId, Length = p.Title.Length })
            .Select(g => new { g.Key.BlogId, g.Key.Length, Long = g.LongCount(p => p.Title.Length == g.Key.Length && p.Id > 101) })
            .OrderBy(x => x.BlogId).ThenBy(x => x.Length).ToList();

    public static object GroupFirstAndLastTitles(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId)
            .Select(g => new { g.Key, First = g.OrderBy(p => p.Id).First().Title, Last = g.OrderBy(p => p.Id).Last().Title })
            .OrderBy(x => x.Key).ToList();

    public static object GroupSecondIds(DiffDb db, int minCount)
        => db.Posts.GroupBy(p => p.BlogId).Where(g => g.Count() >= minCount).Select(g => new { g.Key, Second = g.OrderBy(p => p.Id).ElementAtOrDefault(1)!.Id })
            .OrderBy(x => x.Key).ToList();

    public static object GroupFirstBlogNames(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Name = g.OrderBy(p => p.Id).First().Blog.Name }).OrderBy(x => x.Key).ToList();

    public static object GroupFirstOrDefaultTitles(DiffDb db, int minId)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Title = g.Where(p => p.Id > minId).OrderBy(p => p.Id).FirstOrDefault()!.Title })
            .OrderBy(x => x.Key).ToList();

    public static object GroupFirstOrDefaultIds(DiffDb db, int minId)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Id = g.Where(p => p.Id > minId).OrderBy(p => p.Id).FirstOrDefault()!.Id })
            .OrderBy(x => x.Key).ToList();

    public static object GroupsOfBlogEntities(DiffDb db)
        => db.Posts.AsNoTracking().GroupBy(p => p.Blog).ToList().OrderBy(g => g.Key.Id).Select(g => new { g.Key, Posts = g.OrderBy(p => p.Id).ToList() }).ToList();

    public static object GroupsOfBlogEntitiesTracked(DiffDb db)
        => db.Posts.GroupBy(p => p.Blog, p => p.Title).ToList().OrderBy(g => g.Key.Id).Select(g => new { g.Key.Name, Titles = g.Order().ToList() }).ToList();

    public static object GroupsOfCountries(DiffDb db)
        => db.Customers.GroupBy(c => c.Home.Country, c => c.Id).ToList().OrderBy(g => g.Key.Code).Select(g => new { g.Key, Ids = g.Order().ToList() }).ToList();

    public static async Task<object> GroupsOfBalancesAsync(DiffDb db)
        => (await db.Customers.GroupBy(c => c.Balance, c => c.Id).ToListAsync()).OrderBy(g => g.Key.Currency).ThenBy(g => g.Key.Amount)
            .Select(g => new { g.Key, Ids = g.Order().ToList() }).ToList();

    public static object GroupsOfComputedParts(DiffDb db)
        => db.Blogs.GroupBy(b => new { Big = b.Rating > 3, Half = b.Rating / 2 }, b => b.Id).ToList()
            .OrderBy(g => g.Key.Big).ThenBy(g => g.Key.Half).Select(g => new { g.Key, Ids = g.Order().ToList() }).ToList();

    public static object GroupElementsOfNavigation(DiffDb db, string name)
        => db.Posts.GroupBy(p => p.BlogId, p => p.Blog.Name).Select(g => new { g.Key, Names = g.Where(n => n != name).ToList() }).OrderBy(x => x.Key).ToList();
}
