using System.Data.Common;

namespace KetPsi.EntityFrameworkCore.Sql;

/// <summary>
/// Database-specific SQL syntax. The SQL builder composes statements from these fragments,
/// so one implementation per database provider is all a new database needs.
/// </summary>
public interface ISqlDialect
{
    /// <summary>The EF Core provider name (<c>DatabaseFacade.ProviderName</c>) this dialect serves.</summary>
    string ProviderName { get; }

    /// <summary>The literal for boolean <see langword="true"/>.</summary>
    string TrueLiteral { get; }

    /// <summary>The literal for boolean <see langword="false"/>.</summary>
    string FalseLiteral { get; }

    /// <summary>The literal for the empty string, which C# reads a <see langword="null"/> operand of string concatenation as.</summary>
    string EmptyStringLiteral { get; }

    /// <summary>Quotes an identifier, escaping any quote characters inside it.</summary>
    string QuoteIdentifier(string identifier);

    /// <summary>
    /// The literal for a string, such as the discriminator values a table-per-type or table-per-concrete-type query
    /// computes; SQL Server's <c>N'...'</c>, with quotes doubled, by default.
    /// </summary>
    string StringLiteral(string value) => "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>Returns the quoted table name, qualified with the schema when there is one.</summary>
    string QualifyTable(string table, string? schema);

    /// <summary>Returns the placeholder for the parameter at <paramref name="index"/>.</summary>
    string ParameterName(int index);

    /// <summary>
    /// The most parameters one command can send. A batch of queries is split into several commands to stay within it;
    /// SQL Server's limit, 2,100, by default.
    /// </summary>
    int MaxParameters => 2100;

    /// <summary>Returns the concatenation of two strings, neither of them null.</summary>
    string Concat(string left, string right);

    /// <summary>Returns <paramref name="value"/> converted to the store type of <paramref name="type"/>: a C# conversion such as <c>(long)x</c>.</summary>
    /// <param name="value">The SQL of the converted value.</param>
    /// <param name="type">The type converted to, never nullable.</param>
    /// <exception cref="NotSupportedException">The dialect has no store type for <paramref name="type"/>.</exception>
    string Cast(string value, Type type);

    /// <summary>
    /// The value at <paramref name="path"/> of the JSON document <paramref name="json"/>, as <paramref name="storeType"/>,
    /// as EF Core reads a property of an object stored as JSON: <c>JSON_VALUE</c>, cast unless it is text.
    /// </summary>
    string JsonValue(string json, string path, string storeType)
    {
        var value = "JSON_VALUE(" + json + ", '" + path.Replace("'", "''", StringComparison.Ordinal) + "')";
        return storeType.Contains("char", StringComparison.OrdinalIgnoreCase) ? value : "CAST(" + value + " AS " + storeType + ")";
    }

    /// <summary>
    /// A value of the element at <paramref name="index"/> of the JSON array at <paramref name="prefix"/> of
    /// <paramref name="json"/>, at <paramref name="suffix"/> in the element, as EF Core reads <c>x.Visits[i].Pages</c>:
    /// <c>JSON_VALUE</c> with the index written into the path, cast unless it is text.
    /// </summary>
    string JsonElementValue(string json, string prefix, string index, string suffix, string storeType)
    {
        var path = "N'" + prefix.Replace("'", "''", StringComparison.Ordinal) + "[' + CAST(" + index + " AS nvarchar(max)) + N']"
            + suffix.Replace("'", "''", StringComparison.Ordinal) + "'";
        var value = "JSON_VALUE(" + json + ", " + path + ")";
        return storeType.Contains("char", StringComparison.OrdinalIgnoreCase) ? value : "CAST(" + value + " AS " + storeType + ")";
    }

    /// <summary>
    /// The rows of the JSON array at <paramref name="path"/> of <paramref name="json"/>, with the columns of
    /// <paramref name="columns"/> read at their paths, as EF Core queries a collection stored as JSON: <c>OPENJSON</c>.
    /// </summary>
    string JsonRows(string json, string path, IReadOnlyList<(string Name, string StoreType, string Path)> columns)
    {
        var rows = "OPENJSON(" + json + ", '" + path.Replace("'", "''", StringComparison.Ordinal) + "')";
        return columns.Count == 0
            ? rows
            : rows + " WITH (" + string.Join(", ", columns.Select(c => QuoteIdentifier(c.Name) + " " + c.StoreType + " '" + c.Path.Replace("'", "''", StringComparison.Ordinal) + "'")) + ")";
    }

    /// <summary>Returns a string function: <see cref="SqlStringFunction"/> lists its arguments.</summary>
    /// <exception cref="ArgumentException">The arguments do not match the function.</exception>
    string StringFunction(SqlStringFunction function, IReadOnlyList<string> arguments);

    /// <summary>Returns a date and time function: <see cref="SqlDateFunction"/> lists its arguments.</summary>
    /// <exception cref="ArgumentException">The arguments do not match the function.</exception>
    string DateFunction(SqlDateFunction function, IReadOnlyList<string> arguments);

    /// <summary>Returns a math function: <see cref="SqlMathFunction"/> lists its arguments.</summary>
    /// <exception cref="ArgumentException">The arguments do not match the function.</exception>
    string MathFunction(SqlMathFunction function, IReadOnlyList<string> arguments);

    /// <summary>Returns <c>value LIKE pattern</c>, with <c>ESCAPE escape</c> when <paramref name="escape"/> is given.</summary>
    string Like(string value, string pattern, string? escape);

    /// <summary>The literal of the character <see cref="EscapeLikePattern"/> escapes the wildcards with.</summary>
    string LikeEscapeLiteral { get; }

    /// <summary>Escapes the wildcards of <c>LIKE</c> in <paramref name="value"/>, so it matches only itself.</summary>
    string EscapeLikePattern(string value);

    /// <summary>Returns the row-count aggregate: <c>Count</c> or, when <paramref name="isLong"/>, <c>LongCount</c>.</summary>
    string Count(bool isLong);

    /// <summary>
    /// Returns the aggregate that counts the rows of a group where <paramref name="condition"/> is true:
    /// <c>g.Count(predicate)</c>, or <c>LongCount</c> when <paramref name="isLong"/>.
    /// </summary>
    string ConditionalCount(string condition, bool isLong);

    /// <summary>
    /// Returns the aggregate that counts the distinct non-null values of <paramref name="column"/>:
    /// <c>g.Select(x =&gt; x.Property).Distinct().Count()</c>, or <c>LongCount</c> when <paramref name="isLong"/>.
    /// </summary>
    string DistinctCount(string column, bool isLong);

    /// <summary>Wraps <paramref name="subquery"/> in a statement that returns one boolean: whether it has any row.</summary>
    string Exists(string subquery);

    /// <summary>
    /// Returns the statement that deletes the rows of the table aliased <paramref name="alias"/> that
    /// <paramref name="from"/> selects: <c>ExecuteDelete</c>.
    /// </summary>
    /// <param name="alias">The quoted alias of the table to delete from.</param>
    /// <param name="from">The table with its alias, the joins and the <c>WHERE</c> clause, as after <c>FROM</c>.</param>
    string Delete(string alias, string from);

    /// <summary>
    /// Returns the statement that sets <paramref name="assignments"/> on the rows of the table aliased
    /// <paramref name="alias"/> that <paramref name="from"/> selects: <c>ExecuteUpdate</c>.
    /// </summary>
    /// <param name="alias">The quoted alias of the table to update.</param>
    /// <param name="assignments">Each <c>column = value</c>, in the order of the setters.</param>
    /// <param name="from">The table with its alias, the joins and the <c>WHERE</c> clause, as after <c>FROM</c>.</param>
    string Update(string alias, IReadOnlyList<string> assignments, string from);

    /// <summary>
    /// Returns the select expression that computes <paramref name="function"/> over <paramref name="column"/>, with
    /// EF Core's semantics: a <c>Sum</c> of no rows is zero of <paramref name="valueType"/>, and an <c>Average</c> of
    /// integers is computed in floating point.
    /// </summary>
    string Aggregate(AggregateFunction function, string column, AggregateValueType valueType);

    /// <summary>Returns the clauses that apply <c>Skip</c> and <c>Take</c>.</summary>
    /// <param name="offsetParameter">The SQL for the <c>Skip</c> count, a parameter or an integer literal; or <see langword="null"/>.</param>
    /// <param name="limitParameter">The SQL for the <c>Take</c> count, a parameter or an integer literal; or <see langword="null"/>.</param>
    /// <param name="hasOrderBy">Whether the statement already has an <c>ORDER BY</c>.</param>
    SqlPaging Paging(string? offsetParameter, string? limitParameter, bool hasOrderBy);

    /// <summary>
    /// Returns a predicate that is true when <paramref name="column"/> equals a value in the list
    /// passed as <paramref name="listParameter"/>.
    /// </summary>
    /// <param name="column">The quoted column.</param>
    /// <param name="listParameter">The parameter holding the value from <see cref="CreateListParameterValue"/>.</param>
    /// <param name="storeType">The column's store type, used to type the list elements.</param>
    string InList(string column, string listParameter, string storeType);

    /// <summary>
    /// Returns a predicate that is true when the <paramref name="columns"/>, taken together, equal one of the tuples
    /// passed as <paramref name="listParameter"/>. Loads included collections whose foreign key has several columns.
    /// </summary>
    /// <param name="columns">The quoted columns, in tuple order.</param>
    /// <param name="listParameter">The parameter holding the value from <see cref="CreateTupleListParameterValue"/>.</param>
    /// <param name="storeTypes">The columns' store types, in tuple order.</param>
    string InTupleList(IReadOnlyList<string> columns, string listParameter, IReadOnlyList<string> storeTypes);

    /// <summary>Converts tuples of values into the single parameter value <see cref="InTupleList"/> expects.</summary>
    /// <exception cref="NotSupportedException">A value has a type the dialect cannot pass in a list.</exception>
    object CreateTupleListParameterValue(IEnumerable<IReadOnlyList<object?>> tuples);

    /// <summary>Sets the parameter's database type and facets so the value compares like the column it's compared with.</summary>
    /// <param name="parameter">The parameter, with its value already set.</param>
    /// <param name="storeType">
    /// The store type of the compared column, such as <c>nvarchar(100)</c>; or <see langword="null"/> when the value is not
    /// compared with a column, such as a paging count or a <c>Contains</c> list.
    /// </param>
    void ConfigureParameter(DbParameter parameter, string? storeType);

    /// <summary>Converts the values of a <c>Contains</c> list into the single parameter value <see cref="InList"/> expects.</summary>
    /// <exception cref="NotSupportedException">A value has a type the dialect cannot pass in a list.</exception>
    object CreateListParameterValue(IEnumerable<object?> values);
}
