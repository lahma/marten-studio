using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// How a SQLite value travels as the text the browser carries it in: a key, a cursor, a filter. The row reader writes a value as <c>cast(value as text)</c> (a blob as
/// <c>x'HEX'</c>), and every statement that takes one back binds it as what it was - an integer or a real as a number, a blob as bytes, anything else as a string - so an
/// equality finds the row the text came from whatever affinity its column has, which SQLite applies to a number and to a string alike but never converts between for a column with
/// none.
/// </summary>
internal static class SqliteValues
{
    /// <summary>Whether <paramref name="text" /> is a number written the way SQLite prints one: an integer, or a real that prints back as itself.</summary>
    /// <param name="text">The text.</param>
    internal static bool IsCanonicalNumber(string text) => TryNumber(text, out _);

    /// <summary>A number as the parameter that carries it, or <see langword="false" /> when the text is not one.</summary>
    /// <param name="text">The text.</param>
    /// <param name="number">A <see cref="long" /> or a <see cref="double" />.</param>
    internal static bool TryNumber(string text, [NotNullWhen(true)] out object? number)
    {
        number = null;

        if (text.Length == 0 || text.Length > 24 || !(char.IsAsciiDigit(text[^1])))
        {
            return false;
        }

        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole)
            && string.Equals(whole.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal))
        {
            number = whole;
            return true;
        }

        if (text.Contains('.', StringComparison.Ordinal)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real)
            && double.IsFinite(real)
            && string.Equals(real.ToString("R", CultureInfo.InvariantCulture), text, StringComparison.Ordinal))
        {
            number = real;
            return true;
        }

        return false;
    }

    /// <summary>Whether <paramref name="text" /> is a blob in the form the browser shows one: <c>x'</c>, an even number of hex digits, and <c>'</c>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="bytes">The blob's bytes.</param>
    internal static bool TryBlob(string text, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;

        if (text.Length < 3 || text.Length % 2 == 0 || text[0] is not ('x' or 'X') || text[1] != '\'' || text[^1] != '\'')
        {
            return false;
        }

        ReadOnlySpan<char> hex = text.AsSpan(2, text.Length - 3);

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

    /// <summary>What a statement binds for <paramref name="text" />: a number, a blob's bytes, or the string itself.</summary>
    /// <param name="text">The text a key, cursor or filter value was carried in.</param>
    internal static object Bind(string text) =>
        TryBlob(text, out byte[]? bytes) ? bytes : TryNumber(text, out object? number) ? number : text;
}
