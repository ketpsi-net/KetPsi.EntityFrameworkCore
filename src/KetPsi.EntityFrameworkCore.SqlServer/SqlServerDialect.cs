using System.Buffers;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using KetPsi.EntityFrameworkCore.Sql;

namespace KetPsi.EntityFrameworkCore.SqlServer;

/// <summary>SQL Server syntax for KetPsi queries.</summary>
public sealed class SqlServerDialect : ISqlDialect
{
    /// <summary>The EF Core provider name of Microsoft.EntityFrameworkCore.SqlServer.</summary>
    public const string SqlServerProviderName = "Microsoft.EntityFrameworkCore.SqlServer";

    private const string ParameterPrefix = "@p";
    private const string NoOrderBy = "(SELECT 1)";

    // OPENJSON parses these into the matching SQL Server types.
    private const string DateTimeFormat = "yyyy-MM-ddTHH:mm:ss.fffffff";
    private const string DateTimeOffsetFormat = "yyyy-MM-ddTHH:mm:ss.fffffffzzz";
    private const string DateOnlyFormat = "yyyy-MM-dd";
    private const string TimeOnlyFormat = "HH:mm:ss.fffffff";
    private const string TimeSpanFormat = @"hh\:mm\:ss\.fffffff";

    private const string MaxFacet = "max";

    // EF Core 11 sends ExecuteDelete after SET NOCOUNT OFF, so its row count is right on a server that has NOCOUNT on.
    private const int EfCoreMajorWithNoCountOff = 11;
    private const string NoCountOff = "SET NOCOUNT OFF; ";
    private const int MaxSize = -1;

    // Store types whose parameter type has no facets to set.
    private static readonly bool SetsNoCountOff =
        typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly.GetName().Version?.Major >= EfCoreMajorWithNoCountOff;

    private static readonly Dictionary<string, DbType> SimpleTypes = new(StringComparer.Ordinal)
    {
        ["bit"] = DbType.Boolean,
        ["tinyint"] = DbType.Byte,
        ["smallint"] = DbType.Int16,
        ["int"] = DbType.Int32,
        ["bigint"] = DbType.Int64,
        ["real"] = DbType.Single,
        ["float"] = DbType.Double,
        ["uniqueidentifier"] = DbType.Guid,
        ["date"] = DbType.Date,
        ["time"] = DbType.Time,
        ["datetime"] = DbType.DateTime,
        ["smalldatetime"] = DbType.DateTime,
        ["datetime2"] = DbType.DateTime2,
        ["datetimeoffset"] = DbType.DateTimeOffset,
    };

    // The store types C# conversions cast to, as EF Core maps the CLR types by default.
    private static readonly Dictionary<Type, string> CastTypes = new()
    {
        [typeof(bool)] = "bit",
        [typeof(byte)] = "tinyint",
        [typeof(short)] = "smallint",
        [typeof(int)] = "int",
        [typeof(long)] = "bigint",
        [typeof(float)] = "real",
        [typeof(double)] = "float",
        [typeof(decimal)] = "decimal(18,2)",
        [typeof(string)] = "nvarchar(max)",
        [typeof(Guid)] = "uniqueidentifier",
        [typeof(DateTime)] = "datetime2",
        [typeof(DateTimeOffset)] = "datetimeoffset",
        [typeof(DateOnly)] = "date",
        [typeof(TimeOnly)] = "time",
        [typeof(TimeSpan)] = "time",
    };

    private SqlServerDialect()
    {
    }

    /// <summary>The single instance.</summary>
    public static SqlServerDialect Instance { get; } = new();

    /// <inheritdoc/>
    public string ProviderName => SqlServerProviderName;

    /// <inheritdoc/>
    public string TrueLiteral => "CAST(1 AS bit)";

    /// <inheritdoc/>
    public string FalseLiteral => "CAST(0 AS bit)";

    /// <inheritdoc/>
    public string EmptyStringLiteral => "N''";

    /// <inheritdoc/>
    public string QuoteIdentifier(string identifier)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier);

        return "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    /// <inheritdoc/>
    public string QualifyTable(string table, string? schema)
        => string.IsNullOrEmpty(schema)
            ? QuoteIdentifier(table)
            : QuoteIdentifier(schema) + "." + QuoteIdentifier(table);

    /// <inheritdoc/>
    public string ParameterName(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        return ParameterPrefix + index.ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public string Concat(string left, string right) => left + " + " + right;

    /// <inheritdoc/>
    public string Cast(string value, Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return CastTypes.TryGetValue(type, out var storeType)
            ? "CAST(" + value + " AS " + storeType + ")"
            : throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.CastTypeNotSupported, type));
    }

    /// <inheritdoc/>
    public string StringFunction(SqlStringFunction function, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var (name, count) = function switch
        {
            SqlStringFunction.Upper => ("UPPER", 1),
            SqlStringFunction.Lower => ("LOWER", 1),
            SqlStringFunction.TrimStart => ("LTRIM", 1),
            SqlStringFunction.TrimEnd => ("RTRIM", 1),
            SqlStringFunction.Length => ("LEN", 1),
            SqlStringFunction.Substring => ("SUBSTRING", 3),
            SqlStringFunction.Replace => ("REPLACE", 3),
            SqlStringFunction.Position => ("CHARINDEX", 2),
            SqlStringFunction.Left => ("LEFT", 2),
            SqlStringFunction.Right => ("RIGHT", 2),
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, message: null),
        };

        if (arguments.Count != count)
        {
            throw new ArgumentException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.FunctionArgumentCount, function, count), nameof(arguments));
        }

        // LEN returns bigint for varchar(max) and nvarchar(max); EF Core casts it to int, as string.Length is.
        var call = name + "(" + string.Join(", ", arguments) + ")";
        return function == SqlStringFunction.Length ? "CAST(" + call + " AS int)" : call;
    }

    /// <inheritdoc/>
    public string DateFunction(SqlDateFunction function, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        // As EF Core writes them: DATEADD takes a whole number, so a fractional amount is truncated.
        var (count, format) = function switch
        {
            SqlDateFunction.Year => (1, "DATEPART(year, {0})"),
            SqlDateFunction.Month => (1, "DATEPART(month, {0})"),
            SqlDateFunction.Day => (1, "DATEPART(day, {0})"),
            SqlDateFunction.Hour => (1, "DATEPART(hour, {0})"),
            SqlDateFunction.Minute => (1, "DATEPART(minute, {0})"),
            SqlDateFunction.Second => (1, "DATEPART(second, {0})"),
            SqlDateFunction.Millisecond => (1, "DATEPART(millisecond, {0})"),
            SqlDateFunction.DayOfYear => (1, "DATEPART(dayofyear, {0})"),
            SqlDateFunction.AddYears => (2, "DATEADD(year, CAST({0} AS int), {1})"),
            SqlDateFunction.AddMonths => (2, "DATEADD(month, CAST({0} AS int), {1})"),
            SqlDateFunction.AddDays => (2, "DATEADD(day, CAST({0} AS int), {1})"),
            SqlDateFunction.AddHours => (2, "DATEADD(hour, CAST({0} AS int), {1})"),
            SqlDateFunction.AddMinutes => (2, "DATEADD(minute, CAST({0} AS int), {1})"),
            SqlDateFunction.AddSeconds => (2, "DATEADD(second, CAST({0} AS int), {1})"),
            SqlDateFunction.AddMilliseconds => (2, "DATEADD(millisecond, CAST({0} AS int), {1})"),
            SqlDateFunction.DiffYears => (2, "DATEDIFF(year, {0}, {1})"),
            SqlDateFunction.DiffMonths => (2, "DATEDIFF(month, {0}, {1})"),
            SqlDateFunction.DiffWeeks => (2, "DATEDIFF(week, {0}, {1})"),
            SqlDateFunction.DiffDays => (2, "DATEDIFF(day, {0}, {1})"),
            SqlDateFunction.DiffHours => (2, "DATEDIFF(hour, {0}, {1})"),
            SqlDateFunction.DiffMinutes => (2, "DATEDIFF(minute, {0}, {1})"),
            SqlDateFunction.DiffSeconds => (2, "DATEDIFF(second, {0}, {1})"),
            SqlDateFunction.DiffMilliseconds => (2, "DATEDIFF(millisecond, {0}, {1})"),
            SqlDateFunction.DiffMicroseconds => (2, "DATEDIFF(microsecond, {0}, {1})"),
            SqlDateFunction.DiffNanoseconds => (2, "DATEDIFF(nanosecond, {0}, {1})"),
            SqlDateFunction.Date => (1, "CONVERT(date, {0})"),
            SqlDateFunction.TimeOfDay => (1, "CONVERT(time, {0})"),
            SqlDateFunction.ToDate => (1, "CAST({0} AS date)"),
            SqlDateFunction.DayNumber => (1, "DATEDIFF(day, '0001-01-01', {0})"),
            SqlDateFunction.Now => (0, "GETDATE()"),
            SqlDateFunction.UtcNow => (0, "GETUTCDATE()"),
            SqlDateFunction.Today => (0, "CONVERT(date, GETDATE())"),
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, message: null),
        };

        return Format(function, count, format, arguments);
    }

    /// <inheritdoc/>
    public string MathFunction(SqlMathFunction function, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var (count, format) = function switch
        {
            SqlMathFunction.Abs => (1, "ABS({0})"),
            SqlMathFunction.Round => (2, "ROUND({0}, {1})"),
            SqlMathFunction.Truncate => (1, "ROUND({0}, 0, 1)"),
            SqlMathFunction.Floor => (1, "FLOOR({0})"),
            SqlMathFunction.Ceiling => (1, "CEILING({0})"),
            SqlMathFunction.Power => (2, "POWER({0}, {1})"),
            SqlMathFunction.Sqrt => (1, "SQRT({0})"),
            SqlMathFunction.Log => (1, "LOG({0})"),
            SqlMathFunction.Log10 => (1, "LOG10({0})"),
            SqlMathFunction.Exp => (1, "EXP({0})"),
            SqlMathFunction.Sign => (1, "SIGN({0})"),
            SqlMathFunction.Sin => (1, "SIN({0})"),
            SqlMathFunction.Cos => (1, "COS({0})"),
            SqlMathFunction.Tan => (1, "TAN({0})"),
            SqlMathFunction.Asin => (1, "ASIN({0})"),
            SqlMathFunction.Acos => (1, "ACOS({0})"),
            SqlMathFunction.Atan => (1, "ATAN({0})"),
            SqlMathFunction.Atan2 => (2, "ATN2({0}, {1})"),
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, message: null),
        };

        return Format(function, count, format, arguments);
    }

    private static string Format(Enum function, int count, string format, IReadOnlyList<string> arguments)
        => arguments.Count == count
            ? string.Format(CultureInfo.InvariantCulture, format, [.. arguments])
            : throw new ArgumentException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.FunctionArgumentCount, function, count), nameof(arguments));

    /// <inheritdoc/>
    public string Like(string value, string pattern, string? escape)
        => value + " LIKE " + pattern + (escape is null ? "" : " ESCAPE " + escape);

    /// <inheritdoc/>
    public string LikeEscapeLiteral => "N'\\'";

    /// <inheritdoc/>
    public string EscapeLikePattern(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var escaped = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is '%' or '_' or '[' or '\\')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.ToString();
    }

    /// <inheritdoc/>
    public string Count(bool isLong) => isLong ? "COUNT_BIG(*)" : "COUNT(*)";

    /// <inheritdoc/>
    public string ConditionalCount(string condition, bool isLong)
    {
        ArgumentException.ThrowIfNullOrEmpty(condition);

        return (isLong ? "COUNT_BIG" : "COUNT") + $"(CASE WHEN {condition} THEN 1 END)";
    }

    /// <inheritdoc/>
    public string DistinctCount(string column, bool isLong)
    {
        ArgumentException.ThrowIfNullOrEmpty(column);

        return (isLong ? "COUNT_BIG" : "COUNT") + $"(DISTINCT ({column}))";
    }

    /// <inheritdoc/>
    /// <remarks>The same SQL as EF Core's SQL Server provider, so results have the same types and precision.</remarks>
    public string Aggregate(AggregateFunction function, string column, AggregateValueType valueType)
    {
        ArgumentException.ThrowIfNullOrEmpty(column);

        return function switch
        {
            AggregateFunction.Sum => valueType switch
            {
                AggregateValueType.Int32 => $"COALESCE(SUM({column}), 0)",
                AggregateValueType.Int64 => $"COALESCE(SUM({column}), CAST(0 AS bigint))",
                AggregateValueType.Decimal => $"COALESCE(SUM({column}), 0.0)",
                AggregateValueType.Double => $"COALESCE(SUM({column}), 0.0E0)",
                AggregateValueType.Single => $"CAST(COALESCE(SUM({column}), 0.0E0) AS real)",
                _ => throw new ArgumentOutOfRangeException(nameof(valueType), valueType, ExceptionMessages.SumNeedsNumericType),
            },
            AggregateFunction.Average => valueType switch
            {
                AggregateValueType.Int32 or AggregateValueType.Int64 => $"AVG(CAST({column} AS float))",
                AggregateValueType.Decimal or AggregateValueType.Double => $"AVG({column})",
                AggregateValueType.Single => $"CAST(AVG({column}) AS real)",
                _ => throw new ArgumentOutOfRangeException(nameof(valueType), valueType, ExceptionMessages.SumNeedsNumericType),
            },
            AggregateFunction.Min => $"MIN({column})",
            AggregateFunction.Max => $"MAX({column})",
            AggregateFunction.StandardDeviationSample => $"STDEV({column})",
            AggregateFunction.StandardDeviationPopulation => $"STDEVP({column})",
            AggregateFunction.VarianceSample => $"VAR({column})",
            AggregateFunction.VariancePopulation => $"VARP({column})",
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, null),
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// SQL Server's <c>DELETE FROM [alias] FROM ...</c>, as EF Core writes it; on EF Core 11 and later after
    /// <c>SET NOCOUNT OFF</c>, as EF Core 11 sends it.
    /// </remarks>
    public string Delete(string alias, string from)
    {
        ArgumentException.ThrowIfNullOrEmpty(alias);
        ArgumentException.ThrowIfNullOrEmpty(from);

        var delete = "DELETE FROM " + alias + " FROM " + from;
        return SetsNoCountOff ? NoCountOff + delete : delete;
    }

    /// <inheritdoc/>
    public string Update(string alias, IReadOnlyList<string> assignments, string from)
    {
        ArgumentException.ThrowIfNullOrEmpty(alias);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentException.ThrowIfNullOrEmpty(from);
        if (assignments.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.UpdateWithoutAssignments, nameof(assignments));
        }

        var update = "UPDATE " + alias + " SET " + string.Join(", ", assignments) + " FROM " + from;
        return SetsNoCountOff ? NoCountOff + update : update;
    }

    /// <inheritdoc/>
    public string Exists(string subquery)
    {
        ArgumentException.ThrowIfNullOrEmpty(subquery);

        return $"SELECT CASE WHEN EXISTS ({subquery}) THEN {TrueLiteral} ELSE {FalseLiteral} END";
    }

    /// <inheritdoc/>
    public SqlPaging Paging(string? offsetParameter, string? limitParameter, bool hasOrderBy)
    {
        if (offsetParameter is null)
        {
            return limitParameter is null
                ? SqlPaging.None
                : new SqlPaging(SelectPrefix: $"TOP({limitParameter})", Suffix: null, FallbackOrderBy: null);
        }

        var suffix = limitParameter is null
            ? $"OFFSET {offsetParameter} ROWS"
            : $"OFFSET {offsetParameter} ROWS FETCH NEXT {limitParameter} ROWS ONLY";

        return new SqlPaging(SelectPrefix: null, suffix, FallbackOrderBy: hasOrderBy ? null : NoOrderBy);
    }

    /// <inheritdoc/>
    public string InList(string column, string listParameter, string storeType)
    {
        ArgumentException.ThrowIfNullOrEmpty(column);
        ArgumentException.ThrowIfNullOrEmpty(listParameter);
        ArgumentException.ThrowIfNullOrEmpty(storeType);

        return $"{column} IN (SELECT [value] FROM OPENJSON({listParameter}) WITH ([value] {storeType} '$'))";
    }

    /// <inheritdoc/>
    /// <remarks>Each tuple is a JSON array; its items are read by position, typed like the matching column.</remarks>
    public string InTupleList(IReadOnlyList<string> columns, string listParameter, IReadOnlyList<string> storeTypes)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentException.ThrowIfNullOrEmpty(listParameter);
        ArgumentNullException.ThrowIfNull(storeTypes);
        if (columns.Count == 0 || columns.Count != storeTypes.Count)
        {
            throw new ArgumentException(ExceptionMessages.TupleColumnsMismatch, nameof(storeTypes));
        }

        var items = new string[columns.Count];
        var matches = new string[columns.Count];
        for (var i = 0; i < columns.Count; i++)
        {
            items[i] = string.Create(CultureInfo.InvariantCulture, $"[v{i}] {storeTypes[i]} '$[{i}]'");
            matches[i] = string.Create(CultureInfo.InvariantCulture, $"[k].[v{i}] = {columns[i]}");
        }

        return $"EXISTS (SELECT 1 FROM OPENJSON({listParameter}) WITH ({string.Join(", ", items)}) AS [k] WHERE {string.Join(" AND ", matches)})";
    }

    /// <inheritdoc/>
    public void ConfigureParameter(DbParameter parameter, string? storeType)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        if (storeType is null)
        {
            // Only Contains lists are strings without a column; they can be any length.
            if (parameter.Value is string)
            {
                parameter.DbType = DbType.String;
                parameter.Size = MaxSize;
            }

            return;
        }

        var (baseType, facets) = ParseStoreType(storeType);
        switch (baseType)
        {
            case "nvarchar":
                SetString(parameter, DbType.String, facets);
                break;
            case "varchar":
                SetString(parameter, DbType.AnsiString, facets);
                break;
            case "nchar":
                SetString(parameter, DbType.StringFixedLength, facets);
                break;
            case "char":
                SetString(parameter, DbType.AnsiStringFixedLength, facets);
                break;
            case "decimal" or "numeric":
                parameter.DbType = DbType.Decimal;
                if (facets.Length == 2)
                {
                    parameter.Precision = byte.Parse(facets[0], CultureInfo.InvariantCulture);
                    parameter.Scale = byte.Parse(facets[1], CultureInfo.InvariantCulture);
                }

                break;
            default:
                if (SimpleTypes.TryGetValue(baseType, out var dbType))
                {
                    parameter.DbType = dbType;
                }

                break;
        }
    }

    /// <inheritdoc/>
    public object CreateListParameterValue(IEnumerable<object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (var value in values)
            {
                WriteValue(writer, value);
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <inheritdoc/>
    public object CreateTupleListParameterValue(IEnumerable<IReadOnlyList<object?>> tuples)
    {
        ArgumentNullException.ThrowIfNull(tuples);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (var tuple in tuples)
            {
                writer.WriteStartArray();
                foreach (var value in tuple)
                {
                    WriteValue(writer, value);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case char character:
                writer.WriteStringValue(character.ToString());
                break;
            case bool boolean:
                writer.WriteBooleanValue(boolean);
                break;
            case Enum enumValue:
                WriteEnum(writer, enumValue);
                break;
            case byte number:
                writer.WriteNumberValue(number);
                break;
            case sbyte number:
                writer.WriteNumberValue(number);
                break;
            case short number:
                writer.WriteNumberValue(number);
                break;
            case ushort number:
                writer.WriteNumberValue(number);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case uint number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case ulong number:
                writer.WriteNumberValue(number);
                break;
            case float number:
                writer.WriteNumberValue(number);
                break;
            case double number:
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            case Guid guid:
                writer.WriteStringValue(guid);
                break;
            case DateTime dateTime:
                writer.WriteStringValue(dateTime.ToString(DateTimeFormat, CultureInfo.InvariantCulture));
                break;
            case DateTimeOffset dateTimeOffset:
                writer.WriteStringValue(dateTimeOffset.ToString(DateTimeOffsetFormat, CultureInfo.InvariantCulture));
                break;
            case DateOnly date:
                writer.WriteStringValue(date.ToString(DateOnlyFormat, CultureInfo.InvariantCulture));
                break;
            case TimeOnly time:
                writer.WriteStringValue(time.ToString(TimeOnlyFormat, CultureInfo.InvariantCulture));
                break;
            case TimeSpan timeSpan:
                writer.WriteStringValue(timeSpan.ToString(TimeSpanFormat, CultureInfo.InvariantCulture));
                break;
            default:
                throw new NotSupportedException(
                    string.Format(CultureInfo.InvariantCulture, ExceptionMessages.UnsupportedListValueType, value.GetType()));
        }
    }

    private static (string BaseType, string[] Facets) ParseStoreType(string storeType)
    {
        var open = storeType.IndexOf('(', StringComparison.Ordinal);
        if (open < 0)
        {
            return (storeType.Trim().ToLowerInvariant(), []);
        }

        var close = storeType.LastIndexOf(')');
        var facets = storeType[(open + 1)..(close > open ? close : storeType.Length)]
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return (storeType[..open].Trim().ToLowerInvariant(), facets);
    }

    private static void SetString(DbParameter parameter, DbType dbType, string[] facets)
    {
        parameter.DbType = dbType;
        if (facets.Length == 1)
        {
            parameter.Size = string.Equals(facets[0], MaxFacet, StringComparison.OrdinalIgnoreCase)
                ? MaxSize
                : int.Parse(facets[0], CultureInfo.InvariantCulture);
        }
    }

    // Enums without a value converter are stored as their underlying number.
    private static void WriteEnum(Utf8JsonWriter writer, Enum value)
    {
        if (Type.GetTypeCode(value.GetType()) == TypeCode.UInt64)
        {
            writer.WriteNumberValue(Convert.ToUInt64(value, CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
        }
    }
}
