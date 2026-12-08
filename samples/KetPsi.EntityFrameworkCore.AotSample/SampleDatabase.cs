using Microsoft.Data.SqlClient;

namespace AotSample;

/// <summary>
/// Creates and seeds the sample database with plain SQL: EF Core migrations are not available under Native AOT.
/// </summary>
internal static class SampleDatabase
{
    private const string DatabaseName = "KetPsiAotSample";

    private const string CreateDatabase = $"IF DB_ID('{DatabaseName}') IS NULL CREATE DATABASE [{DatabaseName}];";

    // A batch of its own: SQL Server compiles a batch before running it, so inserts into a table that an older sample
    // created with other columns would fail before the drop runs.
    private const string DropTables = """
        IF SCHEMA_ID('shop') IS NULL EXEC('CREATE SCHEMA shop');
        IF OBJECT_ID('shop.Warehouses') IS NOT NULL DROP TABLE shop.Warehouses;
        IF OBJECT_ID('shop.PercentPromotions') IS NOT NULL DROP TABLE shop.PercentPromotions;
        IF OBJECT_ID('shop.BundlePromotions') IS NOT NULL DROP TABLE shop.BundlePromotions;
        IF OBJECT_ID('shop.Promotions') IS NOT NULL DROP TABLE shop.Promotions;
        IF OBJECT_ID('shop.FlatFees') IS NOT NULL DROP TABLE shop.FlatFees;
        IF OBJECT_ID('shop.RateFees') IS NOT NULL DROP TABLE shop.RateFees;
        IF OBJECT_ID('shop.Collars') IS NOT NULL DROP TABLE shop.Collars;
        IF OBJECT_ID('shop.ProductTags') IS NOT NULL DROP TABLE shop.ProductTags;
        IF OBJECT_ID('shop.Tags') IS NOT NULL DROP TABLE shop.Tags;
        IF OBJECT_ID('shop.Pets') IS NOT NULL DROP TABLE shop.Pets;
        IF OBJECT_ID('shop.Coupons') IS NOT NULL DROP TABLE shop.Coupons;
        IF OBJECT_ID('shop.Reviews') IS NOT NULL DROP TABLE shop.Reviews;
        IF OBJECT_ID('shop.Products') IS NOT NULL DROP TABLE shop.Products;
        """;

    private const string CreateTables = """
        CREATE TABLE shop.Products (
            Id int NOT NULL PRIMARY KEY,
            Name nvarchar(100) NOT NULL,
            Price decimal(10, 2) NOT NULL,
            Stock int NULL,
            IsActive bit NOT NULL,
            Category int NOT NULL,
            CreatedAt datetime2 NOT NULL,
            Revision int NOT NULL,
            Size_Width int NOT NULL DEFAULT 1,
            Size_Height int NOT NULL DEFAULT 1,
            Supplier_Name nvarchar(50) NULL,
            Supplier_Country nvarchar(2) NULL,
            Specs nvarchar(max) NULL,
            Keywords nvarchar(max) NOT NULL DEFAULT N'[]');
        INSERT INTO shop.Products (Id, Name, Price, Stock, IsActive, Category, CreatedAt, Revision) VALUES
            (1, N'Dune', 9.99, 12, 1, 0, '2024-01-01T08:00:00', 10),
            (2, N'Hades', 24.50, NULL, 1, 1, '2024-01-02T08:00:00', 20),
            (3, N'Abbey Road', 15.00, 3, 0, 2, '2024-01-03T08:00:00', 30),
            (4, N'Celeste', 19.99, 0, 1, 1, '2024-01-04T08:00:00', 40),
            (5, N'Neuromancer', 7.25, 40, 1, 0, '2024-01-05T08:00:00.1234567', 50),
            (6, N'Kind of Blue', 12.00, NULL, 1, 2, '2024-01-06T08:00:00', 60),
            (7, N'Outer Wilds', 22.00, 8, 0, 1, '2024-01-07T08:00:00', 70),
            (8, N'Foundation', 8.75, 15, 1, 0, '2024-01-08T08:00:00', 80);
        UPDATE shop.Products SET Size_Width = 20, Size_Height = 30, Supplier_Name = N'Ace Books', Supplier_Country = N'US',
            Specs = N'{"Color":"red","Weight":350,"Features":[{"Name":"hardcover"},{"Name":"signed"}]}', Keywords = N'["classic","scifi"]' WHERE Id = 1;
        UPDATE shop.Products SET Size_Width = 12, Size_Height = 19, Specs = N'{"Color":"blue","Weight":80,"Features":[]}', Keywords = N'["game"]' WHERE Id = 2;
        UPDATE shop.Products SET Supplier_Name = N'Penguin', Supplier_Country = N'UK', Keywords = N'["classic"]' WHERE Id = 5;
        CREATE TABLE shop.Warehouses (
            ProductId int NOT NULL REFERENCES shop.Products (Id),
            Id int NOT NULL,
            Code nvarchar(10) NOT NULL,
            Stock int NOT NULL,
            PRIMARY KEY (ProductId, Id));
        INSERT INTO shop.Warehouses (ProductId, Id, Code, Stock) VALUES
            (1, 1, N'NORTH', 4), (1, 2, N'SOUTH', 8), (5, 3, N'NORTH', 40);
        CREATE TABLE shop.Reviews (
            Id int NOT NULL PRIMARY KEY,
            ProductId int NOT NULL REFERENCES shop.Products (Id),
            Stars int NOT NULL);
        INSERT INTO shop.Reviews (Id, ProductId, Stars) VALUES
            (12, 1, 5),
            (11, 1, 4),
            (21, 2, 3),
            (61, 6, 5);
        CREATE TABLE shop.Coupons (
            Id int NOT NULL PRIMARY KEY,
            Code nvarchar(20) NOT NULL,
            Discount nvarchar(10) NOT NULL,
            IsActive nvarchar(1) NOT NULL,
            ProductId int NOT NULL REFERENCES shop.Products (Id),
            Terms nvarchar(50) NULL,
            Note nvarchar(30) NULL);
        INSERT INTO shop.Coupons (Id, Code, Discount, IsActive, ProductId, Terms, Note) VALUES
            (1, N'SPRING', N'Percent', N'Y', 1, N'https://shop.example/spring', N'spring sale'),
            (2, N'TENOFF', N'Fixed', N'Y', 2, NULL, NULL),
            (3, N'OLD', N'Percent', N'N', 1, N'https://shop.example/old', NULL),
            (4, N'GAMER', N'Fixed', N'Y', 4, NULL, N'games only');
        CREATE TABLE shop.Promotions (Id int NOT NULL PRIMARY KEY, Title nvarchar(20) NOT NULL);
        CREATE TABLE shop.PercentPromotions (Id int NOT NULL PRIMARY KEY REFERENCES shop.Promotions (Id), [Percent] int NOT NULL);
        CREATE TABLE shop.BundlePromotions (Id int NOT NULL PRIMARY KEY REFERENCES shop.Promotions (Id), Size int NOT NULL);
        INSERT INTO shop.Promotions (Id, Title) VALUES (1, N'Spring'), (2, N'Pair'), (3, N'Clear');
        INSERT INTO shop.PercentPromotions (Id, [Percent]) VALUES (1, 10), (3, 50);
        INSERT INTO shop.BundlePromotions (Id, Size) VALUES (2, 2);
        CREATE TABLE shop.FlatFees (Id int NOT NULL PRIMARY KEY, Amount decimal(10, 2) NOT NULL, Label nvarchar(20) NOT NULL);
        CREATE TABLE shop.RateFees (Id int NOT NULL PRIMARY KEY, Amount decimal(10, 2) NOT NULL, Rate int NOT NULL);
        INSERT INTO shop.FlatFees (Id, Amount, Label) VALUES (1, 2.50, N'Wrap'), (3, 3.00, N'Gift');
        INSERT INTO shop.RateFees (Id, Amount, Rate) VALUES (2, 1.00, 5);
        CREATE TABLE shop.Pets (
            Id int NOT NULL PRIMARY KEY,
            Discriminator nvarchar(8) NOT NULL,
            Name nvarchar(20) NOT NULL,
            Lives int NULL,
            Cat_Color nvarchar(10) NULL,
            Breed nvarchar(10) NULL,
            Color nvarchar(10) NULL,
            AgeWeeks int NULL);
        INSERT INTO shop.Pets (Id, Discriminator, Name, Lives, Cat_Color, Breed, Color, AgeWeeks) VALUES
            (1, N'Cat', N'Tom', 9, N'black', NULL, NULL, NULL),
            (2, N'Dog', N'Rex', NULL, NULL, N'Lab', N'brown', NULL),
            (3, N'Puppy', N'Bit', NULL, NULL, N'Pug', N'black', 8),
            (4, N'Cat', N'Kit', 3, NULL, NULL, NULL, NULL);
        CREATE TABLE shop.Collars (
            Id int NOT NULL PRIMARY KEY,
            DogId int NOT NULL REFERENCES shop.Pets (Id),
            Color nvarchar(10) NOT NULL);
        INSERT INTO shop.Collars (Id, DogId, Color) VALUES
            (1, 2, N'red'),
            (2, 2, N'blue'),
            (3, 3, N'red');
        CREATE TABLE shop.Tags (
            Id int NOT NULL PRIMARY KEY,
            Name nvarchar(20) NOT NULL);
        INSERT INTO shop.Tags (Id, Name) VALUES
            (1, N'fiction'),
            (2, N'scifi'),
            (3, N'game'),
            (4, N'music');
        CREATE TABLE shop.ProductTags (
            ProductsId int NOT NULL REFERENCES shop.Products (Id),
            TagsId int NOT NULL REFERENCES shop.Tags (Id),
            PRIMARY KEY (ProductsId, TagsId));
        INSERT INTO shop.ProductTags (ProductsId, TagsId) VALUES
            (1, 1), (1, 2), (5, 1), (5, 2), (8, 2), (2, 3), (4, 3), (7, 3);
        """;

    /// <summary>Recreates the sample table and returns the connection string of the sample database.</summary>
    public static async Task<string> ResetAsync(string serverConnectionString, CancellationToken cancellationToken)
    {
        await using (var server = new SqlConnection(serverConnectionString))
        {
            await server.OpenAsync(cancellationToken);
            await ExecuteAsync(server, CreateDatabase, cancellationToken);
        }

        var connectionString = new SqlConnectionStringBuilder(serverConnectionString) { InitialCatalog = DatabaseName }.ConnectionString;
        await using var database = new SqlConnection(connectionString);
        await database.OpenAsync(cancellationToken);
        await ExecuteAsync(database, DropTables, cancellationToken);
        await ExecuteAsync(database, CreateTables, cancellationToken);

        return connectionString;
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
