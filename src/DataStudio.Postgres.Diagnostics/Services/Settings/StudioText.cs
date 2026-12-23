using DataStudio.Database.Services.Settings;

namespace DataStudio.Postgres.Services.Settings;

/// <summary>
/// Every sentence the shared studio says in a module's own words that the database kit (<see cref="DatabaseText" />) does not: the refusals that name an option or a policy,
/// the prose that names a store's configuration, the remedies that are code, and the wording of the judged-table checks.
/// </summary>
/// <remarks>
/// <para>
/// <b>One per module, read through <see cref="IDiagnosticsSettings.Text" />.</b> Shared code never spells a module's options type,
/// policy or configuration itself: it reads the sentence here. The Postgres module's instance is <c>PostgresText.Instance</c> and
/// the Marten module's is built in <c>DataStudio.Marten</c>, and a host with no studio is read in the engine's own
/// (<c>PostgresText.DiagnosticsInstance</c>). No shared code falls back to one module's words: it takes the registered settings'.
/// </para>
/// <para>
/// <b>It holds only what differs.</b> A sentence that is the same in both modules but for the nouns below
/// (<see cref="DatabaseText.OptionsTypeName" />, <see cref="DatabaseText.SourceNoun" />, <see cref="DatabaseText.SourcePossessive" />, <see cref="DatabaseText.ScopePolicyName" />,
/// <see cref="DatabaseText.TenantlessScopeClause" />) is a computed member written once. A sentence that truly differs - a remedy that is a
/// <c>StoreOptions</c> line in one module and SQL in the other - is a <see langword="required" /> member each module says in its own
/// words. The actor of a sentence is Data Studio, never a module.
/// </para>
/// </remarks>
internal sealed class StudioText : DatabaseText
{
    // ---------------------------------------------------------------------------------------------------------------
    // The nouns every computed sentence is written over (the options type's name and the module's pages are DatabaseText's).

    /// <summary>
    /// What the Overview's estimated size counts (#291), in the words Storage says its own estimate in: the catalog's page counts (<c>relpages</c> of each table, times the block size) over the tables
    /// the Overview lists, so neither their indexes nor their TOAST, and only the schemas the studio browses. Storage is where the database's own size is.
    /// </summary>
    public string OverviewSizeNote { get; init; } =
        "Estimated by the catalog's page counts, over the tables listed here: their indexes and TOAST are not in it. Storage has the database's own size.";

    /// <summary>The accessible name of the button of <see cref="OverviewSizeNote" />.</summary>
    public string OverviewSizeNoteLabel { get; init; } = "About the estimated size";

    /// <summary>
    /// Whether the host has a studio, and so visitors a capability is granted to. <see langword="false" /> only for the engine's own
    /// words (a host with <c>AddPostgresDiagnostics()</c> and no studio), where there is no <c>Capabilities</c> to name and no page to
    /// point at: activity-grade evidence is returned to the host's own code when the call sets <c>IncludeActivity = true</c> (D31).
    /// </summary>
    public bool HasVisitors { get; init; } = true;

    /// <summary>
    /// The registration a host writes to configure the module, in a remedy's comment: <c>services.AddDataStudio().AddMarten(options =&gt; ...)</c>.
    /// </summary>
    public required string OptionsRegistration { get; init; }

    /// <summary>
    /// What a host that added the health check without the module calls, whole, after "Data Studio's services are not registered: call ".
    /// </summary>
    public required string HealthCheckRegistration { get; init; }

    /// <summary>
    /// What decides whether activity-grade evidence is shown, after "is": <c>shown with MartenOptions.Capabilities.ViewDatabaseActivity</c>
    /// for a visitor, and what is true of a host with no studio - the call's own switch - when there is none.
    /// </summary>
    public string ActivityShownWith =>
        HasVisitors ? "shown with " + CapabilityOption("ViewDatabaseActivity") : ActivityReturnedOnRequest;

    /// <summary><see cref="ActivityShownWith" />, said as the only thing that shows it: <c>shown only with …</c>.</summary>
    public string ActivityShownOnlyWith =>
        HasVisitors ? "shown only with " + CapabilityOption("ViewDatabaseActivity") : ActivityReturnedOnRequest;

    private const string ActivityReturnedOnRequest = "returned only when the call sets IncludeActivity = true";

    // ---------------------------------------------------------------------------------------------------------------
    // The database browser.

    // ---------------------------------------------------------------------------------------------------------------
    // The SQL console.

    /// <summary>
    /// What Query › Plan says, while <c>RunSql</c> is off, of planning a statement (issue #90): the Plan page's twin of
    /// <see cref="DatabaseText.RunSqlUnavailable" />, in one sentence with no option, capability or call in it. Pasting a plan stays on offer.
    /// </summary>
    public required string PlanUnavailable { get; init; }

    // ---------------------------------------------------------------------------------------------------------------
    // Database › Sessions.

    /// <summary>What a <c>ViewDatabaseActivity</c> that is off says.</summary>
    public string SessionsCapabilityDenial =>
        "Process ids, roles, client addresses, application names, connection times and statements need "
        + CapabilityOption("ViewDatabaseActivity") + ".";

    /// <summary>What <c>ReadOnly</c> says about session details.</summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    public string SessionsReadOnlyDenial(string readOnlyOption) =>
        ReadOnlyTurnsOff(readOnlyOption, CapabilityOption("ViewDatabaseActivity"));

    /// <summary>What the scope policy's refusal of the database's sessions says.</summary>
    public string SessionsStorePolicyDenial =>
        "Your account may not see this database's sessions. " + ScopePolicyRefused("a session belongs to no tenant");

    /// <summary>What the write policy's refusal of <c>ViewDatabaseActivity</c> says.</summary>
    public string SessionsWritePolicyDenial =>
        "Your account may not see who is using this database. " + WritePolicyRefused("ViewDatabaseActivity") + Scope(null);

    // ---------------------------------------------------------------------------------------------------------------
    // Storage.

    /// <summary>What the scope policy's refusal of the database's storage says: its sizes and growth belong to no tenant.</summary>
    public string StorageStorePolicyDenial =>
        "Your account may not see this database's storage. " + ScopePolicyRefused("a table's size belongs to no tenant");

    // ---------------------------------------------------------------------------------------------------------------
    // Statements.

    /// <summary>What a <c>ViewDatabaseActivity</c> that is off says about the Statements page.</summary>
    public string StatementsCapabilityDenial =>
        "The statements this database runs, their counters and their text, need " + CapabilityOption("ViewDatabaseActivity") + ".";

    /// <summary>What <c>ReadOnly</c> says about the Statements page.</summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    public string StatementsReadOnlyDenial(string readOnlyOption) =>
        ReadOnlyTurnsOff(readOnlyOption, CapabilityOption("ViewDatabaseActivity"));

    /// <summary>What the scope policy's refusal of the database's statements says.</summary>
    public string StatementsStorePolicyDenial =>
        "Your account may not see this database's statements. " + ScopePolicyRefused("a statement belongs to no tenant");

    /// <summary>What the write policy's refusal of <c>ViewDatabaseActivity</c> says about the Statements page.</summary>
    public string StatementsWritePolicyDenial =>
        "Your account may not see the statements this database runs. " + WritePolicyRefused("ViewDatabaseActivity") + Scope(null);

    /// <summary>
    /// What the cost meter counts and what it does not, inside the parentheses of the "studio cost" line - one meter
    /// for the Health page and the Statements page.
    /// </summary>
    public required string StudioCostCovers { get; init; }

    /// <summary>
    /// Which of the studio's reads run as <c>SqlConsoleRole</c> while it is set, and which as the source's own role - whose
    /// statements alone the Statements page reads - in a sentence after "SqlConsoleRole is x.".
    /// </summary>
    public required string StatementsStudioRoles { get; init; }

    // ---------------------------------------------------------------------------------------------------------------
    // Query and Relationships.

    // ---------------------------------------------------------------------------------------------------------------
    // Health.

    /// <summary>
    /// What C04 and C05 say of the sessions they name. A studio points at Database › Sessions, where a visitor with the capability reads
    /// their statements. A host with no studio has no such page, and these findings carry no statement: what <c>IncludeActivity</c> adds is
    /// each session's line - its process id, role, application, client, the time it connected and what it is doing - and the sentence names
    /// exactly those, which a test holds to the activity evidence of both checks.
    /// </summary>
    public string StatementsOnSessionsPage =>
        HasVisitors
            ? StatementsOnTheSessionsPage
            : "Each session's process id, role, application, client, the time it connected and what it is doing are " + ActivityReturnedOnRequest + ".";

    /// <summary>
    /// <see cref="StatementsOnSessionsPage" /> for C06, whose session lines hold what the engine knows of a lock wait instead: no connection
    /// time, but the lock a waiter waits for, its mode and the process ids that block it.
    /// </summary>
    public string LockWaitStatementsOnSessionsPage =>
        HasVisitors
            ? StatementsOnTheSessionsPage
            : "Each session's process id, role, application and client, what it is doing or waiting for (the lock and its mode) and the process ids "
              + "that block a waiter are " + ActivityReturnedOnRequest + ".";

    private string StatementsOnTheSessionsPage =>
        "The statements themselves are on Database › Sessions, behind " + CapabilityOption("ViewDatabaseActivity") + ", "
        + "masked for the schemas you may not see.";

    /// <summary>The comment above a server setting in a remedy: <c>A server setting, not a StoreOptions one</c>.</summary>
    public required string ServerSettingComment { get; init; }

    /// <summary>C08: where deadlocks usually come from.</summary>
    public required string DeadlockCause { get; init; }

    /// <summary>C08: what usually spills a sort to disk, ending without a full stop.</summary>
    public required string TempSpillCause { get; init; }

    /// <summary>C05: what a long statement usually is.</summary>
    public required string LongStatementCause { get; init; }

    /// <summary>T14: the code that keeps a transaction short.</summary>
    public required string ShortTransactionCode { get; init; }

    /// <summary>C04: the code that ends what a session began.</summary>
    public required string EndWhatYouBeginCode { get; init; }

    /// <summary>T12, T13: the judged tables, plural and capitalised for an evidence label.</summary>
    public required string JudgedTables { get; init; }

    /// <summary>T12, T13: one judged table, after "The oldest".</summary>
    public required string JudgedTable { get; init; }

    /// <summary>T12, T13: what a table not judged is.</summary>
    public string NotJudged { get; } = "not among the tables the studio judges";

    /// <summary>T12, T13: where the ages are read from.</summary>
    public required string JudgedTablesRead { get; init; }

    /// <summary>T12: the quiet note when no judged table exists.</summary>
    public required string NoJudgedTable { get; init; }

    /// <summary>T12: why a table that is not judged still matters, starting with a space.</summary>
    public required string UnjudgedOldest { get; init; }

    /// <summary>
    /// T07, T08: where a person sees which storage parameters the partitions of a Marten table differ on, said inside the
    /// parentheses after "autovacuum may be switched off for some of them".
    /// </summary>
    public required string MartenTablePartitionParameters { get; init; }

    /// <summary>
    /// T14: what a timeout the DBA sets as a backstop must also respect, starting with " - " to follow "is the DBA's
    /// backstop" - the HotCold leader's idle stretch (K08) - or empty for a module with no daemon.
    /// </summary>
    public string LeaderTimeoutClause { get; init; } = string.Empty;

    /// <summary>What a migration queued behind a VACUUM at the head of a lock chain is, in a sentence's parentheses.</summary>
    public required string MigrationBehindVacuum { get; init; }

    /// <summary>S04: the connection the posture checks name, <c>the store's data source</c>.</summary>
    public required string ConnectionSource { get; init; }

    /// <summary>S10: the writes a read-only transaction refuses, after "every": <c>SaveChanges, append and projection write</c>.</summary>
    public required string ReadOnlyWrites { get; init; }

    /// <summary>S10: that the application never asks for a read-write transaction, after "is read-only - ".</summary>
    public required string ReadOnlyNeverAsks { get; init; }

    // ---------------------------------------------------------------------------------------------------------------
    // Health: the words a shared check says of the application and its tables. Each module says them in its own words - a plain data
    // source has no store, no documents, no events and no daemon, and PostgresWordsTests evaluates every shared check to hold it to that.

    /// <summary>
    /// The title a check's status row and its findings carry in this module, by code, where it is not the check's own
    /// (<c>HealthCheckAttribute.Title</c>, which stays the docs heading): empty for a module whose titles are the attributes'.
    /// </summary>
    public IReadOnlyDictionary<string, string> CheckTitles { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The title of the check <paramref name="code" /> in this module: <see cref="CheckTitles" />' entry, or <paramref name="title" />.</summary>
    /// <param name="code">The check's code.</param>
    /// <param name="title">Its attribute's title.</param>
    public string CheckTitle(string code, string title) => CheckTitles.TryGetValue(code, out string? own) ? own : title;

    /// <summary>
    /// C01's status row when several Npgsql pools share the database's connection string, so which is the source's cannot be
    /// told.
    /// </summary>
    public required string AmbiguousPoolNotChecked { get; init; }

    /// <summary>C01: what borrows a connection from the pool, before " borrows its connection from this pool.".</summary>
    public required string PoolBorrowers { get; init; }

    /// <summary>C01's remedy: the line that raises the pool's ceiling.</summary>
    public required string PoolRemedyCode { get; init; }

    /// <summary>C01's remedy: when to raise it, and where.</summary>
    public required string PoolRemedyExplanation { get; init; }

    /// <summary>C03: who wants the next connection, in a list after "the next one is refused ... - ".</summary>
    public required string NextConnectionExamples { get; init; }

    /// <summary>C03: whose connections count, after "Connections to every database on the server count, ".</summary>
    public required string EveryDatabasesConnections { get; init; }

    /// <summary>C03's remedy: the line that lowers a process's pool ceiling.</summary>
    public required string FewerConnectionsRemedyCode { get; init; }

    /// <summary>
    /// C04: what a transaction id held open costs besides, after "once it has written it holds a transaction id" and before
    /// the full stop.
    /// </summary>
    public required string IdleTransactionIdCost { get; init; }

    /// <summary>C04: the commit an exception path skipped, after "an exception path that skipped ".</summary>
    public required string SkippedCommit { get; init; }

    /// <summary>
    /// C04's remedy: what a server-wide idle timeout also ends, starting with a space after "is the DBA's backstop." - or empty
    /// for a module with no daemon.
    /// </summary>
    public string IdleTimeoutLeaderClause { get; init; } = string.Empty;

    /// <summary>C05: what queues behind a long statement's locks, after "anything that needs a stronger lock on the same tables - ".</summary>
    public required string StrongerLockExamples { get; init; }

    /// <summary>C05's remedy: a ceiling for the application's own statements.</summary>
    public required string LongStatementRemedyCode { get; init; }

    /// <summary>C05's remedy: what the ceiling reaches, and what a slow query needs instead.</summary>
    public required string LongStatementRemedyExplanation { get; init; }

    /// <summary>
    /// C07: what a forgotten prepared transaction holds, after "holds back vacuum for the whole database " and before the full
    /// stop.
    /// </summary>
    public required string PreparedTransactionHolds { get; init; }

    /// <summary>C08: the failures an application retries, between dashes after "most often failures the application retries".</summary>
    public required string RetriedFailures { get; init; }

    /// <summary>R01: what reads a slot, in a list after "whatever consumed it - ".</summary>
    public required string ChangeDataCaptureConsumer { get; init; }

    /// <summary>R01: the writes an unread slot grows with, between dashes after "every write the server takes".</summary>
    public required string EveryWriteExamples { get; init; }

    /// <summary>R01: which databases count a server's slots, after "Slots are the server's, not this database's, so ".</summary>
    public required string EverySourceDatabase { get; init; }

    /// <summary>S02: what track_counts = off leaves behind, after "nothing is vacuumed except to stop transaction-id wraparound: ".</summary>
    public required string UnclearedDeadRows { get; init; }

    /// <summary>S02: what a lost commit means here, starting with a space - or empty.</summary>
    public string LostCommitsMeaning { get; init; } = string.Empty;

    /// <summary>S02: which rows a zeroed page takes with it, after "the rows on it are gone for good - ".</summary>
    public required string ZeroedPageRows { get; init; }

    /// <summary>
    /// S02's caveat: whose connection the settings were read on and whose sessions run with them, after "Read in pg_settings
    /// at …, ".
    /// </summary>
    public required string SettingsReadOn { get; init; }

    /// <summary>S03: what a corrupted page holds, between dashes after "the rows on that page".</summary>
    public required string PageRowsExamples { get; init; }

    /// <summary>S05: what an unencrypted connection carries, after "every statement, ".</summary>
    public required string ConnectionCarries { get; init; }

    /// <summary>
    /// T02's caveat: what a generic plan's placeholders cost an index, after "in which the statement's constants" - starting
    /// with a space or a dash.
    /// </summary>
    public required string GenericPlanPlaceholders { get; init; }

    /// <summary>T02, T23: whose statements on which tables are judged, after "No statement of ".</summary>
    public required string OwnRoleOnTables { get; init; }

    /// <summary>T02: the tables a statement names, after "most expensive statements name ".</summary>
    public required string OneOfTheTables { get; init; }

    /// <summary>T02: what a slow statement most often is, a whole sentence.</summary>
    public required string SlowStatementCause { get; init; }

    /// <summary>T02: what usually returns many rows a call, after "a read that returns this many rows each time is often ".</summary>
    public required string UnboundedRead { get; init; }

    /// <summary>T02: what a plan says when it reads none of the judged tables.</summary>
    public required string PlanReadsNoneOfTheTables { get; init; }

    /// <summary>T02: the scans a plan's summary does not name, after "and 2 scans".</summary>
    public required string UnnamedPlanScans { get; init; }

    /// <summary>T02's status row when the role has recorded no statement here yet.</summary>
    public string NothingRecorded =>
        "pg_stat_statements has recorded no statement of " + SourcePossessive + " own role in this database yet - since its last reset, "
        + "or since the extension was installed - so there is nothing to judge until the application has run.";

    /// <summary>
    /// T03: what an invalid index on a partitioned table needs instead of a rebuild of the parent's, starting with a space.
    /// </summary>
    public required string PartitionedIndexRepair { get; init; }

    /// <summary>
    /// T03: who rebuilds an invalid index no other branch of the check words - a declared one in the Marten module, a primary key
    /// in the Postgres module - starting with a space.
    /// </summary>
    public required string DeclaredIndexRebuild { get; init; }

    /// <summary>T07: what an append-only table is, between dashes after "An append-only table".</summary>
    public required string AppendOnlyExamples { get; init; }

    /// <summary>T14: the evidence label of the dead rows the judged tables hold.</summary>
    public required string HorizonDeadRowsLabel { get; init; }

    /// <summary>T14: what consumes a logical slot, between dashes after "when its consumer last confirmed".</summary>
    public required string LogicalSlotConsumers { get; init; }

    /// <summary>
    /// T15's caveat: a key column a table's own configuration adds, which need not lead - starting with ", and" - or empty.
    /// </summary>
    public string ConfiguredKeyColumnClause { get; init; } = string.Empty;

    /// <summary>T23: a judged statement, in a title: <c>store statement</c>.</summary>
    public required string JudgedStatementNoun { get; init; }

    /// <summary>T23: why the application's statements are hurt by JIT, a whole sentence.</summary>
    public required string ShortStatementsJit { get; init; }

    /// <summary>T23's remedy: the line that turns JIT off for the source's own connections.</summary>
    public required string JitRemedyCode { get; init; }

    /// <summary>T23's remedy: what it changes, and what a DBA can do instead.</summary>
    public required string JitRemedyExplanation { get; init; }

    /// <summary>
    /// The connection checks' remedies (C16, C17, S11, S12, S13): how a host changes a data source's
    /// <c>NpgsqlConnectionStringBuilder</c> in code, as a template whose <c>{statements}</c> line is replaced by the statements
    /// (<c>b.ConnectionStringBuilder.KeepAlive = 30;</c>, one per line).
    /// </summary>
    public required string DataSourceBuilderRemedy { get; init; }

    /// <summary>
    /// C16: what else the same idle timeout does to the studio's own process, starting with a space after the finding's last
    /// sentence - the HotCold leader's idle stretch (K08) - or empty for a module with no daemon.
    /// </summary>
    public string PoolIdleTimeoutLeaderClause { get; init; } = string.Empty;

    /// <summary>
    /// S13's <c>Log Parameters</c> finding: what decides whether the keyword logs anything in this module's hosts, starting with a
    /// space after the finding's last sentence - or empty for a module that knows nothing of how its host builds the logger.
    /// </summary>
    public string LogParametersLoggerClause { get; init; } = string.Empty;

    /// <summary>
    /// C18's remedy: the lines that give a process one <c>NpgsqlDataSource</c>, registered once and used wherever a connection is
    /// wanted.
    /// </summary>
    public required string SharedDataSourceRemedyCode { get; init; }

    /// <summary>C18's remedy: what sharing the data source changes, and what it does not.</summary>
    public required string SharedDataSourceRemedyExplanation { get; init; }

    /// <summary>
    /// The Health page's reason a finding behind the database gate is withheld from a visitor: what the scope policy must
    /// allow.
    /// </summary>
    public required string DatabaseGateReason { get; init; }

    /// <summary>The health export's word for one source it could not reach, before " could not be reached": <c>store</c>.</summary>
    public required string ExportSourceNoun { get; init; }

    /// <summary>What a page with nothing selected asks the visitor to pick in the header, after "Pick ": <c>a store and database</c>.</summary>
    public required string PickInTheHeader { get; init; }

    // ---------------------------------------------------------------------------------------------------------------
    // The Health page's words for the statement checks, which read pg_stat_statements: the kit's page takes them as they are.

    /// <summary>What the statement checks read, after "it", in the Health page's note that they are off for this visitor.</summary>
    public string StatementChecksReads =>
        "it reads pg_stat_statements - statements' text, and the plans of " + SourcePossessive + " own";

    /// <summary>The note beside "Run statement checks" when they have not run here recently.</summary>
    public string StatementChecksNotRun =>
        "\"Run statement checks\" reads pg_stat_statements as " + SourcePossessive + " own role and plans " + SourcePossessive
        + " most expensive statements, on demand and cached for five minutes. It has not run here recently.";

    /// <summary>The title of the "Run statement checks" button.</summary>
    public string StatementChecksTitle =>
        "Reads pg_stat_statements and plans " + SourcePossessive + " most expensive statements; cached for five minutes";

    /// <summary>The title of that button when it is off for this visitor, before what refuses it.</summary>
    public string StatementChecksRefusedTitle { get; init; } = "Reads pg_stat_statements: it ";

    /// <summary>Plan insight P04's remedy: where the index a selective sequential scan wants belongs.</summary>
    public required string PlanIndexRemedy { get; init; }

    /// <summary>Plan insight P07's remedy: what serves a pattern with a leading wildcard, and where it is declared.</summary>
    public required string PlanPatternRemedy { get; init; }
}
