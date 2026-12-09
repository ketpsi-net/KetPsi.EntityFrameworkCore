using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using KetPsi.EntityFrameworkCore.Tests.TestModel;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Tests.Sql;

public sealed class IncludeTreeAutoIncludeTests
{
    [Fact]
    public void AutoIncludedNavigations_AreIncludedFirst()
    {
        using var db = new AutoIncludeLibraryContext();
        var tail = Include(db.Set<Book>(), nameof(Book.Writer));

        var tree = IncludeTree.FromChain(Bind(db, typeof(Book)), tail, type => Bind(db, type), autoIncludes: true)!;

        Assert.Equal([nameof(Book.Reviews), nameof(Book.Tags), nameof(Book.Writer)], tree.Branches.Select(static b => b.Navigation.Name));
    }

    [Fact]
    public void AutoIncludedNavigations_WithoutAnInclude_MakeATree()
    {
        using var db = new AutoIncludeLibraryContext();

        var tree = IncludeTree.FromChain(Bind(db, typeof(Book)), Tail(db.Set<Book>()), type => Bind(db, type), autoIncludes: true);

        Assert.Equal(2, tree!.Branches.Count);
    }

    [Fact]
    public void IgnoreAutoIncludes_IncludesOnlyTheQuerysNavigations()
    {
        using var db = new AutoIncludeLibraryContext();
        var query = SqlQuery.ToSqlQueryable(db.Set<Book>());
        var tail = ((SqlQueryable<Book>)SqlQuery.IgnoreAutoIncludes(query)).Tail;

        Assert.Null(IncludeTree.FromChain(Bind(db, typeof(Book)), tail, type => Bind(db, type), autoIncludes: true));
    }

    [Fact]
    public void WithoutAutoIncludes_DeleteAndUpdateIncludeNone()
    {
        using var db = new AutoIncludeLibraryContext();

        Assert.Null(IncludeTree.FromChain(Bind(db, typeof(Book)), Tail(db.Set<Book>()), type => Bind(db, type)));
    }

    [Fact]
    public void ProjectedEntity_GetsItsAutoIncludes_WithoutIncludingThemFromTheRoot()
    {
        using var db = new AutoIncludeLibraryContext();

        var tree = IncludeTree.FromChain(
            Bind(db, typeof(Review)), Tail(db.Set<Review>()), type => Bind(db, type), autoIncludes: true, projectedPaths: ["", nameof(Review.Book)])!;

        Assert.Empty(tree.Branches);
        Assert.Equal(2, tree.Find(nameof(Review.Book))!.Branches.Count);
        Assert.Same(tree.Find(nameof(Review.Book)), tree.Find(nameof(Review.Book)));
    }

    [Fact]
    public void AutoIncludeCycle_Throws()
    {
        using var db = new AutoIncludeCycleLibraryContext();

        var exception = Assert.Throws<InvalidOperationException>(
            () => IncludeTree.FromChain(Bind(db, typeof(Book)), Tail(db.Set<Book>()), type => Bind(db, type), autoIncludes: true));

        Assert.Equal(
            "Cycle detected while auto-including navigations: 'Book.Writer', 'Writer.Books'. To fix this issue, either don't " +
            "configure at least one navigation in the cycle as auto included in `OnModelCreating` or call 'IgnoreAutoIncludes' " +
            "method on the query.",
            exception.Message);
    }

    [Fact]
    public void AutoIncludeCycle_IsIgnoredWithIgnoreAutoIncludes()
    {
        using var db = new AutoIncludeCycleLibraryContext();
        var tail = ((SqlQueryable<Book>)SqlQuery.IgnoreAutoIncludes(SqlQuery.ToSqlQueryable(db.Set<Book>()))).Tail;

        Assert.Null(IncludeTree.FromChain(Bind(db, typeof(Book)), tail, type => Bind(db, type), autoIncludes: true));
    }

    private static BoundEntity Bind(DbContext db, Type type) => ModelBinder.GetEntity(db.Model, type);

    private static QueryNode Tail<T>(IQueryable<T> query)
        where T : class
        => ((SqlQueryable<T>)SqlQuery.ToSqlQueryable(query)).Tail;

    private static QueryNode Include<T>(IQueryable<T> query, params string[] path)
        where T : class
        => new IncludeNode(Tail(query), path);
}
