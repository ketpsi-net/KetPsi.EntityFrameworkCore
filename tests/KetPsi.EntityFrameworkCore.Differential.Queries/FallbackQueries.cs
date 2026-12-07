// Queries KetPsi can't translate, which the intercepted build leaves to EF Core with KetPsiEfCoreFallback: each runs
// through EF Core's own pipeline as a whole, so its results, exceptions and tracking are EF Core's.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Blog> FallbackUnincluded(DiffDb db, int rating) => db.Blogs.IgnoreAutoIncludes().Where(b => b.Rating >= rating).ToList();

    public static Task<List<string>> FallbackUnincludedAsync(DiffDb db)
        => db.Posts.AsNoTracking().IgnoreAutoIncludes().OrderBy(p => p.Id).Select(p => p.Title).ToListAsync();

    public static Blog FallbackElementAt(DiffDb db, int index) => db.Blogs.AsNoTracking().OrderBy(b => b.Id).ElementAt(index);

    public static List<string> FallbackQuerySyntax(DiffDb db, int rating)
        => (from b in db.Blogs where b.Rating >= rating orderby b.Name select b.Name).ToList();

    public static List<Blog> FallbackIgnoringAutoIncludes(DiffDb db) => db.Blogs.AsNoTracking().IgnoreAutoIncludes().OrderBy(b => b.Id).ToList();

    // The query starts in one statement and ends in another: Count reaches the query EF Core composed and runs it there.
    public static int FallbackAcrossStatements(DiffDb db, int rating)
    {
        var unincluded = db.Blogs.IgnoreAutoIncludes().Where(b => b.Rating >= rating);
        return unincluded.Count();
    }

    // A batch runs the query KetPsi translated with the others, and the one left to EF Core alone after them.
    public static async Task<object> FallbackInBatch(DiffDb db, int rating)
    {
        var batch = db.CreateQueryBatch();
        var unincluded = batch.ToList(db.Blogs.AsNoTracking().IgnoreAutoIncludes().Where(b => b.Rating >= rating).OrderBy(b => b.Id));
        var count = batch.Count(db.Posts);
        await batch.ExecuteAsync();
        return new { Unincluded = unincluded.Value, Count = count.Value };
    }

    public static async Task<object> FallbackPage(DiffDb db, int pageNumber)
    {
        var page = await db.Blogs.AsNoTracking().IgnoreAutoIncludes().OrderBy(b => b.Id).ToPageAsync(pageNumber, 2);
        return new { page.Items, page.TotalCount, page.TotalPages };
    }

    public static Blog FallbackElementAtPastTheEnd(DiffDb db) => db.Blogs.AsNoTracking().OrderBy(b => b.Id).ElementAt(1000);
}
