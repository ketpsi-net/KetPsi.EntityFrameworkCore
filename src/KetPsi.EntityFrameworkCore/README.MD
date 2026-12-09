# KetPsi.EntityFrameworkCore

[![NuGet](https://img.shields.io/nuget/v/KetPsi.EntityFrameworkCore.svg)](https://www.nuget.org/packages/KetPsi.EntityFrameworkCore/)
[![.NET](https://img.shields.io/badge/.NET-8.0%20%7C%209.0%20%7C%2010.0-purple.svg?style=flat-square)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square)](LICENSE)

**Plain EF Core LINQ that runs under Native AOT.**

A Roslyn source generator finds every EF Core query in your code, translates it to SQL at build time and intercepts
the call. At runtime the query runs on the DbContext's own connection with a generated reader: no expression trees,
no runtime query compilation, nothing that trimming or Native AOT can break.

```csharp
var page = await db.Blogs
    .Where(b => b.IsActive && b.Rating >= minimum)
    .OrderBy(b => b.Name)
    .Skip(20).Take(10)
    .ToListAsync(ct);
```

That is the whole API: you keep writing EF Core LINQ, in method syntax. The only additions are `WhereIf`, and
`ToPageAsync` and query batches, which run several queries in one round trip. Query syntax
(`from b in db.Blogs where ... select ...`) is a build error (KP1009), because interceptors cannot replace the calls
the compiler makes for it.

> **Preview.** Filtering, ordering, paging, tracking, `Include`/`ThenInclude`, projection (`Select`), `Distinct`,
> aggregates, `GroupBy`, `Join` and the common terminals work today. Anything not supported yet is a
> **build error** with a `KP` diagnostic, never a silent fallback to EF Core's runtime pipeline. Apps that don't
> publish with Native AOT can opt in to let EF Core run those queries instead, each one reported as a warning.

## Install

```bash
dotnet add package KetPsi.EntityFrameworkCore.SqlServer --prerelease
```

The SQL Server package brings in `KetPsi.EntityFrameworkCore`, which contains the runtime, the source generator and the
MSBuild settings that enable its interceptors. Building needs the .NET 9 SDK (9.0.100) or later. It
targets `net9.0`, `net10.0` and `net11.0` with EF Core 9, 10 and 11; EF Core 8 is not supported.

## What is supported

| Area | Supported |
|------|-----------|
| Sources | `db.Blogs`, `db.Set<Blog>()`, and queries composed across statements (`IQueryable<Blog> q = db.Blogs; ...`) |
| Filtering | `Where`, `WhereIf(condition, predicate)`, on properties of the entity and of reference navigations (`p => p.Blog.Name == name`, `p => p.Blog != null`), and on values computed from them (`p => p.Price * p.Quantity > p.Budget`) |
| Ordering | `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending` on a property of the entity or of a reference navigation, or a value computed from them (`p => p.Price * p.Quantity`) |
| Paging | `Skip`, `Take`, in any order and combination, as EF Core translates them |
| Tracking | `AsTracking()`, `AsTracking(behavior)`, `AsNoTracking()`, `AsNoTrackingWithIdentityResolution()`, and the context's `QueryTrackingBehavior` |
| Query filters | Model query filters always apply, reading through reference navigations (`p => !p.Blog.IsDeleted`) and collections (`c => c.Members.Any(m => m.IsActive)`) too; `IgnoreQueryFilters()` (and, on EF Core 10 and later, `IgnoreQueryFilters(["name"])`) |
| Related data | `Include(x => x.Navigation)`, chains (`Include(x => x.A.B)`), string paths (`Include("A.B")`), `ThenInclude(x => x.Navigation)`, navigations configured with `AutoInclude()` and `IgnoreAutoIncludes()`; `AsSplitQuery()` and `AsSingleQuery()` are accepted |
| Tags and streams | `TagWith` and `TagWithCallSite` as SQL comments before the statement; `AsAsyncEnumerable()` for `await foreach` |
| Projection | `Select` to anonymous types, records and constructors, object initializers, `ValueTuple.Create` or one member, reading properties, reference navigations and entities, with computed members; then `Skip`, `Take`, `Distinct`, aggregates and terminals |
| Distinct | `Distinct()` on entities and on projections without computed members |
| Aggregates | `Sum`, `Average`, `Min`, `Max` and their `Async` versions, over one property (through reference navigations too) or a projection of one property |
| Joins | `Join` of a filtered `DbSet` on properties or anonymous types of them, with a result selector; then `Where`, `OrderBy`, `Select` and further joins through its result, paging and terminals |
| Grouping | `GroupBy` on properties, ones through reference navigations, entities, complex types, computed values, or an anonymous type of them, with an element or result selector too; then `Where`, `OrderBy`/`ThenBy`, a `Select` of keys, aggregates and the groups' rows, `Count`, `LongCount`, `Any`, `ToList` and `ToArray` on the groups |
| Raw SQL | `FromSql`, `FromSqlInterpolated` and `FromSqlRaw` on a set, sent as written or composed over with any operator; `Database.SqlQuery<T>` and `SqlQueryRaw<T>` for scalars and unmapped classes and records |
| Views and SQL | Entities mapped with `ToView`, `ToSqlQuery` or a parameterless `ToFunction`, keyless or not, read from them as EF Core reads them; table-valued functions with parameters through their `FromExpression` method on the context (`db.GadgetsOver(5).Where(...)`) |
| Bulk delete | `ExecuteDelete` and `ExecuteDeleteAsync` after the filtering, ordering and paging operators, and after a `Select` or `Join` of an entity (`Select(p => p.Blog)`), without loading or tracking the rows |
| Bulk update | `ExecuteUpdate` and `ExecuteUpdateAsync` with constant, variable and computed values (`p => p.Views + 1`), on EF Core 9's expression and on EF Core 10's delegate setters, including conditional `SetProperty` calls; of a referenced entity (`p => p.Blog.Name`), and after `Select` and `Join` through the projected entities (`x => x.p.Title`), one table per statement as in EF Core |
| Lookup by key | `Find` and `FindAsync`, which return a tracked entity without a query, as EF Core does |
| Batches | `ToPage` and `ToPageAsync` (a page and the total count in one round trip), and `CreateQueryBatch()` for any queries in one round trip |
| Terminals | `ToList`, `ToArray`, `First`, `FirstOrDefault`, `Last`, `LastOrDefault` (after an `OrderBy`, as in EF Core), `ElementAt`, `ElementAtOrDefault`, `Single`, `SingleOrDefault`, `Count`, `LongCount`, `Any`, `All`, `Contains` (an entity by its key, or a projected value), `Reverse`, `DefaultIfEmpty` (other operators after it read the row of nulls as EF Core does: defaults for projected numbers, `null` for the entity), `Union`, `Concat`, `Intersect` and `Except` of two queries, or of a projection of one value and values in memory, their `Async` versions, the predicate overloads, and `foreach` / `await foreach` |

### Predicates

- Comparisons (`==`, `!=`, `<`, `<=`, `>`, `>=`) between entity properties and values, either way round, and between
  two properties (`p.Price > p.Cost`).
- Arithmetic and string concatenation in SQL (`p.Price * p.Quantity`, `b.First + " " + b.Last`), casts, `?:`, `??`,
  `.GetValueOrDefault(value)`, `.Value`, and computed booleans (`p => p.IsFeatured ?? false`).
- `&&`, `||`, `!`, `&`, `|`, `^`, boolean properties, `== null`, `!= null` and `.HasValue`.
- String methods as EF Core translates them: `Contains`, `StartsWith` and `EndsWith` (a value becomes an escaped
  `LIKE` pattern), `ToUpper`, `ToLower`, `Trim`, `TrimStart`, `TrimEnd`, `Length`, `Substring`, `Replace`, `IndexOf`,
  `string.Concat`, `string.IsNullOrEmpty`, `string.IsNullOrWhiteSpace`, `Equals`, `string.Compare` and `CompareTo`, and
  `ToString()` of strings and integers; and `EF.Functions.Like`.
- Date and math functions as EF Core translates them: date parts (`p.CreatedAt.Year`), `Date`, `TimeOfDay`, the
  `Add` methods (`DATEADD`, whole amounts), `DateTime.Now`, `UtcNow` and `Today` as the database's clock,
  `EF.Functions.DateDiff*` (to `DateDiffNanosecond`), `DateOnly.FromDateTime`, and `Math.Abs`, `Round`, `Truncate`, `Floor`, `Ceiling`, `Pow`,
  `Sqrt`, `Log`, `Log10`, `Exp`, `Sign` and the trigonometric functions; `Math.Max` and `Math.Min` with EF Core 11
  (`GREATEST`, `LEAST`), and `EF.Functions.Greatest` and `Least` with EF Core 11.
- The SQL Server functions of `EF.Functions`: `DateFromParts` and the other `*FromParts`, `DataLength`, `IsDate`,
  `IsNumeric`, `Collate`, `Random`, `AtTimeZone`, `PatIndex`, the full-text `Contains` and `FreeText`, and
  `VectorDistance` of SQL Server 2025 on a `SqlVector<float>` column (EF Core 10 and later; from EF Core 11 on, a
  vector is not loaded with its entity, only when projected, as in EF Core); the
  statistics `EF.Functions.StandardDeviationSample`, `StandardDeviationPopulation`, `VarianceSample` and
  `VariancePopulation` of a group's values.
- `string.Equals(value)`, enums, nullable properties.
- `list.Contains(b.Property)` over arrays and lists, sent as one JSON parameter through `OPENJSON`.
- Related collections: `Any` and `All` (`b.Posts.Any(p => p.Rating >= b.MinRating)`), counts (`b.Posts.Count`,
  `Count(...)`, `LongCount`) and `Sum`, `Average`, `Min` and `Max`, after `Where` too, through references, nested,
  and through many-to-many navigations. Each is a correlated subquery, as in EF Core, and
  the related entity's query filters apply inside it. They work in predicates and order keys. A set of the context
  related to the row by a condition works the same way: `db.Posts.Count(p => p.BlogId == b.Id)`.
- Properties through reference navigations, such as `p.Blog.Name == name`, joined like an included reference
  (`INNER JOIN` when required, `LEFT JOIN` when optional), and `p.Blog == null`, which checks the foreign key.
- Values: constants, locals, parameters, fields and properties of them, static members, and anything computed from
  them in C#, such as `min + 1`, `new OrderId(42)` or `day.AddDays(1)`: the generated code computes it when the query
  runs, without compiling the expression tree, so it works under Native AOT. Every value is sent as a `DbParameter`;
  nothing is concatenated into SQL.

Null handling follows C#, as EF Core 9 and later do: `b.Views != views` with `views == null` means `IS NOT NULL`,
`!(b.Views > 10)` keeps rows where `Views` is null, two nullable properties are equal when both are null, and a null
string concatenates as an empty one.

### Tracking

Tracking queries behave like EF Core's: rows are attached to the change tracker as `Unchanged` with their shadow
values, an entity already tracked under the same key is returned as it is (not refreshed), and `SaveChanges` works as
usual. Keyless entities are never tracked. `AsNoTrackingWithIdentityResolution` returns one instance per key within a
query and tracks nothing.

### Supported property types

`bool`, `byte`, `short`, `int`, `long`, `float`, `double`, `decimal`, `string`, `DateTime`, `DateTimeOffset`,
`DateOnly`, `TimeOnly`, `TimeSpan`, `Guid`, `byte[]`, enums, and nullable versions of all of them, on classes with an
accessible parameterless constructor. Private setters and constructors are fine. Shadow properties are supported.

Table-per-hierarchy inheritance, EF Core's default, works as in EF Core: querying the base type returns each row as
the type its discriminator names, querying a derived type adds the discriminator filter, and includes, tracking, query
filters, `ExecuteDelete` and `ExecuteUpdate` work across the hierarchy. Type tests read the discriminator: `a is Cat`,
`a.GetType() == typeof(Dog)`, `OfType<Cat>()` on queries and collection navigations, and `EF.Property<string>(a,
"Discriminator")`; a derived type's property is read through a cast, such as `((Cat)a).Lives`, in predicates and
orderings and projections, and `Select(a => a as Cat)` is null for other types. A derived type's navigation works
through a cast too, as in EF Core: `Include(a => (a as Cat)!.Toy)`, `ThenInclude(a => ((Dog)a).Collars)`, and in
predicates, orderings, projections and `SelectMany`; rows of other types have no related entities.

Table-per-type (`UseTptMappingStrategy`) and table-per-concrete-type (`UseTpcMappingStrategy`) hierarchies work the same
way. Their tables are read through a derived table with the columns of every type and a discriminator computed from
the tables a row is in (table-per-type joins them on the key, table-per-concrete-type unions them), valued with the
type names EF Core uses, so every operator above works on them, including type tests, casts, includes both ways,
tracking and query filters. `ExecuteUpdate` sets properties of one table, as EF Core does: a table of the entity or a
base type for table-per-type, a leaf type's table for table-per-concrete-type; `ExecuteDelete` deletes only a
table-per-concrete-type leaf's rows, as EF Core does. `FromSql` over such a hierarchy throws EF Core's own exception.
Complex types, owned types in the row and primitive collections work in these hierarchies too, in the table of the
type that declares them, with EF Core 11, which queries them (EF Core 9 and 10 throw for them).

Value converters work as in EF Core, under Native AOT too: `HasConversion`, `HaveConversion` in `ConfigureConventions`,
built-in and custom converters. Values sent to SQL and columns read back go through the converter, and structs of your
own, such as strongly typed keys (`readonly record struct BlogId(int Value)`), work as keys, foreign keys and in every
operator. Classes stored through a converter, such as a value object (`record Email(string Address)`) or a `Uri`,
which EF Core converts by itself, are columns too, in the project that configures the model and in those that query
it. Comparisons and ordering use the stored values, as in EF Core.

Complex types (`ComplexProperty`, classes and structs, nested too) and owned types in the owner's table (`OwnsOne`)
are columns of the owner's row, named with their path: filter, order, group, project and `ExecuteUpdate` through
them, as in EF Core, structs projected whole too. Complex equality (`c.Home == home`) compares every column, as in EF
Core, and complex and owned types of a table-per-hierarchy mapping's derived types are read for their rows. Tracking
queries track owned objects as entries of their own. An owned object in a table of its own (`OwnsOne(...).ToTable(...)`)
is joined by its owner's key and loads with it, and owned collections in a table of their own (`OwnsMany`) load with
their owner, both without an `Include`, as in EF Core; owned collections work in conditions, projections and
`SelectMany` like collection navigations. JSON columns (`ToJson()` on owned types, and on complex types and
complex collections on EF Core 10 and later) are parsed by generated code, members are queried with `JSON_VALUE` and
collections with `OPENJSON`, as in EF Core: elements read by index (`c.Visits[0].Pages`), filtered and ordered
projections (`c.Visits.Where(v => v.Pages > 1).Select(v => v.At).ToList()`), objects nested in elements, and names
given with `HasJsonPropertyName`. Primitive collections (`List<string>`, `int[]`) are JSON arrays, queried
with `OPENJSON` too: `Contains`, `Any`, `Count`, `Length`, and `Sum`, `Average`, `Min` and `Max` of their values
(`c.Scores.Max()`, `c.Scores.Where(s => s > 3).Sum()`), indexing (`c.Labels[0]`), and filtered or ordered
projections, in filters, orderings and projections.

A collection with a converter, on its property or on every property of its type (`Properties<HashSet<int>>()`), such
as a `List<string>` stored as one string, is a column read through the converter instead. Converters are read on
`Property(x => x.Name)`, `Property("Name")` of `Entity<T>()`, `Entity(typeof(T))` and `Entity("Namespace.T")`, and
`Properties<T>()`, also through a builder kept in a variable or passed into a helper method, whose calls name the entity. Not supported yet: navigations inside query filters. Many-to-many navigations are included, projected and joined through their join
table, with or without a join entity class; tracking queries track the join rows, as EF Core does.

### Include

References are joined into the query (`INNER JOIN` when required, `LEFT JOIN` when optional); each included collection
is loaded with one more statement that matches the keys of the parents already read, so paging and filters on the
parent apply exactly. A collection `Include` appends the key to the ordering, as EF Core does. Tracking, no-tracking
and identity-resolution queries connect the entities the way EF Core does, and included collections are never null.
Filtered includes (`Include(b => b.Posts.Where(...).OrderBy(...).Take(3))`) filter, order and page each parent's
children, as EF Core does. A chain in one lambda (`Include(c => c.Post.Blog.Author)`) includes each navigation on the
way; string paths (`Include("Posts.Comments")`) are resolved when the query runs, and a wrong name is EF Core's
`InvalidIncludePathError` warning. Navigations the model configures with `AutoInclude()` are included wherever their
entity is read, a projected one too, unless the query calls `IgnoreAutoIncludes()`, as in EF Core.

### Projection

`Select` reads only the columns the lambda uses. Its members can be entity properties, values through reference
navigations (`p.Blog.Owner.Name`, joined like an included reference) and entities (`p`, `p.Blog`). Projected entities
are tracked, identity-resolved and given the includes below them, as in EF Core. A value through a missing optional
navigation is null, and a non-nullable value type there throws as it does in EF Core unless it is cast to nullable.
Computed members are computed in SQL when they can be translated, as EF Core computes them (`p.Title.ToUpper()`,
`p.Created.Year`, `Math.Round(p.Price, 2)`), and otherwise in C# on the values read, as EF Core evaluates the rest of a
final projection on the client; captured values are read each time the query runs. After `Select`, `Skip`, `Take`, `Distinct`, aggregates and terminals are allowed, and
`Where`, `OrderBy`, `Select`, `Join` and terminals with a predicate that read its entity and column members and the values
it computes in SQL, before any paging: `Select(b => b.Rating * 2).Where(x => x > 4)` is `WHERE [b].[Rating] * 2 > 4`, as
EF Core writes it. A member computed in C# can't be read by them (KP1007).
Members can also be values of related collections, computed by the database as EF Core does: `Any`, `All`, counts,
`Sum`, `Average`, `Min` and `Max` (`b.Posts.Count(p => p.IsPublic)`, `(int?)b.Posts.Max(p => p.Rating)`). They can be
related collections too, such as `b.Posts` or `b.Posts.Where(...).OrderBy(...).Select(p => p.Title).ToList()`: each is
loaded with one more statement by the keys of the rows' parents, as an included collection is.

### Raw SQL

`FromSql`, `FromSqlInterpolated` and `FromSqlRaw` start a query from your SQL, as in EF Core: each value becomes a
parameter, SQL that nothing composes over runs as written (a stored procedure too) and is read by column name, and
any other operator, or a query filter, wraps it in a derived table. Composing over SQL that doesn't start with
`SELECT` throws EF Core's "non-composable SQL" error.

```csharp
var blogs = db.Blogs.FromSql($"SELECT * FROM dbo.Blogs WHERE Rating >= {minimum}").Where(b => b.IsActive).ToList();
var ids = db.Database.SqlQuery<int>($"SELECT Id AS Value FROM dbo.Blogs").Where(id => id > minimum).ToList();
```

A table-valued function with parameters, mapped with `HasDbFunction` to a method of the context that returns
`FromExpression(() => Method(its parameters))`, starts a query the same way: `db.GadgetsOver(5).Where(g => g.IsActive)`
selects from `[dbo].[GadgetsOver](@p0)`, with tracking, query filters and any operator over it.

`Database.SqlQuery<T>` reads a scalar from its first column, or from `Value` when composed over, and a class or record
from the columns named like its properties, as EF Core does. Its results are never tracked.

### Join

`Join` is an `INNER JOIN`, as in EF Core: the inner side is a `DbSet` with optional `Where`, its query filters go in
`ON`, and keys are properties or anonymous types of them. Write it in method syntax; the operators after it read
through the result selector's members:

```csharp
var rows = db.Posts
    .Join(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { p, b })
    .Where(x => x.b.Rating > 2)
    .OrderBy(x => x.p.Title)
    .Select(x => new { x.p.Title, x.b.Name })
    .ToList();
```

A left join is `GroupJoin` followed by `SelectMany` of `DefaultIfEmpty()`, as in EF Core: `LEFT JOIN` with the inner
filters in `ON`, and a missing row read as null (`p == null`, `(int?)p!.Id`). Without `DefaultIfEmpty()` it is an
`INNER JOIN`:

```csharp
var rows = db.Blogs
    .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
    .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b.Name, Post = (int?)p!.Id })
    .ToList();
```

`SelectMany` over a collection navigation joins on its keys (`LEFT JOIN` with `DefaultIfEmpty()`), with `Where` on the
collection filtering the joined rows; `SelectMany` of another set is a `CROSS JOIN`; and .NET 10's `LeftJoin` is a left
join on EF Core 10 and later. The collection's `Where` can read the outer row (a correlated `SelectMany`, EF Core's
`CROSS APPLY` or `OUTER APPLY`), after a `Select` or a join too, and `OrderBy`, `ThenBy`, `Skip` and `Take` on it
keep each outer row's first rows.

A `GroupJoin` whose result selector counts, aggregates, tests or lists its group is a `Select` of the outer entity, as
in EF Core: `(b, posts) => new { b.Id, Count = posts.Count(), Titles = posts.Select(p => p.Title).ToList() }`. The
group is the inner query's rows whose keys match the row's.

.NET 10's `RightJoin` keeps every inner row, with the outer entity null when nothing matches. It follows EF Core 11
on every version, which filters the outer query before the join; EF Core 10 filters after it, which drops the inner
rows without a match. The outer query must be a `DbSet` with `Where`, the tracking operators or
`IgnoreQueryFilters`.

### Aggregates

`Sum`, `Average`, `Min` and `Max` produce the SQL EF Core produces (`COALESCE(SUM(...), 0)`, `AVG(CAST(... AS float))`
for integers) and behave the same on no rows: `Sum` is 0, nullable and reference results are null, and a non-nullable
`Min`, `Max` or `Average` throws.

### GroupBy

`GroupBy` groups in SQL, as EF Core does: keys become `GROUP BY` columns, a key through a navigation is joined, and
a `Select` on the groups reads `g.Key`, its members and aggregates of one property of the grouped entity:
`Count`, `LongCount` (with a predicate too, or after `Where`), `Sum`, `Average`, `Min`, `Max` and
`Select(x => x.Property).Distinct().Count()`. Members computed from those run in C#, like other projections. `Where`
and `OrderBy` on the groups, before or after the `Select`, become `HAVING` and `ORDER BY`; paging, `Distinct`,
aggregates and terminals can follow the `Select`. `Count` and `Any` of the groups run on the database. Returning the
groups themselves (`ToList`, `foreach`) reads the rows ordered by the key and groups them in memory, as EF Core does,
with tracked elements. Keys can be computed from the row (`o => o.CreatedAt.Year`, `o => new { o.CreatedAt.Year,
Big = o.Price > 100 }`, a type test `a => a is Cat`), constant (`o => 1`) or read a collection (`b => b.Posts.Count()`,
`x => x.Tags.Count`), which are computed in a derived table first and grouped by its column, as EF Core does; their
groups can be returned too. A computed key can be an enum, and one that selects a converted column stores its
constants as the column does. An entity (`p => p.Blog`) or a complex type (`c => c.Balance`) is a key grouped by each
of its columns, whose members a `Select` reads (`g.Key.Name`); its groups can be returned too, with the key read
as a projection reads it. `GroupBy` after a `Select` groups the entities with the
`Select` as the element selector, as EF Core does: `Select(o => new { o.CategoryId, o.Price }).GroupBy(x => x.CategoryId)`,
with `Where` and orderings on its members between them, and an element selector of those members. Aggregates can
compute (`g.Sum(o => o.Price * o.Quantity)`), read through navigations (`g.Max(p => p.Blog.Rating)`) and read
collections (`g.Sum(p => p.Comments.Count)`); count predicates can read through navigations and compare with the key, computed keys too, one that reads a variable (`GroupBy(b => b.Rating + offset)`) included.
A `Select` can read the group's rows (`g.OrderBy(o => o.Id).First()`, `g.OrderBy(o => o.Id).Last()`,
`g.Select(o => o.Name).ToList()`, `g.OrderBy(o => o.Id).Skip(1).Take(2).ToList()`, `g.ElementAtOrDefault(1)`), the
elements of an element selector too, filtered and selected by their members (`g.Where(x => x.Price > 1).Select(x => x.Name)`),
or by the value it computes (`GroupBy(o => o.CategoryId, o => o.Price * rate)`, then `g.Where(v => v > 10).Select(v => v + 1)`,
`g.Count(v => v > 10)` and `g.Sum()`), as EF Core does. A member of the first or last row (`g.OrderBy(o => o.Id).First().Name`) reads that column alone,
without loading or tracking the entity.

### EF Core fallback (opt-in)

An app that doesn't publish with Native AOT can let EF Core run the queries KetPsi can't translate yet, instead of
failing the build:

```xml
<PropertyGroup>
  <KetPsiEfCoreFallback>true</KetPsiEfCoreFallback>
</PropertyGroup>
```

- **Whole queries only.** A query KetPsi can't translate runs through EF Core's runtime pipeline from start to finish:
  none of its calls are intercepted, so KetPsi and EF Core never share a query. Every other query still runs through
  KetPsi.
- **Each fallback is a warning,** KP0010, which names what KetPsi can't translate, so the fallbacks stay visible and
  countable. Suppress it with `NoWarn` once you accept them.
- **One expression that starts at a `DbSet`.** A query falls back when it is written as one expression from
  `db.Blogs`, `db.Set<Blog>()` or `db.Database` to its last call, query syntax included. When the failing operator is
  called on a variable that already holds a KetPsi query, EF Core can't take over and the build fails with KP0011;
  write the query in one expression. Calls after a query that fell back, in later statements (`q.Count()`), run
  through EF Core too.
- **Native AOT builds ignore it.** With `PublishAot`, the switch has no effect and reports KP0012, because EF Core's
  runtime pipeline needs dynamic code; untranslatable queries stay build errors.
- **Model diagnostics stay errors** (KP3xxx): they concern how KetPsi reads entities, which no query can avoid.
- In a query batch, a query that fell back runs alone after the batch.

### Batches and pages

`ToPageAsync` reads one page of a query and counts all of its results in one round trip:

```csharp
Page<Post> page = await db.Posts
    .Where(p => p.BlogId == blogId)
    .OrderByDescending(p => p.CreatedAt)
    .ToPageAsync(pageNumber, pageSize, ct);   // page.Items, page.TotalCount, page.TotalPages
```

A query batch runs any queries together, in one command, and sets their results when it runs:

```csharp
var batch = db.CreateQueryBatch();
var count = batch.Count(db.Posts.Where(p => p.BlogId == blogId));
var latest = batch.ToList(db.Posts.Where(p => p.BlogId == blogId).OrderByDescending(p => p.CreatedAt).Take(5));
var blog = batch.FirstOrDefault(db.Blogs.Where(b => b.Id == blogId));
var top = batch.Max(db.Posts.Select(p => p.Likes));
await batch.ExecuteAsync(ct);                  // then count.Value, latest.Value, blog.Value, top.Value
```

- **Terminals:** `ToList`, `ToArray`, `First`, `FirstOrDefault`, `Single`, `SingleOrDefault`, `Count`, `LongCount`,
  `Any`, `Min` and `Max`, and `Sum` and `Average` of `int`, `long`, `decimal`, `double` and `float`, nullable or not, over entities,
  projections, joins and groups selected from. `Execute` runs the batch synchronously.
- **As if each query ran alone:** tracking, identity resolution, includes and query filters work as they do for the
  query on its own, and an entity two queries read is one tracked instance. `First` of no rows and `Single` of several
  throw from the result's `Value`, so the other results are still read.
- **Round trips:** the statements go in one command, in the order the queries were added. Included and projected
  collections load after it, one statement each, as they need the keys it read. A command holds at most 2,100
  parameters on SQL Server; a larger batch is split into several commands. SQL of `FromSql` sent as written runs in a
  command of its own.
- **Consistency:** the statements run as written, with the connection's isolation level; begin a transaction for one
  snapshot of the data.
- **Not batched:** a query the generator didn't translate, such as one built in a generic repository, runs alone
  through EF Core after the batch. One query's results can't feed another of the same batch.

## Native AOT

KetPsi itself produces no trim or AOT warnings. EF Core still needs a few things under Native AOT:

- **A compiled model.** Generate it with `dotnet ef dbcontext optimize` (add `--nativeaot`) and
  register it with `options.UseModel(...)`.
- **No query filters under AOT.** EF Core compiled models cannot contain query filters. Query filters work under JIT.
- **Tracking needs `--nativeaot`.** With it, tracking queries, `Include`, `Find` and `SaveChanges` work under Native
  AOT.
- **No `InvariantGlobalization`.** SqlClient fails with it enabled.
- **Decimal operators are handled.** The compiler builds decimal comparisons such as `p.Price < 20m` by reflection,
  which trimming would break; queries that use them keep decimal's operator methods, so they work without relying on
  what else the app references.
- **Anonymous types and object initializers in `Select`, and anonymous `GroupBy` keys, warn IL2026** in the calling code, because the compiler builds
  their expression tree with reflection over the result type's properties. KetPsi never reads that tree, so the
  warning is harmless and the query runs under Native AOT. Records, other constructors, single members and
  `ValueTuple.Create` don't warn; use one of them where trim warnings must stay at zero.
- **Raw SQL works under Native AOT.** `FromSql`, `Database.SqlQuery<T>` and their `Raw` forms run with generated
  readers on every version; `Database.ExecuteSql` is EF Core's own and works too.
- The `DbContext` constructor itself carries EF Core's trim and AOT warnings, which an application cannot remove.

## Diagnostics

| Id | Meaning |
|----|---------|
| KP0001 | The generator failed on a call (please report it) |
| KP0002 | Interceptors are not enabled for `KetPsi.EntityFrameworkCore.Generated` |
| KP0010 | Warning: the query runs through EF Core, as `KetPsiEfCoreFallback` is on and KetPsi can't translate it |
| KP0011 | KetPsi can't translate the query, and EF Core can't run it instead: it isn't one expression that starts at a `DbSet` |
| KP0012 | Warning: `KetPsiEfCoreFallback` is ignored because `PublishAot` is true |
| KP1001 | Query operator not supported |
| KP1002 | Include path not supported: a filter with other operators than Where, OrderBy, ThenBy, Skip and Take in that order, or member access after a collection |
| KP1004 | `SqlQuery<T>` result type not supported: navigations, a collection, or no constructor generated code can use |
| KP1005 | A lambda must be written at the call site |
| KP1006 | Operator overload not supported |
| KP1007 | Operator not supported after `Select` |
| KP1008 | Operator not supported on the groups of `GroupBy` |
| KP1009 | Query syntax over a query, which interceptors cannot replace; use method syntax |
| KP2001–KP2008 | Expression, navigation, method, `EF.Functions`, collection, property comparison, value or order key not translatable; a value is KP2007 only when the generated code can't compute it, such as a call to a private method |
| KP2009 | Projection not supported: a projected collection with other operators or reading the projected row, a `Min` or `Max` of an enum or converted type, an instance method or `this`, a computed aggregate selector, or a type the generated code cannot reach |
| KP2010 | `GroupBy` key not supported, such as a `ValueTuple.Create` key |
| KP2011 | Group expression not supported: an entity or complex key read as a whole |
| KP2012 | Join not supported: an inner sequence that is not a filtered `DbSet`, an inner key through a navigation, a computed key, a `RightJoin` whose outer query is not a filtered `DbSet`, or a `SelectMany` collection with other operators than `Where`, `OrderBy`, `ThenBy`, `Skip` and `Take` in that order |
| KP2013 | `ExecuteUpdate` setter not supported: a property not mapped, through a collection, or a computed member of a projection |
| KP3001–KP3005 | Property type, value converter, JSON mapping, entity construction or query filter not supported |

## How it works

1. The generator finds the entity types of every `DbContext` and every query call site on them.
2. Each operator is translated at build time into a template with value slots, and the call is replaced by an
   interceptor that records it in an immutable operator chain.
3. The terminal binds the chain to the EF Core model (table, columns, keys, query filters), builds parameterized SQL
   through the provider's dialect and reads rows with a generated reader.
4. Commands run on the DbContext's connection and join its current transaction.
