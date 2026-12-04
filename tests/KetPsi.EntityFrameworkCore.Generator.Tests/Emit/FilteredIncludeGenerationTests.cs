using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests.Emit;

/// <summary>Filtered includes: Where, then OrderBy and ThenBy, then Skip and Take on an included collection.</summary>
public sealed class FilteredIncludeGenerationTests
{
    [Theory]
    [InlineData("db.Blogs.Include(b => b.Posts.Where(p => p.Id > Limits.Max))", "IncludeFilter(\"b.Posts.Where(p => p.Id > Limits.Max)\", Template")]
    [InlineData("db.Blogs.Include(b => b.Posts.OrderByDescending(p => p.Id).ThenBy(p => p.BlogId).Take(3))", "CollectionOrdering(\"Id\", true), new global::KetPsi.EntityFrameworkCore.Infrastructure.CollectionOrdering(\"BlogId\", false)")]
    [InlineData("db.Blogs.Include(b => b.Posts.OrderBy(p => p.Id).Skip(1).Take(2))", "(int?)((1)), (int?)((2))")]
    [InlineData("db.Posts.Include(p => p.Blog).ThenInclude(b => b.Posts.Where(p => p.Id > 1))", "ThenInclude<global::App.Post, ")]
    public void FilteredInclude_IsTranslated(string query, string expected)
    {
        var run = GeneratorHost.Run(TestSources.WithBody($"var r = {query}.ToList();"));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    [Fact]
    public void CapturedCount_IsReadFromTheLambda()
    {
        var run = GeneratorHost.Run(TestSources.WithBody("var n = 2; var r = db.Blogs.Include(b => b.Posts.OrderBy(p => p.Id).Take(n)).ToList();"));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains("CapturedValues.ReadAll(navigationPropertyPath)", run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }
}
