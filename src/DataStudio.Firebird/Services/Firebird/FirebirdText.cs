using System.Data.Common;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Settings;
using DataStudio.Firebird.Services.Database;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>
/// The Firebird module's words as the shared studio says them (<see cref="DatabaseText" />). The sentences the module says itself are <see cref="FirebirdWords" />.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a Firebird source is.</b> One database, or a set of them a host lists. Firebird 3 to 5 have no schemas: the one the shared pages are given
/// (<see cref="FirebirdSettings.Schema" />) is in addresses and catalog records only, and no page shows it (<see cref="DatabaseText.HasSchemas" />). It is the
/// source's own: its structure is shown to anyone the source policy admits, and every row needs <c>BrowseDatabase</c> and every definition <c>ViewDefinitions</c> or
/// <c>BrowseDatabase</c>, each with the write policy (D27). Nothing in it is a store's.
/// </para>
/// <para>
/// <b>The actor of a sentence is Data Studio</b>, never a module, and no sentence names another module's product or driver.
/// </para>
/// </remarks>
internal sealed class FirebirdText : DatabaseText
{
    /// <summary>The options type's name, as a host's registration spells it.</summary>
    public const string OptionsName = "FirebirdOptions";

    /// <summary>The name of the policy that decides which source a visitor may reach.</summary>
    public const string ScopePolicyOptionName = "SourceAuthorizationPolicy";

    private FirebirdText()
    {
    }

    /// <summary>The Firebird module's words: the one instance.</summary>
    public static FirebirdText Instance { get; } = new()
    {
        OptionsTypeName = OptionsName,
        ModulePages = "the Firebird pages",
        ScopeDeniedEntry = "Not authorized for this data source or database.",
        FindHint = "An exact table or view name or a page",
        FindLabel = "Find a table or view",
        HasSchemas = false,
        FilterComparisonLead = "a comparison in the column's own type: a number, a date,",
        FilterComparisonCode = "007",
        FilterComparisonTail = "in a text column all mean what they would in isql",
        FilterExample = "COUNTRY = FI ID > 100",
        FindNamesScopeLikeThePickers = true,
        NamedSchemasAreOwn = true,
        ConfigurationDeclaresTables = false,
        OwnSchemaFlag = null,
        OwnSchemaFlagTitle = null,
        StoreInternalTitle = "A store library's own object. Its rows are never read here.",
        StoreNotice = null,
        OwnerFilterStoreTitle = "Only the objects a store library keeps in this database, whose rows are never read here",
        OwnerFilterOtherTitle = "Everything else: this application's objects",
        StoreDependencyDenial = "This view reads a table a store library keeps for itself, whose rows are never read here.",
        BrowseEmptyListDenial = "Nothing is browsable here.",
        StoreName = "the store library",
        EngineName = "Firebird",
        LocatorNoun = "record key",
        AggregateHasNoBody = "Firebird keeps no body for a built-in aggregate.",
        StoreOwnObjects = "a store library's own objects",
        ExamplesIntro = "Reads of the system tables that run against any Firebird database. Click one to load it.",
        ExamplesEmpty = "There is no example to offer.",
        RunSqlUnavailable = "Running SQL is not available here.",
        ConsoleNote =
            "One `SELECT` or `WITH` statement at a time, on a connection of the studio's own, in a read-only transaction that is rolled back. "
            + "A statement that names something whose use changes state - a sequence behind a view or a function, a monitoring table, the profiler - is refused before it runs. "
            + "The query timeout cancels a running statement. The row cap stops the reader; nothing is appended to what you typed. "
            + "A `CHAR` or `VARCHAR` of `CHARACTER SET NONE` is read as UTF-8, so other bytes show as \ufffd: `cast(a as varchar(20) character set win1252)` reads them, "
            + "in a `where` too.",
        ExplainTitle = "Asks the server for the statement's plan. Nothing runs.",
        FailureCodeTitle = "SQLSTATE",
        ConsoleNoNotices = "Firebird has no notices to raise.",
        ConsoleNoPlan = "Explain draws this statement's plan here.",
        ConsolePlannedStatus = "Planned in {0}; nothing ran.",
        ConsoleAnalyzedStatus = "Firebird has no EXPLAIN ANALYZE, so no statement is run under one.",
        ConsoleAlreadyExplain = "Firebird has no EXPLAIN statement: the Explain button asks the server for the plan.",
        PlanFullScanMeaning = "reads the whole table; an index helps where the statement filters on its leading columns and wants few of the rows",
        PlanSortMeaning = "sorts the rows, because no index it reads gives the order; an index runs one way, so ORDER BY ... DESC needs a descending one",
        ConsolePlanTooLarge = "This plan is larger than the studio draws.",
        ConsolePlanNotATree = "This plan's lines do not form a tree, so it cannot be drawn.",
        RelationshipTableKey = "A foreign key - a constraint of the database.",
        RelationshipTableCaption =
            "Every foreign key between the tables on the diagram, with the end that points, the end pointed at, the columns, "
            + "and what a delete does.",
        RelationshipIsolatedLabel = "Tables with no foreign key",
        RelationshipUnmatchedNote =
            "These foreign keys have an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipNeighbourhoodUnmatched = "an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipTablesUnavailable = "No table is drawn:",
        HostRefusedReadLead = "Firebird refused a read",
        SourceNoun = "data source",
        SourcePossessive = "the data source's",
        ScopePolicyName = ScopePolicyOptionName,
        ScopePolicyNoun = "source",
        TenantlessScopeClause = string.Empty,
        BrowseCapabilityDenial = "The rows of every object here need " + OptionsName + ".Capabilities.BrowseDatabase.",
        DefinitionCapabilityDenial =
            "The definitions of the objects here need " + OptionsName + ".Capabilities.ViewDefinitions or " + OptionsName + ".Capabilities.BrowseDatabase.",
        EstimatedRowsTitle = "Not counted: Firebird keeps no row estimate (D8)",
        EstimatedRowsBadgeTitle = "Firebird keeps no row estimate",
        EstimatedSizeTitle = "Firebird keeps no size of a table",
        RelationshipCountSource = null,
        VirtualGeneratedColumnTitle = "A computed column: computed from the others when it is read, and not stored",
        IndexStatisticsNote = "An index's selectivity is 1 divided by the number of distinct values when it was last calculated (SET STATISTICS).",
        KnowsRelationSizes = false,
        HasObjectOwners = false,
        HasIndexStatistics = false,
        TablesHaveDefinitions = true,
        HasTriggerFunctions = false,
        InternalTableTitle = "A system table of Firebird",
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
            "It belongs to another data source, and the source policy (" + OptionsName + "." + ScopePolicyOptionName + ") refused your account that data source.",
        OtherStoreWritePolicyDenial =
            "It belongs to another data source, and the write policy (" + OptionsName + ".WriteAuthorizationPolicy, or " + ScopePolicyOptionName
            + " when no write policy is set) refused BrowseDatabase for that data source.",
        RelationshipUnplacedTarget = "It points at a table this studio does not draw.",
        RelationshipUnplacedSource = "It is on a table this studio does not draw.",
        StoreDocumentRowsDenial = "A store's document table is read through the store's own screens, never raw.",
        StoreEventStoreRowsDenial = "A store's event tables are read through the store's own screens, never raw.",
        StoreInfrastructureRowsDenial = "A store's own bookkeeping tables are never browsed raw.",
        HiddenTableNamedDenial = "Its definition names a table the host hides from the studio, so it is not shown.",
        ForeignKeyUncoveredTitle = "No index leads with the key's columns, so a delete from the referenced table reads the whole pointing table.",
        OutboundStoreDocumentReason = "A store's document: open it in the store's own screens.",
        InboundStoreDocumentReason = "A store's document table: its rows are read through the store's own screens.",
        RowNamedByUnvalidatedKeyMissing = "The row it names does not exist.",
        UnsortableColumnClause = "which cannot be ordered",
        UncomparableColumnClause = "which cannot be compared",
    };

    /// <summary>
    /// A refusal of Firebird's carries its reason as an error code and an SQLSTATE: that the server or the file is away is said so, and of anything else only the
    /// SQLSTATE, because its words can name a path or a table no gate has been read to mask.
    /// </summary>
    internal override string HostFailure(DbException exception) => exception switch
    {
        FbException firebird when FirebirdEngine.IsUnreachable(firebird.ErrorCode) => FirebirdEngine.UnreachableWords(firebird.ErrorCode),
        FbException firebird => HostRefusedRead(firebird.SQLSTATE ?? "no SQLSTATE"),
        _ => base.HostFailure(exception),
    };

    /// <summary>What the monitoring page says when <c>ViewDatabaseActivity</c> is not set.</summary>
    public string ActivityCapabilityDenial =>
        "The connections, transactions and statements of this database need " + CapabilityOption("ViewDatabaseActivity") + ".";

    /// <summary>What it says when a master switch turns <c>ViewDatabaseActivity</c> off.</summary>
    public string ActivityReadOnlyDenial(string readOnlyOption) => ReadOnlyTurnsOff(readOnlyOption, CapabilityOption("ViewDatabaseActivity"));

    /// <summary>What it says when the source policy refuses the database.</summary>
    public string ActivityStorePolicyDenial => "Your account may not see this database's connections. " + ScopePolicyRefused(null);

    /// <summary>What it says when the write policy refuses <c>ViewDatabaseActivity</c>.</summary>
    public string ActivityWritePolicyDenial =>
        "Your account may not see who is using this database. " + WritePolicyRefused("ViewDatabaseActivity") + Scope(null);

    /// <summary>What a relation the login may not read says.</summary>
    public override string NoSelectPrivilege => "The login the studio reads as has no SELECT privilege on it.";

    /// <summary>What a sequence value refused for want of a privilege says.</summary>
    public override string SequenceNoPrivilege => "The login the studio reads as has no USAGE privilege on this sequence, so its value is not read.";

    /// <summary>What stands where a row estimate would: Firebird keeps none, and has no statement that would make one.</summary>
    public override string NoRowEstimate => "not counted";

    /// <summary>The title of <see cref="NoRowEstimate" />.</summary>
    public override string NoRowEstimateTitle => "Firebird keeps no estimate of a table's rows. The rows page counts them.";

    /// <summary>The badge of a computed column, by Firebird's name for it.</summary>
    public override string VirtualColumnBadge => "computed";

    /// <summary>The one kind of user type Firebird has.</summary>
    public override string UserTypeNoun => "domain";

    /// <summary>What a cancelled console statement may still be doing: only the database's owner and SYSDBA may stop one on the server (D58).</summary>
    public override string? CancelledNote =>
        "The studio asked the server to stop it. A login that is neither the database's owner nor SYSDBA may not: the server then works on, "
        + "on Firebird 4.0 and later until the time limit at most, on 3.0 possibly to the statement's end.";
}
