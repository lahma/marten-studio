using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;

namespace DataStudio.Sqlite.Services.Sources;

/// <summary>
/// What a page may say of what a host's own code threw while the studio resolved a scope - its list of databases, its handing over one: SQLite's words are withheld, because
/// they can name a path or a table no gate has been read to mask, and only its result code is said; the studio's own timeout sentence is said as it is; and anything else
/// is the host's own sentence about its own list, said escaped and bounded (<see cref="StudioLogValue.CapText" />).
/// </summary>
internal static class SqliteHostFailure
{
    /// <summary>What a page may say of <paramref name="exception" />, a host source's failure.</summary>
    public static string Words(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            SqliteException sqlite => "SQLite refused a read (" + sqlite.SqliteErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "); its own words are withheld: the paths and names they may carry could not be checked for you",
            StudioSourceTimeoutException timeout => timeout.Message,
            _ => StudioLogValue.CapText(exception.Message) ?? string.Empty,
        };
    }
}
