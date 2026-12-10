using System.Text;

using NpgsqlTypes;

using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Internal.Sql;

/// <summary>The type Marten casts a member's JSON text to when it compares the member.</summary>
internal enum MartenMemberCast
{
    /// <summary>No cast: the JSON text itself (<c>data -&gt;&gt; 'K'</c>).</summary>
    Text,

    /// <summary><c>integer</c>.</summary>
    Integer,

    /// <summary><c>bigint</c>.</summary>
    Bigint,

    /// <summary><c>smallint</c>.</summary>
    Smallint,

    /// <summary><c>numeric</c>.</summary>
    Numeric,

    /// <summary><c>double precision</c>.</summary>
    Double,

    /// <summary><c>real</c>.</summary>
    Real,

    /// <summary><c>boolean</c>.</summary>
    Boolean,

    /// <summary><c>uuid</c>.</summary>
    Uuid,

    /// <summary><c>timestamp without time zone</c>.</summary>
    Timestamp,

    /// <summary><c>timestamp with time zone</c>.</summary>
    TimestampTz,

    /// <summary><c>date</c>.</summary>
    Date,

    /// <summary><c>time without time zone</c>.</summary>
    Time,
}

/// <summary>
/// A member of a document, compared the way Marten writes it: the JSON operators, the member's own type, and - for a date or a time - Marten's
/// <c>mt_immutable_*</c> function, which is what a computed index on the member starts with.
/// </summary>
/// <remarks>
/// <para>
/// <b>Strict, and the only place a JSON key becomes SQL text.</b> <see cref="Read" /> recognizes exactly the shapes Marten's
/// <c>ComputedIndex</c> writes for a member (<see cref="MartenIndexDdl.Locator" />) and nothing else; a key reaches the statement only when it is one
/// the store's own mapping declared, from Marten's own text for it, only when it holds no quote, no backslash and no control character, so
/// the literal reads the same whatever <c>standard_conforming_strings</c> says. Anything the search box types goes to <c>#&gt;&gt;</c> as a
/// <c>text[]</c> parameter, never through here (hard rule 4).
/// </para>
/// <para>
/// Read at <c>V10.0.0</c> and <c>V9.57.0</c>: <c>ComputedIndex.buildColumns</c> writes the member's <c>TypedLocator</c> with the table alias removed.
/// </para>
/// </remarks>
/// <param name="Keys">The JSON keys, outermost first; all but the last are read with <c>-&gt;</c>, the last with <c>-&gt;&gt;</c>.</param>
/// <param name="Cast">The type the text is cast to.</param>
/// <param name="FunctionSchema">The schema of Marten's date function, lower-cased, or <see langword="null" /> where Marten writes a plain cast.</param>
/// <param name="FunctionName">The date function (<c>mt_immutable_timestamp</c>), or <see langword="null" />.</param>
internal sealed record MartenMemberLocator(IReadOnlyList<string> Keys, MartenMemberCast Cast, string? FunctionSchema, string? FunctionName)
{
    private const int MaxKeys = 8;
    private const int MaxKeyLength = 256;
    private const int MaxText = 4096;

    private static readonly string DataRef = DocumentTableInfo.SqlAlias + "." + SqlIdentifier.Quote(DocumentTableInfo.DataColumn);

    private static readonly Dictionary<string, MartenMemberCast> Types = new(StringComparer.Ordinal)
    {
        ["integer"] = MartenMemberCast.Integer,
        ["int"] = MartenMemberCast.Integer,
        ["int4"] = MartenMemberCast.Integer,
        ["bigint"] = MartenMemberCast.Bigint,
        ["int8"] = MartenMemberCast.Bigint,
        ["smallint"] = MartenMemberCast.Smallint,
        ["int2"] = MartenMemberCast.Smallint,
        ["numeric"] = MartenMemberCast.Numeric,
        ["decimal"] = MartenMemberCast.Numeric,
        ["double precision"] = MartenMemberCast.Double,
        ["float8"] = MartenMemberCast.Double,
        ["real"] = MartenMemberCast.Real,
        ["float4"] = MartenMemberCast.Real,
        ["boolean"] = MartenMemberCast.Boolean,
        ["bool"] = MartenMemberCast.Boolean,
        ["uuid"] = MartenMemberCast.Uuid,
        ["timestamp without time zone"] = MartenMemberCast.Timestamp,
        ["timestamp"] = MartenMemberCast.Timestamp,
        ["timestamp with time zone"] = MartenMemberCast.TimestampTz,
        ["timestamptz"] = MartenMemberCast.TimestampTz,
        ["date"] = MartenMemberCast.Date,
        ["time without time zone"] = MartenMemberCast.Time,
        ["time"] = MartenMemberCast.Time,
    };

    private static readonly Dictionary<string, MartenMemberCast> Functions = new(StringComparer.Ordinal)
    {
        ["mt_immutable_timestamp"] = MartenMemberCast.Timestamp,
        ["mt_immutable_timestamptz"] = MartenMemberCast.TimestampTz,
        ["mt_immutable_date"] = MartenMemberCast.Date,
        ["mt_immutable_time"] = MartenMemberCast.Time,
    };

    /// <summary>The Npgsql type a value compared with this member is bound as.</summary>
    public NpgsqlDbType DbType => Cast switch
    {
        MartenMemberCast.Integer => NpgsqlDbType.Integer,
        MartenMemberCast.Bigint => NpgsqlDbType.Bigint,
        MartenMemberCast.Smallint => NpgsqlDbType.Smallint,
        MartenMemberCast.Numeric => NpgsqlDbType.Numeric,
        MartenMemberCast.Double => NpgsqlDbType.Double,
        MartenMemberCast.Real => NpgsqlDbType.Real,
        MartenMemberCast.Boolean => NpgsqlDbType.Boolean,
        MartenMemberCast.Uuid => NpgsqlDbType.Uuid,
        MartenMemberCast.Timestamp => NpgsqlDbType.Timestamp,
        MartenMemberCast.TimestampTz => NpgsqlDbType.TimestampTz,
        MartenMemberCast.Date => NpgsqlDbType.Date,
        MartenMemberCast.Time => NpgsqlDbType.Time,
        _ => NpgsqlDbType.Text,
    };

    /// <summary>
    /// The member as the statement reads its text: <c>(d."data" -&gt; 'A' -&gt;&gt; 'B')</c>. Each key is written between single quotes as it is, which
    /// <see cref="Read" /> guaranteed holds no quote and no backslash.
    /// </summary>
    public string Chain()
    {
        StringBuilder text = new("(");

        text.Append(DataRef);

        for (int i = 0; i < Keys.Count; i++)
        {
            text.Append(i == Keys.Count - 1 ? " ->> '" : " -> '").Append(Keys[i]).Append('\'');
        }

        return text.Append(')').ToString();
    }

    /// <summary>The member as the statement compares it.</summary>
    /// <param name="useFunction">Whether to write Marten's date function, which is what an index on the member starts with; a plain cast is cheaper where none does.</param>
    public string Sql(bool useFunction) => Apply(Chain(), useFunction);

    /// <summary>The member's typed expression of any text expression: the member's own type applied to <paramref name="text" />.</summary>
    /// <param name="text">The SQL text expression: the member's own <see cref="Chain" />, or a bound parameter holding the member's JSON text (a keyset cursor's value).</param>
    /// <param name="useFunction">Whether to write Marten's date function, which is what an index on the member starts with; a plain cast is cheaper where none does.</param>
    public string Apply(string text, bool useFunction)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (Cast == MartenMemberCast.Text)
        {
            return text;
        }

        if (useFunction && FunctionName is not null && FunctionSchema is not null)
        {
            return SqlIdentifier.Quote(FunctionSchema) + "." + SqlIdentifier.Quote(FunctionName) + "(" + text + ")";
        }

        return "CAST(" + text + " AS " + TypeName(Cast) + ")";
    }

    /// <summary>Reads Marten's locator text for a member, or <see langword="null" /> for anything that is not exactly one of the shapes it writes.</summary>
    /// <param name="locator">The text, as <see cref="MartenIndexDdl.Locator" /> returns it.</param>
    public static MartenMemberLocator? Read(string locator)
    {
        ArgumentNullException.ThrowIfNull(locator);

        string text = locator.Trim();

        if (text.Length > MaxText || text.Length < 2)
        {
            return null;
        }

        if (text[0] == '(' && text[^1] == ')' && MatchingClose(text, 0) == text.Length - 1)
        {
            text = text[1..^1].Trim();
        }

        // data ->> 'K'
        if (ReadChain(text, 0, out IReadOnlyList<string>? plain, out int end) && end == text.Length)
        {
            return new MartenMemberLocator(plain, MartenMemberCast.Text, null, null);
        }

        // CAST( chain as TYPE )
        if (Word(text, 0, out string first, out int afterFirst) && string.Equals(first, "cast", StringComparison.OrdinalIgnoreCase))
        {
            int at = SkipSpace(text, afterFirst);

            if (at < text.Length && text[at] == '(' && MatchingClose(text, at) == text.Length - 1
                && ReadChain(text, at + 1, out IReadOnlyList<string>? keys, out int afterChain))
            {
                int asAt = SkipSpace(text, afterChain);

                if (asAt > afterChain && Word(text, asAt, out string asWord, out int afterAs) && string.Equals(asWord, "as", StringComparison.OrdinalIgnoreCase)
                    && afterAs < text.Length && char.IsWhiteSpace(text[afterAs]))
                {
                    string type = string.Join(' ', text[afterAs..^1].Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

                    if (Types.TryGetValue(type, out MartenMemberCast cast))
                    {
                        return new MartenMemberLocator(keys, cast, null, null);
                    }
                }
            }

            return null;
        }

        // schema.mt_immutable_timestamp( chain )
        if (first.Length > 0 && afterFirst < text.Length && text[afterFirst] == '.'
            && Word(text, afterFirst + 1, out string function, out int afterFunction)
            && Functions.TryGetValue(function.ToLowerInvariant(), out MartenMemberCast functionCast))
        {
            int open = SkipSpace(text, afterFunction);

            if (open < text.Length && text[open] == '(' && MatchingClose(text, open) == text.Length - 1
                && ReadChain(text, open + 1, out IReadOnlyList<string>? functionKeys, out int afterFunctionChain) && SkipSpace(text, afterFunctionChain) == text.Length - 1)
            {
                return new MartenMemberLocator(functionKeys, functionCast, first.ToLowerInvariant(), function.ToLowerInvariant());
            }
        }

        return null;
    }

    private static string TypeName(MartenMemberCast cast) => cast switch
    {
        MartenMemberCast.Integer => "integer",
        MartenMemberCast.Bigint => "bigint",
        MartenMemberCast.Smallint => "smallint",
        MartenMemberCast.Numeric => "numeric",
        MartenMemberCast.Double => "double precision",
        MartenMemberCast.Real => "real",
        MartenMemberCast.Boolean => "boolean",
        MartenMemberCast.Uuid => "uuid",
        MartenMemberCast.Timestamp => "timestamp without time zone",
        MartenMemberCast.TimestampTz => "timestamp with time zone",
        MartenMemberCast.Date => "date",
        MartenMemberCast.Time => "time without time zone",
        _ => throw new ArgumentOutOfRangeException(nameof(cast), cast, "Text has no type to cast to."),
    };

    /// <summary><c>data</c>, then zero or more <c>-&gt; 'K'</c>, then <c>-&gt;&gt; 'K'</c>, from <paramref name="start" />; the text up to <paramref name="end" /> is the chain.</summary>
    private static bool ReadChain(string text, int start, out IReadOnlyList<string> keys, out int end)
    {
        keys = [];
        end = start;

        int at = SkipSpace(text, start);

        if (!Word(text, at, out string data, out at) || !string.Equals(data, "data", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        List<string> found = [];
        bool last = false;

        while (true)
        {
            int next = SkipSpace(text, at);

            if (string.CompareOrdinal(text, next, "->>", 0, 3) == 0)
            {
                last = true;
                next += 3;
            }
            else if (string.CompareOrdinal(text, next, "->", 0, 2) == 0)
            {
                next += 2;
            }
            else
            {
                break;
            }

            next = SkipSpace(text, next);

            if (next >= text.Length || text[next] != '\'')
            {
                return false;
            }

            int close = text.IndexOf('\'', next + 1);

            if (close < 0 || (close + 1 < text.Length && text[close + 1] == '\''))
            {
                return false;
            }

            string key = text[(next + 1)..close];

            if (key.Length is 0 or > MaxKeyLength || key.Any(static c => c == '\\' || char.IsControl(c)) || found.Count >= MaxKeys)
            {
                return false;
            }

            found.Add(key);
            at = close + 1;

            if (last)
            {
                break;
            }
        }

        if (!last || found.Count == 0)
        {
            return false;
        }

        keys = found;
        end = at;

        return true;
    }

    private static bool Word(string text, int at, out string word, out int end)
    {
        end = at;
        word = string.Empty;

        if (at >= text.Length || !(char.IsAsciiLetter(text[at]) || text[at] == '_'))
        {
            return false;
        }

        end = at + 1;

        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '_' or '$'))
        {
            end++;
        }

        word = text[at..end];

        return true;
    }

    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
        {
            at++;
        }

        return at;
    }

    /// <summary>The index of the parenthesis closing the one at <paramref name="open" />, skipping a quoted key, or -1.</summary>
    private static int MatchingClose(string text, int open)
    {
        int depth = 0;
        bool quoted = false;

        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];

            if (c == '\'')
            {
                quoted = !quoted;
            }
            else if (!quoted && c == '(')
            {
                depth++;
            }
            else if (!quoted && c == ')' && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>A member the Documents search compares as Marten does, and whether to write Marten's date function for it.</summary>
/// <param name="Locator">Marten's expression for the member.</param>
/// <param name="UseFunction">Whether an index of the table starts with the member's date function, so the statement writes it; elsewhere an inline cast is cheaper and answers the same.</param>
/// <param name="MemberType">The member's type, with <see cref="Nullable{T}" /> unwrapped.</param>
internal sealed record SearchMember(MartenMemberLocator Locator, bool UseFunction, Type MemberType);

/// <summary>A member the Documents list sorts by its typed value, as Marten compares it, and whether to write Marten's date function for it.</summary>
/// <param name="Locator">Marten's expression for the member.</param>
/// <param name="UseFunction">Whether the statement writes Marten's date function: only for an ascending sort an index of the table starts with it; elsewhere an inline cast costs a fifth.</param>
/// <param name="Members">The CLR members, outermost first, which name the index the studio would offer (<c>Index(x =&gt; x.A.B)</c>).</param>
internal sealed record SortMember(MartenMemberLocator Locator, bool UseFunction, IReadOnlyList<System.Reflection.MemberInfo> Members);
