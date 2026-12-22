using Microsoft.Extensions.Logging;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The events only the Fisher module logs. Ids 9800-9899 (the Fisher module's block).
/// </summary>
/// <remarks>
/// <para>
/// Everything else the module's sources log is a shared event of <c>DatabaseLog</c> with its shared id: a store that will not build is 9210 and a store whose databases cannot be listed is
/// 9213, each throttled as every studio throttles it.
/// </para>
/// <para>
/// <b>Never a connection string.</b> A file is named by its path's file name, its store and its tenant, and a failure by the type of its exception: what an exception says may carry the
/// host's own text, and a connection string is a secret (D33). Both events here are Debug: the page that lists the tenants says what it could not read, and a listing polled by every circuit
/// would otherwise repeat the line. 9802 was the schema apply's and is retired in 3.3.0: an id is never reused (<c>docs/stability.md</c>).
/// </para>
/// </remarks>
internal static partial class FisherLog
{
    /// <summary>A tenant registry's file could not be read for a listing of a store's tenants.</summary>
    [LoggerMessage(EventId = 9800, Level = LogLevel.Debug, Message = "Data Studio could not read the tenant registry of store {StoreKey} ({ExceptionType})")]
    public static partial void TenantRegistryUnreadable(this ILogger logger, string storeKey, string exceptionType);

    /// <summary>The tenant ids a file holds in its tenant columns could not be read.</summary>
    [LoggerMessage(EventId = 9801, Level = LogLevel.Debug, Message = "Data Studio could not read the tenant ids of database {DatabaseId} of store {StoreKey} ({ExceptionType})")]
    public static partial void TenantIdsUnreadable(this ILogger logger, string storeKey, string databaseId, string exceptionType);
}
