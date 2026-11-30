using System.Globalization;

using DataStudio.Kafka.Core.Predicates;

namespace DataStudio.Kafka.Core;

/// <remarks>
/// The predicate errors and the verdicts of a search. D39 holds here: an error names a position and never repeats a literal, so no member of this file takes the text of a literal, a string or a
/// number a visitor typed. What a method takes is a field, a header name or a JSON path (a token of the grammar, which a message names), an operator, a rule's or a key format's name, a count, or
/// what the engine itself says (a problem a key format worded, never containing the literal). <c>KafkaEngineWordsTests</c> holds the parameters' names.
/// </remarks>
internal static partial class KafkaEngineText
{
    /// <summary>The problem of a search text over the most characters.</summary>
    /// <param name="length">The text's length.</param>
    public static string PredicateTextTooLong(int length) => string.Create(CultureInfo.InvariantCulture, $"the search text is {length:N0} characters long; the most is 2,000.");

    /// <summary>The problem of a character the grammar does not read.</summary>
    public const string PredicateUnexpectedCharacter = "unexpected character.";

    /// <summary>The problem of a string with no closing quote.</summary>
    public const string PredicateStringNotClosed = "this string has no closing quote.";

    /// <summary>The problem of a value over the longest literal.</summary>
    /// <param name="length">The value's length.</param>
    public static string PredicateValueTooLong(int length) => string.Create(CultureInfo.InvariantCulture, $"this value is {length:N0} characters long; the most is 1,000.");

    /// <summary>The problem of a query with more conditions than the engine reads.</summary>
    /// <param name="clauses">How many conditions it has.</param>
    public static string PredicateTooManyConditions(int clauses) => string.Create(CultureInfo.InvariantCulture, $"the query has {clauses} conditions; the most is 32.");

    /// <summary>The problem of a parenthesis that is never closed.</summary>
    public const string PredicateParenthesisNotClosed = "this '(' has no matching ')'.";

    /// <summary>The problem of a query nested deeper than the engine reads.</summary>
    public const string PredicateNestedTooDeep = "the query nests more than 16 levels.";

    /// <summary>The problem of an <c>in</c> list of more values than the engine reads.</summary>
    /// <param name="count">How many values it has.</param>
    public static string PredicateTooManyValues(int count) => string.Create(CultureInfo.InvariantCulture, $"the list has {count} values; the most is 100.");

    /// <summary>The problem of a header named with an empty string.</summary>
    public const string PredicateEmptyHeaderName = "the header name is empty.";

    /// <summary>The problem of a field the grammar does not have.</summary>
    /// <param name="field">The word the visitor wrote as a field, cut at 64 characters: a name of the grammar, never a value.</param>
    public static string PredicateUnknownField(string field) =>
        string.Create(CultureInfo.InvariantCulture, $"unknown field '{field}'. Search fields are key, header.<name>, ce.<attribute>, any, value and $.json.paths.");

    /// <summary>The problem of a number that does not fit.</summary>
    public const string PredicateNumberOutOfRange = "this number is out of range.";

    /// <summary>The problem of a link that left a redacted value out.</summary>
    public const string PredicateRedactedValueLeftOut = "the link left out a redacted value here: type it in.";

    /// <summary>What the parser expected, and found instead (#75): one shape for every unexpected token.</summary>
    /// <param name="expected">What was expected.</param>
    /// <param name="found">What was found: a token as <c>PredicateFound…</c> or <see cref="PredicateFoundToken" /> words it, never the text of a string, a number or a name.</param>
    public static string PredicateExpectedFound(string expected, string found) => string.Create(CultureInfo.InvariantCulture, $"expected {expected}, found {found}.");

    /// <summary>What the parser expected after a token, and found instead.</summary>
    /// <param name="expected">What was expected.</param>
    /// <param name="after">The token it follows.</param>
    /// <param name="found">What was found.</param>
    public static string PredicateExpectedAfterFound(string expected, string after, string found) =>
        string.Create(CultureInfo.InvariantCulture, $"expected {expected} after {after}, found {found}.");

    /// <summary>What is expected after a condition.</summary>
    public const string PredicateExpectedAndOrEnd = "'and', 'or' or the end";

    /// <summary>What is expected where a field starts.</summary>
    public const string PredicateExpectedField = "a field (key, header.<name>, ce.<attribute>, any, value or a $.json.path)";

    /// <summary>What is expected after <c>in</c>.</summary>
    public const string PredicateExpectedOpenParenthesis = "'('";

    /// <summary>What is expected after a value of an <c>in</c> list.</summary>
    public const string PredicateExpectedCommaOrCloseParenthesis = "',' or ')'";

    /// <summary>What is expected after <c>is not</c>.</summary>
    public const string PredicateExpectedNull = "'null'";

    /// <summary>What is expected after a field.</summary>
    public const string PredicateExpectedOperator = "an operator ('=', '^=', '~', '<', '<=', '>', '>=', 'in' or 'is')";

    /// <summary>What is expected in <c>header[…]</c>.</summary>
    public const string PredicateExpectedString = "a string";

    /// <summary>What is expected after the name in <c>header[…]</c>.</summary>
    public const string PredicateExpectedCloseBracket = "']'";

    /// <summary>What is expected where a value starts.</summary>
    public const string PredicateExpectedValue = "a value";

    /// <summary>The token a first value of an <c>in</c> list follows.</summary>
    public const string PredicateAfterOpenParenthesis = "'('";

    /// <summary>The token a later value of an <c>in</c> list follows.</summary>
    public const string PredicateAfterComma = "','";

    /// <summary>A name, as the parser says what it found.</summary>
    public const string PredicateFoundName = "a name";

    /// <summary>A string, as the parser says what it found.</summary>
    public const string PredicateFoundString = "a string";

    /// <summary>A number, as the parser says what it found.</summary>
    public const string PredicateFoundNumber = "a number";

    /// <summary>A JSON path, as the parser says what it found.</summary>
    public const string PredicateFoundJsonPath = "a JSON path";

    /// <summary>A redacted value, as the parser says what it found.</summary>
    public const string PredicateFoundRedactedValue = "a redacted value";

    /// <summary>The end of the text, as the parser says what it found.</summary>
    public const string PredicateFoundEnd = "the end";

    /// <summary>A keyword, an operator or a punctuation mark of the grammar, as the parser says what it found.</summary>
    /// <param name="token">The token: a word the grammar reserves or a mark it reads, never a name, a string or a number.</param>
    public static string PredicateFoundToken(string token) => "'" + token + "'";

    /// <summary>The problem of a JSON path, naming the path.</summary>
    /// <param name="path">The path, cut at 64 characters: a token of the grammar, never a value.</param>
    /// <param name="problem">What is wrong with it: one of the <c>JsonPath…</c> members.</param>
    public static string PredicateJsonPathProblem(string path, string problem) => string.Create(CultureInfo.InvariantCulture, $"the JSON path '{path}' {problem}");

    /// <summary>What is wrong with a JSON path that does not start with the root.</summary>
    public const string JsonPathMustStartWithRoot = "must start with $.";

    /// <summary>What is wrong with a JSON path of too many steps.</summary>
    public const string JsonPathTooManySteps = "has more than 32 steps.";

    /// <summary>What is wrong with a JSON path with an empty step.</summary>
    public const string JsonPathEmptyStep = "has an empty step: write $.name, $.name[0] or $.name[*].";

    /// <summary>What is wrong with a JSON path whose member the search cannot write.</summary>
    public const string JsonPathMemberNotWritable = "has a member the search cannot write: write it in brackets, $['1a'].";

    /// <summary>What is wrong with a JSON path with a member that is too long.</summary>
    public const string JsonPathMemberTooLong = "has a member longer than 128 characters.";

    /// <summary>What is wrong with a JSON path that stops after the root.</summary>
    public const string JsonPathMustGoOn = "must go on with . or [ after $.";

    /// <summary>What is wrong with a JSON path with a bracket that is never closed.</summary>
    public const string JsonPathBracketNotClosed = "has a '[' with no matching ']'.";

    /// <summary>What is wrong with a JSON path whose index is not a whole number.</summary>
    public const string JsonPathIndexNotWhole = "has an index that is not a whole number: write [0], [12] or [*].";

    /// <summary>The problem of a value field read where payloads are not available.</summary>
    /// <param name="field">The field, as the search writes it.</param>
    public static string PredicateValueNotAvailable(string field) => $"{field} reads the record's value, which is not available here.";

    /// <summary>The problem of an operator a field does not take.</summary>
    /// <param name="operator">The operator, as the search writes it.</param>
    /// <param name="field">The field, as the search writes it.</param>
    /// <param name="reason">Why: one of the <c>PredicateReason…</c> members, or what a key format said.</param>
    public static string PredicateOperatorNotAllowed(string @operator, string field, string reason) =>
        string.Create(CultureInfo.InvariantCulture, $"'{@operator}' cannot be used on {field}: {reason}.");

    /// <summary>Why an ordering operator is refused on a field that is not a JSON path.</summary>
    public const string PredicateReasonNumbersOnlyJsonPaths = "numbers compare only JSON paths";

    /// <summary>Why <c>is null</c> is refused on <c>any</c>.</summary>
    public const string PredicateReasonNullFields = "is null applies to key, header.<name>, ce.<attribute> and value";

    /// <summary>Why <c>is null</c> is refused on a JSON path.</summary>
    /// <param name="field">The path, as the search writes it.</param>
    public static string PredicateReasonWriteNull(string field) => string.Create(CultureInfo.InvariantCulture, $"write {field} = null for a JSON null");

    /// <summary>Why an ordering operator is refused for a value that is not a number.</summary>
    public const string PredicateReasonComparesNumbers = "it compares numbers, and a value here is not one";

    /// <summary>Why a text operator is refused for a value that is not a string.</summary>
    public const string PredicateReasonComparesText = "it compares text, and a value here is not a string";

    /// <summary>Why a prefix is refused on a key format that did not say.</summary>
    public const string PredicateReasonPrefixNeedsTextKey = "a prefix needs a text key format";

    /// <summary>The problem of a redacted field searched by an operator other than the two it takes.</summary>
    /// <param name="field">The field, as the search writes it.</param>
    /// <param name="rule">The rule's name.</param>
    public static string PredicateRedactedEqualsAndIn(string field, string rule) => $"{field} is redacted by {rule}: only = and in can search it.";

    /// <summary>The problem of a redacted field that cannot be searched.</summary>
    /// <param name="field">The field, as the search writes it.</param>
    /// <param name="rule">The rule's name.</param>
    public static string PredicateRedactedNotSearchable(string field, string rule) => $"{field} is redacted by {rule} and cannot be searched.";

    /// <summary>The problem of a value that is not quoted on a field that compares text.</summary>
    /// <param name="field">The field, as the search writes it.</param>
    public static string PredicatePutInQuotes(string field) => $"put this value in quotes: {field} compares as text.";

    /// <summary>The problem of a value the topic's key format cannot write.</summary>
    /// <param name="format">The key format's name.</param>
    /// <param name="problem">What the format said, which never contains the literal.</param>
    public static string PredicateKeyNotValid(string format, string? problem) => string.Create(CultureInfo.InvariantCulture, $"this value is not a valid {format} key: {problem}.");

    /// <summary>What a key format says when a prefix search is made on it: the one a visitor sees for every built-in format. <see cref="PredicateReasonPrefixNeedsTextKey" /> is the compiler's shorter fallback for a format that gave no reason.</summary>
    /// <param name="format">The key format's name.</param>
    public static string KeyFormatNoPrefix(string format) => "a prefix needs a text key format, and this topic's keys are " + format;

    /// <summary>What a whole-number key format says of a literal that is not one.</summary>
    /// <param name="width">How many bytes the key holds.</param>
    public static string KeyFormatExpectedWholeNumber(int width) => "expected a whole number that fits in " + width.ToString(CultureInfo.InvariantCulture) + " bytes";

    /// <summary>What the GUID key format says of a literal that is not one.</summary>
    public const string KeyFormatExpectedGuid = "expected a GUID";

    /// <summary>What the bytes key format says of a literal that is not hexadecimal.</summary>
    public const string KeyFormatExpectedHex = "expected hexadecimal digits in pairs, optionally starting with 0x";

    /// <summary>The name of the rules that mask the built-in deny-list's headers, as a visitor reads it in "redacted by …" and in a predicate error.</summary>
    public const string BuiltInDenyListRule = "the built-in header deny-list";

    /// <summary>The verdict of a text search on a key.</summary>
    /// <param name="format">The key format's name.</param>
    /// <param name="assumed">Whether the format is assumed and not declared.</param>
    public static string PredicateVerdictKeyAsText(string format, bool assumed) => $"slow: each key is formatted as text ({format}{(assumed ? ", assumed" : string.Empty)})";

    /// <summary>The verdict of a search on a key of the JSON string format.</summary>
    /// <param name="format">The key format's name.</param>
    /// <param name="assumed">Whether the format is assumed and not declared.</param>
    public static string PredicateVerdictKeyDecoded(string format, bool assumed) =>
        $"compared as bytes; a key with escapes is decoded ({format}{(assumed ? ", assumed" : string.Empty)})";

    /// <summary>The verdict of a search on a key.</summary>
    /// <param name="format">The key format's name.</param>
    /// <param name="assumed">Whether the format is assumed and not declared.</param>
    public static string PredicateVerdictKeyBytes(string format, bool assumed) => $"compared as bytes ({format}{(assumed ? ", assumed" : string.Empty)})";

    /// <summary>The verdict of a text search on a header.</summary>
    public const string PredicateVerdictHeaderAsText = "slow: each header value is decoded as text";

    /// <summary>The verdict of a search on a header.</summary>
    public const string PredicateVerdictHeaderBytes = "compared as bytes";

    /// <summary>The verdict of a search on a CloudEvents attribute, for a topic that declares CloudEvents.</summary>
    public const string PredicateVerdictCloudEventParsed = "slow: each value is parsed as a structured CloudEvent";

    /// <summary>The verdict of a search on a CloudEvents attribute.</summary>
    public const string PredicateVerdictCloudEventHeaders = "read from the ce_ headers; a structured event's value is parsed (slow) only on a record that carries one";

    /// <summary>The verdict of a null check on the value.</summary>
    public const string PredicateVerdictValueNull = "read from the record: a tombstone has no value, and nothing is decoded";

    /// <summary>The verdict of a search on the value.</summary>
    /// <param name="cloudEvents">Whether the topic declares CloudEvents.</param>
    /// <param name="rules">Whether the topic's redaction rules run on each value.</param>
    public static string PredicateVerdictValueAsText(bool cloudEvents, bool rules) =>
        $"slow: {(cloudEvents ? "each event's data" : "each value")} is decoded as text{(rules ? "; the topic's redaction rules run on each value" : string.Empty)}";

    /// <summary>The verdict of a search on a JSON path that a rule masks.</summary>
    public const string PredicateVerdictJsonPathMasked = "slow: each value is parsed as JSON; the masked leaf is compared exactly, and never shown";

    /// <summary>The verdict of a search on a JSON path.</summary>
    /// <param name="cloudEvents">Whether the topic declares CloudEvents.</param>
    /// <param name="rules">Whether the topic's redaction rules run on each value.</param>
    public static string PredicateVerdictJsonPath(bool cloudEvents, bool rules) =>
        $"slow: {(cloudEvents ? "each event's data" : "each value")} is parsed as JSON{(rules ? "; the topic's redaction rules run on each value" : string.Empty)}";

    /// <summary>The verdict of a search on <c>any</c> by a visitor who may read payloads.</summary>
    /// <param name="rules">Whether the topic's redaction rules run on each value.</param>
    public static string PredicateVerdictAnyWithPayload(bool rules) =>
        $"slow: it reads the key, every header, every CloudEvents attribute and every text in the value{(rules ? "; the topic's redaction rules run on each value" : string.Empty)}";

    /// <summary>The verdict of a search on <c>any</c>.</summary>
    public const string PredicateVerdictAny = "slow: it reads the key, every header and every CloudEvents attribute as text";

    /// <summary>The constant phrase for a kind of problem, fit for the audit and the log (#75): it carries nothing the visitor typed.</summary>
    /// <param name="kind">The kind of problem.</param>
    public static string PredicateAuditPhrase(PredicateErrorKind kind) => kind switch
    {
        PredicateErrorKind.Expected => "expected a value",
        PredicateErrorKind.UnexpectedToken => "unexpected token",
        PredicateErrorKind.UnexpectedCharacter => "unexpected character",
        PredicateErrorKind.UnclosedString => "unclosed string",
        PredicateErrorKind.ValueTooLong => "value too long",
        PredicateErrorKind.TextTooLong => "search text too long",
        PredicateErrorKind.TooManyConditions => "too many conditions",
        PredicateErrorKind.TooManyValues => "too many values",
        PredicateErrorKind.UnclosedParenthesis => "unclosed parenthesis",
        PredicateErrorKind.NestedTooDeep => "nested too deeply",
        PredicateErrorKind.EmptyHeaderName => "empty header name",
        PredicateErrorKind.UnknownField => "unknown field",
        PredicateErrorKind.NumberOutOfRange => "number out of range",
        PredicateErrorKind.RedactedValueLeftOut => "redacted value left out",
        PredicateErrorKind.JsonPath => "invalid JSON path",
        PredicateErrorKind.RedactedFieldOperator => "redacted field operator",
        PredicateErrorKind.ValuesNotAvailable => "values not available",
        PredicateErrorKind.OperatorNotAllowed => "operator not allowed on this field",
        PredicateErrorKind.LiteralType => "wrong kind of value",
        PredicateErrorKind.KeyNotValid => "value not valid for the key format",
        _ => "invalid search text",
    };

    /// <summary>The page's wording of a predicate error: its position, counted from 1, and its message.</summary>
    /// <param name="position">The position, counted from 1.</param>
    /// <param name="message">The message, which never contains a literal.</param>
    public static string PredicateErrorShown(int position, string message) => string.Create(CultureInfo.InvariantCulture, $"Position {position}: {message}");
}
