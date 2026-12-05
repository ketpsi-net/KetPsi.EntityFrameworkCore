using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests.Emit;

/// <summary>Query batches and pages take queries the generator translated, and are left as they are themselves.</summary>
public sealed class QueryBatchGenerationTests
{
    [Fact]
    public void BatchTerminals_AreNotOperators_AndTheirQueriesAreIntercepted()
    {
        var run = GeneratorHost.Run(TestSources.WithBody("""
            var batch = db.CreateQueryBatch();
            var count = batch.Count(db.Blogs.Where(b => b.Rating > 3));
            var first = batch.FirstOrDefault(db.Blogs.OrderBy(b => b.Name));
            var names = batch.ToList(db.Blogs.Select(b => b.Name));
            var total = batch.Sum(db.Blogs.Select(b => b.Price));
            var top = batch.Max(db.Blogs.Select(b => b.Rating));
            var any = batch.Any(db.Posts);
            await batch.ExecuteAsync(ct);
            var page = await db.Blogs.Where(b => b.IsActive).OrderBy(b => b.Id).ToPageAsync(2, 20, ct);
            var syncPage = db.Posts.OrderBy(p => p.Id).ToPage(1, 10);
            """));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        var interceptors = run.Generated(InterceptorEmitter.HintName);
        Assert.Contains("SqlQuery.Where(", interceptors, StringComparison.Ordinal);
        Assert.Contains("SqlQuery.OrderBy(", interceptors, StringComparison.Ordinal);
        Assert.DoesNotContain("SqlQuery.Count(", interceptors, StringComparison.Ordinal);
        Assert.DoesNotContain("SqlQuery.FirstOrDefault(", interceptors, StringComparison.Ordinal);
        Assert.DoesNotContain("Aggregate(", interceptors, StringComparison.Ordinal);
    }
}
