using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests.Emit;

/// <summary>Complex types and owned types stored in their owner's row: readers build them, and paths read their columns.</summary>
public sealed class ComplexTypeGenerationTests
{
    private const string Model = TestSources.Usings + """
        namespace Shop;

        public sealed class Country
        {
            public string Code { get; set; } = "";
        }

        public sealed class Address
        {
            public string City { get; set; } = "";
            public Country Country { get; set; } = new();
        }

        public struct Money
        {
            public decimal Amount { get; set; }
            public string Currency { get; set; }
        }

        public sealed class Location
        {
            public int Floor { get; set; }
        }

        public sealed class Phone
        {
            public string Number { get; set; } = "";
        }

        public sealed class Customer
        {
            public int Id { get; set; }
            public List<Phone> Phones { get; set; } = [];
            public List<string> Labels { get; set; } = [];
            public int[] Scores { get; set; } = [];
            public Address Home { get; set; } = new();
            public Money Balance { get; set; }
            public Location? Work { get; set; }
        }

        public sealed class Shipment
        {
            public int Id { get; set; }
            public int CustomerId { get; set; }
            public Customer Customer { get; set; } = null!;
        }

        public sealed class ShopDb : DbContext
        {
            public DbSet<Customer> Customers => Set<Customer>();
            public DbSet<Shipment> Shipments => Set<Shipment>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Customer>(c =>
                {
                    c.ComplexProperty(x => x.Home, h => h.ComplexProperty(a => a.Country));
                    c.ComplexProperty(x => x.Balance);
                    c.OwnsOne(x => x.Work);
                    c.OwnsMany(x => x.Phones);
                });
        }

        """;

    [Fact]
    public void Reader_BuildsNestedObjects_FromColumnsNamedWithTheirPath()
    {
        var run = Run("db.Customers.ToList()");

        var readers = run.Generated(ReaderEmitter.HintName);
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        foreach (var name in new[] { "\"Home.<present>\"", "\"Home.City\"", "\"Home.Country.<present>\"", "\"Home.Country.Code\"", "\"Balance.Amount\"", "\"Work.Floor\"" })
        {
            Assert.Contains(name, readers, StringComparison.Ordinal);
        }

        Assert.Contains("__kp_Home.Country = __kp_Home_Country;", readers, StringComparison.Ordinal);
        Assert.Contains("entity.Balance = __kp_Balance;", readers, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedCollection_GetsAReaderAndItsOwnerAnAccessor()
    {
        var run = Run("db.Customers.ToList()");

        var readers = run.Generated(ReaderEmitter.HintName);
        Assert.Empty(run.Diagnostics);
        Assert.Contains("file sealed class Shop_Phone_Reader", readers, StringComparison.Ordinal);
        Assert.Contains("Shop_Customer_Phones_Navigation", readers, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonObjectsAndCollections_GetParsers_ThatTheReaderCalls()
    {
        var run = Run("db.Customers.ToList()");

        var readers = run.Generated(ReaderEmitter.HintName);
        Assert.Empty(run.OutputProblems());
        Assert.Contains("file static class KetPsiJson", readers, StringComparison.Ordinal);
        Assert.Contains("\"Work.<json>\"", readers, StringComparison.Ordinal);
        Assert.Contains("\"Phones.<json>\"", readers, StringComparison.Ordinal);
        Assert.Contains("entity.Work = KetPsiJson.Read_Shop_Location(reader.GetString(", readers, StringComparison.Ordinal);
        Assert.Contains("var __kp_items = KetPsiJson.ReadList_Shop_Phone(", readers, StringComparison.Ordinal);
        Assert.Contains("case \"Floor\":", readers, StringComparison.Ordinal);
        Assert.Contains("entity.Labels = reader.IsDBNull(ordinals[", readers, StringComparison.Ordinal);
        Assert.Contains("KetPsiJson.Values_int(reader.GetString(", readers, StringComparison.Ordinal);
        Assert.Contains("value.Floor = reader.GetInt32();", readers, StringComparison.Ordinal);
    }

    [Fact]
    public void Reader_LeavesAReferenceToAnotherEntity_ToItsNavigation()
    {
        var run = Run("db.Shipments.Include(s => s.Customer).ToList()");

        Assert.Empty(run.Diagnostics);
        Assert.DoesNotContain("\"Customer.<present>\"", run.Generated(ReaderEmitter.HintName), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("db.Customers.Where(c => c.Home.Country.Code == \"FR\")", "ComparisonTemplate(\"Home.Country.Code\"")]
    [InlineData("db.Customers.Where(c => c.Balance.Amount > 1m)", "ComparisonTemplate(\"Balance.Amount\"")]
    [InlineData("db.Customers.Where(c => c.Work == null)", "NullCheckTemplate(\"Work\", isNull: true)")]
    [InlineData("db.Customers.OrderBy(c => c.Home.City)", "\"Home.City\"")]
    [InlineData("db.Customers.AsNoTracking().Select(c => new { c.Id, c.Balance.Currency })", "\"Balance.Currency\"")]
    [InlineData("db.Shipments.Where(s => s.Customer.Home.City == \"Paris\")", "ComparisonTemplate(\"Customer.Home.City\"")]
    [InlineData("db.Customers.Where(c => c.Labels.Contains(\"vip\"))", "CollectionTemplate(\"Labels\", new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.ValueComparisonTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.PropertyValueTemplate(\"<value>\")")]
    [InlineData("db.Customers.Where(c => c.Scores.Any(s => s > 5))", "\"<value>\"")]
    [InlineData("db.Customers.Where(c => c.Scores.Length > 1)", "CountValueTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.CollectionTemplate(\"Scores\")")]
    [InlineData("db.Customers.OrderBy(c => c.Labels.Count)", "CountValueTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.CollectionTemplate(\"Labels\")")]
    [InlineData("db.Customers.Where(c => c.Labels.Count > 1)", "CountValueTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.CollectionTemplate(\"Labels\")")]
    public void MemberPaths_ReadTheNestedColumns(string query, string expected)
    {
        var run = Run(query.Contains(".Select(", StringComparison.Ordinal) ? query + ".ToList()" : query + ".AsNoTracking().ToList()");

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        Assert.Contains(expected, run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("db.Customers.Select(c => new { c.Id, Sum = c.Scores.Sum() })", "AggregateFunction.Sum")]
    [InlineData("db.Customers.Select(c => new { c.Id, Average = c.Scores.Average() })", "AggregateFunction.Average")]
    [InlineData("db.Customers.Select(c => new { c.Id, High = c.Scores.Where(s => s > 3).Sum() })", "AggregateFunction.Sum")]
    [InlineData("db.Customers.Select(c => new { c.Id, Last = c.Labels.Max() })", "AggregateFunction.Max")]
    public void PrimitiveCollectionAggregate_IsComputedByTheDatabase(string query, string function)
    {
        var run = Run(query + ".ToList()");

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        var interceptors = run.Generated(InterceptorEmitter.HintName);
        Assert.Contains("CollectionAggregateTemplate(new global::KetPsi.EntityFrameworkCore.Infrastructure.Templates.CollectionTemplate(\"", interceptors, StringComparison.Ordinal);
        Assert.Contains(function, interceptors, StringComparison.Ordinal);
        Assert.Contains("PropertyValueTemplate(\"<value>\")", interceptors, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("db.Customers.GroupBy(c => c.Labels.Count).Select(g => new { g.Key, Count = g.Count() }).ToList()")]
    [InlineData("db.Customers.GroupBy(c => new { c.Id, Phones = c.Phones.Count() }).Select(g => g.Key).ToList()")]
    public void GroupByKeyOfACollection_IsKP2010_AsSqlServerCantGroupBySubqueries(string query)
    {
        var diagnostic = Assert.Single(Run(query).Diagnostics);

        Assert.Equal("KP2010", diagnostic.Id);
        Assert.Contains("can't read a collection", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void ExecuteUpdate_SetsANestedColumn()
    {
        var run = GeneratorHost.Run(Model + """
            public static class Queries
            {
                public static int Run(ShopDb db) => db.Customers.ExecuteUpdate(s => s.SetProperty(c => c.Home.City, "Lyon"));
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Contains("new global::KetPsi.EntityFrameworkCore.Infrastructure.UpdateSetter(\"Home.City\"", run.Generated(InterceptorEmitter.HintName), StringComparison.Ordinal);
    }

    private static GeneratorRun Run(string query)
        => GeneratorHost.Run(Model + $$"""
            public static class Queries
            {
                public static object Run(ShopDb db) => {{query}};
            }
            """);
}
