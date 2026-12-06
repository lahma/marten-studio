using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The events of the projections area: daemon control (9804) and the removal of an orphaned progression row (9805 requested, 9806 refused). A rebuild is the store kit's 9207 and 9208.
/// </summary>
/// <remarks>
/// Each names the user, whose name is the host's identity's and can be shaped by a visitor, and a target or a row a circuit named before the daemon or the table had looked it up, so a site writes it
/// only through the wrapper, which escapes and bounds every value (<see cref="StudioLogValue.Cap" />) as the shared audit dispatchers do; the generated template is the <c>Raw</c> method, which only
/// the wrapper calls.
/// </remarks>
internal static partial class FisherLog
{
    [LoggerMessage(EventId = 9804, Level = LogLevel.Information, Message = "Data Studio user {User} requested daemon control {Operation} on {Target} in Fisher store {StoreKey}, database {DatabaseId}")]
    private static partial void FisherDaemonControlRequestedRaw(this ILogger logger, string user, string operation, string target, string storeKey, string databaseId);

    [LoggerMessage(EventId = 9805, Level = LogLevel.Information, Message = "Data Studio user {User} is removing the orphaned progression row {Row} from Fisher store {StoreKey}, database {DatabaseId}")]
    private static partial void FisherOrphanRemovalRequestedRaw(this ILogger logger, string user, string row, string storeKey, string databaseId);

    [LoggerMessage(EventId = 9806, Level = LogLevel.Information, Message = "Data Studio refused user {User}'s removal of the progression row {Row} from Fisher store {StoreKey}, database {DatabaseId}: {Reason}")]
    private static partial void FisherOrphanRemovalRefusedRaw(this ILogger logger, string user, string row, string storeKey, string databaseId, string reason);

    /// <summary>9804, with the user's name, the operation, its target and the scope escaped and bounded.</summary>
    /// <remarks>The target is what the circuit named: a shard an agent control was asked for is the visitor's text until the daemon has looked it up, and the line is written before it does.</remarks>
    public static void DaemonControlRequested(this ILogger logger, string user, string operation, string target, string storeKey, string databaseId)
    {
        (user, operation, target, storeKey, databaseId) = (
            StudioLogValue.Cap(user),
            StudioLogValue.Cap(operation),
            StudioLogValue.Cap(target),
            StudioLogValue.Cap(storeKey),
            StudioLogValue.Cap(databaseId));
        logger.FisherDaemonControlRequestedRaw(user, operation, target, storeKey, databaseId);
    }

    /// <summary>9805, with the user's name, the row's name and the scope escaped and bounded.</summary>
    /// <remarks>Written after the service has read the table again and found the row, immediately before Fisher's call; the name is still the circuit's.</remarks>
    public static void OrphanedProgressionRemovalRequested(this ILogger logger, string user, string row, string storeKey, string databaseId)
    {
        (user, row, storeKey, databaseId) = (StudioLogValue.Cap(user), StudioLogValue.Cap(row), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId));
        logger.FisherOrphanRemovalRequestedRaw(user, row, storeKey, databaseId);
    }

    /// <summary>9806, with the user's name, the row's name and the scope escaped and bounded.</summary>
    public static void OrphanedProgressionRemovalRefused(this ILogger logger, string user, string row, string storeKey, string databaseId, string reason)
    {
        (user, row, storeKey, databaseId, reason) = (StudioLogValue.Cap(user), StudioLogValue.Cap(row), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.CapText(reason));
        logger.FisherOrphanRemovalRefusedRaw(user, row, storeKey, databaseId, reason);
    }
}
