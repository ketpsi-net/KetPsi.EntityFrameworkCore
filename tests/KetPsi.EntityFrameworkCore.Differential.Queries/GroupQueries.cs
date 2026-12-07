// GroupBy, compiled into both query builds like the rest of the catalog.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public sealed record StatusCount(Status Status, int Count);

public static partial class Queries
{
    // Keys and aggregates.
    public static object GroupKeyAndCount(DiffDb db) => db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static List<int> GroupKeyOnly(DiffDb db) => db.Blogs.GroupBy(b => b.Rating).Select(g => g.Key).ToList();

    public static object GroupAggregates(DiffDb db) => db.Blogs.GroupBy(b => b.Status).Select(g => new
    {
        g.Key,
        SumRating = g.Sum(b => b.Rating),
        AverageRating = g.Average(b => b.Rating),
        AveragePrice = g.Average(b => b.Price),
        SumPrice = g.Sum(b => b.Price),
        FirstCreated = g.Min(b => b.CreatedAt),
        MaxViews = g.Max(b => b.Views),
        SumViews = g.Sum(b => b.Views),
        AverageViews = g.Average(b => b.Views),
        MinName = g.Min(b => b.Name),
        Long = g.LongCount(),
    }).ToList();

    public static object GroupNullableKey(DiffDb db) => db.Blogs.GroupBy(b => b.Views).Select(g => new { g.Key, Count = g.Count(), MaxRating = g.Max(b => b.Rating) }).ToList();

    public static object GroupCompositeKey(DiffDb db)
        => db.Blogs.GroupBy(b => new { b.Status, b.IsActive }).Select(g => new { g.Key.Status, g.Key.IsActive, Count = g.Count() }).ToList();

    public static object GroupCompositeKeyWhole(DiffDb db) => db.Blogs.GroupBy(b => new { b.Status, b.IsActive }).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object GroupKeyThroughOptionalNavigation(DiffDb db) => db.Blogs.GroupBy(b => b.Author!.Name).Select(g => new { g.Key, Count = g.Count() }).ToList();

    // The blog is required and filtered: posts of a deleted blog are in no group, as in EF Core.
    public static object GroupKeyThroughRequiredNavigation(DiffDb db)
        => db.Posts.GroupBy(p => p.Blog.Name).Select(g => new { g.Key, Count = g.Count(), Titles = g.Select(p => p.Title).Distinct().Count() }).ToList();

    public static object GroupCountWithPredicate(DiffDb db, int rating)
        => db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, Rated = g.Count(b => b.Rating >= rating), Active = g.Where(b => b.IsActive).LongCount() }).ToList();

    public static object GroupDistinctCount(DiffDb db) => db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, Ratings = g.Select(b => b.Rating).Distinct().Count() }).ToList();

    public static object GroupComputed(DiffDb db, string suffix)
        => db.Blogs.GroupBy(b => b.Rating).Select(g => new { Label = g.Key + suffix, Twice = g.Count() * 2, Above = g.Sum(b => b.Rating) > Threshold }).ToList();

    // Where and OrderBy on the groups, before and after the Select.
    public static List<int> GroupHaving(DiffDb db, int min) => db.Blogs.GroupBy(b => b.Rating).Where(g => g.Count() >= min).Select(g => g.Key).ToList();

    public static object GroupHavingOnKey(DiffDb db)
        => db.Blogs.GroupBy(b => b.Views).Where(g => g.Key != 40 && g.Max(b => b.Rating) > 2).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object GroupWhereAfterSelect(DiffDb db, int min)
        => db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, Count = g.Count() }).Where(x => x.Count >= min || x.Key == 1).ToList();

    public static object GroupOrderByKey(DiffDb db) => db.Blogs.GroupBy(b => b.Rating).OrderBy(g => g.Key).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object GroupOrderByAggregate(DiffDb db)
        => db.Blogs.GroupBy(b => b.Rating).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object GroupOrderAfterSelect(DiffDb db)
        => db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, Total = g.Sum(b => b.Price) }).OrderByDescending(x => x.Total).ThenBy(x => x.Key).ToList();

    public static object GroupPaged(DiffDb db, int skip, int take)
        => db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, Count = g.Count() }).OrderBy(x => x.Key).Skip(skip).Take(take).ToList();

    public static object GroupFirst(DiffDb db) => db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, Count = g.Count() }).OrderByDescending(x => x.Key).First();

    // Terminals on the groups and on their projection.
    public static int GroupCount(DiffDb db) => db.Blogs.GroupBy(b => b.Rating).Count();

    public static Task<long> GroupLongCountAsync(DiffDb db) => db.Blogs.GroupBy(b => new { b.Status, b.IsActive }).LongCountAsync();

    public static bool GroupAny(DiffDb db, int min) => db.Blogs.GroupBy(b => b.Rating).Any(g => g.Count() > min);

    public static int GroupCountAfterSelect(DiffDb db) => db.Blogs.GroupBy(b => b.Status).Select(g => g.Key).Count();

    public static List<int> GroupDistinctAfterSelect(DiffDb db) => db.Blogs.GroupBy(b => b.Rating).Select(g => g.Count()).Distinct().ToList();

    public static int GroupMaxOfCounts(DiffDb db) => db.Blogs.GroupBy(b => b.Rating).Select(g => g.Count()).Max();

    // Operators before GroupBy, and the other overloads.
    public static object GroupWhereBefore(DiffDb db) => db.Blogs.Where(b => b.IsActive).GroupBy(b => b.Status).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object GroupTakeBefore(DiffDb db)
        => db.Blogs.OrderBy(b => b.Id).Take(4).GroupBy(b => b.Status).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object GroupIgnoringFilters(DiffDb db) => db.Blogs.IgnoreQueryFilters().GroupBy(b => b.Status).Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object GroupElementSelector(DiffDb db) => db.Blogs.GroupBy(b => b.Status, b => b.Rating).Select(g => new { g.Key, Sum = g.Sum(), Max = g.Max() }).ToList();

    public static object GroupResultSelector(DiffDb db) => db.Blogs.GroupBy(b => b.Status, (key, blogs) => new { key, Count = blogs.Count() }).ToList();

    public static object GroupElementAndResultSelector(DiffDb db)
        => db.Blogs.GroupBy(b => b.Status, b => b.Price, (key, prices) => new { key, Total = prices.Sum() }).OrderBy(x => x.Total).ToList();

    public static List<StatusCount> GroupRecord(DiffDb db) => db.Blogs.GroupBy(b => b.Status).Select(g => new StatusCount(g.Key, g.Count())).ToList();

    public static object GroupEmpty(DiffDb db) => db.Blogs.Where(b => b.Rating > 100).GroupBy(b => b.Status).Select(g => new { g.Key, Max = g.Max(b => b.Rating) }).ToList();

    public static Task<List<int>> GroupToListAsync(DiffDb db) => db.Blogs.GroupBy(b => b.Rating).Select(g => g.Count()).ToListAsync();

    // The groups themselves: read ordered by the key and grouped in memory, with tracked elements.
    // Aggregates of values computed from each row, or read through a navigation, which keeps the rows without one.
    public static object GadgetComputedAggregates(DiffDb db, int factor)
        => db.Gadgets.GroupBy(g => g.CategoryId).Select(g => new
        {
            g.Key,
            Total = g.Sum(x => x.Price * x.Quantity),
            Longest = g.Max(x => x.Name.Length),
            Scaled = g.Average(x => x.Quantity * factor),
            Shortest = g.Min(x => x.Name.Trim()),
        }).ToList();

    public static object GadgetComputedAggregateHaving(DiffDb db)
        => db.Gadgets.GroupBy(g => g.CategoryId).Where(g => g.Sum(x => x.Price * x.Quantity) > 100).OrderByDescending(g => g.Sum(x => x.Stock * 2))
            .Select(g => new { g.Key, Count = g.Count() }).ToList();

    public static object PostBlogRatings(DiffDb db)
        => db.Posts.GroupBy(p => p.BlogId).Select(g => new { g.Key, Count = g.Count(), Sum = g.Sum(p => p.Blog.Rating), Max = g.Max(p => (int?)p.Blog.Rating) }).ToList();

    public static object PostBlogNames(DiffDb db)
        => db.Posts.GroupBy(p => p.Title.Length > 5).Select(g => new { g.Key, Name = g.Max(p => p.Blog.Name), Views = g.Sum(p => p.Blog.Views) }).ToList();

    public static object CommentPostBlogRatings(DiffDb db)
        => db.Comments.GroupBy(c => c.PostId).Select(g => new { g.Key, Rating = g.Average(c => (double?)c.Post.Blog.Rating) }).ToList();

    // The rows of each group inside a Select: read with one more statement and matched to the groups by key.
    public static object GroupFirstGadgets(DiffDb db)
        => db.Gadgets.GroupBy(g => g.CategoryId).Select(g => new { g.Key, First = g.OrderBy(x => x.Id).First() }).ToList();

    public static object GroupFirstGadgetsNoTracking(DiffDb db)
        => db.Gadgets.AsNoTracking().GroupBy(g => g.CategoryId).Select(g => g.OrderByDescending(x => x.Price).First()).ToList();

    public static object GroupFirstNames(DiffDb db)
        => db.Gadgets.GroupBy(g => g.CategoryId).Select(g => new { g.Key, Name = g.OrderByDescending(x => x.Price).Select(x => x.Name).FirstOrDefault() }).ToList();

    public static object GroupGadgetLists(DiffDb db)
        => db.Gadgets.AsNoTracking().GroupBy(g => g.CategoryId).Select(g => new { g.Key, Count = g.Count(), All = g.OrderBy(x => x.Id).ToList() }).ToList();

    public static object GroupNameArrays(DiffDb db)
        => db.Gadgets.GroupBy(g => g.Quantity > 5).Select(g => new { g.Key, Names = g.OrderBy(x => x.Name).Select(x => x.Name).ToArray() }).ToList();

    public static object GroupFilteredIds(DiffDb db, int min)
        => db.Gadgets.GroupBy(g => g.CategoryId).Where(g => g.Count() > 1)
            .Select(g => new { g.Key, Ids = g.Where(x => x.Quantity > min).OrderBy(x => x.Id).Select(x => x.Id).ToList() }).ToList();

    public static object GroupNullableKeyIds(DiffDb db)
        => db.Blogs.GroupBy(b => b.AuthorId).Select(g => new { g.Key, Ids = g.OrderBy(b => b.Id).Select(b => new { b.Id, b.Name }).ToList() }).ToList();

    public static object GroupFirstEmptyAfterWhere(DiffDb db)
        => db.Gadgets.GroupBy(g => g.CategoryId).Select(g => new { g.Key, Big = g.Where(x => x.Price > 50).OrderBy(x => x.Id).Select(x => x.Name).FirstOrDefault() }).ToList();

    public static List<IGrouping<Status, Blog>> Groups(DiffDb db) => db.Blogs.GroupBy(b => b.Status).ToList();

    // The groups of a computed key: each row's key is read as it is grouped by, its expression or its derived column.
    public static List<IGrouping<int, Gadget>> GroupsOfComputedKey(DiffDb db) => db.Gadgets.GroupBy(g => g.CreatedAt.Day % 2).ToList();

    public static object GroupsOfComputedCompositeKey(DiffDb db)
        => db.Gadgets.AsNoTracking().GroupBy(g => new { Big = g.Quantity > 5, g.CategoryId }).ToList();

    public static List<IGrouping<int, Blog>> GroupsOfCollectionKey(DiffDb db) => db.Blogs.AsNoTracking().GroupBy(b => b.Posts.Count()).ToList();

    public static List<IGrouping<int, string>> GroupsOfConstantKey(DiffDb db) => db.Gadgets.GroupBy(g => 1, g => g.Name).ToList();

    // GroupBy right after Select groups the entities, with the Select as their element selector, as EF Core does.
    public static object GroupByAfterSelect(DiffDb db)
        => db.Gadgets.Select(g => new { g.CategoryId, g.Quantity, g.Price }).GroupBy(x => x.CategoryId)
            .Select(g => new { g.Key, Quantity = g.Sum(x => x.Quantity), Max = g.Max(x => x.Price), Count = g.Count() }).ToList();

    public static object GroupByAfterSelectThroughNavigation(DiffDb db)
        => db.Posts.Select(p => new { p.Blog.Name, p.Id }).GroupBy(x => x.Name).Where(g => g.Count() > 1).Select(g => new { g.Key, Count = g.Count(), Last = g.Max(x => x.Id) }).ToList();

    public static object GroupByAfterSelectOfOneColumn(DiffDb db)
        => db.Gadgets.Select(g => g.Quantity).GroupBy(q => q > 5).Select(g => new { g.Key, Sum = g.Sum() }).ToList();

    public static object GroupsAfterSelect(DiffDb db)
        => db.Gadgets.Select(g => new { g.CategoryId, g.Name }).GroupBy(x => x.CategoryId).ToList();

    public static object GroupByAfterSelectWithResult(DiffDb db)
        => db.Gadgets.Select(g => new { g.CategoryId, g.Stock }).GroupBy(x => x.CategoryId, (key, g) => new { key, Stock = g.Sum(x => x.Stock) }).ToList();

    public static List<IGrouping<Status, Blog>> GroupsNoTracking(DiffDb db) => db.Blogs.AsNoTracking().GroupBy(b => b.Status).ToList();

    public static List<IGrouping<int, Blog>> GroupsIdentityResolution(DiffDb db) => db.Blogs.AsNoTrackingWithIdentityResolution().GroupBy(b => b.Rating).ToList();

    // EF Core cannot read a null into a nullable value-type key of groups returned directly, and throws; so does KetPsi.
    public static List<IGrouping<int?, Blog>> GroupsNullableKey(DiffDb db) => db.Blogs.AsNoTracking().GroupBy(b => b.AuthorId).ToList();

    public static List<IGrouping<string, Blog>> GroupsNullableReferenceKey(DiffDb db) => db.Blogs.AsNoTracking().GroupBy(b => b.Author!.Name).ToList();

    public static List<IGrouping<int?, int>> GroupsNullableKeyElement(DiffDb db) => db.Blogs.GroupBy(b => b.AuthorId, b => b.Id).ToList();

    public static List<IGrouping<Status, string>> GroupsElementSelector(DiffDb db) => db.Blogs.GroupBy(b => b.Status, b => b.Name).ToList();

    public static Task<IGrouping<int, Blog>[]> GroupsAsync(DiffDb db) => db.Blogs.AsNoTracking().GroupBy(b => b.Rating).ToArrayAsync();

    public static object GroupsCompositeKey(DiffDb db) => db.Blogs.AsNoTracking().GroupBy(b => new { b.Status, b.IsActive }).ToList();

    public static List<IGrouping<Status, Blog>> GroupsAfterOrderBy(DiffDb db) => db.Blogs.AsNoTracking().OrderBy(b => b.Name).GroupBy(b => b.Status).ToList();

    public static List<IGrouping<Status, Blog>> GroupsWithInclude(DiffDb db) => db.Blogs.AsNoTracking().Include(b => b.Author).GroupBy(b => b.Status).ToList();

    public static List<string> GroupsEnumerated(DiffDb db)
    {
        var groups = new List<string>();
        foreach (var group in db.Blogs.AsNoTracking().GroupBy(b => b.Rating))
        {
            groups.Add(group.Key + ":" + group.Count());
        }

        return groups;
    }
}
