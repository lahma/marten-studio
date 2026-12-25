using System.Data.Common;
using System.Globalization;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// The SQLite module's words: every sentence the shared studio says in a module's own (<see cref="DatabaseText" />), and every sentence the module itself says to a host or a
/// visitor - the refusal of a private memory database, what a page may say of a host source's failure, a source that is not there.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a SQLite source is.</b> One database file, or a set of them a host lists. Its one schema, <c>main</c>, is its own: its structure is shown to anyone the source policy
/// admits, and every row needs <c>BrowseDatabase</c> and every definition <c>ViewDefinitions</c> or <c>BrowseDatabase</c>, each with the write policy (D27). Nothing in it is a store's.
/// </para>
/// <para>
/// <b>The actor of a sentence is Data Studio</b>, never a module, and no sentence names another module's product or driver (<c>ProductNamesTests</c>, <c>SqliteWordsTests</c>).
/// </para>
/// </remarks>
internal sealed class SqliteText : DatabaseText
{
    /// <summary>The options type's name, as a host's registration spells it.</summary>
    public const string OptionsName = "SqliteOptions";

    /// <summary>The name of the policy that decides which source a visitor may reach, as the SQLite module's options spell it.</summary>
    public const string ScopePolicyOptionName = "SourceAuthorizationPolicy";

    private SqliteText()
    {
    }

    /// <summary>The SQLite module's words: the one instance.</summary>
    public static SqliteText Instance { get; } = Create(OptionsName, ScopePolicyOptionName);

    /// <summary>
    /// The words of a module that serves the SQLite pages over options of its own: what differs from <see cref="Instance" /> is the options type's name and the name of the policy that
    /// decides which source a visitor may reach, which every sentence naming either of them spells as the host's own registration does. The rest is SQLite's, whoever brings the pages.
    /// </summary>
    /// <param name="optionsName">The module's options type, as a host's registration spells it.</param>
    /// <param name="scopePolicyName">The name of the module's option holding the scope policy.</param>
    /// <param name="store">What a module that brings a store library over the SQLite pages answers differently from a plain SQLite host, or <see langword="null" /> for a host that has none.</param>
    internal static SqliteText Create(string optionsName, string scopePolicyName, SqliteStoreFacts? store = null) => Create(optionsName, scopePolicyName, store, store is null ? "data source" : "store");

    private static SqliteText Create(string optionsName, string scopePolicyName, SqliteStoreFacts? store, string sourceNoun) => new()
    {
        OptionsTypeName = optionsName,
        ModulePages = "the SQLite pages",
        ScopeDeniedEntry = "Not authorized for this " + sourceNoun + " or database.",
        // A module with a store library over these pages finds that store's ids too (its documents, streams and events: the store kit's Find contributors), so its box is "Find by id".
        FindHint = store is null ? "An exact table or view name or a page" : "A document or stream id, a natural key, #sequence, an exact table or view name or a page",
        FindLabel = store is null ? "Find a table or view" : "Find by id",
        OnlySchemaName = "main",
        LocatorNoun = "row id",
        FilterComparisonLead = "a comparison by the kind of the value you write: a bare number is a number, a quoted value is a text, and",
        FilterComparisonCode = "\"007\"",
        FilterComparisonTail = "is compared by the column's type, as SQLite does: it matches 7 in an INTEGER column, and only 007 in a TEXT one",
        FilterExample = "country = \"FI\" id > 100",
        FindNamesScopeLikeThePickers = true,
        NamedSchemasAreOwn = true,
        ConfigurationDeclaresTables = store?.ConfigurationDeclaresTables ?? false,
        OwnSchemaFlag = null,
        OwnSchemaFlagTitle = null,
        StoreInternalTitle = Say(store, "A store library's own object. Its rows are never read here.", static name => name + "'s own bookkeeping. Its rows are never read here."),
        StoreNotice = null,
        OwnerFilterStoreTitle = Say(
            store,
            "Only the objects a store library keeps in this database, whose rows are never read here",
            static name => "Only what " + name + " owns: its document tables, its event store, its projections' tables and its own bookkeeping"),
        OwnerFilterOtherTitle = Say(
            store,
            "Everything else: this application's objects",
            static name => "Only what " + name + " does not own: this application's own objects, and other libraries'"),
        StoreDependencyDenial = Say(
            store,
            "This view reads a table a store library keeps for itself, whose rows are never read here.",
            static name => "This view reads a table " + name + " keeps for itself, whose rows are never read here."),
        BrowseEmptyListDenial = "No schema is browsable here: a SQLite database has one, main, and it is not listed.",
        StoreName = store?.Name ?? "the store library",
        EngineName = "SQLite",
        AggregateHasNoBody = "SQLite keeps no body for an aggregate or any other function: a function is code in the application.",
        StoreOwnObjects = Say(store, "a store library's own objects", static name => name + "'s own objects"),
        ExamplesIntro = "Catalog reads that run against any SQLite database. Click one to load it.",
        ExamplesEmpty = "There is no example to offer.",
        RunSqlUnavailable = "Running SQL is not available here.",
        SqlRefusedMessage = store is null ? SqlRefusal : TenantedSqlRefusal,
        ReadOnlyHintLabel = "About the read-only connection",
        StructureStillShownByPolicy = store is null ? SourceStructureStillShown : StoreStructureStillShown,

        // The console's sentences, each true for SQLite. Three are never shown by construction, and say so: SQLite has no notice channel (the engine's HasNotices is false, so the Messages tab is not
        // drawn and ConsoleNoNotices is not read) and no EXPLAIN ANALYZE (the engine offers the Explain button only, so ConsoleAnalyzedStatus is not read).
        ConsoleNote =
            "One statement at a time, on a connection that only reads: the file is opened read-only (a shared-memory database cannot be), `PRAGMA query_only` is on, and an authorizer refuses anything that writes, attaches a database or loads code. "
            + "It runs in the application's own process. Its limits (no value over 64 KiB, no statement over 8 KiB, no result, subquery or view of over 100 columns) bound ordinary statements, not one that refers to a WITH table or a subquery many times: SQLite copies the referred expression into each reference, so such a statement, a few hundred bytes long, can make the application allocate gigabytes and hold a processor for seconds. "
            + "The query timeout interrupts a running statement, a long scan, sort or count included; it cannot interrupt the building of one row's values, nor SQLite's preparing of a statement. "
            + "The row cap stops the reader; no `limit` is ever appended to what you typed. "
            + "Explain draws the statement's query plan as SQLite plans it, and nothing runs.",
        ExplainTitle = "Plans the statement with EXPLAIN QUERY PLAN and draws the plan. Nothing runs.",
        FailureCodeTitle = "SQLite result code",
        ConsoleNoNotices = "SQLite has no notices to raise.",
        ConsoleNoPlan = "Explain draws this statement's query plan here - as does an EXPLAIN QUERY PLAN you type.",
        ConsolePlannedStatus = "Planned in {0}; nothing ran.",
        ConsoleAnalyzedStatus = "SQLite has no EXPLAIN ANALYZE, so no statement is run under one.",
        ConsoleAlreadyExplain =
            "This statement is an EXPLAIN already. Run sends it as it is, and the Explain button explains a statement that is not one.",
        ConsolePlanTooLarge = "This plan is larger than the studio draws.",
        ConsolePlanNotATree = "This plan's lines do not form a tree, so it cannot be drawn.",
        PlanSortWord = "temporary sort",
        PlanFullScanMeaning = "reads every row of the table or of the index",
        PlanIndexMeaning = "goes straight to the rows it needs",
        PlanSortMeaning = "sorts the rows in a temporary table, because no index gives the order",
        PlanSortsWord = "temporary sorts",
        RelationshipTableKey = "A foreign key - declared in the table's definition. SQLite enforces it only on a connection that sets PRAGMA foreign_keys = ON.",
        ValidatedKeyState = "declared",
        ValidatedKeyTitle = "The table's definition declares this key. SQLite enforces it only on a connection that sets PRAGMA foreign_keys = ON, so rows may not all match.",
        RelationshipTableCaption =
            "Every foreign key between the tables on the diagram, with the end that points, the end pointed at, the columns, "
            + "and what a delete does.",
        RelationshipIsolatedLabel = "Tables with no foreign key",
        RelationshipUnmatchedNote =
            "These foreign keys have an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipNeighbourhoodUnmatched = "an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipTablesUnavailable = "No table is drawn:",
        HostRefusedReadLead = "SQLite refused a read",

        // The data source and its policy, in the words every database module uses: a SQLite source is a "data source" and has no tenants.
        // A module that brings a store library over these pages (it passes its store's facts) says "store": its sources are the application's stores.
        SourceNoun = sourceNoun,
        SourcePossessive = "the " + sourceNoun + "'s",
        ScopePolicyName = scopePolicyName,
        ScopePolicyNoun = store is null ? "source" : "store",
        TenantlessScopeClause = string.Empty,
        BrowseCapabilityDenial = store is null
            ? "The rows of every object here need " + optionsName + ".Capabilities.BrowseDatabase."
            : "The rows of objects " + store.Name + " does not own need " + optionsName + ".Capabilities.BrowseDatabase.",
        DefinitionCapabilityDenial = store is null
            ? "The definitions of the objects here need " + optionsName + ".Capabilities.ViewDefinitions or " + optionsName + ".Capabilities.BrowseDatabase."
            : "The definitions of objects " + store.Name + " does not own need " + optionsName + ".Capabilities.ViewDefinitions or " + optionsName + ".Capabilities.BrowseDatabase.",

        // Where the numbers come from: an estimate is sqlite_stat1, which only ANALYZE writes, and a table's size is known only where the dbstat table is compiled in.
        EstimatedRowsTitle = "Estimated from sqlite_stat1 (written by ANALYZE), not counted (D8)",
        EstimatedRowsBadgeTitle = "Estimated from sqlite_stat1 (written by ANALYZE)",
        EstimatedSizeTitle = "Measured with the dbstat table, where this SQLite has it",
        RelationshipCountSource = "sqlite_stat1",
        VirtualGeneratedColumnTitle = "A virtual generated column: computed from the others when it is read, and not stored",
        IndexStatisticsNote =
            "Sizes are known only where this SQLite has the dbstat table, and they are as of the last time the file was written. A SQLite index keeps no scan counters; ANALYZE refreshes the row estimates.",

        // What the browser draws for SQLite: its catalog read never measures a table (that reads every page of it), it has no object comments, and it keeps the text each table was
        // created with. How a table is stored is said in a badge, in these words.
        FilterValuesHaveKinds = true,
        HasTriggerFunctions = false,
        KnowsRelationSizes = false,
        HasObjectComments = false,
        HasObjectOwners = store?.HasObjectOwners ?? false,
        HasIndexStatistics = false,
        TablesHaveDefinitions = true,
        StrictTableTitle = "A STRICT table: SQLite enforces each column's declared type, and refuses a value of another type instead of converting it",
        WithoutRowIdTitle =
            "A WITHOUT ROWID table: it has no rowid and is stored by its primary key, so its rows are walked and opened by that key",
        VirtualTableTitle =
            "A virtual table: its rows come from a module of SQLite, not from a b-tree of its own. Reading it asks the module, which may be slow or may not be built into this library",
        ShadowTableTitle =
            "A shadow table: storage a virtual table keeps for itself. Its rows are the module's, shown here as they are stored",
        InternalTableTitle = "A table SQLite keeps for itself (its name starts with sqlite_): bookkeeping such as the statistics ANALYZE writes",

        // What SQLite has no such thing as. Nothing below is reachable in this module today - it has no temporal keys, no foreign tables or partitions, no other store,
        // no document types and no function a view could call - so each is a neutral sentence that is true if it is ever shown.
        TemporalKeyTitle = "A temporal key: its last column is a range, and two rows with the same other columns may not have overlapping ranges.",
        TemporalForeignKeyTitle =
            "A temporal foreign key: its last column is a range, and the referenced table must cover that whole range, by one row or several, for the same other columns.",
        HiddenDependencyDenial = "This view reads a table the host hides from the studio, so its rows and its query are not shown.",
        ForeignDescendantDenial = "One of its parts is a foreign table: reading its rows would reach another server, so they are never read.",
        ForeignViewDenial = "This view reads a foreign table, so reading its rows would reach another server, and they are never read.",
        OpaqueWithheldDenial =
            "This view calls a function whose body the studio cannot follow, and there are objects the studio can read that you cannot see here: the function could read them, so its rows are not shown.",
        UndeclaredDocumentDenial =
            "This view reads a table the studio cannot place yet, and the host hides some tables from the studio, so the studio cannot tell whether this one is hidden.",
        OtherStorePolicyDenial =
            "It belongs to another " + sourceNoun + ", and the " + (store is null ? "source" : "store") + " policy (" + optionsName + "." + scopePolicyName + ") refused your account that " + sourceNoun + ".",
        OtherStoreWritePolicyDenial =
            "It belongs to another " + sourceNoun + ", and the write policy (" + optionsName + ".WriteAuthorizationPolicy, or " + scopePolicyName + " when no write policy is set) "
            + "refused BrowseDatabase for that " + sourceNoun + ".",

        // What the browser's rows and Relationships say. The store's words are neutral: a plain SQLite source has no store, and nothing here is shown to its visitor today.
        RelationshipUnplacedTarget = "It points at a table this studio does not draw.",
        RelationshipUnplacedSource = "It is on a table this studio does not draw.",
        StoreDocumentRowsDenial = Say(
            store,
            "A store's document table is read through the store's own screens, never raw.",
            static name => "A " + name + " document table's rows are never read raw."),
        StoreEventStoreRowsDenial = Say(
            store,
            "A store's event tables are read through the store's own screens, never raw.",
            static name => name + "'s event store tables are never read raw."),
        StoreInfrastructureRowsDenial = Say(
            store,
            "A store's own bookkeeping tables are never browsed raw.",
            static name => name + "'s own bookkeeping tables are never browsed raw."),
        HiddenTableNamedDenial = "Its definition names a table the host hides from the studio, so it is not shown.",
        ForeignKeyUncoveredTitle =
            "No index on the pointing table leads with the key's columns in the referenced key's collation, so every delete from the table it references - and every "
            + "update of that table's key - reads the whole pointing table to find the rows that point at it. SQLite compares them in the referenced column's collation, "
            + "so an index on a COLLATE NOCASE column does not serve a key into a BINARY one. SQLite indexes a primary key and a unique constraint by itself, never a foreign key.",
        OutboundStoreDocumentReason = Say(
            store,
            "A store's document: open it in the store's own screens.",
            static name => "A " + name + " document: its table's rows are never read raw."),
        InboundStoreDocumentReason = Say(
            store,
            "A store's document table: its rows are read through the store's own screens.",
            static name => "A " + name + " document table: its rows are never read raw."),
        RowNamedByUnvalidatedKeyMissing =
            "The row it names does not exist: SQLite checks a foreign key only while foreign keys are enforced, so rows written without them were never checked.",
        UnsortableColumnClause = "which cannot be ordered",
        UncomparableColumnClause = "which cannot be compared",
    };

    /// <summary>A sentence about the store: the neutral one of a host with none, or the one that names the store of a module that has one.</summary>
    private static string Say(SqliteStoreFacts? store, string neutral, Func<string, string> named) => store is null ? neutral : named(store.Name);

    /// <summary>
    /// What a relation the browser cannot read says. In this module that is one thing only: a virtual table whose module this SQLite library does not have, which no
    /// statement can open (there are no roles and no privileges to lack).
    /// </summary>
    public override string NoSelectPrivilege => "It is a virtual table whose module this SQLite library does not have, so it cannot be opened here.";

    /// <summary>What a sequence value refused for want of a privilege says: this module has no sequences, so no read of one is ever made.</summary>
    public override string SequenceNoPrivilege => "SQLite has no sequences to read.";

    /// <remarks>SQLite's provider carries no SQLSTATE: its result code is said instead.</remarks>
    internal override string HostFailure(DbException exception) =>
        exception is SqliteException sqlite ? HostRefusedReadCode(sqlite.SqliteErrorCode.ToString(CultureInfo.InvariantCulture)) : base.HostFailure(exception);

    /// <remarks>SQLite's result code, for the same reason; it is named, because it is a bare number.</remarks>
    internal override string? FailureCode(DbException exception) =>
        exception is SqliteException sqlite ? "SQLite error " + sqlite.SqliteErrorCode.ToString(CultureInfo.InvariantCulture) : base.FailureCode(exception);

    /// <summary>
    /// What a page says of a host source's failure when SQLite refused a read and gave a result code: SQLite's own words are withheld, because they can name a path or a
    /// table no gate has been read to mask, and only the code is said.
    /// </summary>
    /// <param name="resultCode">SQLite's primary result code.</param>
    public string HostRefusedReadCode(string resultCode) =>
        HostRefusedReadLead + " (" + resultCode + "); its own words are withheld: the paths and names they may carry could not be checked for you";
}

/// <summary>
/// What a module that brings a store library over the SQLite pages (the Fisher module) answers differently from a plain SQLite host: the store's name as a sentence names it, whether its
/// objects have owners (so that the pages draw the owner badges) and whether its configuration declares tables of its own (so that the owner filter always has two sides and Relationships
/// speaks of declared keys).
/// </summary>
/// <param name="Name">The store's product name, as a sentence names it.</param>
/// <param name="HasObjectOwners">Whether the browser draws whose each object is.</param>
/// <param name="ConfigurationDeclaresTables">Whether the module's configuration declares the tables, keys and indexes of its store.</param>
internal sealed record SqliteStoreFacts(string Name, bool HasObjectOwners, bool ConfigurationDeclaresTables);

/// <summary>
/// The sentences the SQLite module itself says to a host or a visitor - the refusal of a private memory database, a source that is not there, a factory that answered nothing - as one
/// place for them to be read, pinned and reworded (<c>SqliteWordsTests</c>), beside <see cref="SqliteText" />, which holds the words the shared studio says in this module's name.
/// No sentence names another module's product or driver.
/// </summary>
internal static class SqliteWords
{
    /// <summary>What the module says of a database that belongs to the connection that made it, after the host named it.</summary>
    public static string PrivateMemoryRefusal =>
        "This SQLite database is a private in-memory database. It belongs to the connection that made it and no other connection can reach it, so the studio "
        + "cannot read it. Use a file, or a named shared-cache memory database (Mode=Memory;Cache=Shared).";

    /// <summary>What a read says of a plain database file that is not there. No path: a visitor may not be allowed to see one (D33).</summary>
    public static string FileNotThere => "The database file does not exist yet, and looking creates nothing.";

    /// <summary>The sentence a data source's one database is refused with when the module would write.</summary>
    public static string NeverWrites => "The SQLite module never writes.";

    /// <summary>A source's key the registry does not hold.</summary>
    /// <param name="key">The key, already bounded by the caller where a visitor chose it.</param>
    public static string NoDataSourceRegistered(string key) => StudioSourceWords.NoDataSourceRegistered(key);

    /// <summary>What a host's data source factory answered when it returned nothing.</summary>
    public static string FactoryReturnedNoDataSource => StudioSourceWords.FactoryReturnedNoDataSource;

    /// <summary>What a host's database source factory answered when it returned nothing.</summary>
    public static string FactoryReturnedNoDatabaseSource => StudioSourceWords.FactoryReturnedNoDatabaseSource;

    /// <summary>A data source whose connections are not SQLite's.</summary>
    public static string NotASqliteDataSource => "The data source does not create SQLite connections.";

    /// <summary>The container the module resolves from does not resolve keyed services.</summary>
    public static string NoKeyedServices => StudioSourceWords.NoKeyedServices;

    /// <summary>A source the container registers with a lifetime the module cannot keep for the life of the process.</summary>
    /// <param name="typeName">The registered type's name.</param>
    /// <param name="registration">What says it is keyed: <c> under the key 'x'</c>, or empty.</param>
    /// <param name="lifetime">The lifetime it was registered with.</param>
    public static string SingletonRequired(string typeName, string registration, string lifetime) =>
        StudioSourceWords.SingletonRequired(typeName, registration, lifetime);

    /// <summary>A listed database opened through the wrong door.</summary>
    /// <param name="identity">The database's name.</param>
    /// <param name="sourceKey">The source that listed it.</param>
    public static string ListedNotOpened(string identity, string sourceKey) => StudioSourceWords.ListedNotOpened(identity, sourceKey);

    /// <summary>A scope that names a tenant of a source that has none.</summary>
    /// <param name="tenant">The tenant, escaped and bounded.</param>
    /// <param name="sourceKey">The source's key.</param>
    public static string NoTenants(string tenant, string sourceKey) =>
        StudioSourceWords.NoTenants(tenant, sourceKey, SqliteSourceProvider.Module);

    /// <summary>A scope that names no database.</summary>
    /// <param name="sourceKey">The source's key.</param>
    public static string ScopeNamesNoDatabase(string sourceKey) =>
        StudioSourceWords.ScopeNamesNoDatabase(sourceKey, SqliteSourceProvider.Module);

    /// <summary>A host's database that could not be opened.</summary>
    /// <param name="identity">The name, escaped and bounded.</param>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string DatabaseCouldNotBeOpened(string identity, string reason) => StudioSourceWords.DatabaseCouldNotBeOpened(identity, reason);

    /// <summary>What the overview says of the tables SQLite keeps for itself, which its count of tables leaves out and the browser lists.</summary>
    /// <param name="count">How many there are (at least one).</param>
    public static string OverviewSqliteTables(int count) =>
        "The tables count leaves out " + count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " table" : " tables")
        + " SQLite keeps for itself (names that start with sqlite_), which the browser lists.";

    /// <summary>What a page says when the overview could not read a database.</summary>
    /// <param name="reason">What a page may say of the failure (<c>StudioHostFailure.Words</c>).</param>
    public static string OverviewUnreadable(string reason) => "The database could not be read: " + reason;

    /// <summary>A data source the registry holds but could not build, as an unattended caller is told.</summary>
    /// <param name="key">The source's key.</param>
    public static string DataSourceCouldNotBeBuilt(string key) => "Data source '" + key + "' could not be built; the server log says why.";

    /// <summary>A data source of one database, asked for another.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="identity">The one database's name.</param>
    /// <param name="asked">The name that was asked for.</param>
    public static string DataSourceIsOneDatabase(string key, string identity, string asked) =>
        StudioSourceWords.DataSourceIsOneDatabase(key, identity, asked);

    /// <summary>A host's source whose database list could not be read, as an unattended caller is told.</summary>
    /// <param name="key">The source's key.</param>
    public static string DatabasesCouldNotBeListed(string key) => "The databases of data source '" + key + "' could not be listed; the server log says why.";

    /// <summary>A host's source that lists no database of the name asked for.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="asked">The name that was asked for.</param>
    public static string DataSourceListsNoDatabase(string key, string asked) => StudioSourceWords.DataSourceListsNoDatabase(key, asked);

    /// <summary>A host's database source that did not hand over a database's connection string in time.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="timeout">The budget that ran out.</param>
    public static string SourceDidNotHandOver(string key, string database, TimeSpan timeout) =>
        StudioSourceWords.SourceDidNotHandOver(key, database, timeout);

    /// <summary>A host's database source that did not list its databases in time.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="timeout">The budget that ran out.</param>
    public static string SourceDidNotList(string key, TimeSpan timeout) => StudioSourceWords.SourceDidNotList(key, timeout);

    /// <summary>
    /// The refusal when the engine alone is added beside this module, in either order: both register the source seam, and one container has one owner of it.
    /// </summary>
    /// <param name="module">The module's registration, as the host called it: <c>AddSqlite()</c>.</param>
    /// <param name="engine">The engine's registration, as the host called it.</param>
    /// <param name="engineLast">Whether the engine's was the later call.</param>
    public static string EngineBesideModule(string module, string engine, bool engineLast) =>
        (engineLast ? engine : module) + " was called in an application that already called " + (engineLast ? module : engine) + ". "
        + module + " registers the database source seam with a source provider of its own, so " + engine + " would register it a second time, with sources of its own. "
        + "A host adds one database module, and the engine alone counts as one: remove " + engine + ", or remove " + module + ".";

    /// <summary>A scope resolved to a database that is not one of this module's.</summary>
    public static string ReadsOnlyItsOwnDatabases => "The SQLite module reads only the SQLite databases of its own sources.";

    // ---------------------------------------------------------------------------------------------------------------
    // The SQL console (D52: the connection is the guard).

    /// <summary>What the console says to a visitor when the library cannot be trusted with a statement they typed.</summary>
    /// <param name="version">What the library says its version is.</param>
    public static string ConsoleLibraryTooOld(string version) =>
        "The SQL console is off: this application's SQLite is " + version + ", older than 3.50.2, which fixes CVE-2025-6965 (memory corruption through a query with more aggregate terms than the columns available), "
        + "and a statement typed here could reach it. The application's SQLite comes from its SQLitePCLRaw bundle, an encryption build or the operating system, and is updated there. "
        + "The studio's own pages, which build their statements, are not affected.";

    /// <summary>What the console says when it cannot tell which SQLite it would run a typed statement on.</summary>
    public static string ConsoleLibraryUnreadable =>
        "The SQL console is off: the version of this application's SQLite could not be read, so the studio cannot tell whether it is older than 3.50.2, which fixes CVE-2025-6965. "
        + "The studio's own pages, which build their statements, are not affected.";

    /// <summary>The console's refusal of a statement with nothing in it.</summary>
    public static string ConsoleEmpty => "There is no statement to run.";

    /// <summary>The console's refusal of a text that holds a NUL character.</summary>
    public static string ConsoleNul =>
        "The SQL console cannot run a statement with a NUL character in it: SQLite stops reading at one, so what follows it would never run. Remove it. Nothing ran.";

    /// <summary>What the console says of a result, a subquery or a view with more columns than it reads; nothing ran.</summary>
    /// <param name="limit">The most columns the console reads.</param>
    public static string ConsoleTooManyColumns(int limit) =>
        "A result, a subquery or a view of this statement has more than " + limit.ToString(CultureInfo.InvariantCulture)
        + " columns, which the SQL console does not read: name the columns you want, in each. Nothing ran.";

    /// <summary>What the console says of a statement SQLite would not prepare for its length; nothing ran.</summary>
    /// <param name="bytes">The longest statement the console reads, in bytes.</param>
    /// <param name="literal">The longest value, and so the longest literal, the console reads, in bytes.</param>
    public static string ConsoleStatementTooLong(int bytes, int literal) =>
        "This statement is longer than the " + (bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KiB the SQL console reads, or holds a literal longer than "
        + (literal / 1024).ToString(CultureInfo.InvariantCulture) + " KiB. Nothing ran.";

    /// <summary>The headline of a value larger than the console reads.</summary>
    public static string ConsoleValueTooLarge =>
        "A value is larger than the 64 KiB the SQL console reads. length(), typeof() and octet_length() work on it, and the database browser's table pages show its start.";

    /// <summary>The console's refusal of a text that is only comments.</summary>
    public static string ConsoleOnlyComments => "There is no statement to run, only comments.";

    /// <summary>What SQLite found where a statement should be, when the text had none.</summary>
    public static string ConsoleNoStatement => "There is no statement to run.";

    /// <summary>The console's refusal of a text with a second statement after the first; nothing ran.</summary>
    public static string ConsoleOneStatement =>
        "The SQL console runs one statement at a time, and there is more after the first statement, from the position marked. Nothing ran.";

    /// <summary>The headline above SQLite's own message when the studio's read guard refused a statement while SQLite prepared it; nothing ran.</summary>
    public static string ConsoleRefusedByGuard =>
        "Refused by the read guard. The SQL console only reads: the connection is read-only, query_only is on and an authorizer allows only reads, "
        + "so a statement that writes, attaches a database or loads code is refused, and nothing is written.";

    /// <summary>The headline of a statement the query timeout stopped.</summary>
    /// <param name="optionName">The option that sets the time, as a host spells it.</param>
    /// <param name="seconds">The time, in seconds.</param>
    public static string ConsoleTimedOut(string optionName, string seconds) =>
        "Statement timed out after " + seconds + " s. " + optionName + " is what sets that.";

    /// <summary>What the audit and the page say of a statement the query timeout stopped.</summary>
    /// <param name="seconds">The time, in seconds.</param>
    public static string ConsoleInterrupted(string seconds) => "The statement did not finish within " + seconds + " s and was stopped.";

    /// <summary>What the page says when SQLite hit an input or output error reading the file.</summary>
    public static string ConsoleIoError => "SQLite hit an input or output error reading the database file.";

    /// <summary>What the page says of any other code SQLite stopped a statement with, which says nothing of what it names.</summary>
    /// <param name="code">The result code's name.</param>
    public static string ConsoleStatementFailed(string code) => "SQLite could not run the statement (" + code + ").";

    /// <summary>What the page says when the statement's connection could not be made.</summary>
    /// <param name="code">The result code's name.</param>
    public static string ConsoleConnectionFailed(string code) => "The database could not be opened for the statement (" + code + ").";

    // ---------------------------------------------------------------------------------------------------------------
    // The Connection page.

    /// <summary>What the Connection page says to a visitor the scope policy refused.</summary>
    public static string ConnectionNotAuthorized =>
        SqliteOptionWords.ConnectionNotAuthorized(SqliteText.OptionsName, SqliteText.ScopePolicyOptionName);

    /// <summary>The lead of the Connection page.</summary>
    public static string ConnectionLead =>
        "How this application connects to this database: the settings of its connection string one by one, how Data Studio opens the file, what the file itself stores and what the SQLite library says of itself. "
        + "A password is only ever shown as set or not set, and the connection string is never shown. It changes nothing.";

    /// <summary>What the page says when the application's connection string is not one SQLite's provider can read.</summary>
    public static string ConnectionStringUnreadable =>
        "The application's connection string is not one the SQLite provider can read, so its settings are not listed.";

    /// <summary>The "at a glance" label for a database that is a shared-cache memory database.</summary>
    /// <param name="name">The memory database's name.</param>
    public static string SharedMemoryDatabase(string name) => "shared memory database " + name;

    /// <summary>The notice of a library older than 3.50.2.</summary>
    /// <param name="version">What <c>sqlite_version()</c> said.</param>
    public static string OldLibraryNotice(string version) =>
        "SQLite " + version + " is older than 3.50.2, which fixes CVE-2025-6965 (memory corruption through a query with more aggregate terms than the columns available). "
        + "The application's SQLite comes from its SQLitePCLRaw bundle, an encryption build or the operating system, and is updated there.";

    /// <summary>The notice of a shared-cache memory database.</summary>
    /// <param name="seconds">The module's <c>QueryTimeout</c>, in seconds.</param>
    public static string SharedMemoryNotice(string seconds) =>
        "Data Studio reads this memory database through the application's shared cache, where a read takes table locks for the duration of the call, so an application write to a table being read gets "
        + "SQLITE_LOCKED and, through Microsoft.Data.Sqlite, retries until its command timeout: it waits while the read runs, and fails if the read outlasts that timeout. "
        + "Each read of the studio is bounded by QueryTimeout (" + seconds + " s).";

    /// <summary>First line of "How Data Studio opens it".</summary>
    public static string OpensOwnConnection => "Its own connection, built from the application's connection string and never taken from the application's pool or data source.";

    /// <summary>Second line of "How Data Studio opens it" for a file.</summary>
    public static string OpensReadOnly => "Mode=ReadOnly for a file; a shared memory database cannot be opened read-only, so query_only and the authorizer below guard it.";

    /// <summary>Third line of "How Data Studio opens it".</summary>
    public static string OpensNotPooled => "Pooling=False, and a private cache for a file, whatever Cache the application wrote.";

    /// <summary>Fourth line of "How Data Studio opens it".</summary>
    public static string OpensBusyTimeout => "A busy timeout of 2 seconds, so a read waits for the application's writer for at most that long.";

    /// <summary>Fifth line of "How Data Studio opens it".</summary>
    public static string OpensQueryOnly => "PRAGMA query_only = 1, and an authorizer that allows only reads, the catalog and setting pragmas, and no ATTACH.";

    /// <summary>Sixth line of "How Data Studio opens it".</summary>
    public static string OpensValueLimit => "A limit of 64 MiB on any one value.";

    /// <summary>Seventh line of "How Data Studio opens it".</summary>
    /// <param name="seconds">The module's <c>QueryTimeout</c>, in seconds.</param>
    public static string OpensWithinTimeout(string seconds) => "Each statement runs inside QueryTimeout (" + seconds + " s) and is interrupted when it runs out.";

    /// <summary>What a database in the rollback journal modes says of its journal.</summary>
    public static string RollbackJournalSentence =>
        "A rollback journal: each application connection chooses delete, truncate, persist, memory or off for itself, so the file does not say which one the application uses.";

    /// <summary>What the Connection page says of the settings that belong to each connection.</summary>
    public static string PerConnectionSettings =>
        "synchronous, foreign_keys, busy_timeout, cache_size, temp_store and recursive_triggers belong to each connection, and Data Studio's connection is its own, so what it would read is its values, not the "
        + "application's. The connection string's Foreign Keys, Recursive Triggers and Default Timeout above are what the application asks for; a pragma it runs on its own connections (as Entity Framework Core "
        + "does for foreign_keys) is not visible here.";

    /// <summary>The note under a URI data source's parameters.</summary>
    public static string UriParametersNote =>
        "The values of the parameters SQLite documents (vfs, mode, cache, psow, nolock, immutable, modeof) are shown; any other parameter, which may carry a key, is listed by name and its value withheld.";

    /// <summary>The value of a parameter that is withheld.</summary>
    public static string Withheld => "withheld";

    /// <summary>The note above the library's compile options.</summary>
    public static string CompileOptionsNote => "The library is one per process, the same for every source.";

    // ---------------------------------------------------------------------------------------------------------------
    // The Storage page.

    /// <summary>What the Storage page says to a visitor the scope policy refused.</summary>
    public static string StorageNotAuthorized =>
        SqliteOptionWords.StorageNotAuthorized(SqliteText.OptionsName, SqliteText.ScopePolicyOptionName);

    /// <summary>The lead of the Storage page.</summary>
    public static string StorageLead =>
        "How big this database is and how full: the sizes of its files from the file system and its pages from the file's own header. Nothing here reads a table until you measure them, and the page offers no action: Data Studio does not write.";

    /// <summary>The sentence about free pages.</summary>
    public static string FreePagesSentence =>
        "Free pages are reused by later writes, and only VACUUM (or incremental_vacuum when auto_vacuum is incremental) gives them back to the file system.";

    /// <summary>What a memory database says of its file.</summary>
    public static string MemoryHasNoFile => "A memory database has no file: its size is its page count times its page size.";

    /// <summary>What the page says when the library has no <c>dbstat</c> table.</summary>
    public static string NoDbstat =>
        "Per-table sizes need a SQLite built with the dbstat table (SQLITE_ENABLE_DBSTAT_VTAB), and this application's SQLite was built without it.";

    /// <summary>What the page says about measuring tables.</summary>
    public static string MeasureNote => SqliteOptionWords.MeasureNote(SqliteText.OptionsName);

    /// <summary>What the audit ring calls measuring the tables.</summary>
    public const string MeasureAction = "Measure table sizes";

    /// <summary>What the Health page says to a visitor the source policy does not give the database as a whole.</summary>
    public const string HealthDatabaseGateReason = "needs the source policy to allow this data source and database";

    /// <summary>Why the health interval has a lower bound, after the option's name and its bounds.</summary>
    public const string HealthIntervalWhy = "a check reads the schema of the file, and a page polls it no faster than this";

    /// <summary>What the page says to a visitor when measuring is off because the capability is not enabled.</summary>
    /// <param name="option">The option a host would set, as it spells it.</param>
    public static string MeasureCapabilityOff(string option) =>
        "Measuring the tables reads every page of the file, so it needs " + option + ", which is false.";

    /// <summary>What the page says to a visitor when measuring is off because a master switch is on.</summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    /// <param name="turnedOff">What the switch turns off, as a sentence names it.</param>
    public static string MeasureReadOnly(string readOnlyOption, string turnedOff) =>
        "Measuring the tables is off because " + readOnlyOption + " is true, which turns " + turnedOff + " off.";

    /// <summary>What the page says to a visitor the write policy refused.</summary>
    public static string MeasureNotAuthorized => SqliteOptionWords.MeasureNotAuthorized(SqliteText.OptionsName);

    /// <summary>The audit entry's outcome of a measurement that completed.</summary>
    /// <param name="tables">How many tables it measured.</param>
    public static string MeasuredTables(int tables) => "Measured " + tables.ToString(CultureInfo.InvariantCulture) + " tables.";

    /// <summary>What the page says beside the disabled button of a measurement the capability does not allow.</summary>
    /// <param name="option">The option a host would set, as it spells it.</param>
    public static string MeasureNeedsCapability(string option) =>
        "Set " + option + " to true to measure the tables.";

    /// <summary>What the page says when the measurement ran out of time.</summary>
    /// <param name="seconds">The module's <c>QueryTimeout</c>, in seconds.</param>
    /// <param name="optionsName">The options type's name.</param>
    public static string MeasurementStopped(string seconds, string optionsName) =>
        "The measurement stopped after the time allowed (" + seconds + " s). A larger " + optionsName + ".QueryTimeout lets it run longer.";

    /// <summary>The caption of the per-table sizes.</summary>
    public static string TableSizesCaption =>
        "Every table of the main schema, largest first: its own pages, its indexes' pages, the two together and their share of the file. SQLite's own tables and shadow tables are named and flagged.";

    /// <summary>The flag on a table SQLite keeps for itself.</summary>
    public static string SqliteOwnFlagTitle => "SQLite keeps this table for itself.";

    /// <summary>The flag on a shadow table.</summary>
    public static string ShadowFlagTitle => "A shadow table: the storage of a virtual table such as a full-text index.";

    // ---------------------------------------------------------------------------------------------------------------
    // The database browser: what a failed read says. SQLite's own message is never said: it can carry a path or a name no gate has masked, so a sentence names the
    // result code and what governs it, as the Overview's does.

    /// <summary>What every catalog read says when the library is older than the browser's floor.</summary>
    /// <param name="version">The library's version, as it says it.</param>
    /// <param name="floor">The oldest version the browser reads.</param>
    public static string CatalogLibraryTooOld(string version, string floor) =>
        "The browser's catalog needs SQLite " + floor + " or newer, and this library is " + version + ". The Overview, Connection and Storage pages are not affected.";

    /// <summary>The badge on a column of an ordinary table whose declared type does not name its affinity.</summary>
    /// <param name="affinity">The affinity SQLite gives the declared type.</param>
    public static string AffinityLabel(SqliteColumnAffinity affinity) =>
        affinity switch
        {
            SqliteColumnAffinity.Integer => "INTEGER affinity",
            SqliteColumnAffinity.Text => "TEXT affinity",
            SqliteColumnAffinity.Blob => "BLOB affinity",
            SqliteColumnAffinity.Real => "REAL affinity",
            _ => "NUMERIC affinity",
        };

    /// <summary>The sentence behind the affinity's badge: the rule that gave it, what SQLite stores, and that no declared size is enforced.</summary>
    /// <param name="affinity">The affinity SQLite gives the declared type.</param>
    public static string AffinityTitle(SqliteColumnAffinity affinity) =>
        affinity switch
        {
            SqliteColumnAffinity.Integer =>
                "INTEGER affinity: the declared type contains INT. SQLite stores text that reads as a number as a number, and any other value as it is; it enforces no size or precision the declaration names.",
            SqliteColumnAffinity.Text =>
                "TEXT affinity: the declared type contains CHAR, CLOB or TEXT. SQLite stores a number as text, and any other value as it is; it enforces no length the declaration names.",
            SqliteColumnAffinity.Blob =>
                "BLOB affinity: the declared type contains BLOB, or there is none. SQLite stores every value as it is given.",
            SqliteColumnAffinity.Real =>
                "REAL affinity: the declared type contains REAL, FLOA or DOUB. SQLite stores a number, or text that reads as one, as a floating-point number, and any other value as it is; it enforces no size or precision the declaration names.",
            _ =>
                "NUMERIC affinity: the declared type contains none of INT, CHAR, CLOB, TEXT, BLOB, REAL, FLOA or DOUB. SQLite stores text that reads as a number as an integer or a real, and any other value as it is; it enforces no size or precision the declaration names.",
        };

    /// <summary>A read that found the file locked by another connection for as long as the studio waits.</summary>
    /// <param name="seconds">How long the connection waits, in seconds.</param>
    public static string ReadBusy(string seconds) =>
        "The database file stayed locked by another connection for the " + seconds + " s the studio waits, so the read gave up.";

    /// <summary>A read that found a table locked by another connection of the shared cache.</summary>
    public static string ReadLocked => "A table of this shared-cache database is locked by another connection, so the read gave up.";

    /// <summary>A read that SQLite stopped because it ran out of time.</summary>
    /// <param name="optionName">The option that sets the time, as a host spells it.</param>
    /// <param name="seconds">The time, in seconds.</param>
    /// <param name="isView">Whether the relation is a view, whose query runs for every page.</param>
    public static string ReadInterrupted(string optionName, string seconds, bool isView) =>
        "The read took longer than " + optionName + " (" + seconds + " s) and SQLite stopped it." +
        (isView ? " A view runs its whole query for every page." : " Filter on an indexed column, or raise " + optionName + ".");

    /// <summary>A statement the studio's read guard refused.</summary>
    public static string ReadRefusedByGuard => "The studio's read guard refused this statement.";

    /// <summary>A relation that is no longer there.</summary>
    public static string ReadNoSuchRelation => "The relation no longer exists.";

    /// <summary>A column that is no longer there.</summary>
    public static string ReadNoSuchColumn => "A column no longer exists: the relation changed since the page was opened.";

    /// <summary>A virtual table whose module this library does not have.</summary>
    public static string ReadNoSuchModule => "This is a virtual table whose module this SQLite library does not have, so it cannot be read.";

    // The titles of a failed read (IDatabaseEngine.FailureTitle), one for each kind of failure the engine tells apart.

    /// <summary>The title of a read that found the database busy.</summary>
    public static string FailureBusyTitle => "The database is busy";

    /// <summary>The title of a read that found a table locked.</summary>
    public static string FailureLockedTitle => "The table is locked";

    /// <summary>The title of a read the studio interrupted at its time limit.</summary>
    public static string FailureTimedOutTitle => "The read timed out";

    /// <summary>The title of a statement the studio's read guard refused.</summary>
    public static string FailureRefusedByGuardTitle => "The studio's read guard refused the statement";

    /// <summary>The title of a read of a value past the connection's limit.</summary>
    public static string FailureValueTooLargeTitle => "A value is too large to read";

    /// <summary>The title of a read of a damaged file, or one that is no database.</summary>
    public static string FailureDamagedTitle => "The database file is damaged";

    /// <summary>The title of a read of a file that could not be opened.</summary>
    public static string FailureCannotOpenTitle => "The database file could not be opened";

    /// <summary>The title of a read of a table that changed under the page.</summary>
    public static string FailureTableChangedTitle => "The table changed under this page";

    /// <summary>The title of a read of a virtual table whose module this library does not have.</summary>
    public static string FailureNoModuleTitle => "The virtual table's module is not built into this SQLite";

    /// <summary>The title of any other failed read.</summary>
    public static string FailureTitleOther => "The read failed";

    /// <summary>A value larger than the connection's limit.</summary>
    public static string ReadValueTooLarge => "A value is larger than the 64 MiB the studio reads.";

    /// <summary>A file that is damaged or is not a database.</summary>
    public static string ReadDamaged => "SQLite says the database file is damaged or is not a database.";

    /// <summary>A file that could not be opened.</summary>
    public static string ReadCannotOpen => "The database file could not be opened.";

    /// <summary>Any other read SQLite refused.</summary>
    public static string ReadRefused => "SQLite refused the read.";

    /// <summary>A read that failed with no result code of SQLite's.</summary>
    public static string ReadFailed => "The read failed.";

    /// <summary>A read the studio stopped because it ran out of time, with no result code of SQLite's.</summary>
    public static string ReadTimedOut => "The read timed out before SQLite answered.";

    /// <summary>The refusal of a source name that is not a key.</summary>
    public static string SourceNameNotAKey =>
        SqliteText.OptionsName + ".AddDataSource and AddDatabaseSource names must each be a letter or digit followed by at most 63 letters, digits, '.', '_' or '-': the name travels in the URL and keys every cache";

    /// <summary>The refusal of a source named <c>default</c>.</summary>
    public static string SourceNamedDefault =>
        SqliteText.OptionsName + ".AddDataSource and AddDatabaseSource cannot name a source 'default': it is the application's unkeyed DbDataSource's, listed unless IncludeDefaultDataSource is false";

    /// <summary>The refusal of two sources of one name.</summary>
    public static string SourceNamesNotUnique => SqliteText.OptionsName + ".AddDataSource and AddDatabaseSource names must be unique, ignoring case, across both";
}
