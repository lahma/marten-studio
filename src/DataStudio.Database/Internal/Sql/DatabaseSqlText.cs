using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Services.Json;

namespace DataStudio.Database.Internal.Sql;

/// <summary>
/// The SQL text a person copies (<see cref="IDatabaseSqlText" />), once for every module: the `SELECT` of a relation, the `WHERE` clause that names one row, and the statement
/// for that row. A module says how it writes a relation, a column and a value, and how it cuts a result to <see cref="RowLimit" /> rows. None of this text is ever run by the studio.
/// </summary>
/// <remarks>
/// <para>
/// <b>What has no statement answers <see langword="null" />, never a lookalike:</b> a name that does not read on screen as what it is (a line break, a right-to-left override:
/// Trojan Source, CVE-2021-42574), a name or a value the module cannot write, a cell that has no literal, and a key of no columns.
/// </para>
/// <para>
/// <b>A cell may say how its value is written</b> (<see cref="SqlCell.Literal" />, <see cref="SqlCell.HasNoLiteral" />): it is then written so, whatever the value's text holds.
/// </para>
/// </remarks>
internal abstract class DatabaseSqlText : IDatabaseSqlText
{
    /// <summary>How many rows the `SELECT` asks for.</summary>
    protected const int RowLimit = 100;

    /// <summary><see cref="RowLimit" /> as a statement writes it.</summary>
    protected static string RowLimitText { get; } = RowLimit.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public int ConsoleRowLimit => RowLimit;

    /// <summary>The words that end the `SELECT`, after the relation and a space: what cuts it to <see cref="RowLimit" /> rows.</summary>
    protected abstract string LimitClause { get; }

    /// <summary>The relation as the module's statement names it, or <see langword="null" /> for one it cannot write. Both names are printable already.</summary>
    /// <param name="schema">The relation's schema, as the catalog spells it.</param>
    /// <param name="name">The relation's name, as the catalog spells it.</param>
    public abstract string? Relation(string schema, string name);

    /// <summary>The column as the module's statement names it, or <see langword="null" /> for one it cannot write. The name is printable already.</summary>
    /// <param name="name">The column's name, as the catalog spells it.</param>
    public abstract string? Column(string name);

    /// <summary>A value that is not NULL as the module's literal, or <see langword="null" /> for one no literal carries, a NUL among them.</summary>
    /// <param name="value">The value as a row's key carries it.</param>
    public abstract string? Literal(string value);

    /// <summary>Whether a key's value is SQL NULL, which is compared with the null test.</summary>
    /// <param name="value">The value as a row's key carries it.</param>
    protected virtual bool IsNull([NotNullWhen(false)] string? value) => value is null;

    /// <inheritdoc />
    public string? SelectStatement(string schema, string name) =>
        Printable(schema, name) is { } relation ? "select * from " + relation + " " + LimitClause : null;

    /// <inheritdoc />
    public string? RowStatement(string schema, string name, IReadOnlyList<KeyValuePair<string, string?>> key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return RowStatementOf(schema, name, WithoutCells(key));
    }

    /// <inheritdoc />
    public string? RowStatementOf(string schema, string name, IReadOnlyList<SqlKeyColumn> key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return Printable(schema, name) is { } relation && WhereClauseOf(key) is { } where ? "select * from " + relation + "\n" + where : null;
    }

    /// <inheritdoc />
    public string? WhereClause(IReadOnlyList<KeyValuePair<string, string?>> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        return WhereClauseOf(WithoutCells(columns));
    }

    /// <inheritdoc />
    public string? WhereClauseOf(IReadOnlyList<SqlKeyColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        if (columns.Count == 0)
        {
            return null;
        }

        StringBuilder where = new("where ");

        for (int i = 0; i < columns.Count; i++)
        {
            (string column, string? value, SqlCell? cell) = columns[i];

            if (!JsonLiteralText.IsPrintableText(column) || Column(column) is not { } name)
            {
                return null;
            }

            string comparison;

            if (IsNull(value))
            {
                comparison = " is null";
            }
            else if (cell is not { HasNoLiteral: true } && (cell?.Literal ?? Literal(value)) is { } literal)
            {
                comparison = " = " + literal;
            }
            else
            {
                return null;
            }

            if (i > 0)
            {
                where.Append("\n  and ");
            }

            where.Append(name).Append(comparison);
        }

        return where.ToString();
    }

    private string? Printable(string schema, string name) =>
        JsonLiteralText.IsPrintableText(schema) && JsonLiteralText.IsPrintableText(name) ? Relation(schema, name) : null;

    private static IReadOnlyList<SqlKeyColumn> WithoutCells(IReadOnlyList<KeyValuePair<string, string?>> key) =>
        [.. key.Select(static x => new SqlKeyColumn(x.Key, x.Value, null))];
}
