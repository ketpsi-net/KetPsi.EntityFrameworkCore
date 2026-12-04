// Correlated SelectMany: a set or a navigation whose Where reads the outer row, with DefaultIfEmpty, and a navigation
// or set ordered and paged per outer row; and RightJoin, which EF Core 11 translates with the outer side filtered first.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object CorrelatedPosts(DiffDb db)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id), (b, p) => new { b.Id, Post = p.Id }).ToList();

    public static object CorrelatedPostsDefault(DiffDb db)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id).DefaultIfEmpty(), (b, p) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static object CorrelatedBelowRating(DiffDb db)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.Id < b.Rating * 50), (b, p) => new { b.Id, Post = p.Id }).ToList();

    public static object CorrelatedBelowRatingDefault(DiffDb db)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.Id < b.Rating * 50).DefaultIfEmpty(), (b, p) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static object CorrelatedCaptured(DiffDb db, int min)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id).Where(p => p.Id > min), (b, p) => new { b.Name, p.Title }).ToList();

    public static object CorrelatedEntities(DiffDb db)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.Id < b.Rating * 50), (b, p) => new { b, p }).ToList();

    public static List<Post> CorrelatedWithoutResultSelector(DiffDb db)
        => db.Blogs.AsNoTracking().SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id && p.Title != b.Name)).ToList();

    public static object CorrelatedReadsOuterNavigation(DiffDb db)
        => db.Posts.SelectMany(p => db.Comments.Where(c => c.PostId == p.Id && c.Text != p.Blog.Name), (p, c) => new { p.Id, Comment = c.Id }).ToList();

    public static object UncorrelatedDefault(DiffDb db, string name)
        => db.Blogs.SelectMany(b => db.Tags.Where(t => t.Name == name).DefaultIfEmpty(), (b, t) => new { b.Id, Tag = (int?)t!.Id }).ToList();

    public static object NavigationReadsOuter(DiffDb db)
        => db.Blogs.SelectMany(b => b.Posts.Where(p => p.Id < b.Rating * 50), (b, p) => new { b.Id, Post = p.Id }).ToList();

    public static object NavigationReadsOuterDefault(DiffDb db)
        => db.Blogs.SelectMany(b => b.Posts.Where(p => p.Id < b.Rating * 50).DefaultIfEmpty(), (b, p) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static object NavigationLastPost(DiffDb db)
        => db.Blogs.SelectMany(b => b.Posts.OrderByDescending(p => p.Title).Take(1), (b, p) => new { b.Id, p.Title }).ToList();

    public static object NavigationLastPostDefault(DiffDb db)
        => db.Blogs.SelectMany(b => b.Posts.OrderByDescending(p => p.Title).Take(1).DefaultIfEmpty(), (b, p) => new { b.Id, Title = p == null ? null : p.Title }).ToList();

    public static object NavigationSkipTake(DiffDb db, int skip, int take)
        => db.Blogs.SelectMany(b => b.Posts.OrderBy(p => p.Id).Skip(skip).Take(take), (b, p) => new { b.Id, Post = p.Id }).ToList();

    public static object NavigationFilteredSkip(DiffDb db, string title)
        => db.Blogs.SelectMany(b => b.Posts.Where(p => p.Title != title).OrderBy(p => p.Title).ThenBy(p => p.Id).Skip(1), (b, p) => new { b.Id, Post = p.Id }).ToList();

    public static List<Post> NavigationFirstPosts(DiffDb db) => db.Blogs.SelectMany(b => b.Posts.OrderBy(p => p.Id).Take(1)).ToList();

    public static object SetFirstPostPerBlog(DiffDb db)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id).OrderBy(p => p.Title).Take(1), (b, p) => new { b.Id, p.Title }).ToList();

    public static object ManyToManyFirstTag(DiffDb db)
        => db.Posts.SelectMany(p => p.Tags.OrderBy(t => t.Name).Take(1), (p, t) => new { p.Id, t.Name }).ToList();

    public static object ManyToManyFirstTagDefault(DiffDb db)
        => db.Posts.SelectMany(p => p.Tags.OrderByDescending(t => t.Name).Take(1).DefaultIfEmpty(), (p, t) => new { p.Id, Tag = t == null ? null : t.Name }).ToList();

#if NET10_0_OR_GREATER
    public static object RightJoinPosts(DiffDb db)
        => db.Posts.RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static object RightJoinEntities(DiffDb db)
        => db.Posts.RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { p, b }).ToList();

    public static object RightJoinEntitiesNoTracking(DiffDb db)
        => db.Posts.AsNoTracking().RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { p, b }).ToList();

    public static List<int> RightJoinMissing(DiffDb db)
        => db.Posts.RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { p, b }).Where(x => x.p == null).Select(x => x.b.Id).ToList();

    public static object RightJoinFilteredOuter(DiffDb db, string title)
        => db.Posts.Where(p => p.Title != title).RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static object RightJoinFilteredInner(DiffDb db, int rating)
        => db.Posts.RightJoin(db.Blogs.Where(b => b.Rating > rating), p => p.BlogId, b => b.Id, (p, b) => new { b.Name, Title = p == null ? null : p.Title }).ToList();

    public static object RightJoinNonNullable(DiffDb db)
        => db.Posts.RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { b.Id, p!.BlogId }).ToList();
#endif
}
