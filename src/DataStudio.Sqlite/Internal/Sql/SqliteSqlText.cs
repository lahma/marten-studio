using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using DataStudio.Database.Internal.Sql;
using DataStudio.Services.Json;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// The database kit's SQL text for display (<see cref="DatabaseSqlText" />) in SQLite's dialect: double-quoted identifiers, single-quoted literals, <c>is null</c> for a NULL.
/// Text for a person to read, paste or run themselves; nothing here is ever run on its own (hard rule 4: every character of module SQL text is in this folder).
/// </summary>
/// <remarks>
/// Every method answers <see langword="null" /> rather than throwing for a name or a value it cannot write safely: an identifier that is blank, holds a double quote or does
/// not print, and a value that holds a NUL. A quote in a literal is doubled, which is all SQLite's own grammar has: it has no backslash escape.
/// </remarks>
internal sealed class SqliteSqlText : DatabaseSqlText
{
    /// <summary>The one instance: it holds no state.</summary>
    public static SqliteSqlText Instance { get; } = new();

    /// <inheritdoc />
    protected override string LimitClause => "limit " + RowLimitText;

    /// <inheritdoc />
    public override string? Relation(string schema, string name) =>
        Quote(schema) is { } quotedSchema && Quote(name) is { } quotedName ? quotedSchema + "." + quotedName : null;

    /// <inheritdoc />
    public override string? Column(string name) => Quote(name);

    /// <inheritdoc />
    protected override bool IsNull([NotNullWhen(false)] string? value) => value is null || value == SqliteValues.NullKey;

    /// <summary>
    /// A key value (<see cref="SqliteValues" />) as the SQLite literal of its own storage class, or <see langword="null" /> for one it cannot write: an integer and a real are bare numbers
    /// (a column with no declared type compares a number with a string as unequal, so the class decides), a text is quoted with its quotes doubled, a blob is <c>x'HEX'</c>, and a NUL, which
    /// ends a string in SQLite's C interface, or a value that is not a key, is nothing.
    /// </summary>
    /// <param name="value">A key value, as the row source carries it.</param>
    public override string? Literal(string value)
    {
        if (!SqliteValues.TryRead(value, out object? read))
        {
            return null;
        }

        switch (read)
        {
            case long whole:
                return whole.ToString(CultureInfo.InvariantCulture);

            case double real:
                // A literal SQLite reads back as the same double; infinity has no literal but 9e999.
                return double.IsPositiveInfinity(real) ? "9e999" : double.IsNegativeInfinity(real) ? "-9e999" : double.IsNaN(real) ? "NULL" : real.ToString("R", CultureInfo.InvariantCulture);

            case string text:
                return text.Contains('\0', StringComparison.Ordinal) ? null : "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

            case byte[] bytes:
                return "x'" + Convert.ToHexString(bytes) + "'";

            default:
                return "NULL";
        }
    }

    /// <summary>An identifier, double-quoted - or <see langword="null" /> when it is blank, holds a double quote, or holds a character that does not print, a NUL among them.</summary>
    /// <param name="identifier">A schema, table or column name as the catalog spells it.</param>
    internal static string? Quote(string? identifier) =>
        string.IsNullOrWhiteSpace(identifier) || identifier.Contains('"', StringComparison.Ordinal) || !JsonLiteralText.IsPrintableText(identifier)
            ? null
            : "\"" + identifier + "\"";
}
