using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Database;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// The database kit's SQL text for display (<see cref="IDatabaseSqlText" />) in SQLite's dialect: the <c>SELECT</c> that "Open in Query" writes, the <c>WHERE</c> clause that names one
/// row, and the statement for it - double-quoted identifiers, single-quoted literals, <c>is null</c> for a NULL. Text for a person to read, paste or run themselves; nothing here
/// is ever run on its own (hard rule 4: every character of module SQL text is in this folder).
/// </summary>
/// <remarks>
/// Every method answers <see langword="null" /> rather than throwing for a name or a value it cannot write safely: an identifier that holds a double quote, a control or format
/// character or a NUL, and a value that holds a NUL. A quote in a literal is doubled, which is all SQLite's own grammar has: it has no backslash escape.
/// </remarks>
internal sealed class SqliteSqlText : IDatabaseSqlText
{
    /// <summary>How many rows the <c>SELECT</c> that "Open in Query" writes into the console asks for.</summary>
    internal const int RowLimit = 100;

    /// <summary>The one instance: it holds no state.</summary>
    public static SqliteSqlText Instance { get; } = new();

    /// <inheritdoc />
    public int ConsoleRowLimit => RowLimit;

    /// <inheritdoc />
    public string? SelectStatement(string schema, string name) =>
        Qualified(schema, name) is { } relation
            ? "select * from " + relation + " limit " + RowLimit.ToString(CultureInfo.InvariantCulture)
            : null;

    /// <inheritdoc />
    public string? RowStatement(string schema, string name, IReadOnlyList<KeyValuePair<string, string?>> key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return Qualified(schema, name) is { } relation && WhereClause(key) is { } where
            ? "select * from " + relation + "\n" + where
            : null;
    }

    /// <inheritdoc />
    public string? WhereClause(IReadOnlyList<KeyValuePair<string, string?>> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        if (columns.Count == 0)
        {
            return null;
        }

        StringBuilder builder = new("where ");

        for (int i = 0; i < columns.Count; i++)
        {
            (string column, string? value) = (columns[i].Key, columns[i].Value);

            if (Quote(column) is not { } quoted)
            {
                return null;
            }

            string comparison;

            if (value is null)
            {
                comparison = " is null";
            }
            else if (Literal(value) is { } literal)
            {
                comparison = " = " + literal;
            }
            else
            {
                return null;
            }

            if (i > 0)
            {
                builder.Append("\n  and ");
            }

            builder.Append(quoted).Append(comparison);
        }

        return builder.ToString();
    }

    /// <summary>A value as a SQLite string literal, or <see langword="null" /> for one it cannot write (a NUL ends a string in SQLite's C interface).</summary>
    /// <param name="value">The value.</param>
    internal static string? Literal(string value) =>
        value.Contains('\0', StringComparison.Ordinal) ? null : "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>An identifier, double-quoted - or <see langword="null" /> when it is empty or blank, holds a double quote or a NUL, or holds a character that does not print.</summary>
    /// <param name="identifier">A schema, table or column name as the catalog spells it.</param>
    internal static string? Quote(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier) || identifier.Contains('"', StringComparison.Ordinal) || identifier.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        foreach (char c in identifier)
        {
            if (char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return null;
            }
        }

        return "\"" + identifier + "\"";
    }

    private static string? Qualified(string schema, string name) =>
        Quote(schema) is { } quotedSchema && Quote(name) is { } quotedName ? quotedSchema + "." + quotedName : null;
}
