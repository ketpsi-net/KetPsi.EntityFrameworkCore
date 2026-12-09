namespace KetPsi.EntityFrameworkCore.Generator.Model;

/// <summary>The supported operators, each of which gets an interceptor.</summary>
internal enum OperatorKind
{
    Where,
    WhereIf,
    OrderBy,
    OrderByDescending,
    ThenBy,
    ThenByDescending,
    Skip,
    Take,
    AsNoTracking,
    AsNoTrackingWithIdentityResolution,
    AsTracking,
    IgnoreQueryFilters,
    IgnoreAutoIncludes,
    Include,
    ThenInclude,
    AsSplitQuery,
    AsSingleQuery,
    Select,
    GroupBy,
    Distinct,
    Sum,
    Average,
    Min,
    Max,
    ToList,
    ToArray,
    First,
    FirstOrDefault,
    Last,
    LastOrDefault,
    Single,
    SingleOrDefault,
    Count,
    LongCount,
    Any,
    Find,
    ExecuteDelete,
    ExecuteUpdate,
    SetProperty,
    Join,
    FromSql,
    FromSqlRaw,
    SqlQuery,
    SqlQueryRaw,
    OfType,
    GroupJoin,
    SelectMany,
    TagWith,
    TagWithCallSite,
    AsAsyncEnumerable,

    /// <summary><c>ElementAt(n)</c>: the first row after <c>Skip(n)</c>.</summary>
    ElementAt,

    /// <summary><c>ElementAtOrDefault(n)</c>: the first row after <c>Skip(n)</c>, or the default.</summary>
    ElementAtOrDefault,

    /// <summary>A table-valued function's method of the context, which starts a query at the function.</summary>
    FromFunction,

    /// <summary><c>All(predicate)</c>: whether no row fails the predicate.</summary>
    All,

    /// <summary><c>Contains(value)</c>: whether the query has the value, or the entity by its key.</summary>
    Contains,

    /// <summary><c>Reverse()</c>: the query's ordering, reversed.</summary>
    Reverse,

    /// <summary><c>DefaultIfEmpty()</c>: the rows, or one default when there are none.</summary>
    DefaultIfEmpty,

    /// <summary><c>Union(other)</c>: the distinct rows of both queries.</summary>
    Union,

    /// <summary><c>Concat(other)</c>: the rows of both queries.</summary>
    Concat,

    /// <summary><c>Intersect(other)</c>: the rows both queries have.</summary>
    Intersect,

    /// <summary><c>Except(other)</c>: the rows of the query the other doesn't have.</summary>
    Except,
}
