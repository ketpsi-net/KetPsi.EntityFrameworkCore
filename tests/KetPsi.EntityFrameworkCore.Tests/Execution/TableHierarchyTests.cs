using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Execution;
using KetPsi.EntityFrameworkCore.Filters;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using KetPsi.EntityFrameworkCore.SqlServer;
using KetPsi.EntityFrameworkCore.Tests.Fakes;
using KetPsi.EntityFrameworkCore.Tests.TestModel;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Tests.Execution;

/// <summary>
/// Table-per-type and table-per-concrete-type mappings, read through a derived table with the columns of every type and
/// a discriminator computed from the tables a row is in, as EF Core reads them (probed on EF Core 9, 10 and 11).
/// </summary>
public sealed class TableHierarchyTests : IDisposable
{
    private const string TptAnimals =
        "(SELECT [h0].[Id] AS [Id], [h0].[KeeperId] AS [KeeperId], [h0].[Name] AS [Name], [h1].[Color] AS [Color], [h1].[Lives] AS [Lives], "
        + "[h1].[ToyId] AS [ToyId], [h2].[Breed] AS [Breed], [h2].[Color] AS [Color0], [h3].[AgeWeeks] AS [AgeWeeks], "
        + "CASE WHEN [h3].[Id] IS NOT NULL THEN N'Puppy' WHEN [h2].[Id] IS NOT NULL THEN N'Dog' WHEN [h1].[Id] IS NOT NULL THEN N'Cat' END AS [Discriminator] "
        + "FROM [Animal] AS [h0] LEFT JOIN [Cats] AS [h1] ON [h1].[Id] = [h0].[Id] LEFT JOIN [Dogs] AS [h2] ON [h2].[Id] = [h0].[Id] "
        + "LEFT JOIN [Puppies] AS [h3] ON [h3].[Id] = [h0].[Id])";

    private const string Columns =
        "[t0].[Id], [t0].[KeeperId], [t0].[Name], [t0].[Color], [t0].[Lives], [t0].[ToyId], [t0].[Breed], [t0].[Color0], [t0].[AgeWeeks], [t0].[Discriminator]";

    private readonly TptZooContext _tpt = new();
    private readonly TpcZooContext _tpc = new();

    public TableHierarchyTests()
    {
        FakeZooContext.EnsureRegistered();
    }

    public void Dispose()
    {
        _tpt.Dispose();
        _tpc.Dispose();
    }

    [Fact]
    public void TablePerType_BindsEachColumnInItsTypesTable_AndASiblingsColumnUnderANameOfItsOwn()
    {
        var animal = ModelBinder.GetEntity(_tpt.Model, typeof(Animal));

        Assert.Equal(
            ["Id", "KeeperId", "Name", "Color", "Lives", "ToyId", "Breed", "Color0", "AgeWeeks", "Discriminator"],
            animal.Properties.Select(static p => p.ColumnName));
        var hierarchy = animal.Hierarchy!;
        Assert.Equal(HierarchyStrategy.Tpt, hierarchy.Strategy);
        Assert.Null(hierarchy.Filter);
        Assert.Equal(["Animal", "Cats", "Dogs", "Puppies"], hierarchy.Tables!.Select(static t => t.Table));
        Assert.Equal(["Cat", "Dog", "Puppy"], hierarchy.Types.Select(static t => t.DiscriminatorValue));
        Assert.Equal("Color", hierarchy.Tables![2].ColumnOf(animal.Properties[7]));
        Assert.Null(hierarchy.Tables[1].ColumnOf(animal.Properties[7]));
    }

    [Fact]
    public void TablePerType_RootSet_JoinsEveryTable_AndNamesTheDeepestType()
        => Assert.Equal($"SELECT {Columns} FROM {TptAnimals} AS [t0]", Sql(_tpt, _tpt.Set<Animal>()));

    [Fact]
    public void TablePerType_DerivedSet_JoinsItsBaseTablesAsRequired_AndIsItsOwnTypeUnlessDeeper()
        => Assert.Equal(
            "SELECT [t0].[Id], [t0].[KeeperId], [t0].[Name], [t0].[Breed], [t0].[Color], [t0].[AgeWeeks], [t0].[Discriminator] FROM "
            + "(SELECT [h0].[Id] AS [Id], [h0].[KeeperId] AS [KeeperId], [h0].[Name] AS [Name], [h1].[Breed] AS [Breed], [h1].[Color] AS [Color], "
            + "[h2].[AgeWeeks] AS [AgeWeeks], CASE WHEN [h2].[Id] IS NOT NULL THEN N'Puppy' ELSE N'Dog' END AS [Discriminator] "
            + "FROM [Animal] AS [h0] INNER JOIN [Dogs] AS [h1] ON [h1].[Id] = [h0].[Id] LEFT JOIN [Puppies] AS [h2] ON [h2].[Id] = [h0].[Id]) AS [t0]",
            Sql(_tpt, _tpt.Set<Dog>()));

    [Fact]
    public void TablePerType_TypeTest_ComparesTheComputedDiscriminator()
        => Assert.EndsWith(
            " AS [t0] WHERE [t0].[Discriminator] = @p0",
            Sql(_tpt, SqlQuery.Where(SqlQuery.ToSqlQueryable(_tpt.Set<Animal>()), new TypeTestTemplate("", typeof(Cat), exact: false), [])),
            StringComparison.Ordinal);

    [Fact]
    public void TablePerType_NavigationToTheHierarchy_JoinsItsDerivedTable()
        => Assert.Contains(
            " WHERE EXISTS (SELECT 1 FROM " + TptAnimals + " AS [t1] WHERE ",
            Sql(_tpt, SqlQuery.Where(SqlQuery.ToSqlQueryable(_tpt.Set<Keeper>()), new ExistsTemplate(new CollectionTemplate("Animals", null)), [])),
            StringComparison.Ordinal);

    [Fact]
    public void TablePerConcreteType_RootSet_UnionsTheConcreteTables_EachNamingItsType()
        => Assert.Equal(
            $"SELECT {Columns} FROM ("
            + "SELECT [h0].[Id] AS [Id], [h0].[KeeperId] AS [KeeperId], [h0].[Name] AS [Name], [h0].[Color] AS [Color], [h0].[Lives] AS [Lives], [h0].[ToyId] AS [ToyId], "
            + "NULL AS [Breed], NULL AS [Color0], NULL AS [AgeWeeks], N'Cat' AS [Discriminator] FROM [Cats] AS [h0] UNION ALL "
            + "SELECT [h1].[Id] AS [Id], [h1].[KeeperId] AS [KeeperId], [h1].[Name] AS [Name], NULL AS [Color], NULL AS [Lives], NULL AS [ToyId], "
            + "[h1].[Breed] AS [Breed], [h1].[Color] AS [Color0], NULL AS [AgeWeeks], N'Dog' AS [Discriminator] FROM [Dogs] AS [h1] UNION ALL "
            + "SELECT [h2].[Id] AS [Id], [h2].[KeeperId] AS [KeeperId], [h2].[Name] AS [Name], NULL AS [Color], NULL AS [Lives], NULL AS [ToyId], "
            + "[h2].[Breed] AS [Breed], [h2].[Color] AS [Color0], [h2].[AgeWeeks] AS [AgeWeeks], N'Puppy' AS [Discriminator] FROM [Puppies] AS [h2]) AS [t0]",
            Sql(_tpc, _tpc.Set<Animal>()));

    [Fact]
    public void TablePerConcreteType_Leaf_ReadsItsOwnTable()
        => Assert.Equal(
            "SELECT [t0].[Id], [t0].[KeeperId], [t0].[Name], [t0].[Color], [t0].[Lives], [t0].[ToyId], [t0].[Discriminator] FROM "
            + "(SELECT [h0].[Id] AS [Id], [h0].[KeeperId] AS [KeeperId], [h0].[Name] AS [Name], [h0].[Color] AS [Color], [h0].[Lives] AS [Lives], "
            + "[h0].[ToyId] AS [ToyId], N'Cat' AS [Discriminator] FROM [Cats] AS [h0]) AS [t0]",
            Sql(_tpc, _tpc.Set<Cat>()));

    [Fact]
    public void TablePerConcreteType_DeleteOfALeaf_DeletesFromItsTable()
    {
        var sql = Delete(_tpc, _tpc.Set<Cat>(), new ComparisonTemplate("Lives", ComparisonOperator.GreaterThan, 0), 3);

        // EF Core 11's dialect sends SET NOCOUNT OFF first.
        Assert.Contains("DELETE FROM [t2] FROM (SELECT ", sql, StringComparison.Ordinal);
        Assert.Contains(
            ") AS [t1] INNER JOIN [Cats] AS [t2] ON [t2].[Id] = [t1].[Id] INNER JOIN (SELECT [t0].[Id] FROM (SELECT ",
            sql,
            StringComparison.Ordinal);
        Assert.EndsWith(" WHERE [t0].[Lives] > @p0) AS [t3] ON [t1].[Id] = [t3].[Id]", sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, typeof(Cat))]
    [InlineData(true, typeof(Dog))]
    [InlineData(true, typeof(Animal))]
    public void Delete_OfRowsInSeveralTables_Throws(bool tpc, Type type)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => tpc
            ? DeleteOf(_tpc, type)
            : DeleteOf(_tpt, type));

        Assert.Contains("'" + type.Name + "'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TablePerType_Update_SetsTheTableOfTheProperty_FromTheWholeRow()
    {
        var sql = Update(_tpt, _tpt.Set<Cat>(), new UpdateSetter("Name", new PropertyValueTemplate("Color"), []));

        Assert.Contains("UPDATE [t2] SET [t2].[Name] = [t1].[Color] FROM (SELECT ", sql, StringComparison.Ordinal);
        Assert.Contains(") AS [t1] INNER JOIN [Animal] AS [t2] ON [t2].[Id] = [t1].[Id] INNER JOIN (SELECT [t0].[Id] FROM ", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void TablePerType_UpdateOfTwoTables_Throws()
        => Assert.Throws<InvalidOperationException>(() => Update(
            _tpt,
            _tpt.Set<Cat>(),
            new UpdateSetter("Name", new SlotValueTemplate(0), ["n"]),
            new UpdateSetter("Lives", new SlotValueTemplate(0), [1])));

    [Fact]
    public void TablePerConcreteType_UpdateOfABaseType_Throws()
        => Assert.Throws<InvalidOperationException>(() => Update(_tpc, _tpc.Set<Dog>(), new UpdateSetter("Name", new SlotValueTemplate(0), ["n"])));

    [Theory]
    [InlineData(true, "FromSql")]
    [InlineData(false, "FromSqlRaw")]
    public void FromSql_OnTheHierarchy_ThrowsAsEfCore(bool interpolated, string method)
    {
        var query = interpolated
            ? SqlQuery.FromSql(_tpt.Set<Cat>(), $"SELECT * FROM Cats")
            : SqlQuery.FromSqlRaw(_tpt.Set<Cat>(), "SELECT * FROM Cats", null);

        var exception = Assert.Throws<InvalidOperationException>(() => Sql(_tpt, query));
        Assert.Equal(
            $"Using '{method}' on DbSet of 'Cat' is not supported since 'Cat' is part of hierarchy and does not contain a discriminator property.",
            exception.Message);
    }

    private static string Sql<T>(DbContext db, IQueryable<T> query)
        where T : class
    {
        var tail = ((SqlQueryable<T>)SqlQuery.ToSqlQueryable(query)).Tail;
        var (entity, bind, filtersFor) = Prepare(db, tail);
        return SqlBuilder.Build(entity, tail, SqlServerDialect.Instance, QueryTerminal.Rows, filters: filtersFor(entity), filtersFor: filtersFor, bindEntity: bind).CommandText;
    }

    private static string Delete<T>(DbContext db, IQueryable<T> set, PredicateTemplate predicate, params object?[] values)
        where T : class
    {
        var tail = ((SqlQueryable<T>)SqlQuery.Where(SqlQuery.ToSqlQueryable(set), predicate, values)).Tail;
        var (entity, bind, filtersFor) = Prepare(db, tail);
        return SqlBuilder.BuildDelete(entity, tail, SqlServerDialect.Instance, null, filtersFor, bind).CommandText;
    }

    private static string DeleteOf(DbContext db, Type type)
    {
        var tail = new RootNode(type);
        var (entity, bind, filtersFor) = Prepare(db, tail);
        return SqlBuilder.BuildDelete(entity, tail, SqlServerDialect.Instance, null, filtersFor, bind).CommandText;
    }

    private static string Update<T>(DbContext db, IQueryable<T> set, params UpdateSetter[] setters)
        where T : class
    {
        var tail = ((SqlQueryable<T>)SqlQuery.ToSqlQueryable(set)).Tail;
        var (entity, bind, filtersFor) = Prepare(db, tail);
        return SqlBuilder.BuildUpdate(entity, tail, SqlServerDialect.Instance, null, filtersFor, setters, bind).CommandText;
    }

    private static (BoundEntity Entity, Func<Type, BoundEntity> Bind, Func<BoundEntity, IReadOnlyList<ResolvedQueryFilter>> FiltersFor) Prepare(DbContext db, QueryNode tail)
    {
        var bind = new Func<Type, BoundEntity>(type => ModelBinder.GetEntity(db.Model, type));
        return (QueryRunner.RootEntity(bind, QueryRunner.RootOf(tail)), bind, QueryRunner.FiltersFor(db, tail));
    }
}
