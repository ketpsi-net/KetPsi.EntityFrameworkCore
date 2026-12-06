using System.Data.Common;
using System.Text;
using KetPsi.EntityFrameworkCore.Sql;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Execution;

/// <summary>
/// Runs several statements in as few round trips as the database allows: their SQL is joined into one command, each
/// statement's parameters renamed so they stay apart, and each result set is read in full and handed to the query
/// the statement belongs to, which reads it as if it had run the statement itself.
/// </summary>
/// <remarks>
/// A command holds at most <see cref="ISqlDialect.MaxParameters"/> parameters, so a larger batch is split into
/// several commands. SQL of <c>FromSql</c> sent as it is, which can return any number of result sets, and statements
/// with parameters given as <see cref="DbParameter"/>s, whose names can't change, run in commands of their own.
/// </remarks>
internal static class StatementBatch
{
    private const string Separator = ";\n";

    /// <summary>Runs <paramref name="statements"/>, in order, and provides each one's result to its query.</summary>
    /// <exception cref="DbException">A statement failed; the statements after it in its command didn't run.</exception>
    public static async ValueTask ExecuteAsync(
        DbContext context, ISqlDialect dialect, IReadOnlyList<SqlStatement> statements, bool isAsync, CancellationToken cancellationToken)
    {
        if (statements.Count == 0)
        {
            return;
        }

        var database = context.Database;
        if (isAsync)
        {
            await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            database.OpenConnection();
        }

        try
        {
            foreach (var group in Group(statements, dialect.MaxParameters))
            {
                await ExecuteGroupAsync(database, dialect, group, isAsync, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (isAsync)
            {
                await database.CloseConnectionAsync().ConfigureAwait(false);
            }
            else
            {
                database.CloseConnection();
            }
        }
    }

    /// <summary>
    /// Splits <paramref name="statements"/> into the groups each command sends, in order: as many as fit within
    /// <paramref name="maxParameters"/>, and statements that can't share a command on their own.
    /// </summary>
    internal static List<List<SqlStatement>> Group(IReadOnlyList<SqlStatement> statements, int maxParameters)
    {
        var groups = new List<List<SqlStatement>>();
        List<SqlStatement>? current = null;
        var parameters = 0;
        foreach (var statement in statements)
        {
            if (!CanShare(statement))
            {
                groups.Add([statement]);
                current = null;
                continue;
            }

            if (current is null || parameters + statement.Parameters.Count > maxParameters)
            {
                groups.Add(current = []);
                parameters = 0;
            }

            current.Add(statement);
            parameters += statement.Parameters.Count;
        }

        return groups;
    }

    /// <summary>Joins <paramref name="statements"/> into one, renaming each one's parameters after the ones before it.</summary>
    internal static SqlStatement Merge(IReadOnlyList<SqlStatement> statements, ISqlDialect dialect)
    {
        if (statements.Count == 1)
        {
            return statements[0];
        }

        var text = new StringBuilder();
        var parameters = new List<QueryParameter>();
        foreach (var statement in statements)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in statement.Parameters)
            {
                var name = dialect.ParameterName(parameters.Count);
                names[parameter.Name] = name;
                parameters.Add(parameter with { Name = name });
            }

            if (text.Length > 0)
            {
                text.Append(Separator);
            }

            text.Append(RenameParameters(statement.CommandText, names));
        }

        return new SqlStatement(text.ToString(), parameters);
    }

    /// <summary>
    /// Replaces each parameter placeholder of <paramref name="sql"/> that <paramref name="names"/> maps; placeholders
    /// in string literals, quoted identifiers and comments are left as they are.
    /// </summary>
    internal static string RenameParameters(string sql, IReadOnlyDictionary<string, string> names)
    {
        if (names.Count == 0)
        {
            return sql;
        }

        var result = new StringBuilder(sql.Length + 16);
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            var end = c switch
            {
                '\'' => QuotedEnd(sql, i, '\''),
                '"' => QuotedEnd(sql, i, '"'),
                '[' => QuotedEnd(sql, i, ']'),
                '-' when At(sql, i + 1, '-') => LineEnd(sql, i),
                '/' when At(sql, i + 1, '*') => BlockCommentEnd(sql, i),
                '@' or ':' or '$' when i + 1 < sql.Length && IsNameChar(sql[i + 1]) => NameEnd(sql, i + 1),
                _ => i + 1,
            };

            if (c is '@' or ':' or '$' && end > i + 1 && names.TryGetValue(sql[i..end], out var renamed))
            {
                result.Append(renamed);
            }
            else
            {
                result.Append(sql, i, end - i);
            }

            i = end;
        }

        return result.ToString();
    }

    private static async ValueTask ExecuteGroupAsync(
        Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade database,
        ISqlDialect dialect,
        List<SqlStatement> group,
        bool isAsync,
        CancellationToken cancellationToken)
    {
        var command = QueryExecutor.CreateCommand(database, dialect, Merge(group, dialect));
        await using (command.ConfigureAwait(false))
        {
            var reader = isAsync
                ? await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false)
                : command.ExecuteReader();
            await using (reader.ConfigureAwait(false))
            {
                // SQL sent as it is runs alone; its first result set is the one the query reads, as when it runs alone.
                for (var i = 0; i < group.Count; i++)
                {
                    if (i > 0 && !(isAsync ? await reader.NextResultAsync(cancellationToken).ConfigureAwait(false) : reader.NextResult()))
                    {
                        throw new InvalidOperationException(ExceptionMessages.BatchMissingResult);
                    }

                    QueryExecutor.ProvideBatched(group[i], await BufferedResult.ReadAsync(reader, isAsync, cancellationToken).ConfigureAwait(false));
                }
            }
        }
    }

    private static bool CanShare(SqlStatement statement)
        => statement.ColumnsByName is null && !statement.Parameters.Any(static parameter => parameter.Value is DbParameter);

    private static bool At(string sql, int index, char c) => index < sql.Length && sql[index] == c;

    private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '@' or '#' or '$';

    private static int NameEnd(string sql, int index)
    {
        while (index < sql.Length && IsNameChar(sql[index]))
        {
            index++;
        }

        return index;
    }

    // A doubled closing quote is an escaped one.
    private static int QuotedEnd(string sql, int start, char close)
    {
        var index = start + 1;
        while (index < sql.Length)
        {
            if (sql[index] == close)
            {
                if (At(sql, index + 1, close))
                {
                    index += 2;
                    continue;
                }

                return index + 1;
            }

            index++;
        }

        return sql.Length;
    }

    private static int LineEnd(string sql, int start)
    {
        var index = sql.IndexOf('\n', start);
        return index < 0 ? sql.Length : index + 1;
    }

    private static int BlockCommentEnd(string sql, int start)
    {
        var index = sql.IndexOf("*/", start + 2, StringComparison.Ordinal);
        return index < 0 ? sql.Length : index + 2;
    }
}
