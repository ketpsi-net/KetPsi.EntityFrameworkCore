using KetPsi.EntityFrameworkCore.Generator.Discovery;
using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;
using Microsoft.CodeAnalysis;

namespace KetPsi.EntityFrameworkCore.Generator.Tests;

/// <summary>
/// The opt-in EF Core fallback: a query the generator can't translate is left to EF Core as a whole, with a warning,
/// when it is one expression that starts at a DbSet; Native AOT builds ignore the switch.
/// </summary>
public sealed class EfCoreFallbackTests
{
    [Fact]
    public void Off_ByDefault_TheQueryIsAnError()
    {
        var run = GeneratorHost.Run(TestSources.WithBody("var r = db.Blogs.Where(b => b.Rating > 1).Cast<Blog>().ToList();"));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(("KP1001", DiagnosticSeverity.Error), (diagnostic.Id, diagnostic.Severity));
    }

    [Theory]
    [InlineData("var r = db.Blogs.Where(b => b.Rating > 1).Cast<Blog>().ToList();", "KP1001")]
    [InlineData("var r = await db.Blogs.AsNoTracking().OrderBy(b => b.Name.PadLeft(3)).ToListAsync(ct);", "KP2003")]
    [InlineData("var r = Queryable.Cast<Blog>(db.Blogs.Where(b => b.IsActive)).ToList();", "KP1001")]
    [InlineData("var r = (from b in db.Blogs where b.Rating > 1 select b.Name).ToList();", "KP1009")]
    [InlineData("var r = db.Set<Blog>().Where(b => b.Rating > 1).OrderBy(b => b.Name.PadLeft(3)).Count();", "KP2003")]
    public void On_TheWholeQueryRunsThroughEfCore_WithAWarning(string body, string reason)
    {
        var run = Run(body + "\nvar kept = db.Posts.Where(p => p.Id > 1).OrderBy(p => p.Id).ToList();", fallback: true);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(("KP0010", DiagnosticSeverity.Warning), (diagnostic.Id, diagnostic.Severity));
        Assert.Contains(reason + ": ", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Empty(run.OutputProblems());

        // None of the query's calls is intercepted; the other query's are.
        var interceptors = run.Generated(InterceptorEmitter.HintName);
        Assert.Equal(3, Count(interceptors, "[global::System.Runtime.CompilerServices.InterceptsLocationAttribute("));
        Assert.DoesNotContain("<global::App.Blog>", interceptors, StringComparison.Ordinal);
    }

    [Fact]
    public void On_AQueryInAVariable_FallsBackWhereItStarts_AndTheLaterCallsStayIntercepted()
    {
        var run = Run("""
            var q = db.Blogs.Where(b => b.Rating > 1).Cast<Blog>();
            var r = q.Count();
            """, fallback: true);

        Assert.Equal(("KP0010", DiagnosticSeverity.Warning), (Assert.Single(run.Diagnostics).Id, run.Diagnostics[0].Severity));
        var interceptors = run.Generated(InterceptorEmitter.HintName);
        Assert.Equal(1, Count(interceptors, "[global::System.Runtime.CompilerServices.InterceptsLocationAttribute("));

        // Count reaches the query EF Core composed, and hands it to EF Core's own Count.
        Assert.Contains("SqlQuery.IsInterceptableOrEfCore(", interceptors, StringComparison.Ordinal);
        Assert.DoesNotContain("SqlQuery.IsInterceptable(", interceptors, StringComparison.Ordinal);
        Assert.Empty(run.OutputProblems());
    }

    [Fact]
    public void On_AFailingCallOnAQueryStartedElsewhere_CantFallBack()
    {
        var run = Run("""
            IQueryable<Blog> q = db.Blogs.Where(b => b.Rating > 1);
            var r = q.Cast<Blog>().ToList();
            """, fallback: true);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(("KP0011", DiagnosticSeverity.Error), (diagnostic.Id, diagnostic.Severity));
        Assert.Contains("KP1001: The query operator 'Cast'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void On_AQueryPassedToAFailingQuery_RunsWithItThroughEfCore()
    {
        // EF Core can't run the inner query if KetPsi has made it its own.
        var run = Run("var r = db.Blogs.Where(b => b.Rating > 1).Cast<Blog>().Concat(db.Blogs.AsNoTracking().Where(b => b.IsActive)).ToList();", fallback: true);

        Assert.All(run.Diagnostics, static d => Assert.Equal(("KP0010", DiagnosticSeverity.Warning), (d.Id, d.Severity)));
        Assert.NotEmpty(run.Diagnostics);
        Assert.DoesNotContain(run.Result.Results.Single().GeneratedSources, static s => s.HintName == InterceptorEmitter.HintName);
        Assert.Empty(run.OutputProblems());
    }

    [Fact]
    public void On_AnExecuteUpdateSetterKetPsiCantTranslate_LeavesTheUpdateToEfCore()
    {
        var run = Run("""var r = db.Blogs.Where(b => b.Id == 1).ExecuteUpdate(s => s.SetProperty(b => b.Name, b => b.Name.PadLeft(3)));""", fallback: true);

        Assert.All(run.Diagnostics, static d => Assert.Equal(("KP0010", DiagnosticSeverity.Warning), (d.Id, d.Severity)));
        Assert.NotEmpty(run.Diagnostics);
        Assert.DoesNotContain(run.Result.Results.Single().GeneratedSources, static s => s.HintName == InterceptorEmitter.HintName);
    }

    [Fact]
    public void Off_InterceptorsRejectEfCoreQueries()
        => Assert.DoesNotContain(
            "IsInterceptableOrEfCore",
            GeneratorHost.Run(TestSources.WithBody("var r = db.Blogs.Count();")).Generated(InterceptorEmitter.HintName),
            StringComparison.Ordinal);

    [Fact]
    public void OnWithPublishAot_IsIgnored_AndSaysSo()
    {
        var run = Run("var r = db.Blogs.Cast<Blog>().ToList();", fallback: true, publishAot: true);

        Assert.Equal(
            [("KP0012", DiagnosticSeverity.Warning), ("KP1001", DiagnosticSeverity.Error)],
            run.Diagnostics.Select(static d => (d.Id, d.Severity)).OrderBy(static d => d.Id, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("settings:fallback=true,aot=", true, false)]
    [InlineData("settings:fallback=True,aot=true", true, true)]
    [InlineData("settings:fallback=,aot=true", false, true)]
    [InlineData("settings:fallback=false,aot=false", false, false)]
    [InlineData("fallback=true", false, false)]
    public void Settings_AreReadFromTheTargetsProperty(string value, bool requested, bool publishAot)
    {
        var options = new TestAnalyzerConfigOptionsProvider(new Dictionary<string, string> { [EfCoreFallback.SettingsProperty] = value }).GlobalOptions;

        Assert.Equal(new FallbackOptions(requested, publishAot), EfCoreFallback.ReadOptions(options));
    }

    private static GeneratorRun Run(string body, bool fallback, bool publishAot = false)
        => GeneratorHost.Run(GeneratorHost.Compile(TestSources.WithBody(body)), new Dictionary<string, string>
        {
            [QueryInterceptorGenerator.InterceptorsNamespacesProperty] = QueryInterceptorGenerator.GeneratedNamespace,
            [EfCoreFallback.SettingsProperty] = $"settings:fallback={fallback},aot={publishAot}",
        });

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
