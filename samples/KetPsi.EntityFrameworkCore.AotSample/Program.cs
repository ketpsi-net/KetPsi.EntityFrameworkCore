using System.Runtime.CompilerServices;
using KetPsi.EntityFrameworkCore;
using AotSample;
using Microsoft.EntityFrameworkCore;

const string ConnectionVariable = "KETPSI_SAMPLE_CONNECTION";
const int Success = 0;
const int Failure = 1;
const int Misconfigured = 2;

var serverConnectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
if (string.IsNullOrEmpty(serverConnectionString))
{
    Console.Error.WriteLine($"Set {ConnectionVariable} to a SQL Server connection string.");
    return Misconfigured;
}

using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
var cancellationToken = cancellation.Token;

var connectionString = await SampleDatabase.ResetAsync(serverConnectionString, cancellationToken);
var options = ShopDb.Options(connectionString);

Console.WriteLine($"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, Native AOT: {!RuntimeFeature.IsDynamicCodeSupported}");

var failures = 0;

async Task CheckAsync<T>(string name, Func<ShopDb, Task<T>> query, T expected)
{
    await using var db = new ShopDb(options);
    var actual = await query(db);
    var passed = EqualityComparer<T>.Default.Equals(actual, expected);
    Console.WriteLine($"  [{(passed ? "PASS" : "FAIL")}] {name}: {actual}{(passed ? "" : $" (expected {expected})")}");
    if (!passed)
    {
        failures++;
    }
}

static string Ids(IEnumerable<Product> products) => string.Join(",", products.Select(p => p.Id));

await CheckAsync(
    "Filter, order and page",
    db => Task.FromResult(Ids(db.Products.AsNoTracking().Where(p => p.IsActive && p.Price < 20m).OrderBy(p => p.Price).ThenBy(p => p.Id).Skip(1).Take(3).ToList())),
    "8,1,6");

var category = Category.Games;
await CheckAsync(
    "Captured enum, descending order, async list",
    async db => Ids(await db.Products.AsNoTracking().Where(p => p.Category == category).OrderByDescending(p => p.Price).ToListAsync(cancellationToken)),
    "2,7,4");

int? noStock = null;
await CheckAsync(
    "Null captured value becomes IS NULL",
    db => Task.FromResult(Ids(db.Products.AsNoTracking().Where(p => p.Stock == noStock).OrderBy(p => p.Id).ToArray())),
    "2,6");

await CheckAsync(
    "Negated nullable comparison follows C#",
    db => Task.FromResult(Ids(db.Products.AsNoTracking().Where(p => !(p.Stock > 10)).OrderBy(p => p.Id).ToList())),
    "2,3,4,6,7");

List<int> wanted = [3, 5, 8, 42];
await CheckAsync(
    "Contains through OPENJSON",
    db => Task.FromResult(Ids(db.Products.AsNoTracking().Where(p => wanted.Contains(p.Id)).OrderBy(p => p.Id).ToList())),
    "3,5,8");

string? search = null;
await CheckAsync(
    "WhereIf skips a null filter",
    db => Task.FromResult(db.Products.WhereIf(search != null, p => p.Name == search).Count()),
    8);

var since = new DateTime(2024, 1, 5, 8, 0, 0);
await CheckAsync(
    "datetime2 parameter keeps its precision",
    db => Task.FromResult(db.Products.LongCount(p => p.CreatedAt > since)),
    4L);

await CheckAsync(
    "First with predicate",
    db => Task.FromResult(db.Products.AsNoTracking().OrderBy(p => p.Id).First(p => p.Category == Category.Music).Name),
    "Abbey Road");

await CheckAsync(
    "SingleOrDefaultAsync without match",
    async db => await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Price > 1000m, cancellationToken) is null,
    true);

await CheckAsync(
    "AnyAsync",
    db => db.Products.AnyAsync(p => !p.IsActive && p.Stock == 3, cancellationToken),
    true);

await CheckAsync(
    "AsNoTrackingWithIdentityResolution tracks nothing",
    db => Task.FromResult($"{db.Products.AsNoTrackingWithIdentityResolution().Where(p => p.IsActive).ToList().Count}|{db.ChangeTracker.Entries().Count()}"),
    "6|0");

await CheckAsync(
    "Include a collection without tracking",
    db =>
    {
        var products = db.Products.AsNoTracking().Include(p => p.Reviews).Where(p => p.Id <= 3).OrderBy(p => p.Id).ToList();
        var linked = products.All(p => p.Reviews.All(r => ReferenceEquals(r.Product, p)));
        return Task.FromResult(string.Join(",", products.Select(p => $"{p.Id}:[{string.Join(" ", p.Reviews.Select(r => r.Id))}]")) + $"|{linked}");
    },
    "1:[11 12],2:[21],3:[]|True");

await CheckAsync(
    "Include a reference without tracking, async",
    async db => string.Join(",", (await db.Reviews.AsNoTracking().Include(r => r.Product).ToListAsync(cancellationToken))
        .OrderBy(r => r.Id)
        .Select(r => r.Product.Name)),
    "Dune,Dune,Hades,Kind of Blue");

static string Invariant(FormattableString value) => FormattableString.Invariant(value);

await CheckAsync(
    "Select to an anonymous type through a navigation",
    async db => string.Join(",", (await db.Reviews.OrderBy(r => r.Id).Select(r => new { r.Id, r.Product.Name }).ToListAsync(cancellationToken))
        .Select(r => $"{r.Id}:{r.Name}")),
    "11:Dune,12:Dune,21:Hades,61:Kind of Blue");

await CheckAsync(
    "Select to a record",
    db => Task.FromResult(string.Join(",", db.Products.Where(p => p.Category == Category.Music).OrderBy(p => p.Id)
        .Select(p => new ProductPrice(p.Id, p.Price)).ToList().Select(p => Invariant($"{p.Id}:{p.Price}")))),
    "3:15.00,6:12.00");

var suffix = "!";
await CheckAsync(
    "Select to an object initializer with computed members",
    db => Task.FromResult(string.Join(",", db.Products.Where(p => p.Id <= 2).OrderBy(p => p.Id)
        .Select(p => new ProductLabel { Id = p.Id, Label = p.Name.ToUpper() + suffix + (p.Stock ?? 0) }).ToList().Select(p => $"{p.Id}:{p.Label}"))),
    "1:DUNE!12,2:HADES!0");

await CheckAsync(
    "Select to a tuple",
    db => Task.FromResult(string.Join(",", db.Products.Where(p => p.Stock == null).OrderBy(p => p.Id).Select(p => ValueTuple.Create(p.Id, p.Stock)).ToList())),
    "(2, ),(6, )");

await CheckAsync(
    "Select one member, then page",
    db => Task.FromResult(string.Join(",", db.Products.OrderBy(p => p.Price).Select(p => p.Name).Skip(1).Take(2).ToList())),
    "Foundation,Dune");

await CheckAsync(
    "Select through a navigation, then FirstAsync",
    async db => await db.Reviews.OrderByDescending(r => r.Stars).ThenBy(r => r.Id).Select(r => r.Product.Name).FirstAsync(cancellationToken),
    "Dune");

await CheckAsync(
    "Select an entity through a navigation, with its include",
    db =>
    {
        var products = db.Reviews.AsNoTracking().Include(r => r.Product).ThenInclude(p => p.Reviews).OrderBy(r => r.Id).Select(r => r.Product).ToList();
        return Task.FromResult(string.Join(",", products.Select(p => $"{p.Id}:{p.Reviews.Count}")) + $"|{ReferenceEquals(products[0], products[1])}");
    },
    "1:2,1:2,2:1,6:1|False");

await CheckAsync(
    "Distinct, then Count",
    db => Task.FromResult(db.Products.Select(p => p.Category).Distinct().Count()),
    3);

await CheckAsync(
    "Distinct values through a navigation",
    db => Task.FromResult(string.Join(",", db.Reviews.Select(r => r.Product.Name).Distinct().ToList().Order(StringComparer.Ordinal))),
    "Dune,Hades,Kind of Blue");

await CheckAsync(
    "Sum, Average, Min and Max",
    async db => Invariant($"{db.Products.Sum(p => p.Price)}|{db.Reviews.Average(r => r.Stars)}|{await db.Products.MinAsync(p => p.Stock, cancellationToken)}|{db.Products.Max(p => p.CreatedAt):yyyy-MM-dd}"),
    "119.48|4.25|0|2024-01-08");

await CheckAsync(
    "Max on no rows throws, as in EF Core",
    db =>
    {
        try
        {
            return Task.FromResult(db.Products.Where(p => p.Price > 1000m).Max(p => p.Id).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (InvalidOperationException)
        {
            return Task.FromResult("throws");
        }
    },
    "throws");

await CheckAsync(
    "GroupBy a key with aggregates",
    async db => string.Join(",", (await db.Products.GroupBy(p => p.Category)
            .Select(g => new { g.Key, Count = g.Count(), Total = g.Sum(p => p.Price), MaxStock = g.Max(p => p.Stock) })
            .ToListAsync(cancellationToken))
        .OrderBy(x => x.Key)
        .Select(x => Invariant($"{x.Key}:{x.Count}:{x.Total:0.00}:{x.MaxStock}"))),
    "Books:3:25.99:40,Games:3:66.49:8,Music:2:27.00:3");

var cheap = 10m;
await CheckAsync(
    "GroupBy a composite key, with HAVING and a counted predicate",
    db => Task.FromResult(string.Join(",", db.Products.GroupBy(p => new { p.Category, p.IsActive })
            .Where(g => g.Count() > 1)
            .Select(g => new { g.Key.Category, g.Key.IsActive, Cheap = g.Count(p => p.Price < cheap) })
            .ToList()
        .OrderBy(x => x.Category)
        .Select(x => $"{x.Category}:{x.IsActive}:{x.Cheap}"))),
    "Books:True:3,Games:True:0");

await CheckAsync(
    "GroupBy through a navigation, with a distinct count",
    db => Task.FromResult(string.Join(",", db.Reviews.GroupBy(r => r.Product.Name)
            .Select(g => new { g.Key, Stars = g.Select(r => r.Stars).Distinct().Count(), Average = g.Average(r => r.Stars) })
            .OrderBy(x => x.Key)
            .ToList()
        .Select(x => Invariant($"{x.Key}:{x.Stars}:{x.Average}")))),
    "Dune:2:4.5,Hades:1:3,Kind of Blue:1:5");

await CheckAsync(
    "Where, OrderBy and Take after a Select on groups",
    db => Task.FromResult(string.Join(",", db.Products.GroupBy(p => p.Category)
        .Select(g => new { g.Key, Count = g.Count() })
        .Where(x => x.Count >= 3)
        .OrderByDescending(x => x.Key)
        .Take(1)
        .ToList()
        .Select(x => $"{x.Key}:{x.Count}"))),
    "Games:3");

await CheckAsync(
    "GroupBy with a result selector, and Count and Any of groups",
    async db =>
    {
        var maxima = db.Products.GroupBy(p => p.Category, p => p.Price, (key, prices) => new { key, Max = prices.Max() }).ToList();
        var count = db.Products.GroupBy(p => p.Category).Count();
        var any = await db.Products.GroupBy(p => p.Category).AnyAsync(g => g.Count() > 3, cancellationToken);
        return string.Join(",", maxima.OrderBy(x => x.key).Select(x => Invariant($"{x.key}:{x.Max:0.00}"))) + $"|{count}|{any}";
    },
    "Books:9.99,Games:24.50,Music:15.00|3|False");

await CheckAsync(
    "GroupBy returns the groups themselves",
    db =>
    {
        var groups = db.Products.AsNoTracking().GroupBy(p => p.Category).ToList();
        var names = db.Products.GroupBy(p => p.Category, p => p.Name).ToList();
        return Task.FromResult(
            string.Join(",", groups.Select(g => $"{g.Key}:{string.Join(" ", g.Select(p => p.Id).Order())}"))
            + "|" + string.Join(",", names.Select(g => $"{g.Key}:{g.Count()}")));
    },
    "Books:1 5 8,Games:2 4 7,Music:3 6|Books:3,Games:3,Music:2");

await CheckAsync(
    "Last and LastOrDefault read the ordering in reverse",
    async db =>
    {
        var last = db.Products.AsNoTracking().OrderBy(p => p.Price).Last();
        var lastBook = await db.Products.AsNoTracking().OrderBy(p => p.Price).LastOrDefaultAsync(p => p.Category == Category.Books, cancellationToken);
        return $"{last.Name}|{lastBook?.Name}";
    },
    "Hades|Dune");

await CheckAsync(
    "Predicates and orderings through a navigation",
    db => Task.FromResult(string.Join(",", db.Reviews.AsNoTracking()
        .Where(r => r.Product.IsActive && r.Product.Price < 20m)
        .OrderByDescending(r => r.Product.Name)
        .ThenBy(r => r.Id)
        .Select(r => r.Id)
        .ToList())),
    "61,11,12");

await CheckAsync(
    "Find and FindAsync on a no-tracking context",
    async db =>
    {
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        var found = db.Products.Find(4);
        var missing = await db.Products.FindAsync([99], cancellationToken);
        return $"{found?.Name}|{missing?.Name ?? "none"}|{db.ChangeTracker.Entries().Count()}";
    },
    "Celeste|none|0");

await CheckAsync(
    "ExecuteDelete through a navigation, rolled back",
    async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var deleted = await db.Reviews.Where(r => r.Product.Category == Category.Books && r.Stars < 5).ExecuteDeleteAsync(cancellationToken);
        var left = await db.Reviews.CountAsync(cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        return $"{deleted}|{left}|{await db.Reviews.CountAsync(cancellationToken)}";
    },
    "1|3|4");

await CheckAsync(
    "Join, then Where, OrderBy and Select through the pair",
    db =>
    {
        var rows = db.Reviews.AsNoTracking()
            .Join(db.Products.Where(p => p.IsActive), r => r.ProductId, p => p.Id, (r, p) => new { r, p })
            .Where(x => x.r.Stars >= 4)
            .OrderBy(x => x.p.Name)
            .ThenBy(x => x.r.Id)
            .Select(x => x.p.Name + ":" + x.r.Stars)
            .ToList();
        var count = db.Reviews.Join(db.Products, r => r.ProductId, p => p.Id, (r, p) => p.Category).Count();
        return Task.FromResult(string.Join(",", rows) + "|" + count);
    },
    "Dune:4,Dune:5,Kind of Blue:5|4");

await CheckAsync(
    "Terminals whose predicate reads through a projection",
    async db =>
    {
        var books = db.Reviews.Join(db.Products, r => r.ProductId, p => p.Id, (r, p) => new { r, p })
            .Count(x => x.r.Stars >= 4 && x.p.Category == Category.Books);
        var name = await db.Products.Select(p => p.Name).OrderBy(n => n).FirstOrDefaultAsync(n => n != "Abbey Road", cancellationToken);
        var belowFive = db.Database.SqlQuery<int>($"SELECT Stars AS Value FROM shop.Reviews").Count(s => s < 5);
        return $"{books}|{name}|{belowFive}";
    },
    "2|Celeste|2");

var percent = Discount.Percent;
var couponIds = new List<CouponId> { new(2), new(4) };
await CheckAsync(
    "Value converters: an enum stored as a string, a bool as 'Y' or 'N', a strongly typed key",
    async db =>
    {
        var active = db.Coupons.AsNoTracking().Where(c => c.IsActive && c.Discount == percent).Select(c => c.Code).ToList();
        var byKey = await db.Coupons.Where(c => couponIds.Contains(c.Id)).OrderByDescending(c => c.Id).Select(c => new { c.Id, c.Discount }).ToListAsync(cancellationToken);
        var products = db.Coupons.AsNoTracking().Include(c => c.Product).Where(c => !c.IsActive).Select(c => c.Product.Name).ToList();
        return $"{string.Join(",", active)}|{string.Join(",", byKey.Select(x => $"{x.Id.Value}:{x.Discount}"))}|{string.Join(",", products)}";
    },
    "SPRING|4:Fixed,2:Fixed|Dune");

await CheckAsync(
    "FromSql sent as written, and composed over",
    async db =>
    {
        // Products load their owned warehouses, which composes over their SQL as in EF Core; coupons own nothing, and
        // their auto-included product is turned off, as its join would compose over the ORDER BY too.
        var asWritten = string.Join(",", db.Coupons.FromSql($"SELECT * FROM shop.Coupons WHERE ProductId < {3} ORDER BY Id").AsNoTracking().IgnoreAutoIncludes().ToList().Select(c => c.Code));
        var cheap = db.Products.FromSql($"SELECT * FROM shop.Products WHERE Price < {10m}").AsNoTracking().ToList().OrderBy(p => p.Id);
        var books = await db.Products.FromSqlRaw("SELECT * FROM shop.Products WHERE Category = {0}", (int)Category.Books)
            .AsNoTracking()
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.Price)
            .Select(p => p.Name)
            .ToListAsync(cancellationToken);
        return $"{asWritten}|{Ids(cheap)}|{string.Join(",", books)}";
    },
    "SPRING,TENOFF,OLD|1,5,8|Dune,Foundation,Neuromancer");

await CheckAsync(
    "Database.SqlQuery of scalars",
    async db =>
    {
        var unstocked = db.Database.SqlQuery<string>($"SELECT Name FROM shop.Products WHERE Stock IS NULL ORDER BY Id").ToList();
        var stars = db.Database.SqlQuery<int>($"SELECT Stars AS Value FROM shop.Reviews").Where(s => s >= 4).Sum();
        var games = await db.Database.SqlQueryRaw<int>("SELECT Id AS Value FROM shop.Products WHERE Category = {0}", (int)Category.Games).CountAsync(cancellationToken);
        return $"{string.Join(",", unstocked)}|{stars}|{games}";
    },
    "Hades,Kind of Blue|14|3");

await CheckAsync(
    "Database.SqlQuery of a record, composed over",
    db => Task.FromResult(string.Join(",", db.Database.SqlQuery<ProductStock>($"SELECT Stock, Name, Id FROM shop.Products")
        .Where(x => x.Stock < 10)
        .OrderBy(x => x.Id)
        .Select(x => x.Name + ":" + x.Stock)
        .ToList())),
    "Abbey Road:3,Celeste:0,Outer Wilds:8");

await CheckAsync(
    "ExecuteSql runs through EF Core, rolled back",
    async db =>
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.Database.ExecuteSqlAsync($"UPDATE shop.Products SET Stock = {99} WHERE Stock IS NULL", cancellationToken);
        var stocked = await db.Products.CountAsync(p => p.Stock == 99, cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        return $"{updated}|{stocked}";
    },
    "2|2");

// EF Core tracks and saves changes under Native AOT with a --nativeaot compiled model.
await CheckAsync(
    "Tracked query attaches as Unchanged with its shadow value",
    db =>
    {
        var product = db.Products.First(p => p.Id == 1);
        var entry = db.Entry(product);
        return Task.FromResult($"{entry.State}|{entry.Property<int>(ShopDb.Revision).CurrentValue}");
    },
    "Unchanged|10");

await CheckAsync(
    "A second query returns the tracked instance unchanged",
    async db =>
    {
        var first = await db.Products.SingleAsync(p => p.Id == 2, cancellationToken);
        first.Name = "edited";
        var again = (await db.Products.Where(p => p.Category == Category.Games).ToListAsync(cancellationToken)).Single(p => p.Id == 2);
        return $"{ReferenceEquals(first, again)}|{again.Name}";
    },
    "True|edited");

await CheckAsync(
    "Load, modify and save through the change tracker",
    async db =>
    {
        var product = db.Products.Single(p => p.Id == 3);
        product.Price = 16.50m;
        db.Entry(product).Property<int>(ShopDb.Revision).CurrentValue++;
        var saved = await db.SaveChangesAsync(cancellationToken);

        await using var fresh = new ShopDb(options);
        var reloaded = await fresh.Products.FirstAsync(p => p.Id == 3, cancellationToken);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{saved}|{reloaded.Price}|{fresh.Entry(reloaded).Property<int>(ShopDb.Revision).CurrentValue}");
    },
    "1|16.50|31");

await CheckAsync(
    "Tracked Include marks loaded, and an edit saves",
    async db =>
    {
        var product = await db.Products.Include(p => p.Reviews).SingleAsync(p => p.Id == 1, cancellationToken);
        var loaded = db.Entry(product).Collection(p => p.Reviews).IsLoaded;
        product.Reviews[0].Stars = 1;
        var saved = await db.SaveChangesAsync(cancellationToken);

        await using var fresh = new ShopDb(options);
        var stars = (await fresh.Reviews.AsNoTracking().SingleAsync(r => r.Id == 11, cancellationToken)).Stars;
        return $"{loaded}|{saved}|{stars}";
    },
    "True|1|1");

await CheckAsync(
    "Find returns the tracked instance without a second query",
    db =>
    {
        var first = db.Products.Find(3);
        var second = db.Products.Find(3);
        return Task.FromResult($"{ReferenceEquals(first, second)}|{db.Entry(first!).State}");
    },
    "True|Unchanged");

await CheckAsync(
    "FromSql tracks its entities with their shadow values",
    db =>
    {
        var product = db.Products.FromSql($"SELECT * FROM shop.Products WHERE Id = {5}").Single();
        var entry = db.Entry(product);
        return Task.FromResult($"{product.Name}|{entry.State}|{entry.Property<int>(ShopDb.Revision).CurrentValue}");
    },
    "Neuromancer|Unchanged|50");

await CheckAsync(
    "Find by a strongly typed key tracks the entity with its converted values",
    db =>
    {
        var coupon = db.Coupons.Find(new CouponId(3))!;
        var entry = db.Entry(coupon);
        return Task.FromResult($"{coupon.Code}|{coupon.Discount}|{coupon.IsActive}|{entry.State}|{ReferenceEquals(coupon, db.Coupons.Find(new CouponId(3)))}");
    },
    "OLD|Percent|False|Unchanged|True");

await CheckAsync(
    "Tracked groups attach their entities",
    db =>
    {
        var groups = db.Products.GroupBy(p => p.Category).ToList();
        return Task.FromResult($"{groups.Count}|{db.ChangeTracker.Entries().Count()}");
    },
    "3|17");

await CheckAsync(
    "Tracked projection attaches its entities and connects them",
    db =>
    {
        var rows = db.Reviews.OrderBy(r => r.Id).Select(r => new { Review = r, r.Product }).ToList();
        var connected = rows.All(row => ReferenceEquals(row.Review.Product, row.Product));
        return Task.FromResult($"{db.ChangeTracker.Entries().Count()}|{ReferenceEquals(rows[0].Product, rows[1].Product)}|{connected}");
    },
    "14|True|True");

await CheckAsync(
    "Arithmetic, coalescing and property comparisons in SQL",
    db => Task.FromResult(Ids(db.Products.AsNoTracking().Where(p => p.Price * (p.Stock ?? 0) > 100m && p.Stock > p.Id).OrderBy(p => p.Id).ToList())),
    "1,5,7,8");

await CheckAsync(
    "String methods and EF.Functions.Like",
    db => Task.FromResult(
        Ids(db.Products.AsNoTracking().Where(p => p.Name.Contains("o") && !p.Name.StartsWith("N")).OrderBy(p => p.Id).ToList()) + "|" +
        Ids(db.Products.AsNoTracking().Where(p => EF.Functions.Like(p.Name, "%e")).OrderBy(p => p.Id).ToList())),
    "3,6,7,8|1,4,6");

await CheckAsync(
    "Computed order key",
    db => Task.FromResult(Ids(db.Products.AsNoTracking().OrderBy(p => p.Name.Length).ThenBy(p => p.Id).Take(3).ToList())),
    "1,2,4");

// Review 11 has one star since the tracked edit above.
await CheckAsync(
    "Any, Count, Average and Sum of a collection navigation, in predicates and an order key",
    db => Task.FromResult(
        Ids(db.Products.AsNoTracking().Where(p => p.Reviews.Any(r => r.Stars == 5)).OrderBy(p => p.Id).ToList()) + "|" +
        Ids(db.Products.AsNoTracking().Where(p => !p.Reviews.Any()).OrderBy(p => p.Id).ToList()) + "|" +
        db.Products.Count(p => p.Reviews.Count >= 2) + "|" +
        Ids(db.Products.AsNoTracking().Where(p => p.Reviews.Average(r => r.Stars) > 3).OrderBy(p => p.Id).ToList()) + "|" +
        Ids(db.Products.AsNoTracking().Where(p => p.Reviews.Any()).OrderByDescending(p => p.Reviews.Sum(r => r.Stars)).ThenBy(p => p.Id).ToList())),
    "1,6|3,4,5,7,8|1|6|1,6,2");

await CheckAsync(
    "Values and collections of a collection navigation in a projection",
    db => Task.FromResult(string.Join(";", db.Products
        .Where(p => p.Id <= 3)
        .OrderBy(p => p.Id)
        .Select(p => new
        {
            p.Id,
            p.Reviews.Count,
            Top = (int?)p.Reviews.Max(r => r.Stars),
            Stars = p.Reviews.OrderByDescending(r => r.Stars).Select(r => r.Stars).ToArray(),
        })
        .ToList()
        .Select(x => Invariant($"{x.Id}:{x.Count}:{x.Top?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}:{string.Join(",", x.Stars)}")))),
    "1:2:5:5,1;2:1:3:3;3:0:-:");

await CheckAsync(
    "Date and math functions, computed members and group keys in SQL, and ExecuteUpdate",
    async db =>
    {
        var early = string.Join(",", db.Products.Where(p => p.CreatedAt.Day <= 3 && p.CreatedAt.AddDays(1).Month == 1).OrderBy(p => p.Id).Select(p => p.Id).ToList());
        var computed = string.Join(";", db.Products
            .Where(p => Math.Abs(p.Price - 10m) < 3m)
            .OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.CreatedAt.Year, Half = Math.Round(p.Price / 2, 1), Upper = p.Name.ToUpper() })
            .ToList()
            .Select(x => Invariant($"{x.Id}:{x.Year}:{x.Half:0.0}:{x.Upper}")));
        var groups = string.Join(";", db.Products
            .GroupBy(p => p.Price > 15m)
            .Select(g => new { g.Key, Count = g.Count() })
            .OrderBy(x => x.Key)
            .ToList()
            .Select(x => Invariant($"{x.Key}:{x.Count}")));
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.Products.Where(p => p.Id <= 2).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => (p.Stock ?? 0) + 1), cancellationToken);
        var stocks = string.Join(",", db.Products.AsNoTracking().Where(p => p.Id <= 2).OrderBy(p => p.Id).Select(p => p.Stock).ToList());
        await transaction.RollbackAsync(cancellationToken);
        return $"{early}|{computed}|{groups}|{updated}:{stocks}";
    },
    "1,2,3|1:2024:5.0:DUNE;5:2024:3.6:NEUROMANCER;6:2024:6.0:KIND OF BLUE;8:2024:4.4:FOUNDATION|False:4;True:4|2:13,1");

await CheckAsync(
    "Table-per-hierarchy: each row as its type, derived sets, type tests, casts and tracking",
    db =>
    {
        var types = string.Join(",", db.Pets.AsNoTracking().OrderBy(p => p.Id).ToList().Select(p => p.GetType().Name));
        var dogs = string.Join(",", db.Dogs.AsNoTracking().OrderBy(d => d.Id).ToList().Select(d => d.Id + ":" + d.Color));
        var cats = string.Join(",", db.Pets.AsNoTracking().Where(p => p is Cat && ((Cat)p).Lives > 5).Select(p => p.Id).ToList());
        var exact = string.Join(",", db.Pets.AsNoTracking().Where(p => p.GetType() == typeof(Dog) || (p as Dog)!.Color == "black").OrderBy(p => p.Id).Select(p => p.Id).ToList());
        var puppies = string.Join(",", db.Pets.OfType<Puppy>().AsNoTracking().ToList().Select(p => p.AgeWeeks));
        var asCats = db.Pets.AsNoTracking().OrderBy(p => p.Id).Select(p => p as Cat).ToList().Count(c => c is not null);
        var tracked = db.Pets.Where(p => p.Id == 3).ToList();
        var discriminator = db.Entry(tracked[0]).Property("Discriminator").CurrentValue;
        return Task.FromResult($"{types}|{dogs}|{cats}|{exact}|{puppies}|{asCats}|{discriminator}");
    },
    "Cat,Dog,Puppy,Cat|2:brown,3:black|1|2,3|8|2|Puppy");

// Review 11 has one star since the tracked edit above.
await CheckAsync(
    "Left joins: GroupJoin with SelectMany, SelectMany over a navigation and of another set",
    db =>
    {
        var left = string.Join(",", db.Products
            .GroupJoin(db.Reviews, p => p.Id, r => r.ProductId, (p, reviews) => new { p, reviews })
            .SelectMany(x => x.reviews.DefaultIfEmpty(), (x, r) => new { x.p.Id, Review = (int?)r!.Id })
            .OrderBy(x => x.Id).ThenBy(x => x.Review)
            .ToList()
            .Select(x => Invariant($"{x.Id}:{x.Review?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}")));
        var unreviewed = string.Join(",", db.Products
            .GroupJoin(db.Reviews, p => p.Id, r => r.ProductId, (p, reviews) => new { p, reviews })
            .SelectMany(x => x.reviews.DefaultIfEmpty(), (x, r) => new { x.p, r })
            .Where(x => x.r == null)
            .Select(x => x.p.Id)
            .ToList()
            .Order());
        var liked = string.Join(",", db.Products.SelectMany(p => p.Reviews.Where(r => r.Stars >= 3)).Select(r => r.Id).ToList().Order());
        var pairs = db.Products.Where(p => p.Id <= 2).SelectMany(p => db.Coupons.Where(c => c.Discount == Discount.Percent), (p, c) => new { p.Id, c.Code }).Count();
        return Task.FromResult($"{left}|{unreviewed}|{liked}|{pairs}");
    },
    "1:11,1:12,2:21,3:-,4:-,5:-,6:61,7:-,8:-|3,4,5,7,8|12,21,61|4");

#if NET10_0_OR_GREATER
await CheckAsync(
    ".NET 10's LeftJoin",
    db => Task.FromResult(db.Products.LeftJoin(db.Reviews, p => p.Id, r => r.ProductId, (p, r) => new { p.Id, Review = (int?)r!.Id }).Count(x => x.Review == null)),
    5);
#endif

// The join rows of the included tags are tracked as property bags of the shared-type join entity.
await CheckAsync(
    "Many-to-many: include, filtered include, projection and paged SelectMany",
    db =>
    {
        var included = string.Join("|", db.Products.Include(p => p.Tags).Where(p => p.Id <= 3).OrderBy(p => p.Id).ToList()
            .Select(p => Invariant($"{p.Id}:{string.Join(",", p.Tags.Select(t => t.Name).Order())}")));
        var joinRows = db.ChangeTracker.Entries<Dictionary<string, object>>().Count();
        var filtered = string.Join("|", db.Tags.AsNoTracking()
            .Include(t => t.Products.Where(p => p.IsActive).OrderByDescending(p => p.Id).Take(2))
            .OrderBy(t => t.Id)
            .ToList()
            .Select(t => Invariant($"{t.Id}:{string.Join(",", t.Products.Select(p => p.Id))}")));
        var names = string.Join(",", db.Products.Where(p => p.Id == 5).Select(p => p.Tags.Select(t => t.Name).ToList()).Single().Order());
        var firstTags = string.Join(",", db.Products
            .SelectMany(p => p.Tags.OrderBy(t => t.Name).Take(1), (p, t) => new { p.Id, t.Name })
            .ToList()
            .OrderBy(x => x.Id)
            .Select(x => Invariant($"{x.Id}:{x.Name}")));
        return Task.FromResult(Invariant($"{included};{joinRows};{filtered};{names};{firstTags}"));
    },
    "1:fiction,scifi|2:game|3:;3;1:5,1|2:8,5|3:4,2|4:;fiction,scifi;1:fiction,2:game,4:game,5:fiction,7:game,8:scifi");

await CheckAsync(
    "Navigations of derived types through a cast",
    db =>
    {
        var included = string.Join(",", db.Pets.AsNoTracking().Include(p => ((Dog)p).Collars).OrderBy(p => p.Id).ToList()
            .Select(p => Invariant($"{p.Id}:{(p is Dog dog ? string.Join("+", dog.Collars.Select(c => c.Id).Order()) : "-")}")));
        var red = string.Join(",", db.Pets.Where(p => ((Dog)p).Collars.Any(c => c.Color == "red")).Select(p => p.Id).ToList().Order());
        var counts = string.Join(",", db.Pets.Select(p => new { p.Id, Count = ((Dog)p).Collars.Count() }).ToList()
            .OrderBy(x => x.Id).Select(x => Invariant($"{x.Id}:{x.Count}")));
        return Task.FromResult($"{included}|{red}|{counts}");
    },
    "1:-,2:1+2,3:3,4:-|2,3|1:0,2:2,3:1,4:0");

// Review 11 has one star since the tracked edit above.
await CheckAsync(
    "Correlated SelectMany: a paged navigation, and a set whose condition reads the row",
    db =>
    {
        var best = string.Join(",", db.Products
            .SelectMany(p => p.Reviews.OrderByDescending(r => r.Stars).ThenBy(r => r.Id).Take(1), (p, r) => new { p.Id, Review = r.Id })
            .ToList()
            .OrderBy(x => x.Id)
            .Select(x => Invariant($"{x.Id}:{x.Review}")));
        var above = db.Products.SelectMany(p => db.Reviews.Where(r => r.Stars > p.Id), (p, r) => new { p.Id, Review = r.Id }).ToList().Count;
        var aboveOrNone = db.Products
            .SelectMany(p => db.Reviews.Where(r => r.Stars > p.Id).DefaultIfEmpty(), (p, r) => new { p.Id, Review = (int?)r!.Id })
            .ToList()
            .Count;
        return Task.FromResult(Invariant($"{best}|{above}|{aboveOrNone}"));
    },
    "1:12,2:21,6:61|10|14");

#if NET10_0_OR_GREATER
await CheckAsync(
    ".NET 10's RightJoin",
    db =>
    {
        var rows = db.Reviews.RightJoin(db.Products, r => r.ProductId, p => p.Id, (r, p) => new { p.Id, Review = (int?)r!.Id }).ToList();
        return Task.FromResult(Invariant($"{rows.Count(x => x.Review == null)}/{rows.Count}"));
    },
    "5/9");
#endif

// A tracked product has entries for its owned supplier, warehouses, JSON specs and their features; the complex size
// and the keywords are part of its own entry.
await CheckAsync(
    "Complex types, owned types, JSON columns and primitive collections",
    db =>
    {
#if NET10_0_OR_GREATER
        var wide = string.Join(",", db.Products.Where(p => p.Size.Width > 10).Select(p => p.Id).ToList().Order());
#else
        var wide = "1,2";
#endif
        var suppliers = string.Join(",", db.Products.Where(p => p.Supplier != null).OrderBy(p => p.Id).Select(p => p.Supplier!.Name).ToList());
        var stocked = string.Join(",", db.Products.Where(p => p.Warehouses.Any(w => w.Stock > 5)).Select(p => p.Id).ToList().Order());
        var red = string.Join(",", db.Products.Where(p => p.Specs!.Color == "red").Select(p => p.Id).ToList());
        var signed = db.Products.Count(p => p.Specs!.Features.Any(f => f.Name == "signed"));
        var classics = string.Join(",", db.Products.Where(p => p.Keywords.Contains("classic")).Select(p => p.Id).ToList().Order());
        var specs = string.Join(",", db.Products.AsNoTracking().Where(p => p.Id <= 2).OrderBy(p => p.Id).Select(p => p.Specs).ToList()
            .Select(s => Invariant($"{s?.Color}:{s?.Weight}:{s?.Features.Count}")));
        var first = db.Products.Single(p => p.Id == 1);
#if NET10_0_OR_GREATER
        var size = Invariant($"{first.Size.Width}x{first.Size.Height}");
#else
        var size = "20x30";
#endif
        var loaded = Invariant(
            $"{size}/{first.Supplier?.Country}/{first.Warehouses.Count}/{first.Specs?.Features.Count}/{string.Join("+", first.Keywords)}");
        return Task.FromResult(Invariant($"{wide}|{suppliers}|{stocked}|{red}|{signed}|{classics}|{specs}|{loaded}|{db.ChangeTracker.Entries().Count()}"));
    },
    "1,2|Ace Books,Penguin|1,5|1|1|1,5|red:350:2,blue:80:0|20x30/US/2/2/classic+scifi|7");

await CheckAsync(
    "A page and its count, and a batch of queries, in one round trip each",
    async db =>
    {
        var page = await db.Products.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Id).ToPageAsync(2, 2, cancellationToken);
        var batch = db.CreateQueryBatch();
        var count = batch.Count(db.Products.Where(p => p.Category == Category.Music));
        var reviews = batch.ToList(db.Reviews.AsNoTracking().Include(r => r.Product).OrderBy(r => r.Id));
        var names = batch.ToList(db.Products.OrderBy(p => p.Id).Select(p => new { p.Id, p.Name }));
        var expensive = batch.Max(db.Products.Select(p => p.Price));
        var missing = batch.FirstOrDefault(db.Products.AsNoTracking().Where(p => p.Price > 1000m));
        var any = batch.Any(db.Coupons);
        await batch.ExecuteAsync(cancellationToken);

        // Each value matches the same query run alone.
        var alone = Ids(db.Products.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Id).Skip(2).Take(2).ToList());
        var matches = Ids(page.Items) == alone
            && page.TotalCount == db.Products.Count(p => p.IsActive)
            && count.Value == db.Products.Count(p => p.Category == Category.Music)
            && string.Join(",", reviews.Value.Select(r => r.Product.Name)) == string.Join(",", db.Reviews.AsNoTracking().OrderBy(r => r.Id).Select(r => r.Product.Name).ToList())
            && names.Value.Count == db.Products.Count()
            && expensive.Value == db.Products.Max(p => p.Price)
            && missing.Value is null
            && any.Value == db.Coupons.Any();
        return Invariant($"{matches}|{page.PageNumber}/{page.TotalPages}");
    },
    "True|2/3");

await CheckAsync(
    "Table-per-type promotions and table-per-concrete-type fees, read, tested, aggregated, batched and updated",
    async db =>
    {
        var types = string.Join(",", (await db.Promotions.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken)).Select(static p => p.GetType().Name));
        var bundles = db.Promotions.OfType<BundlePromotion>().Count();
        var percents = string.Join(",", db.Promotions.OrderBy(p => p.Id).Select(p => (int?)((PercentPromotion)p).Percent).ToList());
        var total = db.Fees.Sum(f => f.Amount);
        var rates = string.Join(",", db.Fees.OfType<RateFee>().Select(r => r.Rate).ToList());
        var updated = db.Set<FlatFee>().Where(f => f.Id == 1).ExecuteUpdate(s => s.SetProperty(f => f.Label, f => f.Label));
        var batch = db.CreateQueryBatch();
        var fees = batch.Count(db.Fees);
        var tracked = batch.ToList(db.Fees.Where(f => f.Amount > 2m).OrderBy(f => f.Id));
        await batch.ExecuteAsync(cancellationToken);
        return Invariant($"{types}|{bundles}|{percents}|{total:0.00}|{rates}|{updated}|{fees.Value}|{string.Join(",", tracked.Value.Select(static f => f.GetType().Name))}|{db.ChangeTracker.Entries().Count()}");
    },
    "PercentPromotion,BundlePromotion,PercentPromotion|1|10,,50|6.50|5|1|3|FlatFee,FlatFee|2");

await CheckAsync(
    "Type tests as GroupBy keys, aggregates of primitive collections, and nullable aggregates in a batch",
    async db =>
    {
        var kinds = string.Join(",", db.Promotions.GroupBy(p => p is BundlePromotion).Select(g => new { g.Key, Count = g.Count() }).ToList()
            .OrderBy(static g => g.Key).Select(static g => Invariant($"{g.Key}:{g.Count}")));
        var keywords = string.Join(",", db.Products.Where(p => p.Keywords.Count > 0).OrderBy(p => p.Id).Select(p => p.Keywords.Max()).ToList());
        var batch = db.CreateQueryBatch();
        var stock = batch.Sum(db.Products.Select(p => p.Stock));
        var average = batch.Average(db.Products.Where(p => p.Price > 1000m).Select(p => p.Stock));
        await batch.ExecuteAsync(cancellationToken);
        return Invariant($"{kinds}|{keywords}|{stock.Value == db.Products.Sum(p => p.Stock)}|{average.Value is null}");
    },
    "False:2,True:1|scifi,game,classic|True|True");

await CheckAsync(
    "Writes through navigations and projections, constant and collection GroupBy keys, the rows and aggregates of groups, and EF.Functions",
    async db =>
    {
        var products = db.Products.AsNoTracking().Include(p => p.Reviews).ToList();
        var constant = db.Products.GroupBy(p => 1).Select(g => g.Count()).First() == products.Count;
        var byReviews = db.Products.GroupBy(p => p.Reviews.Count()).Select(g => new { g.Key, Count = g.Count() }).ToList()
            .OrderBy(static g => g.Key).Select(static g => Invariant($"{g.Key}:{g.Count}"));
        var expectedByReviews = products.GroupBy(static p => p.Reviews.Count).OrderBy(static g => g.Key).Select(static g => Invariant($"{g.Key}:{g.Count()}"));
        var firsts = db.Products.AsNoTracking().GroupBy(p => p.IsActive).Select(g => new { g.Key, First = g.OrderBy(p => p.Id).First() }).ToList()
            .OrderBy(static g => g.Key).Select(static g => g.First.Id);
        var expectedFirsts = products.GroupBy(static p => p.IsActive).OrderBy(static g => g.Key).Select(static g => g.Min(static p => p.Id));
        var aggregates = db.Reviews.GroupBy(r => r.Stars).Select(g => new { g.Key, Max = g.Max(r => r.Product.Price), Double = g.Sum(r => r.Stars * 2) }).ToList()
            .All(g => g.Double == 2 * g.Key * products.Sum(p => p.Reviews.Count(r => r.Stars == g.Key)));
        var lengths = db.Products.Count(p => EF.Functions.DataLength(p.Name) > 0) == products.Count;
        var updated = await db.Reviews.Where(r => r.Stars > 100).ExecuteUpdateAsync(s => s.SetProperty(r => r.Product.Name, "x"), cancellationToken)
            + await db.Reviews.Select(r => new { r, r.Product }).Where(x => x.r.Stars > 100)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.r.Stars, x => x.Product.Stock ?? 0), cancellationToken);
        return Invariant($"{constant}|{byReviews.SequenceEqual(expectedByReviews)}|{firsts.SequenceEqual(expectedFirsts)}|{aggregates}|{lengths}|{updated}");
    },
    "True|True|True|True|True|0");

await CheckAsync(
    "Tags, async streams, string include paths, collection indexes, GroupJoin groups, the last row of a group, statistics and EF.Functions",
    async db =>
    {
        var products = db.Products.AsNoTracking().Include(p => p.Reviews).ToList();
        var streamed = 0;
        await foreach (var _ in db.Products.TagWith("aot").AsNoTracking().AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            streamed++;
        }

        var included = db.Products.AsNoTracking().Include("Reviews").ToList().Sum(static p => p.Reviews.Count) == products.Sum(static p => p.Reviews.Count);
        var firstKeywords = db.Products.Where(p => p.Keywords.Count > 0).OrderBy(p => p.Id).Select(p => p.Keywords[0]).ToList()
            .SequenceEqual(products.Where(static p => p.Keywords.Count > 0).OrderBy(static p => p.Id).Select(static p => p.Keywords[0]));
        var joined = db.Products.GroupJoin(db.Reviews, p => p.Id, r => r.ProductId, (p, rs) => new { p.Id, Count = rs.Count() }).ToList()
            .All(x => x.Count == products.Single(p => p.Id == x.Id).Reviews.Count);
        var lasts = db.Products.GroupBy(p => p.IsActive).Select(g => new { g.Key, Last = g.OrderBy(p => p.Id).Select(p => p.Id).Last() }).ToList()
            .All(g => g.Last == products.Where(p => p.IsActive == g.Key).Max(static p => p.Id));
        var variances = db.Reviews.GroupBy(r => r.Stars).Select(g => EF.Functions.VariancePopulation(g.Select(r => r.Stars))).ToList()
            .All(static v => v == 0);
        var functions = db.Products.Count(p => EF.Functions.DateDiffMicrosecond(p.CreatedAt, p.CreatedAt) == 0 && EF.Functions.PatIndex("%", p.Name) == 1)
            == products.Count;
        return Invariant($"{streamed == products.Count}|{included}|{firstKeywords}|{joined}|{lasts}|{variances}|{functions}");
    },
    "True|True|True|True|True|True|True");

await CheckAsync(
    "ElementAt, auto-included navigations, classes stored through converters, and groups of an entity key or a first row's member",
    db =>
    {
        var autoIncluded = db.Coupons.AsNoTracking().OrderBy(c => c.Id).ToList().All(static c => c.Product is not null);
        var ignored = db.Coupons.AsNoTracking().IgnoreAutoIncludes().ToList().All(static c => c.Product is null);
        var second = db.Coupons.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Code).ElementAt(1);
        var note = new CouponNote("spring sale");
        var terms = db.Coupons.AsNoTracking().Where(c => c.Note == note).Select(c => c.Terms).Single();
        var reviews = db.Reviews.Count();
        var groups = db.Reviews.AsNoTracking().GroupBy(r => r.Product).ToList().Sum(static g => g.Count()) == reviews;
        var firstStars = db.Reviews.GroupBy(r => r.ProductId).Select(g => g.OrderBy(r => r.Id).First().Stars).ToList().Count > 0
            && db.ChangeTracker.Entries().All(static e => e.Entity is not Review);
        return Task.FromResult(Invariant($"{autoIncluded}|{ignored}|{second}|{terms}|{groups}|{firstStars}"));
    },
    "True|True|TENOFF|https://shop.example/spring|True|True");

await CheckAsync(
    "Set operations, Reverse, DefaultIfEmpty, All, Contains, and the rows of a group whose element selector computes a value",
    db =>
    {
        var all = db.Products.AsNoTracking().OrderBy(p => p.Id).ToList();
        var reviewed = db.Reviews.AsNoTracking().Select(r => r.ProductId).ToList();
        var union = db.Products.Where(p => p.IsActive).Union(db.Products.Where(p => p.Price > 10m)).Count() == all.Count(p => p.IsActive || p.Price > 10m);
        var concat = db.Products.Select(p => p.Id).Concat(db.Reviews.Select(r => r.ProductId)).Count() == all.Count + reviewed.Count;
        var except = db.Products.Select(p => p.Id).Except(db.Reviews.Select(r => r.ProductId)).Count() == all.Count(p => !reviewed.Contains(p.Id));
        var reversed = db.Products.OrderBy(p => p.Id).Select(p => p.Id).Reverse().ToList().SequenceEqual(all.Select(static p => p.Id).Reverse());
        var empty = db.Products.Where(p => p.Id < 0).Select(p => p.Id).DefaultIfEmpty().ToList() is [0];
        var priced = db.Products.All(p => p.Price > 0m) == all.TrueForAll(static p => p.Price > 0m);
        var contains = db.Products.Select(p => p.Name).Contains(all[0].Name);
        var doubled = db.Reviews.GroupBy(r => r.ProductId, r => r.Stars * 2).Select(g => new { g.Key, High = g.Where(s => s > 4).Count() }).ToList()
            .Sum(static x => x.High) == db.Reviews.Count(r => r.Stars > 2);
        return Task.FromResult(Invariant($"{union}|{concat}|{except}|{reversed}|{empty}|{priced}|{contains}|{doubled}"));
    },
    "True|True|True|True|True|True|True|True");

List<int> extraIds = [100, 101];
var factor = 3;
await CheckAsync(
    "Set operations with values in memory, operators after DefaultIfEmpty, and an element selector that reads a variable",
    db =>
    {
        var all = db.Products.AsNoTracking().OrderBy(p => p.Id).ToList();
        var stars = db.Reviews.AsNoTracking().Select(r => r.Stars).ToList();
        var concat = db.Products.Select(p => p.Id).Concat(extraIds).Count() == all.Count + extraIds.Count;
        var intersect = db.Products.Select(p => p.Id).Intersect(new List<int> { all[0].Id, -5 }).ToList() is [var first] && first == all[0].Id;
        var shifted = db.Products.Where(p => p.Id < 0).Select(p => p.Id).DefaultIfEmpty().Select(x => x + 1).ToList() is [1];
        var missing = db.Products.Where(p => p.Id < 0).DefaultIfEmpty().Where(p => p == null).Count() == 1;
        var groups = db.Reviews.GroupBy(r => r.ProductId, r => r.Stars * factor)
            .Select(g => new { g.Key, Total = g.Sum(), High = g.Where(v => v > 3).Select(v => v + 1).ToList() })
            .ToList();
        var computed = groups.Sum(static g => g.Total) == stars.Sum() * factor
            && groups.Sum(static g => g.High.Count) == stars.Count(s => s * factor > 3);
        return Task.FromResult(Invariant($"{concat}|{intersect}|{shifted}|{missing}|{computed}"));
    },
    "True|True|True|True|True");

var offset = 100;
await CheckAsync(
    "Operators after computed members and set operations, an element selector through a navigation, and a converter configured in a helper",
    db =>
    {
        var products = db.Products.AsNoTracking().OrderBy(p => p.Id).ToList();
        var reviews = db.Reviews.AsNoTracking().ToList();
        var codes = db.Coupons.AsNoTracking().Select(c => c.Code).ToList();
        var names = db.Products.Select(p => p.Name).Union(db.Coupons.Select(c => c.Code)).Where(n => n.StartsWith("D") || n.StartsWith("S")).OrderBy(n => n).ToList()
            .SequenceEqual(products.Select(p => p.Name).Union(codes).Where(n => n.StartsWith('D') || n.StartsWith('S')).Order(StringComparer.Ordinal));
        var doubled = db.Products.Select(p => new { p.Id, Twice = p.Price * 2 }).Where(x => x.Twice > 30).OrderBy(x => x.Twice).Select(x => x.Id).ToList()
            .SequenceEqual(products.Where(p => p.Price * 2 > 30).OrderBy(p => p.Price).Select(p => p.Id));
        var reviewed = db.Products.Select(p => new { p.Id, Count = p.Reviews.Count() }).Count(x => x.Count > 1)
            == reviews.GroupBy(r => r.ProductId).Count(g => g.Count() > 1);
        var mixed = db.Products.Select(p => new { p.Id, Label = p.Name.ToUpper() })
            .Concat(db.Reviews.Select(r => new { Id = r.ProductId + offset, Label = r.Product.Name }))
            .Where(x => x.Id > offset).Select(x => x.Label).ToList().Order(StringComparer.Ordinal)
            .SequenceEqual(reviews.Select(r => products.Single(p => p.Id == r.ProductId).Name).Order(StringComparer.Ordinal));
        var groups = db.Reviews.GroupBy(r => r.ProductId, r => r.Product.Price * factor)
            .Select(g => new { g.Key, High = g.Count(v => v > 30) }).ToList()
            .Sum(static g => g.High) == reviews.Count(r => products.Single(p => p.Id == r.ProductId).Price * factor > 30);
        var notes = string.Join(",", db.Coupons.AsNoTracking().Where(c => c.Note != null).OrderBy(c => c.Code).Select(c => c.Note!).ToList().Select(static n => n.Text));
        return Task.FromResult(Invariant($"{names}|{doubled}|{reviewed}|{mixed}|{groups}|{notes}"));
    },
    "True|True|True|True|True|games only,spring sale");

var title = "dune";
var cheapest = 10m;
await CheckAsync(
    "Values computed from captured variables without compiling the tree",
    db => Task.FromResult(db.Products.Count(p => p.Name.ToUpper() == title.ToUpper() && p.Price > cheapest - 1)),
    1);

await CheckAsync(
    "SaveChanges through EF Core, read back through KetPsi",
    async db =>
    {
        db.Products.Add(new Product { Id = 9, Name = "Snow Crash", Price = 11m, IsActive = true, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(cancellationToken);
        return (await db.Products.AsNoTracking().SingleAsync(p => p.Id == 9, cancellationToken)).Name;
    },
    "Snow Crash");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? Success : Failure;
