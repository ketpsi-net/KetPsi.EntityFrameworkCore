// Many-to-many navigations, included and projected: through the PostTag join class and through the LabelPosts join
// EF Core maps without a class. Tracking queries track the join rows too, as EF Core does; the hidden tag's filter and
// the soft-deleted posts' filter apply.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Post> IncludePostTags(DiffDb db) => db.Posts.Include(p => p.Tags).ToList();

    public static List<Post> IncludePostTagsNoTracking(DiffDb db) => db.Posts.AsNoTracking().Include(p => p.Tags).ToList();

    public static List<Post> IncludePostTagsIdentityResolution(DiffDb db) => db.Posts.AsNoTrackingWithIdentityResolution().Include(p => p.Tags).ToList();

    public static List<Tag> IncludeTagPosts(DiffDb db) => db.Tags.Include(t => t.Posts).ToList();

    public static List<Blog> IncludeBlogPostsThenTags(DiffDb db) => db.Blogs.Include(b => b.Posts).ThenInclude(p => p.Tags).ToList();

    public static List<Post> IncludePostTagsPaged(DiffDb db) => db.Posts.Include(p => p.Tags).OrderBy(p => p.Id).Skip(1).Take(3).ToList();

    public static List<Post> IncludePostLabels(DiffDb db) => db.Posts.Include(p => p.Labels).ToList();

    public static List<Post> IncludePostLabelsNoTracking(DiffDb db) => db.Posts.AsNoTracking().Include(p => p.Labels).ToList();

    public static List<Label> IncludeLabelPosts(DiffDb db) => db.Labels.Include(l => l.Posts).ToList();

    public static object SelectPostTagNames(DiffDb db) => db.Posts.Select(p => new { p.Id, Tags = p.Tags.Select(t => t.Name).ToList() }).ToList();

    public static object SelectPostTagsFiltered(DiffDb db, string name)
        => db.Posts.Select(p => new { p.Id, Tags = p.Tags.Where(t => t.Name != name).OrderByDescending(t => t.Name).Select(t => t.Id).ToArray() }).ToList();

    public static object SelectPostTagEntities(DiffDb db) => db.Posts.Select(p => new { p.Id, p.Tags }).ToList();

    public static object SelectManyPostTags(DiffDb db) => db.Posts.SelectMany(p => p.Tags, (p, t) => new { p.Id, Tag = t.Name }).ToList();

    public static object SelectManyPostTagsFiltered(DiffDb db, string name)
        => db.Posts.SelectMany(p => p.Tags.Where(t => t.Name != name), (p, t) => new { p.Id, Tag = t.Id }).ToList();

    public static List<int> SelectManyPostLabelIds(DiffDb db) => db.Posts.SelectMany(p => p.Labels).Select(l => l.Id).ToList();

    public static List<int> PostsWithLabel(DiffDb db, string name) => db.Posts.Where(p => p.Labels.Any(l => l.Name == name)).Select(p => p.Id).ToList();

    public static object SelectPostLabelNames(DiffDb db) => db.Posts.Select(p => new { p.Id, Labels = p.Labels.Select(l => l.Name).ToList() }).ToList();
}
