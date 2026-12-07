using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests.Emit;

/// <summary>GroupJoin followed by SelectMany: a left join through DefaultIfEmpty(), an inner join without it.</summary>
public sealed class LeftJoinGenerationTests
{
    private const string GroupJoin = "db.Blogs.GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => new { b, ps })";

    [Theory]
    [InlineData(".SelectMany(x => x.ps.DefaultIfEmpty(), (x, p) => new { x.b.Id, Post = (int?)p!.Id })", "JoinKind.Left")]
    [InlineData(".SelectMany(x => x.ps, (x, p) => new { x.b.Name, p.Id })", "JoinKind.Inner")]
    [InlineData(".SelectMany(x => x.ps.DefaultIfEmpty(), (x, p) => new { x.b, p }).Where(x => x.p == null).Select(x => x.b.Id)", "NullCheckTemplate(\"$0\", isNull: true)")]
    [InlineData(".SelectMany(x => x.ps.DefaultIfEmpty(), (x, p) => new { x.b.Id, Title = p == null ? \"none\" : p.Name })", "\"$0.<key>\"")]
    [InlineData(".SelectMany(x => x.ps.DefaultIfEmpty(), (x, p) => new { x.b.Id, Post = (int?)p!.Id }).OrderBy(x => x.Id).ThenBy(x => x.Post)", "ThenBy(query, \"$0.Id\")")]
    public void GroupJoinThenSelectMany_JoinsTheGroup(string selectMany, string expected)
    {
        var run = GeneratorHost.Run(TestSources.WithBody($"var r = {GroupJoin}{selectMany}.ToList();").Replace(
            "public Blog Blog { get; set; } = null!;", "public Blog Blog { get; set; } = null!;\n    public string Name { get; set; } = \"\";", StringComparison.Ordinal));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("db.Blogs.SelectMany(b => b.Posts).Select(p => p.Id)", "SelectMany(\n                query,\n                \"Posts\",\n                global::KetPsi.EntityFrameworkCore.Infrastructure.JoinKind.Inner")]
    [InlineData("db.Blogs.SelectMany(b => b.Posts.Where(p => p.Id > Limits.Max).DefaultIfEmpty(), (b, p) => new { b.Id, Post = (int?)p!.Id })", "JoinKind.Left")]
    [InlineData("db.Blogs.SelectMany(b => b.Posts.Where(p => p.Id > Limits.Max), (b, p) => new { b.Id, P = p.Id })", "WriteRowSelectManyValues(collectionSelector)")]
    [InlineData("db.Blogs.SelectMany(b => db.Posts, (b, p) => new { B = b.Id, P = p.Id })", "JoinKind.Cross")]
    [InlineData("db.Blogs.SelectMany(b => b.Posts).SelectMany(p => p.Blog.Posts).Select(p => p.Id)", "\"$0.Blog.Posts\"")]
    [InlineData("db.Blogs.LeftJoin(db.Posts, b => b.Id, p => p.BlogId, (b, p) => new { b.Id, Post = (int?)p!.Id })", "JoinKind.Left")]
    [InlineData("db.Blogs.SelectMany(b => db.Posts.Where(p => p.Id > b.Id), (b, p) => new { B = b.Id, P = p.Id })", "PropertyValueTemplate(\"^Id\")")]
    [InlineData("db.Blogs.SelectMany(b => b.Posts.Where(p => p.Id > b.Id), (b, p) => new { B = b.Id, P = p.Id })", "PropertyValueTemplate(\"^Id\")")]
    [InlineData("db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id).DefaultIfEmpty(), (b, p) => new { b.Id, P = (int?)p!.Id })", "JoinKind.Left")]
    [InlineData("db.Blogs.SelectMany(b => b.Posts.OrderByDescending(p => p.Id).Skip(1).Take(2), (b, p) => new { b.Id, P = p.Id })", "CollectionOrdering(\"Id\", true) },")]
    [InlineData("db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id).OrderBy(p => p.Id).Take(1), (b, p) => new { b.Id, P = p.Id })", "WriteRowSelectManyTake(collectionSelector)")]
    [InlineData("db.Posts.RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { b.Id, P = (int?)p!.Id })", "JoinKind.Right")]
    [InlineData("db.Blogs.Select(b => new { b.Id }).SelectMany(x => db.Posts.Where(p => p.BlogId == x.Id), (x, p) => p.Id)", "PropertyValueTemplate(\"^Id\")")]
    [InlineData("db.Blogs.Select(b => new { b }).SelectMany(x => db.Posts.Where(p => p.BlogId == x.b.Id), (x, p) => p.Id)", "PropertyValueTemplate(\"^Id\")")]
    [InlineData("db.Posts.Join(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { p, b }).SelectMany(x => db.Posts.Where(q => q.Id > x.b.Id), (x, q) => q.Id)", "PropertyValueTemplate(\"^$0.Id\")")]
    public void SelectManyAndLeftJoin_AreJoins(string query, string expected)
    {
        var run = GeneratorHost.Run(TestSources.WithBody($"var r = {query}.ToList();"));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, run.Generated(InterceptorEmitter.HintName).ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("db.Posts.Join(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { p, N = b.Id + 1 }).SelectMany(x => db.Posts.Where(q => q.Id > x.N), (x, q) => q.Id)", "db.Posts.Where(q => q.Id > x.N)")]
    [InlineData("db.Blogs.SelectMany(b => b.Posts.Take(2).OrderBy(p => p.Id), (b, p) => p.Id)", "b.Posts.Take(2).OrderBy(p => p.Id)")]
    [InlineData("db.Posts.OrderBy(p => p.Id).RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => b.Id)", "db.Posts.OrderBy(p => p.Id).RightJoin(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => b.Id)")]
    [InlineData("db.Blogs.SelectMany(b => new[] { b.Id }, (b, i) => i)", "new[] { b.Id }")]
    public void UnsupportedSelectMany_IsKP2012(string query, string text)
    {
        var run = GeneratorHost.Run(TestSources.WithBody($"var r = {query}.ToList();"));

        var diagnostic = run.Diagnostics.First(static d => d.Id == "KP2012");
        Assert.Equal(text, run.TextAt(diagnostic));
    }

    [Theory]
    [InlineData("new { b.Id, Count = ps.Count() }", "CountValueTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.CollectionTemplate(typeof(global::App.Post)")]
    [InlineData("new { b.Id, Max = ps.Where(p => p.Id > Limits.Max).Max(p => (int?)p.Id) }", "CollectionAggregateTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.CollectionTemplate(typeof(global::App.Post)")]
    [InlineData("new { b.Id, Ids = ps.Select(p => p.Id).ToList() }", "SetCollection(typeof(global::App.Post), new string[] { \"Id\" }, new string[] { \"BlogId\" }")]
    public void GroupJoinReadingItsGroup_SelectsTheOuterEntity(string result, string expected)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(
            $"var r = db.Blogs.GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => {result}).OrderBy(x => x.Id).ToList();"));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    [Fact]
    public void SecondGroupJoin_ReadsTheFirstJoinsEntity()
    {
        var run = GeneratorHost.Run(TestSources.WithBody(
            $"var r = {GroupJoin}.SelectMany(x => x.ps.DefaultIfEmpty(), (x, p) => new {{ x.b, p }})" +
            ".GroupJoin(db.Blogs, x => x.p!.BlogId, b2 => b2.Id, (x, bs) => new { x.b, x.p, bs })" +
            ".SelectMany(x => x.bs.DefaultIfEmpty(), (x, b2) => new { A = x.b.Id, B = (int?)b2!.Id }).ToList();"));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        var generated = run.Generated(InterceptorEmitter.HintName);
        Assert.Contains("new string[] { \"$0.BlogId\" }", generated, StringComparison.Ordinal);
        Assert.Contains("\"$1.Id\"", generated, StringComparison.Ordinal);
    }
}
