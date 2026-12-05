using DataStudio.Database.Services;

using Microsoft.Extensions.Logging;

namespace DataStudio.StoreKit.Services;

/// <summary>
/// The events the store kit's own services log, in the studio's one id space (<c>9200-9299</c>): the start and the end of a projection rebuild, which the kit's operation tracker writes for every
/// store module.
/// </summary>
/// <remarks>
/// Moved out of the Marten module's <c>MartenLog</c> with its id, level, template and property names unchanged (as <c>DatabaseLog</c> was moved out of the shared class before it): an id is declared
/// once. Every other event of a store module is logged by that module's own services.
/// </remarks>
internal static partial class StoreLog
{
    [LoggerMessage(EventId = 9207, Level = LogLevel.Information, Message = "Data Studio user {User} started a rebuild of projection {Projection} in store {StoreKey}, database {DatabaseId}")]
    public static partial void ProjectionRebuildStartedRaw(this ILogger logger, string user, string projection, string storeKey, string databaseId);

    /// <summary>9207, with the user's name, the projection and the scope escaped and bounded.</summary>
    public static void ProjectionRebuildStarted(this ILogger logger, string user, string projection, string storeKey, string databaseId)
    {
        (user, projection, storeKey, databaseId) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(projection), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId));
        logger.ProjectionRebuildStartedRaw(user, projection, storeKey, databaseId);
    }

    [LoggerMessage(EventId = 9208, Level = LogLevel.Information, Message = "Rebuild of projection {Projection} in store {StoreKey}, database {DatabaseId} finished after {ElapsedMilliseconds} ms: {Outcome}")]
    public static partial void ProjectionRebuildFinished(this ILogger logger, string projection, string storeKey, string databaseId, long elapsedMilliseconds, string outcome);
}
