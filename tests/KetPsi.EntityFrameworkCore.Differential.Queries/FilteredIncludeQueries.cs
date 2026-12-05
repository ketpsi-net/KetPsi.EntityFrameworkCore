// Filtered includes: Where, OrderBy, ThenBy, Skip and Take on an included collection, per parent, with captured values,
// after and before ThenInclude, on a many-to-many navigation, and with children the context already tracks.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Blog> IncludeFilteredPosts(DiffDb db, string title)
        => db.Blogs.Include(b => b.Posts.Where(p => p.Title != title)).ToList();

    public static List<Blog> IncludeFilteredPostsNoTracking(DiffDb db, string title)
        => db.Blogs.AsNoTracking().Include(b => b.Posts.Where(p => p.Title != title)).ToList();

    public static List<Blog> IncludeLastPost(DiffDb db)
        => db.Blogs.AsNoTracking().Include(b => b.Posts.OrderByDescending(p => p.Title).Take(1)).ToList();

    public static List<Blog> IncludeSecondPost(DiffDb db)
        => db.Blogs.Include(b => b.Posts.OrderBy(p => p.Id).Skip(1).Take(1)).ToList();

    public static List<Blog> IncludePostsAfterFirst(DiffDb db, int skip)
        => db.Blogs.AsNoTracking().Include(b => b.Posts.OrderBy(p => p.Title).Skip(skip)).ToList();

    public static List<Blog> IncludeFilteredPostsThenComments(DiffDb db, int id)
        => db.Blogs.AsNoTracking().Include(b => b.Posts.Where(p => p.Id > id).OrderBy(p => p.Title)).ThenInclude(p => p.Comments).ToList();

    public static List<Blog> IncludePostsThenFilteredComments(DiffDb db, string text)
        => db.Blogs.AsNoTracking().Include(b => b.Posts).ThenInclude(p => p.Comments!.Where(c => c.Text != text)).ToList();

    public static List<Post> IncludeFilteredTags(DiffDb db, string name)
        => db.Posts.Include(p => p.Tags.Where(t => t.Name != name)).ToList();

    public static List<Blog> IncludeSameFilterTwice(DiffDb db)
        => db.Blogs.AsNoTracking()
            .Include(b => b.Posts.Where(p => p.Id > 101)).ThenInclude(p => p.Comments)
            .Include(b => b.Posts.Where(p => p.Id > 101)).ThenInclude(p => p.Tags)
            .ToList();

    public static List<Blog> IncludeFilterAfterTracking(DiffDb db)
    {
        _ = db.Posts.Where(p => p.Id == 101).ToList();
        return db.Blogs.Include(b => b.Posts.Where(p => p.Id > 101)).ToList();
    }
}
