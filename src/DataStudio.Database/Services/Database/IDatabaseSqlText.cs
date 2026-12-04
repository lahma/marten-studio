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
}
