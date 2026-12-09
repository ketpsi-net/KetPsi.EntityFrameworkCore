using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests;

// The null-forgiving operator only silences the compiler: EF Core translates the expression under it, and so does KetPsi,
// at the top of a lambda's body as well as inside it.
public sealed class NullForgivingTests
{
    [Theory]
    [InlineData("var r = db.Blogs.Select(b => b.Author!).ToList();")]
    [InlineData("var r = db.Blogs.Select(b => b.Views!).ToList();")]
    [InlineData("var r = db.Blogs.Select(b => new { b.Id, A = b.Author! }).ToList();")]
    [InlineData("var r = db.Blogs.Select(b => b.Author!.Id).ToList();")]
    [InlineData("var r = db.Blogs.OrderBy(b => b.Views!).ToList();")]
    [InlineData("var r = db.Blogs.OrderBy(b => b.Author!.Id).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Views!).Select(g => new { g.Key, C = g.Count() }).ToList();")]
    [InlineData("var r = db.Blogs.GroupBy(b => b.Status, b => b.Views!).Select(g => g.Sum()).ToList();")]
    [InlineData("var r = db.Blogs.Max(b => b.Views!);")]
    [InlineData("var r = db.Blogs.Select(b => new { b.Id, b.Views }).Where(x => x.Views! > 1).OrderBy(x => x.Views!).Select(x => x.Views!).ToList();")]
    [InlineData("var r = db.Posts.Join(db.Blogs, p => p.Blog!.Id, b => b.Id, (p, b) => new { p.Id, Name = b.Name! }).ToList();")]
    [InlineData("var r = db.Blogs.ExecuteUpdate(s => s.SetProperty(b => b.Views!, b => b.Views! + 1));")]
    [InlineData("var r = db.Blogs.Include(b => b.Author!).ToList();")]
    [InlineData("var r = db.Blogs.Select(b => b.Posts!.Count()).ToList();")]
    public void NullForgivingOperator_IsReadThrough(string body)
    {
        var run = GeneratorHost.Run(TestSources.WithBody(body));
        Assert.Empty(run.Diagnostics.Select(static d => d.Id + " " + d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Empty(run.OutputProblems());
    }
}
