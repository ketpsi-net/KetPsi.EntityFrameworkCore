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

    private BoundEntity Bind<T>() => ModelBinder.GetEntity(_zoo.Model, typeof(T));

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
