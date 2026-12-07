using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Tests.TestModel;

public sealed class Product
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public int? Stock { get; set; }

    public bool IsActive { get; set; }

    public Guid ExternalId { get; set; }

    public decimal Price { get; set; }
}

public sealed class Order
{
    public int Id { get; set; }

    public Address ShippingAddress { get; set; } = new();
}

public sealed class Customer
{
    public int Id { get; set; }

    public Address Address { get; set; } = new();
}

public sealed class Address
{
    public string City { get; set; } = "";
}

/// <summary>Base for the binding test contexts; each subclass has its own cached EF model.</summary>
public abstract class BindingContext : DbContext
{
    private const string UnusedConnectionString = "Server=unused;Database=unused";

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.UseSqlServer(UnusedConnectionString);
}

/// <summary>Products with schema, renamed column, sizes, precision and a shadow property.</summary>
public sealed class ProductContext : BindingContext
{
    public const string CreatedAtShadowProperty = "CreatedAt";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Product>(b =>
        {
            b.ToTable("Products", "catalog");
            b.Property(p => p.Name).HasColumnName("ProductName").HasMaxLength(100);
            b.Property(p => p.Price).HasPrecision(18, 2);
            b.Property<DateTime>(CreatedAtShadowProperty);
        });
}

/// <summary>Products with EF's default mapping.</summary>
public sealed class PlainProductContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Product>();
}

public sealed class ConverterContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Product>().Property(p => p.Name).HasConversion(v => v.ToUpperInvariant(), v => v);
}

public sealed class OwnedContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Order>().OwnsOne(o => o.ShippingAddress);
}

public sealed class Contact
{
    public int Id { get; set; }

    public List<Address> Addresses { get; set; } = [];
}

public sealed class Profile
{
    public int Id { get; set; }

    public Address? Home { get; set; }

    public List<Address> Places { get; set; } = [];

    public List<string> Tags { get; set; } = [];
}

/// <summary>An owned object and an owned collection stored as JSON.</summary>
public sealed class JsonContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Profile>(p =>
        {
            p.OwnsOne(x => x.Home, h => h.ToJson());
            p.OwnsMany(x => x.Places, h => h.ToJson());
        });
}

/// <summary>An owned collection in a table of its own.</summary>
public sealed class OwnedCollectionContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Contact>().OwnsMany(x => x.Addresses);
}

public sealed class ComplexContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Customer>().ComplexProperty(c => c.Address);
}

public sealed class Enrollment
{
    public int StudentId { get; set; }

    public int CourseId { get; set; }

    public int Grade { get; set; }
}

public sealed class Report
{
    public string Title { get; set; } = "";

    public int Total { get; set; }
}

/// <summary>A composite key declared in a different order than the properties sort.</summary>
public sealed class CompositeKeyContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Enrollment>().HasKey(e => new { e.StudentId, e.CourseId });
}

public sealed class KeylessContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Report>().HasNoKey().ToTable("Reports");
}

public sealed class ViewContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Product>().ToView("ProductsView");
}

public sealed class SqlQueryContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Product>().ToSqlQuery("SELECT * FROM Products WHERE Price > 1");
}

public sealed class FunctionContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Product>().ToFunction("CheapProducts");
}
