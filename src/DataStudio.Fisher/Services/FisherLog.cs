using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;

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
/// would otherwise repeat the line.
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

    // 9802 names the user, whose name is the host's identity's and can be shaped by a visitor, and the scope, so a site writes it only through the wrapper below, which escapes and
    // bounds both (StudioLogValue.Cap) as the shared audit dispatchers do; the generated template is the Raw method, which only the wrapper calls.

    [LoggerMessage(EventId = 9802, Level = LogLevel.Information, Message = "Data Studio user {User} applied schema changes to Fisher store {StoreKey}, database {DatabaseId}: {Summary}")]
    private static partial void FileSchemaChangeAppliedRaw(this ILogger logger, string user, string storeKey, string databaseId, string summary);

    /// <summary>9802, with the user's name and the scope escaped and bounded.</summary>
    /// <remarks>Written for every apply, whatever came of it: the summary says whether it succeeded, was cancelled or failed, and carries the SQL the apply rendered, bounded.</remarks>
    public static void SchemaChangeApplied(this ILogger logger, string user, string storeKey, string databaseId, string summary)
    {
        (user, storeKey, databaseId) = (StudioLogValue.Cap(user), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId));
        logger.FileSchemaChangeAppliedRaw(user, storeKey, databaseId, summary);
    }
}
