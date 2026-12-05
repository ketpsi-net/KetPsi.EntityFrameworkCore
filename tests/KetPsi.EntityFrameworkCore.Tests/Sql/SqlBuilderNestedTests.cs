using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using KetPsi.EntityFrameworkCore.SqlServer;
using KetPsi.EntityFrameworkCore.Tests.TestModel;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Tests.Sql;

/// <summary>Complex types and owned types in their owner's row: columns named with their path, read in place.</summary>
public sealed class SqlBuilderNestedTests : IDisposable
{
    private readonly OwnedContext _owned = new();
    private readonly ComplexContext _complex = new();
    private readonly JsonContext _json = new();

    public void Dispose()
    {
        _owned.Dispose();
        _complex.Dispose();
        _json.Dispose();
    }

    [Fact]
    public void JsonObject_IsReadFromItsDocument_AndItsMembersWithJsonValue()
    {
        Assert.Equal("SELECT [t0].[Id], [t0].[Tags], [t0].[Home], [t0].[Places] FROM [Profile] AS [t0]", Sql(_json, _json.Set<Profile>()));
        Assert.EndsWith(
            " WHERE JSON_VALUE([t0].[Home], '$.City') = @p0",
            Sql(_json, SqlQuery.Where(SqlQuery.ToSqlQueryable(_json.Set<Profile>()), new ComparisonTemplate("Home.City", ComparisonOperator.Equal, 0), ["Paris"])),
            StringComparison.Ordinal);
        Assert.EndsWith(
            " WHERE [t0].[Home] IS NULL",
            Sql(_json, SqlQuery.Where(SqlQuery.ToSqlQueryable(_json.Set<Profile>()), new NullCheckTemplate("Home", isNull: true), [])),
            StringComparison.Ordinal);
    }

    [Fact]
    public void PrimitiveCollection_IsQueriedAsTheValuesOfItsJsonArray()
        => Assert.EndsWith(
            " WHERE EXISTS (SELECT 1 FROM OPENJSON([t0].[Tags], '$') WITH ([value] nvarchar(max) '$') AS [t1] WHERE [t1].[value] = @p0)",
            Sql(_json, SqlQuery.Where(
                SqlQuery.ToSqlQueryable(_json.Set<Profile>()),
                new ExistsTemplate(new CollectionTemplate("Tags", new ValueComparisonTemplate(new PropertyValueTemplate("<value>"), ComparisonOperator.Equal, new SlotValueTemplate(0)))),
                ["vip"])),
            StringComparison.Ordinal);

    [Fact]
    public void ExecuteUpdateOfAnOwnedJsonMember_Throws_AsEfCoreCantUpdateIt()
    {
        var tail = ((SqlQueryable<Profile>)SqlQuery.ToSqlQueryable(_json.Set<Profile>())).Tail;
        var entity = ModelBinder.GetEntity(_json.Model, typeof(Profile));

        var exception = Assert.Throws<InvalidOperationException>(() => SqlBuilder.BuildUpdate(
            entity, tail, SqlServerDialect.Instance, includes: null, static _ => [], [new UpdateSetter("Home.City", new SlotValueTemplate(0), ["Lyon"])]));

        Assert.Contains("'Home.City'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonCollection_IsQueriedWithOpenJson()
        => Assert.EndsWith(
            " WHERE EXISTS (SELECT 1 FROM OPENJSON([t0].[Places], '$') WITH ([City] nvarchar(max) '$.City') AS [t1] WHERE [t1].[City] = @p0)",
            Sql(_json, SqlQuery.Where(
                SqlQuery.ToSqlQueryable(_json.Set<Profile>()),
                new ExistsTemplate(new CollectionTemplate("Places", new ComparisonTemplate("City", ComparisonOperator.Equal, 0))),
                ["Paris"])),
            StringComparison.Ordinal);

    [Fact]
    public void Entity_SelectsTheNestedColumns()
        => Assert.Equal("SELECT [t0].[Id], [t0].[Address_City] FROM [Customer] AS [t0]", Sql(_complex, _complex.Set<Customer>()));

    [Fact]
    public void ComplexMember_IsAColumnOfTheRow()
        => Assert.EndsWith(
            " FROM [Customer] AS [t0] WHERE [t0].[Address_City] = @p0",
            Sql(_complex, SqlQuery.Where(SqlQuery.ToSqlQueryable(_complex.Set<Customer>()), new ComparisonTemplate("Address.City", ComparisonOperator.Equal, 0), ["Paris"])),
            StringComparison.Ordinal);

    [Theory]
    [InlineData(true, " WHERE [t0].[ShippingAddress_City] IS NULL")]
    [InlineData(false, " WHERE [t0].[ShippingAddress_City] IS NOT NULL")]
    public void OptionalOwnedNullCheck_TestsItsRequiredColumns(bool isNull, string where)
        => Assert.EndsWith(
            where,
            Sql(_owned, SqlQuery.Where(SqlQuery.ToSqlQueryable(_owned.Set<Order>()), new NullCheckTemplate("ShippingAddress", isNull), [])),
            StringComparison.Ordinal);

    [Fact]
    public void NestedObject_IsReadFromTheOwnersRow_WithoutAJoin()
    {
        var query = SqlQuery.ToSqlQueryable(_owned.Set<Order>());
        var tail = ((SqlQueryable<Order>)query).Tail;
        var entity = ModelBinder.GetEntity(_owned.Model, typeof(Order));
        var projected = new ProjectionNode(tail, [], ["ShippingAddress"]);

        var statement = SqlBuilder.BuildRows(entity, projected, SqlServerDialect.Instance, includes: null, static _ => [], bindEntity: type => ModelBinder.GetEntity(_owned.Model, type));

        Assert.Equal("SELECT [t0].[ShippingAddress_City] FROM [Order] AS [t0]", statement.Statement.CommandText);
        Assert.Equal(typeof(Address), Assert.Single(statement.Segments).Entity.ClrType);
        Assert.True(statement.Segments[0].Entity.IsOwned);
    }

    private static string Sql<T>(DbContext db, IQueryable<T> query)
        where T : class
    {
        var tail = ((SqlQueryable<T>)SqlQuery.ToSqlQueryable(query)).Tail;
        var entity = ModelBinder.GetEntity(db.Model, typeof(T));
        return SqlBuilder.Build(entity, tail, SqlServerDialect.Instance, QueryTerminal.Rows, filters: [], filtersFor: static _ => [], bindEntity: type => ModelBinder.GetEntity(db.Model, type)).CommandText;
    }
}
