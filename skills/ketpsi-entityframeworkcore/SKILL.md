---
name: ketpsi-entityframeworkcore
description: How to write EF Core queries that KetPsi.EntityFrameworkCore translates at build time so they run under Native AOT. Use when adding or changing LINQ queries on a DbContext in a project that references KetPsi.EntityFrameworkCore or KetPsi.EntityFrameworkCore.SqlServer, when fixing KP0xxx/KP1xxx/KP2xxx/KP3xxx build errors, using WhereIf, ToPageAsync or query batches (several queries in one round trip), the opt-in KetPsiEfCoreFallback, tracking or query filters, or preparing an EF Core app for PublishAot.
---

# KetPsi.EntityFrameworkCore

A source generator intercepts every EF Core LINQ query call site, translates it to parameterized SQL at build time and
runs it on the DbContext's own connection with a generated reader. You write **ordinary EF Core LINQ**. Whatever the
generator cannot translate is a **build error** (`KP` diagnostic); there is no runtime fallback to EF Core's pipeline,
unless a project that doesn't publish with Native AOT opts in with `KetPsiEfCoreFallback` (see below).

## Setup

```bash
dotnet add package KetPsi.EntityFrameworkCore.SqlServer
```

- That package depends on `KetPsi.EntityFrameworkCore` (runtime + generator + MSBuild props/targets). Nothing else to
  register: the dialect and the generated readers register themselves at module load.
- Configure the context as usual (`UseSqlServer(...)`).
- The build needs the .NET 9 SDK (9.0.100) or later. EF Core 9, 10 and 11 are supported (`net9.0`,
  `net10.0`, `net11.0`); EF Core 8 is not.
- If the build reports **KP0002**, the project overrides `InterceptorsNamespaces` without keeping
  `KetPsi.EntityFrameworkCore.Generated`; append it instead of replacing the list.

## Writing queries

```csharp
var page = await db.Blogs
    .Where(b => b.IsActive && b.Rating >= minimum)
    .WhereIf(name != null, b => b.Name == name)   // KetPsi addition: applies the predicate only when true
    .OrderBy(b => b.Name).ThenByDescending(b => b.Id)
    .Skip(skip).Take(take)
    .ToListAsync(ct);
```

**Supported operators**

- Sources: `db.Blogs`, `db.Set<Blog>()`, and queries composed across statements (`IQueryable<Blog> q = db.Blogs;`
  then `q = q.Where(...)`).
- `Where`, `WhereIf`, `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `Skip`, `Take`.
- `AsTracking()`, `AsTracking(behavior)`, `AsNoTracking()`, `AsNoTrackingWithIdentityResolution()`,
  `IgnoreQueryFilters()` (EF Core 10 and later also `IgnoreQueryFilters(["name"])`).
- `Include(x => x.Navigation)`, `ThenInclude(x => x.Navigation)`, `AsSplitQuery()`, `AsSingleQuery()`,
  `IgnoreAutoIncludes()` (see Include below).
- `Select(x => ...)`, then `Skip`, `Take`, `Distinct`, aggregates and the terminals below, with a predicate when it
  reads the projection's entity and column members and the values it computes in SQL (see Projections below).
- `FromSql($"...")`, `FromSqlInterpolated($"...")` and `FromSqlRaw("...", args)` on a `DbSet`, with any operator after
  them, and `db.Database.SqlQuery<T>($"...")` and `SqlQueryRaw<T>` for scalars and unmapped types (see Raw SQL below).
- `Join(inner, outerKey, innerKey, (o, i) => ...)`, inner joins in method syntax (see Join below).
- `Distinct()` on the entities or on a projection.
- `GroupBy(x => key)`, with an element or result selector too, then `Where`, `OrderBy`/`ThenBy`, `Select` of keys and
  aggregates, `Count`, `LongCount`, `Any`, `ToList` and `ToArray` on the groups (see GroupBy below).
- Terminals: `ToList`, `ToArray`, `First`, `FirstOrDefault`, `Last`, `LastOrDefault`, `Single`, `SingleOrDefault`,
  `Count`, `LongCount`, `Any`, their `Async` versions and predicate overloads, plus `foreach` / `await foreach` over the
  query.
- `db.Blogs.Find(id)`, `FindAsync(id)` and `FindAsync([id], ct)` work as in EF Core: an entity the context already
  tracks under the key (even added or deleted) is returned without a query; otherwise it is read with
  `SELECT TOP(1) ... WHERE [Id] = @p0`, with query filters and the context's default tracking (`Find` on a no-tracking
  context returns an untracked entity). Key values with a `null` return `null`; the wrong number or type of key values
  throws EF Core's `ArgumentException` when `Find` or `FindAsync` is called. Composite keys take their values in key
  order.
- `ExecuteDelete()` and `ExecuteDeleteAsync(ct)` delete the rows the query selects and return how many, as in EF Core:
  `DELETE FROM [t0] FROM [Posts] AS [t0] ... WHERE ...` with the query filters, joined navigations and included
  references. After `Skip` or `Take` the rows are the ones whose keys a subquery selects (`WHERE [Id] IN (SELECT ...)`),
  which a keyless entity doesn't have (`NotSupportedException`); an ordering without paging, `Distinct` and tracking
  don't change what is deleted. Nothing is loaded and the change tracker is left alone, so a tracked entity that was
  deleted stays `Unchanged`. After a `Select` of an entity (`Select(p => p.Blog)`, or a `Join` whose result is one of
  its entities) it deletes that entity's rows, whose keys the query selects, as EF Core does. After a projection of
  other values (`new { p, p.Title }`) it is KP1007, and after `GroupBy` KP1008; EF Core can't delete those either.
- `ExecuteUpdate(s => s.SetProperty(...))` and `ExecuteUpdateAsync` set properties on the rows the query selects and
  return how many, as in EF Core: `UPDATE [t0] SET [t0].[Name] = @p0, ... FROM [Posts] AS [t0] ... WHERE ...`.
  - A value can be a constant or a variable (`SetProperty(p => p.Title, title)`), sent typed and converted like the
    column, or a lambda over the row computed in SQL (`SetProperty(p => p.Views, p => p.Views + 1)`) with anything a
    computed value supports: arithmetic, `??`, `?:`, string methods, date and math functions, reference navigations.
  - EF Core 9 takes the setters as an expression; EF Core 10 and 11 take a delegate, so `SetProperty` can be called in
    `if` statements and loops (`s => { s.SetProperty(...); if (flag) s.SetProperty(...); }`). Both work.
  - The rows are chosen as `ExecuteDelete` chooses them: query filters, joined navigations, and after `Skip` or `Take`
    the keys a derived table selects (`INNER JOIN (SELECT ...)`). Tracked entities keep their values, as in EF Core.
  - The set property is a mapped property of the entity, of a complex or owned type in its row (`p => p.Home.City`), or
    of an entity it references (`p => p.Blog.Name`, KP2013 otherwise). A referenced entity's table is updated, joined
    by key to a derived table of the rows the query selects, as EF Core 10 and later do; KetPsi does it on EF Core 9 too,
    which can't translate it. The properties set must all be in one table, as in EF Core: setting `p => p.Title` and
    `p => p.Blog.Name` in one call throws `InvalidOperationException`.
  - After `Select` or `Join`, the setters read and set the entities the projection selects, through its members:
    `db.Posts.Select(p => new { p, p.Blog }).ExecuteUpdate(s => s.SetProperty(x => x.p.Title, x => x.Blog.Name))`,
    `Join(..., (p, b) => new { p, b })` then `SetProperty(x => x.b.Name, ...)`, or `Select(p => p.Blog)` then
    `SetProperty(b => b.Name, ...)`, as in EF Core. `Where` can come between them. A computed member of the projection
    can't be set (KP2013), and `Skip`, `Take` or `Distinct` after the `Select` is KP1007: page before it.
  - Setting the same column twice fails in SQL Server, as in EF Core; no setter at all throws `InvalidOperationException`.
    `ExecuteUpdate` after `GroupBy` is KP1008, as EF Core can't translate it either.
- `Last` and `LastOrDefault` need an `OrderBy` before them, on the entities or before a `Select`, as in EF Core: they
  read the query in reverse order and take the first row (`TOP(1) ... ORDER BY ... DESC`). Without an ordering they
  throw EF Core's `InvalidOperationException` ("must have a deterministic sort order") when they run; an ordering before
  `Distinct` doesn't count, because distinct rows have no order.
- `ElementAt(n)`, `ElementAtOrDefault(n)` and their `Async` versions, on the entities or after a `Select`, read the row
  at an index as EF Core does: the first row after `Skip(n)`, with `OFFSET` and `FETCH NEXT`. `ElementAt` past the end
  throws `InvalidOperationException`, and `ElementAtOrDefault` returns the default.
- `All(predicate)` and `AllAsync`, on the entities or through a projection's members, as EF Core runs it: whether no
  row fails the predicate (`NOT EXISTS` of the negated condition, so a null fails it).
- `Contains(value)` and `ContainsAsync`: on the entities, compared by key (`db.Blogs.Contains(blog)`); after a `Select`
  of one value, a column or a computed one (`db.Posts.Select(p => p.BlogId).Distinct().Contains(id)`), compared as
  EF Core's `IN` over the query, a null value matching a null. Paging, `Distinct` and groups before it apply first.
  `Contains` of a projection of several members is KP1007.
- `Reverse()`, on the entities or after a `Select`, reverses the query's ordering, as EF Core does: after paging the
  page is read from its end, and a query without an ordering throws `InvalidOperationException` (EF Core's message
  names the whole expression; KetPsi's names the operator).
- `DefaultIfEmpty()` on the entities or after a `Select`: the rows, or one default when there are none (a null entity,
  `0`, `null`). `Count` and `Any` after it count the row of nulls, as EF Core's
  `(SELECT 1 AS [empty]) LEFT JOIN (...) ON 1 = 1` does. Operators after it read the row of nulls as EF Core does: a
  projected number or boolean is its default (`COALESCE(x, 0)`, so `Select(x => x + 1)`, `Where(x => x == 0)`, `Sum`
  and `Max` see `0`), the entity is `null` (`Where(b => b == null)`, `b == null ? -1 : b.Rating`, a `null` row from
  `OrderBy`, `Take` or `Distinct`), and a member of a missing entity read into a non-nullable type throws EF Core's
  `InvalidOperationException` ("Nullable object must have a value.").
- `Union`, `Concat`, `Intersect` and `Except` of two queries of the context, on the entities or after a `Select`, as
  EF Core writes them: `UNION`, `UNION ALL`, `INTERSECT` and `EXCEPT` in a derived table that the operators after it
  read, such as `db.Blogs.Where(...).Union(db.Blogs.Where(...)).OrderBy(b => b.Name)`. The other sequence is a
  query, such as `db.Posts.Select(p => p.Title)`, or after a `Select` of one value a collection of values in memory
  (`db.Blogs.Select(b => b.Id).Concat(ids)`), sent as parameters, as EF Core sends a parameter collection. A list of
  entities and a comparer overload are KP1006, as EF Core can't translate them either. After a set operation on a
  projection, `Where`, orderings, `Select` and the predicate terminals read its members, columns and values computed
  in SQL alike, as its derived table's columns (`Select(b => b.Name).Union(...).Where(n => n.StartsWith("B"))`,
  `Select(b => b.Rating * 2).Concat(...).Where(x => x > 4)`); after paging (`Skip`, `Take`, `Distinct`) only
  aggregates and terminals follow (KP1007). Both sides must select the same columns: one entity type, or projections
  of members read from columns and computed in SQL, matched by member, so a member can be a column on one side and
  computed on the other (`new { b.Id, Label = b.Name.ToUpper() }` with `new { Id = p.BlogId + 1, Label = p.Title }`);
  a projection of an entity, of a collection, or of a member computed in C# throws `NotSupportedException`. `IgnoreQueryFilters()` on
  either side applies to both, as in EF Core.
- Aggregates: `Sum`, `Average`, `Min`, `Max` and their `Async` versions, with a selector that reads one property
  (`Sum(o => o.Total)`, `Max(p => p.Blog.Name)`) or after a `Select` of one property (`Select(o => o.Total).Sum()`).
  The SQL and the empty-set behavior are EF Core's: `Sum` of no rows is 0, a nullable or reference result is null, and
  `Min`, `Max` or `Average` of no rows into a non-nullable value type throws.

- Tags: `TagWith("text")` and `TagWithCallSite()`, anywhere in the query (after a `Select` too), write `-- text`
  comment lines before the statement, once each and in order, as EF Core does; they tag `ExecuteUpdate` and
  `ExecuteDelete` statements too.
- `AsAsyncEnumerable()` on a set, a query or a projection streams the rows for `await foreach`, as EF Core does.

Other `System.Linq.Enumerable` methods (`AsEnumerable`, `ToDictionary`, `ToHashSet`, ...) are rejected directly
on a `DbSet`, but after any KetPsi operator they run the query and finish in memory:
`db.Blogs.AsNoTracking().ToDictionary(b => b.Id)` works.

**Predicates** compare entity properties, values, and values computed from them:

- `==`, `!=`, `<`, `<=`, `>`, `>=` (value on either side), `&&`, `||`, `!`, a bool property, `== null`, `!= null`,
  `.HasValue`, `string.Equals(value)`, enums, nullable properties.
- Two properties: `p => p.Price > p.Cost`, `p => p.ShippedAt > p.CreatedAt`, `p => p.Blog.OwnerId == p.AuthorId`.
- Arithmetic and concatenation in SQL: `+ - * / %`, `& | ^` on integers, `-x`, `~x`, `+` on strings
  (`p => p.Price * p.Quantity > 100`, `b => b.First + " " + b.Last == name`); casts (`(long)p.Quantity`, `(int)p.Status`)
  and C#'s implicit conversions, written as a `CAST` where EF Core writes one.
- `?:`, `??` and `.GetValueOrDefault(value)` (`p => (p.Discount ?? 0) > 5`, `p => (p.IsActive ? p.Price : 0) > 5`),
  `.Value` of a nullable property, conditions used as values (`p => (p.Quantity > 5) == p.IsActive`), and computed
  booleans as predicates (`p => p.IsFeatured ?? false`, `p => p.IsActive ^ p.IsFeatured`, `p => p.IsActive & p.InStock`).
- Properties through reference navigations, in `Where`, `WhereIf` and the predicates of `First`, `Last`, `Single`,
  `Count`, `Any` and the rest: `p => p.Blog.Name == name`, `p => p.Blog.Owner.IsActive`. Each navigation is joined
  like an included reference: `INNER JOIN` when required, `LEFT JOIN` when optional, with the target's query filters
  in `ON`; a predicate and an ordering through the same navigation share one join. Through an optional navigation the
  value is null when there is no related entity, so `p.Blog.Name != name` also keeps posts without a blog, as in
  EF Core.
- `p.Blog == null` and `p.Blog != null` check the target's key, and a key of the target, such as `p.Blog.Id`, is read
  from the foreign key without a join (`[BlogId] IS NULL`), as in EF Core. When the target has query filters, or on
  the other side of a one-to-one, the target is joined and its key checked, so a filtered-out target counts as
  missing.
- Related collections, as EF Core translates them:
  - `Any` and `All`: `b.Posts.Any()`, `!b.Posts.Any()`, `b.Posts.Any(p => p.Rating > min)`,
    `b.Posts.Where(p => p.IsPublic).Any(...)`, `b.Posts.All(p => p.Rating > 3)`, through references
    (`p.Blog.Posts.Any()`) and nested (`b.Posts.Any(p => p.Comments.Any())`).
  - Counts: `b.Posts.Count`, `b.Posts.Count()`, `b.Posts.Count(p => ...)`, `LongCount`, and
    `b.Posts.Where(...).Count()`, which are never null.
  - Aggregates: `Sum`, `Average`, `Min` and `Max` with a selector (`b.Posts.Sum(p => p.Rating * 2)`) or after
    `Select(p => p.Rating)`. As in EF Core, `Sum` of no rows is 0, while `Average`, `Min` and `Max` of no rows
    are null even for a non-nullable selector, so `b.Posts.Max(p => p.Rating) != 4` keeps blogs without posts.
  - Each is a correlated subquery (`EXISTS`, `COUNT(*)`, `SUM` ...) on the related table, matched by the
    navigation's keys (an alternate key too), and the related entity's query filters apply inside it, so
    `b.Posts.Any()` ignores soft-deleted posts.
  - The condition can read the related entity's references (`p => p.Author.Name == name`, joined inside), the outer
    row (`p => p.Rating >= b.MinRating`) and variables, which are computed in C# like other values.
  - `All(c)` is `NOT EXISTS (... AND NOT c)`, so it is true for no related rows, and a null that makes `c` false
    excludes the parent, as in C#.
  - They work wherever an entity predicate does (`Where`, `WhereIf`, predicate terminals, `ExecuteDelete`, the inner
    query of a `Join`), in computed values (`b.Posts.Count() * 2 > b.Limit`), and as order keys
    (`OrderByDescending(b => b.Posts.Count)`, `OrderBy(b => b.Posts.Any())`), with paging too.
  - Many-to-many navigations (`p.Tags`) join the join entity to the target, with both their query filters, whether
    the join entity is a class of the model (`UsingEntity<PostTag>(...)`) or the `Dictionary<string, object>` EF Core
    maps without one. A derived type's many-to-many navigation works through a cast (`v is Car ? ((Car)v).Drivers.Count : 0`).
  - A set of the context works the same way, with a condition that relates it to the row:
    `db.Posts.Count(p => p.BlogId == b.Id)`, `db.Posts.Any(p => p.BlogId == b.Id && p.Title == t)`,
    `db.Posts.Where(p => ...).Max(p => (int?)p.Rating)`, through `AsNoTracking()` too. The set's query filters apply.
- `list.Contains(b.Property)` for arrays and lists (one JSON parameter, `OPENJSON` on SQL Server).
- A value that doesn't read the row is computed in C# when the query runs and sent as one parameter, as EF Core
  does: `p.Quantity > min + 1`, `p.Sku == new Sku(12)`, `p.CreatedAt > day.AddDays(1)`, `p.Id == ids[0]`,
  `p.Name == $"{prefix}une"`. It can use constants, variables, members of the enclosing instance, and the members,
  methods and types the same assembly can access. A private method or type, an instance method of the enclosing
  class, a lambda or an anonymous type is KP2007: compute it into a local first. A condition that doesn't read the row
  (`b => flag && b.IsActive`, `b => true`) is decided by its value.
- String methods, as EF Core translates them:
  - `Contains`, `StartsWith` and `EndsWith` with a string or a `char`: a value becomes a `LIKE` pattern with its
    wildcards escaped (`b.Name.Contains(term)` matches `50%` literally); another column is searched for with
    `CHARINDEX`, `LEFT` or `RIGHT`. Looking for `null` is false. EF Core 9 cannot translate the `char` overloads;
    KetPsi does, as EF Core 10 and 11 do.
  - `ToUpper()`, `ToLower()`, `Trim()`, `TrimStart()`, `TrimEnd()`, `Length`, `Substring(start)`,
    `Substring(start, length)`, `Replace(a, b)`, `IndexOf(string)` and `IndexOf(char)`, `string.Concat`, and
    `ToString()` of strings and integers (a null `int?` is `""`, as in C#).
  - `string.IsNullOrEmpty`, `string.IsNullOrWhiteSpace`, `a.Equals(b)`, `string.Equals(a, b)`, and
    `string.Compare(a, b)` or `a.CompareTo(b)` compared with `0`, which compare the strings.
  - `EF.Functions.Like(value, pattern)` and `Like(value, pattern, escape)`, sent as written.
  - Matching follows the column's collation, usually case-insensitive, and `LEN` doesn't count trailing spaces, as in
    EF Core.
- Date and math functions, as EF Core translates them:
  - Parts: `Year`, `Month`, `Day`, `Hour`, `Minute`, `Second`, `Millisecond` and `DayOfYear` of `DateTime`,
    `DateTimeOffset`, `DateOnly` and `TimeOnly`; `Date` and `TimeOfDay` of a `DateTime`; `DateOnly.DayNumber` and
    `DateOnly.FromDateTime(d)`.
  - `AddYears`, `AddMonths`, `AddDays`, `AddHours`, `AddMinutes`, `AddSeconds` and `AddMilliseconds`. The amount is
    truncated to a whole number, as EF Core's `DATEADD` does: `AddDays(1.5)` adds one day.
  - `DateTime.Now`, `UtcNow` and `Today` are the database's clock (`GETDATE()`), as in EF Core, not the app's.
  - `EF.Functions.DateDiffYear`, `DateDiffMonth`, `DateDiffWeek`, `DateDiffDay`, `DateDiffHour`, `DateDiffMinute`,
    `DateDiffSecond`, `DateDiffMillisecond`, `DateDiffMicrosecond` and `DateDiffNanosecond`.
  - `Math.Abs`, `Round(x)` and `Round(x, decimals)` (halves away from zero, as SQL rounds them), `Truncate`, `Floor`,
    `Ceiling`, `Pow`, `Sqrt`, `Log`, `Log10`, `Exp`, `Sign`, `Sin`, `Cos`, `Tan`, `Asin`, `Acos`, `Atan` and
    `Atan2`, and `decimal.Round`, `Floor`, `Ceiling` and `Truncate`.
  - `Math.Max` and `Math.Min` are `GREATEST` and `LEAST` when the project uses EF Core 11, which translates them; with
    EF Core 9 and 10, which don't, they are KP2003 in a filter or an ordering and computed in C# in a projection.
  - The SQL Server functions of `EF.Functions`: `DateFromParts`, `DateTimeFromParts`, `DateTime2FromParts`,
    `DateTimeOffsetFromParts`, `SmallDateTimeFromParts`, `TimeFromParts` (the precision written as a constant, as SQL
    Server takes it), `DataLength`, `IsDate`, `IsNumeric`, `Collate(value, "Latin1_General_CS_AS")` (a constant
    collation name), `Random()`, `AtTimeZone`, `PatIndex(pattern, value)`, and the full-text `Contains` and
    `FreeText`, with a language term or not (they need a full-text index, as in EF Core).
  - `EF.Functions.VectorDistance("cosine", x.Embedding, probe)` (EF Core 10 and later, SQL Server 2025) of a
    `SqlVector<float>` property mapped to a `vector(n)` column, in filters, orderings and projections:
    `VECTOR_DISTANCE(N'cosine', ...)`, the metric (`cosine`, `euclidean` or `dot`) written as a constant, as EF
    Core needs it. The vector property is read like any column, and a captured probe vector is a parameter. From EF
    Core 11 on, a vector isn't loaded with its entity (`IsAutoLoaded` is false): the property keeps its default and
    is marked not loaded when tracked, as EF Core does; project it (`Select(x => x.Embedding)`) to read it.
  - `EF.Functions.Greatest(a, b, ...)` and `Least(...)` are `GREATEST` and `LEAST` with EF Core 11, which translates
    them; EF Core 9 and 10 throw for them, and KetPsi reports KP2004 there.
  - Not translated, as in EF Core (KP2003): `DayOfWeek`, `Ticks`, `AddTicks`, `new DateTime(...)` of the row's values,
    subtracting dates, `Math.Log(x, base)`, `MidpointRounding` overloads and `MathF`. A `new DateTime(2026, 1, 3)` that
    reads no column is a value, as anywhere else.
- Not translatable: comparing a navigation with another navigation (KP2002), or with a value as a whole (`p.Blog == blog`,
  `NotSupportedException` when the query runs; compare the keys); `StringComparison` overloads,
  `ToUpperInvariant`, `Trim(chars)`, `PadLeft`, the indexer `Name[0]`, `ToString()` of enums, dates and decimals, and
  other methods (KP2003); the other `EF.Functions` (KP2004); other collection queries, such as
  `Distinct()`, `First()`, `Take()` or `Contains(entity)` on a collection, an aggregate of a subquery
  (`b.Posts.Sum(p => p.Comments.Count())`), and collections after a `Select`, a `Join` or `GroupBy`, or of an outer
  row inside a collection's condition (KP2005); `<<` and `>>`, and concatenating anything but strings and integers, which C# formats
  differently from SQL (KP2001).
- Null semantics follow C#: `!(b.Views > 10)` keeps rows with null `Views`; two nullable properties are equal when
  both are null; arithmetic with a null is null; a null string concatenates as an empty one. SQL Server's own rules
  still apply where EF Core has them too: string comparisons follow the column's collation (usually case-insensitive),
  and dividing by zero throws a `SqlException`.

**Order keys** are a property of the entity or of a reference navigation (`b => b.Name`, `p => p.Blog.Name`, joined
like a predicate's navigation), or a value computed from them like a predicate's (`p => p.Price * p.Quantity`,
`b => b.Code ?? b.Name`, `b => b.IsActive ? 0 : 1`, `b => b.Score > 5`). A key that reads no column, such as a
constant or a variable, orders nothing, as in EF Core. String methods work as in predicates (`b => b.Name.Length`,
`b => b.Name.ToLower()`), and so do related collections (`b => b.Posts.Count`, `b => b.Posts.Max(p => p.Rating)`,
`b => b.Posts.Any()`). Other collection queries (KP2005) and other methods (KP2003) are not translatable yet;
anything else is KP2008. Computed keys are supported on the
entity query; after a `Select` or `Join`, order by members that read one column or that the projection computes in
SQL (`Select(b => new { b.Id, Score = b.Rating * 2 }).OrderBy(x => x.Score)`), which is computed again in the
ordering, as EF Core writes it.

**Lambdas** must be written at the call site, not passed as variables or method groups (KP1005).

**Method syntax only.** Query syntax over a query (`from b in db.Blogs where b.IsActive select b`) is a build error
(KP1009): the compiler gives interceptors no call to replace in a query expression, so it would run through EF Core's
own pipeline. Write the same query with methods: `db.Blogs.Where(b => b.IsActive)`.

## Include

```csharp
var blogs = await db.Blogs
    .Include(b => b.Owner)                          // reference: joined into the same statement
    .Include(b => b.Posts).ThenInclude(p => p.Tags) // collections: one statement each, by the loaded parents' keys
    .Where(b => b.IsActive)
    .ToListAsync(ct);
```

- Each lambda reads exactly one navigation of its parameter. Continue a path with `ThenInclude`; repeated paths are
  included once.
- References are joined: `INNER JOIN` for a required navigation, `LEFT JOIN` for an optional one. A required
  reference whose target is removed by a query filter drops the row, as in EF Core.
- Collections load with their own statement, using the keys of the parents already read (one JSON parameter). Paging,
  filters and `First`/`Single` on the parent therefore apply exactly. Children come back in key order.
- A collection `Include` appends the entity key to the ordering, as EF Core does, so row order can differ from the
  same query without it.
- `AsSplitQuery()` and `AsSingleQuery()` are accepted and change nothing: KetPsi always loads collections with
  separate statements, which gives the same results.
- Tracking queries attach every entity and mark included navigations as loaded; no-tracking queries set navigations
  in both directions, with a separate instance of a shared reference per row; `AsNoTrackingWithIdentityResolution`
  shares one instance per key and, like the change tracker, connects any two entities the query read that are
  related, even through a navigation that wasn't included.
- Included collections are never null: a property without an initializer gets a `HashSet<T>` (interfaces that can
  hold one) or a `List<T>`, like EF Core. A null getter-only collection throws at runtime; initialize it.
- As in EF Core, a no-tracking query cannot include a navigation and then its inverse
  (`Include(p => p.Blog).ThenInclude(b => b.Posts)` with `AsNoTracking()`): it throws "results in a cycle". Use
  tracking or `AsNoTrackingWithIdentityResolution()`.
- With tracking or identity resolution, a reference included right back (`Include(b => b.Posts).ThenInclude(p => p.Blog)`)
  is EF Core's `NavigationBaseIncludeIgnored` warning, an error by default: drop the `ThenInclude`, as fix-up sets
  `p.Blog` anyway. Configured to log or ignore in `ConfigureWarnings`, it is ignored, as in EF Core.
- `Count`, `LongCount` and `Any` ignore includes.
- Many-to-many navigations (`Include(p => p.Tags)`, `ThenInclude(p => p.Tags)`, either way round) load their targets
  through the join table, with the target's query filters. Tracking queries track the join rows too, as EF Core does,
  so changing the collection and calling `SaveChanges` adds and removes them: a join entity class
  (`UsingEntity<PostTag>(...)`) gets a generated reader in the project that configures it, and a join without a class
  is tracked as EF Core's `Dictionary<string, object>`.
- Filtered includes work as in EF Core, in `Include` and `ThenInclude`, one-to-many and many-to-many:
  `Include(b => b.Posts.Where(p => p.IsPublic).OrderByDescending(p => p.Views).ThenBy(p => p.Id).Skip(1).Take(3))`.
  The operators come in that order, each optional; values and counts can be captured variables. `Skip` and `Take`
  apply per parent, and the children come in the filter's order. With tracking, children the context already tracks
  stay in the collection, as EF Core's fix-up leaves them. The same filter on one navigation twice is fine; two
  different ones throw EF Core's "Only one unique filter per navigation is allowed".
- Chains in one lambda include every navigation on the way, as EF Core does: `Include(c => c.Post.Blog.Author)`,
  through casts (`Include(c => ((Dog)c.Pet).Shelter)`), ending in a collection, filtered at its end
  (`Include(c => c.Post.Blog.Posts.Where(...))`), and followed by `ThenInclude` from the last navigation.
- String paths (`Include("Posts.Comments")`, constant or a variable) are resolved when the query runs, navigations of
  derived types by name too (`Include("Toy")`). A name that is no navigation is EF Core's
  `InvalidIncludePathError` warning, an error by default, configurable in `ConfigureWarnings`.
- Not supported (KP1002): other operators in a filtered include (`Distinct`, `Where` after `Take`), and member access
  after a collection (`Include(b => b.Posts.Select(p => p.Comments))`, which EF Core rejects too).
- `Where` and `OrderBy` through a navigation share the join with an included reference on the same path.
- Navigations configured with `AutoInclude()` in the model are included by every query of the entity, wherever it is
  read: the queried entity, `Find`, an included entity and an entity a projection reads (`Select(m => m.Club)`).
  `IgnoreAutoIncludes()` on the query turns them off; `ExecuteDelete` and `ExecuteUpdate` include none. Navigations
  that auto-include each other in a cycle throw EF Core's "Cycle detected while auto-including navigations", unless
  the query calls `IgnoreAutoIncludes()`.

## Projections

```csharp
var rows = await db.Posts
    .Where(p => p.IsPublished)
    .OrderBy(p => p.Title)
    .Select(p => new { p.Id, p.Title, BlogName = p.Blog.Name, p.Blog.Owner })
    .Take(20)
    .ToListAsync(ct);
```

The null-forgiving operator (`Select(c => c.Note!)`, `OrderBy(b => b.Views!)`) is read through in every lambda, as
EF Core reads it: it only silences the compiler.

- The statement reads only the columns the lambda uses. Results can be anonymous types (nested too), records and
  other constructors, object initializers, `ValueTuple.Create(...)`, or a single member (`p => p.Title`).
- Computed members are computed where EF Core computes them:
  - **In SQL** when they can be translated, like predicates: `p.Title + "!"`, `p.Title.ToUpper()`,
    `Math.Round(p.Price, 2)`, `p.Created.Year`, `p.Created.AddDays(1)`, `p.Views ?? 0`, conditionals, comparisons. So
    `Math.Round` rounds halves away from zero and string methods follow the column's collation, as in EF Core.
  - **In C#** on the values read otherwise, as EF Core evaluates the rest of a final projection on the client:
    interpolated strings, your own static and extension methods, `Math.Max`, lambdas. The largest part of such a
    member that SQL can compute still is (`Format(p.Price * p.Quantity)` computes the product in SQL).
  - Captured variables, fields of the enclosing instance and static members are read when the query runs, so each run
    sees their current values. A `string` method on a null column gives null, as the SQL EF Core sends does; any other
    member of a null value throws, as it does in C#.
- Members read entity properties, follow reference navigations (`p.Blog.Owner.Name`), or are entities themselves
  (`p`, `p.Blog`). Each navigation is joined like an included reference: `INNER JOIN` when required, `LEFT JOIN`
  when optional, with the target's query filters in the join.
- A value read through an optional navigation is null when there is no related entity. For a non-nullable value
  type that throws what `Nullable<T>.Value` throws, as in EF Core; cast it, `(int?)p.Blog.Owner.Id`, to get null.
- Members can be values of related collections, which the database computes as EF Core does:
  `Select(b => new { b.Name, b.Posts.Count, Public = b.Posts.Count(p => p.IsPublic), Top = (int?)b.Posts.Max(p => p.Rating) })`.
  `Any`, `All`, counts and `Sum`, `Average`, `Min` and `Max` work as in predicates, through references
  (`p.Blog.Posts.Count()`) and with conditions on the row (`b.Posts.Any(p => p.Rating > b.MinRating)`). C# can compute
  with them (`b.Posts.Count() * 2`). `Average`, `Min` and `Max` of no rows throw for a non-nullable type, as in EF
  Core; cast to nullable (`(int?)b.Posts.Max(...)`) or use a nullable selector to get null. `Sum` of no rows is 0.
- After a `Select` with such values, `Where`, orderings and aggregates can't read them yet (KP2001, KP1007): filter
  and order by the collection before the `Select`. `Min` and `Max` of an enum or a converted type, and these values
  in a `Join` result or a `Select` on groups, are KP2009.
- Members can be related collections themselves:
  `Select(b => new { b.Name, b.Posts, Titles = b.Posts.Where(p => p.IsPublic).OrderBy(p => p.Title).Select(p => p.Title).ToList() })`.
  - Each collection is loaded with one more statement after the rows, by the keys of their parents, as an included
    collection is; the related entity's query filters apply.
  - A collection is the navigation itself, or `Where`, `OrderBy`/`ThenBy` (by a property, through references too)
    and one `Select` on it, optionally ending in `ToList()` or `ToArray()`. The element can be the entity, a value, or
    an object of values and references (`p.Blog.Name`, `p.Blog`).
  - Elements without an ordering come in the related entity's key order. A collection is never null: a parent without
    related rows gets an empty one. `b.Posts` of an `ICollection<T>` navigation is a `HashSet<T>`, as in EF Core.
  - Projected entities and elements are tracked or identity-resolved as the query asks: a tracked
    `new { b, b.Posts }` also fills `b.Posts`.
  - A set of the context is a collection too when its first `Where` matches its keys with the queried entity's,
    loaded by them as a navigation is: `db.Posts.Where(p => p.BlogId == b.Id).OrderBy(p => p.Title).Select(p => p.Title).ToList()`.
  - Not supported yet (KP2009): `Skip`, `Take`, `Distinct`, `First` and other operators inside the collection,
    lambdas that read the projected row (`b.Posts.Where(p => p.Rating > b.MinRating)`), collections inside a
    collection's `Select`, and an ordered collection without `ToList()` or `ToArray()`. Many-to-many navigations work
    (`p.Tags.Select(t => t.Name).ToList()`), loaded through the join table; as in EF Core, their join rows aren't
    tracked.
    `Distinct` after such a `Select` is KP1007, as EF Core throws.
- Projected entities are tracked, identity-resolved and get the includes below them, as in EF Core:
  `Include(p => p.Blog).ThenInclude(b => b.Posts).Select(p => p.Blog)` loads each blog's posts. Includes of
  entities the projection doesn't select are ignored. Without tracking or identity resolution, every projected
  entity is its own instance and nothing is connected.
- A projection with entities reads every row before returning any; one with only columns streams them.
- After `Select`, `Skip`, `Take`, `Distinct`, aggregates and terminals are allowed.
  `Skip`/`Take` after `Select` page the entity rows, so they give the same rows as before it.
- `Where`, `OrderBy`/`ThenBy`, another `Select`, `Join` and the terminals' predicates (`Count(x => ...)`,
  `First(x => ...)`, ...) can follow a `Select` when they read only its members that are entities or columns as they
  are, before any paging: `Select(p => new { p, p.Blog }).Where(x => x.Blog.Rating > 1)`
  is `WHERE` on the blog's column. A member that is computed, or anything after `Skip`, `Take` or `Distinct`, is
  KP1007; filter and order before the `Select` instead.
- `Distinct` after `Select` compares the projected columns in SQL, so it can't follow members computed in C# (KP1007);
  members computed in SQL are fine.
  An aggregate after `Select` needs a projection of one property.
- `Count`, `LongCount` and `Any` ignore the projection, so they don't join its navigations, as in EF Core: with a
  required, filtered reference, `Count()` can be higher than `ToList().Count`.
- Not supported yet (KP2009): calling methods of the enclosing instance or projecting `this` (compute the value
  first), types or members the generated code cannot reach (private nested types and methods), and aggregate
  selectors that compute (`Sum(o => o.Price * o.Quantity)`).
- The indexed overload `Select((x, i) => ...)` is not supported (KP1006).

## Raw SQL

```csharp
var blogs = await db.Blogs
    .FromSql($"SELECT * FROM dbo.Blogs WHERE Rating >= {minimum}")   // each value becomes a parameter
    .Where(b => b.IsActive)
    .Include(b => b.Posts)
    .ToListAsync(ct);

var fromProcedure = db.Blogs.FromSqlRaw("EXEC dbo.GetBlogs {0}", minimum).AsNoTracking().ToList();
```

- The SQL is a runtime value, so nothing about it is checked at build time; the operators after it are translated as
  on any query.
- As in EF Core, SQL that nothing composes over runs exactly as written, and its columns are read by name, ignoring
  case and order; extra columns are ignored and a missing one throws "The required column 'X' was not present".
  Tracking operators and `IgnoreQueryFilters` don't compose. Anything else does, and so does a query filter on the
  entity: the SQL becomes a derived table, `SELECT ... FROM (your SQL) AS [t0] WHERE ...`.
- Only SQL that starts with `SELECT` (after whitespace and comments) can be composed over. A stored procedure call
  (`EXEC`), `WITH ...` or a leading `(` runs only as written; composing over it throws EF Core's "non-composable SQL"
  error. Call `AsEnumerable()` after an uncomposed `ToList()` to filter in memory instead. An entity with a query
  filter composes too, so call `IgnoreQueryFilters()` to run a stored procedure for it.
- Interpolated values and `{0}` placeholders become parameters `@p0`, `@p1`, ... in order, never concatenated into
  the SQL; a `DbParameter` argument is sent as it is, and the query's own parameters never take its name.
  `FromSqlRaw` without arguments sends braces as written.
- It composes with everything: `Where` (navigations too), `Include`, `Select`, `GroupBy`, `First`, `Count`,
  `ExecuteDelete` (by the keys the SQL selects) and `Join`, whose inner side can be `FromSql` too.

`db.Database.SqlQuery<T>($"...")` and `SqlQueryRaw<T>("...", args)` read scalars and types that aren't entities, with
the same rules for parameters, composing and non-composable SQL:

```csharp
var ids = db.Database.SqlQuery<int>($"SELECT Id AS Value FROM dbo.Blogs").Where(id => id > minimum).ToList();
var rows = db.Database.SqlQuery<BlogRow>($"EXEC dbo.BlogRows").ToList();   // public sealed record BlogRow(int Id, string Name);
```

- A scalar (`int`, `string`, `int?`, an enum, ...) is read from the first column when the SQL runs as written, and from
  the column named `Value` when something composes over it, as in EF Core; name the column `Value` to compose.
- A class or record is read from the columns named like its properties, ignoring case and order, through an object
  initializer or a constructor whose parameters are its properties. A missing column throws "The required column 'X'
  was not present". A null in a non-nullable column throws, as in EF Core: what `Nullable<T>.Value` throws for a
  scalar, the provider's error for a property; use `int?` or `string?` for columns that can be null.
- `Where`, `OrderBy`, `Select`, paging, `Distinct`, aggregates and the terminals, with or without a predicate, work
  on the result's members, such as `rows.Where(r => r.Id > 1).Select(r => r.Name)` or `ids.Count(v => v > 1)`.
  Results are never tracked.
- Not supported (KP1004): a type with navigation properties (EF Core rejects it too; use `FromSql` on its set), a
  collection, or a type without an accessible parameterless constructor or one whose parameters are its properties.

## Join

```csharp
var rows = await db.Posts
    .Join(db.Blogs.Where(b => b.IsActive), p => p.BlogId, b => b.Id, (p, b) => new { p, b })
    .Where(x => x.b.Rating > minimum)
    .OrderBy(x => x.b.Name).ThenByDescending(x => x.p.Title)
    .Select(x => new { x.p.Title, Blog = x.b.Name })
    .ToListAsync(ct);
```

- `INNER JOIN` on the keys, as EF Core: a property on each side, or anonymous types of them for composite keys
  (`p => new { A = p.BlogId, B = p.Lang }`). The outer key can read through reference navigations; the inner key is a
  property of the inner entity itself. `(int?)` casts on keys are fine.
- The inner sequence is a `DbSet` of the same context, optionally with `Where`, `WhereIf`, the tracking operators and
  `IgnoreQueryFilters`; its query filters go in `ON`, its predicates in `WHERE`. Another context throws EF Core's
  "Cannot use multiple context instances" error.
- The outer query can have any operators before the join; paging before it joins a derived table, as in EF Core.
- The result selector is a projection of both sides: columns, the entities themselves (tracked like any projected
  entity), computed members. A navigation of the inner entity (`b.Owner.Name`) is KP2009; join that entity too.
- After the join: `Where`, `OrderBy`, `Select` and further joins reading through the result (`x.b.Rating`, a second
  `Join(db.Posts, x => x.b.Id, o => o.BlogId, ...)`), then paging, `Distinct`, aggregates and terminals. `Count` keeps
  the join, so it counts the joined rows.
- Write joins in method syntax: query syntax (`from p in db.Posts join b in db.Blogs ...`) is KP1009.
- Not supported (KP2012): an inner sequence that is not a filtered `DbSet` (a list, or one with `OrderBy` or `Take`),
  inner keys through navigations, and computed keys.

### Left joins

```csharp
var rows = await db.Blogs
    .GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, posts) => new { b, posts })
    .SelectMany(x => x.posts.DefaultIfEmpty(), (x, p) => new { x.b.Name, Post = (int?)p!.Id, Title = p == null ? "none" : p.Title })
    .ToListAsync(ct);
```

- `GroupJoin` followed by `SelectMany` over its group is a join, as in EF Core: `LEFT JOIN` when the group is read
  through `DefaultIfEmpty()`, `INNER JOIN` without it. Keys and the inner sequence follow `Join`'s rules; the inner
  query filters and `Where` go in `ON`, so outer rows without a match stay.
- `GroupJoin`'s result selector pairs the outer row with its group (`(b, posts) => new { b, posts }`); `SelectMany`'s
  result selector is a projection of the row and the joined entity, which is null for an outer row without a match.
- A missing row reads as EF Core reads it: `(int?)p!.Id` and `p!.Title` are null, `p == null` tests its key, and a
  non-nullable member (`p!.Views`) throws what `Nullable<T>.Value` throws.
- After it: `Where` (`x.p == null` finds the outer rows without a match), orderings (`ThenBy(x => x.Post)` of a
  `(int?)` member too), further joins, paging, aggregates and terminals.
- .NET 10's `LeftJoin(inner, outerKey, innerKey, (b, p) => ...)` is the same left join, on EF Core 10 and later.
- `RightJoin(inner, outerKey, innerKey, (p, b) => ...)` keeps every inner row, with the outer entity missing (null, as
  a left join's is) when nothing matches. It follows EF Core 11 on every version: the outer query's `Where` and query
  filters apply before the join, so they only decide which outer rows match. EF Core 10 applies the outer query's
  filters after the join, which drops the inner rows without a match; KetPsi doesn't. The outer query must be a
  filtered `DbSet` (`Where`, `WhereIf`, the tracking operators, `IgnoreQueryFilters`), else KP2012.
- A `GroupJoin` of the queried entity whose result selector reads its group through counts, aggregates, tests or
  collections is a `Select`, as in EF Core: `(b, posts) => new { b.Id, Count = posts.Count(), Any = posts.Any(),
  Max = posts.Max(p => (int?)p.Id), Titles = posts.Select(p => p.Title).ToList(), Posts = posts.ToList() }`. The
  group is the inner query's rows whose keys match the row's (a correlated subquery, or a collection loaded by key);
  the inner query's `Where` applies to aggregates, and a collection of the group needs a whole set. Operators after
  it read the projection's columns, as after a `Select`.
- Not supported: `SelectMany` reading anything but the group (`x.posts.Where(...)`), a `GroupJoin` after a
  projection or a join that uses its groups directly, and an inner `Where` through a navigation (KP2012 at build
  time, or `NotSupportedException`).

### SelectMany

```csharp
var titles = await db.Blogs.SelectMany(b => b.Posts.Where(p => p.IsPublic)).Select(p => p.Title).ToListAsync(ct);
var pairs = await db.Blogs.SelectMany(b => b.Posts.DefaultIfEmpty(), (b, p) => new { b.Name, Post = (int?)p!.Id }).ToListAsync(ct);
var grid = await db.Blogs.SelectMany(b => db.Tags, (b, t) => new { b.Id, Tag = t.Id }).ToListAsync(ct);
```

- Over a collection navigation it joins on the navigation's keys, as EF Core: `INNER JOIN`, or `LEFT JOIN` with
  `DefaultIfEmpty()`. `Where` calls on the collection filter the joined rows (in `ON` for a left join); the target's
  query filters apply. Without a result selector each result is the joined entity, and the operators after it work on it
  (`SelectMany(a => a.Blogs).SelectMany(b => b.Posts)` chains the joins).
- Of another set of the context (`b => db.Tags`, optionally with `Where`) it is a `CROSS JOIN`, and with
  `DefaultIfEmpty()` a `LEFT JOIN`.
- Correlated: a `Where` on the collection, of a set or a navigation, can read the outer row, as in EF Core:
  `db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id && p.Views > b.Rating * 5), ...)`. The rows are those
  of EF Core's `CROSS APPLY`, or `OUTER APPLY` with `DefaultIfEmpty()`; KetPsi writes the condition in the join.
- Ordered and paged per outer row: `b.Posts.Where(...).OrderBy(...).ThenBy(...).Skip(n).Take(m)`, each optional and in
  that order, then optionally `DefaultIfEmpty()`, on a navigation (many-to-many ones too) or a set. Each outer row gets
  its own first rows, as with EF Core's `ROW_NUMBER()` partitions; KetPsi applies a derived table to each outer row
  (`CROSS APPLY`, `OUTER APPLY` with `DefaultIfEmpty()`).
- After a `Select` or a join, a correlated `Where` reads the row's columns and entities:
  `db.Blogs.Select(b => new { b.Id, b.Name }).SelectMany(x => db.Posts.Where(p => p.BlogId == x.Id), ...)` and
  `...Join(...).SelectMany(x => db.Comments.Where(c => c.PostId == x.p.Id), ...)`, with orderings after it.
- Not supported (KP2012): a correlated `Where` that reads a computed member of the row, other operators on the
  collection or out of order (`Take(2).OrderBy(...)`), a collection that is not a
  navigation or a set (`new[] { ... }`), and the indexed overload. Over a many-to-many navigation (`p => p.Tags`) it
  joins the join table and then the targets; with `DefaultIfEmpty()` and no paging it throws `NotSupportedException`.

## GroupBy

```csharp
var stats = await db.Posts
    .Where(p => p.IsPublished)
    .GroupBy(p => new { p.BlogId, p.Blog.Name })
    .Where(g => g.Count() > 1)
    .Select(g => new { g.Key.Name, Posts = g.Count(), Likes = g.Sum(p => p.Likes), Recent = g.Count(p => p.Year >= year) })
    .OrderByDescending(x => x.Likes)
    .Take(10)
    .ToListAsync(ct);
```

- Keys: a property, one through reference navigations (`p => p.Blog.Name`, joined like an included reference), a value
  the database computes from the row (`o => o.CreatedAt.Year`, `o => o.Price > 100`, `o => o.Quantity / 10`,
  `o => o.Name.Substring(0, 1)`, `o => o.Discount ?? 0`), or an anonymous type of them
  (`o => new { o.CreatedAt.Year, o.CreatedAt.Month }`). The rows are grouped by the expression itself; a null in a
  computed key read into a non-nullable type throws, as in EF Core. A type test (`a => a is Cat`) is a key too. A
  constant key (`o => 1`, or a captured variable) and one that reads a collection (`b => b.Posts.Count()`,
  `x => x.Tags.Count`), which SQL Server can't group by itself, are computed in a derived table first and grouped by
  its column, as EF Core does. A computed key can be an enum (`b => b.Rating > 3 ? Status.Published : Status.Draft`),
  and one that selects a converted column stores its constants as the column does
  (`t => t.IsOpen ? t.Priority : Priority.Low`). `ValueTuple.Create` keys are KP2010, as EF Core cannot translate them
  either. The groups of a computed key can be returned too: each row reads its key as it is grouped by.
- An entity through reference navigations (`p => p.Blog`) or a complex type (`c => c.Balance`, `c => c.Home.Country`)
  is a key too, grouped by each of its columns as EF Core groups it: read its members (`g.Key.Name`,
  `g.Key.Currency`), not the key as a whole (KP2011). The groups themselves can be returned
  (`db.Posts.GroupBy(p => p.Blog).ToList()`): each row reads the key as a projection reads the entity or the complex
  value, tracked and identity-resolved as EF Core tracks it, and a group starts where its columns change.
- `GroupBy` right after a `Select` of the entity query groups the entities with the `Select` as their element selector,
  as EF Core does: `Select(o => new { o.CategoryId, o.Price }).GroupBy(x => x.CategoryId).Select(g => new { g.Key,
  Max = g.Max(x => x.Price) })`. The key reads the members the `Select` selects as properties (or computes from them);
  the aggregates read those members. `Where` and orderings between the `Select` and the `GroupBy` read its members
  too: the conditions filter the entities first, and the orderings are dropped, as in EF Core. An element selector on
  such a `GroupBy` reads those members (`Select(p => new { p.BlogId, p.Id }).GroupBy(x => x.BlogId, x => x.Id)`); one
  that computes from them is KP2010.
- Group values: `g.Key` and its members, `g.Count()`, `g.LongCount()`, `g.Count(predicate)` and
  `g.Where(predicate).Count()` (`COUNT(CASE WHEN ...)`, whose predicate can read through references and compare with
  the key, computed keys too (`GroupBy(b => b.Rating % 3)` then `g.Count(b => b.Rating - 1 == g.Key)`, the key's
  expression computed for the row, or one that reads a variable, `GroupBy(b => b.Rating + offset)`, written as it is
  grouped by): `g.Count(p => p.Blog.IsActive)`,
  `g.Count(p => p.Id > g.Key * 100)`), `g.Sum/Average/Min/Max(x => x.Property)` and of a value
  computed from the element (`g.Sum(x => x.Price * x.Quantity)`, `g.Max(x => x.Name.Length)`) or read through its
  references (`g.Max(p => p.Blog.Rating)`, joined with `LEFT JOIN` so the group keeps rows without one, as EF Core's
  correlated subquery does) or a collection of it (`g.Sum(p => p.Comments.Count)`, computed in a derived table first,
  which SQL Server needs to aggregate it, as EF Core does), and
  `g.Select(x => x.Property).Distinct().Count()` (`COUNT(DISTINCT ...)`), and the statistics of `EF.Functions`:
  `StandardDeviationSample`, `StandardDeviationPopulation`, `VarianceSample` and `VariancePopulation` of `g` with an
  element selector or of `g.Select(x => x.Price)` (`STDEV`, `STDEVP`, `VAR`, `VARP`, a `double?`, as EF Core reads
  them). With an element selector that reads one
  property, `g.Sum()`, `g.Max()` and the rest work without a selector. The SQL is EF Core's.
- A `Select` on the groups can compute in C# from those values (`g.Key + "!"`, `g.Count() * 2`), as projections do.
  EF Core 10 computes some of these in SQL instead: `g.Key + "!"` on an enum key gives `"0!"` there and `"Draft!"`
  in KetPsi and EF Core 9.
- `Where` on the groups, before or after the `Select`, becomes `HAVING`; `OrderBy`/`ThenBy` on keys and aggregates,
  before or after it, becomes `ORDER BY`. After the `Select` they read members that are a key part or an aggregate as
  they are. Then page, `Distinct`, aggregate (`Select(g => g.Count()).Max()`) and take the first, as after any `Select`.
- `Count()`, `LongCount()` and `Any(predicate)` of the groups count them through a derived table or `EXISTS`.
- An ordering before `GroupBy` is dropped, as in EF Core; `Skip`/`Take` before it group the page.
- `GroupBy(...).ToList()` and `foreach` return the groups themselves: the rows are read ordered by the key and grouped
  where the key changes, so the order inside a group is the database's, as in EF Core. Elements are tracked and
  identity-resolved like any queried entity, and get the includes before the `GroupBy`. After `Where` or `OrderBy` on
  the groups, they can only be selected from (KP1008). As in EF Core, a null in a nullable value-type key (`int?`)
  throws what `Nullable<T>.Value` throws when the groups are returned directly; a `Select` on the groups reads
  the null key.
- A `Select` on the groups can read their rows: `g.ToList()`, `g.ToArray()`, `g.First()`, `g.FirstOrDefault()`,
  `g.Last()`, `g.LastOrDefault()`, `g.ElementAt(n)` and `g.ElementAtOrDefault(n)`, after `Where`, `OrderBy`/`ThenBy`,
  one `Select`, `Skip` and `Take` on the group (`g.OrderBy(x => x.Price).Select(x => x.Name).Last()`,
  `g.OrderBy(x => x.Id).Skip(1).Take(2).ToList()`). They load with one more statement over the grouped rows, matched
  to the groups by key, as EF Core joins them: the rows come in the given order, then the entity's key; only the rows
  the paging keeps are read and tracked; `Last` needs an ordering, which it reverses; and the group of a null key gets
  no rows, as EF Core's join gives it none. With an element selector, the rows are its elements, filtered, ordered
  and selected by the element or its members, as `Where` and `Select` after a `Select` read a projection's members
  (`GroupBy(p => p.BlogId, p => p.Title)...g.Where(t => t != "x").OrderBy(t => t).ToList()`,
  `GroupBy(p => p.BlogId, p => new { p.Id, p.Title })...g.OrderBy(x => x.Id).Select(x => x.Title).ToList()`). An
  element selector that computes one value from the entity's columns or through a navigation, `GroupBy(b => b.Status,
  b => b.Rating * factor)` or `GroupBy(p => p.BlogId, p => p.Blog.Rating * factor)`, reading a variable or not, is computed by the database with the `GroupBy`'s values: its rows are filtered,
  ordered, paged and selected (`g.Where(v => v > limit).OrderBy(v => v).Select(v => v.ToString()).ToList()`),
  counted with a predicate (`g.Count(v => v > limit)`) and aggregated (`g.Sum()`, `g.Max(v => v)`); a navigation it
  reads is joined in each statement that reads the rows.
- A member of the row `First`, `Last` or `ElementAt` reads, `g.OrderBy(p => p.Id).First().Title` or
  `g.First().Blog.Name`, is read as that column alone, as EF Core reads it: the entity is neither loaded nor tracked.
  When the row isn't there (`FirstOrDefault` after a `Where`), a reference-type or nullable member is null, and a
  non-nullable value-type member throws what `Nullable<T>.Value` throws, as EF Core does.
- Operators other than the ones above on the groups are KP1008.

## Tracking

Same behavior as EF Core:

- Default tracking queries attach rows as `Unchanged`, with shadow property values, so `SaveChanges` works after
  load-modify.
- A second query returns the instance already tracked for that key, **not refreshed** with database values.
- `AsNoTrackingWithIdentityResolution()` returns one instance per key within a query and tracks nothing.
- Keyless entities are never tracked.
- Scalar terminals (`Count`, `Any`) never track.

## EF Core fallback (opt-in, not for Native AOT)

`<KetPsiEfCoreFallback>true</KetPsiEfCoreFallback>` in the project turns untranslatable queries from build errors into
KP0010 warnings, and EF Core runs each such query as a whole. Prefer rewriting the query so KetPsi translates it; use
the fallback for queries that can't be rewritten yet.

- Only a query written as **one expression starting at `db.X`, `db.Set<X>()` or `db.Database`** falls back. If the
  failing operator follows a variable that holds a KetPsi query, the build fails with KP0011: inline the query.
- `PublishAot` turns the switch off (KP0012): queries must translate for Native AOT.
- Model diagnostics (KP3xxx) never fall back.

## Batches and pages

Use these instead of running a count and a page, or several independent queries, one after another:

```csharp
Page<Post> page = await db.Posts.Where(p => p.BlogId == id).OrderBy(p => p.Id)
    .ToPageAsync(pageNumber, pageSize, ct);        // Items, PageNumber, PageSize, TotalCount, TotalPages

var batch = db.CreateQueryBatch();
var count = batch.Count(db.Posts.Where(p => p.BlogId == id));
var posts = batch.ToList(db.Posts.Where(p => p.BlogId == id).Include(p => p.Tags));
var blog = batch.Single(db.Blogs.Where(b => b.Id == id));
await batch.ExecuteAsync(ct);                       // or batch.Execute()
use(count.Value, posts.Value, blog.Value);
```

- `pageNumber` starts at 1; order the query before `ToPageAsync`, as for `Skip`/`Take`.
- Batch terminals: `ToList`, `ToArray`, `First(OrDefault)`, `Single(OrDefault)`, `Count`, `LongCount`, `Any`, `Min`,
  `Max`, and `Sum`/`Average` of `int`, `long`, `decimal`, `double`, `float`, nullable or not (pass a `Select` of one
  property). Pass the query
  without its terminal; predicates go in `Where`.
- `result.Value` before `ExecuteAsync` throws; `First`/`Single` errors throw from `Value`, not from `ExecuteAsync`.
  A batch runs once; queries must come from the batch's context.
- Each query behaves as if it ran alone (tracking, includes, filters). Included and projected collections cost one more
  round trip each, after the batch. One query can't use another's results; use a join or a subquery instead.
- Statements run with the connection's isolation level; wrap in a transaction for a consistent snapshot.

## Entities and model

- Supported property types: `bool`, `byte`, `short`, `int`, `long`, `float`, `double`, `decimal`, `string`,
  `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid`, `byte[]`, enums, and their nullable forms;
  `Uri`, `IPAddress` and `PhysicalAddress`, which EF Core converts by itself; and any struct or class with a
  converter.
- Value converters work as in EF Core, under Native AOT too: `HasConversion` on a property, `HaveConversion` in
  `ConfigureConventions`, built-in converters such as `HasConversion<string>()` on an enum, and custom ones. Values
  sent to SQL are converted (a converted enum compares as `[State] = @p0` with `'Closed'`, a bool stored as `'Y'`/`'N'`
  as `= 'Y'`), and columns are converted back when read. Structs of your own, such as strongly typed keys
  (`readonly record struct BlogId(int Value)`), need a converter, as EF Core requires; they work as keys, foreign
  keys, in `Include`, `Find`, `Join`, `GroupBy`, `Contains` and projections.
- A class with a converter (`Property(x => x.Contact).HasConversion(e => e.Address, v => new Email(v))` or
  `Properties<Email>().HaveConversion<EmailConverter>()`) is a column, not a navigation: it is read, compared
  (`t.Contact == email`), ordered and projected like a converted struct. The generator finds the converter in the
  project's model configuration; a model in a referenced project names its converted classes for the projects that
  query it (the generator writes `[assembly: KetPsiConvertedType(typeof(Email))]` there, so that project needs the
  KetPsi package too).
- Comparisons and ordering on a converted column use the stored values, as in EF Core: an enum stored as a string
  orders by name, and `Score > 9` on an `int` stored as text compares text. Members of a converted value
  (`b.Id.Value == 1`) can't be translated, as in EF Core (KP2003); compare the whole value (`b.Id == id`).
- Entities need a class with an accessible parameterless constructor (private setters/constructors are fine, KP3004);
  the abstract base of a hierarchy is fine. Shadow properties work.
- Table-per-hierarchy inheritance (EF Core's default) works as in EF Core: a set of the base type reads every row as
  the type its discriminator names, a set of a derived type (`db.Cats`) adds the discriminator filter, and so does a
  base whose discriminator mapping is not complete. Derived types the model names only through
  `HasValue<T>()` or `Entity<T>()` get readers too, and so do classes derived from an entity in a referenced project
  (a model project), since its model may map them. Includes, tracking, query filters on the root, `ExecuteDelete` and
  `ExecuteUpdate` work across the hierarchy. A row with a discriminator no type has throws, as in EF Core.
- Table-per-type (`UseTptMappingStrategy`) and table-per-concrete-type (`UseTpcMappingStrategy`) work like
  table-per-hierarchy for every query, type tests included: KetPsi reads them through a derived table with a computed
  discriminator. Writes follow EF Core: `ExecuteUpdate` may set properties of one table only (TPT: the entity's or a
  base type's table; TPC: a leaf type), `ExecuteDelete` works only on a TPC leaf type, and `FromSql` on such a
  hierarchy throws. Complex types, owned types in the row and primitive collections work in these hierarchies too,
  on the base or on a derived type, as columns of the table of the type that declares them (each concrete type's
  table, for table-per-concrete-type), loaded, filtered, ordered, projected and tracked as in a table-per-hierarchy
  mapping. EF Core 11 queries them; EF Core 9 and 10 throw for them. JSON columns can't be in such a hierarchy, as EF
  Core rejects them there.
- Type tests read the discriminator, as in EF Core: `a is Cat`, `!(a is Cat)`, `a.GetType() == typeof(Dog)` (that type
  only), `OfType<Cat>()` on a query or on a collection navigation (`k.Animals.OfType<Cat>().Any(...)`), and
  `EF.Property<string>(a, "Discriminator")` (`EF.Property` works for any property, shadow ones included, in predicates
  and orderings). A derived type's property is read through a cast in a predicate, an
  ordering or a projection: `((Cat)a).Lives`, `(a as Dog)!.Breed`; `Select(a => a as Cat)` is null for other types. Expression trees have no patterns, so `is not`, `is Cat or Dog` and
  `is Cat c` don't compile in a query; use `!(a is Cat)` and `||`.
- When sibling types both have a property of the same name (`Cat.Color`, `Dog.Color`), a query of their base must
  read it through a cast (`((Dog)a).Color`) or query the derived set (`db.Dogs`); the bare name throws
  `NotSupportedException`.
- A derived type's navigation works through a cast or `as`, as in EF Core: `Include(a => (a as Cat)!.Toy)`,
  `Include(a => ((Dog)a).Collars)`, `ThenInclude(a => (a as Dog)!.Collars)` after a collection of the base type, a
  filtered include through a cast, and in predicates, orderings, `Any`/`Count`, projections (`Select(a => (a as
  Cat)!.Toy)`, `((Dog)a).Collars.Select(...).ToList()`) and `SelectMany(a => ((Dog)a).Collars, ...)`. Rows of other
  types get no related entities, a reference read through it is null for them, and a collection is empty. A
  derived reference is joined with `LEFT JOIN` even when it is required, as rows of other types have none.
- Complex types (`ComplexProperty`, classes and structs, nested too) and owned types in the owner's table
  (`OwnsOne` without `ToJson`) work as in EF Core: their members are columns of the owner's row, named with their
  path (`Home_City`, `Home_Country_Code`). Filter, order, group by, project and `ExecuteUpdate` through them
  (`c.Home.Country.Code == "FR"`, `c.Balance.Amount`, `Select(c => c.Home)`, `SetProperty(c => c.Home.City, ...)`),
  through navigations too (`s.Customer.Home.City`). An optional owned object is null when one of its required
  columns is (`c.Work == null`). Tracking queries track owned objects as entries of their own and mark the navigation
  loaded; complex values are part of their owner. Projecting an owned object on its own in a tracking query throws
  EF Core's "owned entities cannot be tracked without their owner"; use `AsNoTracking()`.
  - A tracking query of complex members (`Select(c => c.Home)`) tracks nothing, as on EF Core 10 and later; EF Core 9
    tracks the whole owner.
- An owned object in a table of its own (`OwnsOne(...).ToTable(...)`) loads with its owner as EF Core loads it,
  joined with `LEFT JOIN` on the owner's key in the same statement, without an `Include`. Filter, order, project and
  `ExecuteUpdate` through it (`s.Office!.Floor > 1`, `SetProperty(s => s.Office!.Floor, 7)`); it is missing when it
  has no row (`s.Office == null`). One type owned by several owners works when at most one of them maps it to a table
  of its own; several such owners throw `NotSupportedException`.
- Owned collections in a table of their own (`OwnsMany` without `ToJson`) load with their owner wherever it is read,
  as in EF Core, without an `Include`: one more statement per query by the owners' keys, ordered by key. In
  conditions (`c.Phones.Any(...)`, `Count`), projections (`c.Phones.Where(...).Select(p => p.Number).ToList()`) and
  `SelectMany(c => c.Phones, ...)` they work like collection navigations. Tracking queries track the owned elements
  with their owner; projecting them on their own in a tracking query throws EF Core's "owned entities cannot be
  tracked without their owner".
- JSON columns work as in EF Core: owned types and owned collections with `ToJson()`, owned collections nested in
  them, and on EF Core 10 and later complex types and complex collections with `ToJson()`. The document is read with
  the row and parsed by generated code (no reflection, Native AOT safe). A member is read with `JSON_VALUE`
  (`c.Prefs!.Theme == "dark"`, ordering, projection), a missing object is a null document (`c.Prefs == null`), and a
  collection is queried with `OPENJSON` (`c.Visits.Any(v => v.Pages > 3)`, `Count`, `c.Prefs!.Alerts.Any(...)`).
  Tracking queries track owned JSON objects and elements as EF Core does (keyed by the owner, elements numbered from
  1). A JSON object projected on its own works without tracking (`Select(c => c.Prefs)`); with tracking an owned one
  throws EF Core 10's message (EF Core 9 words it differently).
  - An element is read by index as EF Core reads it, with `JSON_VALUE` and the index in the path:
    `c.Visits[0].Pages > 3`, `c.Visits[i].Pages` (a captured index), `c.Visits.ElementAt(0).Pages`,
    `c.Prefs!.Alerts[0].On`, in conditions, orderings and projections. A missing element is null: a projection of a
    non-nullable value then throws, as in EF Core; cast it (`(int?)c.Visits[0].Pages`). The index must not read the
    row.
  - A JSON collection is projected filtered, ordered and selected as EF Core reads it
    (`c.Visits.Where(v => v.Pages > 1).OrderBy(v => v.At).Select(v => v.Pages).ToList()`, the elements themselves
    without tracking): its elements load with one more statement over `OPENJSON`, matched to their owners by key,
    in their stored order unless ordered.
  - Objects nested in collection elements (`OwnsOne` inside a `ToJson()` `OwnsMany`, complex types inside a complex
    collection) are read, tracked and queried: `c.Visits.Any(v => v.Device!.Name == "phone")`,
    `c.Visits[0].Device!.Name`. Collections nested in collection elements are read, not queried.
  - Names given with `HasJsonPropertyName` are read and queried as the model names them.
- Primitive collections (`List<string>`, `int[]`), which EF Core stores as JSON arrays, are read by generated code
  and queried with `OPENJSON` as in EF Core: `c.Tags.Contains(tag)`, `c.Scores.Any(s => s > 5)`,
  `c.Tags.Any(t => list.Contains(t))`, `c.Tags.Count`, `c.Scores.Length`, `Count(predicate)`, and `Sum`, `Average`,
  `Min`, `Max` of the values (`c.Scores.Max()`, `c.Scores.Where(s => s > 3).Sum()`), indexing (`c.Scores[0]`,
  `c.Labels[i]`), and filtered or ordered projections (`c.Labels.Where(l => l != tag).ToList()`,
  `c.Scores.OrderBy(s => s).ToArray()`), as EF Core translates them.
  - `ExecuteUpdate` sets a member of a complex type stored as JSON with `JSON_MODIFY` (EF Core 10 and later), the
    members of one document in one assignment; a member of an owned type stored as JSON throws, as EF Core can't
    update it either.
  - A whole complex value is projected as EF Core reads it, structs too (`Select(c => c.Balance)`,
    `new { c.Id, c.Balance }`); a mutable struct stored in one column through a value converter is still read from
    its column.
  - Complex equality compares every column, as EF Core does: `c.Home == home`, `c.Home.Country == new Country { ... }`,
    `c.Balance.Equals(money)` are true when every member is equal; `!=` when one differs. The value must not read the
    row (a captured variable or a `new` with an object initializer). Comparing a navigation to an entity as a whole
    throws `NotSupportedException`; compare its key.
  - Aggregates of complex members inside `GroupBy` work (`g.Sum(c => c.Balance.Amount)`).
  - Complex and owned types of derived types in a table-per-hierarchy mapping (`Car.Engine` on `Vehicle`) are columns
    of the hierarchy's table, read for the rows of that type and queried through the derived set (`db.Cars`) or a cast
    (`((Car)v).Engine.Power`). Two sibling types with a complex or owned property of the same name throw
    `NotSupportedException`.
- Entities not mapped to a table are read as EF Core reads them: from the view of `ToView` (keyless or not; it wins
  over a table mapped too), the SQL of `ToSqlQuery` (a derived table), and the parameterless table-valued function of
  `ToFunction` (`[dbo].[Fn]()`).
- A table-valued function with parameters is queried through its method on the context, as EF Core maps it with
  `HasDbFunction`: `public IQueryable<Gadget> GadgetsOver(int min) => FromExpression(() => GadgetsOver(min));`, then
  `db.GadgetsOver(5).Where(...)`. The call becomes `SELECT * FROM [dbo].[GadgetsOver](@p0)` in a derived table, each
  argument a parameter, and any operator, tracking and the entity's query filters compose over it, as over `FromSql`.
  A method of a context in another assembly, whose body the generator can't read, is intercepted when it returns
  `IQueryable<T>`, and runs as it is when the model maps no function to it. An entity mapped only to such a function
  can't be read any other way: a set of it throws `NotSupportedException`, as EF Core can't query it either.
  `ExecuteUpdate` and `ExecuteDelete` can't write SQL or a function, as EF Core can't, nor a view from EF Core 10 on,
  as EF Core 10 rejects it (EF Core 9 writes through it, and so does KetPsi there).
- Converters are read on `Property(x => x.Name)`, `Properties<T>()`, and `Property("Name")` of a generic
  `EntityTypeBuilder<TEntity>` or of `Entity(typeof(X))` and `Entity("Namespace.X")`, whose property type the build
  finds by name. The builder can be kept in a variable (`var b = modelBuilder.Entity(typeof(X))`), be the lambda's
  parameter of `Entity(typeof(X), b => ...)`, or be passed into a helper method of the project
  (`static void Configure(EntityTypeBuilder b) => b.Property("Tags").HasConversion(...)`): the helper configures the
  entity of each builder its calls pass, which must give the property one type. A builder whose entity the build
  can't know, such as `Entity(type.ClrType)` or a helper called with one, is KP3002. `SqlQuery<T>` reads its results through the converter of
  `configurationBuilder.DefaultTypeMapping<T>().HasConversion(...)`, as EF Core does, composed or not.
- A collection with a converter on its property, such as a `List<string>` stored as one comma-separated string
  (`Property(x => x.Tags).HasConversion(...)`), is a column read and written through the converter, not a primitive
  collection: it is read and projected whole, as EF Core reads it. So is every property of a collection type converted
  in `ConfigureConventions` (`Properties<HashSet<int>>().HaveConversion<NumberSetConverter>()`).
- Query filters (`HasQueryFilter`) are translated at build time with the same predicate rules (KP3005 otherwise) and
  always apply unless `IgnoreQueryFilters()` is used. Values read from the context (for example a tenant id field)
  are fine. A filter can read through reference navigations (`p => !p.Blog.IsDeleted`, `a => a.Category == null ||
  a.Category.Name != "x"`), as EF Core expands them: the related row, with its own filters, is read by key, so a
  missing or filtered-out optional one reads null, and a required one drops the row, as EF Core's inner join does.
  A filter can read a collection too (`c => c.Members.Any(m => m.IsActive)`, `b => b.Posts.Count > 0`), as a
  correlated subquery, with the related entity's own filters.
  Collections in a filter (`b => b.Posts.Any()`) are not supported yet (KP2005); filters that read each other through
  navigations without end throw, as EF Core rejects the cycle.

## Native AOT checklist

1. Generate a compiled model: `dotnet ef dbcontext optimize --output-dir CompiledModels --namespace MyApp.CompiledModel`,
   adding `--nativeaot`, and call `options.UseModel(MyApp.CompiledModel.MyDbModel.Instance)`.
2. Compiled models cannot hold query filters; filters only work under JIT.
3. With a `--nativeaot` compiled model, tracking queries, `Find`, `Include`, `FromSql` and `SaveChanges` all work
   under Native AOT, as do no-tracking queries, `ExecuteDelete` and `ExecuteUpdate`.
4. Keep `InvariantGlobalization` off; SqlClient needs culture data.
5. Expect EF Core's own IL2026/IL3050 warnings on the `DbContext` constructor, and an IL3050 on
   `Enum.GetValues(Type)` in the compiled model of an entity with an enum stored as a string; KetPsi itself adds none.
   Value converters, built-in and custom, run under Native AOT.
6. Decimal comparisons in predicates (`p.Price < 20m`) are safe: the compiler builds them by reflection, and the
   generated interceptor keeps decimal's operator methods for it. Nothing to configure. Values computed in a predicate
   (`p.Price > min - 1`, `p.Name == title.ToUpper()`) are computed by generated C# from the captured variables; the
   expression tree is never compiled, so they run under Native AOT too.
7. A `Select` or `GroupBy` key to an anonymous type, or a `Select` to an object initializer, warns IL2026 in your code
   (`Expression.New` with members, `Expression.Bind`): the compiler builds the lambda's expression tree with
   reflection over the result type's properties. KetPsi never reads that tree, so the warning is harmless and the
   query runs under Native AOT. Records, other constructors, single members and `ValueTuple.Create` don't warn; use one
   of them where trim warnings must stay at zero.
8. `FromSql`, `FromSqlRaw`, `Database.SqlQuery<T>` and `SqlQueryRaw<T>` run under Native AOT:
   their readers are generated, and `SqlQuery<T>` needs no entity in the model. `Database.ExecuteSql` and
   `ExecuteSqlRaw` are EF Core's own (no LINQ to translate) and work under Native AOT too.

## Fixing KP diagnostics

| Id | Fix |
|----|-----|
| KP0002 | Keep `KetPsi.EntityFrameworkCore.Generated` in `InterceptorsNamespaces` |
| KP0010 | A warning with `KetPsiEfCoreFallback`: the query runs through EF Core; rewrite it to remove the fallback |
| KP0011 | Write the query as one expression from the `DbSet` to its terminal so EF Core can run it, or make it translatable |
| KP0012 | Remove `KetPsiEfCoreFallback` from a Native AOT project, or don't publish it with `PublishAot` |
| KP1001 | Rewrite without the operator, or load and finish in memory after `ToList()` |
| KP1002 | Chain references with `.` and continue after a collection with `ThenInclude`; filter with `Where`, then `OrderBy`/`ThenBy`, then `Skip`/`Take` |
| KP1004 | Make the `SqlQuery<T>` result a scalar, or a class or record of column properties without navigations, constructible by generated code |
| KP1005 | Write the lambda inline at the call |
| KP1006 | Use the plain overload (no comparer, no index, no default value) |
| KP1007 | Filter and order before `Select`; after it use `Skip`, `Take`, `Distinct` (no computed members), aggregates of one property, and terminals, plus `Where`, `OrderBy`, `Select`, `Join`, `ExecuteUpdate`, `ExecuteDelete` (of a projected entity) and terminals with a predicate that read its entity and column members and the values it computes in SQL, before any paging (after a `Select` on groups, `Where` and `OrderBy` on keys and aggregates); `GroupBy` after the `Select`, or after `Where` and orderings on its members |
| KP1008 | On groups use `Where`, `OrderBy`/`ThenBy`, `Select`, `Count`, `LongCount`, `Any`, `ToList`, `ToArray`; select the key and aggregates to page or take the first |
| KP1009 | Rewrite the query expression with methods: `where` is `Where`, `orderby` is `OrderBy`/`ThenBy`, `select` is `Select` |
| KP2001–KP2005 | Simplify the predicate to comparisons, arithmetic and the supported string methods on properties (or ones through reference navigations) and values; use `EF.Functions.Like` for patterns; query related collections with `Any`, `All`, counts and aggregates on the entity query |
| KP2006 | No longer reported for entity predicates: two properties can be compared |
| KP2007 | Move the value into a local variable before the query, or make what it calls accessible to the assembly |
| KP2008 | Order by a property, or a value computed from properties with operators, `?:` and `??` |
| KP2009 | Keep projected collections to `Where`, `OrderBy`/`ThenBy` and one `Select`, ending in `ToList()` or `ToArray()`, without reading the projected row; avoid instance methods in projections; aggregate one property; make projected types accessible |
| KP2010 | Group by properties, ones through reference navigations, entities, complex types, values, constants or type tests computed from the row, values that read a collection, or an anonymous type of them |
| KP2011 | Read groups through `g.Key` and its members, aggregates of values of the grouped entity, and their rows with `Where`, `OrderBy`, `Select`, `Skip`, `Take`, then `ToList`, `ToArray`, `First`, `Last`, `ElementAt` or their `OrDefault` forms |
| KP2012 | Join a filtered `DbSet` on properties: properties or navigations on the outer side, the inner entity's own properties on the inner side; `RightJoin` on a filtered `DbSet`; a collection with `Where`, `OrderBy`, `ThenBy`, `Skip`, `Take` in that order |
| KP2013 | Set a mapped property of the updated entity or of an entity it references in `ExecuteUpdate` (`p => p.Title`, `p => p.Blog.Name`; after `Select`, `x => x.p.Title`), with a value the database can compute |
| KP3001–KP3004 | Change the mapping to a supported type and shape; for KP3002, configure the converter with `Property(x => x.Name)`, `Property("Name")` of a generic `EntityTypeBuilder<TEntity>` or of `Entity(typeof(T))`, directly or through a variable, a lambda or a helper method's parameter, or `Properties<T>()` |
| KP3005 | Make the query filter a translatable predicate |
