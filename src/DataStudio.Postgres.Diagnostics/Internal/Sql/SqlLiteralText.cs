using System.Globalization;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>
/// The two text rules of SQL's literal syntax: whether a text reads on screen as what it is, and a value as a string literal. The statements a person copies are written from them
/// by the Postgres module's <c>PostgresSqlText</c>; the Marten module and the engine's script text use them too.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it lives here.</b> AGENTS.md hard rule 4 puts every piece of SQL text the studio composes in <c>Internal/Sql</c>, so that the one place a value becomes SQL is small
/// enough to review.
/// </para>
/// <para>
/// <b>Values are literals, not parameters</b>, because a clipboard has nowhere to put a parameter, and each one means the same whatever the session's
/// <c>standard_conforming_strings</c> says (<see cref="Literal" />). It is left untyped, so Postgres reads it with the column's own input function exactly as it reads the grid's
/// parameters.
/// </para>
/// </remarks>
internal static class SqlLiteralText
{
    /// <summary>
    /// Whether <paramref name="text" /> reads on screen as what it is when printed into text a person copies: no control
    /// character (a NUL, a tab or a line break among them), no format character (a right-to-left override, a zero-width
    /// space) and no Unicode line or paragraph separator, any of which makes the text say something other than the
    /// statement it is (Trojan Source, CVE-2021-42574). The rule <see cref="MigrationSqlText.IsPrintableName" /> holds a
    /// name to, less what only an identifier needs; the JSON viewer holds a member name to it before printing one.
    /// </summary>
    /// <param name="text">A name or value about to be printed; <see langword="null" /> is not printable.</param>
    public static bool IsPrintableText(string? text)
    {
        if (text is null)
        {
            return false;
        }

        foreach (char c in text)
        {
            if (char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A value as a SQL string literal that means the same under either <c>standard_conforming_strings</c> - or
    /// <c>null</c> for a NULL, and <see langword="null" /> for a value no literal can carry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The plain form for a value without a backslash</b> - <c>'O''Brien'</c>, every embedded quote doubled, the SQL
    /// standard's escape - which reads the same under either setting, so ordinary output is unchanged.
    /// </para>
    /// <para>
    /// <b>An escape string for a value with one</b> - <c>E'a\\b'</c>, quotes and backslashes both doubled. In a plain
    /// <c>'…'</c> string a backslash is an ordinary character only while <c>standard_conforming_strings</c> is on (the
    /// default since 9.1); on a server or session that turns it off, <c>'a\b'</c> reads as <c>a</c> and a backspace,
    /// <c>'a\\b'</c> reads as another row's <c>a\b</c>, and a trailing backslash escapes the closing quote. An
    /// <c>E'…'</c> string reads backslashes as escapes under both settings, so the doubled form is exact under both.
    /// </para>
    /// <para>
    /// <b>A NUL is refused.</b> No Postgres text value contains one, so a value that does did not come from the
    /// database, and there is no literal to write for it.
    /// </para>
    /// </remarks>
    /// <param name="value">The value's text, as Postgres printed it; <see langword="null" /> for SQL NULL.</param>
    public static string? Literal(string? value)
    {
        if (value is null)
        {
            return "null";
        }

        if (value.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        string quoted = value.Replace("'", "''", StringComparison.Ordinal);

        return value.Contains('\\', StringComparison.Ordinal)
            ? "E'" + quoted.Replace("\\", "\\\\", StringComparison.Ordinal) + "'"
            : "'" + quoted + "'";
    }
}
