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
}
