namespace DataStudio.Sqlite.Services.Database;

/// <summary>What a trigger's header says: when it fires and what fires it.</summary>
/// <param name="Timing"><c>BEFORE</c>, <c>AFTER</c> or <c>INSTEAD OF</c>.</param>
/// <param name="Events">The one event that fires it: <c>INSERT</c>, <c>UPDATE</c> or <c>DELETE</c> (SQLite has one a trigger).</param>
internal sealed record SqliteTriggerHeader(string Timing, IReadOnlyList<string> Events);

/// <summary>
/// What the browser needs of the text SQLite keeps of an object (<c>sqlite_master.sql</c>), which is the only place some facts are: a trigger's timing and event, the
/// module behind a virtual table, whether a table is <c>AUTOINCREMENT</c>. A small reader of words that skips comments and quoted text; it parses no SQL beyond the few
/// words it looks for, and says nothing (<see langword="null" />) when the text is not shaped as expected.
/// </summary>
internal static class SqliteDdl
{
    /// <summary>One word, quoted name or punctuation mark of the text.</summary>
    /// <param name="Text">The word upper-cased, the quoted name unquoted, or the character.</param>
    /// <param name="IsWord">Whether it is a bare word: not a quoted name, a string or punctuation.</param>
    /// <param name="Raw">The word as it was written: a module's name is said as its author wrote it.</param>
    internal readonly record struct Token(string Text, bool IsWord, string Raw);

    /// <summary>The words of <paramref name="sql" />, comments dropped.</summary>
    /// <param name="sql">The text <c>sqlite_master</c> keeps.</param>
    internal static IReadOnlyList<Token> Lex(string? sql)
    {
        List<Token> tokens = [];

        if (string.IsNullOrEmpty(sql))
        {
            return tokens;
        }

        int i = 0;

        while (i < sql.Length)
        {
            char c = sql[i];

            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                int end = sql.IndexOf('\n', i);
                i = end < 0 ? sql.Length : end + 1;
            }
            else if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                int end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
            }
            else if (c is '\'' or '"' or '`')
            {
                (string text, int next) = Quoted(sql, i, c);
                tokens.Add(new Token(text, false, text));
                i = next;
            }
            else if (c == '[')
            {
                int end = sql.IndexOf(']', i + 1);
                end = end < 0 ? sql.Length : end;
                tokens.Add(new Token(sql[(i + 1)..end], false, sql[(i + 1)..end]));
                i = Math.Min(end + 1, sql.Length);
            }
            else if (char.IsLetterOrDigit(c) || c is '_' or '$')
            {
                int start = i;

                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '$'))
                {
                    i++;
                }

                tokens.Add(new Token(sql[start..i].ToUpperInvariant(), true, sql[start..i]));
            }
            else
            {
                tokens.Add(new Token(c.ToString(), false, c.ToString()));
                i++;
            }
        }

        return tokens;
    }

    /// <summary>A trigger's timing and event from its <c>CREATE TRIGGER</c> text, or <see langword="null" /> when the text is not that.</summary>
    /// <param name="sql">The trigger's text.</param>
    internal static SqliteTriggerHeader? TriggerHeader(string? sql)
    {
        IReadOnlyList<Token> tokens = Lex(sql);
        int i = 0;

        if (!Word(tokens, i++, "CREATE"))
        {
            return null;
        }

        if (Word(tokens, i, "TEMP") || Word(tokens, i, "TEMPORARY"))
        {
            i++;
        }

        if (!Word(tokens, i++, "TRIGGER"))
        {
            return null;
        }

        if (Word(tokens, i, "IF") && Word(tokens, i + 1, "NOT") && Word(tokens, i + 2, "EXISTS"))
        {
            i += 3;
        }

        // The name, possibly schema-qualified: a word, a quoted name, or two of them with a dot between.
        i = SkipName(tokens, i);

        // SQLite's own default when no timing is written.
        string timing = "BEFORE";

        if (Word(tokens, i, "BEFORE"))
        {
            i++;
        }
        else if (Word(tokens, i, "AFTER"))
        {
            timing = "AFTER";
            i++;
        }
        else if (Word(tokens, i, "INSTEAD") && Word(tokens, i + 1, "OF"))
        {
            timing = "INSTEAD OF";
            i += 2;
        }

        string? action = i < tokens.Count && tokens[i].IsWord && tokens[i].Text is "DELETE" or "INSERT" or "UPDATE" ? tokens[i].Text : null;

        return action is null ? null : new SqliteTriggerHeader(timing, [action]);
    }

    /// <summary>The module a <c>CREATE VIRTUAL TABLE ... USING module</c> text names, or <see langword="null" /> when it is not that.</summary>
    /// <param name="sql">The table's text.</param>
    internal static string? VirtualModule(string? sql)
    {
        IReadOnlyList<Token> tokens = Lex(sql);

        if (tokens.Count < 4 || !Word(tokens, 0, "CREATE") || !Word(tokens, 1, "VIRTUAL") || !Word(tokens, 2, "TABLE"))
        {
            return null;
        }

        for (int i = 3; i < tokens.Count - 1; i++)
        {
            if (Word(tokens, i, "USING"))
            {
                return tokens[i + 1].Raw;
            }
        }

        return null;
    }

    /// <summary>Whether a table's text declares <c>AUTOINCREMENT</c>.</summary>
    /// <param name="sql">The table's text.</param>
    internal static bool IsAutoincrement(string? sql) => Lex(sql).Any(static x => x.IsWord && x.Text == "AUTOINCREMENT");

    private static bool Word(IReadOnlyList<Token> tokens, int index, string word) =>
        index < tokens.Count && tokens[index].IsWord && string.Equals(tokens[index].Text, word, StringComparison.Ordinal);

    private static int SkipName(IReadOnlyList<Token> tokens, int index)
    {
        if (index >= tokens.Count)
        {
            return index;
        }

        index++;

        if (index + 1 < tokens.Count && tokens[index].Text == "." && !tokens[index].IsWord)
        {
            index += 2;
        }

        return index;
    }

    private static (string Text, int Next) Quoted(string sql, int start, char quote)
    {
        System.Text.StringBuilder text = new();
        int i = start + 1;

        while (i < sql.Length)
        {
            if (sql[i] == quote)
            {
                if (i + 1 < sql.Length && sql[i + 1] == quote)
                {
                    text.Append(quote);
                    i += 2;
                    continue;
                }

                return (text.ToString(), i + 1);
            }

            text.Append(sql[i]);
            i++;
        }

        return (text.ToString(), sql.Length);
    }
}
