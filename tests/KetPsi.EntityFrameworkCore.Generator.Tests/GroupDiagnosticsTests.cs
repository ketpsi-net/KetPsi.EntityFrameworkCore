using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests;

public sealed class GroupDiagnosticsTests
{
    [Theory]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating > 3).Select(g => new { g.Key, C = g.Count() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => new { b.Status, Big = b.Rating > 3, Half = b.Rating / 2 }).Select(g => new { g.Key.Big, g.Key.Half, C = g.Count() }).ToList();")]
    [InlineData("var two = 2; var r = db.Blogs.GroupBy(b => b.Rating * two).Where(g => g.Count() > 1).OrderBy(g => g.Key).Select(g => new { g.Key, S = g.Sum(b => b.Price) }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Name.Substring(0, 1).ToUpper()).Select(g => new { First = g.Key, C = g.Count() }).Skip(1).Take(2).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Views ?? 0, b => b.Price).Select(g => new { g.Key, Max = g.Max() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating > 3).Count();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, Count = g.Count() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Select(g => g.Key).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, S = g.Sum(b => b.Rating), A = g.Average(b => b.Price), Mi = g.Min(b => b.Name), Ma = g.Max(b => b.Views), L = g.LongCount() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => new { b.Status, b.IsActive }).Select(g => new { g.Key.Status, g.Key, C = g.Count() }).ToList();")]
    [InlineData("var r = db.Posts.GroupBy(p => p.Blog.Name).Select(g => new { g.Key, C = g.Count() }).ToList();")]
    [InlineData("var min = 3; var r = db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, Active = g.Count(b => b.IsActive && b.Rating > min), Rated = g.Where(b => b.Rating > 1).Count() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => g.Select(b => b.Rating).Distinct().Count()).ToList();")]
    [InlineData("var bonus = 2; var r = db.Blogs.GroupBy(b => b.Status).Select(g => new { Label = g.Key + \"!\", S = g.Sum(b => b.Rating) + bonus }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Where(g => g.Count() > 1 && g.Key != 3).Select(g => g.Key).ToList();")]
    [InlineData("var min = 2; var r = db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, C = g.Count() }).Where(x => x.C > min).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => new { g.Key, C = g.Count() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, C = g.Count() }).OrderBy(x => x.C).ThenByDescending(x => x.Key).Skip(1).Take(2).ToList();")]
    [InlineData("var r = await db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, C = g.Count() }).OrderBy(x => x.Key).FirstAsync(ct);")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Count();")]
    [InlineData("var r = await db.Blogs.GroupBy(b => b.Rating).LongCountAsync(ct);")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Any(g => g.Count() > 1);")]
    [InlineData("var r = await db.Blogs.GroupBy(b => b.Rating).AnyAsync(g => g.Sum(b => b.Price) > 10m, ct);")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Select(g => g.Count()).Distinct().ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Select(g => g.Count()).Max();")]
    [InlineData("var r = db.Blogs.Where(b => b.IsActive).OrderBy(b => b.Id).Take(3).GroupBy(b => b.Status).Select(g => new { g.Key, C = g.Count() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status, b => b.Rating).Select(g => new { g.Key, S = g.Sum(), M = g.Max() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status, (k, g) => new { k, C = g.Count() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status, b => b.Price, (k, g) => new { k, S = g.Sum() }).OrderBy(x => x.S).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).ToList();")]
    [InlineData("var r = await db.Blogs.GroupBy(b => b.Status, b => b.Name).ToArrayAsync(ct);")]
    [InlineData("var r = db.Blogs.GroupBy(b => new { b.Status, b.IsActive }).ToList();")]
    [InlineData("foreach (var g in db.Blogs.GroupBy(b => b.Status)) { }")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating % 3).Select(g => new { g.Key, C = g.Count(b => b.Rating - 1 == g.Key), A = g.Count(b => b.Id > g.Key) }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => new { b.Status, Length = b.Name.Length }).Select(g => g.LongCount(b => b.Name.Length == g.Key.Length && b.Id > 1)).ToList();")]
    [InlineData("var one = 1; var r = db.Blogs.GroupBy(b => b.Rating + one).Select(g => g.Count(b => b.Rating > g.Key)).ToList();")]
    [InlineData("var size = 2; var r = db.Blogs.GroupBy(b => new { b.Status, Band = b.Rating / size }).Select(g => g.Count(b => b.Id > g.Key.Band)).ToList();")]
    [InlineData("var suffix = \"!\"; var r = db.Blogs.GroupBy(b => b.Status, b => b.Name + suffix).Select(g => new { g.Key, Items = g.Where(n => n != \"\").Select(n => n.Length).ToList(), C = g.Count(n => n != \"\"), M = g.Max() }).ToList();")]
    [InlineData("var q = db.Blogs.GroupBy(b => b.Status); var r = q.Select(g => g.Count()).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.IsActive).Where(g => g.Key).Select(g => g.Key).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Views).Where(g => g.Key.HasValue).Select(g => g.Key).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => 1).Select(g => new { g.Key, Count = g.Count() }).ToList();")]
    [InlineData("var r = db.Posts.GroupBy(p => p.BlogId).Select(g => g.Max(p => p.Blog.Rating)).ToList();")]
    [InlineData("var n = 2; var r = db.Blogs.GroupBy(b => b.Status).Select(g => g.Sum(b => b.Rating * n)).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating > 3).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, First = g.OrderBy(b => b.Id).First(), Names = g.Select(b => b.Name).ToArray() }).ToList();")]
    [InlineData("var r = await db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, Items = g.Where(b => b.IsActive).ToList() }).ToListAsync(ct);")]
    [InlineData("var r = db.Blogs.Select(b => new { b.Status, b.Rating }).GroupBy(x => x.Status).Select(g => new { g.Key, Max = g.Max(x => x.Rating) }).ToList();")]
    [InlineData("var r = db.Blogs.Select(b => new { b.Status, b.Name }).GroupBy(x => x.Status).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Posts.Count()).Select(g => new { g.Key, Count = g.Count() }).ToList();")]
    public void SupportedGroupBy_GeneratesCompilingCode(string body)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
    }

    [Fact]
    public void AnonymousKey_NumbersTheCapturedVariables_NotTheMemberNames()
    {
        var generated = GeneratorHost.Run(TestSources.WithBody(
                "var label = \"all\"; var r = db.Blogs.GroupBy(b => new { Label = label, b.Rating }).Select(g => new { g.Key.Label, Count = g.Count() }).ToList();"))
            .Generated(KetPsi.EntityFrameworkCore.Generator.Emit.InterceptorEmitter.HintName);

        Assert.Contains("(((string)keyCaptures[0]!))", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Author).Select(g => new { g.Key, C = g.Count() }).ToList();", "KP2011", "g.Key")]
    [InlineData("var r = db.Blogs.GroupBy(b => ValueTuple.Create(b.Status, b.Rating)).Select(g => g.Count()).ToList();", "KP2010", "ValueTuple.Create(b.Status, b.Rating)")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => g.Last()).ToList();", "KP2009", "g.Last()")]
    [InlineData("var f = 2; var r = db.Posts.GroupBy(p => p.BlogId, p => p.Blog.Rating * f).Select(g => new { g.Key, Items = g.Where(v => v > 1).ToList() }).ToList();", "KP2009", "g.Where(v => v > 1)")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => new { g.Key, Items = g.Take(2).Skip(1).ToList() }).ToList();", "KP2009", "g.Take(2).Skip(1)")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status).Select(g => g).ToList();", "KP2011", "g")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status, b => new { b.Rating, b.Name }).Select(g => g.Count(r => r.Rating > 1)).ToList();", "KP2011", "g.Count(r => r.Rating > 1)")]
    [InlineData("var r = db.Blogs.GroupBy(b => new { b.Status, b.Rating }).OrderBy(g => g.Key).Select(g => g.Count()).ToList();", "KP2011", "g.Key")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, Label = g.Key + \"!\" }).Where(x => x.Label != \"\").ToList();", "KP2011", "x.Label")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Select(g => new { g.Key, C = g.Count() }).Take(2).Where(x => x.C > 1).ToList();", "KP1007", "Where")]
    [InlineData("var r = db.Blogs.Select(b => new { b.Status }).Skip(1).GroupBy(x => x.Status).Select(g => g.Count()).ToList();", "KP1007", "GroupBy")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Skip(1).ToList();", "KP1008", "Skip")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).First();", "KP1008", "First")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).ExecuteDelete();", "KP1008", "ExecuteDelete")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Rating).Where(g => g.Count() > 1).ToList();", "KP1008", "ToList")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Name, StringComparer.Ordinal).ToList();", "KP1006", "GroupBy")]
    [InlineData("Expression<Func<Blog, int>> key = b => b.Rating; var r = db.Blogs.GroupBy(key).ToList();", "KP1005", "key")]
    public void UnsupportedGroupBy_ReportsAtTheExpression(string body, string id, string expression)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(expression, run.TextAt(diagnostic));
    }
}
