using System.Globalization;
using System.Text;

namespace DataStudio.Kafka.Core.Predicates;

/// <summary>
/// The search grammar of decision 7.1, parsed by hand: a lexer and a recursive-descent parser, no package and no expression escape hatch.
/// Keywords are case-insensitive; precedence is <c>not</c> over <c>and</c> over <c>or</c>; a chain of <c>and</c> or <c>or</c> is one node.
/// The fields are <c>key</c>, <c>header</c>, <c>ce</c>, <c>any</c>, <c>value</c> and JSON paths; the last two need the payload grant, which
/// the compiler asks for, never the parser.
/// </summary>
internal static class PredicateParser
{
    /// <summary>The longest text accepted.</summary>
    public const int MaxTextLength = 2_000;

    /// <summary>The most clauses a text may hold.</summary>
    public const int MaxClauses = 32;

    /// <summary>The most values an <c>in</c> list may hold.</summary>
    public const int MaxListValues = 100;

    /// <summary>The deepest nesting of parentheses and <c>not</c>.</summary>
    public const int MaxNesting = 16;

    /// <summary>The longest literal.</summary>
    public const int MaxLiteralLength = 1_000;

    /// <summary>What a search link carries in place of a redacted literal.</summary>
    public const string RedactedToken = "<redacted>";

    /// <summary>The words the grammar reserves.</summary>
    public static readonly IReadOnlySet<string> Keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or", "not", "in", "is", "null", "true", "false", "key", "header", "ce", "any", "value",
    };

    /// <summary>Parses a search text. An empty text is valid and has no tree: it matches every record in the window.</summary>
    /// <param name="text">What the visitor typed.</param>
    public static PredicateParseResult Parse(string? text)
    {
        text ??= string.Empty;

        if (text.Length > MaxTextLength)
        {
            return Failure(0, text.Length, PredicateErrorKind.TextTooLong, KafkaEngineText.PredicateTextTooLong(text.Length));
        }

        List<Token> tokens = [];

        try
        {
            Lexer.Lex(text, tokens);
            return new Parser(tokens).Run();
        }
        catch (ParseFailure failure) when (tokens.Count == 0 || tokens[^1].Kind == TokenKind.End)
        {
            return new PredicateParseResult(null, [failure.Error]);
        }
        catch (ParseFailure lexFailure)
        {
            // The lexer stopped at a character it cannot read, before the parser had anything to say. What it had read still parses, and a problem
            // earlier in the text than the character is reported first (#80): `key == 5 &&` says what is wrong at `==` before the `&`.
            return new PredicateParseResult(null, ByPosition(EarlierProblem(tokens, lexFailure.Error), lexFailure.Error));
        }
    }

    /// <summary>
    /// What the parser finds wrong in the tokens the lexer read before it stopped at <paramref name="lexical" />, when that is earlier in the text. The tokens end
    /// at the stop, so the parser's complaint that the text ends there, or that a parenthesis is still open, is the stop's doing and not reported.
    /// </summary>
    private static PredicateError? EarlierProblem(List<Token> read, PredicateError lexical)
    {
        List<Token> upToStop = [.. read, new Token(TokenKind.End, string.Empty, lexical.Start, 0)];

        try
        {
            _ = new Parser(upToStop).Run();
            return null;
        }
        catch (ParseFailure failure) when (failure.Error.Start < lexical.Start && failure.Error.Kind != PredicateErrorKind.UnclosedParenthesis)
        {
            return failure.Error;
        }
        catch (ParseFailure)
        {
            return null;
        }
    }

    /// <summary>The errors by where they are in the text, earliest first, and in the order given for the same position.</summary>
    private static List<PredicateError> ByPosition(PredicateError? earlier, PredicateError lexical) =>
        [.. new[] { earlier, lexical }.OfType<PredicateError>().OrderBy(static x => x.Start)];

    private static PredicateParseResult Failure(int start, int length, PredicateErrorKind kind, string message) =>
        new(null, [new PredicateError(start, length, message, kind)]);

    private enum TokenKind
    {
        Word,
        String,
        Number,
        Operator,
        LeftParen,
        RightParen,
        LeftBracket,
        RightBracket,
        Comma,
        JsonPath,
        Placeholder,
        End,
    }

    private sealed record Token(TokenKind Kind, string Text, int Start, int Length, string? Value = null)
    {
        public bool IsWord(string keyword) => Kind == TokenKind.Word && string.Equals(Text, keyword, StringComparison.OrdinalIgnoreCase);

        public bool IsKeyword => Kind == TokenKind.Word && Keywords.Contains(Text);

        /// <summary>How the token reads in "Unexpected …": never the text of a string, a number or a name.</summary>
        public string Describe() =>
            Kind switch
            {
                TokenKind.Word when IsKeyword => KafkaEngineText.PredicateFoundToken(Text.ToLowerInvariant()),
                TokenKind.Word => KafkaEngineText.PredicateFoundName,
                TokenKind.String => KafkaEngineText.PredicateFoundString,
                TokenKind.Number => KafkaEngineText.PredicateFoundNumber,
                TokenKind.Operator => KafkaEngineText.PredicateFoundToken(Text),
                TokenKind.LeftParen => KafkaEngineText.PredicateFoundToken("("),
                TokenKind.RightParen => KafkaEngineText.PredicateFoundToken(")"),
                TokenKind.LeftBracket => KafkaEngineText.PredicateFoundToken("["),
                TokenKind.RightBracket => KafkaEngineText.PredicateFoundToken("]"),
                TokenKind.Comma => KafkaEngineText.PredicateFoundToken(","),
                TokenKind.JsonPath => KafkaEngineText.PredicateFoundJsonPath,
                TokenKind.Placeholder => KafkaEngineText.PredicateFoundRedactedValue,
                _ => KafkaEngineText.PredicateFoundEnd,
            };
    }

    private sealed class ParseFailure(PredicateError error) : Exception("The search text is not valid.")
    {
        public PredicateError Error { get; } = error;
    }

    private static ParseFailure Fail(int start, int length, PredicateErrorKind kind, string message) => new(new PredicateError(start, length, message, kind));

    private static class Lexer
    {
        /// <summary>Fills <paramref name="tokens" /> with what <paramref name="text" /> says, ending with the end token; throws at the first character it cannot read, with the tokens before it left in the list.</summary>
        public static void Lex(string text, List<Token> tokens)
        {
            int i = 0;

            while (i < text.Length)
            {
                char c = text[i];

                if (c is ' ' or '\t' or '\r' or '\n')
                {
                    i++;
                    continue;
                }

                if (c == '<' && string.CompareOrdinal(text, i, RedactedToken, 0, RedactedToken.Length) == 0)
                {
                    tokens.Add(new Token(TokenKind.Placeholder, RedactedToken, i, RedactedToken.Length));
                    i += RedactedToken.Length;
                    continue;
                }

                switch (c)
                {
                    case '(':
                        tokens.Add(new Token(TokenKind.LeftParen, "(", i, 1));
                        i++;
                        continue;
                    case ')':
                        tokens.Add(new Token(TokenKind.RightParen, ")", i, 1));
                        i++;
                        continue;
                    case '[':
                        tokens.Add(new Token(TokenKind.LeftBracket, "[", i, 1));
                        i++;
                        continue;
                    case ']':
                        tokens.Add(new Token(TokenKind.RightBracket, "]", i, 1));
                        i++;
                        continue;
                    case ',':
                        tokens.Add(new Token(TokenKind.Comma, ",", i, 1));
                        i++;
                        continue;
                    case '=':
                        tokens.Add(new Token(TokenKind.Operator, "=", i, 1));
                        i++;
                        continue;
                    case '~':
                        tokens.Add(new Token(TokenKind.Operator, "~", i, 1));
                        i++;
                        continue;
                    case '^' when i + 1 < text.Length && text[i + 1] == '=':
                        tokens.Add(new Token(TokenKind.Operator, "^=", i, 2));
                        i += 2;
                        continue;
                    case '<' or '>':
                        if (i + 1 < text.Length && text[i + 1] == '=')
                        {
                            tokens.Add(new Token(TokenKind.Operator, c + "=", i, 2));
                            i += 2;
                        }
                        else
                        {
                            tokens.Add(new Token(TokenKind.Operator, c.ToString(), i, 1));
                            i++;
                        }

                        continue;
                    case '\'' or '"':
                        tokens.Add(LexString(text, ref i));
                        continue;
                    case '$':
                        tokens.Add(LexJsonPath(text, ref i));
                        continue;
                }

                if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
                {
                    tokens.Add(LexNumber(text, ref i));
                    continue;
                }

                if (char.IsAsciiLetter(c) || c == '_')
                {
                    int start = i;

                    while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '_' or '-' or '.'))
                    {
                        i++;
                    }

                    tokens.Add(new Token(TokenKind.Word, text[start..i], start, i - start));
                    continue;
                }

                throw Fail(i, 1, PredicateErrorKind.UnexpectedCharacter, KafkaEngineText.PredicateUnexpectedCharacter);
            }

            tokens.Add(new Token(TokenKind.End, string.Empty, text.Length, 0));
        }

        private static Token LexString(string text, ref int i)
        {
            int start = i;
            char quote = text[i++];
            StringBuilder value = new();

            while (true)
            {
                if (i >= text.Length)
                {
                    throw Fail(start, text.Length - start, PredicateErrorKind.UnclosedString, KafkaEngineText.PredicateStringNotClosed);
                }

                char c = text[i];

                if (c == quote)
                {
                    if (i + 1 < text.Length && text[i + 1] == quote)
                    {
                        value.Append(quote);
                        i += 2;
                        continue;
                    }

                    i++;
                    break;
                }

                value.Append(c);
                i++;
            }

            if (value.Length > MaxLiteralLength)
            {
                throw Fail(start, i - start, PredicateErrorKind.ValueTooLong, KafkaEngineText.PredicateValueTooLong(value.Length));
            }

            return new Token(TokenKind.String, string.Empty, start, i - start, value.ToString());
        }

        private static Token LexNumber(string text, ref int i)
        {
            int start = i;

            if (text[i] == '-')
            {
                i++;
            }

            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
            }

            if (i + 1 < text.Length && text[i] == '.' && char.IsAsciiDigit(text[i + 1]))
            {
                i++;

                while (i < text.Length && char.IsAsciiDigit(text[i]))
                {
                    i++;
                }
            }

            if (i < text.Length && text[i] is 'e' or 'E')
            {
                int exponent = i + 1;

                if (exponent < text.Length && text[exponent] is '+' or '-')
                {
                    exponent++;
                }

                if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
                {
                    i = exponent;

                    while (i < text.Length && char.IsAsciiDigit(text[i]))
                    {
                        i++;
                    }
                }
            }

            return new Token(TokenKind.Number, text[start..i], start, i - start);
        }

        private static Token LexJsonPath(string text, ref int i)
        {
            int start = i;
            i++;

            while (i < text.Length)
            {
                char c = text[i];

                if (char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '*' or ']')
                {
                    i++;
                    continue;
                }

                if (c != '[')
                {
                    break;
                }

                i++;

                if (i < text.Length && text[i] is '\'' or '"')
                {
                    // A bracketed member name: any characters, a doubled quote for the quote itself. Without a closing quote the token
                    // runs to the end, and the path parser says the '[' has no ']'.
                    char quote = text[i++];

                    while (i < text.Length)
                    {
                        if (text[i] == quote)
                        {
                            if (i + 1 < text.Length && text[i + 1] == quote)
                            {
                                i += 2;
                                continue;
                            }

                            i++;
                            break;
                        }

                        i++;
                    }

                    // The name's closing quote not followed by `]` ends the token there: what comes after it is the search's own text (a
                    // literal, say), and a path error must never show it.
                    if (i >= text.Length || text[i] != ']')
                    {
                        return new Token(TokenKind.JsonPath, text[start..i], start, i - start);
                    }
                }
                else
                {
                    // An index or [*]; letters, signs and dots are taken too, so that `[x]` and `[-1]` get the index message.
                    while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '*' or '-' or '+' or '.'))
                    {
                        i++;
                    }
                }
            }

            return new Token(TokenKind.JsonPath, text[start..i], start, i - start);
        }
    }

    private sealed class Parser(List<Token> tokens)
    {
        private int position;
        private int depth;
        private int clauses;

        private Token Current => tokens[position];

        public PredicateParseResult Run()
        {
            if (Current.Kind == TokenKind.End)
            {
                return new PredicateParseResult(null, []);
            }

            PredicateNode tree = ParseOr();

            if (Current.Kind != TokenKind.End)
            {
                throw Unexpected(KafkaEngineText.PredicateExpectedAndOrEnd);
            }

            if (clauses > MaxClauses)
            {
                throw Fail(0, tokens[^1].Start, PredicateErrorKind.TooManyConditions, KafkaEngineText.PredicateTooManyConditions(clauses));
            }

            return new PredicateParseResult(tree, []);
        }

        // One shape (#75): "expected {expected}, found {token}." The page puts "Position {n}: " in front, so the position is said once.
        private ParseFailure Unexpected(string expected, string? after = null) =>
            Fail(
                Current.Start,
                Math.Max(1, Current.Length),
                string.Equals(expected, KafkaEngineText.PredicateExpectedValue, StringComparison.Ordinal) ? PredicateErrorKind.Expected : PredicateErrorKind.UnexpectedToken,
                after is null
                    ? KafkaEngineText.PredicateExpectedFound(expected, Current.Describe())
                    : KafkaEngineText.PredicateExpectedAfterFound(expected, after, Current.Describe()));

        private PredicateNode ParseOr()
        {
            List<PredicateNode> children = [];
            AddFlat<OrNode>(children, ParseAnd());

            while (Current.IsWord("or"))
            {
                position++;
                AddFlat<OrNode>(children, ParseAnd());
            }

            return children.Count == 1 ? children[0] : new OrNode(children, children[0].Start, End(children[^1]) - children[0].Start);
        }

        private PredicateNode ParseAnd()
        {
            List<PredicateNode> children = [];
            AddFlat<AndNode>(children, ParseNot());

            while (Current.IsWord("and"))
            {
                position++;
                AddFlat<AndNode>(children, ParseNot());
            }

            return children.Count == 1 ? children[0] : new AndNode(children, children[0].Start, End(children[^1]) - children[0].Start);
        }

        /// <summary>Adds a child; a parenthesised chain of the same operator is spliced in, so the tree is as flat as the text without the parentheses.</summary>
        private static void AddFlat<T>(List<PredicateNode> children, PredicateNode child)
            where T : PredicateNode
        {
            if (child is T)
            {
                children.AddRange(child switch
                {
                    OrNode or => or.Children,
                    AndNode and => and.Children,
                    _ => [],
                });
            }
            else
            {
                children.Add(child);
            }
        }

        private PredicateNode ParseNot()
        {
            if (Current.IsWord("not"))
            {
                Token not = Current;
                Enter(not);
                position++;
                PredicateNode operand = ParseNot();
                depth--;
                return new NotNode(operand, not.Start, End(operand) - not.Start);
            }

            return ParsePrimary();
        }

        private PredicateNode ParsePrimary()
        {
            if (Current.Kind == TokenKind.LeftParen)
            {
                Token open = Current;
                Enter(open);
                position++;
                PredicateNode inner = ParseOr();

                if (Current.Kind != TokenKind.RightParen)
                {
                    throw Fail(open.Start, 1, PredicateErrorKind.UnclosedParenthesis, KafkaEngineText.PredicateParenthesisNotClosed);
                }

                position++;
                depth--;
                return inner;
            }

            return ParseClause();
        }

        private void Enter(Token at)
        {
            depth++;

            if (depth > MaxNesting)
            {
                throw Fail(at.Start, Math.Max(1, at.Length), PredicateErrorKind.NestedTooDeep, KafkaEngineText.PredicateNestedTooDeep);
            }
        }

        private ClauseNode ParseClause()
        {
            FieldNode field = ParseField();
            clauses++;
            Token next = Current;

            if (next.Kind == TokenKind.Operator)
            {
                position++;
                LiteralNode literal = ParseLiteral(KafkaEngineText.PredicateFoundToken(next.Text));
                PredicateOperator op = next.Text switch
                {
                    "=" => PredicateOperator.Equals,
                    "^=" => PredicateOperator.Prefix,
                    "~" => PredicateOperator.Contains,
                    "<" => PredicateOperator.Less,
                    "<=" => PredicateOperator.LessOrEqual,
                    ">" => PredicateOperator.Greater,
                    _ => PredicateOperator.GreaterOrEqual,
                };

                return new ClauseNode(field, op, [literal], field.Start, End(literal) - field.Start);
            }

            if (next.IsWord("in"))
            {
                position++;

                if (Current.Kind != TokenKind.LeftParen)
                {
                    throw Unexpected(KafkaEngineText.PredicateExpectedOpenParenthesis);
                }

                position++;
                List<LiteralNode> literals = [ParseLiteral(KafkaEngineText.PredicateAfterOpenParenthesis)];

                while (Current.Kind == TokenKind.Comma)
                {
                    position++;
                    literals.Add(ParseLiteral(KafkaEngineText.PredicateAfterComma));
                }

                if (Current.Kind != TokenKind.RightParen)
                {
                    throw Unexpected(KafkaEngineText.PredicateExpectedCommaOrCloseParenthesis);
                }

                Token close = Current;
                position++;

                if (literals.Count > MaxListValues)
                {
                    throw Fail(
                        literals[0].Start,
                        close.Start - literals[0].Start,
                        PredicateErrorKind.TooManyValues,
                        KafkaEngineText.PredicateTooManyValues(literals.Count));
                }

                return new ClauseNode(field, PredicateOperator.In, literals, field.Start, close.Start + 1 - field.Start);
            }

            if (next.IsWord("is"))
            {
                position++;
                bool not = false;

                if (Current.IsWord("not"))
                {
                    not = true;
                    position++;
                }

                if (!Current.IsWord("null"))
                {
                    throw Unexpected(KafkaEngineText.PredicateExpectedNull);
                }

                Token last = Current;
                position++;
                return new ClauseNode(
                    field,
                    not ? PredicateOperator.IsNotNull : PredicateOperator.IsNull,
                    [],
                    field.Start,
                    last.Start + last.Length - field.Start);
            }

            throw Unexpected(KafkaEngineText.PredicateExpectedOperator);
        }

        private FieldNode ParseField()
        {
            Token token = Current;

            if (token.Kind == TokenKind.JsonPath)
            {
                if (!JsonPathExpression.TryParse(token.Text, token.Start, out JsonPathExpression? path, out PredicateError? problem))
                {
                    throw new ParseFailure(problem!);
                }

                position++;
                return new JsonPathField(path!, token.Start, token.Length);
            }

            if (token.Kind != TokenKind.Word)
            {
                throw Unexpected(KafkaEngineText.PredicateExpectedField);
            }

            string word = token.Text;

            if (word.Equals("key", StringComparison.OrdinalIgnoreCase))
            {
                position++;
                return new KeyField(token.Start, token.Length);
            }

            if (word.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                position++;
                return new AnyField(token.Start, token.Length);
            }

            if (word.Equals("value", StringComparison.OrdinalIgnoreCase))
            {
                position++;
                return new ValueField(token.Start, token.Length);
            }

            if (word.StartsWith("header.", StringComparison.OrdinalIgnoreCase) && word.Length > "header.".Length)
            {
                position++;
                return new HeaderField(word["header.".Length..], token.Start, token.Length);
            }

            if (word.Equals("header", StringComparison.OrdinalIgnoreCase) && tokens[position + 1].Kind == TokenKind.LeftBracket)
            {
                position += 2;

                if (Current.Kind != TokenKind.String)
                {
                    throw Unexpected(KafkaEngineText.PredicateExpectedString);
                }

                string name = Current.Value!;
                position++;

                if (Current.Kind != TokenKind.RightBracket)
                {
                    throw Unexpected(KafkaEngineText.PredicateExpectedCloseBracket);
                }

                Token close = Current;
                position++;

                if (name.Length == 0)
                {
                    throw Fail(token.Start, close.Start + 1 - token.Start, PredicateErrorKind.EmptyHeaderName, KafkaEngineText.PredicateEmptyHeaderName);
                }

                return new HeaderField(name, token.Start, close.Start + 1 - token.Start);
            }

            if (word.StartsWith("ce.", StringComparison.OrdinalIgnoreCase) && IsAttribute(word["ce.".Length..]))
            {
                position++;
                return new CloudEventField(word["ce.".Length..], token.Start, token.Length);
            }

            // `header` and `ce` on their own are fields that were not finished, so they get the message that lists the fields.
            if (token.IsKeyword && !word.Equals("header", StringComparison.OrdinalIgnoreCase) && !word.Equals("ce", StringComparison.OrdinalIgnoreCase))
            {
                throw Unexpected(KafkaEngineText.PredicateExpectedField);
            }

            string shown = word.Length > 64 ? word[..64] : word;
            throw Fail(
                token.Start,
                token.Length,
                PredicateErrorKind.UnknownField,
                KafkaEngineText.PredicateUnknownField(shown));
        }

        private static bool IsAttribute(string text)
        {
            if (text.Length is < 1 or > 64)
            {
                return false;
            }

            foreach (char c in text)
            {
                if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)))
                {
                    return false;
                }
            }

            return true;
        }

        private LiteralNode ParseLiteral(string after)
        {
            Token token = Current;

            switch (token.Kind)
            {
                case TokenKind.String:
                    position++;
                    return new StringLiteral(token.Value!, token.Start, token.Length);

                case TokenKind.Number:
                    position++;

                    if (!decimal.TryParse(token.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number))
                    {
                        throw Fail(token.Start, token.Length, PredicateErrorKind.NumberOutOfRange, KafkaEngineText.PredicateNumberOutOfRange);
                    }

                    return new NumberLiteral(number, token.Start, token.Length);

                case TokenKind.Placeholder:
                    throw Fail(
                        token.Start,
                        token.Length,
                        PredicateErrorKind.RedactedValueLeftOut,
                        KafkaEngineText.PredicateRedactedValueLeftOut);

                case TokenKind.Word when token.IsWord("null"):
                    position++;
                    return new NullLiteral(token.Start, token.Length);

                case TokenKind.Word when token.IsWord("true"):
                    position++;
                    return new BoolLiteral(true, token.Start, token.Length);

                case TokenKind.Word when token.IsWord("false"):
                    position++;
                    return new BoolLiteral(false, token.Start, token.Length);

                default:
                    throw Unexpected(KafkaEngineText.PredicateExpectedValue, after);
            }
        }

        private static int End(PredicateNode node) => node.Start + node.Length;

        private static int End(LiteralNode node) => node.Start + node.Length;
    }
}
