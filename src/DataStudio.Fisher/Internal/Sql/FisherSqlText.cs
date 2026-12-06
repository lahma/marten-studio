using System.Globalization;

using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// The Fisher module's SQL text and value rules (hard rule 4): identifiers are quoted through the SQLite module's own quoting - never a copy of it - and a value is a parameter, bound in the
/// form Fisher stores it in.
/// </summary>
/// <remarks>
/// <b>The forms Fisher stores.</b> A Guid is lowercase canonical text (<c>"D"</c>): an uppercase text or a binary Guid finds nothing. A timestamp is ISO-8601 in UTC with milliseconds and a
/// trailing <c>Z</c>, which sorts as text the way it sorts as time. A boolean is <c>0</c> or <c>1</c>. An integer is a <see cref="long" />.
/// </remarks>
internal static class FisherSqlText
{
    /// <summary>The format of every timestamp Fisher writes: UTC, to the millisecond, with a <c>Z</c>.</summary>
    internal const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>An identifier, double-quoted through the SQLite module's rule.</summary>
    /// <exception cref="ArgumentException">The name is empty or holds a double quote, a NUL or a character that does not print.</exception>
    internal static string Quote(string identifier) =>
        SqliteSqlText.Quote(identifier) ?? throw new ArgumentException("The name cannot be written as a SQLite identifier.", nameof(identifier));

    /// <summary>The prefix of every table Fisher names for a logical schema name: <c>fi_</c>, or <c>&lt;schema&gt;_fi_</c> for a schema other than the default.</summary>
    /// <param name="databaseSchemaName">The store's <c>DatabaseSchemaName</c>; <see langword="null" />, blank and <c>main</c> are the default.</param>
    internal static string Prefix(string? databaseSchemaName) =>
        string.IsNullOrWhiteSpace(databaseSchemaName) || string.Equals(databaseSchemaName, "main", StringComparison.OrdinalIgnoreCase)
            ? "fi_"
            : databaseSchemaName + "_fi_";

    /// <summary>A Guid as Fisher stores it: lowercase canonical text.</summary>
    internal static string Text(Guid value) => value.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>A moment as Fisher stores it: UTC, to the millisecond, with a <c>Z</c>.</summary>
    internal static string Timestamp(DateTimeOffset value) => value.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);

    /// <summary>A timestamp as Fisher wrote it, or <see langword="null" /> for a text that is not one.</summary>
    internal static DateTimeOffset? ParseTimestamp(string? text) =>
        text is not null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed)
            ? parsed
            : null;

    /// <summary>
    /// The value a parameter is given: a <see cref="Guid" /> as lowercase text, a moment as Fisher's timestamp text, a boolean as <c>0</c> or <c>1</c>, a whole number as a
    /// <see cref="long" />, a text as it is.
    /// </summary>
    /// <exception cref="ArgumentException">The value is of a kind no Fisher column holds.</exception>
    internal static object Bind(object value) =>
        value switch
        {
            Guid guid => Text(guid),
            DateTimeOffset moment => Timestamp(moment),
            DateTime moment => Timestamp(new DateTimeOffset(moment.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(moment, DateTimeKind.Utc) : moment)),
            bool flag => flag ? 1L : 0L,
            byte or sbyte or short or ushort or int or uint or long => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            string text => text,
            _ => throw new ArgumentException("A " + value.GetType().Name + " is not a value a Fisher column holds.", nameof(value)),
        };

    /// <summary>
    /// A text as the value a column of the declared type holds: a whole number for an <c>INTEGER</c> column, or <see langword="null" /> when the text is not one (nothing is stored under
    /// it); the text itself for any other. A Guid is never folded here - the caller who knows an id is a Guid passes a <see cref="Guid" />.
    /// </summary>
    /// <param name="columnType">The column's declared type, as the table declares it.</param>
    /// <param name="text">The value as a person typed it or a link carried it.</param>
    internal static object? ForColumn(string? columnType, string text) =>
        columnType is not null && columnType.Contains("INT", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long whole) ? whole : null
            : text;

    /// <summary>
    /// The alias a capped value's size is selected under: the column's name and <c>#bytes</c>. A <c>#</c> is in no name a C# member can snake-case to, so no duplicated field (a generated column the
    /// document read also selects) can be named the same and be selected twice or dropped from the extras.
    /// </summary>
    /// <param name="column">The capped column.</param>
    internal static string SizeColumn(string column) => column + "#bytes";

    /// <summary>The most rows any one read asks for.</summary>
    internal const int MaxRows = 1000;

    /// <summary>A requested page size, kept between one row and <paramref name="max" />.</summary>
    internal static int Limit(int requested, int max = MaxRows) => Math.Clamp(requested, 1, max);
}
