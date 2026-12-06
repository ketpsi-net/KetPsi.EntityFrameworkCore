using System.Data;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;
using KetPsi.EntityFrameworkCore.TestUtilities;
using KetPsi.EntityFrameworkCore.Tests.Fakes;
using KetPsi.EntityFrameworkCore.Tests.TestModel;

namespace KetPsi.EntityFrameworkCore.Tests.Execution;

/// <summary>Queries added to a batch run in one command, and each result is set from its own result set.</summary>
public sealed class QueryBatchTests : IDisposable
{
    private const string Columns = "[t0].[Id], [t0].[IsActive], [t0].[Name], [t0].[Score]";

    private static readonly Item Alpha = new() { Id = 1, IsActive = true, Name = "alpha", Score = 10 };
    private static readonly Item Beta = new() { Id = 2, IsActive = false, Name = "beta", Score = null };

    private readonly FakeDbConnection _connection = new();
    private readonly FakeItemContext _db;

    public QueryBatchTests()
    {
        FakeItemContext.EnsureRegistered();
        _db = new FakeItemContext(_connection);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IQueryable<Item> Items => SqlQuery.AsNoTracking(_db.Items);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task ExecuteAsync_SendsOneCommand_AndSetsEachResult()
    {
        _connection.ResultSets.Enqueue([Scalar(2), FakeItemContext.Table(Alpha, Beta), Scalar(1)]);
        var batch = _db.CreateQueryBatch();

        var count = batch.Count(Items);
        var all = batch.ToList(Items);
        var active = batch.Any(SqlQuery.Where(Items, new ComparisonTemplate("Name", ComparisonOperator.Equal, 0), ["alpha"]));
        await batch.ExecuteAsync(Token);

        Assert.Equal(2, count.Value);
        Assert.Equivalent(new[] { Alpha, Beta }, all.Value, strict: true);
        Assert.True(active.Value);
        var command = Assert.Single(_connection.Commands);
        Assert.Equal(
            "SELECT COUNT(*) FROM [shop].[Items] AS [t0];\n"
            + "SELECT " + Columns + " FROM [shop].[Items] AS [t0];\n"
            + "SELECT CASE WHEN EXISTS (SELECT 1 FROM [shop].[Items] AS [t0] WHERE [t0].[Name] = @p0) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END",
            command.CommandText);
        Assert.Equal(ConnectionState.Closed, _connection.State);
    }

    [Fact]
    public void Execute_RenumbersTheParametersOfEachQuery()
    {
        _connection.ResultSets.Enqueue([Scalar(1), Scalar(1)]);
        var batch = _db.CreateQueryBatch();

        batch.Count(SqlQuery.Where(Items, new ComparisonTemplate("Name", ComparisonOperator.Equal, 0), ["alpha"]));
        batch.Count(SqlQuery.Where(Items, new ComparisonTemplate("Name", ComparisonOperator.Equal, 0), ["beta"]));
        batch.Execute();

        var command = _connection.LastCommand;
        Assert.EndsWith("[t0].[Name] = @p0;\nSELECT COUNT(*) FROM [shop].[Items] AS [t0] WHERE [t0].[Name] = @p1", command.CommandText, StringComparison.Ordinal);
        Assert.Equal(["alpha", "beta"], command.Parameters.Cast<System.Data.Common.DbParameter>().Select(static p => p.Value));
    }

    [Fact]
    public async Task First_OfNoRows_ThrowsFromItsValue_AndTheOtherResultsAreSet()
    {
        _connection.ResultSets.Enqueue([FakeItemContext.Table(), Scalar(0)]);
        var batch = _db.CreateQueryBatch();

        var first = batch.First(Items);
        var count = batch.Count(Items);
        await batch.ExecuteAsync(Token);

        Assert.True(first.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => first.Value);
        Assert.Equal(0, count.Value);
    }

    [Fact]
    public void Value_BeforeExecute_Throws()
    {
        var count = _db.CreateQueryBatch().Count(Items);

        Assert.False(count.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => count.Value);
    }

    [Fact]
    public async Task Execute_Twice_Throws()
    {
        var batch = _db.CreateQueryBatch();
        await batch.ExecuteAsync(Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => batch.ExecuteAsync(Token));
        Assert.Throws<InvalidOperationException>(() => batch.Count(Items));
        Assert.Empty(_connection.Commands);
    }

    [Fact]
    public void QueryOfAnotherContext_Throws()
    {
        using var other = new FakeItemContext(new FakeDbConnection());

        Assert.Throws<ArgumentException>(() => _db.CreateQueryBatch().ToList(SqlQuery.AsNoTracking(other.Items)));
    }

    [Fact]
    public async Task DbSet_OnItsOwn_IsBatched()
    {
        _connection.ResultSets.Enqueue([Scalar(2), FakeItemContext.Table(Alpha)]);
        var batch = _db.CreateQueryBatch();

        var count = batch.LongCount(_db.Items);
        var first = batch.FirstOrDefault(_db.Items);
        await batch.ExecuteAsync(Token);

        Assert.Equal(2L, count.Value);
        Assert.Equivalent(Alpha, first.Value, strict: true);
        Assert.Single(_connection.Commands);
        Assert.Contains("SELECT TOP(1)", _connection.LastCommand.CommandText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToPageAsync_CountsAndReadsThePage_InOneCommand()
    {
        _connection.ResultSets.Enqueue([Scalar(5), FakeItemContext.Table(Beta)]);

        var page = await SqlQuery.OrderBy(Items, "Id").ToPageAsync(pageNumber: 2, pageSize: 2, Token);

        Assert.Equivalent(new[] { Beta }, page.Items, strict: true);
        Assert.Equal((2, 2, 5, 3, true, true), (page.PageNumber, page.PageSize, page.TotalCount, page.TotalPages, page.HasPreviousPage, page.HasNextPage));
        var command = Assert.Single(_connection.Commands);
        Assert.StartsWith("SELECT COUNT(*) FROM [shop].[Items] AS [t0];\nSELECT " + Columns, command.CommandText, StringComparison.Ordinal);
        Assert.EndsWith("ORDER BY [t0].[Id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY", command.CommandText, StringComparison.Ordinal);
        Assert.Equal([2, 2], command.Parameters.Cast<System.Data.Common.DbParameter>().Select(static p => p.Value));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(int.MaxValue, 2)]
    public void ToPage_OutOfRange_Throws(int pageNumber, int pageSize)
        => Assert.Throws<ArgumentOutOfRangeException>(() => Items.ToPage(pageNumber, pageSize));

    private static DataTable Scalar(object value)
    {
        var table = new DataTable();
        table.Columns.Add("value", value.GetType());
        table.Rows.Add(value);
        return table;
    }
}
