extern alias Intercepted;
extern alias Stock;

#if NET10_0_OR_GREATER
using System.Collections;
using System.Globalization;
using System.Reflection;
using Microsoft.Data.SqlTypes;
using Testcontainers.MsSql;

namespace KetPsi.EntityFrameworkCore.Differential.Tests;

/// <summary>A SQL Server 2025 container, which has the <c>vector</c> type the vector tests read.</summary>
public sealed class SqlServer2025Fixture : IAsyncLifetime
{
    private const string Image = "mcr.microsoft.com/mssql/server:2025-latest";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).Build();

    public string ConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        ConnectionString = _container.GetConnectionString();

        await using var db = new VectorDb(ConnectionString);
        await db.Database.EnsureCreatedAsync();
        db.Docs.AddRange(
            new Doc { Id = 1, Title = "north", Embedding = Vector(1f, 0f, 0f) },
            new Doc { Id = 2, Title = "east", Embedding = Vector(0f, 1f, 0f) },
            new Doc { Id = 3, Title = "up", Embedding = Vector(0f, 0f, 1f) },
            new Doc { Id = 4, Title = "diagonal", Embedding = Vector(0.6f, 0.8f, 0f) },
            new Doc { Id = 5, Title = "mixed", Embedding = Vector(0.5f, 0.5f, 0.7f) });
        await db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public static SqlVector<float> Vector(params float[] values) => new(values);
}

/// <summary>
/// <c>EF.Functions.VectorDistance</c> run by stock EF Core and through KetPsi against SQL Server 2025: the results and
/// the change tracker must match, and the intercepted query must not reach EF Core.
/// </summary>
public sealed class VectorDistanceTests(SqlServer2025Fixture fixture) : IClassFixture<SqlServer2025Fixture>
{
    private static readonly Type StockQueries = typeof(Stock::KetPsi.EntityFrameworkCore.Differential.VectorQueries);
    private static readonly Type InterceptedQueries = typeof(Intercepted::KetPsi.EntityFrameworkCore.Differential.VectorQueries);

    public static TheoryData<string, object?[]> Cases()
    {
        var north = SqlServer2025Fixture.Vector(1f, 0f, 0f);
        var tilted = SqlServer2025Fixture.Vector(0.7f, 0.7f, 0.1f);
        return new TheoryData<string, object?[]>
        {
            { "NearestByCosine", [north] },
            { "NearestByCosine", [tilted] },
            { "NearestDocs", [tilted, 2] },
            { "EuclideanDistances", [tilted] },
            { "WithinDot", [north, -0.4] },
            { "WithinDot", [tilted, 0.0] },
            { "CountWithinCosine", [tilted, 0.2] },
            { "Docs", [] },
            { "Embeddings", [] },
            { "TitlesAndEmbeddings", [2] },
            { "Tracked", [4] },
        };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Query_MatchesEfCore(string query, object?[] arguments)
    {
        var (stock, stockReads) = await RunAsync(StockQueries, query, arguments);
        var (intercepted, interceptedReads) = await RunAsync(InterceptedQueries, query, arguments);

        Assert.Equal(stock, intercepted);
        Assert.True(stockReads > 0, "Stock EF Core executed no query.");
        Assert.Equal(0, interceptedReads);
    }

    [Fact]
    public void EveryVectorQuery_HasACase()
    {
        var covered = Cases().Select(row => (string)row.Data.Item1).ToHashSet(StringComparer.Ordinal);
        var uncovered = StockQueries.GetMethods(BindingFlags.Public | BindingFlags.Static).Select(m => m.Name).Where(q => !covered.Contains(q)).ToList();

        Assert.True(uncovered.Count == 0, "Vector queries without a case: " + string.Join(", ", uncovered));
    }

    private async Task<(string Result, int Reads)> RunAsync(Type queries, string query, object?[] arguments)
    {
        var counter = new CommandCounter();
        await using var db = new VectorDb(fixture.ConnectionString, counter);
        string result;
        try
        {
            result = Describe(queries.GetMethod(query)!.Invoke(null, [db, .. arguments]));
        }
        catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
        {
            result = $"throws {inner.GetType().Name}: {inner.Message}";
        }

        var tracked = db.ChangeTracker.Entries()
            .Select(e => $"{e.Metadata.ClrType.Name}|{e.State}|{Describe(e.Entity)}|not loaded: {NotLoaded(e)}")
            .Order(StringComparer.Ordinal);
        return (result + "\ntracked: " + string.Join(";", tracked), counter.Reads);
    }

    // From EF Core 11 on, a property can be left unloaded, as a vector is.
    private static string NotLoaded(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
#if NET11_0_OR_GREATER
        => string.Join(",", entry.Properties.Where(static p => !p.IsLoaded).Select(static p => p.Metadata.Name));
#else
        => "";
#endif

    private static string Describe(object? value) => value switch
    {
        null => "null",
        Doc doc => string.Create(CultureInfo.InvariantCulture, $"Doc {doc.Id}|{doc.Title}|{string.Join(",", doc.Embedding.Memory.ToArray())}"),
        string text => text,
        SqlVector<float> vector => "<" + string.Join(",", vector.Memory.ToArray().Select(static v => v.ToString(CultureInfo.InvariantCulture))) + ">",
        IEnumerable rows => "[" + string.Join(", ", rows.Cast<object?>().Select(Describe)) + "]",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ when value.GetType().Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal)
            => "{" + string.Join(", ", value.GetType().GetProperties().Select(p => p.Name + "=" + Describe(p.GetValue(value)))) + "}",
        _ => value.ToString() ?? "",
    };
}
#endif
