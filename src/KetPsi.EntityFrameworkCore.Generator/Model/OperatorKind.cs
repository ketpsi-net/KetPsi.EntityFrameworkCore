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
}
