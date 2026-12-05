using Microsoft.Extensions.Logging;

namespace DataStudio.StoreKit.Services;

/// <summary>
/// The events the store kit's own services log, in the studio's one id space (<c>9200-9299</c>): so far one, the end of a projection rebuild, which the kit's operation tracker writes for every
/// store module.
/// </summary>
/// <remarks>
/// Moved out of the Marten module's <c>MartenLog</c> with its id, level, template and property names unchanged (as <c>DatabaseLog</c> was moved out of the shared class before it): an id is declared
/// once. Every other event of a store module is logged by that module's own services.
/// </remarks>
internal static partial class StoreLog
{
    [LoggerMessage(EventId = 9208, Level = LogLevel.Information, Message = "Rebuild of projection {Projection} in store {StoreKey}, database {DatabaseId} finished after {ElapsedMilliseconds} ms: {Outcome}")]
    public static partial void ProjectionRebuildFinished(this ILogger logger, string projection, string storeKey, string databaseId, long elapsedMilliseconds, string outcome);
}
