using DataStudio.Database.Services.Settings;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>
/// The Postgres module's words for every sentence the shared studio says in a module's own (<see cref="StudioText" />): its
/// options type, its policies, a data source rather than a store, and remedies that are SQL or a server setting rather
/// than a <c>StoreOptions</c> line.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a plain data source is.</b> One database, registered by the application; its own schemas are the ones
/// <c>PostgresOptions.BrowsableSchemas</c> names exactly, whose structure is shown to anyone the source policy
/// admits, and every row needs <c>BrowseDatabase</c>, and every definition <c>ViewDefinitions</c> or <c>BrowseDatabase</c>,
/// each with the write policy (D27, design PS10). Nothing in
/// it is anybody's store, except what the <c>mt_</c> rule calls Marten's - whose rows are never read here, in either
/// module, and which <see cref="DataStudio.Database.Services.Settings.DatabaseText.StoreNotice" /> points at the Marten pages for.
/// </para>
/// <para>
/// <b>Never a Marten word but the two that name Marten on purpose.</b> <c>PostgresWordsTests</c> holds every
/// sentence here to that: none says <c>MartenOptions</c>, <c>StoreOptions</c>, "store" or a session API; only
/// the <c>mt_</c> notices name Marten and its pages, and only the one about a Marten table's partitions
/// (<see cref="StudioText.MartenTablePartitionParameters" />) names the store whose <c>StoreOptions</c> declare it.
/// </para>
/// </remarks>
internal static class PostgresText
{
    /// <summary>The options type's name, as a host's registration spells it.</summary>
    public const string OptionsTypeName = "PostgresOptions";

    /// <summary>The options type a host with no studio configures: the engine's own.</summary>
    public const string DiagnosticsOptionsTypeName = "PostgresDiagnosticsOptions";

    /// <summary>The Postgres module's words.</summary>
    public static StudioText Instance { get; } = Build(OptionsTypeName, hasVisitors: true);

    /// <summary>
    /// The engine's own words, for a host that registered <c>AddPostgresDiagnostics()</c> and no studio: it has no
    /// <c>PostgresOptions</c>, no <c>Capabilities</c> and no visitor to grant one to, so every sentence composed over the options type
    /// names its option on <c>PostgresDiagnosticsOptions</c>, and what a studio shows a visitor with
    /// <c>Capabilities.ViewDatabaseActivity</c> is said to be returned only when the call sets <c>IncludeActivity = true</c> (D31).
    /// Every other word is <see cref="Instance" />'s, and a studio's host never meets this instance.
    /// </summary>
    public static StudioText DiagnosticsInstance { get; } = Build(DiagnosticsOptionsTypeName, hasVisitors: false);

    private static StudioText Build(string optionsTypeName, bool hasVisitors) => new()
    {
        OptionsTypeName = optionsTypeName,
        HasVisitors = hasVisitors,
        ModulePages = "the Postgres pages",
        SourceNoun = "data source",
        SourcePossessive = "the data source's",
        ScopePolicyName = "SourceAuthorizationPolicy",
        ScopePolicyNoun = "source",
        TenantlessScopeClause = string.Empty,
        OptionsRegistration = "services.AddDataStudio().AddPostgres(options => ...)",
        HealthCheckRegistration =
            "services.AddPostgresDiagnostics() or services.AddDataStudio().AddPostgres() as well as AddHealthChecks().AddPostgresDiagnostics()",
        ScopeDeniedEntry = "Not authorized for this data source or database.",
        FindHint = "An exact table or view name, a statement's queryid or a page",
        HostRefusedReadLead = "Postgres refused a read",
        EstimatedRowsTitle = "Estimated from pg_class.reltuples, not counted (D8)",
        EstimatedRowsBadgeTitle = "Estimated from pg_class.reltuples",
        EstimatedSizeTitle = "Estimated from pg_class.relpages",
        RelationshipCountSource = "pg_class",
        VirtualGeneratedColumnTitle = "A virtual generated column (PostgreSQL 18): computed from the others when it is read, and not stored",
        IndexStatisticsNote =
            "Sizes are estimates as of the last VACUUM, ANALYZE or build. Scans count since the database's statistics were last reset; Storage says when. Last scan needs PostgreSQL 16.",
        TemporalKeyTitle =
            "WITHOUT OVERLAPS (PostgreSQL 18): a temporal key. Its last column is a range, and two rows with the same other "
            + "columns may not have overlapping ranges. Postgres backs it with a GiST index.",
        TemporalForeignKeyTitle =
            "PERIOD (PostgreSQL 18): a temporal foreign key. Its last column is a range, and the referenced table must cover that "
            + "whole range, by one row or several, for the same other columns.",
        HiddenDependencyDenial =
            "This view reads a table the host hides from the studio, so its rows and its query are not shown.",
        ForeignDescendantDenial =
            "One of its partitions (or inheritance children) is a foreign table: reading its rows would reach the " +
            "remote server, so they are never read.",
        ForeignViewDenial =
            "This view reads a foreign table - directly, or through a partition or an inheritance child of a table " +
            "it reads - so reading its rows would reach the remote server, and they are never read.",
        OpaqueWithheldDenial =
            "This view calls a function whose body the studio cannot follow (PL/pgSQL, or SQL in a string), and " +
            "there are schemas the studio's Postgres role can read that you cannot see here: the function could " +
            "read them, so its rows are not shown. A function with a SQL-standard body (BEGIN ATOMIC or RETURN) " +
            "is followed instead.",
        UndeclaredDocumentDenial =
            "This view reads a table the studio cannot place yet, and the host hides some tables from the studio, " +
            "so the studio cannot tell whether this one is hidden.",
        OtherStorePolicyDenial =
            "It belongs to another data source, and the source policy (PostgresOptions.SourceAuthorizationPolicy) " +
            "refused your account that data source.",
        OtherStoreWritePolicyDenial =
            "It belongs to another data source, and the write policy (PostgresOptions.WriteAuthorizationPolicy, " +
            "or SourceAuthorizationPolicy when no write policy is set) refused BrowseDatabase for that data source.",
        StoreDocumentRowsDenial = "A document table that a store owns is read through that store's own screens, never raw.",
        StoreEventStoreRowsDenial =
            "The event store's tables are browsed in Streams, the Feed and Projections, where tenancy " +
            "and archiving apply - never raw.",
        StoreInfrastructureRowsDenial =
            "Marten's own bookkeeping (every mt_ object, mt_tenant_databases' connection strings " +
            "included) is never browsed raw.",
        HiddenTableNamedDenial = "Its definition names a table the host hides from the studio, so it is not shown.",
        ForeignKeyUncoveredTitle =
            "No valid index on the pointing table - unconditional, or partial only on IS NOT NULL of the key's columns, and in each "
            + "column's own collation - leads with the key's columns, so every delete from the table it references - and every "
            + "update of that table's key - reads the whole pointing table to find the rows that point at it. A key whose lookup "
            + "casts its column, such as an integer column pointing at numeric, can use no index on that column. Postgres indexes a "
            + "primary key and a unique constraint by itself, never a foreign key. Health's T15 says so once the table is 8 MiB.",
        OutboundStoreDocumentReason = "A document of another store: open it in that store's own screens.",
        InboundStoreDocumentReason = "A document table of another store: its rows are read through that store's own screens.",
        RowNamedByUnvalidatedKeyMissing =
            "The row it names does not exist: this foreign key is NOT VALID, so rows older than it were never checked.",
        UnsortableColumnClause = "which has no ordering (no default btree operator class)",
        UncomparableColumnClause = "which has no ordering Postgres can compare with (no default btree operator class)",
        AggregateHasNoBody = "An aggregate has no body Postgres will print: pg_get_functiondef refuses aggregates (42809).",
        StoreOwnObjects = "Marten's own objects",
        StoreName = "Marten",
        EngineName = "Postgres",
        FindNamesScopeLikeThePickers = true,
        NamedSchemasAreOwn = true,
        ConfigurationDeclaresTables = false,
        StructureStillShownByPolicy =
            "The structure of the schemas " + optionsTypeName + ".BrowsableSchemas names is still shown in the database browser - tables, columns, keys "
            + "and indexes; rows, definitions and other schemas are not.",

        BrowseCapabilityDenial =
            "The rows of every object here, and everything in the schemas PostgresOptions.BrowsableSchemas admits only "
            + "through \"*\", need PostgresOptions.Capabilities.BrowseDatabase.",
        DefinitionCapabilityDenial =
            "The definitions of the objects here need PostgresOptions.Capabilities.ViewDefinitions, for the schemas "
            + "PostgresOptions.BrowsableSchemas names exactly, or PostgresOptions.Capabilities.BrowseDatabase.",
        BrowseEmptyListDenial =
            "PostgresOptions.BrowsableSchemas is empty, so no schema is browsable. List the schema names, or \"*\".",
        StoreDependencyDenial =
            "This view reads one of Marten's own tables - a document or event table, or Marten's bookkeeping - whose rows are "
            + "never read here: browse them on the Marten pages, where the store's tenancy and visibility rules apply.",
        OwnSchemaFlag = null,
        OwnSchemaFlagTitle = null,
        StoreInternalTitle =
            "Named like Marten's own (mt_): a Marten store's document, event or bookkeeping object. Its rows are never read "
            + "here; browse them on the Marten pages.",
        StoreNotice =
            "This database holds a Marten store; browse its documents on the Marten pages, where its tenancy and visibility "
            + "rules apply.",
        // With no store on top, "not a store's" would name an absence. "application" would claim too much: a schema only the wildcard admits may be another application's, and Storage
        // says "other" of its tables. The filter's side holds the recognised libraries' objects too and keeps the kit's label.
        OwnerNotAStore = "no known library",
        OwnerFilterStoreTitle =
            "Only what is named like Marten's own (mt_): a Marten store's objects, whose rows are read on the Marten pages",
        OwnerFilterOtherTitle = "Everything not named like Marten's own: this application's objects, and other libraries'. " + DatabaseText.OwnerJudgedOnStorage,
        RunSqlUnavailable = "Running SQL is not available here.",
        ConsoleNote =
            "One statement at a time, inside `BEGIN; SET TRANSACTION READ ONLY` with a statement timeout, and the transaction is always rolled back. "
            + "The row cap stops the reader; no `limit` is ever appended to what you typed. "
            + "Explain plans the statement and draws the plan; Explain analyze runs it, in the same read-only transaction, and draws what it did.",
        ExplainTitle = "Plans the statement with EXPLAIN (FORMAT JSON) and draws the plan. Nothing runs.",
        FailureCodeTitle = "SQLSTATE",
        ConsoleNoNotices = "Postgres raised no notices.",
        ConsoleNoPlan =
            "Explain or Explain analyze draws this statement's plan here - as does an EXPLAIN you type with FORMAT JSON among its options.",
        ConsolePlannedStatus = "Planned in {0}; nothing ran.",
        ConsoleAnalyzedStatus = "Ran under EXPLAIN ANALYZE in {0}, and rolled back.",
        ConsoleAlreadyExplain =
            "This statement is an EXPLAIN already. Run sends it as it is - with FORMAT JSON among its options it is drawn as a "
            + "plan - and the Explain buttons explain a statement that is not one.",
        ConsolePlanTooLarge = "This plan is larger than the studio draws.",
        ConsolePlanNotATree = "This plan's lines do not form a tree, so it cannot be drawn.",
        PlanUnavailable = "Planning a statement is not available here.",

        StudioCostCovers =
            "health checks, the SQL console, the database browser, Sessions, Maintenance, Storage, Replication, Server and the "
            + "relationship reads",
        StatementsStudioRoles =
            "Every read the studio makes here but these reads of pg_stat_statements runs as it - the health checks, the SQL "
            + "console, the database browser, Sessions, the Maintenance, Storage, Replication and Server pages and the "
            + "Relationships graph - and this page lists none of their statements. These reads run as the data source's own "
            + "role, and are among the statements above when they rank among the ones kept.",

        ExamplesIntro = "Catalog reads that run against any database. Click one to load it.",
        ExamplesEmpty = "There is no example to offer.",
        RelationshipTableKey = "A foreign key - enforced by Postgres.",
        RelationshipTableCaption =
            "Every foreign key between the tables on the diagram, with the end that points, the end pointed at, the columns, "
            + "whether the database has the constraint, and what a delete does.",
        RelationshipIsolatedLabel = "Tables with no foreign key",
        RelationshipUnmatchedNote =
            "These foreign keys have an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipUnplacedTarget = "It points at a table this studio does not draw.",
        RelationshipUnplacedSource = "It is on a table this studio does not draw.",
        RelationshipNeighbourhoodUnmatched = "an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipTablesUnavailable = "No table is drawn:",

        ServerSettingComment = "A server setting",
        DeadlockCause =
            "They come from two transactions taking the same rows in different orders: two code paths updating the same rows "
            + "in a different order, or a batch job and a request writing the same rows.",
        TempSpillCause = "It is usually an ORDER BY no index covers, or a large aggregation",
        LongStatementCause =
            "It is most often a query over a large table with no index for its filter, a batch job, or a report somebody "
            + "started by hand.",
        ShortTransactionCode =
            """
            // Keep transactions short, and end what you begin:
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            // ... work ...
            await transaction.CommitAsync(cancellationToken);
            """,
        EndWhatYouBeginCode =
            """
            // Dispose every connection and transaction on every path, and end what it began:
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            // ... work ...
            await transaction.CommitAsync(cancellationToken);
            """,
        JudgedTables = "Tables in the browsable schemas",
        JudgedTable = "table in the browsable schemas",
        JudgedTablesRead = "the tables in the browsable schemas",
        NoJudgedTable = "No table exists in the browsable schemas yet.",
        UnjudgedOldest =
            " The oldest table in this database is not one the studio judges - in a schema " + optionsTypeName + ".BrowsableSchemas "
            + "does not admit, or beyond the largest tables a sweep reads - and wraparound protection counts every table in the "
            + "database, so it holds the whole database back as surely as one of these would.",
        MartenTablePartitionParameters =
            "each partition's pg_class.reloptions says which; the Marten pages' Schema screen, over the store whose StoreOptions "
            + "declare this table, shows which parameters the partitions differ on",
        MigrationBehindVacuum = "a migration queued behind it (an ALTER TABLE, from whatever tool runs the host's migrations)",
        ConnectionSource = "the data source",
        ReadOnlyWrites = "write the application makes",
        ReadOnlyNeverAsks = "and most data access never asks",

        // The two checks whose titles name a store: S02, whose docs heading says what it guards in the Marten module's words, and
        // S10. The docs heading stays the attribute's, so the "Docs" link still finds its anchor.
        CheckTitles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["S02"] = "Settings that blind or endanger the database",
            ["S10"] = "Connections cannot write",
        },
        AmbiguousPoolNotChecked =
            "More than one Npgsql pool in this process reports under the name of this data source's pool - its connection string, or "
            + "on Npgsql 11 its Application Name. They are a second data source built from the same connection string, "
            + "NpgsqlConnections opened with it, or on Npgsql 11 a data source of another database with the same Application "
            + "Name, and Npgsql reports each under that same name. "
            + "Their numbers differ, so which pool is this data source's cannot be told, and the pool is not judged; naming the "
            + "other data source (NpgsqlDataSourceBuilder.Name), or giving its connections an Application Name of their own, "
            + "tells them apart.",
        PoolBorrowers = "Every command this process sends through the data source",
        PoolRemedyCode =
            """
            // The ceiling, in the connection string the data source is built from (Npgsql's default is 100):
            Maximum Pool Size=200
            """,
        PoolRemedyExplanation =
            "Raise it only when the server has the headroom (C03), and after ruling out connections held too long: dispose "
            + "every connection and transaction on every path (await using), and keep transactions short.",
        NextConnectionExamples = "a pool that wants to grow, a deployment's new instance, a scheduled job's next connection",
        EveryDatabasesConnections = "this application's and everybody else's",
        FewerConnectionsRemedyCode =
            """
            // Fewer connections per process, in the connection string each data source is built from:
            Maximum Pool Size=50
            """,
        IdleTransactionIdCost = ", which holds vacuum back as well, snapshot or not",
        SkippedCommit = "its commit",
        StrongerLockExamples = "a migration's ALTER TABLE, a TRUNCATE",
        LongStatementRemedyCode =
            """
            // A ceiling for the application's own statements, in seconds, in the connection string the data source is built
            // from (Npgsql's default is 30):
            Command Timeout=60
            """,
        LongStatementRemedyExplanation =
            "Command Timeout bounds what the application sends through this data source; it does not reach another "
            + "application's statements. A query over a large table with no index for its filter needs that index, in the "
            + "application's own migrations.",
        PreparedTransactionHolds = "for good and blocks whatever needs its locks",
        RetriedFailures = "serialization failures, optimistic-concurrency conflicts, unique violations",
        ChangeDataCaptureConsumer = "a change data capture connector",
        EveryWriteExamples = "every insert, update and delete",
        EverySourceDatabase = "every database on this server",
        UnclearedDeadRows = "every row updated or deleted leaves a dead row version that is never cleared",
        ZeroedPageRows = "including rows that other rows, or other systems, still point at",
        SettingsReadOn =
            "on a connection from the data source - so a value set for its role, its database or in its connection string is "
            + "the one its sessions run with",
        PageRowsExamples = "table rows, index entries",
        ConnectionCarries = "every row it reads or writes",
        GenericPlanPlaceholders =
            " are placeholders; a filter that needs its constant to match an expression index, or a partial index's WHERE clause, "
            + "cannot use that index in that plan, so a sequential scan filtering on one does not show that the table lacks an "
            + "index.",
        OwnRoleOnTables = "the data source's own role on the tables the studio judges",
        OneOfTheTables = "one of them",
        SlowStatementCause =
            "A statement this slow is most often a query over a large table with no index for its filter, or one that reads far "
            + "more rows than it returns.",
        UnboundedRead = "a query with no LIMIT or paging",
        PlanReadsNoneOfTheTables = "The plan reads none of the tables the studio judges directly",
        UnnamedPlanScans = " of a partition, or of a table the studio does not judge or does not show, not named here",
        PartitionedIndexRepair =
            " Whoever owns the schema rebuilds the leftover invalid index on the partition - REINDEX INDEX CONCURRENTLY, or drops "
            + "it and builds it again with CREATE INDEX CONCURRENTLY and ALTER INDEX ... ATTACH PARTITION - in the host's own "
            + "migrations or by hand. The partition is not named here; pg_index.indisvalid on the table's partitions says which.",
        DeclaredIndexRebuild =
            " Whoever owns the schema rebuilds it (REINDEX INDEX CONCURRENTLY), in the host's own migrations or by hand.",
        AppendOnlyExamples = "an event log, an audit or history table",
        HorizonDeadRowsLabel = "Dead rows in the tables the studio judges",
        LogicalSlotConsumers = "Debezium, a CDC pipeline, a subscription",
        JudgedStatementNoun = "statement",
        ShortStatementsJit =
            "An application's statements are mostly short, and a large table's cost estimates are what push them over the line.",
        JitRemedyCode =
            """
            // In the connection string the data source is built from:
            Options=-c jit=off
            """,
        JitRemedyExplanation =
            "Turns JIT off for this data source's own connections only, and leaves the server's setting alone for everybody else. "
            + "To keep JIT for the occasional long query, a DBA can raise jit_above_cost for the data source's role instead.",
        DataSourceBuilderRemedy =
            """
            // On the NpgsqlDataSourceBuilder the data source is built with:
            {statements}
            """,
        SharedDataSourceRemedyCode =
            """
            // One NpgsqlDataSource for the process: register it once ...
            services.AddNpgsqlDataSource(connectionString);

            // ... and resolve it wherever a connection is wanted, instead of building another from a connection string.
            """,
        SharedDataSourceRemedyExplanation =
            "Every part of the process that opens connections then shares one pool and one Maximum Pool Size, so the server sees "
            + "one ceiling for the process instead of one per data source. A pool per database is not a duplicate and is not counted.",
        DatabaseGateReason = "needs the source policy to allow this data source and database",
        ExportSourceNoun = "data source",
        PickInTheHeader = "a database",
        PlanIndexRemedy =
            "An index whose leading column the filter compares lets Postgres read only the rows it keeps: add it in your own "
            + "migrations, built CONCURRENTLY on a table in use.",
        PlanPatternRemedy =
            "A btree index can serve a pattern only by the fixed text it starts with, so one that starts with % or _ tests every "
            + "row. A trigram index (the pg_trgm extension's GIN index, gin_trgm_ops) serves it, added in your own migrations - "
            + "and so does searching for a prefix instead, or full-text search.",
    };
}
