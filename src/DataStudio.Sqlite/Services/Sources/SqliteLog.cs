using Microsoft.Extensions.Logging;

namespace DataStudio.Sqlite.Services.Sources;

/// <summary>
/// The events only the SQLite module logs from its sources: a source that will not build, a data source it does not list and the names a host's list left out.
/// Ids 9750-9799 (the SQLite module's sources and guard block; 9700-9749 is kept for its audit and page events).
/// </summary>
/// <remarks>
/// <para>
/// Everything else the SQLite module's sources log is a shared event of <c>DatabaseLog</c> with its shared id: a source whose databases cannot be listed is 9213, throttled
/// as every studio throttles it. A source that will not build is this module's own 9750, with the template of the shared 9210: that one is declared in another module's engine, which
/// the SQLite module does not reference, and an id is declared once across <c>src/</c>.
/// </para>
/// <para>
/// The two events that can write a Warning take their level as a parameter, from <see cref="DataStudio.Database.Services.StudioLogThrottle" /> - the failure cache expires every ten
/// seconds and every polling page asks again, and the host's list is read again every minute in every circuit that looks - so a broken source is a Warning once per ten minutes and Debug in between.
/// </para>
/// </remarks>
internal static partial class SqliteLog
{
    /// <summary>
    /// A source that would not build: the application's own configuration answering, and the studio goes on serving every other source. It is logged because the studio renders it
    /// as one disabled row in a picker, which nobody is watching. The level is the caller's, from the throttle.
    /// </summary>
    [LoggerMessage(EventId = 9750, Message = "Data Studio could not resolve source {StoreKey} ({ServiceType}): {Reason}")]
    public static partial void SourceDidNotBuild(this ILogger logger, LogLevel level, string storeKey, string serviceType, string reason);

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
