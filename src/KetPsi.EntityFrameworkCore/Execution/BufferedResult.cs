using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// One result set of a batched command, read in full so the command's connection is free again before the query it
/// belongs to reads it, and loads what it needs next, such as included collections.
/// </summary>
internal sealed class BufferedResult
{
    private readonly string[] _names;
    private readonly FieldType[] _types;
    private readonly string[] _dataTypeNames;
    private readonly List<object[]> _rows;

    private BufferedResult(string[] names, FieldType[] types, string[] dataTypeNames, List<object[]> rows)
    {
        _names = names;
        _types = types;
        _dataTypeNames = dataTypeNames;
        _rows = rows;
    }

    /// <summary>Reads every row of <paramref name="reader"/>'s current result set.</summary>
    public static async ValueTask<BufferedResult> ReadAsync(DbDataReader reader, bool isAsync, CancellationToken cancellationToken)
    {
        var count = reader.FieldCount;
        var names = new string[count];
        var types = new FieldType[count];
        var dataTypeNames = new string[count];
        for (var i = 0; i < count; i++)
        {
            names[i] = reader.GetName(i);
            types[i] = new FieldType(reader.GetFieldType(i));
            dataTypeNames[i] = reader.GetDataTypeName(i);
        }

        var rows = new List<object[]>();
        while (isAsync ? await reader.ReadAsync(cancellationToken).ConfigureAwait(false) : reader.Read())
        {
            var values = new object[count];
            reader.GetValues(values);
            rows.Add(values);
        }

        return new BufferedResult(names, types, dataTypeNames, rows);
    }

    /// <summary>The first column of the first row, as <c>ExecuteScalar</c> returns it: <see langword="null"/> without rows.</summary>
    public object? Scalar => _rows.Count > 0 && _names.Length > 0 ? _rows[0][0] : null;

    public DbDataReader CreateReader() => new Reader(this);

    // A column's type, as the provider's reader reports it, with the members it keeps for whoever reads it.
    private sealed class FieldType([DynamicallyAccessedMembers(FieldType.Members)] Type type)
    {
        public const DynamicallyAccessedMemberTypes Members = DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties;

        [DynamicallyAccessedMembers(Members)]
        public Type Type { get; } = type;
    }

    /// <summary>Reads the buffered rows as the provider's reader would, converting values as its typed getters do.</summary>
    private sealed class Reader(BufferedResult result) : DbDataReader
    {
        private int _row = -1;
        private bool _closed;

        private object[] Current => _row >= 0 && _row < result._rows.Count
            ? result._rows[_row]
            : throw new InvalidOperationException("Invalid attempt to read when no data is present.");

        public override int Depth => 0;

        public override int FieldCount => result._names.Length;

        public override bool HasRows => result._rows.Count > 0;

        public override bool IsClosed => _closed;

        public override int RecordsAffected => -1;

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => GetValue(GetOrdinal(name));

        public override bool GetBoolean(int ordinal) => GetFieldValue<bool>(ordinal);

        public override byte GetByte(int ordinal) => GetFieldValue<byte>(ordinal);

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
        {
            var bytes = GetFieldValue<byte[]>(ordinal);
            if (buffer is null)
            {
                return bytes.Length;
            }

            var count = (int)Math.Max(0, Math.Min(length, bytes.Length - dataOffset));
            Array.Copy(bytes, dataOffset, buffer, bufferOffset, count);
            return count;
        }

        public override char GetChar(int ordinal) => GetFieldValue<char>(ordinal);

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
        {
            var text = GetString(ordinal);
            if (buffer is null)
            {
                return text.Length;
            }

            var count = (int)Math.Max(0, Math.Min(length, text.Length - dataOffset));
            text.CopyTo((int)dataOffset, buffer, bufferOffset, count);
            return count;
        }

        public override string GetDataTypeName(int ordinal) => result._dataTypeNames[ordinal];

        public override DateTime GetDateTime(int ordinal) => GetFieldValue<DateTime>(ordinal);

        public override decimal GetDecimal(int ordinal) => GetFieldValue<decimal>(ordinal);

        public override double GetDouble(int ordinal) => GetFieldValue<double>(ordinal);

        [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties)]
        public override Type GetFieldType(int ordinal) => result._types[ordinal].Type;

        public override T GetFieldValue<T>(int ordinal)
        {
            var value = Current[ordinal];
            if (value is T typed)
            {
                return typed;
            }

            if (value is DBNull)
            {
                // The provider's own message for a null read as a value.
                throw new InvalidCastException("Data is Null. This method or property cannot be called on Null values.");
            }

            return (T)Convert(value, typeof(T));
        }

        public override float GetFloat(int ordinal) => GetFieldValue<float>(ordinal);

        public override Guid GetGuid(int ordinal) => GetFieldValue<Guid>(ordinal);

        public override short GetInt16(int ordinal) => GetFieldValue<short>(ordinal);

        public override int GetInt32(int ordinal) => GetFieldValue<int>(ordinal);

        public override long GetInt64(int ordinal) => GetFieldValue<long>(ordinal);

        public override string GetName(int ordinal) => result._names[ordinal];

        public override int GetOrdinal(string name)
        {
            for (var i = 0; i < result._names.Length; i++)
            {
                if (string.Equals(result._names[i], name, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            for (var i = 0; i < result._names.Length; i++)
            {
                if (string.Equals(result._names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            throw new IndexOutOfRangeException(name);
        }

        public override string GetString(int ordinal) => GetFieldValue<string>(ordinal);

        public override Stream GetStream(int ordinal) => new MemoryStream(GetFieldValue<byte[]>(ordinal), writable: false);

        public override TextReader GetTextReader(int ordinal) => new StringReader(GetString(ordinal));

        public override object GetValue(int ordinal) => Current[ordinal];

        public override int GetValues(object[] values)
        {
            ArgumentNullException.ThrowIfNull(values);

            var count = Math.Min(values.Length, FieldCount);
            Array.Copy(Current, values, count);
            return count;
        }

        public override bool IsDBNull(int ordinal) => Current[ordinal] is DBNull;

        public override bool NextResult() => false;

        public override bool Read() => ++_row < result._rows.Count;

        public override Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Read());
        }

        public override IEnumerator GetEnumerator() => new DbEnumerator(this);

        public override void Close() => _closed = true;

        // The provider returns dates for date columns and spans for time columns, which typed reads ask for as
        // DateOnly and TimeOnly; other values convert as the provider converts them.
        private static object Convert(object value, Type target) => (value, target) switch
        {
            (DateTime dateTime, _) when target == typeof(DateOnly) => DateOnly.FromDateTime(dateTime),
            (TimeSpan time, _) when target == typeof(TimeOnly) => TimeOnly.FromTimeSpan(time),
            (string text, _) when target == typeof(char) && text.Length == 1 => text[0],
            _ => System.Convert.ChangeType(value, target, CultureInfo.InvariantCulture),
        };
    }
}
