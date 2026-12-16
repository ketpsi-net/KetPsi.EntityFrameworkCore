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

    public static List<Blog> ReverseOrdered(DiffDb db) => db.Blogs.AsNoTracking().OrderBy(b => b.Rating).ThenBy(b => b.Id).Reverse().ToList();

    public static List<string> ReversePage(DiffDb db) => db.Blogs.OrderBy(b => b.Id).Take(4).Reverse().Select(b => b.Name).ToList();

    public static List<int> ReverseThenTake(DiffDb db) => db.Posts.OrderBy(p => p.Id).Reverse().Take(2).Select(p => p.Id).ToList();

    public static Task<List<string>> ReverseProjectedAsync(DiffDb db)
        => db.Blogs.OrderBy(b => b.Name).Select(b => b.Name).Reverse().ToListAsync();

    public static Blog ReverseFirstTracked(DiffDb db) => db.Blogs.OrderBy(b => b.Id).Reverse().First();

    public static Blog ReverseLast(DiffDb db) => db.Blogs.AsNoTracking().OrderBy(b => b.Id).Reverse().Last();

    public static List<Blog?> DefaultIfEmptyBlogs(DiffDb db, int rating) => db.Blogs.AsNoTracking().Where(b => b.Rating > rating).DefaultIfEmpty().ToList();

    public static List<int> DefaultIfEmptyIds(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Id).DefaultIfEmpty().ToList();

    public static List<int?> DefaultIfEmptyViews(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Views).DefaultIfEmpty().ToList();

    public static int DefaultIfEmptyCount(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).DefaultIfEmpty().Count();

    public static List<string?> DefaultIfEmptyNames(DiffDb db, int rating)
        => db.Blogs.Where(b => b.Rating > rating).OrderBy(b => b.Id).Select(b => b.Name).DefaultIfEmpty().ToList();

    public static List<Blog?> DefaultIfEmptyTracked(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).DefaultIfEmpty().ToList();

    public static List<Post?> DefaultIfEmptyIncluded(DiffDb db, string title)
        => db.Posts.AsNoTracking().Include(p => p.Blog).Where(p => p.Title == title).DefaultIfEmpty().ToList();

    public static List<string> DefaultIfEmptyThenNames(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).DefaultIfEmpty().Select(b => b!.Name).ToList();

    public static List<int> DefaultIfEmptyThenRatings(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).DefaultIfEmpty().Select(b => b!.Rating).ToList();

    public static List<Blog?> DefaultIfEmptyThenWhere(DiffDb db, int rating) => db.Blogs.AsNoTracking().Where(b => b.Rating > rating).DefaultIfEmpty().Where(b => b!.Rating > 0).ToList();

    public static List<Blog?> DefaultIfEmptyThenOrdered(DiffDb db, int rating) => db.Blogs.AsNoTracking().Where(b => b.Rating > rating).DefaultIfEmpty().OrderBy(b => b!.Name).Take(2).ToList();

    public static List<int> DefaultIfEmptyThenMissing(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).DefaultIfEmpty().Select(b => b == null ? -1 : b.Rating).ToList();

    public static int DefaultIfEmptyThenNullCount(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).DefaultIfEmpty().Where(b => b == null).Count();

    public static object DefaultIfEmptyThenAnonymous(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).DefaultIfEmpty().Select(b => new { b!.Id, b.Name }).ToList();

    public static List<int> DefaultIfEmptyThenComputed(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Rating).DefaultIfEmpty().Select(x => x + 1).ToList();

    public static int DefaultIfEmptyThenZeroCount(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Rating).DefaultIfEmpty().Where(x => x == 0).Count();

    public static int DefaultIfEmptyThenSum(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Rating).DefaultIfEmpty().Sum();

    public static int DefaultIfEmptyThenMax(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Rating).DefaultIfEmpty().Max();

    public static List<string?> DefaultIfEmptyThenDistinct(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Name).DefaultIfEmpty().Distinct().ToList();

    public static List<int?> DefaultIfEmptyThenViews(DiffDb db, int rating) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Views).DefaultIfEmpty().OrderBy(v => v).Take(3).ToList();

    public static Blog? DefaultIfEmptyFirst(DiffDb db, int rating) => db.Blogs.AsNoTracking().Where(b => b.Rating > rating).DefaultIfEmpty().First();

    public static List<string> UnionBlogs(DiffDb db, int rating)
        => db.Blogs.Where(b => b.Rating > rating).Union(db.Blogs.Where(b => b.IsActive)).OrderBy(b => b.Id).Select(b => b.Name).ToList();

    public static List<Blog> UnionTracked(DiffDb db, int rating)
        => db.Blogs.Where(b => b.Rating > rating).Union(db.Blogs.Where(b => b.Views == null)).OrderBy(b => b.Name).ToList();

    public static int UnionWhereCount(DiffDb db, int rating)
        => db.Blogs.Where(b => b.IsActive).Union(db.Blogs.Where(b => b.Rating < rating)).Where(b => b.Rating > 1).Count();

    public static int UnionIgnoringFilters(DiffDb db) => db.Blogs.Union(db.Blogs.IgnoreQueryFilters()).Count();

    public static List<int> ConcatIds(DiffDb db) => db.Blogs.Select(b => b.Id).Concat(db.Posts.Select(p => p.BlogId)).ToList();

    public static int ConcatCount(DiffDb db, int rating) => db.Blogs.Concat(db.Blogs.Where(b => b.Rating > rating)).Count();

    public static List<int> ConcatPages(DiffDb db)
        => db.Blogs.OrderBy(b => b.Id).Take(2).Concat(db.Blogs.OrderByDescending(b => b.Id).Take(2)).Select(b => b.Id).ToList();

    public static Task<List<string>> UnionNamesAsync(DiffDb db)
        => db.Blogs.Select(b => b.Name).Union(db.Posts.Select(p => p.Title)).ToListAsync();

    public static int UnionAnonymousCount(DiffDb db)
        => db.Blogs.Select(b => new { b.Id, b.Name }).Union(db.Posts.Select(p => new { Id = p.BlogId, Name = p.Title })).Count();

    public static List<string> IntersectNames(DiffDb db, int rating)
        => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Name).Intersect(db.Blogs.Where(b => b.IsActive).Select(b => b.Name)).ToList();

    public static List<int> ExceptBlogs(DiffDb db, int rating)
        => db.Blogs.Except(db.Blogs.Where(b => b.Rating > rating)).Select(b => b.Id).ToList();

    public static bool ExceptContains(DiffDb db, int rating) => db.Blogs.Select(b => b.Rating).Except(db.Posts.Select(p => p.BlogId)).Contains(rating);

    public static List<int> ConcatValues(DiffDb db, int rating, List<int> ids) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Id).Concat(ids).ToList();

    public static List<int> UnionValues(DiffDb db, int rating, List<int> ids) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Id).Union(ids).ToList();

    public static List<int> IntersectValues(DiffDb db, int rating, int[] ids) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Id).Intersect(ids).ToList();

    public static List<int> ExceptValues(DiffDb db, int rating, int[] ids) => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Id).Except(ids).ToList();

    public static int UnionNamesCount(DiffDb db, List<string?> names) => db.Blogs.Select(b => b.Name).Union(names).Count();

    public static int ConcatValuesDistinct(DiffDb db, List<int> ids) => db.Blogs.Select(b => b.Rating).Concat(ids).Distinct().Count();

    // Where, orderings and the predicate terminals after a set operation of projections read its columns, as EF Core does.
    public static List<string> UnionNamesThenWhere(DiffDb db, int rating)
        => db.Blogs.Where(b => b.Rating > rating).Select(b => b.Name).Union(db.Posts.Select(p => p.Title)).Where(n => n.StartsWith("B")).OrderBy(n => n).ToList();

    public static List<int> ConcatValuesThenOrdered(DiffDb db, List<int> ids)
        => db.Blogs.Select(b => b.Rating).Concat(ids).OrderByDescending(x => x).Take(4).ToList();

    public static object UnionAnonymousThenWhere(DiffDb db, int id)
        => db.Blogs.Select(b => new { b.Id, b.Name }).Union(db.Posts.Select(p => new { Id = p.BlogId, Name = p.Title }))
            .Where(x => x.Id > id).OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => x.Name).ToList();

    public static int ExceptIdsCountWhere(DiffDb db, int rating) => db.Blogs.Select(b => b.Id).Except(db.Posts.Select(p => p.BlogId)).Count(x => x > rating);

    public static List<int> IntersectThenPaged(DiffDb db)
        => db.Blogs.Select(b => b.Id).Intersect(db.Posts.Select(p => p.BlogId)).OrderBy(x => x).Skip(1).Take(2).ToList();

    public static List<int> UnionTwiceThenWhere(DiffDb db, int min)
        => db.Blogs.Select(b => b.Id).Union(db.Posts.Select(p => p.BlogId)).Concat(db.Comments.Select(c => c.Id)).Where(x => x > min).OrderBy(x => x).ToList();

    public static List<string> UnionNavigationThenWhere(DiffDb db)
        => db.Posts.Select(p => p.Blog.Name).Union(db.Blogs.Select(b => b.Name)).Where(n => n != "Alpha").OrderBy(n => n).ToList();

    public static object UnionThenReselect(DiffDb db, int id)
        => db.Blogs.Select(b => new { b.Id, b.Rating }).Union(db.Posts.Select(p => new { Id = p.Id, Rating = p.BlogId })).Where(x => x.Rating > 1)
            .OrderBy(x => x.Id).Select(x => new { x.Id, Twice = x.Rating * 2 }).ToList();

    // Where, orderings and Select after a projection that computes a value read it computed again, as EF Core writes it.
    public static List<int> ComputedThenWhere(DiffDb db, int min) => db.Blogs.Select(b => b.Rating * 2).Where(x => x > min).OrderBy(x => x).ToList();

    public static object ComputedMembersThenWhere(DiffDb db, int factor, int min)
        => db.Blogs.Select(b => new { b.Id, Score = b.Rating * factor, Upper = b.Name.ToUpper() })
            .Where(x => x.Score > min && x.Upper.StartsWith("B") || x.Id == 1).OrderByDescending(x => x.Score).ThenBy(x => x.Id).ToList();

    public static object ComputedThenReselect(DiffDb db, int offset)
        => db.Blogs.Select(b => new { b.Id, Next = b.Rating + offset }).Where(x => x.Next > offset + 2).OrderBy(x => x.Next).ThenBy(x => x.Id)
            .Select(x => new { x.Id, Twice = x.Next * 2 }).ToList();

    public static object CountedThenWhere(DiffDb db, int min)
        => db.Blogs.Select(b => new { b.Name, Posts = b.Posts.Count() }).Where(x => x.Posts >= min).OrderBy(x => x.Posts).ThenBy(x => x.Name).ToList();

    public static object EntityAndComputedThenWhere(DiffDb db, int min)
        => db.Blogs.Select(b => new { Blog = b, Score = b.Rating * 3 }).Where(x => x.Score > min).OrderBy(x => x.Blog.Id).Select(x => x.Blog.Name).ToList();

    public static int ComputedThenCount(DiffDb db, int min) => db.Blogs.Select(b => (b.Views ?? 0) + b.Rating).Count(x => x > min);

    public static bool ComputedThenAny(DiffDb db, string suffix) => db.Blogs.Select(b => b.Name + suffix).Any(n => n == "Beta!");

    public static object ComputedThenFirst(DiffDb db, int min)
        => db.Blogs.Select(b => new { b.Id, Score = b.Rating * 2 }).OrderBy(x => x.Score).ThenBy(x => x.Id).First(x => x.Score > min);

    public static object ComputedThenJoin(DiffDb db, int offset)
        => db.Blogs.Select(b => new { b.Name, Key = b.Id + offset }).Join(db.Posts, x => x.Key, p => p.BlogId, (x, p) => new { x.Name, p.Title })
            .OrderBy(x => x.Title).ToList();

    // A set operation of projections that compute values: matched by member, then read by the operators after it.
    public static List<int> ConcatComputedThenWhere(DiffDb db, int min)
        => db.Blogs.Select(b => b.Rating * 2).Concat(db.Posts.Select(p => p.BlogId)).Where(x => x > min).OrderBy(x => x).ToList();

    public static object UnionComputedMembers(DiffDb db, int offset)
        => db.Blogs.Select(b => new { b.Id, Label = b.Name.ToUpper() })
            .Union(db.Posts.Select(p => new { Id = p.BlogId + offset, Label = p.Title }))
            .Where(x => x.Label.StartsWith("B") || x.Id > offset).OrderBy(x => x.Id).ThenBy(x => x.Label).ToList();

    public static object ConcatComputedEachSide(DiffDb db)
        => db.Blogs.Select(b => new { Name = b.Name, Score = b.Rating * 10, b.Id })
            .Concat(db.Posts.Select(p => new { Name = p.Title.ToLower(), Score = p.Id, Id = p.BlogId * 100 }))
            .Where(x => x.Score > 15).OrderBy(x => x.Score).ThenBy(x => x.Name).ToList();

    public static int IntersectComputedCount(DiffDb db)
        => db.Blogs.Select(b => new { b.Id, Twice = b.Rating * 2 }).Intersect(db.Blogs.Select(b => new { Id = b.Id, Twice = b.Rating + b.Rating })).Count();

    public const string FallbackName = "eta";

    // A captured local next to captured parameters, and a pattern variable captured by a second Where.
    public static async Task<List<int>> CapturedLocalAndParametersAsync(DiffDb db, string prefix, string name, Status? status)
    {
        var fallback = FallbackName;
        var query = db.Blogs.AsNoTracking().Where(b => b.IsActive && b.Name.StartsWith(prefix) && (b.Name == name || b.Name == fallback));
        if (status is { } wanted)
        {
            query = query.Where(b => b.Status == wanted);
        }

        return await query.OrderBy(b => b.Rating).ThenBy(b => b.Id).Select(b => b.Id).ToListAsync();
    }

    // A local declared in an inner block lives in a closure of its own, which reaches the parameters through the
    // method's closure.
    public static async Task<List<int>> CapturedLocalInBlockAsync(DiffDb db, string prefix, string name, Status? status)
    {
        try
        {
            var fallback = FallbackName;
            var query = db.Blogs.AsNoTracking().Where(b => b.IsActive && b.Name.StartsWith(prefix) && (b.Name == name || b.Name == fallback));
            if (status is { } wanted)
            {
                query = query.Where(b => b.Status == wanted && b.Name != name);
            }

            return await query.OrderBy(b => b.Rating).ThenBy(b => b.Id).Select(b => b.Id).ToListAsync();
        }
        catch (InvalidOperationException)
        {
            throw;
        }
    }

    // The null-forgiving operator only silences the compiler; the expression under it is translated as it is.
    public static List<string> NullForgivingSelect(DiffDb db) => db.Gadgets.Where(g => g.Code != null).OrderBy(g => g.Code!).Select(g => g.Code!).ToList();

    public static object NullForgivingMembers(DiffDb db)
        => db.Blogs.Select(b => new { b.Id, Views = b.Views!, Author = b.Author! }).OrderBy(x => x.Id).Select(x => new { x.Id, x.Views, Name = x.Author.Name }).ToList();

    public static object NullForgivingGroups(DiffDb db)
        => db.Blogs.GroupBy(b => b.Views!, b => b.Rating!).Select(g => new { g.Key, S = g.Sum() }).OrderBy(x => x.Key).ToList();

    public static int? NullForgivingMax(DiffDb db) => db.Blogs.Max(b => b.Views!);

    public static bool UnionNamesAny(DiffDb db, string name) => db.Blogs.Select(b => b.Name).Union(db.Posts.Select(p => p.Title)).Any(n => n == name);

    public static List<TicketId> UnionConvertedValues(DiffDb db, List<TicketId> ids) => db.Tickets.Select(t => t.Id).Union(ids).ToList();

    public static object GroupComputedElementRows(DiffDb db, int limit)
        => db.Blogs.GroupBy(b => b.Status, b => b.Rating * 2).Select(g => new { g.Key, Big = g.Where(v => v > limit).OrderBy(v => v).ToList() }).OrderBy(x => x.Key).ToList();

    public static object GroupComputedElementCount(DiffDb db, int limit)
        => db.Blogs.GroupBy(b => b.IsActive, b => (b.Views ?? 0) + b.Rating).Select(g => new { g.Key, Count = g.Where(v => v >= limit).Count() }).OrderBy(x => x.Key).ToList();

    public static object GroupComputedElementCaptured(DiffDb db, int factor)
        => db.Posts.GroupBy(p => p.BlogId, p => p.Id * 3).Select(g => new { g.Key, Ids = g.Where(v => v > factor).OrderByDescending(v => v).ToList() }).OrderBy(x => x.Key).ToList();

    public static object GroupCapturedKeyCount(DiffDb db, int offset)
        => db.Blogs.GroupBy(b => b.Rating + offset).Select(g => new { g.Key, Below = g.Count(b => b.Rating + 2 < g.Key), Same = g.Count(b => b.Rating + offset == g.Key) }).OrderBy(x => x.Key).ToList();

    public static object GroupCapturedKeyAnonymous(DiffDb db, int size)
        => db.Blogs.GroupBy(b => new { b.IsActive, Band = b.Rating / size }).Select(g => new { g.Key.IsActive, g.Key.Band, Above = g.Count(b => b.Rating > g.Key.Band), Total = g.Count() }).OrderBy(x => x.IsActive).ThenBy(x => x.Band).ToList();

    public static object GroupCapturedKeyDerived(DiffDb db, int offset)
        => db.Blogs.GroupBy(b => b.Posts.Count() + offset).Select(g => new { g.Key, Rated = g.Count(b => b.Rating < g.Key) }).OrderBy(x => x.Key).ToList();

    public static object GroupComputedElementSelect(DiffDb db)
        => db.Blogs.GroupBy(b => b.Status, b => b.Rating * 2).Select(g => new { g.Key, L = g.Select(v => v + 1).ToList() }).OrderBy(x => x.Key).ToList();

    public static object GroupComputedElementSelectOrdered(DiffDb db, int limit)
        => db.Blogs.GroupBy(b => b.Status, b => b.Rating * 2).Select(g => new { g.Key, L = g.Where(v => v > limit).OrderByDescending(v => v).Select(v => v.ToString()).ToList() }).OrderBy(x => x.Key).ToList();

    public static object GroupCapturedElement(DiffDb db, int factor)
        => db.Blogs.GroupBy(b => b.Status, b => b.Rating * factor).Select(g => new { g.Key, C = g.Count(v => v > 3), L = g.Where(v => v > 3).OrderBy(v => v).ToList(), S = g.Sum(), M = g.Max() }).OrderBy(x => x.Key).ToList();

    public static object GroupCapturedElementFirst(DiffDb db, int offset)
        => db.Blogs.GroupBy(b => b.IsActive, b => b.Rating + offset).Select(g => new { g.Key, Top = g.OrderByDescending(v => v).First(), All = g.ToList() }).OrderBy(x => x.Key).ToList();

    // An element selector that reads a variable through a navigation: the navigation is joined wherever the element is read.
    public static object GroupCapturedNavigationElement(DiffDb db, int factor)
        => db.Posts.GroupBy(p => p.BlogId, p => p.Blog.Rating * factor)
            .Select(g => new { g.Key, C = g.Count(v => v > 6), L = g.Where(v => v > 6).OrderBy(v => v).ToList(), S = g.Sum(), M = g.Max() })
            .OrderBy(x => x.Key).ToList();

    public static object GroupCapturedNavigationElementFirst(DiffDb db, string suffix)
        => db.Posts.GroupBy(p => p.Blog.Status, p => p.Blog.Name + suffix).Select(g => new { g.Key, First = g.OrderBy(v => v).First(), All = g.Select(v => v.Length).ToList() })
            .OrderBy(x => x.Key).ToList();

    public static object GroupCapturedOptionalNavigationElement(DiffDb db, int offset)
        => db.Blogs.GroupBy(b => b.IsActive, b => b.Author!.Id + offset).Select(g => new { g.Key, Ids = g.OrderBy(v => v).ToList(), C = g.Count(v => v > offset + 1) })
            .OrderBy(x => x.Key).ToList();

    public static object GroupComputedElementAggregates(DiffDb db)
        => db.Blogs.GroupBy(b => b.Status, b => (b.Views ?? 0) + b.Rating).Select(g => new { g.Key, S = g.Sum(), A = g.Average(), Lo = g.Min(v => v) }).OrderBy(x => x.Key).ToList();

    public static object GroupColumnElementCount(DiffDb db, int limit)
        => db.Blogs.GroupBy(b => b.Status, b => b.Rating).Select(g => new { g.Key, High = g.Count(r => r > limit), Low = g.Where(r => r <= limit).Count() }).OrderBy(x => x.Key).ToList();
}
