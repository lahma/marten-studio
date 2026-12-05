using System.Globalization;
using System.Text;

namespace DataStudio.Services.Json;

/// <summary>
/// How a node of a JSON document is written for SQLite's JSON functions: a path in SQLite's own syntax (<c>$.key</c>, <c>$."odd key"</c>,
/// <c>$[0]</c>), and the two expressions that read it, <c>json_extract(&lt;column&gt;, '&lt;path&gt;')</c> and <c>&lt;column&gt; -&gt;&gt; '&lt;path&gt;'</c>.
/// </summary>
/// <remarks>
/// <para>
/// Pure string construction over a segment list, beside <see cref="JsonPathExpressions" />, which does the same for Postgres. A path SQLite cannot be
/// made to address as itself yields <see langword="null" /> and the offer is left out, never a lookalike: a member name that is empty, holds a double
/// quote or a backslash (SQLite reads a backslash in a quoted label as an escape and a double quote as the end of it, and its escape rules differ between
/// builds), or does not print as itself (<see cref="JsonLiteralText.IsPrintableText" />).
/// </para>
/// <para>
/// A name of ASCII letters, digits and underscores that does not start with a digit is written bare, <c>$.name</c>; any other printable name is quoted,
/// <c>$."first name"</c>, which SQLite takes whole, dots, brackets, spaces and non-ASCII letters included. The path is then a SQL string literal, a single
/// quote in a name doubled.
/// </para>
/// </remarks>
internal static class SqliteJsonPaths
{
    /// <summary>
    /// SQLite's JSON path for a whole segment list, for example <c>$.items[0]."odd key"</c>, or <see langword="null" /> when a member name on the way
    /// cannot be written so that SQLite reads it as itself.
    /// </summary>
    public static string? ToPath(IReadOnlyList<JsonPathSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);

        var builder = new StringBuilder("$");
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (segment.IsIndex)
            {
                builder.Append('[').Append(segment.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
                continue;
            }

            var key = segment.Key ?? string.Empty;
            if (JsonPathExpressions.IsSimpleKey(key))
            {
                builder.Append('.').Append(key);
            }
            else if (CanBeQuoted(key))
            {
                builder.Append(".\"").Append(key).Append('"');
            }
            else
            {
                return null;
            }
        }

        return builder.ToString();
    }

    /// <summary><c>json_extract(&lt;column&gt;, '&lt;path&gt;')</c>, or <see langword="null" /> when the path cannot be addressed.</summary>
    public static string? ToExtractExpression(IReadOnlyList<JsonPathSegment> segments, string column = JsonPathExpressions.DefaultColumn) =>
        ToPath(segments) is { } path ? "json_extract(" + column + ", " + Literal(path) + ")" : null;

    /// <summary><c>&lt;column&gt; -&gt;&gt; '&lt;path&gt;'</c>, or <see langword="null" /> when the path cannot be addressed.</summary>
    public static string? ToArrowExpression(IReadOnlyList<JsonPathSegment> segments, string column = JsonPathExpressions.DefaultColumn) =>
        ToPath(segments) is { } path ? column + " ->> " + Literal(path) : null;

    private static bool CanBeQuoted(string key) =>
        key.Length > 0
        && key.AsSpan().IndexOfAny('"', '\\') < 0
        && JsonLiteralText.IsPrintableText(key);

    private static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
