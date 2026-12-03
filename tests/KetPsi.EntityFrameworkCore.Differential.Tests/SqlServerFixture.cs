using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(KetPsi.EntityFrameworkCore.Differential.Tests.SqlServerFixture))]

namespace KetPsi.EntityFrameworkCore.Differential.Tests;

/// <summary>One SQL Server container per test run, created and seeded through stock EF Core.</summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    public const int Tenant = 1;

    private const string Image = "mcr.microsoft.com/mssql/server:2022-latest";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).Build();

    public string ConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        ConnectionString = _container.GetConnectionString();

        await using var db = new DiffDb(ConnectionString, Tenant);
        await db.Database.EnsureCreatedAsync();
        db.Authors.AddRange(SeedData.Authors());
        foreach (var blog in SeedData.Blogs())
        {
            db.Blogs.Add(blog).Property<int>(DiffDb.Revision).CurrentValue = SeedData.Revision(blog.Id);
        }

        db.Posts.AddRange(SeedData.Posts());
        db.Comments.AddRange(SeedData.Comments());
        db.Tags.AddRange(SeedData.Tags());
        db.PostTags.AddRange(SeedData.PostTags());
        db.Tickets.AddRange(SeedData.Tickets());
        db.TicketNotes.AddRange(SeedData.TicketNotes());
        db.GadgetCategories.AddRange(SeedData.GadgetCategories());
        db.Gadgets.AddRange(SeedData.Gadgets());
        db.Shelters.AddRange(SeedData.Shelters());
        db.Pets.AddRange(SeedData.Pets());

        await db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
