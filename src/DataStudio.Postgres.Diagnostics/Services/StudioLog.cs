using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;

namespace DataStudio.Postgres.Services;

/// <summary>
/// Every event the shared studio logs, as source-generated methods with a pinned event id.
/// </summary>
/// <remarks>
/// <para>
/// <b>One class, one template per event (2.0).</b> Event ids <c>9200-9299</c> belong to the shell's studio, and one id
/// space is shared by the events every host logs - here, in <c>StudioLog</c> and its partial files - and the events only
/// the Marten module logs, in its <c>MartenLog</c>: the schema apply (9206), projection rebuilds and daemon control
/// (9207-9209), the document round trip (9211), the daemon, tracker, projection and event-store anomalies (9212,
/// 9215-9218) and LINQ mode (9260-9264). A shared event is here, and a Marten one is in <c>MartenLog</c>; a later feature
/// adds its events in a partial file of its own (<c>StudioLog.Storage.cs</c>, <c>MartenLog.Query.cs</c>), never by
/// renumbering. Every shared template says <b>Data Studio</b> and calls a Marten store or a plain data source a
/// <b>source</b>; 1.x kept a second class in the Postgres module's words, so that an id named two
/// templates. An id, a level and a property's name are promises (<c>docs/stability.md</c>); a template's words are not. An
/// event that names an option takes its name as a property from <c>OptionName(...)</c>, as 9202 and 9230 do.
/// </para>
/// <para>
/// <b>9200-9205, 9213, 9219, 9221, 9229 and 9235-9237 are in <c>DatabaseLog</c></b> (<c>DataStudio.Database.Core</c>), where the database kit raises them:
/// the audit and the SQL console's events, tenant discovery and policy and the browser's row reads. Here: 9210 (a source that will not build),
/// 9214, 9222 (version and health-check anomalies), 9230 (the database browser's configuration notice, which names the console role, a Postgres concept), 9245-9246 (Sessions), 9250-9251 (the diagnostics API: one call, at
/// Debug, and a snapshot section it could not read; 9252-9254 are held for it), 9270 (the health export), 9280-9281
/// (the statement checks) and 9290 (platform detection), and, since 1.2, 9223-9224 (a finding's on-demand action on the
/// Health page: failed at Warning, one line per press, and refused at Debug; <c>StudioLog.HealthActions.cs</c>). Outside this class: 9300-9301 are the Postgres module's own
/// (<c>PostgresLog</c>: an unkeyed data source not listed, and database names a host source listed that were left out),
/// and 9320-9329 the Marten module's (<c>MartenLog.Deps.cs</c>: 9320, a subscription rewind Marten refused).
/// </para>
/// <para>
/// <b>9400-9519 are 0.5's pages and checks</b> (issue #8), in blocks of ten, each declared in its feature's own partial
/// file:
/// </para>
/// <list type="bullet">
/// <item>9400-9409 (the PostgreSQL version facts) are reserved and unused.</item>
/// <item>9410 is the Storage page's throttled read failure (9410-9419, <c>StudioLog.Storage.cs</c>).</item>
/// <item>9420 (Warning) is a bloat measure a visitor pressed that failed for an unexpected reason, and 9421 (Debug) one
/// refused for an expected one (9420-9429, Maintenance; 9422-9429 are free).</item>
/// <item>9430-9431 are the Replication page's: a facts section that failed, at the throttle's level, and a tablespace
/// size the visitor asked for that failed, one line per click.</item>
/// <item>9440 is the Server page's: its facts read, a section of which failed, at the throttle's level (9440-9449;
/// 9441-9449 are unassigned).</item>
/// <item>9450-9452 are the Statements page's: refused by its gate (Debug), its throttled read failure, and its first read
/// in a circuit (Information, the audit line).</item>
/// <item>9460-9489 are held for plan insights, hypothetical indexes and the Partitions page, which were cut to 0.6, and
/// are unused.</item>
/// <item>9490 is options validation's: an <c>AcceptedChecks</c> entry for a retired check, accepted and ignored, once per code
/// at Information. 9491-9499 (the index and browser lints) are reserved and unused: those checks log nothing of their own.</item>
/// <item>9500 and 9501 are Aurora's (9500-9509): the host's capacity source that threw, and Aurora's own reads that
/// failed, both throttled.</item>
/// <item>9510-9519 (the Marten module's whole-database table set) are reserved and unused.</item>
/// </list>
/// <para>
/// A value a visitor could shape reaches any of these only through <see cref="StudioLogValue" /> (AGENTS.md hard rule 5).
/// The audit and refusal events (9200-9205, 9223, 9224, 9235, 9236, 9245 and 9452) are <c>private</c> <c>…Raw</c>
/// templates that only the public dispatchers of <c>StudioLog.Dispatchers.cs</c>, <c>StudioLog.HealthActions.cs</c> and
/// <c>StudioLog.StatementsPage.cs</c> write, each escaping and bounding every value a visitor could shape; the compiler
/// keeps a site from calling a template uncapped, and <c>RefusalLogValuesTests</c> holds the dispatchers to the caps.
/// </para>
/// <para>
/// The first twelve ids (9200-9211) are the audit events
/// and were declared together from the first packet that logs any of them, so the numbers are reserved
/// rather than assigned in the order features happened to land - an operator's log query is written
/// against the number, and renumbering one later would silently change what a saved query matches.
/// </para>
/// <para>
/// <b>9212-9229 are the operational anomalies</b>, and every one of them takes its level as a parameter.
/// They are the failures that happen on a path the studio polls - the Overview, the projections screen,
/// the navigation badges, each re-read every <c>RefreshInterval</c> in every open circuit - so each is
/// logged at Warning the first time <see cref="StudioLogThrottle" /> sees its store, database and kind of
/// failure in ten minutes, and at Debug after that. A host that wants them gone filters on the id; a host
/// that wants every occurrence turns Debug on. Expected states - no daemon here, a daemon run by an
/// external system, event tables that do not exist yet - are not anomalies and have no id: they are
/// Debug lines, because they are values the page already shows (AGENTS.md hard rule 11).
/// </para>
/// <para>
/// <b>Every call of one of these takes its level from the throttle</b> -
/// <see cref="StudioLogThrottle.WarningOrDebug" />, or <see cref="StudioLogThrottle.LevelOrWarning" /> for
/// an owner a test builds without one - and never from a literal <c>LogLevel.Warning</c>, which would put
/// the site back on every poll. <c>LogLevelsTests</c> reads every call site and enforces it.
/// </para>
/// <para>
/// The in-memory Activity ring is bounded at 500 entries in one process and is gone at the next restart.
/// These are the same events on the way to whatever the application logs to, which is the only record
/// that survives a deployment.
/// </para>
/// </remarks>
internal static partial class StudioLog
{
    /// <remarks>
    /// Warning rather than Error: a store that will not build is the application's own configuration
    /// answering, and the studio goes on serving every other store. It is logged because the studio
    /// renders it as one disabled row in a picker, which nobody is watching. The level is the caller's:
    /// the registry caches a failure for ten seconds, and every polling page asks again after that, so
    /// the same broken store is a Warning once per <see cref="StudioLogThrottle.Window" /> and Debug in
    /// between.
    /// </remarks>
    [LoggerMessage(EventId = 9210, Message = "Data Studio could not resolve source {StoreKey} ({ServiceType}): {Reason}")]
    public static partial void StoreUnavailable(this ILogger logger, LogLevel level, string storeKey, string serviceType, string reason);

    // --------------------------------------------------------------------------------------------------
    // 9212-9229: operational anomalies, each at the level StudioLogThrottle chose (see the remarks above)
    // --------------------------------------------------------------------------------------------------

    /// <remarks>Logged by the Overview's store cards and by the configuration screen.</remarks>
    [LoggerMessage(EventId = 9214, Message = "Data Studio could not read the Postgres version of source {StoreKey}")]
    public static partial void PostgresVersionUnreadable(this ILogger logger, LogLevel level, Exception? exception, string storeKey);

    // 9220, a page's own failure handler that threw while a refresh was already failing, is the shell's: ShellLiveLog.cs declares it
    // once, and the database module's live-update log (DatabaseLiveLogs) writes it with the container's throttle's level.

    /// <remarks>
    /// A health check failed for a reason nobody chose: an unexpected SQLSTATE, a connection the database
    /// refused, a bug in a check. The Health page and the Overview re-check at <c>HealthInterval</c> while
    /// they are open, so the same failure comes round again; the throttle key is the check's code (or the
    /// connection, which is one failure however many checks it stops), the store, the database and the kind
    /// of failure. Expected states - a missing extension, a privilege the role lacks, a statement that ran out
    /// of its timeout - are rows the page draws and Debug lines, and never come here.
    /// </remarks>
    [LoggerMessage(EventId = 9222, Message = "Data Studio's health check {Code} could not check source {StoreKey}, database {DatabaseId}")]
    public static partial void HealthCheckFailed(this ILogger logger, LogLevel level, Exception exception, string code, string storeKey, string databaseId);

    /// <remarks>
    /// <para>
    /// Warning, once per host start, from <c>DatabaseBrowserConfigurationNotice</c>. <c>"*"</c> in
    /// <c>BrowsableSchemas</c> is a legitimate development setting, and it is also the one line that makes
    /// every table the store's own Postgres role can select from browsable - including other applications'
    /// tables in a shared database. <c>SqlConsoleRole</c> is what narrows that, as it narrows the SQL
    /// console, so the combination of the first without the second is said out loud where an operator
    /// reads the startup log rather than discovered on a screen.
    /// </para>
    /// <para>
    /// Event ids <c>9230-9234</c> belong to the database browser; <c>9231-9234</c> are unassigned.
    /// </para>
    /// </remarks>
    [LoggerMessage(EventId = 9230, Level = LogLevel.Warning, Message = "Data Studio's database browser may show every schema ({BrowsableSchemasOption} contains \"*\") and {SqlConsoleRoleOption} is not set, so it reads the catalog and rows as the source's own Postgres role: every table that role can select from is browsable by anyone granted {BrowseDatabaseOption}. Set SqlConsoleRole to a role that can read only what the browser should show.")]
    public static partial void DatabaseBrowserOpenToEverySchemaWithoutRole(this ILogger logger, string browsableSchemasOption, string sqlConsoleRoleOption, string browseDatabaseOption);

}
