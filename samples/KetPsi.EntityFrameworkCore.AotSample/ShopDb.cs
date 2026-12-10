using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AotSample;

public enum Category
{
    Books,
    Games,
    Music,
}

public sealed class Product
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal Price { get; set; }

    public int? Stock { get; set; }

    public bool IsActive { get; set; }

    public Category Category { get; set; }

    public DateTime CreatedAt { get; set; }

    public List<Review> Reviews { get; set; } = [];

    /// <summary>Many-to-many, through a join table EF Core maps as a shared-type property bag.</summary>
    public List<Tag> Tags { get; set; } = [];

    /// <summary>A complex type, stored in the row (Size_Width, Size_Height).</summary>
    public Dimensions Size { get; set; } = new();

    /// <summary>An optional owned type in the row (Supplier_Name, Supplier_Country).</summary>
    public Supplier? Supplier { get; set; }

    /// <summary>An owned collection in a table of its own, loaded with its product.</summary>
    public List<Warehouse> Warehouses { get; set; } = [];

    /// <summary>An owned type stored as JSON, with an owned collection in it.</summary>
    public Specs? Specs { get; set; }

    /// <summary>A primitive collection, stored as a JSON array.</summary>
    public List<string> Keywords { get; set; } = [];
}

public sealed class Dimensions
{
    public int Width { get; set; }

    public int Height { get; set; }
}

public sealed class Supplier
{
    public string Name { get; set; } = "";

    public string Country { get; set; } = "";
}

public sealed class Warehouse
{
    public string Code { get; set; } = "";

    public int Stock { get; set; }
}

public sealed class Specs
{
    public string Color { get; set; } = "";

    public int Weight { get; set; }

    public List<Feature> Features { get; set; } = [];
}

public sealed class Feature
{
    public string Name { get; set; } = "";
}

public sealed class Tag
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Product> Products { get; set; } = [];
}

public sealed class Review
{
    public int Id { get; set; }

    public int ProductId { get; set; }

    public Product Product { get; set; } = null!;

    public int Stars { get; set; }
}

/// <summary>A strongly typed key, stored as its number through a value converter.</summary>
public readonly record struct CouponId(int Value);

/// <summary>A value object of a class, stored as its text through a value converter.</summary>
public sealed record CouponNote(string Text);

public enum Discount
{
    Percent,
    Fixed,
}

/// <summary>Properties stored through value converters: the key, an enum as a string and a bool as 'Y' or 'N'.</summary>
public sealed class Coupon
{
    public CouponId Id { get; set; }

    public string Code { get; set; } = "";

    public Discount Discount { get; set; }

    public bool IsActive { get; set; }

    public int ProductId { get; set; }

    public Product Product { get; set; } = null!;

    /// <summary>A class EF Core stores as text with its own converter.</summary>
    public Uri? Terms { get; set; }

    /// <summary>A class stored as text through the model's converter.</summary>
    public CouponNote? Note { get; set; }
}

/// <summary>The abstract root of a table-per-hierarchy mapping, with EF Core's default string discriminator.</summary>
public abstract class Pet
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>Has a property named like its sibling's, which EF Core stores in a column of its own here, Cat_Color.</summary>
public sealed class Cat : Pet
{
    public int Lives { get; set; }

    public string? Color { get; set; }
}

public class Dog : Pet
{
    public string Breed { get; set; } = "";

    public string? Color { get; set; }

    /// <summary>A collection only dogs have, which a query of pets reads through a cast.</summary>
    public List<Collar> Collars { get; set; } = [];
}

public sealed class Collar
{
    public int Id { get; set; }

    public int DogId { get; set; }

    public string Color { get; set; } = "";
}

public sealed class Puppy : Dog
{
    public int AgeWeeks { get; set; }
}

/// <summary>A projection target built through its constructor.</summary>
public sealed record ProductPrice(int Id, decimal Price);

/// <summary>A Database.SqlQuery result read from the columns named like its properties.</summary>
public sealed record ProductStock(int Id, string Name, int? Stock);

/// <summary>A projection target built with an object initializer.</summary>
public sealed class ProductLabel
{
    public int Id { get; init; }

    public string Label { get; init; } = "";
}

/// <summary>The abstract root of a table-per-type mapping: a table for each type, with the columns it declares.</summary>
public abstract class Promotion
{
    public int Id { get; set; }

    public string Title { get; set; } = "";
}

public sealed class PercentPromotion : Promotion
{
    public int Percent { get; set; }
}

public sealed class BundlePromotion : Promotion
{
    public int Size { get; set; }
}

/// <summary>The abstract root of a table-per-concrete-type mapping: a table for each concrete type, with every column.</summary>
public abstract class Fee
{
    public int Id { get; set; }

    public decimal Amount { get; set; }
}

public sealed class FlatFee : Fee
{
    public string Label { get; set; } = "";
}

public sealed class RateFee : Fee
{
    public int Rate { get; set; }
}

public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    /// <summary>A shadow property: tracked queries must hand its value to the change tracker.</summary>
    public const string Revision = "Revision";

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Review> Reviews => Set<Review>();

    public DbSet<Coupon> Coupons => Set<Coupon>();

    public DbSet<Promotion> Promotions => Set<Promotion>();

    public DbSet<Fee> Fees => Set<Fee>();

    public DbSet<Pet> Pets => Set<Pet>();

    public DbSet<Dog> Dogs => Set<Dog>();

    public DbSet<Tag> Tags => Set<Tag>();

    public static DbContextOptions<ShopDb> Options(string connectionString)
    {
        var builder = new DbContextOptionsBuilder<ShopDb>().UseSqlServer(connectionString);
#if KETPSI_COMPILED_MODEL
        // Native AOT cannot build the model at runtime; eng/Update-CompiledModels.ps1 regenerates it.
        builder.UseModel(CompiledModel.ShopDbModel.Instance);
#endif
        return builder.Options;
    }

    private static void ConfigureNote(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder builder)
        => builder.Property("Note").HasConversion(new ValueConverter<CouponNote, string>(n => n.Text, v => new CouponNote(v))).HasMaxLength(30);

    // Compiled models cannot contain query filters, so this model has none.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(b =>
        {
            b.ToTable("Products", "shop");
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.Name).HasMaxLength(100);
            b.Property(p => p.Price).HasPrecision(10, 2);
            b.Property<int>(Revision);
            b.HasMany(p => p.Tags).WithMany(t => t.Products).UsingEntity(j => j.ToTable("ProductTags", "shop"));
#if NET10_0_OR_GREATER
            b.ComplexProperty(p => p.Size);
#else
            // EF Core 9's compiled models can't map a complex type; the differential tests cover KetPsi's reading on 9.
            b.Ignore(p => p.Size);
#endif
            b.OwnsOne(p => p.Supplier, s =>
            {
                s.Property(x => x.Name).HasMaxLength(50);
                s.Property(x => x.Country).HasMaxLength(2);
            });
            b.OwnsMany(p => p.Warehouses, w =>
            {
                w.ToTable("Warehouses", "shop");
                w.Property(x => x.Code).HasMaxLength(10);
            });
            b.OwnsOne(p => p.Specs, s =>
            {
                s.ToJson();
                s.OwnsMany(x => x.Features);
            });
        });

        modelBuilder.Entity<Tag>(b =>
        {
            b.ToTable("Tags", "shop");
            b.Property(t => t.Id).ValueGeneratedNever();
            b.Property(t => t.Name).HasMaxLength(20);
        });

        modelBuilder.Entity<Collar>(b =>
        {
            b.ToTable("Collars", "shop");
            b.Property(c => c.Id).ValueGeneratedNever();
            b.Property(c => c.Color).HasMaxLength(10);
        });

        modelBuilder.Entity<Review>(b =>
        {
            b.ToTable("Reviews", "shop");
            b.Property(r => r.Id).ValueGeneratedNever();
            b.HasOne(r => r.Product).WithMany(p => p.Reviews).HasForeignKey(r => r.ProductId);
        });

        modelBuilder.Entity<Coupon>(b =>
        {
            b.ToTable("Coupons", "shop");
            b.Property(c => c.Id).HasConversion(id => id.Value, value => new CouponId(value)).ValueGeneratedNever();
            b.Property(c => c.Code).HasMaxLength(20);
            b.Property(c => c.Discount).HasConversion<string>().HasMaxLength(10);
            b.Property(c => c.IsActive).HasConversion(new BoolToStringConverter("N", "Y")).HasMaxLength(1);
            b.HasOne(c => c.Product).WithMany().HasForeignKey(c => c.ProductId);
            b.Navigation(c => c.Product).AutoInclude();
            b.Property(c => c.Terms).HasMaxLength(50);
        });

        // A converter configured in a helper on the non-generic builder, whose entity the build finds from the call.
        ConfigureNote(modelBuilder.Entity(typeof(Coupon)));

        modelBuilder.Entity<Promotion>(b =>
        {
            b.UseTptMappingStrategy();
            b.ToTable("Promotions", "shop");
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.Title).HasMaxLength(20);
        });
        modelBuilder.Entity<PercentPromotion>().ToTable("PercentPromotions", "shop");
        modelBuilder.Entity<BundlePromotion>().ToTable("BundlePromotions", "shop");

        modelBuilder.Entity<Fee>(b =>
        {
            b.UseTpcMappingStrategy();
            b.Property(f => f.Id).ValueGeneratedNever();
            b.Property(f => f.Amount).HasPrecision(10, 2);
        });
        modelBuilder.Entity<FlatFee>(b =>
        {
            b.ToTable("FlatFees", "shop");
            b.Property(f => f.Label).HasMaxLength(20);
        });
        modelBuilder.Entity<RateFee>().ToTable("RateFees", "shop");

        modelBuilder.Entity<Pet>(b =>
        {
            b.ToTable("Pets", "shop");
            b.Property(p => p.Id).ValueGeneratedNever();
            b.Property(p => p.Name).HasMaxLength(20);
        });

        modelBuilder.Entity<Cat>(b => b.Property(c => c.Color).HasMaxLength(10));
        modelBuilder.Entity<Dog>(b =>
        {
            b.Property(d => d.Breed).HasMaxLength(10);
            b.Property(d => d.Color).HasMaxLength(10);
            b.HasMany(d => d.Collars).WithOne().HasForeignKey(c => c.DogId);
        });
        modelBuilder.Entity<Puppy>();
    }
}

/// <summary>Lets <c>dotnet ef dbcontext optimize</c> create the context; the connection is never opened.</summary>
public sealed class ShopDbDesignTimeFactory : IDesignTimeDbContextFactory<ShopDb>
{
    private const string DesignTimeConnectionString = "Server=design-time;Database=design-time";

    public ShopDb CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<ShopDb>().UseSqlServer(DesignTimeConnectionString).Options);
}
