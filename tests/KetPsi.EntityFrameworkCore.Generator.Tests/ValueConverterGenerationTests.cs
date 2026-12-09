using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests;

/// <summary>
/// Properties with value converters: the generator reads them as their CLR type, and the runtime converts the column's
/// value. A struct only a converter can store, such as a strongly typed key, is read with <c>GetFieldValue&lt;T&gt;</c>.
/// </summary>
public sealed class ValueConverterGenerationTests
{
    private const string Model = """
        namespace App;

        public readonly record struct TicketId(int Value);

        public enum State { Open, Closed }

        public sealed class Ticket
        {
            public TicketId Id { get; set; }
            public TicketId? ParentId { get; set; }
            public State State { get; set; }
            public bool IsUrgent { get; set; }
            public string Title { get; set; } = "";
            public List<Note> Notes { get; } = [];
        }

        public sealed class Note
        {
            public int Id { get; set; }
            public TicketId TicketId { get; set; }
            public Ticket Ticket { get; set; } = null!;
        }

        public sealed record TicketRow(TicketId Id, string Title);

        public sealed class Db : DbContext
        {
            public DbSet<Ticket> Tickets => Set<Ticket>();
            public DbSet<Note> Notes => Set<Note>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Ticket>().Property(t => t.Id).HasConversion(id => id.Value, v => new TicketId(v));
                modelBuilder.Entity<Ticket>().Property(t => t.State).HasConversion<string>();
                modelBuilder.Entity<Ticket>().Property(t => t.IsUrgent).HasConversion(v => v ? "Y" : "N", v => v == "Y");
            }

            protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
                => configurationBuilder.Properties<TicketId>().HaveConversion<TicketIdConverter>();
        }

        public sealed class TicketIdConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<TicketId, int>(id => id.Value, v => new TicketId(v));

        """;

    [Fact]
    public void ConvertedProperties_AreReadAndQueried_WithoutDiagnostics()
    {
        var run = GeneratorHost.Run(TestSources.Usings + Model + """
            public static class Queries
            {
                public static List<Ticket> ById(Db db, TicketId id) => db.Tickets.Where(t => t.Id == id && t.State == State.Open && t.IsUrgent).ToList();
                public static List<Ticket> ByIds(Db db, List<TicketId> ids) => db.Tickets.Where(t => ids.Contains(t.Id) && t.ParentId != null).OrderBy(t => t.Id).ToList();
                public static List<TicketId> Ids(Db db) => db.Tickets.Select(t => t.Id).ToList();
                public static object Groups(Db db) => db.Tickets.GroupBy(t => t.ParentId).Select(g => new { g.Key, Count = g.Count() }).ToList();
                public static object Joined(Db db) => db.Notes.Join(db.Tickets, n => n.TicketId, t => t.Id, (n, t) => new { n.Id, t.Title }).ToList();
                public static Ticket? Find(Db db) => db.Tickets.Find(new TicketId(1));
                public static List<Ticket> WithNotes(Db db) => db.Tickets.Include(t => t.Notes).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        var readers = run.Generated(ReaderEmitter.HintName);
        Assert.Contains("reader.GetFieldValue<global::App.TicketId>(", readers, StringComparison.Ordinal);
        Assert.Contains("ParentId = reader.IsDBNull(ordinals[", readers, StringComparison.Ordinal);
    }

    [Fact]
    public void MemberOfAConvertedValue_IsNotSupported_AsInEfCore()
    {
        var run = GeneratorHost.Run(TestSources.Usings + Model + """
            public static class Queries { public static List<Ticket> Run(Db db) => db.Tickets.Where(t => t.Id.Value == 1).ToList(); }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP2003", diagnostic.Id);
        Assert.Equal("t.Id.Value", run.TextAt(diagnostic));
    }

    [Theory]
    [InlineData("db.Database.SqlQuery<TicketId>($\"SELECT Id AS Value FROM Tickets\").ToList()", "SqlQuery")]
    [InlineData("db.Database.SqlQuery<TicketRow>($\"SELECT Id, Title FROM Tickets\").ToList()", "SqlQuery")]
    public void SqlQueryOfAConvertedStruct_ReportsKP1004(string query, string text)
    {
        var run = GeneratorHost.Run(TestSources.Usings + Model + $$"""
            public static class Queries { public static object Run(Db db) => {{query}}; }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP1004", diagnostic.Id);
        Assert.Equal(text, run.TextAt(diagnostic));
        Assert.Contains("value converter", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "foreach (var type in modelBuilder.Model.GetEntityTypes().ToList()) { modelBuilder.Entity(type.ClrType).Property(\"Code\").HasConversion<string>(); }",
        "configure the property with Property(x => x.Name), Property(\"Name\") of a generic EntityTypeBuilder<TEntity> or of Entity(typeof(T)), or Properties<T>(), so its type is known at build time")]
    public void ConverterKetPsiCannotRead_ReportsKP3002(string configuration, string reason)
    {
        var run = GeneratorHost.Run(TestSources.Usings + HolderModel(configuration));

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("KP3002", diagnostic.Id);
        Assert.Equal("HasConversion", run.TextAt(diagnostic));
        Assert.Equal($"'HasConversion' configures a value converter KetPsi.EntityFrameworkCore cannot read yet: {reason}", diagnostic.GetMessage());
    }

    // The entity of Entity(typeof(T)) and Entity("Namespace.T") is known, and so is a collection type converted for every
    // property of it: each is a column, read through the converter.
    [Theory]
    [InlineData("modelBuilder.Entity(typeof(Holder)).Property(\"Address\").HasConversion(new ValueConverter<Address, string>(a => a.Text, t => new Address(t)));", "Address")]
    [InlineData("modelBuilder.Entity(\"App.Holder\").Property(\"Tags\").HasConversion(new ValueConverter<List<string>, string>(v => string.Join(',', v), v => v.Split(',', StringSplitOptions.None).ToList()));", "Tags")]
    [InlineData("var holder = modelBuilder.Entity(typeof(Holder)); holder.Property(\"Address\").HasConversion(new ValueConverter<Address, string>(a => a.Text, t => new Address(t)));", "Address")]
    [InlineData("modelBuilder.Entity(typeof(Holder), b => b.Property(\"Tags\").HasConversion(new ValueConverter<List<string>, string>(v => string.Join(',', v), v => v.Split(',', StringSplitOptions.None).ToList())));", "Tags")]
    [InlineData("static void Tags(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder b) => b.Property(\"Tags\").HasConversion(new ValueConverter<List<string>, string>(v => string.Join(',', v), v => v.Split(',', StringSplitOptions.None).ToList())); Tags(modelBuilder.Entity(typeof(Holder)));", "Tags")]
    [InlineData("modelBuilder.Entity(typeof(Holder)).Property(typeof(List<string>), \"Tags\").HasConversion(new ValueConverter<List<string>, string>(v => string.Join(',', v), v => v.Split(',', StringSplitOptions.None).ToList()));", "Tags")]
    public void ConverterOnAnUntypedBuilder_IsAColumn(string configuration, string property)
    {
        var run = GeneratorHost.Run(TestSources.Usings + ConversionUsing + HolderModel(configuration) + $$"""

            public static class Queries
            {
                public static object Run(HolderDb db) => db.Set<Holder>().Select(h => new { h.Id, h.{{property}} }).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.DoesNotContain(run.OutputProblems(), static d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }

    // A builder passed into a helper method configures the entities of the builders its calls pass.
    [Fact]
    public void ConverterInAHelperMethod_IsAColumnOfEachEntityItsCallsPass()
    {
        var run = GeneratorHost.Run(TestSources.Usings + ConversionUsing + HolderModel(
            "modelBuilder.Entity(typeof(Holder)).Tagged(); modelBuilder.Entity<Holder2>().Tagged();") + """

            public sealed class Holder2
            {
                public int Id { get; set; }
                public List<string> Tags { get; set; } = [];
            }

            public static class Configuration
            {
                public static void Tagged(this Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder builder)
                    => builder.Property("Tags").HasConversion(new ValueConverter<List<string>, string>(v => string.Join(',', v), v => v.Split(',', StringSplitOptions.None).ToList()));
            }

            public static class Queries
            {
                public static object Run(HolderDb db) => db.Set<Holder>().Select(h => new { h.Id, h.Tags }).ToList();

                public static object Run2(HolderDb db) => db.Set<Holder2>().Select(h => new { h.Id, h.Tags }).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.DoesNotContain(run.OutputProblems(), static d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        var converted = run.Generated("KetPsi.ConvertedTypes.g.cs");
        Assert.Contains("typeof(global::App.Holder), Property = \"Tags\"", converted, StringComparison.Ordinal);
        Assert.Contains("typeof(global::App.Holder2), Property = \"Tags\"", converted, StringComparison.Ordinal);
    }

    [Fact]
    public void CollectionTypeConvertedEverywhere_IsAColumn()
    {
        var run = GeneratorHost.Run(TestSources.Usings + ConversionUsing + HolderModel("") .Replace(
            "protected override void OnModelCreating(ModelBuilder modelBuilder)",
            "protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => configurationBuilder.Properties<List<string>>().HaveConversion<TagsConverter>(); protected override void OnModelCreating(ModelBuilder modelBuilder)",
            StringComparison.Ordinal) + """

            public sealed class TagsConverter() : ValueConverter<List<string>, string>(v => string.Join(',', v), v => v.Split(',', StringSplitOptions.None).ToList());

            public static class Queries
            {
                public static object Run(HolderDb db) => db.Set<Holder>().Select(h => new { h.Id, h.Tags }).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.DoesNotContain(run.OutputProblems(), static d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.Contains("typeof(global::System.Collections.Generic.List<string>)", run.Generated("KetPsi.ConvertedTypes.g.cs"), StringComparison.Ordinal);
    }

    private const string ConversionUsing = "using Microsoft.EntityFrameworkCore.Storage.ValueConversion; ";

    private static string HolderModel(string configuration) => $$"""
            namespace App;

            public sealed class Address(string text) { public string Text { get; } = text; }

            public sealed class Holder
            {
                public int Id { get; set; }
                public int Code { get; set; }
                public Address Address { get; set; } = null!;
                public List<string> Tags { get; set; } = [];
            }

            public sealed class HolderDb : DbContext
            {
                protected override void OnModelCreating(ModelBuilder modelBuilder)
                {
                    {{configuration}}
                }
            }
            """;

    private const string ConvertedClassModel = """
        namespace App;

        public sealed record Email(string Address);

        public sealed class Holder
        {
            public int Id { get; set; }
            public Email? Contact { get; set; }
            public Uri? Site { get; set; }
        }

        public sealed class HolderDb : DbContext
        {
            public DbSet<Holder> Holders => Set<Holder>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Holder>().Property(h => h.Contact).HasConversion(e => e!.Address, v => new Email(v));
        }
        """;

    [Fact]
    public void ConvertedClass_IsReadAsAColumn()
    {
        var run = GeneratorHost.Run(TestSources.Usings + ConvertedClassModel + """

            public static class Queries
            {
                public static object Run(HolderDb db, Email contact)
                    => db.Holders.Where(h => h.Contact == contact && h.Site != null).OrderBy(h => h.Site).Select(h => new { h.Contact, h.Site }).ToList();

                public static List<Holder> All(HolderDb db) => db.Holders.ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        var readers = run.Generated("KetPsi.EntityReaders.g.cs");
        Assert.Contains("GetFieldValue<global::App.Email>", readers, StringComparison.Ordinal);
        Assert.Contains("GetFieldValue<global::System.Uri>", readers, StringComparison.Ordinal);
        Assert.Contains(
            "[assembly: global::KetPsi.EntityFrameworkCore.Infrastructure.KetPsiConvertedTypeAttribute(typeof(global::App.Email))]",
            run.Generated("KetPsi.ConvertedTypes.g.cs"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertedClassOfAReferencedModel_IsReadAsAColumn()
    {
        var modelRun = GeneratorHost.Run(GeneratorHost.Compile("Model", TestSources.Usings + ConvertedClassModel));
        using var stream = new MemoryStream();
        Assert.True(modelRun.Output.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success);
        var reference = Microsoft.CodeAnalysis.MetadataReference.CreateFromImage(stream.ToArray());

        var run = GeneratorHost.Run(
            TestSources.Usings + """
            using App;

            namespace QueryApp;

            public static class Queries
            {
                public static List<Email?> Run(HolderDb db) => db.Holders.Select(h => h.Contact).ToList();
            }
            """,
            interceptorsEnabled: true,
            reference);

        Assert.Empty(run.Diagnostics);
    }

    [Fact]
    public void VectorDistance_OfAVectorColumn_IsTranslated()
    {
        var run = GeneratorHost.Run(TestSources.Usings + """
            using Microsoft.Data.SqlTypes;

            namespace App;

            public sealed class Doc
            {
                public int Id { get; set; }
                public SqlVector<float> Embedding { get; set; }
            }

            public sealed class DocDb : DbContext
            {
                public DbSet<Doc> Docs => Set<Doc>();

                protected override void OnModelCreating(ModelBuilder modelBuilder)
                    => modelBuilder.Entity<Doc>().Property(d => d.Embedding).HasColumnType("vector(3)");
            }

            public static class Queries
            {
                public static List<Doc> Nearest(DocDb db, SqlVector<float> probe)
                    => db.Docs.OrderBy(d => EF.Functions.VectorDistance("cosine", d.Embedding, probe)).Take(3).ToList();

                public static object Distances(DocDb db, SqlVector<float> probe)
                    => db.Docs.Select(d => new { d.Id, Distance = EF.Functions.VectorDistance("euclidean", d.Embedding, probe) }).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.DoesNotContain(run.OutputProblems(), static d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.Contains("GetFieldValue<global::Microsoft.Data.SqlTypes.SqlVector<float>>", run.Generated("KetPsi.EntityReaders.g.cs"), StringComparison.Ordinal);
        Assert.Contains("ValueFunction.VectorDistance", run.Generated("KetPsi.Interceptors.g.cs"), StringComparison.Ordinal);
    }

    // The runtime reads the results of SqlQuery through the model's mapping, which has the default type mapping's converter.
    [Fact]
    public void DefaultTypeMappingConverter_IsRead()
    {
        var run = GeneratorHost.Run(TestSources.Usings + Model.Replace(
            "=> configurationBuilder.Properties<TicketId>().HaveConversion<TicketIdConverter>();",
            "=> configurationBuilder.DefaultTypeMapping<TicketId>().HasConversion<TicketIdConverter>();",
            StringComparison.Ordinal));

        Assert.DoesNotContain(run.Diagnostics, static d => d.Id == "KP3002");
    }

    [Theory]
    [InlineData("Property(h => h.Tags)")]
    [InlineData("Property(\"Tags\")")]
    public void ConverterOnACollectionProperty_ReadsItAsAColumn(string property)
    {
        var run = GeneratorHost.Run(TestSources.Usings + $$"""
            namespace App;

            public sealed class Holder
            {
                public int Id { get; set; }
                public List<string> Tags { get; set; } = [];
                public List<int> Scores { get; set; } = [];
            }

            public sealed class HolderDb : DbContext
            {
                public DbSet<Holder> Holders => Set<Holder>();

                protected override void OnModelCreating(ModelBuilder modelBuilder)
                    => modelBuilder.Entity<Holder>().{{property}}.HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<List<string>, string>(
                        t => string.Join(',', t), v => v.Split(',', StringSplitOptions.None).ToList()));
            }

            public static class Queries
            {
                public static List<Holder> All(HolderDb db) => db.Holders.ToList();

                public static List<List<string>> Tags(HolderDb db) => db.Holders.Select(h => h.Tags).ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        var readers = run.Generated("KetPsi.EntityReaders.g.cs");
        Assert.Contains("GetFieldValue<global::System.Collections.Generic.List<string>>", readers, StringComparison.Ordinal);
        Assert.Contains("Property = \"Tags\"", run.Generated("KetPsi.ConvertedTypes.g.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ConverterOnPropertyByName_ReadsTheConvertedClass()
    {
        var run = GeneratorHost.Run(TestSources.Usings + """
            namespace App;

            public sealed class Address(string text) { public string Text { get; } = text; }

            public sealed class Holder
            {
                public int Id { get; set; }
                public Address Address { get; set; } = null!;
            }

            public sealed class HolderDb : DbContext
            {
                public DbSet<Holder> Holders => Set<Holder>();

                protected override void OnModelCreating(ModelBuilder modelBuilder)
                    => modelBuilder.Entity<Holder>().Property("Address").HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<Address, string>(a => a.Text, t => new Address(t)));
            }

            public static class Queries
            {
                public static List<Holder> All(HolderDb db) => db.Holders.ToList();
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Contains("GetFieldValue<global::App.Address>", run.Generated("KetPsi.EntityReaders.g.cs"), StringComparison.Ordinal);
    }
}
