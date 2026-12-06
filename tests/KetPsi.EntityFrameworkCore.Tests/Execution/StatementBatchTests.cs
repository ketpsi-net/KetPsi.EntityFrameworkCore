using System.Data;
using KetPsi.EntityFrameworkCore.Execution;
using KetPsi.EntityFrameworkCore.Sql;
using KetPsi.EntityFrameworkCore.SqlServer;
using KetPsi.EntityFrameworkCore.TestUtilities;
using KetPsi.EntityFrameworkCore.Tests.Fakes;
using Microsoft.Data.SqlClient;

namespace KetPsi.EntityFrameworkCore.Tests.Execution;

/// <summary>Statements joined into one command: parameters renamed apart, result sets read in full and handed over.</summary>
public sealed class StatementBatchTests : IDisposable
{
    private readonly FakeDbConnection _connection = new();
    private readonly FakeItemContext _db;

    public StatementBatchTests()
    {
        _db = new FakeItemContext(_connection);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void RenameParameters_ReplacesWholePlaceholders_OutsideLiteralsIdentifiersAndComments()
    {
        var sql = "SELECT [@p0], '@p0 '' @p1' FROM T WHERE a = @p0 AND b = @p10 -- @p1\n AND c = @P1 /* @p0 */";

        var renamed = StatementBatch.RenameParameters(sql, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["@p0"] = "@p5",
            ["@p1"] = "@p6",
        });

        Assert.Equal("SELECT [@p0], '@p0 '' @p1' FROM T WHERE a = @p5 AND b = @p10 -- @p1\n AND c = @p6 /* @p0 */", renamed);
    }

    [Fact]
    public void Merge_JoinsTheStatements_AndNumbersTheirParametersInOrder()
    {
        var first = new SqlStatement("SELECT COUNT(*) FROM T WHERE a = @p0", [new QueryParameter("@p0", 1, Property: null)]);
        var second = new SqlStatement(
            "SELECT a FROM T WHERE a = @p0 OFFSET @p1 ROWS",
            [new QueryParameter("@p0", 1, Property: null), new QueryParameter("@p1", 20, Property: null)]);

        var merged = StatementBatch.Merge([first, second], SqlServerDialect.Instance);

        Assert.Equal("SELECT COUNT(*) FROM T WHERE a = @p0;\nSELECT a FROM T WHERE a = @p1 OFFSET @p2 ROWS", merged.CommandText);
        Assert.Equal(["@p0", "@p1", "@p2"], merged.Parameters.Select(static p => p.Name));
        Assert.Equal([1, 1, 20], merged.Parameters.Select(static p => p.Value));
    }

    [Fact]
    public void Group_SplitsAtTheParameterLimit_AndSendsSqlAsWrittenAndGivenParametersAlone()
    {
        static SqlStatement WithParameters(int count)
            => new("SELECT 1", [.. Enumerable.Range(0, count).Select(static i => new QueryParameter("@p" + i, i, Property: null))]);

        var a = WithParameters(2);
        var b = WithParameters(2);
        var c = WithParameters(1);
        var asWritten = new SqlStatement("EXEC Items", [], ColumnsByName: ["Id"]);
        var given = new SqlStatement("SELECT @id", [new QueryParameter("@id", new SqlParameter("@id", 1), Property: null)]);
        var d = WithParameters(1);

        var groups = StatementBatch.Group([a, b, c, asWritten, given, d], maxParameters: 4);

        Assert.Equal(5, groups.Count);
        Assert.Equal([a, b], groups[0]);
        Assert.Equal([c], groups[1]);
        Assert.Equal([asWritten], groups[2]);
        Assert.Equal([given], groups[3]);
        Assert.Equal([d], groups[4]);
    }

    [Fact]
    public async Task Execute_SendsOneCommand_AndEachStatementReadsItsOwnResult()
    {
        var count = new SqlStatement("SELECT COUNT(*) FROM T", []);
        var rows = new SqlStatement("SELECT Id, Name FROM T WHERE Id > @p0", [new QueryParameter("@p0", 1, Property: null)]);
        _connection.ResultSets.Enqueue([Table(("c", typeof(int), [7])), Table(("Id", typeof(int), [2, 3]), ("Name", typeof(string), ["b", "c"]))]);

        await StatementBatch.ExecuteAsync(_db, SqlServerDialect.Instance, [count, rows], isAsync: true, CancellationToken.None);

        Assert.Single(_connection.Commands);
        Assert.Equal(1, _connection.OpenCount);
        Assert.Equal(1, _connection.CloseCount);
        Assert.Equal(7, QueryExecutor.ExecuteScalar(_db, SqlServerDialect.Instance, count));
        Assert.Equal(["2:b", "3:c"], QueryExecutor.Stream(_db, SqlServerDialect.Instance, rows, static r => r.GetInt32(0) + ":" + r.GetString(1)));
        Assert.Single(_connection.Commands);
    }

    [Fact]
    public async Task Execute_TheResultIsReadOnce_ThenTheStatementRunsAgain()
    {
        var count = new SqlStatement("SELECT COUNT(*) FROM T", []);
        _connection.ResultSets.Enqueue([Table(("c", typeof(int), [7]))]);
        _connection.Scalar = 9;

        await StatementBatch.ExecuteAsync(_db, SqlServerDialect.Instance, [count], isAsync: false, CancellationToken.None);

        Assert.Equal(7, QueryExecutor.ExecuteScalar(_db, SqlServerDialect.Instance, count));
        Assert.Equal(9, QueryExecutor.ExecuteScalar(_db, SqlServerDialect.Instance, count));
    }

    [Fact]
    public async Task Execute_AResultSetMissing_Throws()
    {
        _connection.ResultSets.Enqueue([Table(("c", typeof(int), [7]))]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => StatementBatch.ExecuteAsync(
            _db, SqlServerDialect.Instance, [new SqlStatement("SELECT 1", []), new SqlStatement("SELECT 2", [])], isAsync: true, CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task BufferedRows_ReadAsTheProviderReadsThem()
    {
        var day = new DateTime(2024, 5, 6, 0, 0, 0, DateTimeKind.Unspecified);
        var statement = new SqlStatement("SELECT 1", []);
        _connection.ResultSets.Enqueue([Table(("d", typeof(DateTime), [day]), ("t", typeof(TimeSpan), [TimeSpan.FromHours(2)]), ("n", typeof(string), [DBNull.Value]))]);

        await StatementBatch.ExecuteAsync(_db, SqlServerDialect.Instance, [statement], isAsync: true, CancellationToken.None);

        var row = Assert.Single(QueryExecutor.Stream(_db, SqlServerDialect.Instance, statement, static r => (
            r.GetFieldValue<DateOnly>(0), r.GetFieldValue<TimeOnly>(1), r.IsDBNull(2), r.GetName(1), r.GetFieldType(0))));
        Assert.Equal((new DateOnly(2024, 5, 6), new TimeOnly(2, 0), true, "t", typeof(DateTime)), row);
    }

    private static DataTable Table(params (string Name, Type Type, object[] Values)[] columns)
    {
        var table = new DataTable();
        foreach (var (name, type, _) in columns)
        {
            table.Columns.Add(name, type);
        }

        for (var i = 0; i < columns[0].Values.Length; i++)
        {
            table.Rows.Add([.. columns.Select(column => column.Values[i])]);
        }

        return table;
    }
}
