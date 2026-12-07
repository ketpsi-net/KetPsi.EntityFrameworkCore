using Testcontainers.MsSql;
using Microsoft.EntityFrameworkCore;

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
        await db.Database.ExecuteSqlRawAsync("CREATE VIEW diff.GadgetNames AS SELECT Id, Name, Quantity FROM diff.Gadgets");
        await db.Database.ExecuteSqlRawAsync("CREATE VIEW diff.GadgetStats AS SELECT Name, Quantity FROM diff.Gadgets");
        await db.Database.ExecuteSqlRawAsync("CREATE FUNCTION dbo.ActiveGadgets() RETURNS TABLE AS RETURN SELECT Id, Name FROM diff.Gadgets WHERE IsActive = 1");
        await db.Database.ExecuteSqlRawAsync(
            "CREATE FUNCTION dbo.GadgetsOver(@min int, @prefix nvarchar(50)) RETURNS TABLE AS RETURN SELECT * FROM diff.Gadgets WHERE Quantity > @min AND Name LIKE @prefix + '%'");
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
        db.Accessories.AddRange(SeedData.Accessories());
        db.Shelters.AddRange(SeedData.Shelters());
        var labels = SeedData.Labels().ToDictionary(static l => l.Id);
        db.Labels.AddRange(labels.Values);
        foreach (var (postId, labelId) in SeedData.LabelPosts())
        {
            db.Posts.Local.First(p => p.Id == postId).Labels.Add(labels[labelId]);
        }

        db.Toys.AddRange(SeedData.Toys());
        db.Pets.AddRange(SeedData.Pets());
        db.Collars.AddRange(SeedData.Collars());
        db.Customers.AddRange(SeedData.Customers());
        db.Shipments.AddRange(SeedData.Shipments());
        db.Shelves.AddRange(SeedData.Shelves());
        db.Publishers.AddRange(SeedData.Publishers());
        db.Media.AddRange(SeedData.Media());
        db.Invoices.AddRange(SeedData.Invoices());
        db.Payments.AddRange(SeedData.Payments());
        db.Vehicles.AddRange(SeedData.Vehicles());
        db.Stores.AddRange(SeedData.Stores());
        db.Clubs.AddRange(SeedData.Clubs());
        db.Assets.AddRange(SeedData.Assets());
        db.Passes.AddRange(SeedData.Passes());

        await db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
