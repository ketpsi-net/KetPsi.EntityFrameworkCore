using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Tests.TestModel;

public sealed class Keeper
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public List<Animal> Animals { get; set; } = [];
}

public sealed class Toy
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>The abstract root of a table-per-hierarchy mapping with the default string discriminator.</summary>
public abstract class Animal
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int? KeeperId { get; set; }

    public Keeper? Keeper { get; set; }
}

public class Cat : Animal
{
    public int Lives { get; set; }

    public string? Color { get; set; }

    public int? ToyId { get; set; }

    public Toy? Toy { get; set; }
}

/// <summary>Has a property named like one of its sibling's, which EF Core maps to a column of its own.</summary>
public class Dog : Animal
{
    public string Breed { get; set; } = "";

    public string? Color { get; set; }
}

public sealed class Puppy : Dog
{
    public int AgeWeeks { get; set; }
}

/// <summary>The concrete root of a hierarchy with an int discriminator whose mapping is not complete.</summary>
public class Vehicle
{
    public int Id { get; set; }

    public string Make { get; set; } = "";
}

public sealed class Car : Vehicle
{
    public int Doors { get; set; }
}

/// <summary>Animals, keepers and toys, as one table per hierarchy; vehicles with an int discriminator.</summary>
public class ZooContext : BindingContext
{
    public DbSet<Animal> Animals => Set<Animal>();

    public DbSet<Cat> Cats => Set<Cat>();

    public DbSet<Dog> Dogs => Set<Dog>();

    public DbSet<Keeper> Keepers => Set<Keeper>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => Configure(modelBuilder);

    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Keeper>().HasMany(k => k.Animals).WithOne(a => a.Keeper).HasForeignKey(a => a.KeeperId);
        modelBuilder.Entity<Animal>();
        modelBuilder.Entity<Cat>();
        modelBuilder.Entity<Dog>();
        modelBuilder.Entity<Puppy>();
        modelBuilder.Entity<Vehicle>().HasDiscriminator<int>("Kind").HasValue<Vehicle>(0).HasValue<Car>(1).IsComplete(false);
    }
}

/// <summary>The animals mapped table-per-type: a table for each type, with the columns it declares.</summary>
public sealed class TptZooContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Keeper>().HasMany(k => k.Animals).WithOne(a => a.Keeper).HasForeignKey(a => a.KeeperId);
        modelBuilder.Entity<Animal>().UseTptMappingStrategy();
        modelBuilder.Entity<Cat>().ToTable("Cats");
        modelBuilder.Entity<Dog>().ToTable("Dogs");
        modelBuilder.Entity<Puppy>().ToTable("Puppies");
    }
}

/// <summary>The animals mapped table-per-concrete-type: a table for each concrete type, with every column it has.</summary>
public sealed class TpcZooContext : BindingContext
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Keeper>().HasMany(k => k.Animals).WithOne(a => a.Keeper).HasForeignKey(a => a.KeeperId);
        modelBuilder.Entity<Animal>().UseTpcMappingStrategy();
        modelBuilder.Entity<Cat>().ToTable("Cats");
        modelBuilder.Entity<Dog>().ToTable("Dogs");
        modelBuilder.Entity<Puppy>().ToTable("Puppies");
    }
}
