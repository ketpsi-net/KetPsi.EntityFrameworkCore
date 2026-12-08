namespace KetPsi.EntityFrameworkCore.Query;

/// <summary>
/// <c>IgnoreAutoIncludes()</c>: the query includes no navigation the model configures with <c>AutoInclude()</c>, only
/// those it includes itself, as in EF Core. It changes nothing else.
/// </summary>
internal sealed class IgnoreAutoIncludesNode(QueryNode parent) : QueryNode(parent);
