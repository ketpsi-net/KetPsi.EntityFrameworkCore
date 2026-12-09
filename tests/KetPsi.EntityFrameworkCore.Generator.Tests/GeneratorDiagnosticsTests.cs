using KetPsi.EntityFrameworkCore.Generator.Discovery;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;
using Microsoft.CodeAnalysis;

namespace KetPsi.EntityFrameworkCore.Generator.Tests;

public sealed class GeneratorDiagnosticsTests
{
    [Theory]
    [InlineData("var r = db.Blogs.AsNoTracking().Where(b => b.Rating > 3).OrderBy(b => b.Name).ThenByDescending(b => b.Id).Skip(1).Take(2).ToList();")]
    [InlineData("var r = db.Blogs.AsNoTracking().OrderByDescending(b => b.Rating).ThenBy(b => b.Id).ToArray();")]
    [InlineData("var r = await db.Blogs.AsNoTracking().FirstOrDefaultAsync(b => b.Id == 1, ct);")]
    [InlineData("var r = await db.Blogs.AsNoTracking().ToListAsync(ct);")]
    [InlineData("var r = await db.Blogs.AsNoTracking().ToArrayAsync(ct);")]
    [InlineData("var r = await db.Blogs.AsNoTracking().SingleOrDefaultAsync(ct);")]
    [InlineData("var r = await db.Blogs.LongCountAsync(b => b.IsActive, ct);")]
    [InlineData("var r = db.Blogs.IgnoreQueryFilters().Count();")]
    [InlineData("var r = db.Blogs.IgnoreQueryFilters([\"SoftDelete\"]).Any(b => b.IsActive);")]
    [InlineData("var r = db.Blogs.AsNoTracking().WhereIf(ct.CanBeCanceled, b => b.IsActive).First();")]
    [InlineData("var r = db.Blogs.AsNoTracking().Single(b => b.Id == 2);")]
    [InlineData("var r = db.Blogs.OrderBy(b => b.Name).Last();")]
    [InlineData("var r = db.Blogs.Find(1);")]
    [InlineData("var r = db.Blogs.Where(b => b.Id == 1).ExecuteDelete();")]
    [InlineData("var r = await db.Posts.Where(p => p.Blog.Name == \"x\").IgnoreQueryFilters().ExecuteDeleteAsync(ct);")]
    [InlineData("var r = db.Blogs.OrderBy(b => b.Id).Skip(1).Take(2).ExecuteDelete();")]
    [InlineData("var r = db.Posts.Include(p => p.Blog).ExecuteDelete();")]
    [InlineData("var r = db.Set<Post>().Find(1, 2);")]
    [InlineData("var r = await db.Blogs.FindAsync(1);")]
    [InlineData("var r = await db.Blogs.FindAsync([1], ct);")]
    [InlineData("var r = db.Posts.Where(p => p.Blog.Name == \"x\" && p.Blog.Author != null).OrderBy(p => p.Blog.Rating).ToList();")]
    [InlineData("var r = db.Posts.WhereIf(true, p => p.Blog.Views.HasValue && !p.Blog.IsActive).ToList();")]
    [InlineData("var r = await db.Posts.CountAsync(p => p.Blog.Author!.Id == 1, ct);")]
    [InlineData("var r = db.Posts.Where(p => p.Blog.Rating > 1).Select(p => new { p.Id, p.Blog.Name }).ToList();")]
    [InlineData("var r = db.Posts.Where(p => p.Blog.IsActive).GroupBy(p => p.Blog.Name).Select(g => g.Count()).ToList();")]
    [InlineData("var r = db.Blogs.OrderBy(b => b.Name).LastOrDefault(b => b.IsActive);")]
    [InlineData("var r = await db.Blogs.OrderBy(b => b.Id).Skip(2).LastAsync(b => b.Rating > 1, ct);")]
    [InlineData("var r = await db.Blogs.OrderBy(b => b.Id).LastOrDefaultAsync(ct);")]
    [InlineData("var r = db.Blogs.OrderBy(b => b.Id).Select(b => new { b.Id, b.Name }).LastOrDefault();")]
    [InlineData("var r = await db.Blogs.OrderBy(b => b.Id).Select(b => b.Name).LastAsync(ct);")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, C = g.Count() }).OrderBy(x => x.C).Last();")]
    [InlineData("IQueryable<Blog> q = db.Blogs.AsNoTracking(); if (ct.CanBeCanceled) { q = q.Where(b => b.IsActive); } var r = q.ToList();")]
    [InlineData("var r = db.Blogs.AsNoTracking().AsEnumerable().Where(b => b.IsActive).ToList();")]
    [InlineData("var r = db.Blogs.IgnoreAutoIncludes().Where(b => b.IsActive).ToList();")]
    [InlineData("var r = await db.Posts.AsNoTracking().IgnoreAutoIncludes().Include(p => p.Blog).FirstAsync(ct);")]
    public void SupportedQuery_ReportsNothing(string body)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        Assert.Empty(run.Diagnostics);
    }

    [Theory]
    [InlineData("var r = db.Blogs.Cast<Blog>().ToList();", "Cast")]
    [InlineData("var r = db.Blogs.SelectMany((b, i) => b.Posts).ToList();", "SelectMany")]
    [InlineData("var r = db.Blogs.DistinctBy(b => b.Rating).ToList();", "DistinctBy")]
    [InlineData("var r = db.Blogs.Max();", "Max")]
    [InlineData("var r = db.Blogs.SkipLast(1).ToList();", "SkipLast")]
    [InlineData("var r = db.Blogs.UnionBy(db.Blogs, b => b.Id).ToList();", "UnionBy")]
    [InlineData("var r = db.Blogs.TemporalAll().ToList();", "TemporalAll")]
    [InlineData("var r = db.Blogs.AsEnumerable().ToList();", "AsEnumerable")]
    [InlineData("var r = await db.Blogs.MaxAsync(ct);", "MaxAsync")]
    [InlineData("var r = Queryable.Cast<Blog>(db.Blogs).ToList();", "Cast")]
    public void UnsupportedOperator_ReportsKP1001AtOperatorName(string body, string operatorName)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP1001", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(operatorName, run.TextAt(diagnostic));
        Assert.Equal($"The query operator '{operatorName}' is not supported by KetPsi.EntityFrameworkCore", diagnostic.GetMessage());
    }

    [Theory]
    [InlineData("var r = db.Blogs.Include(b => b.Posts).ToList();")]
    [InlineData("var r = db.Blogs.Include(b => b.Author).AsNoTracking().ToList();")]
    [InlineData("var r = db.Blogs.Include(b => b.Posts).ThenInclude(p => p.Blog).ThenInclude(b => b.Author).ToList();")]
    [InlineData("var r = db.Posts.Include(p => p.Blog).ThenInclude(b => b.Posts).Include(p => p.Blog).ToList();")]
    [InlineData("var r = db.Blogs.Include(b => b.Posts).AsSplitQuery().ToList();")]
    [InlineData("var r = db.Blogs.AsSingleQuery().Include(b => b.Posts).First();")]
    [InlineData("var r = await db.Blogs.Include(b => b.Posts).ToListAsync(ct);")]
    [InlineData("var r = db.Posts.Include(p => p.Blog.Author).ToList();")]
    [InlineData("var r = db.Posts.Include(p => p.Blog.Posts.Where(x => x.Id > 1)).ToList();")]
    [InlineData("var r = db.Blogs.Include(\"Posts\").ToList();")]
    [InlineData("var path = \"Posts.Blog\"; var r = db.Blogs.Include(path).Where(b => b.IsActive).ToList();")]
    [InlineData("var r = db.Blogs.TagWith(\"x\").Where(b => b.IsActive).TagWithCallSite().ToList();")]
    [InlineData("var r = db.Blogs.Select(b => b.Name).TagWith(\"x\").ToList();")]
    [InlineData("var r = db.Blogs.AsAsyncEnumerable();")]
    [InlineData("var r = db.Blogs.Where(b => b.IsActive).AsAsyncEnumerable();")]
    [InlineData("var r = db.Blogs.Select(b => b.Name).AsAsyncEnumerable();")]
    public void SupportedIncludes_ReportNothing(string body)
        => Assert.Empty(GeneratorHost.Run(TestSources.WithBody(body)).Diagnostics);

    [Theory]
    [InlineData("var r = db.Blogs.Include(b => b.Posts.Distinct()).ToList();", "b => b.Posts.Distinct()", IncludePathTranslator.ReasonFiltered)]
    [InlineData("var r = db.Blogs.Include(b => b.Posts.Take(1).Where(p => p.Id > 1)).ToList();", "b => b.Posts.Take(1).Where(p => p.Id > 1)", IncludePathTranslator.ReasonFiltered)]
    [InlineData("var r = db.Blogs.Include(b => b.Name).ToList();", "b => b.Name", IncludePathTranslator.ReasonNotNavigation)]
    [InlineData("var r = db.Blogs.Include(b => b.Posts).ThenInclude(p => p.BlogId).ToList();", "p => p.BlogId", IncludePathTranslator.ReasonNotNavigation)]
    [InlineData("var r = db.Blogs.Include(b => b).ToList();", "b => b", IncludePathTranslator.ReasonNotNavigation)]
    public void UnsupportedIncludePath_ReportsKP1002(string body, string path, string reason)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP1002", diagnostic.Id);
        Assert.Equal(path, run.TextAt(diagnostic));
        Assert.Equal($"The include path '{path}' is not supported: {reason}", diagnostic.GetMessage());
    }

    [Theory]
    [InlineData("var r = db.Blogs.FromSqlRaw(\"SELECT * FROM Blogs\").ToList();")]
    [InlineData("var r = db.Blogs.FromSqlRaw(\"SELECT * FROM Blogs WHERE Rating > {0}\", 3).Where(b => b.IsActive).OrderBy(b => b.Name).ToList();")]
    [InlineData("var min = 3; var r = await db.Blogs.FromSql($\"SELECT * FROM Blogs WHERE Rating > {min}\").AsNoTracking().FirstOrDefaultAsync(ct);")]
    [InlineData("var name = \"x\"; var r = db.Blogs.FromSqlInterpolated($\"SELECT * FROM Blogs WHERE Name = {name}\").Count();")]
    [InlineData("var r = db.Blogs.FromSql($\"SELECT * FROM Blogs\").Include(b => b.Posts).Select(b => new { b.Name, b.Author }).ToList();")]
    [InlineData("var r = db.Posts.FromSql($\"SELECT * FROM Posts\").Where(p => p.Blog.Rating > 2).ExecuteDelete();")]
    [InlineData("var r = db.Posts.Join(db.Blogs.FromSql($\"SELECT * FROM Blogs\").Where(b => b.IsActive), p => p.BlogId, b => b.Id, (p, b) => b.Name).ToList();")]
    [InlineData("IQueryable<Blog> q = db.Blogs.FromSqlRaw(\"SELECT * FROM Blogs\"); q = q.Where(b => b.IsActive); var r = q.ToList();")]
    [InlineData("var r = db.Blogs.FromSql($\"SELECT * FROM Blogs\").GroupBy(b => b.Status).Select(g => g.Count()).ToList();")]
    public void RawSql_IsInterceptedAndComposes(string body)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
    }

    [Theory]
    [InlineData("Expression<Func<Blog, bool>> p = b => b.IsActive; var r = db.Blogs.AsNoTracking().Where(p).ToList();", "p", "predicate", "Where")]
    [InlineData("Expression<Func<Blog, int>> k = b => b.Id; var r = db.Blogs.AsNoTracking().OrderBy(k).ToList();", "k", "keySelector", "OrderBy")]
    [InlineData("Expression<Func<Blog, bool>> p = b => b.IsActive; var r = db.Blogs.Count(p);", "p", "predicate", "Count")]
    [InlineData("Expression<Func<Blog, bool>> p = b => b.IsActive; var r = await db.Blogs.AnyAsync(p, ct);", "p", "predicate", "AnyAsync")]
    [InlineData("Expression<Func<Blog, bool>> p = b => b.IsActive; var r = db.Blogs.AsNoTracking().WhereIf(true, p).ToList();", "p", "predicate", "WhereIf")]
    public void PredicateNotLambda_ReportsKP1005AtArgument(string body, string argumentText, string parameterName, string operatorName)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP1005", diagnostic.Id);
        Assert.Equal(argumentText, run.TextAt(diagnostic));
        Assert.Equal(
            $"The '{parameterName}' argument of '{operatorName}' must be a lambda expression written at the call site, not a variable or a method",
            diagnostic.GetMessage());
    }

    [Fact]
    public void ParenthesizedLambda_IsAccepted()
        => Assert.Empty(GeneratorHost.Run(TestSources.WithBody("var r = db.Blogs.AsNoTracking().Where((b => b.IsActive)).ToList();")).Diagnostics);

    [Theory]
    [InlineData("var r = db.Blogs.AsNoTracking().Where((b, i) => i > 1).ToList();", "Where", "predicates that take the element index are not supported")]
    [InlineData("var r = db.Blogs.AsNoTracking().OrderBy(b => b.Name, StringComparer.Ordinal).ToList();", "OrderBy", "custom comparers are not supported")]
    [InlineData("var r = db.Blogs.AsNoTracking().Take(1..3).ToList();", "Take", "only an int count is supported")]
    [InlineData("var r = db.Blogs.FirstOrDefault(new Blog());", "FirstOrDefault", "overloads with a default value are not supported")]
    public void UnsupportedOverload_ReportsKP1006(string body, string operatorName, string reason)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP1006", diagnostic.Id);
        Assert.Equal(operatorName, run.TextAt(diagnostic));
        Assert.Equal($"This overload of '{operatorName}' is not supported: {reason}", diagnostic.GetMessage());
    }

    [Fact]
    public void SeveralUnsupportedOperators_ReportEach()
    {
        var run = GeneratorHost.Run(TestSources.WithBody("var r = db.Blogs.Include(b => b.Name).Cast<Blog>().ToList();"));

        Assert.Equal(["KP1002", "KP1001"], run.Diagnostics.OrderBy(d => d.Location.SourceSpan.Start).Select(d => d.Id));
    }

    [Theory]
    [InlineData("var r = new List<int>().AsQueryable().Select(x => x).ToList();")]
    [InlineData("var r = new List<Blog>().Where(b => b.IsActive).Select(b => b.Id).ToList();")]
    public void NonEntityQuery_IsIgnored(string body)
        => Assert.Empty(GeneratorHost.Run(TestSources.WithBody(body)).Diagnostics);

    // Entity queries are recognized by element type, because a query composed over several statements has no
    // visible root. An in-memory IQueryable of an entity type is therefore checked too: supported operators fall
    // back to LINQ to Objects at runtime, unsupported ones are reported.
    [Fact]
    public void InMemoryQueryOfEntityType_IsCheckedLikeEntityQuery()
    {
        var run = GeneratorHost.Run(TestSources.WithBody("var r = new List<Blog>().AsQueryable().Cast<Blog>().ToList();"));

        Assert.Equal("KP1001", Assert.Single(run.Diagnostics).Id);
    }

    [Fact]
    public void GenericHelper_IsNotAnalyzed()
    {
        var source = TestSources.Usings + "namespace App;\n\n" + TestSources.Model + """
            public static class Paging
            {
                public static IQueryable<T> Page<T>(IQueryable<T> query) => query.Skip(10).Take(10).Distinct();
            }
            """;

        Assert.Empty(GeneratorHost.Run(source).Diagnostics);
    }

    [Fact]
    public void InterceptorsDisabled_WithSupportedOperators_ReportsKP0002Once()
    {
        var run = GeneratorHost.Run(TestSources.WithBody("var r = db.Blogs.AsNoTracking().Where(b => b.IsActive).ToList();"), interceptorsEnabled: false);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP0002", diagnostic.Id);
        Assert.Equal(Location.None, diagnostic.Location);
        Assert.Contains(QueryInterceptorGenerator.GeneratedNamespace, diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void InterceptorsDisabled_WithoutEntityQueries_ReportsNothing()
        => Assert.Empty(GeneratorHost.Run(TestSources.WithBody("var r = 1;"), interceptorsEnabled: false).Diagnostics);

    [Fact]
    public void InterceptorsDisabled_OnlyUnsupportedOperators_ReportsOnlyThem()
    {
        var run = GeneratorHost.Run(TestSources.WithBody("var r = db.Blogs.Cast<Blog>();"), interceptorsEnabled: false);

        Assert.Equal("KP1001", Assert.Single(run.Diagnostics).Id);
    }
}
