using System.Text;
using System.Text.RegularExpressions;

using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Services.Query;

/// <summary>
/// #186: the text rules that decide whether an index the store declares serves a JSON filter a plan printed - pure, bounded and
/// literal-aware (a <c>'…'</c> literal, with <c>''</c> and an <c>E''</c> string's backslashes, is one token, copied verbatim and never
/// changed). An index serves a filter on <i>exactly the expression it starts with</i>, so the comparison is between two
/// <see cref="Normalize" />d texts: the one Postgres deparsed into the plan and the one Marten wrote into the index's DDL.
/// </summary>
/// <remarks>
/// Text in, text out, nothing run: nothing here becomes SQL, and input longer than <see cref="PlanConditionText.MaxCharacters" /> (or
/// holding more tokens than <see cref="PlanConditionText.MaxTokens" />) answers the empty string or list.
/// </remarks>
internal static partial class JsonIndexExpression
{
    private enum Kind
    {
        Word,
        Literal,
        Number,
        Punct,
        Cast,
        Op,
    }

    private readonly record struct Token(Kind Kind, string Text);

    /// <summary>The words that continue a multi-word type name: <c>character varying</c>, <c>timestamp without time zone</c>.</summary>
    private static readonly HashSet<string> TypeWords = new(StringComparer.Ordinal) { "varying", "precision", "with", "without", "time", "zone" };

    private static readonly Dictionary<string, string> TypeAliases = new(StringComparer.Ordinal)
    {
        ["int"] = "integer",
        ["int4"] = "integer",
        ["int8"] = "bigint",
        ["int2"] = "smallint",
        ["bool"] = "boolean",
        ["float8"] = "doubleprecision",
        ["float4"] = "real",
        ["decimal"] = "numeric",
        ["varchar"] = "charactervarying",
        ["timestamptz"] = "timestampwithtimezone",
        ["timestamp"] = "timestampwithouttimezone",
        ["timetz"] = "timewithtimezone",
        ["time"] = "timewithouttimezone",
        ["char"] = "character",
        ["bpchar"] = "character",
    };

    /// <summary>Words that are never a function's name.</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or", "not", "any", "all", "some", "in", "exists", "array", "case", "when", "then", "else", "between", "like", "ilike",
        "similar", "is", "varying", "precision", "with", "without", "zone", "time", "cast", "as",
    };

    private const int MaxParentheses = 16;

    // ---------------------------------------------------------------------------------------------------------------
    // Normalize
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The canonical text two expressions are compared by: qualifiers, double quotes, <c>cast(x as t)</c> versus <c>x::t</c>, casts of a
    /// literal, type modifiers and aliases, parentheses and whitespace all written away; a literal (a JSON key keeps its case) never.
    /// </summary>
    /// <param name="expression">An expression as <c>EXPLAIN</c> deparses it or as Marten writes it into an index.</param>
    public static string Normalize(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > PlanConditionText.MaxCharacters || Tokenize(expression) is not { } tokens)
        {
            return string.Empty;
        }

        tokens = RewriteCasts(tokens);
        tokens = DropQualifiers(tokens);
        tokens = RewriteTypes(tokens);

        StringBuilder text = new();

        foreach (Token token in tokens)
        {
            if (token.Kind == Kind.Punct && token.Text is "(" or ")")
            {
                continue;
            }

            text.Append(token.Text);
        }

        return text.ToString();
    }

    /// <summary>(a) <c>cast ( X as T )</c> becomes <c>( X ) :: T</c>; the last depth-0 <c>as</c> splits it.</summary>
    private static List<Token> RewriteCasts(List<Token> tokens)
    {
        for (int guard = 0; guard < tokens.Count; guard++)
        {
            int at = -1;

            for (int i = 0; i + 1 < tokens.Count; i++)
            {
                if (tokens[i] is { Kind: Kind.Word, Text: "cast" } && tokens[i + 1] is { Kind: Kind.Punct, Text: "(" })
                {
                    at = i;
                    break;
                }
            }

            if (at < 0)
            {
                break;
            }

            int close = MatchClose(tokens, at + 1);
            int split = -1;
            int depth = 0;

            for (int i = at + 2; close > 0 && i < close; i++)
            {
                if (tokens[i] is { Kind: Kind.Punct, Text: "(" })
                {
                    depth++;
                }
                else if (tokens[i] is { Kind: Kind.Punct, Text: ")" })
                {
                    depth--;
                }
                else if (depth == 0 && tokens[i] is { Kind: Kind.Word, Text: "as" })
                {
                    split = i;
                }
            }

            if (close < 0 || split < 0)
            {
                break;
            }

            List<Token> next = [.. tokens.Take(at), new Token(Kind.Punct, "(")];
            next.AddRange(tokens.Skip(at + 2).Take(split - at - 2));
            next.Add(new Token(Kind.Punct, ")"));
            next.Add(new Token(Kind.Cast, "::"));
            next.AddRange(tokens.Skip(split + 1).Take(close - split - 1));
            next.AddRange(tokens.Skip(close + 1));
            tokens = next;
        }

        return tokens;
    }

    private static int MatchClose(List<Token> tokens, int open)
    {
        int depth = 0;

        for (int i = open; i < tokens.Count; i++)
        {
            if (tokens[i] is { Kind: Kind.Punct, Text: "(" })
            {
                depth++;
            }
            else if (tokens[i] is { Kind: Kind.Punct, Text: ")" } && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>(b) <c>d.data</c> becomes <c>data</c>, <c>public.f</c> becomes <c>f</c>.</summary>
    private static List<Token> DropQualifiers(List<Token> tokens)
    {
        List<Token> kept = [];

        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == Kind.Word && i + 2 < tokens.Count && tokens[i + 1] is { Kind: Kind.Punct, Text: "." } && tokens[i + 2].Kind == Kind.Word)
            {
                i++;
                continue;
            }

            kept.Add(tokens[i]);
        }

        return kept;
    }

    /// <summary>(c) a cast after a literal goes; (d) any other cast keeps its type, without a modifier, joined and unaliased.</summary>
    private static List<Token> RewriteTypes(List<Token> tokens)
    {
        List<Token> kept = [];

        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != Kind.Cast)
            {
                kept.Add(tokens[i]);
                continue;
            }

            int j = i + 1;
            StringBuilder type = new();
            string brackets = string.Empty;

            if (j < tokens.Count && tokens[j].Kind == Kind.Word)
            {
                type.Append(tokens[j].Text);
                j++;

                while (j < tokens.Count)
                {
                    if (ModifierEnd(tokens, j) is { } after)
                    {
                        j = after;
                    }
                    else if (tokens[j].Kind == Kind.Word && TypeWords.Contains(tokens[j].Text))
                    {
                        type.Append(tokens[j].Text);
                        j++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            while (j + 1 < tokens.Count && tokens[j] is { Kind: Kind.Punct, Text: "[" } && tokens[j + 1] is { Kind: Kind.Punct, Text: "]" })
            {
                brackets += "[]";
                j += 2;
            }

            i = j - 1;

            if (kept.Count > 0 && kept[^1].Kind == Kind.Literal)
            {
                continue;
            }

            string joined = type.ToString();
            kept.Add(new Token(Kind.Cast, "::"));
            kept.Add(new Token(Kind.Word, (TypeAliases.TryGetValue(joined, out string? alias) ? alias : joined) + brackets));
        }

        return kept;
    }

    /// <summary>The index after a type modifier <c>( n )</c> or <c>( n , m )</c> at <paramref name="at" />, or <see langword="null" />.</summary>
    private static int? ModifierEnd(List<Token> tokens, int at)
    {
        if (at + 2 < tokens.Count
            && tokens[at] is { Kind: Kind.Punct, Text: "(" }
            && tokens[at + 1].Kind == Kind.Number)
        {
            if (tokens[at + 2] is { Kind: Kind.Punct, Text: ")" })
            {
                return at + 3;
            }

            if (at + 4 < tokens.Count && tokens[at + 2] is { Kind: Kind.Punct, Text: "," } && tokens[at + 3].Kind == Kind.Number
                && tokens[at + 4] is { Kind: Kind.Punct, Text: ")" })
            {
                return at + 5;
            }
        }

        return null;
    }

    private static List<Token>? Tokenize(string text)
    {
        List<Token> tokens = [];
        int i = 0;

        while (i < text.Length)
        {
            if (tokens.Count >= PlanConditionText.MaxTokens)
            {
                return null;
            }

            char c = text[i];

            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '\'')
            {
                int end = SkipLiteral(text, i, escapes: false);
                tokens.Add(new Token(Kind.Literal, text[i..end]));
                i = end;
            }
            else if (c == '"')
            {
                StringBuilder name = new();
                i++;

                while (i < text.Length)
                {
                    if (text[i] == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            name.Append('"');
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    name.Append(text[i]);
                    i++;
                }

                tokens.Add(new Token(Kind.Word, name.ToString()));
            }
            else if (c == ':' && i + 1 < text.Length && text[i + 1] == ':')
            {
                tokens.Add(new Token(Kind.Cast, "::"));
                i += 2;
            }
            else if (c == '$' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
            {
                int end = i + 1;

                while (end < text.Length && char.IsAsciiDigit(text[end]))
                {
                    end++;
                }

                tokens.Add(new Token(Kind.Word, text[i..end]));
                i = end;
            }
            else if (char.IsAsciiDigit(c))
            {
                int end = i;

                while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '.'))
                {
                    end++;
                }

                tokens.Add(new Token(Kind.Number, text[i..end]));
                i = end;
            }
            else if (char.IsLetter(c) || c == '_')
            {
                int end = i;

                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_' || text[end] == '$'))
                {
                    end++;
                }

                if (end - i == 1 && c is 'E' or 'e' && end < text.Length && text[end] == '\'')
                {
                    int close = SkipLiteral(text, end, escapes: true);
                    tokens.Add(new Token(Kind.Literal, text[i..close]));
                    i = close;
                }
                else
                {
                    tokens.Add(new Token(Kind.Word, text[i..end].ToLowerInvariant()));
                    i = end;
                }
            }
            else if (c is '(' or ')' or ',' or '.' or '[' or ']')
            {
                tokens.Add(new Token(Kind.Punct, c.ToString()));
                i++;
            }
            else if (IsOperatorChar(c))
            {
                int end = i;

                while (end < text.Length && IsOperatorChar(text[end]))
                {
                    end++;
                }

                tokens.Add(new Token(Kind.Op, text[i..end]));
                i = end;
            }
            else
            {
                tokens.Add(new Token(Kind.Punct, c.ToString()));
                i++;
            }
        }

        return tokens;
    }

    private static bool IsOperatorChar(char c) => c is '+' or '-' or '*' or '/' or '<' or '>' or '=' or '~' or '!' or '@' or '#' or '%' or '^' or '&' or '|' or '?';

    private static int SkipLiteral(string text, int open, bool escapes)
    {
        int i = open + 1;

        while (i < text.Length)
        {
            if (escapes && text[i] == '\\' && i + 1 < text.Length)
            {
                i += 2;
                continue;
            }

            if (text[i] == '\'')
            {
                if (i + 1 < text.Length && text[i + 1] == '\'')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return text.Length;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The index's text
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The lower-cased word after <c>USING</c> in a <c>CREATE INDEX</c> text (<c>btree</c>, <c>gin</c>), or empty.</summary>
    /// <param name="definition">The index's DDL.</param>
    public static string Method(string definition)
    {
        if (string.IsNullOrEmpty(definition) || definition.Length > PlanConditionText.MaxCharacters)
        {
            return string.Empty;
        }

        Match match = UsingClause().Match(definition);
        return match.Success ? match.Groups["method"].Value.ToLowerInvariant() : string.Empty;
    }

    /// <summary>The contents of the index's outermost column-list parentheses (the first set after <c>USING</c>), or <see langword="null" />.</summary>
    /// <param name="definition">The index's DDL.</param>
    internal static string? IndexBody(string definition)
    {
        int usingClause = definition.IndexOf("using ", StringComparison.OrdinalIgnoreCase);
        int open = IndexOfOutside(definition, '(', usingClause < 0 ? 0 : usingClause);

        if (open < 0)
        {
            return null;
        }

        int close = MatchClose(definition, open);
        return close < 0 ? null : definition[(open + 1)..close];
    }

    /// <summary>The keys of the index's column list, as written, each cut to its expression (an operator class, a sort order, a collation dropped).</summary>
    /// <param name="definition">The index's DDL.</param>
    public static IReadOnlyList<string> Keys(string definition) => [.. KeyParts(definition).Select(static x => x.Expression)];

    /// <summary>
    /// The keys of the index's column list: each one's expression as written, the operator class after it (lower-cased, without a schema
    /// or a parameter list), its collation (unquoted, case kept) and its sort order.
    /// </summary>
    /// <param name="definition">The index's DDL.</param>
    public static IReadOnlyList<IndexKeyPart> KeyParts(string definition)
    {
        if (string.IsNullOrEmpty(definition) || definition.Length > PlanConditionText.MaxCharacters || IndexBody(definition) is not { } body)
        {
            return [];
        }

        List<IndexKeyPart> keys = [];
        int start = 0;
        int depth = 0;

        for (int i = 0; i <= body.Length; i++)
        {
            if (i < body.Length && body[i] == '\'')
            {
                i = SkipLiteral(body, i, escapes: i > 0 && body[i - 1] is 'E' or 'e') - 1;
            }
            else if (i < body.Length && body[i] == '(')
            {
                depth++;
            }
            else if (i < body.Length && body[i] == ')')
            {
                depth--;
            }
            else if (i == body.Length || (body[i] == ',' && depth == 0))
            {
                if (KeyPart(body[start..i].Trim()) is { Expression.Length: > 0 } key)
                {
                    keys.Add(key);
                }

                start = i + 1;
            }
        }

        return keys;
    }

    private static IndexKeyPart KeyPart(string part)
    {
        string expression = KeyExpression(part);
        string rest = part[expression.Length..];
        string? operatorClass = null;
        string? collation = null;
        bool descending = false;
        bool? nullsFirst = null;
        string previous = string.Empty;
        int i = 0;

        while (i < rest.Length)
        {
            if (char.IsWhiteSpace(rest[i]))
            {
                i++;
            }
            else if (rest[i] == '(')
            {
                int close = MatchClose(rest, i);
                i = close < 0 ? rest.Length : close + 1;
            }
            else
            {
                string word = ReadName(rest, ref i);

                if (word.Length == 0)
                {
                    i++;
                    previous = string.Empty;
                }
                else if (string.Equals(word, "collate", StringComparison.OrdinalIgnoreCase))
                {
                    while (i < rest.Length && char.IsWhiteSpace(rest[i]))
                    {
                        i++;
                    }

                    collation ??= ReadName(rest, ref i);
                    previous = string.Empty;
                }
                else if (word.Length <= 5 && word.ToLowerInvariant() is "asc" or "desc" or "nulls" or "first" or "last")
                {
                    // The sort order is read, not dropped (REVIEW-PL-7 F1): `desc` and `nulls first | last`, the placement
                    // Postgres gives a key with no NULLS clause being the one that goes with its direction.
                    string lower = word.ToLowerInvariant();

                    switch (lower)
                    {
                        case "asc":
                            descending = false;
                            break;
                        case "desc":
                            descending = true;
                            break;
                        case "first" when previous == "nulls":
                            nullsFirst = true;
                            break;
                        case "last" when previous == "nulls":
                            nullsFirst = false;
                            break;
                    }

                    previous = lower;
                }
                else
                {
                    operatorClass ??= word.ToLowerInvariant();
                    previous = string.Empty;
                }
            }
        }

        return new IndexKeyPart(expression, operatorClass, collation)
        {
            Descending = descending,
            NullsFirst = nullsFirst ?? descending,
        };
    }

    /// <summary>One name read from <paramref name="at" />: a word or a double-quoted identifier, the schema before a dot dropped and the quotes removed.</summary>
    private static string ReadName(string text, ref int at)
    {
        string name = string.Empty;

        while (true)
        {
            int begin = at;

            if (at < text.Length && text[at] == '"')
            {
                StringBuilder quoted = new();
                at++;

                while (at < text.Length)
                {
                    if (text[at] == '"')
                    {
                        if (at + 1 < text.Length && text[at + 1] == '"')
                        {
                            quoted.Append('"');
                            at += 2;
                            continue;
                        }

                        at++;
                        break;
                    }

                    quoted.Append(text[at]);
                    at++;
                }

                name = quoted.ToString();
            }
            else
            {
                while (at < text.Length && IsWordChar(text[at]))
                {
                    at++;
                }

                name = text[begin..at];
            }

            if (at + 1 < text.Length && text[at] == '.' && (text[at + 1] == '"' || IsWordChar(text[at + 1])))
            {
                at++;
                continue;
            }

            return name;
        }
    }

    /// <summary>
    /// The index's predicate: what follows a <c>WHERE</c> outside the column list and any literal, without a closing <c>;</c> -
    /// <see langword="null" /> for none.
    /// </summary>
    /// <param name="definition">The index's DDL.</param>
    public static string? Predicate(string definition)
    {
        if (string.IsNullOrEmpty(definition) || definition.Length > PlanConditionText.MaxCharacters)
        {
            return null;
        }

        int usingClause = definition.IndexOf("using ", StringComparison.OrdinalIgnoreCase);
        int open = IndexOfOutside(definition, '(', usingClause < 0 ? 0 : usingClause);
        int close = open < 0 ? -1 : MatchClose(definition, open);

        if (close < 0)
        {
            return null;
        }

        int depth = 0;

        for (int i = close + 1; i < definition.Length; i++)
        {
            char c = definition[i];

            if (c == '\'')
            {
                i = SkipLiteral(definition, i, escapes: i > 0 && definition[i - 1] is 'E' or 'e') - 1;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (depth == 0 && c is 'w' or 'W'
                && i + 5 <= definition.Length
                && string.Compare(definition, i, "where", 0, 5, StringComparison.OrdinalIgnoreCase) == 0
                && !IsWordChar(definition[i - 1])
                && (i + 5 == definition.Length || !IsWordChar(definition[i + 5])))
            {
                string predicate = definition[(i + 5)..].Trim().TrimEnd(';').Trim();
                return predicate.Length == 0 ? null : predicate;
            }
        }

        return null;
    }

    private static string KeyExpression(string part)
    {
        if (part.Length == 0)
        {
            return string.Empty;
        }

        if (part[0] == '(')
        {
            int close = MatchClose(part, 0);
            return close < 0 ? part : part[..(close + 1)];
        }

        int i = 0;

        while (i < part.Length)
        {
            if (part[i] == '"')
            {
                i++;

                while (i < part.Length && part[i] != '"')
                {
                    i++;
                }

                i++;
            }
            else if (char.IsLetterOrDigit(part[i]) || part[i] is '_' or '$')
            {
                i++;
            }
            else if (part[i] == '.' && i + 1 < part.Length)
            {
                i++;
            }
            else
            {
                break;
            }
        }

        i = Math.Min(i, part.Length);

        if (i < part.Length && part[i] == '(')
        {
            int close = MatchClose(part, i);
            return close < 0 ? part : part[..(close + 1)];
        }

        return part[..i];
    }

    /// <summary>
    /// The key a filter's expression must equal for the index to serve it: the first, or - where the statement tests <c>tenant_id</c> - the second
    /// when the first is <c>tenant_id</c>. <see langword="null" /> when the index has no keys.
    /// </summary>
    /// <param name="index">The declared index.</param>
    /// <param name="skipTenantId">Whether to step over a leading <c>tenant_id</c>: the statement tests it.</param>
    public static string? LeadingKey(MartenDeclaredIndex index, bool skipTenantId)
    {
        ArgumentNullException.ThrowIfNull(index);
        return LeadingKey(index.Definition, skipTenantId);
    }

    /// <summary>The key a filter's expression must equal for the index whose DDL is <paramref name="definition" /> to serve it: <see cref="LeadingKey(MartenDeclaredIndex, bool)" />'s rule.</summary>
    /// <param name="definition">The index's DDL.</param>
    /// <param name="skipTenantId">Whether to step over a leading <c>tenant_id</c>: the statement tests it.</param>
    public static string? LeadingKey(string definition, bool skipTenantId)
    {
        IReadOnlyList<string> keys = Keys(definition);

        if (keys.Count == 0)
        {
            return null;
        }

        return skipTenantId && keys.Count > 1 && Normalize(keys[0]) == "tenant_id" ? keys[1] : keys[0];
    }

    /// <summary>
    /// Whether the index's column list contains <c>data</c> and every <c>'segment'</c> of <paramref name="path" /> in order - a mention, not
    /// a service: it only words the note that says an index nearly fits.
    /// </summary>
    /// <param name="definition">The index's DDL.</param>
    /// <param name="path">The JSON keys, outermost first.</param>
    public static bool MentionsPath(string definition, IReadOnlyList<string> path)
    {
        string? body = IndexBody(definition);

        if (body is null || !body.Contains("data", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int searchFrom = 0;

        foreach (string segment in path)
        {
            // JSON keys are case sensitive, so the quoted literal is compared exactly.
            int index = body.IndexOf("'" + segment + "'", searchFrom, StringComparison.Ordinal);

            if (index < 0)
            {
                return false;
            }

            searchFrom = index + segment.Length;
        }

        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Conditions
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The parts of a condition joined by <c>AND</c>, each normalised; <c>mt_deleted = false</c> and <c>NOT mt_deleted</c> read alike, and
    /// <c>x = true</c> reads <c>x</c>.
    /// </summary>
    /// <param name="condition">A plan's condition or an index's predicate.</param>
    public static IReadOnlyList<string> Conjuncts(string? condition)
    {
        if (string.IsNullOrWhiteSpace(condition) || condition.Length > PlanConditionText.MaxCharacters)
        {
            return [];
        }

        List<string> conjuncts = [];
        Split(condition, conjuncts, 0);
        return conjuncts;
    }

    private static void Split(string condition, List<string> conjuncts, int nesting)
    {
        string text = condition.Trim();

        while (text.Length > 1 && text[0] == '(' && MatchClose(text, 0) == text.Length - 1)
        {
            text = text[1..^1].Trim();
        }

        List<string> parts = [];
        int start = 0;
        int depth = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (c == '\'')
            {
                i = SkipLiteral(text, i, escapes: i > 0 && text[i - 1] is 'E' or 'e' && (i < 2 || !IsWordChar(text[i - 2]))) - 1;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (depth == 0 && (c is 'a' or 'A') && IsAndAt(text, i))
            {
                parts.Add(text[start..i]);
                start = i + 3;
                i += 2;
            }
        }

        parts.Add(text[start..]);

        foreach (string part in parts)
        {
            // A part that is itself a parenthesised conjunction (the filter joined to the index condition) is split in turn.
            string inner = part.Trim();

            if (nesting < MaxParentheses && inner.Length > 1 && inner[0] == '(' && MatchClose(inner, 0) == inner.Length - 1
                && HasTopLevelAnd(inner[1..^1]))
            {
                Split(inner, conjuncts, nesting + 1);
                continue;
            }

            string normal = Normalize(part);

            if (normal.Length == 0)
            {
                continue;
            }

            if (normal.EndsWith("=false", StringComparison.Ordinal) && !(normal.Length > 6 && normal[^7] is '<' or '>' or '!' or '='))
            {
                normal = "not" + normal[..^6];
            }
            else if (normal.EndsWith("=true", StringComparison.Ordinal) && !(normal.Length > 5 && normal[^6] is '<' or '>' or '!' or '='))
            {
                normal = normal[..^5];
            }

            conjuncts.Add(normal);
        }
    }

    private static bool HasTopLevelAnd(string text)
    {
        int depth = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (c == '\'')
            {
                i = SkipLiteral(text, i, escapes: i > 0 && text[i - 1] is 'E' or 'e' && (i < 2 || !IsWordChar(text[i - 2]))) - 1;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (depth == 0 && (c is 'a' or 'A') && IsAndAt(text, i))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAndAt(string text, int i) =>
        i + 3 <= text.Length
        && string.Compare(text, i, "and", 0, 3, StringComparison.OrdinalIgnoreCase) == 0
        && (i == 0 || !IsWordChar(text[i - 1]))
        && (i + 3 == text.Length || !IsWordChar(text[i + 3]));

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    /// <summary>
    /// Whether every part of <paramref name="predicate" /> is among the parts of the node's filter, index condition and recheck condition:
    /// the scan's conditions include a partial index's predicate, so the planner may use that index.
    /// </summary>
    /// <param name="node">The scan.</param>
    /// <param name="predicate">The index's predicate.</param>
    public static bool Implies(PlanNode node, string predicate)
    {
        ArgumentNullException.ThrowIfNull(node);

        return Implies(ConditionsOf(node), predicate);
    }

    /// <summary>
    /// Whether one of the <see cref="Conjuncts" /> of a scan's or a statement's conditions compares <c>tenant_id</c> (<c>tenant_id = $1</c>,
    /// <c>(tenant_id)::text = ANY (…)</c>): the test a tenant-led index needs to be used before Postgres 18's skip scan. Read from the conjuncts,
    /// which are capped at <see cref="PlanConditionText.MaxCharacters" /> characters and read without a regular expression, so a pasted plan's
    /// filter of any length costs nothing here (past the cap there are none, and the answer is no). A conjunct that is itself an <c>OR</c> is read
    /// as its first comparison: Marten writes no such test.
    /// </summary>
    /// <param name="conditions">The conditions, or <see langword="null" />.</param>
    public static bool TestsTenantId(string? conditions)
    {
        const string column = "tenant_id";

        foreach (string conjunct in Conjuncts(conditions))
        {
            if (!conjunct.StartsWith(column, StringComparison.Ordinal))
            {
                continue;
            }

            int at = column.Length;

            if (conjunct.AsSpan(at).StartsWith("::", StringComparison.Ordinal))
            {
                at += 2;

                while (at < conjunct.Length && char.IsAsciiLetterOrDigit(conjunct[at]))
                {
                    at++;
                }
            }

            if (at < conjunct.Length && conjunct[at] == '=')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The node's filter, index condition and recheck condition, the non-empty ones joined by <c>and</c>; <see langword="null" /> for none.</summary>
    /// <param name="node">The scan.</param>
    public static string? ConditionsOf(PlanNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        string joined = string.Join(" and ", new[] { node.Filter, node.IndexCondition, node.RecheckCondition }.Where(static x => !string.IsNullOrWhiteSpace(x)));
        return joined.Length == 0 ? null : joined;
    }

    /// <summary>
    /// Whether every part of <paramref name="predicate" /> is among the parts of <paramref name="conditions" />; <see langword="false" /> for no
    /// conditions or an empty predicate.
    /// </summary>
    /// <param name="conditions">The scan's conditions, joined by <c>AND</c>, or <see langword="null" />.</param>
    /// <param name="predicate">The index's predicate.</param>
    public static bool Implies(string? conditions, string predicate)
    {
        if (string.IsNullOrWhiteSpace(conditions))
        {
            return false;
        }

        IReadOnlyList<string> needed = Conjuncts(predicate);

        if (needed.Count == 0)
        {
            return false;
        }

        HashSet<string> have = new(Conjuncts(conditions), StringComparer.Ordinal);
        return needed.All(have.Contains);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The operand of a JSON use
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The expression a filter tests around a JSON member chain found at <c>[start, end)</c> of <paramref name="condition" />: the chain
    /// with the parentheses, function and casts the filter wraps it in, closed on the right. <c>Wrapper</c> is the one function the
    /// operand holds, when it holds exactly one. <c>Text</c> is the span as written.
    /// </summary>
    /// <param name="condition">The condition, as the plan printed it.</param>
    /// <param name="start">Where the chain starts.</param>
    /// <param name="end">Where the chain ends.</param>
    public static (string Operand, string? Wrapper, string Text) OperandAround(string condition, int start, int end)
    {
        if (end - start <= 0 || end > condition.Length || start < 0)
        {
            return (string.Empty, null, string.Empty);
        }

        // Left: each "(" with the function name written right before it.
        List<(int Open, int NameStart)> taken = [];
        int position = start;

        while (taken.Count < MaxParentheses)
        {
            int p = position;

            while (p > 0 && char.IsWhiteSpace(condition[p - 1]))
            {
                p--;
            }

            if (p == 0 || condition[p - 1] != '(')
            {
                break;
            }

            int open = p - 1;
            int nameStart = open;
            int w = open;

            while (w > 0 && IsWordChar(condition[w - 1]))
            {
                w--;
            }

            if (w < open && (char.IsLetter(condition[w]) || condition[w] == '_') && !Keywords.Contains(condition[w..open]))
            {
                nameStart = w;
                int q = w;

                if (q > 1 && condition[q - 1] == '.')
                {
                    int s = q - 1;

                    while (s > 0 && IsWordChar(condition[s - 1]))
                    {
                        s--;
                    }

                    if (s < q - 1)
                    {
                        nameStart = s;
                    }
                }
            }

            taken.Add((open, nameStart));
            position = nameStart;
        }

        // The parentheses the chain itself closes (a chain of steps spans the ")" between them).
        int closed = 0;
        int nested = 0;

        for (int i = start; i < end; i++)
        {
            if (condition[i] == '\'')
            {
                i = SkipLiteral(condition, i, escapes: false) - 1;
            }
            else if (condition[i] == '(')
            {
                nested++;
            }
            else if (condition[i] == ')' && nested > 0)
            {
                nested--;
            }
            else if (condition[i] == ')' && closed < taken.Count)
            {
                closed++;
            }
        }

        int stop = end;
        int cursor = end;

        while (cursor < condition.Length)
        {
            while (cursor < condition.Length && char.IsWhiteSpace(condition[cursor]))
            {
                cursor++;
            }

            if (cursor >= condition.Length)
            {
                break;
            }

            if (condition[cursor] == ')' && closed < taken.Count)
            {
                closed++;
                cursor++;
                stop = cursor;
            }
            else if (condition[cursor] == ':' && cursor + 1 < condition.Length && condition[cursor + 1] == ':')
            {
                cursor = SkipType(condition, cursor + 2);
                stop = cursor;
            }
            else if (condition[cursor] == '[')
            {
                int close = condition.IndexOf(']', cursor);

                if (close < 0)
                {
                    break;
                }

                cursor = close + 1;
                stop = cursor;
            }
            else
            {
                break;
            }
        }

        int from = closed > 0 ? taken[closed - 1].NameStart : start;
        int to = closed > 0 ? stop : end;

        if (to - from > PlanConditionText.MaxCharacters)
        {
            return (string.Empty, null, string.Empty);
        }

        string operand = condition[from..to];
        return (Normalize(operand), WrapperOf(operand), operand);
    }

    /// <summary>The end of the type name read from <paramref name="at" /> (words, a modifier, brackets).</summary>
    private static int SkipType(string text, int at)
    {
        int i = at;

        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        int first = i;

        while (i < text.Length && (IsWordChar(text[i]) || text[i] == '.'))
        {
            i++;
        }

        if (i == first)
        {
            return at;
        }

        int end = i;

        while (true)
        {
            int j = end;

            while (j < text.Length && text[j] == ' ')
            {
                j++;
            }

            int k = j;

            while (k < text.Length && char.IsLetter(text[k]))
            {
                k++;
            }

            if (k > j && TypeWords.Contains(text[j..k].ToLowerInvariant()))
            {
                end = k;
            }
            else
            {
                break;
            }
        }

        if (end < text.Length && text[end] == '(')
        {
            int close = text.IndexOf(')', end);
            end = close < 0 ? end : close + 1;
        }

        while (end + 1 < text.Length && text[end] == '[' && text[end + 1] == ']')
        {
            end += 2;
        }

        return end;
    }

    private static string? WrapperOf(string operand)
    {
        string bare = QuotedText().Replace(operand, "''");
        string? found = null;

        foreach (Match match in FunctionCall().Matches(bare))
        {
            string name = match.Groups["name"].Value;

            if (Keywords.Contains(name))
            {
                continue;
            }

            if (found is not null)
            {
                return null;
            }

            found = name.ToLowerInvariant();
        }

        return found;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Scanning helpers
    // ---------------------------------------------------------------------------------------------------------------

    private static int IndexOfOutside(string text, char target, int from)
    {
        for (int i = Math.Max(from, 0); i < text.Length; i++)
        {
            if (text[i] == '\'')
            {
                i = SkipLiteral(text, i, escapes: false) - 1;
            }
            else if (text[i] == target)
            {
                return i;
            }
        }

        return -1;
    }

    private static int MatchClose(string text, int open)
    {
        int depth = 0;

        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '\'')
            {
                i = SkipLiteral(text, i, escapes: i > 0 && text[i - 1] is 'E' or 'e' && (i < 2 || !IsWordChar(text[i - 2]))) - 1;
            }
            else if (text[i] == '(')
            {
                depth++;
            }
            else if (text[i] == ')' && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    [GeneratedRegex(@"\bUSING\s+(?<method>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UsingClause();

    [GeneratedRegex("'(?:[^']|'')*'", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex QuotedText();

    /// <summary>A call, <c>name(</c> or <c>schema.name(</c>, not a type's modifier after <c>::</c>.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9_$:])(?:[A-Za-z_][A-Za-z0-9_]*\.)?(?<name>[A-Za-z_][A-Za-z0-9_]*)\(", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FunctionCall();
}

/// <summary>One key of an index's column list.</summary>
/// <param name="Expression">The key's expression as written: a column, a function call or a parenthesised expression.</param>
/// <param name="OperatorClass">Its operator class, lower-cased and without a schema or a parameter list, or <see langword="null" />.</param>
/// <param name="Collation">Its collation, unquoted and with its case kept, or <see langword="null" />.</param>
internal sealed record IndexKeyPart(string Expression, string? OperatorClass, string? Collation)
{
    /// <summary>Whether the key was written <c>DESC</c>.</summary>
    public bool Descending { get; init; }

    /// <summary>The key's effective NULL placement: <c>NULLS FIRST</c> written, or <c>DESC</c> with no <c>NULLS</c> clause, as Postgres reads a key.</summary>
    public bool NullsFirst { get; init; }
}
