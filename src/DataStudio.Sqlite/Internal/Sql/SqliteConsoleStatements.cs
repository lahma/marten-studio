using DataStudio.Database.Services.Query;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// The SQL text of the SQLite module's console (hard rule 4: every character of module SQL text is in this folder): what an Explain button puts in front of the statement a
/// person typed, the one word of it the advisory guard reads, and the statements offered before anything has run.
/// </summary>
/// <remarks>
/// <b>Nothing here parses SQL.</b> The studio never splits or reads a statement to decide what may run: SQLite's own prepare does, under the read guard's authorizer (D52). The word
/// read here is the first one after whitespace and comments, and it only decides whether an Explain button is refused for a statement that is an <c>EXPLAIN</c> already - a wrong
/// answer sends a statement SQLite itself then refuses or runs on the guarded connection, never one the guard would not have seen.
/// </remarks>
internal static class SqliteConsoleStatements
{
    /// <summary>What the Explain button puts in front of the statement: SQLite's plan, which plans the statement and never steps it.</summary>
    private const string ExplainQueryPlan = "explain query plan ";

    /// <summary>The statements the console offers before anything has run: catalog reads, each one statement the read guard accepts. None is about a document type, so none carries an alias.</summary>
    public static IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples { get; } =
    [
        (
            "The library and the database",
            "select sqlite_version() as version, (select count(*) from sqlite_schema) as objects",
            null),
        (
            "Tables, views and triggers",
            "select type, name, tbl_name\n" +
            "  from sqlite_schema\n" +
            " where substr(name, 1, 7) <> 'sqlite_'\n" +
            " order by type, name",
            null),
        (
            "The tables and how they are stored",
            "select schema, name, type, ncol, wr as without_rowid, strict\n" +
            "  from pragma_table_list\n" +
            " where substr(name, 1, 7) <> 'sqlite_'\n" +
            " order by name",
            null),
    ];

    /// <summary>
    /// <paramref name="statement" /> as sent for <paramref name="explain" />: a plain string prefix, so that it can be asked before the gate and needs no connection, no library and no parse.
    /// SQLite has no <c>EXPLAIN ANALYZE</c>, so the analyzing mode, which the console never offers, is a plan too: it can only plan.
    /// </summary>
    /// <param name="statement">The statement as typed.</param>
    /// <param name="explain">What the button asked for.</param>
    public static ConsoleSent Wrap(string statement, SqlExplain explain)
    {
        ArgumentNullException.ThrowIfNull(statement);

        return explain == SqlExplain.None ? new ConsoleSent(statement, 0) : new ConsoleSent(ExplainQueryPlan + statement, ExplainQueryPlan.Length);
    }

    /// <summary>
    /// The first word of <paramref name="statement" /> after whitespace and comments, or <see langword="null" /> when the text is nothing but those. It reads no further than the word.
    /// </summary>
    /// <param name="statement">The statement as typed.</param>
    /// <param name="start">Where the word starts, or the text's length when there is none.</param>
    public static string? FirstWord(string statement, out int start)
    {
        ArgumentNullException.ThrowIfNull(statement);

        int index = 0;

        while (index < statement.Length)
        {
            char c = statement[index];

            if (char.IsWhiteSpace(c))
            {
                index++;
            }
            else if (c == '-' && index + 1 < statement.Length && statement[index + 1] == '-')
            {
                int end = statement.IndexOf('\n', index);
                index = end < 0 ? statement.Length : end + 1;
            }
            else if (c == '/' && index + 1 < statement.Length && statement[index + 1] == '*')
            {
                int end = statement.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? statement.Length : end + 2;
            }
            else
            {
                break;
            }
        }

        start = index;

        if (index >= statement.Length)
        {
            return null;
        }

        int last = index;

        while (last < statement.Length && char.IsAsciiLetterOrDigit(statement[last]))
        {
            last++;
        }

        return statement[index..last];
    }
}
