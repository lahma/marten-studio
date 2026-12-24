using System.Text;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>What a token of a statement is.</summary>
internal enum FirebirdTokenKind
{
    /// <summary>Spaces, tabs and ends of line.</summary>
    Whitespace,

    /// <summary>A comment, <c>--</c> to the end of its line or <c>/* */</c>.</summary>
    Comment,

    /// <summary>An unquoted word: a keyword or a name.</summary>
    Word,

    /// <summary>A name in double quotes.</summary>
    QuotedName,

    /// <summary>A string or hexadecimal literal, with its introducing letter where it has one.</summary>
    Literal,

    /// <summary>A number.</summary>
    Number,

    /// <summary>One character of an operator or of punctuation.</summary>
    Symbol,
}

/// <summary>One token.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Start">Where it starts in the statement, zero-based.</param>
/// <param name="Text">Its characters, exactly as written.</param>
/// <param name="Value">
/// What it names: a word upper-cased, a quoted name unescaped and without the blanks at its end (which the server ignores), and the text itself for every other kind.
/// </param>
internal readonly record struct FirebirdToken(FirebirdTokenKind Kind, int Start, string Text, string Value)
{
    /// <summary>Whether it is neither blank nor comment.</summary>
    public bool IsSignificant => Kind is not (FirebirdTokenKind.Whitespace or FirebirdTokenKind.Comment);

    /// <summary>Whether it names something: a word or a quoted name.</summary>
    public bool IsName => Kind is FirebirdTokenKind.Word or FirebirdTokenKind.QuotedName;

    /// <summary>Whether it is the unquoted word <paramref name="word" />, given in upper case.</summary>
    public bool IsWord(string word) => Kind == FirebirdTokenKind.Word && string.Equals(Value, word, StringComparison.Ordinal);

    /// <summary>Whether it is the symbol <paramref name="symbol" />.</summary>
    public bool IsSymbol(char symbol) => Kind == FirebirdTokenKind.Symbol && Text[0] == symbol;
}

/// <summary>The tokens of a statement.</summary>
/// <param name="Tokens">Every token, blanks and comments included, each starting where the one before it ends.</param>
/// <param name="Fault">Where the statement could not be read first, zero-based, or <c>-1</c>. The tokens end there, unless the read went on past it.</param>
internal sealed record FirebirdTokens(IReadOnlyList<FirebirdToken> Tokens, int Fault)
{
    /// <summary>Whether the whole statement was read.</summary>
    public bool IsComplete => Fault < 0;

    /// <summary>The tokens that are neither blank nor comment.</summary>
    public IReadOnlyList<FirebirdToken> Significant() => [.. Tokens.Where(static x => x.IsSignificant)];
}

/// <summary>
/// The module's own reader of Firebird's dialect 3, for <see cref="FirebirdStatementCheck" /> and the reach check's scan of sources. It reads the way the server does
/// where that decides what is code: a comment from <c>--</c> ends at a carriage return as well as at a line feed, <c>/* */</c> comments do not nest, and <c>q'…'</c> ends
/// at its closing character followed by a quote. Whatever it does not know it refuses to read, which refuses the statement.
/// </summary>
internal static class FirebirdTokenizer
{
    private const string Symbols = "+-*/=<>!~^|.,();:?[]";

    /// <summary>Reads <paramref name="text" />. Never throws; what cannot be read is <see cref="FirebirdTokens.Fault" />.</summary>
    /// <param name="text">A statement or a stored source.</param>
    /// <param name="pastFaults">
    /// Whether to go on at the next character where something cannot be read. The tokens after a fault are a guess, so this is only for a scan that refuses the
    /// text for the fault alone and looks for a stronger reason in the rest.
    /// </param>
    public static FirebirdTokens Read(string text, bool pastFaults = false)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<FirebirdToken> tokens = [];
        int at = 0;

        // A NUL anywhere: what follows it may never reach the server. Half of a surrogate pair is no character, and the server is sent another in its place.
        int fault = FirstNotSent(text);
        int end = fault >= 0 && !pastFaults ? fault : text.Length;

        while (at < end)
        {
            if (Next(text, at, end) is { } token)
            {
                tokens.Add(token);
                at += token.Text.Length;
                continue;
            }

            fault = fault < 0 ? at : Math.Min(fault, at);

            if (!pastFaults)
            {
                break;
            }

            at++;
        }

        return new FirebirdTokens(tokens, fault);
    }

    /// <summary>Where the first character is that the server would not get as it stands, a NUL or an unpaired surrogate, or <c>-1</c>.</summary>
    private static int FirstNotSent(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (text[i] == '\0' || char.IsSurrogate(text[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static FirebirdToken? Next(string text, int at, int end)
    {
        char c = text[at];
        char following = at + 1 < end ? text[at + 1] : '\0';

        if (IsBlank(c))
        {
            int stop = at + 1;

            while (stop < end && IsBlank(text[stop]))
            {
                stop++;
            }

            return Token(FirebirdTokenKind.Whitespace, text, at, stop);
        }

        if (c == '-' && following == '-')
        {
            int stop = at + 2;

            while (stop < end && text[stop] is not ('\r' or '\n'))
            {
                stop++;
            }

            return Token(FirebirdTokenKind.Comment, text, at, stop);
        }

        if (c == '/' && following == '*')
        {
            int close = text.IndexOf("*/", at + 2, end - at - 2, StringComparison.Ordinal);
            return close < 0 ? null : Token(FirebirdTokenKind.Comment, text, at, close + 2);
        }

        if (c == '\'')
        {
            return Quoted(text, at, end, at, '\'') is { } stop ? Token(FirebirdTokenKind.Literal, text, at, stop) : null;
        }

        if (c == '"')
        {
            return QuotedName(text, at, end);
        }

        if ((c is 'q' or 'Q') && following == '\'')
        {
            return Alternative(text, at, end);
        }

        if ((c is 'x' or 'X') && following == '\'')
        {
            return Quoted(text, at, end, at + 1, '\'') is { } stop ? Token(FirebirdTokenKind.Literal, text, at, stop) : null;
        }

        if (char.IsAsciiLetter(c) || c == '_')
        {
            int stop = at + 1;

            while (stop < end && IsWordCharacter(text[stop]))
            {
                stop++;
            }

            string word = text[at..stop];
            return new FirebirdToken(FirebirdTokenKind.Word, at, word, word.ToUpperInvariant());
        }

        if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(following)))
        {
            return Number(text, at, end);
        }

        return Symbols.Contains(c, StringComparison.Ordinal) ? Token(FirebirdTokenKind.Symbol, text, at, at + 1) : null;
    }

    private static bool IsBlank(char c) => c is ' ' or '\t' or '\r' or '\n';

    private static bool IsWordCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '$';

    private static FirebirdToken Token(FirebirdTokenKind kind, string text, int start, int stop)
    {
        string slice = text[start..stop];
        return new FirebirdToken(kind, start, slice, slice);
    }

    /// <summary>The end of a quoted run whose opening quote is at <paramref name="open" />, a doubled quote being one of it; <see langword="null" /> when it never closes.</summary>
    private static int? Quoted(string text, int start, int end, int open, char quote)
    {
        int at = open + 1;

        while (at < end)
        {
            if (text[at] != quote)
            {
                at++;
            }
            else if (at + 1 < end && text[at + 1] == quote)
            {
                at += 2;
            }
            else
            {
                return at + 1;
            }
        }

        return null;
    }

    private static FirebirdToken? QuotedName(string text, int at, int end)
    {
        if (Quoted(text, at, end, at, '"') is not { } stop || stop == at + 2)
        {
            return null;
        }

        string slice = text[at..stop];
        string name = new StringBuilder(slice, 1, slice.Length - 2, slice.Length).Replace("\"\"", "\"").ToString().TrimEnd(' ');

        return new FirebirdToken(FirebirdTokenKind.QuotedName, at, slice, name);
    }

    /// <summary><c>q'&lt;c&gt;…&lt;c&gt;'</c>: the four brackets close with their pair, every other character with itself.</summary>
    private static FirebirdToken? Alternative(string text, int at, int end)
    {
        if (at + 2 >= end)
        {
            return null;
        }

        char open = text[at + 2];

        // A quote, a blank or a character outside ASCII as the delimiter is not one this reader will guess the end of.
        if (open is '\'' || open <= ' ' || open > '~')
        {
            return null;
        }

        char close = open switch
        {
            '{' => '}',
            '(' => ')',
            '[' => ']',
            '<' => '>',
            _ => open,
        };

        int found = text.IndexOf(string.Concat(close, '\''), at + 3, end - at - 3, StringComparison.Ordinal);

        return found < 0 ? null : Token(FirebirdTokenKind.Literal, text, at, found + 2);
    }

    private static FirebirdToken? Number(string text, int at, int end)
    {
        int stop = at;

        if (text[at] == '0' && at + 1 < end && text[at + 1] is 'x' or 'X')
        {
            stop = at + 2;

            while (stop < end && char.IsAsciiHexDigit(text[stop]))
            {
                stop++;
            }
        }
        else
        {
            while (stop < end && (char.IsAsciiDigit(text[stop]) || text[stop] == '.'))
            {
                stop++;
            }

            if (stop + 1 < end && text[stop] is 'e' or 'E')
            {
                int exponent = text[stop + 1] is '+' or '-' ? stop + 2 : stop + 1;

                if (exponent < end && char.IsAsciiDigit(text[exponent]))
                {
                    stop = exponent + 1;

                    while (stop < end && char.IsAsciiDigit(text[stop]))
                    {
                        stop++;
                    }
                }
            }
        }

        // A number that runs into a word: where one ends and the other begins is the server's to say, so the statement is not read.
        return stop < end && IsWordCharacter(text[stop]) ? null : Token(FirebirdTokenKind.Number, text, at, stop);
    }
}
