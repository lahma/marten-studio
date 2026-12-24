using System.Globalization;
using System.Text;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>What a column is to the row statements: how it is selected, read, written as a key and bound again.</summary>
internal enum FirebirdColumnKind
{
    /// <summary>Anything the module has no rule for: read as the server writes it.</summary>
    Other,

    /// <summary><c>SMALLINT</c> to <c>INT128</c>, <c>NUMERIC</c>, <c>DECIMAL</c> and <c>DECFLOAT</c>: read as text, so no digit goes through a .NET number.</summary>
    Exact,

    /// <summary><c>FLOAT</c>: read as itself, the server's own text keeping too few digits.</summary>
    Single,

    /// <summary><c>DOUBLE PRECISION</c>: read as itself, the server's own text keeping 16 digits.</summary>
    Double,

    /// <summary><c>BOOLEAN</c>.</summary>
    Boolean,

    /// <summary>Dates, times and timestamps, with or without a time zone: read as the server writes them.</summary>
    Temporal,

    /// <summary><c>CHAR</c> and <c>VARCHAR</c> of a character set the server can write as UTF-8.</summary>
    Text,

    /// <summary><c>CHAR</c> and <c>VARCHAR</c> of character set <c>NONE</c>: bytes nobody has named the encoding of.</summary>
    NoneText,

    /// <summary><c>CHAR(16) CHARACTER SET OCTETS</c>, which the provider reads as a <see cref="Guid" />.</summary>
    Uuid,

    /// <summary>Every other <c>CHARACTER SET OCTETS</c> string.</summary>
    Octets,

    /// <summary>A text blob.</summary>
    TextBlob,

    /// <summary>A text blob of character set <c>NONE</c>.</summary>
    NoneTextBlob,

    /// <summary>A binary blob.</summary>
    Blob,

    /// <summary>An array, which is never fetched.</summary>
    Array,
}

/// <summary>What the catalog says of one column, as far as a row statement needs it.</summary>
/// <param name="Name">The column.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Length">The declared length: characters of a string, 0 otherwise.</param>
/// <param name="Padded">Whether it is a <c>CHAR</c>, which comes padded.</param>
/// <param name="Scale">The decimals an exact number holds, or <see langword="null" /> for a type that has no fixed number of them.</param>
internal sealed record FirebirdColumnFacts(string Name, FirebirdColumnKind Kind, int Length = 0, bool Padded = false, int? Scale = null)
{
    /// <summary>Whether its collation ignores case or accents, so that two values the order tells apart compare as equal.</summary>
    public bool CaseBlind { get; init; }

    /// <summary>Whether it is a <c>NUMERIC</c> or <c>DECIMAL</c> a dialect 1 database stores as a floating number.</summary>
    public bool FixedInDialect1 { get; init; }

    /// <summary>The significant digits a <c>DECFLOAT</c> holds, or <see langword="null" /> for every other type.</summary>
    public int? Digits { get; init; }

    /// <summary>Whether it is a time or a timestamp with a time zone.</summary>
    public bool Zoned { get; init; }
}

/// <summary>What the catalog says of one relation, as far as a row statement needs it.</summary>
/// <param name="Name">The relation.</param>
/// <param name="External">Whether it is an external table, whose rows are a file outside the database.</param>
/// <param name="Columns">Its columns by name.</param>
internal sealed record FirebirdRelationFacts(string Name, bool External, IReadOnlyDictionary<string, FirebirdColumnFacts> Columns)
{
    /// <summary>The names of its indexes that are declared descending, which serve their order backwards only.</summary>
    public IReadOnlySet<string> DescendingIndexes { get; init; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>
/// A value of a Firebird column as the text a key, a link and a filter carry, and back. A string is itself; bytes are <c>x'…'</c>, the literal Firebird writes; a
/// <see cref="double" /> is its shortest form that reads back as the same value.
/// </summary>
internal static class FirebirdValues
{
    /// <summary>The alias of a selected value that is bytes by its column's character set <c>OCTETS</c>, and never text.</summary>
    public const string HexAlias = "DS_HEX";

    /// <summary>A timestamp to the ten thousandth of a second, which is what Firebird holds.</summary>
    /// <param name="value">The value.</param>
    public static string Timestamp(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss.ffff", CultureInfo.InvariantCulture);

    /// <summary>A time of day to the ten thousandth of a second.</summary>
    /// <param name="value">The value.</param>
    public static string TimeText(TimeSpan value) => value.ToString(@"hh\:mm\:ss\.ffff", CultureInfo.InvariantCulture);

    /// <summary>The bytes as <c>x'…'</c>.</summary>
    /// <param name="bytes">The bytes.</param>
    public static string Hex(byte[] bytes) => "x'" + Convert.ToHexString(bytes) + "'";

    /// <summary>Bytes as a cell: the start of their <c>x'…'</c>, cut after <paramref name="cap" /> bytes, saying how many there are.</summary>
    /// <param name="bytes">The bytes read.</param>
    /// <param name="length">How many the value has.</param>
    /// <param name="cap">The most the cell shows.</param>
    public static SqlCell BinaryCell(byte[] bytes, int length, int cap) => TableRowService.BinaryCell(bytes, length, cap, "x'", "'");

    /// <summary>A floating number in its shortest form that reads back as the same value.</summary>
    /// <param name="value">The value.</param>
    public static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <inheritdoc cref="Number(double)" />
    public static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A UUID in its groups.</summary>
    /// <param name="value">The value.</param>
    public static string UuidText(Guid value) => value.ToString("D");

    /// <summary>A <see cref="Guid" /> the provider read from <c>CHAR(16) CHARACTER SET OCTETS</c>, as the bytes the column holds.</summary>
    /// <param name="value">The value.</param>
    public static byte[] Bytes(Guid value) => value.ToByteArray(bigEndian: true);

    /// <summary>The bytes of an <c>x'…'</c> literal.</summary>
    /// <param name="value">The text.</param>
    /// <param name="bytes">The bytes, when it is one.</param>
    public static bool TryHex(string value, out byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(value);
        bytes = [];

        if (value.Length < 3 || value[0] is not ('x' or 'X') || value[1] != '\'' || value[^1] != '\'' || value.Length % 2 == 0)
        {
            return false;
        }

        ReadOnlySpan<char> digits = value.AsSpan(2, value.Length - 3);

        foreach (char digit in digits)
        {
            if (!char.IsAsciiHexDigit(digit))
            {
                return false;
            }
        }

        bytes = Convert.FromHexString(digits);
        return true;
    }

    /// <summary>
    /// A value of the key select list, as the reader handed it, as the text a cursor and a row's address carry.
    /// </summary>
    /// <param name="value">The value, never <see cref="DBNull" />.</param>
    /// <param name="alias">The selected item's name: <see cref="HexAlias" /> says its bytes are never text.</param>
    /// <param name="none">What the bytes of a <c>NONE</c> column are read as.</param>
    public static string KeyText(object value, string alias, FirebirdNoneText none)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(none);

        return value switch
        {
            string text => text,
            Guid uuid => Hex(Bytes(uuid)),
            byte[] bytes => string.Equals(alias, HexAlias, StringComparison.Ordinal) ? Hex(bytes) : none.Decode(bytes) ?? Hex(bytes),
            double number => Number(number),
            float number => Number(number),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }

    /// <summary>The longest a value of a column of bytes is bound as: its declared length, never the 16 the provider takes for a <see cref="Guid" />.</summary>
    /// <param name="column">The column.</param>
    public static int OctetsLength(FirebirdColumnFacts column)
    {
        ArgumentNullException.ThrowIfNull(column);

        return Math.Max(column.Length, 17);
    }

    /// <summary>
    /// What is bound for <paramref name="value" /> where it is compared with <paramref name="column" />. A number is bound only for a floating column, and never as text: the
    /// provider would read the text in the server's culture.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="value">A key's text or a filter's value.</param>
    /// <param name="none">What the bytes of a <c>NONE</c> column are read as.</param>
    public static object Bind(FirebirdColumnFacts column, string value, FirebirdNoneText none)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(none);

        switch (column.Kind)
        {
            // The value is cast to the column's type where it is compared, and that cast rounds: ID = 1.5 would find row 2.
            case FirebirdColumnKind.Exact when column.Scale is { } decimals:
                return Holds(value, decimals) ? value : NotHeld(value);

            case FirebirdColumnKind.Exact when column.Digits is { } digits:
                return SignificantDigits(value) <= digits ? value : NotHeld(value);

            // A number too large for the type parses as an infinity, which is a value a row may hold: it is bound only where it was written.
            case FirebirdColumnKind.Double:
                return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double wide) && (!double.IsInfinity(wide) || SaysInfinity(value))
                    ? wide
                    : NotANumber(value);

            case FirebirdColumnKind.Single:
                return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float narrow) && (!float.IsInfinity(narrow) || SaysInfinity(value))
                    ? narrow
                    : NotANumber(value);

            // Shorter bytes are padded with zeros where they are compared, and so would name another row.
            case FirebirdColumnKind.Uuid:
                byte[] id = TryHex(value, out byte[] written) ? written : Guid.TryParseExact(value, "D", out Guid uuid) ? Bytes(uuid) : [];
                return id.Length == 16 ? id : NoBytes(column);

            case FirebirdColumnKind.Octets:
                byte[] octets = TryHex(value, out byte[] literal) ? literal : Guid.TryParseExact(value, "D", out Guid form) ? Bytes(form) : Encoding.UTF8.GetBytes(value);
                return (column.Padded ? octets.Length == column.Length : octets.Length <= column.Length) ? octets : NoBytes(column);

            case FirebirdColumnKind.NoneText:
                // A value the set cannot write is refused: other bytes in its place could be another row's.
                return TryHex(value, out byte[] raw) ? raw : none.Encode(value) ?? NoBytes(column);

            default:
                return value;
        }
    }

    /// <summary>Whether <paramref name="value" /> is a plain decimal number with no digit but zero after the column's last decimal.</summary>
    private static bool Holds(string value, int decimals)
    {
        ReadOnlySpan<char> digits = value.AsSpan().Trim();

        if (digits.Length > 0 && digits[0] is '+' or '-')
        {
            digits = digits[1..];
        }

        int point = digits.IndexOf('.');
        ReadOnlySpan<char> whole = point < 0 ? digits : digits[..point];
        ReadOnlySpan<char> fraction = point < 0 ? [] : digits[(point + 1)..];

        return whole.Length + fraction.Length > 0
            && !whole.ContainsAnyExceptInRange('0', '9')
            && !fraction.ContainsAnyExceptInRange('0', '9')
            && fraction.TrimEnd('0').Length <= decimals;
    }

    /// <summary>The digits of a number between its first and its last that is not zero: what a <c>DECFLOAT</c> has to keep for it not to be rounded.</summary>
    private static int SignificantDigits(string value)
    {
        ReadOnlySpan<char> number = value.AsSpan();
        int exponent = number.IndexOfAny('e', 'E');

        if (exponent >= 0)
        {
            number = number[..exponent];
        }

        int first = number.IndexOfAnyInRange('1', '9');

        if (first < 0)
        {
            return 0;
        }

        int digits = 0;

        foreach (char digit in number[first..(number.LastIndexOfAnyInRange('1', '9') + 1)])
        {
            digits += char.IsAsciiDigit(digit) ? 1 : 0;
        }

        return digits;
    }

    private static bool SaysInfinity(string value) =>
        value.Contains("inf", StringComparison.OrdinalIgnoreCase) || value.Contains('∞', StringComparison.Ordinal);

    /// <summary>
    /// Bytes longer than the column holds, so that the statement fails as a value of the wrong type rather than comparing with other bytes. None of them is zero: a cast
    /// cuts trailing zero bytes of <c>OCTETS</c> without a word, as it cuts trailing spaces of text, and the value would then match no row instead.
    /// </summary>
    private static byte[] NoBytes(FirebirdColumnFacts column)
    {
        byte[] bytes = new byte[OctetsLength(column) + 1];
        Array.Fill(bytes, byte.MaxValue);
        return bytes;
    }

    private static string NotHeld(string value) => "not a number the column holds: " + value;

    /// <summary>Text no culture reads as a number, so that the statement fails as a value of the wrong type rather than comparing with another number.</summary>
    private static string NotANumber(string value) => "not a number: " + value;
}
