using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;

namespace DataStudio.Fisher.Services;

/// <summary>The Tenants page's log event. Id 9807 (the Fisher module's block, 9800-9899).</summary>
internal static partial class FisherLog
{
    // 9807 names the user, whose name is the host's identity's and can be shaped by a visitor, and the scope, so a site writes it only through the wrapper below, which escapes and bounds
    // both (StudioLogValue.Cap); the generated template is the Raw method, which only the wrapper calls.

    [LoggerMessage(EventId = 9807, Level = LogLevel.Information, Message = "Data Studio user {User} read the per-tenant volumes of {Tenants} tenants in Fisher store {StoreKey}, database {DatabaseId}")]
    private static partial void TenantVolumesReadRaw(this ILogger logger, string user, int tenants, string storeKey, string databaseId);

    /// <summary>9807, with the user's name and the scope escaped and bounded.</summary>
    /// <remarks>
    /// The Tenants overview's audit, the first read in a circuit of a database's volumes (hard rule 5, a read authorized like a write under <c>BrowseDatabase</c>). It carries a count and the
    /// scope, never a tenant's id: the ring entry says the same.
    /// </remarks>
    public static void TenantVolumesRead(this ILogger logger, string user, int tenants, string storeKey, string databaseId)
    {
        (user, storeKey, databaseId) = (StudioLogValue.Cap(user), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId));
        logger.TenantVolumesReadRaw(user, tenants, storeKey, databaseId);
    }
}
