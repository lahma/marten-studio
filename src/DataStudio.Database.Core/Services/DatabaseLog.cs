using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services;

/// <summary>
/// The events every database module's shared screens and services log - the audit and refusal events, the scope's anomalies and the browser's
/// and the console's reads - as source-generated methods with a pinned event id.
/// </summary>
/// <remarks>
/// <para>
/// <b>These are the studio's events 9200-9205, 9210, 9213, 9219, 9221, 9222, 9229, 9231, 9232 and 9235-9239</b>, declared here once and written by every module: the id
/// space (<c>9200-9299</c> is the shell's studio) is shared with the engine's and the modules' own events, which sit in their own classes beside
/// this one, and no id is declared twice. An id, a level and a property's name are promises (<c>docs/stability.md</c>); a template's words are not.
/// </para>
/// <para>
/// A value a visitor could shape reaches any of these only through <see cref="StudioLogValue" /> (AGENTS.md hard rule 5). The audit and refusal events
/// (9200-9205, 9232, 9235 and 9236) are <c>private</c> <c>…Raw</c> templates that only the public dispatchers below write, each escaping and bounding every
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
    /// <summary>What 9232 says for a refusal that names no capability.</summary>
    private const string NoCapability = "(none)";

    // The ids of the four events that a sentence points a reader at. An attribute below writes its own as a number, which the event scans read.

    /// <summary>9210: a source that would not build.</summary>
    public const int StoreUnavailableEvent = 9210;

    /// <summary>9213: a source whose databases could not be listed.</summary>
    public const int StoreDatabasesUnreadableEvent = 9213;

    /// <summary>9219: a scope that could not be completed: its tenants, or the database a host was asked to hand over.</summary>
    public const int TenantDiscoveryFailedEvent = 9219;

    /// <summary>9201: an action that ran, or was attempted, and failed.</summary>
    public const int ActionFailedEvent = 9201;

    /// <summary>9222: a health check that failed for a reason nobody chose.</summary>
    public const int HealthCheckFailedEvent = 9222;

    /// <summary>9237: a row read of the database browser that failed.</summary>
    public const int TableRowReadFailedEvent = 9237;

    /// <summary>9238: a page that failed for a reason nobody chose.</summary>
    public const int PageFailedEvent = 9238;

    /// <summary>9239: a service that failed for a reason nobody chose, where no other event says it.</summary>
    public const int ServiceFailedEvent = 9239;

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

    /// <remarks>
    /// 9232: the studio's own guard said no before the operation ran - a capability that is off, a policy that refused, or a rule of the studio's own that
    /// refuses an input - where 9201 is an operation that ran, or was attempted, and failed. At the level 9201 has. <c>{Capability}</c> is the capability the
    /// refusal names, or <c>(none)</c> when it names none; it is a constant, never a visitor's text.
    /// </remarks>
    [LoggerMessage(EventId = 9232, Level = LogLevel.Information, Message = "Data Studio user {User} attempted {Action} on {Target} in source {StoreKey}, database {DatabaseId}, tenant {TenantId} and was refused by the studio's own guard (capability {Capability}): {Reason}")]
    private static partial void ActionRefusedRaw(this ILogger logger, string user, string action, string target, string storeKey, string databaseId, string tenantId, string capability, string? reason);

    /// <remarks>
    /// Warning rather than Error: a store that will not build is the application's own configuration
    /// answering, and the studio goes on serving every other store. It is logged because the studio
    /// renders it as one disabled row in a picker, which nobody is watching. The level is the caller's:
    /// the registry caches a failure for ten seconds, and every polling page asks again after that, so
    /// the same broken store is a Warning once per <see cref="StudioLogThrottle.Window" /> and Debug in
    /// between. The reason is the exception's own words, which no page shows
    /// (<see cref="Sources.StudioSourceRefusedException.ShownReason" />).
    /// </remarks>
    [LoggerMessage(EventId = 9210, Message = "Data Studio could not resolve source {StoreKey} ({ServiceType}): {Reason}")]
    public static partial void StoreUnavailable(this ILogger logger, LogLevel level, string storeKey, string serviceType, string reason);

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
    /// 9222: a health check failed for a reason nobody chose: an answer of the database nobody expected, a connection
    /// it refused, a bug in a check. The Health page and the Overview re-check at <c>HealthInterval</c> while
    /// they are open, so the same failure comes round again; the throttle key is the check's code (or the
    /// connection, which is one failure however many checks it stops), the store, the database and the kind
    /// of failure. Expected states - a missing extension, a privilege the role lacks, a statement that ran out
    /// of its timeout - are rows the page draws and Debug lines, and never come here.
    /// </remarks>
    [LoggerMessage(EventId = 9222, Message = "Data Studio's health check {Code} could not check source {StoreKey}, database {DatabaseId}")]
    public static partial void HealthCheckFailed(this ILogger logger, LogLevel level, Exception exception, string code, string storeKey, string databaseId);

    /// <remarks>
    /// 9231: the host's source policy or write policy (or what it asks - the authentication state, the authorization service) threw
    /// while the studio asked it about <em>one</em> scope, as the gate, every data call and each entry of a listing do - the entry is then dropped;
    /// 9221 is the same fault when the question was the scope selector's tenant listing, which is all or nothing. The request is treated as not authorized: a policy that could not answer has allowed nothing. It is asked on
    /// every scope change and every data call in every circuit, so it is throttled - but not like 9221: the scope is the one the visitor
    /// addressed, asked about before any registration is found, so what they named is theirs to shape and is <em>not</em> part of the key.
    /// Warning once per window per policy and kind of failure, whatever store or database was named, Debug after.
    /// <c>{Policy}</c> is <c>source</c> or <c>write</c>, the policy that was asked; the line names no tenant, user or capability, which a
    /// visitor could shape, and the store and database it names - the visitor's spelling - reach it only through <see cref="StudioLogValue" />
    /// (AGENTS.md hard rule 5).
    /// </remarks>
    [LoggerMessage(EventId = 9231, Message = "Data Studio could not ask the {Policy} policy about source {StoreKey}, database {DatabaseId}: the request is treated as not authorized")]
    public static partial void ScopePolicyFailed(this ILogger logger, LogLevel level, Exception exception, string policy, string? storeKey, string? databaseId);

    // --------------------------------------------------------------------------------------------------
    // 9235-9237: the database browser's row reads (DB-3)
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

    // --------------------------------------------------------------------------------------------------
    // 9238 and 9239: what a page, or a service, caught without knowing what threw it
    // --------------------------------------------------------------------------------------------------

    /// <remarks>
    /// A page caught what the service it asked did not answer as a value: the host's code, the store's library or the driver threw, or the studio has a bug. The page says the
    /// exception's type or the database's code and this event, never its words, which can hold a connection string. A page that refreshes repeats it, so the level comes from
    /// <see cref="StudioLogThrottle" />, per page and kind of failure. <c>{Page}</c> is the component's name, a constant.
    /// </remarks>
    [LoggerMessage(EventId = 9238, Message = "Data Studio's page {Page} could not do what it was asked for")]
    public static partial void PageFailed(this ILogger logger, LogLevel level, Exception exception, string page);

    /// <remarks>
    /// A service caught what it did not expect and answers with a sentence instead of throwing, so no page logs it (9238), and no event of the service's own says it. The sentence has the
    /// exception's type or the database's code and this event (<see cref="StudioHostFailure.LoggedWords" />). A page that refreshes repeats it, so the level comes from
    /// <see cref="StudioLogThrottle" />, per action, source, database and kind of failure. The source and the database are as the scope names them, and
    /// <c>{Action}</c> can hold a collection's alias: the visitor may have spelled any of them, so they reach the line through <see cref="StudioLogValue" /> only (AGENTS.md hard rule 5).
    /// </remarks>
    [LoggerMessage(EventId = 9239, Message = "Data Studio could not {Action} in source {StoreKey}, database {DatabaseId}")]
    public static partial void ServiceFailed(this ILogger logger, LogLevel level, Exception exception, string action, string? storeKey, string? databaseId);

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

    /// <summary>9232.</summary>
    public static void ActionRefused(this ILogger logger, string user, string action, string target, string storeKey, string databaseId, string tenantId, string? capability, string? reason)
    {
        (user, target, storeKey, databaseId, tenantId, reason) =
            (StudioLogValue.Cap(user), StudioLogValue.Cap(target), StudioLogValue.Cap(storeKey), StudioLogValue.Cap(databaseId), StudioLogValue.Cap(tenantId), StudioLogValue.CapText(reason));

        logger.ActionRefusedRaw(user, action, target, storeKey, databaseId, tenantId, capability ?? NoCapability, reason);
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
