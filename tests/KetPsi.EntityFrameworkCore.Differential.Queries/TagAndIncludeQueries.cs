// Tags, queries read as async streams, includes of navigation chains in one lambda, and string include paths.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object TaggedGadgetIds(DiffDb db)
        => db.Gadgets.TagWith("gadgets").Where(g => g.Id > 1).Select(g => g.Id).ToList();

    public static object TaggedTwice(DiffDb db)
        => db.Gadgets.TagWith("first").Where(g => g.Quantity > 1).TagWith("second\nline").TagWith("first").Select(g => g.Name).ToList();

    public static object TaggedProjection(DiffDb db)
        => db.Gadgets.Select(g => new { g.Id, g.Name }).TagWith("projected").OrderBy(x => x.Id).ToList();

    public static object TaggedCallSite(DiffDb db)
        => db.Gadgets.TagWithCallSite().Count();

    public static object TaggedEntities(DiffDb db)
        => db.Blogs.TagWith("tracked").OrderBy(b => b.Id).ToList();

    public static Task<List<Post>> TaggedIncludeAsync(DiffDb db)
        => db.Posts.AsNoTracking().TagWith("posts").Include(p => p.Comments).OrderBy(p => p.Id).ToListAsync();

    public static object TaggedDelete(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var deleted = db.Comments.TagWith("delete").Where(c => c.Id > 2).ExecuteDelete();
            return new { Deleted = deleted, Left = db.Comments.Count() };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    public static async Task<object> GadgetsAsAsyncEnumerable(DiffDb db)
    {
        var names = new List<string>();
        await foreach (var gadget in db.Gadgets.AsNoTracking().Where(g => g.Quantity > 1).OrderBy(g => g.Id).AsAsyncEnumerable())
        {
            names.Add(gadget.Name);
        }

        return names;
    }

    public static async Task<object> SetAsAsyncEnumerable(DiffDb db)
    {
        var ids = new List<int>();
        await foreach (var category in db.GadgetCategories.AsAsyncEnumerable())
        {
            ids.Add(category.Id);
        }

        return ids;
    }

    public static async Task<object> ProjectionAsAsyncEnumerable(DiffDb db)
    {
        var names = new List<string>();
        await foreach (var name in db.Gadgets.OrderBy(g => g.Id).Select(g => g.Name.Trim()).AsAsyncEnumerable())
        {
            names.Add(name);
        }

        return names;
    }

    public static object IncludeChain(DiffDb db)
        => db.Posts.Include(p => p.Blog.Author).OrderBy(p => p.Id).ToList();

    public static object IncludeChainNoTracking(DiffDb db)
        => db.Comments.AsNoTracking().Include(c => c.Post.Blog.Author).OrderBy(c => c.Id).ToList();

    public static object IncludeChainThenInclude(DiffDb db)
        => db.Comments.AsNoTracking().Include(c => c.Post.Blog).ThenInclude(b => b.Author).OrderBy(c => c.Id).ToList();

    public static object IncludeChainToCollection(DiffDb db)
        => db.Comments.AsNoTracking().Include(c => c.Post.Blog.Posts).OrderBy(c => c.Id).ToList();

    public static object IncludeChainFiltered(DiffDb db, int minimum)
        => db.Comments.AsNoTracking().Include(c => c.Post.Blog.Posts.Where(p => p.Id > minimum).OrderByDescending(p => p.Id)).OrderBy(c => c.Id).ToList();

    public static object IncludeChainThroughCast(DiffDb db)
        => db.Collars.AsNoTracking().Include(c => c.Dog!.Shelter).OrderBy(c => c.Id).ToList();

    public static object IncludeString(DiffDb db)
        => db.Blogs.Include("Posts").OrderBy(b => b.Id).ToList();

    public static object IncludeStringChain(DiffDb db)
        => db.Blogs.AsNoTracking().Include("Posts.Comments").OrderBy(b => b.Id).ToList();

    public static object IncludeStringReferences(DiffDb db)
        => db.Comments.AsNoTracking().Include("Post.Blog.Author").OrderBy(c => c.Id).ToList();

    public static object IncludeStringPath(DiffDb db, string path)
        => db.Blogs.AsNoTracking().Include(path).Where(b => b.Rating > 1).OrderBy(b => b.Id).ToList();

    public static object IncludeStringOfDerivedType(DiffDb db)
        => db.Pets.AsNoTracking().Include("Toy").OrderBy(p => p.Id).ToList();

    public static object IncludeStringThroughDerivedType(DiffDb db)
        => db.Shelters.AsNoTracking().Include("Pets.Collars").Include(nameof(Shelter.Pets) + ".Toy").OrderBy(s => s.Id).ToList();

    public static object IncludeStringManyToMany(DiffDb db)
        => db.Posts.AsNoTracking().Include("Tags").Include("Labels").OrderBy(p => p.Id).ToList();
}
