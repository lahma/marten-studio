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
    /// <param name="IsQuoted">Whether it was quoted - a name in quotes, backticks or brackets, or a string - so that a quoted <c>(</c> is not a parenthesis.</param>
    /// <param name="IsString">Whether the quote that opened it was a single quote: a string value, which is not a name (<c>'a' IS NOT NULL</c> tests a constant), where <c>"a"</c>, a backtick or brackets quote a name.</param>
    internal readonly record struct Token(string Text, bool IsWord, string Raw, bool IsQuoted = false, bool IsString = false);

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
                tokens.Add(new Token(text, false, text, IsQuoted: true, IsString: c == '\''));
                i = next;
            }
            else if (c == '[')
            {
                int end = sql.IndexOf(']', i + 1);
                end = end < 0 ? sql.Length : end;
                tokens.Add(new Token(sql[(i + 1)..end], false, sql[(i + 1)..end], IsQuoted: true));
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

    /// <summary>
    /// The columns a partial index's <c>WHERE</c> tests for <c>IS NOT NULL</c> and nothing else, in order of appearance and distinct ignoring case, from its
    /// <c>CREATE INDEX</c> text - or <see langword="null" /> for no predicate and for any other: the terms after the column list's <c>WHERE</c> must be
    /// <c>name IS NOT NULL</c>, <c>name NOTNULL</c> or <c>name NOT NULL</c>, <c>name</c> a bare word or a quoted name, joined by <c>AND</c>, each term and each
    /// group optionally parenthesised. An <c>OR</c>, a <c>NOT (x IS NULL)</c>, a qualified name, a function, a comparison and a trailing token are all
    /// <see langword="null" />.
    /// </summary>
    /// <param name="createIndexSql">The index's text in <c>sqlite_schema</c>.</param>
    internal static IReadOnlyList<string>? NotNullPredicateColumns(string? createIndexSql)
    {
        IReadOnlyList<Token> tokens = Lex(createIndexSql);

        if (!Word(tokens, 0, "CREATE"))
        {
            return null;
        }

        int i = 0;

        while (i < tokens.Count && !Punctuation(tokens, i, "("))
        {
            i++;
        }

        // The column list, to its closing parenthesis; the predicate follows it at depth zero.
        int depth = 0;

        do
        {
            if (Punctuation(tokens, i, "("))
            {
                depth++;
            }
            else if (Punctuation(tokens, i, ")"))
            {
                depth--;
            }

            i++;
        }
        while (i < tokens.Count && depth > 0);

        if (depth != 0 || !Word(tokens, i, "WHERE"))
        {
            return null;
        }

        List<string> columns = [];
        int end = Conjunction(tokens, i + 1, columns, 0);

        return end == tokens.Count && columns.Count > 0 ? [.. columns.Distinct(StringComparer.OrdinalIgnoreCase)] : null;
    }

    /// <summary>Terms joined by <c>AND</c> from <paramref name="index" />; the index after the last, or -1.</summary>
    private static int Conjunction(IReadOnlyList<Token> tokens, int index, List<string> columns, int depth)
    {
        index = Term(tokens, index, columns, depth);

        while (index >= 0 && Word(tokens, index, "AND"))
        {
            index = Term(tokens, index + 1, columns, depth);
        }

        return index;
    }

    private static int Term(IReadOnlyList<Token> tokens, int index, List<string> columns, int depth)
    {
        if (depth > 32 || index >= tokens.Count)
        {
            return -1;
        }

        if (Punctuation(tokens, index, "("))
        {
            int inner = Conjunction(tokens, index + 1, columns, depth + 1);
            return inner >= 0 && Punctuation(tokens, inner, ")") ? inner + 1 : -1;
        }

        Token name = tokens[index];

        // A single-quoted string is a value, not a column: SQLite tests a constant and the index holds every row.
        if (name.IsString)
        {
            return -1;
        }

        // A bare word that is one of the grammar's own is no column.
        if (!name.IsQuoted && (!name.IsWord || name.Text is "NOT" or "NULL" or "AND" or "OR" or "IS" or "NOTNULL" or "ISNULL"))
        {
            return -1;
        }

        int next;

        if (Word(tokens, index + 1, "IS") && Word(tokens, index + 2, "NOT") && Word(tokens, index + 3, "NULL"))
        {
            next = index + 4;
        }
        else if (Word(tokens, index + 1, "NOTNULL"))
        {
            next = index + 2;
        }
        else if (Word(tokens, index + 1, "NOT") && Word(tokens, index + 2, "NULL"))
        {
            next = index + 3;
        }
        else
        {
            return -1;
        }

        columns.Add(name.IsQuoted ? name.Text : name.Raw);
        return next;
    }

    private static bool Punctuation(IReadOnlyList<Token> tokens, int index, string text) =>
        index < tokens.Count && !tokens[index].IsWord && !tokens[index].IsQuoted && string.Equals(tokens[index].Text, text, StringComparison.Ordinal);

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
