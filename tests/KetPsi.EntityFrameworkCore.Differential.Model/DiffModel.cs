using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace KetPsi.EntityFrameworkCore.Differential;

public enum Status
{
    Draft,
    Published,
    Archived,
}

public sealed class Blog
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int Rating { get; set; }

    public bool IsActive { get; set; }

    public int? Views { get; set; }

    public Status Status { get; set; }

    public DateTime CreatedAt { get; set; }

    public decimal Price { get; set; }

    public Guid ExternalId { get; set; }

    public bool IsDeleted { get; set; }

    public int TenantId { get; set; }

    public int? AuthorId { get; set; }

    public Author? Author { get; set; }

    public List<Post> Posts { get; set; } = [];
}

public sealed class Author
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public ICollection<Blog>? Blogs { get; set; }
}

public sealed class Post
{
    public int Id { get; set; }

    public int BlogId { get; set; }

    public Blog Blog { get; set; } = null!;

    public string Title { get; set; } = "";

    public bool IsDeleted { get; set; }

    /// <summary>Without an initializer, so whoever loads the comments creates the collection.</summary>
    public ICollection<Comment>? Comments { get; set; }

    /// <summary>Many-to-many through <see cref="PostTag"/>.</summary>
    public List<Tag> Tags { get; set; } = [];

    /// <summary>Many-to-many through a shared-type join entity: EF Core maps the join without a class.</summary>
    public List<Label> Labels { get; set; } = [];
}

/// <summary>A label of posts, related through a join entity EF Core creates as a property bag.</summary>
public sealed class Label
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Post> Posts { get; set; } = [];
}

/// <summary>A tag of posts, whose filter hides hidden tags.</summary>
public sealed class Tag
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public bool IsHidden { get; set; }

    public List<Post> Posts { get; set; } = [];
}

/// <summary>The join entity class between posts and tags.</summary>
public sealed class PostTag
{
    public int PostId { get; set; }

    public int TagId { get; set; }
}

public sealed class Comment
{
    public int Id { get; set; }

    public int PostId { get; set; }

    public Post Post { get; set; } = null!;

    public string Text { get; set; } = "";
}

/// <summary>A strongly typed key, stored as its number through a value converter.</summary>
public readonly record struct TicketId(int Value);

/// <summary>Reads a <see cref="TicketId"/> from its number, the default type mapping of the results of SqlQuery.</summary>
public sealed class TicketIdConverter() : ValueConverter<TicketId, int>(id => id.Value, value => new TicketId(value));

/// <summary>Stores a set of numbers as one comma-separated string, configured for every such property of the model.</summary>
public sealed class NumberSetConverter() : ValueConverter<HashSet<int>, string>(
    v => string.Join(',', v.Order()),
    v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToHashSet());

/// <summary>Compares sets of numbers by their elements.</summary>
public sealed class NumberSetComparer() : Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<HashSet<int>>(
    (a, b) => a!.SetEquals(b!), v => v.Order().Aggregate(0, (h, n) => HashCode.Combine(h, n)), v => v.ToHashSet());

/// <summary>A class stored as text, configured through the non-generic entity type builder.</summary>
public sealed record Handle(string Name);

/// <summary>A value object of a class, stored as its address through a value converter.</summary>
public sealed record Email(string Address)
{
    public string Domain => Address[(Address.IndexOf('@', StringComparison.Ordinal) + 1)..];
}

public enum Priority
{
    Low,
    Normal,
    High,
}

/// <summary>
/// An entity whose properties go through value converters: a strongly typed key, enums stored as strings, bools stored
/// as 'Y' or 'N', a nullable number stored as text, a string stored upper case and a date read back as UTC.
/// </summary>
public sealed class Ticket
{
    public TicketId Id { get; set; }

    public string Code { get; set; } = "";

    public Priority Priority { get; set; }

    public Priority? Escalated { get; set; }

    public bool IsOpen { get; set; }

    public bool IsArchived { get; set; }

    public int? Points { get; set; }

    public DateTime DueAt { get; set; }

    /// <summary>A class EF Core stores as text with its own converter.</summary>
    public Uri? Link { get; set; }

    /// <summary>A collection a converter stores as one comma-separated string, not a primitive collection.</summary>
    public List<string> Labels { get; set; } = [];

    /// <summary>A class stored as text through the model's converter.</summary>
    public Email? Contact { get; set; }

    /// <summary>A collection type every property of which a converter stores as one string (Properties&lt;T&gt;()).</summary>
    public HashSet<int> Watchers { get; set; } = [];

    /// <summary>A class converted through <c>Entity(typeof(Ticket)).Property("Owner")</c>.</summary>
    public Handle? Owner { get; set; }

    /// <summary>A collection converted through <c>Entity("...Ticket").Property("Steps")</c>.</summary>
    public List<int> Steps { get; set; } = [];

    public List<TicketNote> Notes { get; set; } = [];
}

public sealed class TicketNote
{
    public int Id { get; set; }

    public TicketId TicketId { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public string Text { get; set; } = "";
}

/// <summary>The context both query builds run on: stock EF Core and KetPsi.</summary>
public enum Shade
{
    Draft,
    Active,
    Retired,
}

/// <summary>A category, whose filter hides names starting with an underscore.</summary>
public sealed class GadgetCategory
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Prefix { get; set; }

    public List<Gadget> Gadgets { get; set; } = [];
}

/// <summary>Columns of every kind computed values combine: nullable strings and numbers, short, long, double, decimal.</summary>
public sealed class Gadget
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Code { get; set; }

    public string? Note { get; set; }

    public decimal Price { get; set; }

    public decimal? Cost { get; set; }

    public int Quantity { get; set; }

    public int? Discount { get; set; }

    public short Stock { get; set; }

    public long Views { get; set; }

    public double Rating { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ShippedAt { get; set; }

    public bool IsActive { get; set; }

    public bool? IsFeatured { get; set; }

    public Shade Shade { get; set; }

    public int CategoryId { get; set; }

    public GadgetCategory Category { get; set; } = null!;
}

/// <summary>A shelter, whose pets are of every type of the hierarchy.</summary>
public sealed class Shelter
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Pet> Pets { get; set; } = [];
}

/// <summary>The abstract root of a table-per-hierarchy mapping, with EF Core's default string discriminator.</summary>
public abstract class Pet
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int? ShelterId { get; set; }

    public Shelter? Shelter { get; set; }
}

/// <summary>Has a reference only cats have, which a query of pets reads through a cast.</summary>
public sealed class Cat : Pet
{
    public int Lives { get; set; }

    public string? Color { get; set; }

    public int? ToyId { get; set; }

    public Toy? Toy { get; set; }
}

/// <summary>Has a property named like its sibling's, which EF Core maps to a column of its own, Dog_Color.</summary>
public class Dog : Pet
{
    public string Breed { get; set; } = "";

    public string? Color { get; set; }

    /// <summary>A collection only dogs, puppies included, have.</summary>
    public List<Collar> Collars { get; set; } = [];
}

public sealed class Puppy : Dog
{
    public int AgeWeeks { get; set; }
}

/// <summary>A complex type with a nested complex type, stored in its owner's columns (Home_City, Home_Country_Code).</summary>
public sealed class Address
{
    public string Street { get; set; } = "";

    public string City { get; set; } = "";

    public Country Country { get; set; } = new();
}

public sealed class Country
{
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";
}

/// <summary>A complex struct.</summary>
public struct Money
{
    public decimal Amount { get; set; }

    public string Currency { get; set; }
}

/// <summary>An optional owned type in its owner's table (Work_City, Work_Floor), tracked as an entry of its own.</summary>
public sealed class Location
{
    public string City { get; set; } = "";

    public int Floor { get; set; }
}

/// <summary>An owned collection in a table of its own, loaded with its owner.</summary>
public sealed class Phone
{
    public string Number { get; set; } = "";

    public string Kind { get; set; } = "";
}

/// <summary>An owned type stored as JSON, with an owned collection nested in it.</summary>
public sealed class Prefs
{
    public string Theme { get; set; } = "";

    public int Size { get; set; }

    public List<Alert> Alerts { get; set; } = [];
}

public sealed class Alert
{
    public string Name { get; set; } = "";

    public bool On { get; set; }
}

/// <summary>An owned collection stored as JSON.</summary>
public sealed class Visit
{
    public DateTime At { get; set; }

    public int Pages { get; set; }

    public Device? Device { get; set; }
}

/// <summary>An owned object nested in the elements of an owned collection stored as JSON, renamed in the document.</summary>
public sealed class Device
{
    public string Name { get; set; } = "";

    public string? Os { get; set; }
}

#if NET10_0_OR_GREATER
/// <summary>A complex type stored as JSON (EF Core 10 and later).</summary>
public sealed class Geo
{
    public double Lat { get; set; }

    public double Lng { get; set; }
}

/// <summary>A complex collection stored as JSON (EF Core 10 and later).</summary>
public sealed class Note
{
    public string Text { get; set; } = "";

    public int Stars { get; set; }
}
#endif

public sealed class Customer
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public Address Home { get; set; } = new();

    public Money Balance { get; set; }

    public Location? Work { get; set; }

    public List<Phone> Phones { get; set; } = [];

    public Prefs? Prefs { get; set; }

    public List<Visit> Visits { get; set; } = [];

    /// <summary>Primitive collections, stored as JSON arrays.</summary>
    public List<string> Labels { get; set; } = [];

    public int[] Scores { get; set; } = [];
#if NET10_0_OR_GREATER

    public Geo Geo { get; set; } = new();

    public List<Note> Notes { get; set; } = [];
#endif
}

/// <summary>A complex property of an entity that has a navigation to another entity with one.</summary>
public sealed class Shipment
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public Customer Customer { get; set; } = null!;

    public Address ShipTo { get; set; } = new();
}

/// <summary>A cat's toy.</summary>
public sealed class Toy
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>A dog's collar, with a reference back to its derived owner.</summary>
public sealed class Collar
{
    public int Id { get; set; }

    public int DogId { get; set; }

    public string Color { get; set; } = "";

    public Dog? Dog { get; set; }
}

public sealed class DiffDb(string connectionString, int tenantId, CommandCounter? counter = null) : DbContext
{
    public const string SoftDeleteFilter = "SoftDelete";
    public const string TenantFilter = "Tenant";

    /// <summary>A shadow property, so tracked queries must carry values the entity class does not have.</summary>
    public const string Revision = "Revision";

    private readonly int _tenantId = tenantId;

    public DbSet<Blog> Blogs => Set<Blog>();

    public DbSet<Author> Authors => Set<Author>();

    public DbSet<Post> Posts => Set<Post>();

    public DbSet<Comment> Comments => Set<Comment>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<PostTag> PostTags => Set<PostTag>();

    public DbSet<Label> Labels => Set<Label>();

    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<TicketNote> TicketNotes => Set<TicketNote>();

    public DbSet<Gadget> Gadgets => Set<Gadget>();

    public DbSet<GadgetCategory> GadgetCategories => Set<GadgetCategory>();

    public DbSet<Shelter> Shelters => Set<Shelter>();

    public DbSet<Pet> Pets => Set<Pet>();

    public DbSet<Cat> Cats => Set<Cat>();

    public DbSet<Dog> Dogs => Set<Dog>();

    public DbSet<Toy> Toys => Set<Toy>();

    public DbSet<Collar> Collars => Set<Collar>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Shipment> Shipments => Set<Shipment>();

    public DbSet<Shelf> Shelves => Set<Shelf>();

    public DbSet<Publisher> Publishers => Set<Publisher>();

    public DbSet<Media> Media => Set<Media>();

    public DbSet<Book> Books => Set<Book>();

    public DbSet<Film> Films => Set<Film>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<CardPayment> CardPayments => Set<CardPayment>();

    public DbSet<BankPayment> BankPayments => Set<BankPayment>();

    /// <summary>Gadgets read from a view, which the fixture creates.</summary>
    public DbSet<GadgetName> GadgetNames => Set<GadgetName>();

    /// <summary>Gadgets read from SQL of their own.</summary>
    public DbSet<ExpensiveGadget> ExpensiveGadgets => Set<ExpensiveGadget>();

    /// <summary>Gadgets read from a table-valued function, which the fixture creates.</summary>
    public DbSet<ActiveGadget> ActiveGadgets => Set<ActiveGadget>();

    /// <summary>Keyless rows of a view.</summary>
    public DbSet<GadgetStat> GadgetStats => Set<GadgetStat>();

    /// <summary>The gadgets of more than a quantity whose name starts with a prefix: a table-valued function with parameters.</summary>
    public IQueryable<Gadget> GadgetsOver(int min, string prefix) => FromExpression(() => GadgetsOver(min, prefix));

    /// <summary>Accessories, whose query filter reads through a required and an optional navigation.</summary>
    public DbSet<Accessory> Accessories => Set<Accessory>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<Car> Cars => Set<Car>();

    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<Store> Stores => Set<Store>();

    /// <summary>A table-per-type hierarchy with complex, owned and primitive collection members.</summary>
    public DbSet<Asset> Assets => Set<Asset>();

    public DbSet<Machine> Machines => Set<Machine>();

    public DbSet<Tool> Tools => Set<Tool>();

    /// <summary>A table-per-concrete-type hierarchy with complex and primitive collection members.</summary>
    public DbSet<Pass> Passes => Set<Pass>();

    public DbSet<RailPass> RailPasses => Set<RailPass>();

    public DbSet<Club> Clubs => Set<Club>();

    public DbSet<Member> Members => Set<Member>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlServer(connectionString);
        if (counter is not null)
        {
            optionsBuilder.AddInterceptors(counter);
        }
    }

    // The results of Database.SqlQuery<TicketId> are read through the converter, as in EF Core.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.DefaultTypeMapping<TicketId>().HasConversion<TicketIdConverter>();
        configurationBuilder.Properties<HashSet<int>>().HaveConversion<NumberSetConverter, NumberSetComparer>().HaveMaxLength(30);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Blog>(b =>
        {
            b.ToTable("Blogs", "diff");
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Name).HasMaxLength(50);
            b.Property(x => x.Price).HasPrecision(10, 2);
            b.Property<int>(Revision);
#if NET10_0_OR_GREATER
            b.HasQueryFilter(SoftDeleteFilter, x => !x.IsDeleted);
            b.HasQueryFilter(TenantFilter, x => x.TenantId == _tenantId);
#else
            b.HasQueryFilter(x => !x.IsDeleted && x.TenantId == _tenantId);
#endif
            b.HasOne(x => x.Author).WithMany(a => a.Blogs).HasForeignKey(x => x.AuthorId);
        });

        modelBuilder.Entity<Author>(a =>
        {
            a.ToTable("Authors", "diff");
            a.Property(x => x.Id).ValueGeneratedNever();
            a.Property(x => x.Name).HasMaxLength(50);
        });

        modelBuilder.Entity<Post>(p =>
        {
            p.ToTable("Posts", "diff");
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.Title).HasMaxLength(50);
            p.HasOne(x => x.Blog).WithMany(b => b.Posts).HasForeignKey(x => x.BlogId);
            p.HasQueryFilter(x => !x.IsDeleted);
        });

        modelBuilder.Entity<Comment>(c =>
        {
            c.ToTable("Comments", "diff");
            c.Property(x => x.Id).ValueGeneratedNever();
            c.Property(x => x.Text).HasMaxLength(50);
            c.HasOne(x => x.Post).WithMany(p => p.Comments).HasForeignKey(x => x.PostId);
        });

        modelBuilder.Entity<Tag>(t =>
        {
            t.ToTable("Tags", "diff");
            t.Property(x => x.Id).ValueGeneratedNever();
            t.Property(x => x.Name).HasMaxLength(20);
            t.HasQueryFilter(x => !x.IsHidden);
            t.HasMany(x => x.Posts).WithMany(p => p.Tags).UsingEntity<PostTag>(
                right => right.HasOne<Post>().WithMany().HasForeignKey(x => x.PostId),
                left => left.HasOne<Tag>().WithMany().HasForeignKey(x => x.TagId),
                join =>
                {
                    join.ToTable("PostTags", "diff");
                    join.HasKey(x => new { x.PostId, x.TagId });
                });
        });

        // A filter on a converted bool, so filters send the stored value too.
        modelBuilder.Entity<Ticket>(t =>
        {
            t.ToTable("Tickets", "diff");
            t.Property(x => x.Id).HasConversion(id => id.Value, value => new TicketId(value)).ValueGeneratedNever();
            t.Property(x => x.Code).HasConversion(v => v.ToUpperInvariant(), v => v.ToLowerInvariant()).HasMaxLength(10);
            t.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            t.Property(x => x.Escalated).HasConversion<string>().HasMaxLength(10);
            t.Property(x => x.IsOpen).HasConversion(new BoolToStringConverter("N", "Y")).HasMaxLength(1);
            t.Property(x => x.IsArchived).HasConversion(new BoolToStringConverter("N", "Y")).HasMaxLength(1);
            t.Property(x => x.Points).HasConversion(v => v.ToString(), v => int.Parse(v!, System.Globalization.CultureInfo.InvariantCulture)).HasMaxLength(10);
            t.Property(x => x.DueAt).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            t.Property(x => x.Link).HasMaxLength(50);
            t.Property(x => x.Labels).HasConversion(
                v => string.Join(',', v),
                v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<string>>(
                    (a, b) => a!.SequenceEqual(b!), v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode(StringComparison.Ordinal))), v => v.ToList()))
                .HasMaxLength(50);
            t.Property(x => x.Contact).HasConversion(v => v!.Address, v => new Email(v)).HasMaxLength(30);
            t.HasQueryFilter(x => !x.IsArchived);
        });

        // The non-generic entity type builder, whose properties are named by strings, also passed into a helper.
        modelBuilder.Entity(typeof(Ticket)).Property("Owner")
            .HasConversion(new ValueConverter<Handle, string>(v => v.Name, v => new Handle(v))).HasMaxLength(20);
        ConfigureSteps(modelBuilder.Entity("KetPsi.EntityFrameworkCore.Differential.Ticket"));

        modelBuilder.Entity<TicketNote>(n =>
        {
            n.ToTable("TicketNotes", "diff");
            n.Property(x => x.Id).ValueGeneratedNever();
            n.Property(x => x.TicketId).HasConversion(id => id.Value, value => new TicketId(value));
            n.Property(x => x.Text).HasMaxLength(50);
            n.HasOne(x => x.Ticket).WithMany(t => t.Notes).HasForeignKey(x => x.TicketId);
        });

        // A filter with a string method, so filters translate them too.
        modelBuilder.Entity<GadgetCategory>(c =>
        {
            c.ToTable("GadgetCategories", "diff");
            c.Property(x => x.Id).ValueGeneratedNever();
            c.Property(x => x.Name).HasMaxLength(20);
            c.Property(x => x.Prefix).HasMaxLength(10);
            c.HasQueryFilter(x => !x.Name.StartsWith("_"));
        });

        modelBuilder.Entity<Gadget>(g =>
        {
            g.ToTable("Gadgets", "diff");
            g.Property(x => x.Id).ValueGeneratedNever();
            g.Property(x => x.Name).HasMaxLength(50);
            g.Property(x => x.Code).HasMaxLength(10);
            g.Property(x => x.Note).HasMaxLength(20);
            g.Property(x => x.Price).HasPrecision(18, 2);
            g.Property(x => x.Cost).HasPrecision(18, 2);
            g.HasOne(x => x.Category).WithMany(c => c.Gadgets).HasForeignKey(x => x.CategoryId);
        });

        modelBuilder.Entity<Label>(l =>
        {
            l.ToTable("Labels", "diff");
            l.Property(x => x.Id).ValueGeneratedNever();
            l.Property(x => x.Name).HasMaxLength(20);
            l.HasMany(x => x.Posts).WithMany(p => p.Labels).UsingEntity(join => join.ToTable("LabelPosts", "diff"));
        });

        modelBuilder.Entity<Shelter>(s =>
        {
            s.ToTable("Shelters", "diff");
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.Name).HasMaxLength(20);
        });

        // One table for the hierarchy; the root's filter applies to every derived set, as in EF Core.
        modelBuilder.Entity<Pet>(p =>
        {
            p.ToTable("Pets", "diff");
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.Name).HasMaxLength(20);
            p.HasOne(x => x.Shelter).WithMany(s => s.Pets).HasForeignKey(x => x.ShelterId);
            p.HasQueryFilter(x => !x.Name.StartsWith("_"));
        });

        // A table for each media type; the root's filter applies to every derived set.
        modelBuilder.Entity<Shelf>(s =>
        {
            s.ToTable("Shelves", "diff");
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.Name).HasMaxLength(20);
            s.HasMany(x => x.Items).WithOne(x => x.Shelf).HasForeignKey(x => x.ShelfId);
        });
        modelBuilder.Entity<Publisher>(p =>
        {
            p.ToTable("Publishers", "diff");
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.Name).HasMaxLength(20);
        });
        modelBuilder.Entity<Media>(m =>
        {
            m.UseTptMappingStrategy();
            m.ToTable("Media", "diff");
            m.Property(x => x.Id).ValueGeneratedNever();
            m.Property(x => x.Title).HasMaxLength(20);
            m.HasQueryFilter(x => !x.IsArchived);
        });
        modelBuilder.Entity<Book>(b =>
        {
            b.ToTable("Books", "diff");
            b.Property(x => x.Format).HasMaxLength(10);
            b.HasOne(x => x.Publisher).WithMany().HasForeignKey(x => x.PublisherId);
        });
        modelBuilder.Entity<Film>(f =>
        {
            f.ToTable("Films", "diff");
            f.Property(x => x.Format).HasMaxLength(10);
        });
        modelBuilder.Entity<Series>().ToTable("Series", "diff");

        // A table for each concrete payment type, with every column of its type.
        modelBuilder.Entity<Invoice>(i =>
        {
            i.ToTable("Invoices", "diff");
            i.Property(x => x.Id).ValueGeneratedNever();
            i.Property(x => x.Number).HasMaxLength(10);
            i.HasMany(x => x.Payments).WithOne(x => x.Invoice).HasForeignKey(x => x.InvoiceId);
        });
        // Entities not mapped to a table: a view, SQL and a table-valued function, read as EF Core reads them.
        modelBuilder.Entity<GadgetName>().ToView("GadgetNames", "diff");
        modelBuilder.Entity<ExpensiveGadget>(e =>
        {
            e.ToTable((string?)null);
            e.ToSqlQuery("SELECT Id, Name, Price FROM diff.Gadgets WHERE Price > 9");
            e.Property(x => x.Price).HasPrecision(18, 2);
        });
        modelBuilder.Entity<ActiveGadget>(a =>
        {
            a.ToTable((string?)null);
            a.ToFunction("ActiveGadgets");
        });
        modelBuilder.Entity<GadgetStat>().HasNoKey().ToView("GadgetStats", "diff");
        modelBuilder.HasDbFunction(typeof(DiffDb).GetMethod(nameof(GadgetsOver), [typeof(int), typeof(string)])!);

        // A query filter through navigations: a required one, which drops the rows whose gadget it filters out, and an
        // optional one to a filtered entity, which reads null for a hidden category.
        modelBuilder.Entity<Accessory>(a =>
        {
            a.ToTable("Accessories", "diff");
            a.Property(x => x.Id).ValueGeneratedNever();
            a.HasOne(x => x.Gadget).WithMany().HasForeignKey(x => x.GadgetId).IsRequired();
            a.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.NoAction);
            a.HasQueryFilter(x => x.Gadget.Quantity > 0 && (x.Category == null || x.Category.Name != "Toys"));
        });

        modelBuilder.Entity<Payment>(p =>
        {
            p.UseTpcMappingStrategy();
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.Amount).HasPrecision(10, 2);
            p.HasQueryFilter(x => !x.IsVoid);
        });
        modelBuilder.Entity<CardPayment>(c =>
        {
            c.ToTable("CardPayments", "diff");
            c.Property(x => x.Last4).HasMaxLength(4);
            c.Property(x => x.Reference).HasMaxLength(10);
        });
        modelBuilder.Entity<BankPayment>(b =>
        {
            b.ToTable("BankPayments", "diff");
            b.Property(x => x.Iban).HasMaxLength(10);
            b.Property(x => x.Reference).HasMaxLength(10);
        });
        modelBuilder.Entity<WirePayment>(w =>
        {
            w.ToTable("WirePayments", "diff");
            w.Property(x => x.Swift).HasMaxLength(10);
        });

        modelBuilder.Entity<Cat>(c =>
        {
            c.Property(x => x.Color).HasMaxLength(10);
            c.HasOne(x => x.Toy).WithMany().HasForeignKey(x => x.ToyId);
        });
        modelBuilder.Entity<Dog>(d =>
        {
            d.Property(x => x.Breed).HasMaxLength(10);
            d.Property(x => x.Color).HasMaxLength(10);
            d.HasMany(x => x.Collars).WithOne(x => x.Dog).HasForeignKey(x => x.DogId);
        });
        modelBuilder.Entity<Toy>(t =>
        {
            t.ToTable("Toys", "diff");
            t.Property(x => x.Id).ValueGeneratedNever();
            t.Property(x => x.Name).HasMaxLength(20);
        });
        modelBuilder.Entity<Collar>(c =>
        {
            c.ToTable("Collars", "diff");
            c.Property(x => x.Id).ValueGeneratedNever();
            c.Property(x => x.Color).HasMaxLength(10);
        });
        modelBuilder.Entity<Customer>(c =>
        {
            c.ToTable("Customers", "diff");
            c.Property(x => x.Id).ValueGeneratedNever();
            c.Property(x => x.Name).HasMaxLength(20);
            c.ComplexProperty(x => x.Home, h =>
            {
                h.Property(a => a.City).HasMaxLength(20);
                h.Property(a => a.Street).HasMaxLength(20);
                h.ComplexProperty(a => a.Country, n =>
                {
                    n.Property(x => x.Code).HasMaxLength(2);
                    n.Property(x => x.Name).HasMaxLength(20);
                });
            });
            c.ComplexProperty(x => x.Balance, b =>
            {
                b.Property(m => m.Amount).HasPrecision(10, 2);
                b.Property(m => m.Currency).HasMaxLength(3);
            });
            c.OwnsOne(x => x.Work, w => w.Property(l => l.City).HasMaxLength(20));
            c.OwnsMany(x => x.Phones, p =>
            {
                p.ToTable("Phones", "diff");
                p.Property(x => x.Number).HasMaxLength(10);
                p.Property(x => x.Kind).HasMaxLength(10);
            });
            c.OwnsOne(x => x.Prefs, p =>
            {
                p.ToJson();
                p.OwnsMany(x => x.Alerts, a => a.Property(x => x.On).HasJsonPropertyName("enabled"));
            });
            c.OwnsMany(x => x.Visits, v =>
            {
                v.ToJson();
                v.Property(x => x.At).HasJsonPropertyName("at");
                v.OwnsOne(x => x.Device, d =>
                {
                    d.HasJsonPropertyName("dev");
                    d.Property(x => x.Os).HasJsonPropertyName("os");
                });
            });
#if NET10_0_OR_GREATER
            c.ComplexProperty(x => x.Geo, g => g.ToJson());
            c.ComplexCollection(x => x.Notes, n => n.ToJson());
#endif
        });
        modelBuilder.Entity<Shipment>(s =>
        {
            s.ToTable("Shipments", "diff");
            s.Property(x => x.Id).ValueGeneratedNever();

            // Every query of shipments loads their customer, unless it calls IgnoreAutoIncludes.
            s.Navigation(x => x.Customer).AutoInclude();
            s.ComplexProperty(x => x.ShipTo, h =>
            {
                h.Property(a => a.City).HasMaxLength(20);
                h.Property(a => a.Street).HasMaxLength(20);
                h.ComplexProperty(a => a.Country, n =>
                {
                    n.Property(x => x.Code).HasMaxLength(2);
                    n.Property(x => x.Name).HasMaxLength(20);
                });
            });
        });
        modelBuilder.Entity<Puppy>();
        modelBuilder.Entity<Vehicle>(v =>
        {
            v.ToTable("Vehicles", "diff");
            v.Property(x => x.Id).ValueGeneratedNever();
            v.Property(x => x.Name).HasMaxLength(20);
        });
        modelBuilder.Entity<Car>(c =>
        {
            c.ComplexProperty(x => x.Engine, e => e.Property(x => x.Fuel).HasMaxLength(10));
            c.HasMany(x => x.Drivers).WithMany(d => d.Cars).UsingEntity(j => j.ToTable("CarDrivers", "diff"));
        });
        modelBuilder.Entity<Bike>();
        modelBuilder.Entity<Driver>(d =>
        {
            d.ToTable("Drivers", "diff");
            d.Property(x => x.Id).ValueGeneratedNever();
            d.Property(x => x.Name).HasMaxLength(20);
        });
        modelBuilder.Entity<Store>(s =>
        {
            s.ToTable("Stores", "diff");
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property(x => x.Name).HasMaxLength(20);
            s.OwnsOne(x => x.Office, o =>
            {
                o.ToTable("StoreOffices", "diff");
                o.Property(x => x.City).HasMaxLength(20);
            });
            s.OwnsOne(x => x.Dock, d => d.Property(x => x.City).HasMaxLength(20));
        });
        modelBuilder.Entity<Asset>(a =>
        {
            a.UseTptMappingStrategy();
            a.ToTable("Assets", "diff");
            a.Property(x => x.Id).ValueGeneratedNever();
            a.Property(x => x.Name).HasMaxLength(20);
            a.ComplexProperty(x => x.Spot, s => s.Property(x => x.City).HasMaxLength(20));
        });
        modelBuilder.Entity<Machine>(m =>
        {
            m.ToTable("Machines", "diff");
            m.OwnsOne(x => x.Warranty, w => w.Property(x => x.Vendor).HasMaxLength(20));
        });
        modelBuilder.Entity<Tool>(t =>
        {
            t.ToTable("Tools", "diff");
            t.ComplexProperty(x => x.Size);
        });
        modelBuilder.Entity<Pass>(p =>
        {
            p.UseTpcMappingStrategy();
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.Price).HasPrecision(10, 2);
            p.ComplexProperty(x => x.Seat);
        });
        modelBuilder.Entity<RailPass>(r =>
        {
            r.ToTable("RailPasses", "diff");
            r.Property(x => x.Coach).HasMaxLength(5);
            r.ComplexProperty(x => x.Route, route =>
            {
                route.Property(x => x.From).HasMaxLength(20);
                route.Property(x => x.To).HasMaxLength(20);
            });
        });
        modelBuilder.Entity<BusPass>(b => b.ToTable("BusPasses", "diff"));
        modelBuilder.Entity<Club>(c =>
        {
            c.ToTable("Clubs", "diff");
            c.Property(x => x.Id).ValueGeneratedNever();
            c.Property(x => x.Name).HasMaxLength(20);
            c.HasQueryFilter(x => x.Members.Any(m => m.IsActive));
            c.Navigation(x => x.Members).AutoInclude();
        });
        modelBuilder.Entity<Member>(m =>
        {
            m.ToTable("Members", "diff");
            m.Property(x => x.Id).ValueGeneratedNever();
            m.Property(x => x.Name).HasMaxLength(20);
        });
    }

    // A converter configured in a helper method on the non-generic builder its call passes.
    private static void ConfigureSteps(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder builder)
        => builder.Property("Steps")
            .HasConversion(new ValueConverter<List<int>, string>(
                v => string.Join(';', v),
                v => v.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToList()),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<int>>(
                    (a, b) => a!.SequenceEqual(b!), v => v.Aggregate(0, (h, n) => HashCode.Combine(h, n)), v => v.ToList()))
            .HasMaxLength(30);
}

/// <summary>
/// Records the commands EF Core itself executes. KetPsi queries never go through EF's command pipeline, so with
/// KetPsi the only commands here are the ones SaveChanges sends.
/// </summary>
/// <summary>Holds media of every type, a table-per-type hierarchy.</summary>
public sealed class Shelf
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Media> Items { get; set; } = [];
}

public sealed class Publisher
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>The abstract root of a table-per-type mapping: a table for each type, with the columns it declares.</summary>
public abstract class Media
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public int Year { get; set; }

    public bool IsArchived { get; set; }

    public int? ShelfId { get; set; }

    public Shelf? Shelf { get; set; }
}

public class Book : Media
{
    public int Pages { get; set; }

    public string? Format { get; set; }

    public int? PublisherId { get; set; }

    public Publisher? Publisher { get; set; }
}

/// <summary>Has a property named like one of its sibling's, in a table of its own.</summary>
public class Film : Media
{
    public int Minutes { get; set; }

    public string? Format { get; set; }
}

public sealed class Series : Film
{
    public int Seasons { get; set; }
}

/// <summary>Is paid by payments of every type, a table-per-concrete-type hierarchy.</summary>
public sealed class Invoice
{
    public int Id { get; set; }

    public string Number { get; set; } = "";

    public List<Payment> Payments { get; set; } = [];
}

/// <summary>The abstract root of a table-per-concrete-type mapping: a table for each concrete type, with every column.</summary>
public abstract class Payment
{
    public int Id { get; set; }

    public decimal Amount { get; set; }

    public bool IsVoid { get; set; }

    public int InvoiceId { get; set; }

    public Invoice? Invoice { get; set; }
}

public sealed class CardPayment : Payment
{
    public string Last4 { get; set; } = "";

    public string? Reference { get; set; }
}

public class BankPayment : Payment
{
    public string Iban { get; set; } = "";

    public string? Reference { get; set; }
}

public sealed class WirePayment : BankPayment
{
    public string Swift { get; set; } = "";
}

/// <summary>A gadget's name and quantity, read from a view.</summary>
public sealed class GadgetName
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int Quantity { get; set; }
}

/// <summary>A gadget above a price, read from SQL.</summary>
public sealed class ExpensiveGadget
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal Price { get; set; }
}

/// <summary>An active gadget, read from a table-valued function.</summary>
public sealed class ActiveGadget
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>An accessory of a gadget, in a category or not.</summary>
public sealed class Accessory
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int GadgetId { get; set; }

    public Gadget Gadget { get; set; } = null!;

    public int? CategoryId { get; set; }

    public GadgetCategory? Category { get; set; }
}

/// <summary>A keyless row of a view.</summary>
public sealed class GadgetStat
{
    public string Name { get; set; } = "";

    public int Quantity { get; set; }
}

/// <summary>A complex type of a derived type in a table-per-hierarchy mapping.</summary>
public sealed class Engine
{
    public int Power { get; set; }

    public string Fuel { get; set; } = "";
}

/// <summary>The root of a table-per-hierarchy mapping whose derived types have complex types and navigations.</summary>
public abstract class Vehicle
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class Car : Vehicle
{
    public Engine Engine { get; set; } = new();

    public List<Driver> Drivers { get; set; } = [];
}

public sealed class Bike : Vehicle
{
    public int Gears { get; set; }
}

/// <summary>An owner of an owned type in a table of its own, and of an owned type its row shares with another owner's.</summary>
public sealed class Store
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public Office? Office { get; set; }

    public Location? Dock { get; set; }
}

/// <summary>An asset of a table-per-type hierarchy: a spot and tags of its own table.</summary>
public class Asset
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public Spot Spot { get; set; } = new();

    public List<string> Tags { get; set; } = [];
}

/// <summary>A machine, with an owned warranty in its own table's row.</summary>
public sealed class Machine : Asset
{
    public int Power { get; set; }

    public Warranty? Warranty { get; set; }
}

/// <summary>A tool, with a complex size in its own table's row.</summary>
public sealed class Tool : Asset
{
    public Dims Size { get; set; } = new();
}

/// <summary>Where an asset is: a complex type.</summary>
public sealed class Spot
{
    public string City { get; set; } = "";

    public int Zone { get; set; }
}

/// <summary>A machine's warranty: an owned type.</summary>
public sealed class Warranty
{
    public int Years { get; set; }

    public string Vendor { get; set; } = "";
}

/// <summary>A tool's size: a complex type.</summary>
public sealed class Dims
{
    public int Width { get; set; }

    public int Height { get; set; }
}

/// <summary>A pass of a table-per-concrete-type hierarchy: a seat and codes in each concrete type's table.</summary>
public abstract class Pass
{
    public int Id { get; set; }

    public decimal Price { get; set; }

    public Seat Seat { get; set; } = new();

    public List<int> Codes { get; set; } = [];
}

/// <summary>A rail pass, with a route of its own.</summary>
public sealed class RailPass : Pass
{
    public string Coach { get; set; } = "";

    public Route Route { get; set; } = new();
}

/// <summary>A bus pass.</summary>
public sealed class BusPass : Pass
{
    public int Line { get; set; }
}

/// <summary>A pass's seat: a complex type.</summary>
public sealed class Seat
{
    public int Row { get; set; }

    public int Number { get; set; }
}

/// <summary>A rail pass's route: a complex type.</summary>
public sealed class Route
{
    public string From { get; set; } = "";

    public string To { get; set; } = "";
}

/// <summary>An entity whose query filter reads a collection: a club shows when one of its members is active.</summary>
public sealed class Club
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Member> Members { get; set; } = [];
}

/// <summary>A member of a club, without a query filter of its own.</summary>
public sealed class Member
{
    public int Id { get; set; }

    public int ClubId { get; set; }

    public Club Club { get; set; } = null!;

    public string Name { get; set; } = "";

    public bool IsActive { get; set; }
}

/// <summary>An owned type in a table of its own (<c>OwnsOne</c> with <c>ToTable</c>).</summary>
public sealed class Office
{
    public string City { get; set; } = "";

    public int Floor { get; set; }

    public string? Phone { get; set; }
}

/// <summary>Drives cars, a many-to-many navigation of a derived type.</summary>
public sealed class Driver
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Car> Cars { get; set; } = [];
}

public sealed class CommandCounter : DbCommandInterceptor
{
    private const string NoCountOff = "SET NOCOUNT OFF;";

    /// <summary>The number of queries EF Core ran, ExecuteDelete and stored procedures included.</summary>
    public int Reads { get; private set; }

    /// <summary>The text of every other command, such as the UPDATE SaveChanges sends, in order.</summary>
    public List<string> Writes { get; } = [];

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Record(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    // ExecuteDelete and ExecuteUpdate run as a query does, outside SaveChanges, and so does FromSql of a stored
    // procedure. EF Core 11 sends them after SET NOCOUNT OFF, so their row count is right on a server that has NOCOUNT on.
    // ExecuteUpdate updates a table's alias, such as UPDATE [g] SET ... FROM; SaveChanges updates the table itself.
    private void Record(DbCommand command)
    {
        var text = command.CommandText.TrimStart();

        // TagWith puts its tags before the query as comments.
        while (text.StartsWith("--", StringComparison.Ordinal) && text.IndexOf('\n', StringComparison.Ordinal) is var end and >= 0)
        {
            text = text[(end + 1)..].TrimStart();
        }

        if (text.StartsWith(NoCountOff, StringComparison.OrdinalIgnoreCase))
        {
            text = text[NoCountOff.Length..].TrimStart();
        }

        if (text.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) || text.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("EXEC", StringComparison.OrdinalIgnoreCase) || IsExecuteUpdate(text))
        {
            Reads++;
        }
        else
        {
            Writes.Add(command.CommandText);
        }
    }

    private static bool IsExecuteUpdate(string text)
    {
        if (!text.StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var target = text["UPDATE ".Length..].TrimStart();
        var end = target.IndexOfAny([' ', '\r', '\n']);
        return end > 0 && !target[..end].Contains('.', StringComparison.Ordinal);
    }
}
