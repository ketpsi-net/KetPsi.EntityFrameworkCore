using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using KetPsi.EntityFrameworkCore.SqlServer;
using KetPsi.EntityFrameworkCore.Tests.TestModel;

namespace KetPsi.EntityFrameworkCore.Tests.Sql;

public sealed class SqlBuilderOperatorTests : SqlBuilderTestBase
{
    [Fact]
    public void Reverse_FlipsTheOrdering()
    {
        var query = SqlQuery.Reverse(SqlQuery.ThenByDescending(SqlQuery.OrderBy(Items, nameof(Item.Name)), nameof(Item.Id)));

        Assert.Equal("SELECT " + Columns0 + " FROM " + Table + " ORDER BY [t0].[Name] DESC, [t0].[Id]", Rows(query).CommandText);
    }

    [Fact]
    public void Reverse_WithoutOrdering_Throws()
        => Assert.Throws<InvalidOperationException>(() => Rows(SqlQuery.Reverse(Items)));

    [Fact]
    public void Contains_OfAnEntity_ComparesItsKey()
    {
        var tail = new ContainsNode(((SqlQueryable<Item>)SqlQuery.Take(SqlQuery.OrderBy(Items, nameof(Item.Name)), 3)).Tail, [7]);

        Assert.Equal(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM (SELECT TOP(@p0) " + Columns0 + " FROM " + Table + " ORDER BY [t0].[Name]) AS [t1]" +
            " WHERE [t1].[Id] = @p1) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END",
            SqlBuilder.Build(Entity, tail, SqlServerDialect.Instance, QueryTerminal.Any).CommandText);
    }

    [Fact]
    public void Contains_OfNull_MatchesANullColumn()
    {
        var query = SqlBuilderProjectionTests.Select(Items, nameof(Item.Name));
        var tail = new ContainsNode(((ProjectedQueryable<string>)query).Tail, [null]);

        Assert.Equal(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM " + Table + " WHERE [t0].[Name] IS NULL) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END",
            SqlBuilder.Build(Entity, tail, SqlServerDialect.Instance, QueryTerminal.Any).CommandText);
    }

    [Fact]
    public void DefaultIfEmpty_CountsTheRowOfNulls()
    {
        var query = SqlQuery.DefaultIfEmpty(SqlQuery.OrderBy(Items, nameof(Item.Name)));

        Assert.Equal(
            "SELECT COUNT(*) FROM (SELECT 1 AS [empty]) AS [t2] LEFT JOIN (SELECT " + Columns0 + " FROM " + Table + ") AS [t1] ON 1 = 1",
            SqlBuilder.Build(Entity, ((SqlQueryable<Item>)query).Tail, SqlServerDialect.Instance, QueryTerminal.Count).CommandText);
    }

    [Fact]
    public void DefaultIfEmpty_AtTheEnd_ReadsTheRowsWithoutIt()
        => Assert.Equal(
            "SELECT " + Columns0 + " FROM " + Table + " ORDER BY [t0].[Name]",
            Rows(SqlQuery.DefaultIfEmpty(SqlQuery.OrderBy(Items, nameof(Item.Name)))).CommandText);

    [Fact]
    public void Where_AfterDefaultIfEmpty_IsNotSupported()
    {
        var query = SqlQuery.Skip(SqlQuery.DefaultIfEmpty(Items), 1);

        var exception = Assert.Throws<NotSupportedException>(() => Rows(query));
        Assert.Contains("DefaultIfEmpty()", exception.Message, StringComparison.Ordinal);
    }

    private SqlStatement Rows(IQueryable<Item> query)
        => SqlBuilder.Build(Entity, ((SqlQueryable<Item>)query).Tail, SqlServerDialect.Instance, QueryTerminal.Rows);
}
