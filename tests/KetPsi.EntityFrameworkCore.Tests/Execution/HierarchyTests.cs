using System.Data;
using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Execution;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using KetPsi.EntityFrameworkCore.SqlServer;
using KetPsi.EntityFrameworkCore.TestUtilities;
using KetPsi.EntityFrameworkCore.Tests.Fakes;
using KetPsi.EntityFrameworkCore.Tests.TestModel;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Tests.Execution;

/// <summary>Table-per-hierarchy mappings, bound, queried and read as EF Core does (probed on EF Core 9, 10 and 11).</summary>
public sealed class HierarchyTests : IDisposable
{
    private const string AnimalColumns =
        "[t0].[Id], [t0].[Discriminator], [t0].[KeeperId], [t0].[Name], [t0].[Color], [t0].[Lives], [t0].[ToyId], [t0].[Breed], [t0].[Dog_Color], [t0].[AgeWeeks]";

    private readonly FakeDbConnection _connection = new();
    private readonly ZooContext _zoo = new();

    public HierarchyTests()
    {
        FakeZooContext.EnsureRegistered();
    }

    public void Dispose() => _zoo.Dispose();

    // --- Binding.

    [Fact]
    public void Root_BindsTheColumnsOfEveryType_WithASiblingsColumnOfItsOwn()
    {
        var animal = Bind<Animal>();

        Assert.Equal(
            ["Id", "Discriminator", "KeeperId", "Name", "Color", "Lives", "ToyId", "Breed", "Dog_Color", "AgeWeeks"],
            animal.Properties.Select(p => p.ColumnName));
        Assert.Equal("Discriminator", animal.Hierarchy!.Discriminator.ColumnName);
        Assert.Equal([typeof(Cat), typeof(Dog), typeof(Puppy)], animal.Hierarchy.Types.Select(t => t.ClrType));
        Assert.Equal(["Cat", "Dog", "Puppy"], animal.Hierarchy.Types.Select(t => t.DiscriminatorValue));
        Assert.Null(animal.Hierarchy.Filter);
        Assert.Equal("Dog_Color", animal.Hierarchy.Types[1].Properties["Color"].ColumnName);
        Assert.Equal("Color", animal.Hierarchy.Types[0].Properties["Color"].ColumnName);
    }

    [Fact]
    public void DerivedType_BindsItsOwnAndItsDerivedColumns_AndFiltersByItsValues()
    {
        var dog = Bind<Dog>();

        Assert.Equal(["Id", "Discriminator", "KeeperId", "Name", "Breed", "Dog_Color", "AgeWeeks"], dog.Properties.Select(p => p.ColumnName));
        Assert.Equal([typeof(Dog), typeof(Puppy)], dog.Hierarchy!.Types.Select(t => t.ClrType));
        Assert.Equal(["Dog", "Puppy"], dog.Hierarchy.Filter!.Values);
        Assert.Equal(typeof(Animal), dog.Hierarchy.RootClrType);
    }

    [Fact]
    public void NavigationOfADerivedType_IsNamedWithTheType_AndOptional()
    {
        var animal = Bind<Animal>();

        var toy = animal.GetNavigation("Cat:Toy");

        Assert.Equal("Toy", toy.Name);
        Assert.Equal("Cat:Toy", toy.PathName);
        Assert.Equal(typeof(Cat), toy.DeclaringClrType);
        Assert.False(toy.IsRequired);
        Assert.True(toy.IsDeclaredBy(new Cat()));
        Assert.False(toy.IsDeclaredBy(new Dog()));
        Assert.Null(animal.GetNavigation(nameof(Animal.Keeper)).DeclaringClrType);
        Assert.Throws<InvalidOperationException>(() => animal.GetNavigation("Toy"));
        Assert.Null(Bind<Cat>().GetNavigation(nameof(Cat.Toy)).DeclaringClrType);
    }

    [Fact]
    public void IncompleteRoot_FiltersByItsValues()
    {
        var vehicle = Bind<Vehicle>();

        Assert.Equal([0, 1], vehicle.Hierarchy!.Filter!.Values);
        Assert.Equal("Kind", vehicle.Hierarchy.Discriminator.ColumnName);
    }

    [Fact]
    public void TablePerType_IsNotSupported()
    {
        using var tpt = new TptZooContext();

        Assert.Throws<NotSupportedException>(() => ModelBinder.GetEntity(tpt.Model, typeof(Cat)));
    }

    // --- SQL.

    [Fact]
    public void RootSet_ReadsEveryColumn_WithoutAFilter()
        => Assert.Equal($"SELECT {AnimalColumns} FROM [Animals] AS [t0]", Sql(_zoo.Animals));

    [Fact]
    public void DerivedSet_KeepsTheRowsOfItsTypes()
    {
        Assert.Equal(
            "SELECT [t0].[Id], [t0].[Discriminator], [t0].[KeeperId], [t0].[Name], [t0].[Color], [t0].[Lives], [t0].[ToyId] FROM [Animals] AS [t0] WHERE [t0].[Discriminator] = @p0",
            Sql(_zoo.Cats));
        Assert.EndsWith(" WHERE ([t0].[Discriminator] = @p0 OR [t0].[Discriminator] = @p1)", Sql(_zoo.Dogs), StringComparison.Ordinal);
    }

    [Fact]
    public void CollectionOfARoot_NeedsNoFilter()
        => Assert.Equal(
            "SELECT [t0].[Id], [t0].[Name] FROM [Keepers] AS [t0] WHERE EXISTS (SELECT 1 FROM [Animals] AS [t1] WHERE [t0].[Id] = [t1].[KeeperId])",
            ProjectedSql(SqlQuery.Select(
                SqlQuery.Where(SqlQuery.ToSqlQueryable(_zoo.Keepers), new ExistsTemplate(new CollectionTemplate(nameof(Keeper.Animals))), []),
                [nameof(Keeper.Id), nameof(Keeper.Name)], [], static (_, _, _) => 0)));

    [Fact]
    public void DeleteOfADerivedSet_KeepsTheRowsOfItsTypes()
    {
        var tail = ((SqlQueryable<Cat>)SqlQuery.ToSqlQueryable(_zoo.Cats)).Tail;
        var (entity, bind, filtersFor) = Prepare(tail);

        var statement = SqlBuilder.BuildDelete(entity, tail, SqlServerDialect.Instance, null, filtersFor, bind);

        Assert.EndsWith("DELETE FROM [t0] FROM [Animals] AS [t0] WHERE [t0].[Discriminator] = @p0", statement.CommandText, StringComparison.Ordinal);
        Assert.Equal("Cat", Assert.Single(statement.Parameters).Value);
    }

    [Fact]
    public void UpdateOfADerivedSet_KeepsTheRowsOfItsTypes()
    {
        var tail = ((SqlQueryable<Dog>)SqlQuery.ToSqlQueryable(_zoo.Dogs)).Tail;
        var (entity, bind, filtersFor) = Prepare(tail);

        var statement = SqlBuilder.BuildUpdate(
            entity, tail, SqlServerDialect.Instance, null, filtersFor, [new UpdateSetter(nameof(Dog.Breed), new SlotValueTemplate(0), ["Mutt"])], bind);

        Assert.EndsWith(
            "UPDATE [t0] SET [t0].[Breed] = @p2 FROM [Animals] AS [t0] WHERE ([t0].[Discriminator] = @p0 OR [t0].[Discriminator] = @p1)",
            statement.CommandText,
            StringComparison.Ordinal);
    }

    // --- Type tests.

    [Fact]
    public void TypeTest_ComparesTheDiscriminatorWithTheValuesOfTheMatchingTypes()
    {
        Assert.EndsWith(" WHERE [t0].[Discriminator] = @p0", Sql(Where(_zoo.Animals, new TypeTestTemplate("", typeof(Cat), exact: false))), StringComparison.Ordinal);
        Assert.EndsWith(
            " WHERE ([t0].[Discriminator] = @p0 OR [t0].[Discriminator] = @p1)",
            Sql(Where(_zoo.Animals, new TypeTestTemplate("", typeof(Dog), exact: false))),
            StringComparison.Ordinal);
    }

    [Fact]
    public void ExactTypeTest_KeepsOnlyThatType_AndItsNegationTheOthers()
    {
        Assert.EndsWith(" WHERE [t0].[Discriminator] = @p0", Sql(Where(_zoo.Animals, new TypeTestTemplate("", typeof(Dog), exact: true))), StringComparison.Ordinal);
        Assert.EndsWith(
            " WHERE ([t0].[Discriminator] <> @p0 AND [t0].[Discriminator] <> @p1)",
            Sql(Where(_zoo.Animals, new NotTemplate(new TypeTestTemplate("", typeof(Dog), exact: false)))),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TypeTestEveryTypePasses_IsTrue_AndOneNonePasses_IsFalse()
    {
        Assert.EndsWith(" WHERE 1 = 1", Sql(Where(_zoo.Animals, new TypeTestTemplate("", typeof(Animal), exact: false))), StringComparison.Ordinal);
        Assert.EndsWith(" WHERE 0 = 1", Sql(Where(_zoo.Animals, new TypeTestTemplate("", typeof(Animal), exact: true))), StringComparison.Ordinal);
        Assert.EndsWith(" WHERE 1 = 1", Sql(Where(_zoo.Keepers, new TypeTestTemplate("", typeof(Keeper), exact: true))), StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyThroughACast_ReadsTheCastTypesColumn()
    {
        Assert.EndsWith(
            " WHERE [t0].[Dog_Color] = @p0",
            Sql(Where(_zoo.Animals, new ComparisonTemplate("Dog:Color", ComparisonOperator.Equal, 0), "brown")),
            StringComparison.Ordinal);
        Assert.EndsWith(
            " WHERE [t0].[Color] = @p0",
            Sql(Where(_zoo.Animals, new ComparisonTemplate("Cat:Color", ComparisonOperator.Equal, 0), "black")),
            StringComparison.Ordinal);
        Assert.EndsWith(
            " WHERE [t0].[Dog_Color] = @p0",
            Sql(Where(_zoo.Animals, new ComparisonTemplate("Puppy:Color", ComparisonOperator.Equal, 0), "brown")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationThroughACast_JoinsItsTarget()
    {
        var sql = Sql(Where(_zoo.Animals, new ComparisonTemplate("Cat:Toy.Name", ComparisonOperator.Equal, 0), "ball"));

        Assert.EndsWith(
            " FROM [Animals] AS [t0] LEFT JOIN [Toy] AS [t1] ON [t0].[ToyId] = [t1].[Id] WHERE [t1].[Name] = @p0", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyOfTwoSiblings_ReadThroughTheirBase_Throws()
    {
        var exception = Assert.Throws<NotSupportedException>(
            () => Sql(Where(_zoo.Animals, new ComparisonTemplate("Color", ComparisonOperator.Equal, 0), "black")));

        Assert.Contains("((Derived)x).Color", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OfTypeOnASet_QueriesTheTypesSet()
        => Assert.Equal(
            Sql(_zoo.Dogs),
            Sql(SqlQuery.OfType<Animal, Dog>(SqlQuery.ToSqlQueryable(_zoo.Animals))));

    [Fact]
    public void OfTypeAfterAnotherOperator_TestsTheDiscriminator()
    {
        var named = SqlQuery.Where(SqlQuery.ToSqlQueryable(_zoo.Animals), new ComparisonTemplate("Name", ComparisonOperator.Equal, 0), ["Tom"]);

        Assert.Equal(
            $"SELECT {AnimalColumns} FROM [Animals] AS [t0] WHERE [t0].[Name] = @p0 AND [t0].[Discriminator] = @p1",
            Sql(SqlQuery.OfType<Animal, Cat>(named)));
    }

    [Fact]
    public void OfTypeOfACollection_TestsItsRows()
        => Assert.Equal(
            "SELECT [t0].[Id], [t0].[Name] FROM [Keepers] AS [t0] WHERE EXISTS (SELECT 1 FROM [Animals] AS [t1] WHERE [t0].[Id] = [t1].[KeeperId] AND [t1].[Discriminator] = @p0)",
            ProjectedSql(SqlQuery.Select(
                Where(_zoo.Keepers, new ExistsTemplate(new CollectionTemplate(nameof(Keeper.Animals), new TypeTestTemplate("", typeof(Cat), exact: false)))),
                [nameof(Keeper.Id), nameof(Keeper.Name)], [], static (_, _, _) => 0)));

    // --- Reading.

    [Fact]
    public void RootSet_ReadsEachRowAsItsType()
    {
        using var db = new FakeZooContext(_connection, QueryTrackingBehavior.NoTracking);
        var animal = ModelBinder.GetEntity(db.Model, typeof(Animal));
        _connection.Rows = Rows(
            animal,
            [("Id", 1), ("Discriminator", "Cat"), ("Name", "Tom"), ("Lives", 9), ("Color", "black")],
            [("Id", 2), ("Discriminator", "Dog"), ("Name", "Rex"), ("Breed", "Lab"), ("Dog_Color", "brown")],
            [("Id", 3), ("Discriminator", "Puppy"), ("Name", "Bit"), ("Breed", "Pug"), ("AgeWeeks", 8)]);

        var animals = SqlQuery.ToList(SqlQuery.ToSqlQueryable(db.Animals));

        var cat = Assert.IsType<Cat>(animals[0]);
        Assert.Equal((9, "black"), (cat.Lives, cat.Color));
        var dog = Assert.IsType<Dog>(animals[1]);
        Assert.Equal(("Lab", "brown"), (dog.Breed, dog.Color));
        Assert.Equal(8, Assert.IsType<Puppy>(animals[2]).AgeWeeks);
    }

    [Fact]
    public void UnknownDiscriminator_Throws_AsEfCoreDoes()
    {
        using var db = new FakeZooContext(_connection, QueryTrackingBehavior.NoTracking);
        _connection.Rows = Rows(ModelBinder.GetEntity(db.Model, typeof(Animal)), [("Id", 1), ("Discriminator", "Bird"), ("Name", "Odd")]);

        var exception = Assert.Throws<InvalidOperationException>(() => SqlQuery.ToList(SqlQuery.ToSqlQueryable(db.Animals)));

        Assert.Equal("Unable to materialize entity instance of type 'Animal'. No discriminators matched the discriminator value 'Bird'.", exception.Message);
    }

    [Fact]
    public void Tracking_AttachesEachRowAsItsType_WithItsDiscriminator()
    {
        using var db = new FakeZooContext(_connection);
        var dogs = ModelBinder.GetEntity(db.Model, typeof(Dog));
        _connection.Rows = Rows(dogs, [("Id", 2), ("Discriminator", "Dog"), ("Name", "Rex")], [("Id", 3), ("Discriminator", "Puppy"), ("Name", "Bit"), ("AgeWeeks", 8)]);

        var read = SqlQuery.ToList(SqlQuery.ToSqlQueryable(db.Dogs));

        Assert.Equal([typeof(Dog), typeof(Puppy)], read.Select(d => d.GetType()));
        Assert.All(read, d => Assert.Equal(EntityState.Unchanged, db.Entry(d).State));
        Assert.Equal("Puppy", db.Entry(read[1]).Property("Discriminator").CurrentValue);
        Assert.Same(read[1], db.Animals.Local.Single(a => a.Id == 3));
    }

    [Fact]
    public void IncludedPolymorphicCollection_ReadsEachChildAsItsType()
    {
        using var db = new FakeZooContext(_connection, QueryTrackingBehavior.NoTracking);
        var keepers = new DataTable();
        keepers.Columns.Add("Id", typeof(object));
        keepers.Columns.Add("Name", typeof(object));
        keepers.Rows.Add(1, "Ann");
        _connection.RowSets.Enqueue(keepers);
        _connection.RowSets.Enqueue(Rows(
            ModelBinder.GetEntity(db.Model, typeof(Animal)),
            [("Id", 1), ("Discriminator", "Cat"), ("Name", "Tom"), ("KeeperId", 1)],
            [("Id", 2), ("Discriminator", "Dog"), ("Name", "Rex"), ("KeeperId", 1)]));
        var query = (SqlQueryable<Keeper>)SqlQuery.ToSqlQueryable(db.Keepers);

        var keeper = Assert.Single(SqlQuery.ToList(query.WithTail(new IncludeNode(query.Tail, [nameof(Keeper.Animals)]))));

        Assert.Equal([typeof(Cat), typeof(Dog)], keeper.Animals.Select(a => a.GetType()));
        Assert.All(keeper.Animals, a => Assert.Same(keeper, a.Keeper));
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    public void IncludedNavigationOfADerivedType_IsSetOnTheEntitiesOfThatType(QueryTrackingBehavior tracking)
    {
        using var db = new FakeZooContext(_connection, tracking);
        var animal = ModelBinder.GetEntity(db.Model, typeof(Animal));
        var toy = ModelBinder.GetEntity(db.Model, typeof(Toy));
        var rows = new DataTable();
        foreach (var _ in animal.Properties.Concat(toy.Properties))
        {
            rows.Columns.Add("c" + rows.Columns.Count, typeof(object)).AllowDBNull = true;
        }

        rows.Rows.Add([.. animal.Properties.Select(p => p.ColumnName switch { "Id" => 1, "Discriminator" => "Cat", "Name" => "Tom", "ToyId" => 7, _ => (object)DBNull.Value }), 7, "ball"]);
        rows.Rows.Add([.. animal.Properties.Select(p => p.ColumnName switch { "Id" => 2, "Discriminator" => "Dog", "Name" => "Rex", _ => (object)DBNull.Value }), DBNull.Value, DBNull.Value]);
        _connection.RowSets.Enqueue(rows);
        var query = (SqlQueryable<Animal>)SqlQuery.ToSqlQueryable(db.Animals);

        var animals = SqlQuery.ToList(query.WithTail(new IncludeNode(query.Tail, ["Cat:Toy"])));

        Assert.Equal("ball", Assert.IsType<Cat>(animals[0]).Toy!.Name);
        Assert.IsType<Dog>(animals[1]);
        Assert.Contains(" LEFT JOIN [Toy] AS [t1] ON [t0].[ToyId] = [t1].[Id]", _connection.Commands[^1].CommandText, StringComparison.Ordinal);
        if (tracking == QueryTrackingBehavior.TrackAll)
        {
            Assert.True(db.Entry(animals[0]).Navigation(nameof(Cat.Toy)).IsLoaded);
        }
    }

    private BoundEntity Bind<T>() => ModelBinder.GetEntity(_zoo.Model, typeof(T));

    private static IQueryable<T> Where<T>(IQueryable<T> set, PredicateTemplate predicate, params object?[] values)
        where T : class
        => SqlQuery.Where(SqlQuery.ToSqlQueryable(set), predicate, values);

    private string Sql<T>(IQueryable<T> set)
        where T : class
        => Sql(((SqlQueryable<T>)SqlQuery.ToSqlQueryable(set)).Tail);

    private string ProjectedSql<T>(IQueryable<T> query) => Sql(((ProjectedQueryable<T>)query).Tail);

    private string Sql(QueryNode tail)
    {
        var (entity, bind, filtersFor) = Prepare(tail);
        return SqlBuilder.Build(entity, tail, SqlServerDialect.Instance, QueryTerminal.Rows, filters: filtersFor(entity), filtersFor: filtersFor, bindEntity: bind).CommandText;
    }

    private (BoundEntity Entity, Func<Type, BoundEntity> Bind, Func<BoundEntity, IReadOnlyList<KetPsi.EntityFrameworkCore.Filters.ResolvedQueryFilter>> FiltersFor) Prepare(QueryNode tail)
    {
        var bind = new Func<Type, BoundEntity>(type => ModelBinder.GetEntity(_zoo.Model, type));
        return (QueryRunner.RootEntity(bind, QueryRunner.RootOf(tail)), bind, QueryRunner.FiltersFor(_zoo, tail));
    }

    // A row with the entity's columns, in order: each named column's value, null for the others.
    private static DataTable Rows(BoundEntity entity, params (string Column, object? Value)[][] rows)
    {
        var table = new DataTable();
        foreach (var property in entity.Properties)
        {
            table.Columns.Add("c" + table.Columns.Count, typeof(object)).AllowDBNull = true;
        }

        foreach (var row in rows)
        {
            table.Rows.Add([.. entity.Properties.Select(p => row.FirstOrDefault(c => c.Column == p.ColumnName).Value ?? DBNull.Value)]);
        }

        return table;
    }
}
