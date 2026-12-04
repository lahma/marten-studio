using Microsoft.Extensions.Logging;

namespace DataStudio.Sqlite.Services.Sources;

/// <summary>
/// The events only the SQLite module logs from its sources: a data source it does not list and the names a host's list left out.
/// Ids 9750-9799 (the SQLite module's sources and guard block; 9700-9749 is kept for its audit and page events).
/// </summary>
/// <remarks>
/// <para>
/// Everything else the SQLite module's sources log is a shared event of <c>DatabaseLog</c> with its shared id: a source that will not build is 9210 and a source whose
/// databases cannot be listed is 9213, each throttled as every studio throttles it.
/// </para>
/// <para>
/// The event that can write a Warning takes its level as a parameter, from <see cref="DataStudio.Database.Services.StudioLogThrottle" /> - the host's list is read again every minute in every circuit that looks - so a list that leaves names out is a Warning once per ten minutes and Debug in between.
/// </para>
/// </remarks>
internal static partial class SqliteLog
{
    /// <summary>
    /// The container holds an unkeyed <c>DbDataSource</c> that is not a singleton, so it is not listed. Said once, at the first listing, at Information: it is the host's
    /// configuration, not a fault.
    /// </summary>
    [LoggerMessage(EventId = 9751, Level = LogLevel.Information, Message = "Data Studio does not list the application's unkeyed DbDataSource: it is registered as {Lifetime}, and only a singleton is a data source the studio browses, because resolving one per circuit would build a data source per visitor")]
    public static partial void DefaultNotListed(this ILogger logger, string lifetime);

    /// <summary>
    /// A host's database source listed names the studio left out - invalid, a duplicate, another source's, or past the cap - counted and never named. Throttled: the list is read again
    /// every minute in every circuit that looks.
    /// </summary>
    [LoggerMessage(EventId = 9752, Message = "Data Studio left {Count} of the databases source {SourceKey} listed out: {Reason}")]
    public static partial void NamesLeftOut(this ILogger logger, LogLevel level, int count, string sourceKey, string reason);
}
