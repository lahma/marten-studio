using DataStudio.Database.Services.Query;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// The SQL text a database module writes for a person to read, paste or run themselves - the console's editor, the clipboard - and never runs on its own:
/// a <c>SELECT</c> of a relation, a <c>WHERE</c> clause naming one row by its key, and the whole statement for one row.
/// </summary>
/// <remarks>
/// <para>
/// A module's own dialect: it quotes an identifier its own way and writes a value as a literal its own way. The module implements this over the builder
/// that holds its SQL text (AGENTS.md hard rule 4), and the kit calls it through the module's descriptor (<see cref="DataStudio.Database.Services.Settings.StudioDescriptor.SqlText" />), so
/// that no kit file writes a statement. Every method answers <see langword="null" /> rather than throwing for a name or value it cannot write safely.
/// </para>
/// </remarks>
internal interface IDatabaseSqlText
{
    /// <summary>How many rows the <c>SELECT</c> that "Open in Query" writes into the console asks for.</summary>
    int ConsoleRowLimit { get; }

    /// <summary>
    /// A <c>SELECT</c> of the whole relation limited to <see cref="ConsoleRowLimit" /> rows - or <see langword="null" /> when a name cannot be printed.
    /// </summary>
    /// <param name="schema">The relation's schema, as the catalog spells it.</param>
    /// <param name="name">The relation's name, as the catalog spells it.</param>
    string? SelectStatement(string schema, string name);

    /// <summary>
    /// The whole statement for one row, or <see langword="null" /> when a name cannot be printed, a value cannot be written or there is no key.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="key">The row key's columns and values, in key order.</param>
    string? RowStatement(string schema, string name, IReadOnlyList<KeyValuePair<string, string?>> key);

    /// <summary>
    /// A <c>WHERE</c> clause for one row: each column compared with its value, a NULL as the dialect's null test - or <see langword="null" /> when there is
    /// nothing to compare, a column cannot be printed or a value cannot be written.
    /// </summary>
    /// <param name="columns">The columns and their values, in order; a <see langword="null" /> value is SQL NULL.</param>
    string? WhereClause(IReadOnlyList<KeyValuePair<string, string?>> columns);

    /// <summary>
    /// <see cref="RowStatement" /> for a row page, which knows each key column's cell: an engine that writes a value by what the column holds answers this.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="key">The row key's columns, their values and their cells, in key order.</param>
    string? RowStatementOf(string schema, string name, IReadOnlyList<SqlKeyColumn> key) => RowStatement(schema, name, SqlKeyColumn.Literals(key));

    /// <summary><see cref="WhereClause" /> for a row page, which knows each column's cell.</summary>
    /// <param name="columns">The columns, their values and their cells, in order.</param>
    string? WhereClauseOf(IReadOnlyList<SqlKeyColumn> columns) => WhereClause(SqlKeyColumn.Literals(columns));
}

/// <summary>One column of a row's key as the row page read it, for the text a person copies.</summary>
/// <param name="Name">The column.</param>
/// <param name="Value">Its value as the key carries it; <see langword="null" /> is SQL NULL.</param>
/// <param name="Cell">What the page read in the column, or <see langword="null" /> where it read none.</param>
internal sealed record SqlKeyColumn(string Name, string? Value, SqlCell? Cell)
{
    /// <summary>The key's pairs, each with the cell of its column.</summary>
    /// <param name="key">The columns and values, in key order.</param>
    /// <param name="columns">The names of the row's columns.</param>
    /// <param name="cells">The row's cells, aligned with <paramref name="columns" />.</param>
    public static IReadOnlyList<SqlKeyColumn> Of(
        IReadOnlyList<KeyValuePair<string, string>> key,
        IReadOnlyList<string> columns,
        IReadOnlyList<SqlCell> cells)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(cells);

        Dictionary<string, SqlCell> read = new(StringComparer.Ordinal);

        for (int i = 0; i < columns.Count && i < cells.Count; i++)
        {
            read[columns[i]] = cells[i];
        }

        return [.. key.Select(x => new SqlKeyColumn(x.Key, x.Value, read.GetValueOrDefault(x.Key)))];
    }

    /// <summary>The names and values alone, for an engine that writes a value by its text.</summary>
    /// <param name="key">The columns.</param>
    public static IReadOnlyList<KeyValuePair<string, string?>> Literals(IReadOnlyList<SqlKeyColumn> key) =>
        [.. key.Select(static x => new KeyValuePair<string, string?>(x.Name, x.Value))];
}
