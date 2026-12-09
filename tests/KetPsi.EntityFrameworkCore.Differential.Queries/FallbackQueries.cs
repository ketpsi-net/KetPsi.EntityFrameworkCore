// Queries KetPsi can't translate, which the intercepted build leaves to EF Core with KetPsiEfCoreFallback: each runs
// through EF Core's own pipeline as a whole, so its results, exceptions and tracking are EF Core's.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Blog> FallbackUnincluded(DiffDb db, int rating)
        => db.Blogs.Where(b => b.Rating >= rating).Concat(db.Blogs.Where(b => b.Id < 0)).ToList();

    public static Task<int> FallbackUnincludedAsync(DiffDb db)
        => db.Posts.AsNoTracking().Select(p => p.Title).Concat(db.Posts.AsNoTracking().Select(p => p.Title)).CountAsync();

    public static bool FallbackAll(DiffDb db, int rating) => db.Blogs.Cast<Blog>().All(b => b.Rating >= rating);

    public static List<string> FallbackQuerySyntax(DiffDb db, int rating)
        => (from b in db.Blogs where b.Rating >= rating orderby b.Name select b.Name).ToList();

    // The query starts in one statement and ends in another: Count reaches the query EF Core composed and runs it there.
    public static int FallbackAcrossStatements(DiffDb db, int rating)
    {
        var unincluded = db.Blogs.Where(b => b.Rating >= rating).Concat(db.Blogs.Where(b => b.Id < 0));
        return unincluded.Count();
    }

    // A batch runs the query KetPsi translated with the others, and the one left to EF Core alone after them.
    public static async Task<object> FallbackInBatch(DiffDb db, int rating)
    {
        var batch = db.CreateQueryBatch();
        var unincluded = batch.ToList(
            db.Blogs.AsNoTracking().Where(b => b.Rating >= rating).Concat(db.Blogs.AsNoTracking().Where(b => b.Id < 0)).OrderBy(b => b.Id));
        var count = batch.Count(db.Posts);
        await batch.ExecuteAsync();
        return new { Unincluded = unincluded.Value, Count = count.Value };
    }

    public static async Task<object> FallbackPage(DiffDb db, int pageNumber)
    {
        var page = await db.Blogs.AsNoTracking().Concat(db.Blogs.AsNoTracking().Where(b => b.Id < 0)).OrderBy(b => b.Id).ToPageAsync(pageNumber, 2);
        return new { page.Items, page.TotalCount, page.TotalPages };
    }

    public static Blog FallbackConcatSingle(DiffDb db) => db.Blogs.AsNoTracking().Concat(db.Blogs.AsNoTracking()).Single();
}
