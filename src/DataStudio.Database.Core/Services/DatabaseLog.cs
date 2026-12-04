using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services;

/// <summary>
/// The events every database module's shared screens and services log - the audit and refusal events, the scope's anomalies and the browser's
/// and the console's reads - as source-generated methods with a pinned event id.
/// </summary>
/// <remarks>
/// <para>
/// <b>These are the studio's events 9200-9205, 9213, 9219, 9221, 9229, 9230 and 9235-9237</b>, declared here once and written by every module: the id
/// space (<c>9200-9299</c> is the shell's studio) is shared with the engine's and the modules' own events, which sit in their own classes beside
/// this one, and no id is declared twice. An id, a level and a property's name are promises (<c>docs/stability.md</c>); a template's words are not.
/// </para>
/// <para>
/// A value a visitor could shape reaches any of these only through <see cref="StudioLogValue" /> (AGENTS.md hard rule 5). The audit and refusal events
/// (9200-9205, 9235 and 9236) are <c>private</c> <c>…Raw</c> templates that only the public dispatchers below write, each escaping and bounding every
/// value a visitor could shape; the compiler keeps a site from calling a template uncapped, and <c>RefusalLogValuesTests</c> holds the dispatchers
/// to the caps. 9204's statement, the one that ran, is kept whole up to the circuit's receive bound instead (<see cref="StudioLogValue.CapStatement" />).
/// Constants (an action's name, a capability, an option, a policy's name) go as they are.
/// </para>
/// <para>
/// <b>9213-9229 are operational anomalies</b>, and every one of them takes its level as a parameter, from <see cref="StudioLogThrottle" />: they
/// are failures on a path the studio polls, so each is logged at Warning the first time the throttle sees its source, database and kind of failure
/// in ten minutes, and at Debug after that. 9229 is Debug, on a path a visitor started and nothing polls.
/// </para>
/// </remarks>
internal static partial class DatabaseLog
{
    [LoggerMessage(EventId = 9200, Level = LogLevel.Information, Message = "Data Studio user {User} performed {Action} on {Target} in source {StoreKey}, database {DatabaseId}, tenant {TenantId}: {Outcome}")]
    private static partial void ActionPerformedRaw(this ILogger logger, string user, string action, string target, string storeKey, string databaseId, string tenantId, string outcome);

    [LoggerMessage(EventId = 9201, Level = LogLevel.Information, Message = "Data Studio user {User} attempted {Action} on {Target} in source {StoreKey}, database {DatabaseId}, tenant {TenantId} and it failed: {Reason}")]
    private static partial void ActionFailedRaw(this ILogger logger, string user, string action, string target, string storeKey, string databaseId, string tenantId, string? reason);

    /// <remarks>
    /// Warning, and it names the option: a capability refusal is a configuration answer rather than a
    /// fault, but it is also what an operator sees when a colleague reports that a button does nothing.
    /// </remarks>
    [LoggerMessage(EventId = 9202, Level = LogLevel.Warning, Message = "Data Studio user {User} was refused capability {Capability}: {Option} would have to be set")]
    private static partial void CapabilityDeniedRaw(this ILogger logger, string user, string capability, string option);

    [LoggerMessage(EventId = 9203, Level = LogLevel.Warning, Message = "Data Studio user {User} was refused source {StoreKey}, database {DatabaseId}, tenant {TenantId} by policy {Policy}")]
    private static partial void ScopeAuthorizationDeniedRaw(this ILogger logger, string user, string storeKey, string databaseId, string tenantId, string policy);

    [LoggerMessage(EventId = 9204, Level = LogLevel.Information, Message = "Data Studio user {User} ran SQL against source {StoreKey}, database {DatabaseId} in {ElapsedMilliseconds} ms returning {RowCount} rows: {Sql}")]
    private static partial void SqlExecutedRaw(this ILogger logger, string user, string storeKey, string databaseId, long elapsedMilliseconds, int rowCount, string sql);

    [LoggerMessage(EventId = 9205, Level = LogLevel.Information, Message = "Data Studio refused SQL from user {User} against source {StoreKey}, database {DatabaseId}: {Reason}. Statement: {Sql}")]
    private static partial void SqlRejectedRaw(this ILogger logger, string user, string storeKey, string databaseId, string reason, string sql);

    // --------------------------------------------------------------------------------------------------
    // 9213-9229: operational anomalies, each at the level StudioLogThrottle chose (see the remarks above)
    // --------------------------------------------------------------------------------------------------

    /// <remarks>Logged by the Overview's store cards and by the scope selector's database listing.</remarks>
    [LoggerMessage(EventId = 9213, Message = "Data Studio could not list the databases of source {StoreKey}")]
    public static partial void StoreDatabasesUnreadable(this ILogger logger, LogLevel level, Exception exception, string storeKey);

    /// <remarks>Asked whenever the header describes a scope, which is every scope change in every circuit.</remarks>
    [LoggerMessage(EventId = 9219, Message = "Data Studio could not discover the tenants of source {StoreKey}")]
    public static partial void TenantDiscoveryFailed(this ILogger logger, LogLevel level, Exception exception, string storeKey);

    /// <remarks>
    /// 9229: Debug, like 9227, on a path a visitor started (a link that names a tenant and no database) and nothing polls. The search for the
    /// tenant stopped at its bound of databases; the line names the store and the count, never the tenant.
    /// </remarks>
    [LoggerMessage(EventId = 9229, Level = LogLevel.Debug, Message = "Data Studio looked for a tenant in {Count} databases of source {StoreKey} and stopped at that bound")]
    public static partial void TenantDatabaseSearchBounded(this ILogger logger, int count, string storeKey);

    /// <remarks>
    /// Tenant discovery answered, and the host's scope policy threw while it was asked
    /// which of those tenants to list. A fault in the host's authorization handler, not in the database -
    /// which is why it is not 9219 - and asked on every scope change in every circuit, which is why it is
    /// throttled. The selector lists no tenant: a policy that could not answer has allowed nothing.
    /// </remarks>
    [LoggerMessage(EventId = 9221, Message = "Data Studio could not ask the source policy which tenants of source {StoreKey}, database {DatabaseId} to list")]
    public static partial void TenantPolicyFailed(this ILogger logger, LogLevel level, Exception exception, string storeKey, string databaseId);

    /// <remarks>
    /// <para>
    /// Warning, once per host start, from <c>DatabaseBrowserConfigurationNotice</c>. <c>"*"</c> in
    /// <c>BrowsableSchemas</c> is a legitimate development setting, and it is also the one line that makes
    /// every table the source's own database role can select from browsable - including other applications'
    /// tables in a shared database. <c>SqlConsoleRole</c> is what narrows that, as it narrows the SQL
    /// console, so the combination of the first without the second is said out loud where an operator
    /// reads the startup log rather than discovered on a screen.
    /// </para>
    /// <para>
    /// Event ids <c>9230-9234</c> belong to the database browser; <c>9231-9234</c> are unassigned.
    /// </para>
    /// </remarks>
    [LoggerMessage(EventId = 9230, Level = LogLevel.Warning, Message = "Data Studio's database browser may show every schema ({BrowsableSchemasOption} contains \"*\") and {SqlConsoleRoleOption} is not set, so it reads the catalog and rows as the source's own database role: every table that role can select from is browsable by anyone granted {BrowseDatabaseOption}. Set SqlConsoleRole to a role that can read only what the browser should show.")]
    public static partial void DatabaseBrowserOpenToEverySchemaWithoutRole(this ILogger logger, string browsableSchemasOption, string sqlConsoleRoleOption, string browseDatabaseOption);

    // --------------------------------------------------------------------------------------------------
    // 9235-9239: the database browser's row reads (DB-3)
    // --------------------------------------------------------------------------------------------------

    /// <remarks>
    /// The other half of the ring entry for opening a relation's rows, changing its filter or counting the
    /// rows a filter matches - written for every first contact under a filter and sort, whatever page it
    /// starts on, and for no page turn. The ring is
    /// readable by anyone with the read policy, so it names the relation and the sort and never a value;
    /// this line carries the filter as typed - values included - to wherever the application logs, which
    /// is the record an operator reconstructs "who looked for what" from. Information, never above: a
    /// visitor reading rows they were granted is not an anomaly.
    /// </remarks>
    [LoggerMessage(EventId = 9235, Level = LogLevel.Information, Message = "Data Studio user {User} performed {Action} on {Relation} in source {StoreKey}, database {DatabaseId} with filter {Filter} and sort {Sort}")]
    private static partial void TableRowsReadRaw(this ILogger logger, string user, string action, string relation, string storeKey, string databaseId, string filter, string sort);

    /// <remarks>
    /// The key values of a row the visitor opened, expanded a cell of, or followed the references of -
    /// values the ring never holds, for the same reason as 9235.
    /// </remarks>
    [LoggerMessage(EventId = 9236, Level = LogLevel.Information, Message = "Data Studio user {User} performed {Action} on {Relation} in source {StoreKey}, database {DatabaseId} for the row with key {Key}")]
    private static partial void TableRowOpenedRaw(this ILogger logger, string user, string action, string relation, string storeKey, string databaseId, string key);

    /// <remarks>
    /// A row read the database or the connection refused. The visitor's own statement timeout, an unrefreshed
    /// materialized view, a privilege <c>SqlConsoleRole</c> lacks, row-level security and a filter value
    /// that does not fit its column are what the page already says in words, and are Debug. Anything else
    /// - a connection failure, an unexpected SQLSTATE - is an anomaly, and a visitor who pages on through it
    /// repeats it, so the level comes from <see cref="StudioLogThrottle" />.
    /// </remarks>
    [LoggerMessage(EventId = 9237, Message = "Data Studio's {Action} on {Relation} in source {StoreKey}, database {DatabaseId} failed: {SqlState}")]
    public static partial void TableRowReadFailed(this ILogger logger, LogLevel level, Exception exception, string action, string relation, string storeKey, string databaseId, string? sqlState);

    // The dispatchers: one public method per audit and refusal event a shared site writes, in front of the event's private
    // ...Raw template. A dispatcher is the one way a site writes its event, and it takes every value a visitor could
    // have shaped - the user's name, the scope the address asked for, a target, a reason, a statement - through StudioLogValue:
    // escaped and bounded, so a refused ?store= cannot write a log line of any length or a second, forged one. 9204's statement,
    // the one that ran, is kept whole up to the circuit's receive bound instead (StudioLogValue.CapStatement). Constants (an
    // action's name, a capability, an option, a policy's name) go as they are.

    /// <summary>9200.</summary>
    public static void ActionPerformed(this ILogger logger, string user, string action, string target, string storeKey, string databaseId, string tenantId, string outcome)
    {
        (user, target, storeKey, databaseId, tenantId, outcome) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(target), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.Cap(tenantId), StudioLogValue.CapText(outcome));

        logger.ActionPerformedRaw(user, action, target, storeKey, databaseId, tenantId, outcome);
    }

    /// <summary>9201.</summary>
    public static void ActionFailed(this ILogger logger, string user, string action, string target, string storeKey, string databaseId, string tenantId, string? reason)
    {
        (user, target, storeKey, databaseId, tenantId, reason) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(target), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.Cap(tenantId), StudioLogValue.CapText(reason));

        logger.ActionFailedRaw(user, action, target, storeKey, databaseId, tenantId, reason);
    }

    /// <summary>9202.</summary>
    public static void CapabilityDenied(this ILogger logger, string user, string capability, string option)
    {
        user = StudioLogValue.Cap(user);

        logger.CapabilityDeniedRaw(user, capability, option);
    }

    /// <summary>9203.</summary>
    public static void ScopeAuthorizationDenied(this ILogger logger, string user, string storeKey, string databaseId, string tenantId, string policy)
    {
        (user, storeKey, databaseId, tenantId) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.Cap(tenantId));

        logger.ScopeAuthorizationDeniedRaw(user, storeKey, databaseId, tenantId, policy);
    }

    /// <summary>
    /// 9204: the statement that ran is escaped and kept whole up to the circuit's receive bound
    /// (<see cref="StudioLogValue.CapStatement" />), never cut at its front, so no padding keeps it out of the record.
    /// </summary>
    public static void SqlExecuted(this ILogger logger, string user, string storeKey, string databaseId, long elapsedMilliseconds, int rowCount, string sql)
    {
        (user, storeKey, databaseId, sql) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.CapStatement(sql));

        logger.SqlExecutedRaw(user, storeKey, databaseId, elapsedMilliseconds, rowCount, sql);
    }

    /// <summary>9205.</summary>
    public static void SqlRejected(this ILogger logger, string user, string storeKey, string databaseId, string reason, string sql)
    {
        (user, storeKey, databaseId, reason, sql) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.CapText(reason), StudioLogValue.CapText(sql));

        logger.SqlRejectedRaw(user, storeKey, databaseId, reason, sql);
    }

    /// <summary>9235.</summary>
    public static void TableRowsRead(this ILogger logger, string user, string action, string relation, string storeKey, string databaseId, string filter, string sort)
    {
        (user, relation, storeKey, databaseId, filter, sort) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(relation), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.CapText(filter), StudioLogValue.CapText(sort));

        logger.TableRowsReadRaw(user, action, relation, storeKey, databaseId, filter, sort);
    }

    /// <summary>9236.</summary>
    public static void TableRowOpened(this ILogger logger, string user, string action, string relation, string storeKey, string databaseId, string key)
    {
        (user, relation, storeKey, databaseId, key) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(relation), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.CapText(key));

        logger.TableRowOpenedRaw(user, action, relation, storeKey, databaseId, key);
    }
}
