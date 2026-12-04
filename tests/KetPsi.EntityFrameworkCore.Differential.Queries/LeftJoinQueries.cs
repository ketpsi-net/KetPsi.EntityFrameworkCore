// Left joins as EF Core translates them: GroupJoin followed by SelectMany of DefaultIfEmpty(), and without it an inner
// join. Blogs 4, 6 and 7 have no posts, author 4 has no blogs, and the inner query filters apply inside the join.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object LeftJoinBlogPosts(DiffDb db)
        => db.Blogs
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b.Id, Post = (int?)p!.Id, Title = p == null ? "none" : p.Title })
            .ToList();

    public static object InnerGroupJoinBlogPosts(DiffDb db)
        => db.Blogs
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts, (x, p) => new { x.b.Name, p.Title })
            .ToList();

    public static object LeftJoinEntities(DiffDb db)
        => db.Blogs.AsNoTracking()
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { Blog = x.b, Post = p })
            .ToList();

    public static object LeftJoinEntitiesTracked(DiffDb db)
        => db.Blogs
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { Blog = x.b, Post = p })
            .ToList();

    public static List<int> LeftJoinBlogsWithoutPosts(DiffDb db)
        => db.Blogs
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b, p })
            .Where(x => x.p == null)
            .Select(x => x.b.Id)
            .ToList();

    public static object LeftJoinFilteredInner(DiffDb db, string title)
        => db.Blogs
            .GroupJoin(db.Posts.Where(p => p.Title != title), b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b.Id, Post = (int?)p!.Id })
            .ToList();

    public static object LeftJoinNonNullableOfMissing(DiffDb db)
        => db.Blogs
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b.Id, p!.BlogId })
            .ToList();

    public static object LeftJoinPaged(DiffDb db)
        => db.Blogs
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b.Id, Post = (int?)p!.Id })
            .OrderBy(x => x.Id).ThenBy(x => x.Post).Skip(1).Take(4)
            .ToList();

    public static int LeftJoinCount(DiffDb db)
        => db.Blogs
            .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b, p })
            .Count();

    public static object LeftJoinAuthorBlogs(DiffDb db)
        => db.Authors
            .GroupJoin(db.Blogs, a => (int?)a.Id, b => b.AuthorId, (a, blogs) => new { a, blogs })
            .SelectMany(x => x.blogs.DefaultIfEmpty(), (x, b) => new { x.a.Name, Blog = b!.Name, Rating = (int?)b.Rating })
            .ToList();

    public static object LeftJoinTwice(DiffDb db)
        => db.Authors
            .GroupJoin(db.Blogs, a => (int?)a.Id, b => b.AuthorId, (a, blogs) => new { a, blogs })
            .SelectMany(x => x.blogs.DefaultIfEmpty(), (x, b) => new { x.a, b })
            .GroupJoin(db.Posts, x => x.b!.Id, p => p.BlogId, (x, posts) => new { x.a, x.b, posts })
            .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { A = x.a.Id, B = (int?)x.b!.Id, P = (int?)p!.Id })
            .ToList();
}

// SelectMany over a collection navigation (INNER JOIN, or LEFT JOIN with DefaultIfEmpty()), of another set (CROSS
// JOIN), and .NET 10's LeftJoin.
public static partial class Queries
{
    public static List<int> SelectManyPostIds(DiffDb db) => db.Blogs.SelectMany(b => b.Posts).Select(p => p.Id).ToList();

    public static List<Post> SelectManyPosts(DiffDb db) => db.Blogs.SelectMany(b => b.Posts).ToList();

    public static object SelectManyWithResult(DiffDb db) => db.Blogs.SelectMany(b => b.Posts, (b, p) => new { b.Name, p.Title }).ToList();

    public static object SelectManyLeft(DiffDb db)
        => db.Blogs.SelectMany(b => b.Posts.DefaultIfEmpty(), (b, p) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static object SelectManyFiltered(DiffDb db, string title)
        => db.Blogs.SelectMany(b => b.Posts.Where(p => p.Title != title), (b, p) => new { b.Id, p.Title }).ToList();

    public static object SelectManyFilteredLeft(DiffDb db, string title)
        => db.Blogs.SelectMany(b => b.Posts.Where(p => p.Title != title).DefaultIfEmpty(), (b, p) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static List<string> SelectManyThenOrder(DiffDb db)
        => db.Blogs.SelectMany(b => b.Posts).Where(p => p.Id > 101).OrderBy(p => p.Title).Select(p => p.Title).ToList();

    public static int SelectManyCount(DiffDb db) => db.Blogs.SelectMany(b => b.Posts).Count();

    public static List<int> SelectManyTwoLevels(DiffDb db) => db.Authors.SelectMany(a => a.Blogs!).SelectMany(b => b.Posts).Select(p => p.Id).ToList();

    public static object SelectManyTracked(DiffDb db) => db.Blogs.SelectMany(b => b.Posts, (b, p) => new { b, p }).ToList();

    public static object CrossJoinTags(DiffDb db) => db.Blogs.SelectMany(b => db.Tags, (b, t) => new { b.Id, Tag = t.Id }).ToList();

    public static List<int> CrossJoinMatchingNames(DiffDb db, string name)
        => db.Blogs.SelectMany(b => db.Tags.Where(t => t.Name != name), (b, t) => new { b, t }).Where(x => x.b.Name == x.t.Name).Select(x => x.b.Id).ToList();

#if NET10_0_OR_GREATER
    public static object LeftJoinOperator(DiffDb db)
        => db.Blogs.LeftJoin(db.Posts, b => b.Id, p => p.BlogId, (b, p) => new { b.Id, Post = (int?)p!.Id }).ToList();

    public static List<int> LeftJoinOperatorMissing(DiffDb db)
        => db.Blogs.LeftJoin(db.Posts, b => b.Id, p => p.BlogId, (b, p) => new { b, p }).Where(x => x.p == null).Select(x => x.b.Id).ToList();
#endif
}
