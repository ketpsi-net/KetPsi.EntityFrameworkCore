// Query operators EF Core translates that KetPsi didn't: All and Contains on a query, Reverse, DefaultIfEmpty, and the
// set operators Union, Concat, Intersect and Except.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static bool AllRated(DiffDb db, int rating) => db.Blogs.All(b => b.Rating >= rating);

    // Views is nullable: a null fails the predicate, as EF Core's NOT EXISTS of the negated condition finds it.
    public static bool AllViewsAbove(DiffDb db, int views) => db.Blogs.Where(b => b.Rating > 3).All(b => b.Views > views);

    public static Task<bool> AllActiveAsync(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating >= rating).AllAsync(b => b.IsActive);

    public static bool AllOfProjection(DiffDb db, int rating)
        => db.Blogs.Select(b => new { b.Name, b.Rating }).All(x => x.Rating >= rating);

    public static bool AllOfPage(DiffDb db) => db.Blogs.OrderBy(b => b.Rating).ThenBy(b => b.Id).Take(3).All(b => b.Rating < 3);

    public static bool AllOfPosts(DiffDb db, string title) => db.Posts.All(p => p.Blog.Name != title);

    public static bool ContainsBlog(DiffDb db, int id) => db.Blogs.Where(b => b.Rating > 2).Contains(new Blog { Id = id });

    public static Task<bool> ContainsBlogAsync(DiffDb db, int id)
        => db.Blogs.OrderBy(b => b.Id).Skip(2).Take(3).ContainsAsync(new Blog { Id = id });

    public static bool ContainsName(DiffDb db, string name) => db.Blogs.Select(b => b.Name).Contains(name);

    public static bool ContainsViews(DiffDb db, int? views) => db.Blogs.Where(b => b.Rating > 2).Select(b => b.Views).Contains(views);

    public static Task<bool> ContainsIdOfPageAsync(DiffDb db, int id)
        => db.Blogs.OrderBy(b => b.Id).Skip(1).Take(2).Select(b => b.Id).ContainsAsync(id);

    public static bool ContainsDistinctBlog(DiffDb db, int blogId) => db.Posts.Select(p => p.BlogId).Distinct().Contains(blogId);

    public static bool ContainsComputed(DiffDb db, int value) => db.Blogs.Select(b => b.Rating * 10 + 1).Contains(value);

    public static bool ContainsNavigationName(DiffDb db, string name) => db.Posts.Select(p => p.Blog.Name).Contains(name);

    public static bool ContainsPriority(DiffDb db, Priority priority) => db.Tickets.Where(t => !t.IsOpen).Select(t => t.Priority).Contains(priority);

    public static bool ContainsTicketId(DiffDb db, int id) => db.Tickets.Select(t => t.Id).Contains(new TicketId(id));
}
