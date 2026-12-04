using Microsoft.Extensions.Logging;

namespace DataStudio.Sqlite.Services.Sources;

/// <summary>
/// What the SQLite module's source provider logs, at Debug: a source that will not build and a host's list that cannot be read are drawn on the page, as a disabled row and a
/// refusal, and nothing here is wrong with the studio; names left out of a host's list are counted.
/// </summary>
/// <remarks>
/// <b>Debug, and no id, for now.</b> The event ids are the orchestrator's to allocate and the packet leaves them open; a <c>[LoggerMessage]</c> without one is refused by the log convention
/// scans, and a site above Debug must be classified in <c>LogLevelsTests</c>'s roster and take its level from the throttle. So these are direct Debug calls until the
/// ids and levels are allocated. The first two have the studio's shared templates (declared once in another module's engine today as 9210 and 9213, which
/// <c>Every_event_id_is_declared_exactly_once_across_src</c> would refuse a second time), so they are to move to <c>DataStudio.Database.Core</c> and these two methods to go.
/// </remarks>
internal static class SqliteLog
{
    /// <summary>A source that would not build: the application's own configuration answering.</summary>
    public static void SourceDidNotBuild(this ILogger logger, string storeKey, string serviceType, string reason)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug("Data Studio could not resolve source {StoreKey} ({ServiceType}): {Reason}", storeKey, serviceType, reason);
        }
    }

    /// <summary>A host's database list that could not be read.</summary>
    public static void DatabaseListUnreadable(this ILogger logger, Exception exception, string storeKey)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(exception, "Data Studio could not list the databases of source {StoreKey}", storeKey);
        }
    }

    /// <summary>
    /// The container holds an unkeyed <c>DbDataSource</c> that is not a singleton, so it is not listed: the host's configuration, not a fault.
    /// </summary>
    public static void DefaultNotListed(this ILogger logger, string lifetime)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(
                "Data Studio does not list the application's unkeyed DbDataSource: it is registered as {Lifetime}, and only a singleton is a data source the studio browses, because resolving one per circuit would build a data source per visitor",
                lifetime);
        }
    }

    /// <summary>
    /// A host's database source listed names the studio left out - invalid, a duplicate, another source's, or past the cap - counted and never named.
    /// </summary>
    public static void NamesLeftOut(this ILogger logger, int count, string sourceKey, string reason)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug("Data Studio left {Count} of the databases source {SourceKey} listed out: {Reason}", count, sourceKey, reason);
        }
    }
}
