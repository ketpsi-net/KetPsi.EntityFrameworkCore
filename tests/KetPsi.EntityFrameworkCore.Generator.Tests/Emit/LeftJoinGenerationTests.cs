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
