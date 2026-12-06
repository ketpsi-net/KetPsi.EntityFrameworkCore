using System.Reflection;
using System.Runtime.CompilerServices;
using KetPsi.EntityFrameworkCore.Generator.Discovery;
using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Model;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;
using KetPsi.EntityFrameworkCore.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests.Emit;

/// <summary>Readers and navigation accessors for the types of a table-per-hierarchy mapping.</summary>
public sealed class HierarchyGenerationTests
{
    private const string Model = TestSources.Usings + """
        namespace Zoo;

        public sealed class Keeper
        {
            public int Id { get; set; }
            public List<Animal> Animals { get; set; } = [];
        }

        public abstract class Animal
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
            public int? KeeperId { get; set; }
            public Keeper? Keeper { get; set; }
        }

        public sealed class Toy
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
        }

        public sealed class Collar
        {
            public int Id { get; set; }
            public int DogId { get; set; }
            public string Color { get; set; } = "";
        }

        public class Cat : Animal
        {
            public int Lives { get; set; }
            public int? ToyId { get; set; }
            public Toy? Toy { get; set; }
        }

        public class Dog : Animal
        {
            public string Breed { get; set; } = "";
            public List<Collar> Collars { get; set; } = [];
        }

        // In the model only through its discriminator value.
        public sealed class Puppy : Dog
        {
            public int AgeWeeks { get; set; }
        }

        public sealed class ZooDb : DbContext
        {
            public DbSet<Keeper> Keepers => Set<Keeper>();
            public DbSet<Animal> Animals => Set<Animal>();
            public DbSet<Cat> Cats => Set<Cat>();
            public DbSet<Dog> Dogs => Set<Dog>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Animal>().HasDiscriminator<string>("Kind").HasValue<Cat>("cat").HasValue<Dog>("dog").HasValue<Puppy>("puppy");
        }

        """;

    private static readonly Lazy<(GeneratorRun Run, Assembly Assembly)> Compiled = new(static () =>
    {
        var run = GeneratorHost.Run(GeneratorHost.Compile("Hierarchy", Model + """
            public static class Queries
            {
                public static object Animals(ZooDb db) => db.Animals.AsNoTracking().ToList();

                public static object Keepers(ZooDb db) => db.Keepers.Include(k => k.Animals).ToList();
            }
            """));
        var assembly = run.Load();
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return (run, assembly);
    });

    [Fact]
    public void AbstractRoot_IsNotAnError_AndOutputCompiles()
    {
        Assert.Empty(Compiled.Value.Run.Diagnostics);
        Assert.Empty(Compiled.Value.Run.OutputProblems());
    }

    [Fact]
    public void RootQuery_ReadsEveryConcreteType_EvenOneOnlyItsDiscriminatorNames()
    {
        var generated = Compiled.Value.Run.Generated(ReaderEmitter.HintName);

        Assert.Contains("file sealed class Zoo_Cat_Reader", generated, StringComparison.Ordinal);
        Assert.Contains("file sealed class Zoo_Dog_Reader", generated, StringComparison.Ordinal);
        Assert.Contains("file sealed class Zoo_Puppy_Reader", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Zoo_Animal_Reader", generated, StringComparison.Ordinal);

        // A query of the abstract root can still be made from its type, as a query batch makes one of its DbSet.
        Assert.Contains("EntityReaders.RegisterQuery<global::Zoo.Animal>();", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void DerivedQuery_ReadsItsOwnAndItsDerivedTypes()
    {
        var generated = GeneratorHost.Run(Model + """
            public static class Queries
            {
                public static object Dogs(ZooDb db) => db.Dogs.AsNoTracking().ToList();
            }
            """).Generated(ReaderEmitter.HintName);

        Assert.Contains("Zoo_Dog_Reader", generated, StringComparison.Ordinal);
        Assert.Contains("Zoo_Puppy_Reader", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Zoo_Cat_Reader", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Zoo.Cat")]
    [InlineData("Zoo.Dog")]
    [InlineData("Zoo.Puppy")]
    public void IncludedHierarchy_SetsTheInheritedNavigationOnEachConcreteType(string typeName)
    {
        var type = Compiled.Value.Assembly.GetType(typeName)!;
        var keeper = Activator.CreateInstance(Compiled.Value.Assembly.GetType("Zoo.Keeper")!)!;
        var animal = Activator.CreateInstance(type)!;

        EntityNavigations.Get(type, "Keeper").SetReference(animal, keeper);

        Assert.Same(keeper, type.GetProperty("Keeper")!.GetValue(animal));
    }

    [Theory]
    [InlineData("db.Animals.Where(a => a is Cat)", "TypeTestTemplate(\"\", typeof(global::Zoo.Cat), false)")]
    [InlineData("db.Animals.Where(a => !(a is Dog))", "NotTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.TypeTestTemplate(\"\", typeof(global::Zoo.Dog), false))")]
    [InlineData("db.Animals.Where(a => a is Cat || a is Puppy)", "OrTemplate(")]
    [InlineData("db.Animals.Where(a => a.GetType() == typeof(Dog))", "TypeTestTemplate(\"\", typeof(global::Zoo.Dog), true)")]
    [InlineData("db.Animals.Where(a => typeof(Dog) != a.GetType())", "NotTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.TypeTestTemplate(\"\", typeof(global::Zoo.Dog), true))")]
    [InlineData("db.Animals.Where(a => ((Cat)a).Lives > 3)", "ComparisonTemplate(\"Cat:Lives\"")]
    [InlineData("db.Animals.Where(a => (a as Dog)!.Breed == \"Pug\")", "ComparisonTemplate(\"Dog:Breed\"")]
    [InlineData("db.Animals.OrderBy(a => ((Puppy)a).AgeWeeks)", "Puppy:AgeWeeks")]
    [InlineData("db.Keepers.Where(k => k.Animals.OfType<Cat>().Any(c => c.Lives > 1))", "TypeTestTemplate(\"\", typeof(global::Zoo.Cat), false)")]
    [InlineData("db.Keepers.Where(k => k.Animals.Any(a => a is Dog))", "TypeTestTemplate(\"\", typeof(global::Zoo.Dog), false)")]
    [InlineData("db.Animals.Where(a => EF.Property<string>(a, \"Kind\") == \"cat\")", "PropertyValueTemplate(\"Kind\")")]
    [InlineData("db.Animals.OrderBy(a => EF.Property<string>(a, \"Kind\"))", "Kind")]
    public void TypeTests_AreTranslated(string query, string expected)
    {
        var run = GeneratorHost.Run(Model + $$"""
            public static class Queries
            {
                public static object Run(ZooDb db) => {{query}}.AsNoTracking().ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    [Fact]
    public void OfType_IsIntercepted_AndTheResultTypeIsRead()
    {
        var run = GeneratorHost.Run(Model + """
            public static class Queries
            {
                public static object Run(ZooDb db) => db.Animals.OfType<Puppy>().Where(p => p.AgeWeeks < 10).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains("OfType<global::Zoo.Animal, global::Zoo.Puppy>(query)", run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
        Assert.Contains("Zoo_Puppy_Reader", run.Generated(ReaderEmitter.HintName), StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectedAs_IsNullForOtherTypes_AndACastReadsTheCastTypesColumn()
    {
        var run = GeneratorHost.Run(Model + """
            public static class Queries
            {
                public static object Cats(ZooDb db) => db.Animals.Select(a => a as Cat).ToList();

                public static object Lives(ZooDb db) => db.Animals.Select(a => ((Cat)a).Lives).ToList();
            }
            """);

        var generated = run.Generated(InterceptorEmitter.HintName);
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains("as global::Zoo.Cat)", generated, StringComparison.Ordinal);
        Assert.Contains("PropertyValueTemplate(\"Cat:Lives\")", generated, StringComparison.Ordinal);
    }

    // A derived type's navigation is named with the type that declares it; an inherited one keeps its own name.
    [Theory]
    [InlineData("db.Animals.Where(a => ((Cat)a).Keeper!.Id == 1)", "ComparisonTemplate(\"Keeper.Id\"")]
    [InlineData("db.Animals.Where(a => ((Cat)a).Toy!.Name == \"ball\")", "ComparisonTemplate(\"Cat:Toy.Name\"")]
    [InlineData("db.Animals.Where(a => (a as Cat)!.Toy == null)", "NullCheckTemplate(\"Cat:Toy\", isNull: true)")]
    [InlineData("db.Animals.Where(a => ((Puppy)a).Collars.Any(c => c.Color == \"red\"))", "CollectionTemplate(\"Dog:Collars\"")]
    [InlineData("db.Animals.OrderBy(a => ((Cat)a).Toy!.Name)", "\"Cat:Toy.Name\"")]
    [InlineData("db.Animals.Include(a => (a as Cat)!.Toy)", ", \"Cat:Toy\")")]
    [InlineData("db.Animals.Include(a => ((Cat)a).Keeper)", ", \"Keeper\")")]
    [InlineData("db.Animals.Include(a => ((Dog)a).Collars.Where(c => c.Color != \"red\"))", "\"Dog:Collars\", filter)")]
    [InlineData("db.Keepers.Include(k => k.Animals).ThenInclude(a => (a as Dog)!.Collars)", ", \"Dog:Collars\")")]
    public void NavigationThroughACast_IsNamedWithItsDeclaringType(string query, string expected)
    {
        var run = GeneratorHost.Run(Model + $$"""
            public static class Queries
            {
                public static object Run(ZooDb db) => {{query}}.AsNoTracking().ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    // A projection reads the derived type's navigation in SQL, not through the cast in C#, which would throw for the
    // rows of other types.
    [Theory]
    [InlineData("db.Animals.Select(a => (a as Cat)!.Toy)", "\"Cat:Toy\"")]
    [InlineData("db.Animals.Select(a => new { a.Id, Colors = ((Dog)a).Collars.Select(c => c.Color).ToList() })", "\"Dog:Collars\"")]
    [InlineData("db.Animals.SelectMany(a => ((Dog)a).Collars, (a, c) => new { a.Name, c.Color })", "\"Dog:Collars\"")]
    public void ProjectionThroughACast_ReadsTheDerivedNavigation(string query, string expected)
    {
        var run = GeneratorHost.Run(Model + $$"""
            public static class Queries
            {
                public static object Run(ZooDb db) => {{query}}.ToList();
            }
            """);

        var generated = run.Generated(InterceptorEmitter.HintName);
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, generated, StringComparison.Ordinal);
        Assert.DoesNotContain("(global::Zoo.Dog)", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("as global::Zoo.Cat", generated, StringComparison.Ordinal);
    }

    // A static method of the same class is named with its class once, and the type of a cast stays a type.
    [Fact]
    public void StaticHelperWithACast_IsCalledInCSharp()
    {
        var run = GeneratorHost.Run(Model + """
            public static class Queries
            {
                public static string Describe(Animal animal) => animal.Name;

                public static object Run(ZooDb db) => db.Dogs.Select(d => new { Text = Describe((Animal)d) }).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains("((global::Zoo.Animal)", run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    [Fact]
    public void IncludeThroughACastOfAnUnrelatedType_IsADiagnostic()
    {
        var run = GeneratorHost.Run(Model + """
            public static class Queries
            {
                public static object Run(ZooDb db) => db.Keepers.Include(k => ((object)k as Cat)!.Toy).ToList();
            }
            """);

        Assert.Equal("KP1002", Assert.Single(run.Diagnostics).Id);
    }

    [Fact]
    public void Derived_ListsTheEntityBasesOfEachDerivedEntity_NestedOnesIncluded()
    {
        var compilation = GeneratorHost.Compile(TestSources.Usings + """
            namespace App;

            public static class Outer
            {
                public class Base { public int Id { get; set; } }
                public class Middle : Base { }
                public sealed class Leaf : Middle { public int Size { get; set; } }
            }
            """);

        var model = EntityDiscovery.Model(
            compilation,
            new[] { "global::App.Outer.Base", "global::App.Outer.Leaf" }.ToEquatableArray(),
            TestContext.Current.CancellationToken);

        // Middle derives from an entity without being named: it is inferred, as a model elsewhere may map it.
        Assert.Equal(["global::App.Outer.Base", "global::App.Outer.Leaf", "global::App.Outer.Middle"], model.Names);
        Assert.Equal(
            [("global::App.Outer.Leaf", false), ("global::App.Outer.Middle", true)],
            model.Derived.Select(d => (d.Shape.TypeName, d.Inferred)));
        var leaf = model.Derived[0];
        Assert.Equal(["global::App.Outer.Middle", "global::App.Outer.Base"], leaf.BaseTypeNames);
        Assert.Equal(["Size", "Id"], leaf.Shape.Properties.Select(p => p.Name));
    }
}
