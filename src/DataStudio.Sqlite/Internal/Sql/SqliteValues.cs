using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// How a SQLite value travels as the text the browser carries it in - a row's key, a cursor, a row id: <c>&lt;class&gt;:&lt;value&gt;</c>, where the class is the value's own storage class
/// and a statement binds it back as that class, never as a guess from how the text looks (SQLite converts between a number and a string only for a column with an affinity, and
/// every key is a column's value).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>i:</c> an integer, in decimal.</item>
/// <item><c>r:</c> a real, in the shortest form that reads back as the same double (<c>R</c>): SQLite's own text keeps 15 digits.</item>
/// <item><c>t:</c> a text, as it is.</item>
/// <item><c>b:</c> a blob, in hex.</item>
/// <item><c>n:</c> NULL, which carries no value.</item>
/// </list>
/// A value that is none of these - an address written by hand, or by an earlier build - is refused where it arrives (<see cref="IsKey" />) and never handed to a statement. The
/// form is the address's (D9): the module has not shipped, so no older form is read.
/// </remarks>
internal static class SqliteValues
{
    /// <summary>NULL: the class and no value.</summary>
    internal const string NullKey = "n:";

    /// <summary>An integer as a key.</summary>
    /// <param name="value">The integer.</param>
    internal static string Integer(long value) => "i:" + value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A real as a key, in the form that reads back as the same double.</summary>
    /// <param name="value">The real.</param>
    internal static string Real(double value) => "r:" + value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A text as a key.</summary>
    /// <param name="value">The text.</param>
    internal static string Text(string value) => "t:" + value;

    /// <summary>A blob as a key, in hex.</summary>
    /// <param name="value">The bytes.</param>
    internal static string Blob(byte[] value) => "b:" + Convert.ToHexString(value);

    /// <summary>Whether <paramref name="key" /> is a key in the form above, with a value that reads as its class.</summary>
    /// <param name="key">The text.</param>
    internal static bool IsKey(string key) => TryRead(key, out _);

    /// <summary>
    /// Reads a key: a <see cref="long" />, a <see cref="double" />, a <see cref="string" />, the bytes of a blob or <see cref="DBNull" />.
    /// </summary>
    /// <param name="key">The text.</param>
    /// <param name="value">What the class says it is.</param>
    internal static bool TryRead(string key, [NotNullWhen(true)] out object? value)
    {
        value = null;

        if (key.Length < 2 || key[1] != ':')
        {
            return false;
        }

        string rest = key[2..];

        switch (key[0])
        {
            case 'i':
                if (long.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole))
                {
                    value = whole;
                    return true;
                }

                return false;

            case 'r':
                if (double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out double real))
                {
                    value = real;
                    return true;
                }

                return false;

            case 't':
                value = rest;
                return true;

            case 'b':
                if (rest.Length % 2 == 0 && rest.All(char.IsAsciiHexDigit))
                {
                    value = Convert.FromHexString(rest);
                    return true;
                }

                return false;

            case 'n':
                if (rest.Length == 0)
                {
                    value = DBNull.Value;
                    return true;
                }

                return false;

            default:
                return false;
        }
    }

    /// <summary>What a statement binds for <paramref name="key" />: the value, as the class it was read as.</summary>
    /// <param name="key">A key in the form above.</param>
    /// <exception cref="ArgumentException"><paramref name="key" /> is not one: the service checks every key it is handed, so this is a defect, not a visitor.</exception>
    internal static object Bind(string key) =>
        TryRead(key, out object? value) ? value : throw new ArgumentException("Not a SQLite key value: " + key, nameof(key));

    /// <summary>
    /// What a filter's value binds as, by what the grammar parsed and never by how it looks: a quoted value is a text; an unquoted one is an integer or a real where it reads as one, a
    /// blob where it is written as one (<c>x'0AFF'</c>), and a text otherwise.
    /// </summary>
    /// <param name="value">The value, quotes removed.</param>
    /// <param name="quoted">Whether it was written in quotes.</param>
    internal static object BindFilter(string value, bool quoted)
    {
        if (quoted)
        {
            return value;
        }

        if (TryBlobLiteral(value, out byte[]? bytes))
        {
            return bytes;
        }

        if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole))
        {
            return whole;
        }

        return IsRealLiteral(value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double real) && double.IsFinite(real) ? real : value;
    }

    /// <summary>Whether <paramref name="value" /> is a text that would read as a number or a blob if it were written unquoted in a filter.</summary>
    /// <param name="value">The text.</param>
    internal static bool ReadsAsNumberOrBlob(string value) => BindFilter(value, quoted: false) is not string;

    /// <summary>A blob as SQLite writes one: <c>x'</c>, hex digits in pairs, <c>'</c>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="bytes">The bytes.</param>
    internal static bool TryBlobLiteral(string text, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;

        if (text.Length < 3 || text[0] is not ('x' or 'X') || text[1] != '\'' || text[^1] != '\'')
        {
            return false;
        }

        ReadOnlySpan<char> hex = text.AsSpan(2, text.Length - 3);

        if (hex.Length % 2 != 0)
        {
            return false;
        }

        foreach (char c in hex)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        bytes = Convert.FromHexString(hex);
        return true;
    }

    /// <summary>What a key reads as to a visitor: the value, with no class in front of it.</summary>
    /// <param name="key">A key in the form above.</param>
    internal static string Present(string key)
    {
        if (!TryRead(key, out object? value))
        {
            return key;
        }

        return value switch
        {
            byte[] bytes => "x'" + Convert.ToHexString(bytes) + "'",
            DBNull => "NULL",
            _ => key[2..],
        };
    }

    /// <summary>Whether a real's text is the shape of a real literal: digits with a point or an exponent (so <c>5</c>, an integer's, is never one).</summary>
    private static bool IsRealLiteral(string value) =>
        value.Length > 0 && char.IsAsciiDigit(value[^1]) && value.Any(static c => c is '.' or 'e' or 'E') && value.All(static c => char.IsAsciiDigit(c) || c is '.' or 'e' or 'E' or '+' or '-');
}
