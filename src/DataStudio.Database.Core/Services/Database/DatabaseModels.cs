namespace DataStudio.Database.Services.Database;

/// <summary>What one database object is, as the database browser lists it.</summary>
internal enum DatabaseObjectKind
{
    /// <summary>An ordinary table (<c>relkind r</c>).</summary>
    Table,

    /// <summary>A partitioned table (<c>relkind p</c>); its partitions are counted, never listed.</summary>
    PartitionedTable,

    /// <summary>A view (<c>relkind v</c>).</summary>
    View,

    /// <summary>A materialized view (<c>relkind m</c>).</summary>
    MaterializedView,

    /// <summary>A foreign table (<c>relkind f</c>). Listed with its server's name; its rows are never read.</summary>
    ForeignTable,

    /// <summary>A function (<c>prokind f</c>).</summary>
    Function,

    /// <summary>A procedure (<c>prokind p</c>).</summary>
    Procedure,

    /// <summary>An aggregate (<c>prokind a</c>). It has no body the database will print.</summary>
    Aggregate,

    /// <summary>A window function (<c>prokind w</c>).</summary>
    WindowFunction,

    /// <summary>A trigger a person wrote.</summary>
    Trigger,

    /// <summary>A sequence.</summary>
    Sequence,

    /// <summary>An enum type.</summary>
    EnumType,

    /// <summary>A domain.</summary>
    DomainType,

    /// <summary>A range type.</summary>
    RangeType,

    /// <summary>A composite type of its own (not a table's row type).</summary>
    CompositeType,

    /// <summary>A package: a named set of routines with a header and a body.</summary>
    Package,

    /// <summary>A declared exception, raised by routines.</summary>
    Exception,
}

/// <summary>The browser's kind tabs.</summary>
internal enum DatabaseObjectCategory
{
    /// <summary>Tables, partitioned tables and foreign tables.</summary>
    Tables,

    /// <summary>Views and materialized views.</summary>
    Views,

    /// <summary>Functions, procedures, aggregates and window functions.</summary>
    Functions,

    /// <summary>Triggers.</summary>
    Triggers,

    /// <summary>Sequences.</summary>
    Sequences,

    /// <summary>Enum, domain, range and composite types.</summary>
    Types,

    /// <summary>Packages, where the engine has them.</summary>
    Packages,

    /// <summary>Declared exceptions, where the engine has them.</summary>
    Exceptions,
}

/// <summary>Whose an object is.</summary>
internal enum DatabaseObjectOwner
{
    /// <summary>A visible document type's table. Its rows are browsed in Documents, never raw.</summary>
    StoreDocument,

    /// <summary>One of the event store's own tables. Its rows are browsed in Streams and the Feed.</summary>
    StoreEventStore,

    /// <summary>
    /// A relational object the store manages on the host's behalf - a flat-table projection's table,
    /// <c>EventProjection.SchemaObjects</c>, <c>ExtendedSchemaObjects</c>. Its rows are the host's data and
    /// are browsable, badged "store-managed".
    /// </summary>
    StoreProjectionOrExtended,

    /// <summary>
    /// The store's own bookkeeping, and every <c>mt_</c>-prefixed object in any schema: <c>mt_hilo</c>,
    /// <c>mt_tenant_databases</c> (which holds tenant connection strings), <c>mt_*_sequence</c>, the
    /// <c>mt_</c> functions, an unregistered <c>mt_doc_*</c> table. Never row-browsed.
    /// </summary>
    StoreInfrastructure,

    /// <summary>Anything else: the host's own, or another library's.</summary>
    Other,
}

/// <summary>Which owners a list shows.</summary>
internal enum DatabaseOwnerFilter
{
    /// <summary>Everything.</summary>
    All,

    /// <summary>Only what the store owns.</summary>
    Store,

    /// <summary>Only what the store does not own.</summary>
    Other,
}

/// <summary>Which gate said no - or <see cref="None" />.</summary>
/// <remarks>
/// Each one has a sentence that names what would change it: an option (<c>ReadOnly</c>,
/// <c>Capabilities.BrowseDatabase</c>, <c>BrowsableSchemas</c>), the account (the write policy), or a fact
/// about the object that no option changes.
/// </remarks>
internal enum DatabaseRefusal
{
    /// <summary>Nothing refused.</summary>
    None,

    /// <summary><c>ReadOnly</c> is on.</summary>
    ReadOnly,

    /// <summary><c>Capabilities.BrowseDatabase</c> is off.</summary>
    CapabilityOff,

    /// <summary>The write policy refused this visitor for the database as a whole.</summary>
    WritePolicy,

    /// <summary>The schema is not one <c>BrowsableSchemas</c> admits.</summary>
    SchemaNotBrowsable,

    /// <summary>No such object where the visitor may look.</summary>
    NotFound,

    /// <summary>The store owns it, and its rows are read where the store's rules apply.</summary>
    StoreOwned,

    /// <summary>
    /// A foreign table, or a relation whose rows include one's - a partitioned table with a foreign
    /// partition, a table with a foreign inheritance child, a view reading any of them: reading it would
    /// reach the remote server.
    /// </summary>
    ForeignTable,

    /// <summary>A view that reads a table the host hides with <c>IsDocumentTypeVisible</c>.</summary>
    HiddenDependency,

    /// <summary>The reading role has no <c>SELECT</c> on it.</summary>
    NoPrivilege,

    /// <summary>Its name cannot be quoted safely.</summary>
    Unquotable,

    /// <summary>
    /// The request does not apply to this kind of object: a table's "definition", an aggregate's body.
    /// </summary>
    NotApplicable,

    /// <summary>Something failed, and <c>Reason</c> says what.</summary>
    Unavailable,

    /// <summary>The engine's guard does not read the relation's rows, and <c>Reason</c> says why: reading them could do more than read.</summary>
    NotReadable,

    /// <summary>
    /// The store policy (<c>StoreAuthorizationPolicy</c>) refused this visitor the
    /// store - the resolved one for the database as a whole, or another store whose object this is.
    /// </summary>
    StorePolicy,

    /// <summary>
    /// A view that reads from, or refers to something in, a schema this visitor may not see - so its query
    /// and its rows would show what that schema holds. Also a table (or a view over one) some of whose
    /// partitions or inheritance children are in such a schema: its rows, though not its structure.
    /// </summary>
    WithheldDependency,

    /// <summary>
    /// The store policy refused this visitor the scope the address names - the store, database and tenant as asked -
    /// so nothing of it is shown, its own structure included (H1). Unlike <see cref="StorePolicy" />, which is the policy
    /// refusing the database as a whole while the visitor's own scope still shows its structure.
    /// </summary>
    /// <remarks>
    /// <b>It enumerates nothing.</b> The policy is asked before the store or the database is looked up
    /// (<c>DatabaseAccess.FindStoreAsync</c>, the shared resolver), so a scope it refuses gets this label and the same sentence whether or not the store and the database
    /// exist. A scope the policy passes and that names nothing is <see cref="NotFound" />, and the resolver's own sentence
    /// already says so: the label is taken from the same answer the sentence is, and says nothing the sentence does not.
    /// </remarks>
    ScopeRefused,
}

/// <summary>Whose an object is, and what that lets the page link to.</summary>
/// <param name="Owner">The owner.</param>
/// <param name="StoreKey">The store that declares it, for an object a store declares.</param>
/// <param name="Alias">The collection alias, for <see cref="DatabaseObjectOwner.StoreDocument" />.</param>
/// <param name="RecognisedAs">
/// For <see cref="DatabaseObjectOwner.Other" />, a neutral "recognised by name" hint: <c>Quartz.NET</c>,
/// <c>Wolverine</c>, <c>EF Core</c>, <c>Hangfire</c>, <c>Flyway</c>. A guess from the name, and said as one.
/// </param>
internal sealed record DatabaseObjectOwnership(
    DatabaseObjectOwner Owner,
    string? StoreKey = null,
    string? Alias = null,
    string? RecognisedAs = null)
{
    /// <summary>Whether the store owns it in any of the four ways.</summary>
    public bool IsStore => Owner != DatabaseObjectOwner.Other;
}

/// <summary>Enough to find one object again.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Schema">Its schema - for a trigger, its table's.</param>
/// <param name="Name">Its name.</param>
/// <param name="Arguments">For a routine, its identity arguments: what tells overloads apart.</param>
/// <param name="Table">For a trigger, its table.</param>
internal sealed record DatabaseObjectRef(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    string? Arguments = null,
    string? Table = null)
{
    /// <summary>The tab the kind is listed under.</summary>
    public DatabaseObjectCategory Category => DatabaseObjectKinds.CategoryOf(Kind);
}

/// <summary>Whether an object's rows may be read, and if not, the sentence that says why.</summary>
/// <param name="Allowed">Whether they may.</param>
/// <param name="Refusal">Which gate said no.</param>
/// <param name="Reason">The sentence, naming what would change it.</param>
internal sealed record DatabaseRowAccess(bool Allowed, DatabaseRefusal Refusal, string? Reason)
{
    /// <summary>Rows may be read.</summary>
    public static DatabaseRowAccess Granted { get; } = new(true, DatabaseRefusal.None, null);

    /// <summary>Rows may not be read, and this is why.</summary>
    public static DatabaseRowAccess Refused(DatabaseRefusal refusal, string reason) => new(false, refusal, reason);
}

/// <summary>
/// The per-visitor gate, as a page draws it: what is open, and when something is not, the gate that is
/// shut and the sentence naming it.
/// </summary>
/// <param name="CapabilityEnabled">
/// <c>Capabilities.BrowseDatabase</c> and not <c>ReadOnly</c> - process-wide.
/// </param>
/// <param name="ReadOnly"><c>ReadOnly</c>.</param>
/// <param name="Authorized">
/// Whether the store policy and then the write policy pass this visitor for the database with no tenant;
/// <see langword="null" /> when they were not asked because the capability is off. When it is
/// <see langword="false" />, <paramref name="Refusal" /> names which of the two said no.
/// </param>
/// <param name="BrowsableSchemasConfigured">Whether <c>BrowsableSchemas</c> names anything.</param>
/// <param name="StoreSchemas">The store's own schemas: structure visible without the capability.</param>
/// <param name="BrowsableSchemas">
/// The schemas whose non-store rows and definitions this visitor may read - empty while the gate is shut.
/// </param>
/// <param name="WithheldSchemaCount">
/// How many other schemas exist that this visitor is not shown. A count, never the names.
/// </param>
/// <param name="Refusal">The gate that is shut, or <see cref="DatabaseRefusal.None" />.</param>
/// <param name="Denial">The sentence naming it.</param>
internal sealed record DatabaseAccessState(
    bool CapabilityEnabled,
    bool ReadOnly,
    bool? Authorized,
    bool BrowsableSchemasConfigured,
    IReadOnlyList<string> StoreSchemas,
    IReadOnlyList<string> BrowsableSchemas,
    int WithheldSchemaCount,
    DatabaseRefusal Refusal,
    string? Denial)
{
    private readonly IReadOnlyList<string>? definitionSchemas;
    private readonly DatabaseRefusal? definitionRefusal;
    private readonly string? definitionDenial;
    private readonly bool definitionDenialSet;

    /// <summary>
    /// Whether this visitor can see anything past the store's own structure: the capability is on, the
    /// policy said yes, and <c>BrowsableSchemas</c> names something. <see cref="Refusal" /> says which of
    /// the three is missing when it is not.
    /// </summary>
    /// <remarks>
    /// This is <c>BrowseDatabase</c>'s gate: rows, and everything in a schema only <c>"*"</c> admits. The definitions have
    /// a second way in, <c>ViewDefinitions</c>, and <see cref="DefinitionsOpen" /> is the answer for those.
    /// </remarks>
    public bool IsOpen => Refusal == DatabaseRefusal.None;

    /// <summary>
    /// The schemas whose definitions - and structure - this visitor may read: <see cref="BrowsableSchemas" /> when
    /// <c>BrowseDatabase</c> is open, the schemas <c>BrowsableSchemas</c> names exactly when only <c>ViewDefinitions</c>
    /// is, and empty while neither is. Without a <c>ViewDefinitions</c> answer it is <see cref="BrowsableSchemas" />.
    /// </summary>
    public IReadOnlyList<string> DefinitionSchemas
    {
        get => definitionSchemas ?? BrowsableSchemas;
        init => definitionSchemas = value;
    }

    /// <summary>
    /// The gate that is shut for a definition, or <see cref="DatabaseRefusal.None" />: neither <c>ViewDefinitions</c> nor
    /// <c>BrowseDatabase</c> is open. Without a <c>ViewDefinitions</c> answer it is <see cref="Refusal" />.
    /// </summary>
    public DatabaseRefusal DefinitionRefusal
    {
        get => definitionRefusal ?? Refusal;
        init => definitionRefusal = value;
    }

    /// <summary>The sentence naming <see cref="DefinitionRefusal" />, which names both ways in. Without one, <see cref="Denial" />.</summary>
    public string? DefinitionDenial
    {
        get => definitionDenialSet ? definitionDenial : Denial;
        init
        {
            definitionDenial = value;
            definitionDenialSet = true;
        }
    }

    /// <summary>
    /// Whether this visitor can read a definition somewhere: <c>BrowseDatabase</c> or <c>ViewDefinitions</c> is open, and
    /// <c>BrowsableSchemas</c> names something. <see cref="DefinitionRefusal" /> says which is missing when it is not.
    /// </summary>
    public bool DefinitionsOpen => DefinitionRefusal == DatabaseRefusal.None;

    /// <summary>Nothing known yet: the state before a read, or after one failed.</summary>
    public static DatabaseAccessState Unknown { get; } =
        new(false, false, null, false, [], [], 0, DatabaseRefusal.Unavailable, null);
}

/// <summary>One schema in the browser's rail.</summary>
/// <param name="Name">The schema name.</param>
/// <param name="IsStoreSchema">Whether the store declares it - the rail's <b>M</b> flag.</param>
/// <param name="RowsBrowsable">Whether this visitor may read non-store rows and definitions in it.</param>
/// <param name="Tables">Tables, partitioned tables and foreign tables.</param>
/// <param name="Views">Views and materialized views.</param>
/// <param name="Functions">Routines of every kind.</param>
/// <param name="Triggers">Triggers.</param>
/// <param name="Sequences">Sequences.</param>
/// <param name="Types">Types.</param>
/// <param name="Packages">Packages, where the engine has them.</param>
/// <param name="Exceptions">Declared exceptions, where the engine has them.</param>
internal sealed record DatabaseSchemaSummary(
    string Name,
    bool IsStoreSchema,
    bool RowsBrowsable,
    int Tables,
    int Views,
    int Functions,
    int Triggers,
    int Sequences,
    int Types,
    int Packages = 0,
    int Exceptions = 0)
{
    /// <summary>The count for one tab.</summary>
    public int CountOf(DatabaseObjectCategory category) => category switch
    {
        DatabaseObjectCategory.Tables => Tables,
        DatabaseObjectCategory.Views => Views,
        DatabaseObjectCategory.Functions => Functions,
        DatabaseObjectCategory.Triggers => Triggers,
        DatabaseObjectCategory.Sequences => Sequences,
        DatabaseObjectCategory.Types => Types,
        DatabaseObjectCategory.Packages => Packages,
        DatabaseObjectCategory.Exceptions => Exceptions,
        _ => 0,
    };
}

/// <summary>The browser's landing answer: the schemas this visitor may see, and the gate.</summary>
/// <param name="Schemas">The visible schemas with their counts, the store's own first.</param>
/// <param name="Access">The gate.</param>
/// <param name="Truncated">Whether a kind hit the catalog cap somewhere, so a count is a floor.</param>
/// <param name="Refusal">Why nothing could be read, or <see cref="DatabaseRefusal.None" />.</param>
/// <param name="Reason">The sentence, when something could not be read.</param>
internal sealed record DatabaseBrowserOverview(
    IReadOnlyList<DatabaseSchemaSummary> Schemas,
    DatabaseAccessState Access,
    bool Truncated,
    DatabaseRefusal Refusal,
    string? Reason)
{
    /// <summary>Nothing could be read, and this is why.</summary>
    public static DatabaseBrowserOverview Unavailable(string reason, DatabaseRefusal refusal = DatabaseRefusal.Unavailable, DatabaseAccessState? access = null) =>
        new([], access ?? DatabaseAccessState.Unknown, false, refusal, reason);
}

/// <summary>What one list shows.</summary>
/// <param name="Category">The kind tab.</param>
/// <param name="Schema">One schema, or <see langword="null" /> for every visible one.</param>
/// <param name="Owner">Which owners.</param>
/// <param name="NameFilter">A case-insensitive substring of the name, or <see langword="null" />.</param>
/// <param name="Limit">How many rows at most; the service clamps it.</param>
internal sealed record DatabaseObjectQuery(
    DatabaseObjectCategory Category,
    string? Schema = null,
    DatabaseOwnerFilter Owner = DatabaseOwnerFilter.All,
    string? NameFilter = null,
    int? Limit = null);

/// <summary>How many objects of a list's kind each owner filter would show.</summary>
/// <param name="All">Everything that matched.</param>
/// <param name="Store">What the store owns.</param>
/// <param name="Other">What it does not.</param>
internal sealed record DatabaseOwnerCounts(int All, int Store, int Other)
{
    /// <summary>Nothing.</summary>
    public static DatabaseOwnerCounts None { get; } = new(0, 0, 0);
}

/// <summary>One list, bounded.</summary>
/// <param name="Query">What was asked, after clamping.</param>
/// <param name="Items">The objects, at most <see cref="Limit" />.</param>
/// <param name="Counts">The owner filter's counts over everything that matched the rest of the query.</param>
/// <param name="Truncated">Whether there were more than were read or shown - "refine the filter".</param>
/// <param name="Limit">The cap that applied.</param>
/// <param name="Access">The gate.</param>
/// <param name="Refusal">Why the list is empty because of a gate or a failure.</param>
/// <param name="Reason">The sentence.</param>
internal sealed record DatabaseObjectList(
    DatabaseObjectQuery Query,
    IReadOnlyList<DatabaseObjectSummary> Items,
    DatabaseOwnerCounts Counts,
    bool Truncated,
    int Limit,
    DatabaseAccessState Access,
    DatabaseRefusal Refusal,
    string? Reason)
{
    /// <summary>Nothing listed, and this is why.</summary>
    public static DatabaseObjectList Refused(
        DatabaseObjectQuery query,
        DatabaseRefusal refusal,
        string reason,
        DatabaseAccessState? access = null) =>
        new(query, [], DatabaseOwnerCounts.None, false, query.Limit ?? 0, access ?? DatabaseAccessState.Unknown, refusal, reason);
}

/// <summary>One object in a list. The derived record carries what its kind has.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether the studio can put its name (and its schema's) into SQL safely.</param>
internal abstract record DatabaseObjectSummary(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable)
{
    /// <summary>Enough to find it again.</summary>
    public virtual DatabaseObjectRef Ref => new(Kind, Schema, Name);

    /// <summary>Its tab.</summary>
    public DatabaseObjectCategory Category => DatabaseObjectKinds.CategoryOf(Kind);
}

/// <summary>A table, view, materialized view or foreign table.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether its schema and name can be quoted.</param>
/// <param name="EstimatedRows"><c>reltuples</c>, or <see langword="null" /> when the database has no estimate.</param>
/// <param name="SizeBytes">An estimate from <c>relpages</c>, or <see langword="null" /> where the engine does not know it (shown as unknown, never as zero).</param>
/// <param name="HasPrimaryKey">Whether it has a primary key.</param>
/// <param name="ForeignKeysOut">Its foreign keys, those into a hidden type's table excepted.</param>
/// <param name="ForeignKeysIn">Foreign keys pointing at it from tables this visitor may see.</param>
/// <param name="PartitionCount">
/// Its partitions, rolled up - or <see langword="null" /> while the gate is shut: a per-tenant partition count
/// is the number of tenants, so it is not structure the store's own schemas give away for free (DB-1 review
/// F9). <paramref name="Kind" /> still says it is partitioned.
/// </param>
/// <param name="Unlogged">Whether it is unlogged.</param>
/// <param name="Populated">For a materialized view, whether it has ever been refreshed.</param>
/// <param name="RowSecurity">Whether row-level security is on.</param>
/// <param name="ForeignServer">For a foreign table, the server's name - and nothing else about it.</param>
/// <param name="Readable">Whether the reading role (<c>SqlConsoleRole</c>, or the store's) may select from it.</param>
/// <param name="Rows">Whether this visitor may read its rows, and why not.</param>
/// <param name="DefinitionAvailable">For a view or materialized view, whether this visitor may read its query; for a table, whether the engine keeps its definition and this visitor may read it.</param>
/// <param name="Storage">How the engine stores it, where that matters (<see cref="RelationStorage" />); <see langword="null" /> for an engine with nothing to say.</param>
internal sealed record DatabaseRelationSummary(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable,
    long? EstimatedRows,
    long? SizeBytes,
    bool HasPrimaryKey,
    int ForeignKeysOut,
    int ForeignKeysIn,
    int? PartitionCount,
    bool Unlogged,
    bool Populated,
    bool RowSecurity,
    string? ForeignServer,
    bool Readable,
    DatabaseRowAccess Rows,
    bool DefinitionAvailable,
    RelationStorage? Storage = null)
    : DatabaseObjectSummary(Kind, Schema, Name, Ownership, Comment, Quotable);

/// <summary>A function, procedure, aggregate or window function.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether its schema and name can be quoted.</param>
/// <param name="IdentityArguments">What tells this overload apart.</param>
/// <param name="Result">What it returns; <see langword="null" /> for a procedure.</param>
/// <param name="Language">Its language.</param>
/// <param name="Volatility"><c>immutable</c>, <c>stable</c> or <c>volatile</c>, or the engine's own word (<see cref="CatalogRoutine.VolatilityWord" />).</param>
/// <param name="SecurityDefiner">Whether it runs as its owner.</param>
/// <param name="SearchPathPinned">Whether it sets <c>search_path</c> - the check a SECURITY DEFINER function needs.</param>
/// <param name="Config">Its <c>SET</c> clauses.</param>
/// <param name="DefinitionAvailable">
/// Whether this visitor may read its body: never for an aggregate, which has none the database will print,
/// and otherwise per the gate.
/// </param>
internal sealed record DatabaseRoutineSummary(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable,
    string IdentityArguments,
    string? Result,
    string Language,
    string Volatility,
    bool SecurityDefiner,
    bool SearchPathPinned,
    IReadOnlyList<string> Config,
    bool DefinitionAvailable)
    : DatabaseObjectSummary(Kind, Schema, Name, Ownership, Comment, Quotable)
{
    /// <inheritdoc />
    public override DatabaseObjectRef Ref => new(Kind, Schema, Name, IdentityArguments);

    /// <summary>Whether it is SECURITY DEFINER without a pinned <c>search_path</c> - the badge-worthy case. Never where the engine has no <c>search_path</c>.</summary>
    public bool UnpinnedSecurityDefiner => SecurityDefiner && !SearchPathPinned && DefinerNote is null;

    /// <summary>What a SECURITY DEFINER routine means in an engine with no <c>search_path</c> (<see cref="CatalogRoutine.DefinerNote" />).</summary>
    public string? DefinerNote { get; init; }

    /// <summary>Whether it says nothing of whose rights it runs with (<see cref="CatalogRoutine.SecurityUnstated" />).</summary>
    public bool SecurityUnstated { get; init; }
}

/// <summary>A trigger.</summary>
/// <param name="Kind">Always <see cref="DatabaseObjectKind.Trigger" />.</param>
/// <param name="Schema">Its table's schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is - by its own name, not its table's.</param>
/// <param name="Comment">Unused; triggers are listed without comments.</param>
/// <param name="Quotable">Whether its names can be quoted.</param>
/// <param name="Table">Its table.</param>
/// <param name="TableOwnership">Whose the table is.</param>
/// <param name="Timing"><c>BEFORE</c>, <c>AFTER</c> or <c>INSTEAD OF</c>.</param>
/// <param name="Events"><c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c>, <c>TRUNCATE</c>.</param>
/// <param name="ForEachRow">Row-level rather than statement-level.</param>
/// <param name="Enabled">Whether it fires in an ordinary session (<see cref="DatabaseTriggerState.Enabled" /> or <see cref="DatabaseTriggerState.Always" />).</param>
/// <param name="EnabledMode">Whether and when it fires.</param>
/// <param name="FunctionSchema">Its function's schema, <see langword="null" /> when that schema is not one this visitor may see, or empty where the engine's triggers call no function (nothing is withheld).</param>
/// <param name="FunctionName">Its function's name, <see langword="null" /> likewise, or empty with an empty schema.</param>
/// <param name="IsConstraintTrigger">Whether it is a <c>CONSTRAINT TRIGGER</c>.</param>
/// <param name="DefinitionAvailable">Whether this visitor may read its definition.</param>
internal sealed record DatabaseTriggerSummary(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable,
    string Table,
    DatabaseObjectOwnership TableOwnership,
    string Timing,
    IReadOnlyList<string> Events,
    bool ForEachRow,
    bool Enabled,
    DatabaseTriggerState EnabledMode,
    string? FunctionSchema,
    string? FunctionName,
    bool IsConstraintTrigger,
    bool DefinitionAvailable)
    : DatabaseObjectSummary(Kind, Schema, Name, Ownership, Comment, Quotable)
{
    /// <inheritdoc />
    public override DatabaseObjectRef Ref => new(Kind, Schema, Name, null, Table);

    /// <summary>What the engine says of it that the grid has no column for (<see cref="CatalogTrigger.Notes" />).</summary>
    public IReadOnlyList<ColumnTypeNote> Notes { get; init; } = [];
}

/// <summary>A sequence.</summary>
/// <param name="Kind">Always <see cref="DatabaseObjectKind.Sequence" />.</param>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether its names can be quoted.</param>
/// <param name="DataType">Its type.</param>
/// <param name="Start">Where it starts.</param>
/// <param name="Increment">Its step.</param>
/// <param name="Minimum">Its minimum.</param>
/// <param name="Maximum">Its maximum.</param>
/// <param name="Cycles">Whether it wraps.</param>
/// <param name="CanReadValue">
/// Whether this visitor may ask for its value (<c>IDatabaseObjectService.GetSequenceValueAsync</c>): the
/// reading role has <c>SELECT</c> or <c>USAGE</c> on it, and the gate allows reading the object's data -
/// always for the store's own, by name, in the store's schemas.
/// </param>
/// <param name="LastValue">
/// Always <see langword="null" /> in a list: reading a sequence's value locks it, so the value is asked for
/// one sequence at a time. Kept for the shape's sake.
/// </param>
/// <param name="OwnerSchema">The owning column's table's schema, when owned and visible.</param>
/// <param name="OwnerTable">The owning table, when owned and visible.</param>
/// <param name="OwnerColumn">The owning column, when owned and visible.</param>
/// <param name="OwnedOutsideView">Whether it is owned by a column of a table this visitor may not see.</param>
/// <param name="RolledUp">
/// For <c>mt_events_sequence</c>: how many per-tenant <c>mt_events_sequence_&lt;tenant&gt;</c> sequences
/// were rolled into it rather than listed, since their names are the tenant list - or
/// <see langword="null" /> while the gate is shut, since their number is the number of tenants (DB-1 review
/// F9).
/// </param>
internal sealed record DatabaseSequenceSummary(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable,
    string DataType,
    long Start,
    long Increment,
    long Minimum,
    long Maximum,
    bool Cycles,
    bool CanReadValue,
    long? LastValue,
    string? OwnerSchema,
    string? OwnerTable,
    string? OwnerColumn,
    bool OwnedOutsideView,
    int? RolledUp)
    : DatabaseObjectSummary(Kind, Schema, Name, Ownership, Comment, Quotable);

/// <summary>One attribute of a composite type.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type.</param>
internal sealed record DatabaseTypeAttribute(string Name, string Type);

/// <summary>An enum, domain, range or composite type - described, not printed as DDL.</summary>
/// <remarks>
/// The description is a definition, gated like one: when <see cref="DefinitionAvailable" /> is
/// <see langword="false" /> the base type, default, labels, checks, attributes and subtype are empty and only
/// the name, kind and owner are shown.
/// </remarks>
/// <param name="Kind">What it is.</param>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether its names can be quoted.</param>
/// <param name="BaseType">A domain's base type.</param>
/// <param name="NotNull">A domain's <c>NOT NULL</c>.</param>
/// <param name="Default">A domain's default.</param>
/// <param name="Labels">An enum's labels, in order.</param>
/// <param name="Checks">A domain's checks.</param>
/// <param name="Attributes">A composite's attributes.</param>
/// <param name="RangeSubtype">A range's subtype.</param>
/// <param name="UsedByColumns">How many columns use it directly.</param>
/// <param name="DefinitionAvailable">Whether this visitor may read its description.</param>
internal sealed record DatabaseTypeSummary(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable,
    string? BaseType,
    bool NotNull,
    string? Default,
    IReadOnlyList<string> Labels,
    IReadOnlyList<string> Checks,
    IReadOnlyList<DatabaseTypeAttribute> Attributes,
    string? RangeSubtype,
    int UsedByColumns,
    bool DefinitionAvailable)
    : DatabaseObjectSummary(Kind, Schema, Name, Ownership, Comment, Quotable);

/// <summary>Whether a column is an identity column, and which kind.</summary>
internal enum DatabaseIdentityKind
{
    /// <summary>Not an identity column.</summary>
    None,

    /// <summary><c>GENERATED ALWAYS AS IDENTITY</c>.</summary>
    Always,

    /// <summary><c>GENERATED BY DEFAULT AS IDENTITY</c>.</summary>
    ByDefault,
}

/// <summary>One column of a relation.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Position">Its <c>attnum</c>.</param>
/// <param name="Type">Its type, as <c>format_type</c> spells it.</param>
/// <param name="Nullable">Whether it accepts null.</param>
/// <param name="Default">Its default, or a generated column's expression.</param>
/// <param name="Identity">Whether it is an identity column.</param>
/// <param name="Generated">Whether it is a generated column, stored or (from server version 18) virtual; <see cref="DatabaseColumnInfo.GeneratedVirtual" /> says which.</param>
/// <param name="Sortable">Whether its type has a default btree operator class - what lets it be sorted and compared.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether its name can be quoted.</param>
/// <param name="Vector">
/// For a pgvector column, its type and declared dimensions, from the catalog - never from a value; otherwise
/// <see langword="null" />.
/// </param>
internal sealed record DatabaseColumnInfo(
    string Name,
    int Position,
    string Type,
    bool Nullable,
    string? Default,
    DatabaseIdentityKind Identity,
    bool Generated,
    bool Sortable,
    string? Comment,
    bool Quotable,
    PgVectorColumn? Vector = null)
{
    /// <summary>
    /// Whether <see cref="Generated" /> is a <em>virtual</em> generated column (<c>attgenerated = 'v'</c>, server version 18+):
    /// computed when it is read, never stored. <see langword="false" /> for a stored one, and for every column below 18.
    /// </summary>
    public bool GeneratedVirtual { get; init; }

    /// <summary>What the catalog says of the column's type beyond its spelling (a uuid's version, a size left undeclared), or <see langword="null" /> when the studio knows nothing more.</summary>
    public ColumnTypeNote? TypeNote { get; init; }

    /// <summary>
    /// What the row filter says of a <c>~</c> search on this column, which the engine cannot read as text, or <see langword="null" /> where it can be searched.
    /// </summary>
    public string? NotSearched { get; init; }

    /// <summary>
    /// Why the engine's guard keeps this column out of every statement, or <see langword="null" /> when it does not. A column left out is neither <see cref="Quotable" /> nor
    /// <see cref="Sortable" />, so nothing puts it into SQL; this is what a page says of it.
    /// </summary>
    public string? LeftOut { get; init; }
}

/// <summary>Where a relation's row key came from.</summary>
internal enum DatabaseRowKeySource
{
    /// <summary>The primary key.</summary>
    PrimaryKey,

    /// <summary>A valid, unconditional unique index over plain NOT NULL columns.</summary>
    UniqueIndex,
}

/// <summary>The columns that identify one row, which is what keyset paging and row detail need.</summary>
/// <param name="Source">Where it came from.</param>
/// <param name="IndexName">The index behind it.</param>
/// <param name="Columns">The key columns, in index order.</param>
internal sealed record DatabaseRowKey(DatabaseRowKeySource Source, string IndexName, IReadOnlyList<string> Columns);

/// <summary>What kind of constraint.</summary>
internal enum DatabaseConstraintKind
{
    /// <summary>A primary key.</summary>
    PrimaryKey,

    /// <summary>A unique constraint.</summary>
    Unique,

    /// <summary>A check constraint.</summary>
    Check,

    /// <summary>An exclusion constraint.</summary>
    Exclusion,

    /// <summary>A constraint trigger's constraint.</summary>
    ConstraintTrigger,

    /// <summary>Anything newer than this list.</summary>
    Other,
}

/// <summary>One constraint that is not a foreign key.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Kind">What kind.</param>
/// <param name="Definition"><c>pg_get_constraintdef</c>.</param>
/// <param name="Temporal">
/// Whether it is declared <c>WITHOUT OVERLAPS</c> (server version 18+, <c>pg_constraint.conperiod</c>): a primary key or unique
/// constraint whose last column is a range that may not overlap for equal other columns. <see langword="false" /> below 18.
/// </param>
internal sealed record DatabaseConstraintInfo(string Name, DatabaseConstraintKind Kind, string Definition, bool Temporal = false);

/// <summary>One index.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Definition"><c>pg_get_indexdef</c>.</param>
/// <param name="IsPrimary">Whether it backs the primary key.</param>
/// <param name="IsUnique">Whether it is unique.</param>
/// <param name="IsValid">Whether it is valid (a failed concurrent build is not).</param>
/// <param name="IsPartial">Whether it has a predicate.</param>
/// <param name="KeyColumns">Its key columns, <see langword="null" /> for an expression; never an <c>INCLUDE</c> column.</param>
/// <param name="AccessMethod">Its access method: <c>btree</c>, <c>gin</c>, <c>hnsw</c>...</param>
/// <param name="Vector">For a pgvector HNSW or IVFFlat index, its operator classes and build parameters; otherwise <see langword="null" />.</param>
/// <param name="SizeBytes">An estimate: <c>relpages</c> times the block size.</param>
/// <param name="Scans">The index's scan count, <c>idx_scan</c>.</param>
/// <param name="LastScan">When it was last scanned, from server version 16.</param>
/// <param name="TuplesRead">Index entries read, <c>idx_tup_read</c>.</param>
/// <param name="TuplesFetched">Table rows fetched, <c>idx_tup_fetch</c>.</param>
/// <param name="IsReady">Whether it takes writes (<c>indisready</c>).</param>
internal sealed record DatabaseIndexInfo(
    string Name,
    string Definition,
    bool IsPrimary,
    bool IsUnique,
    bool IsValid,
    bool IsPartial,
    IReadOnlyList<string?> KeyColumns,
    string AccessMethod = "btree",
    PgVectorIndex? Vector = null,
    long? SizeBytes = null,
    long? Scans = null,
    DateTimeOffset? LastScan = null,
    long? TuplesRead = null,
    long? TuplesFetched = null,
    bool IsReady = true)
{
    /// <summary>Whether the database keeps its definition and neither updates nor uses it (<see cref="CatalogIndex.Inactive" />).</summary>
    public bool Inactive { get; init; }

    /// <summary>What the engine says of it beyond the badges every engine has.</summary>
    public IReadOnlyList<ColumnTypeNote> Notes { get; init; } = [];

    /// <summary>What a page says instead of a name the database lists none by (<see cref="CatalogIndex.ShownName" />), or <see langword="null" />.</summary>
    public string? ShownName { get; init; }
}

/// <summary>A package in a list.</summary>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether its names can be quoted.</param>
/// <param name="HasBody">Whether it has a body.</param>
/// <param name="DefinitionAvailable">Whether this visitor may read its header and body.</param>
internal sealed record DatabasePackageSummary(
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable,
    bool HasBody,
    bool DefinitionAvailable)
    : DatabaseObjectSummary(DatabaseObjectKind.Package, Schema, Name, Ownership, Comment, Quotable);

/// <summary>A declared exception in a list.</summary>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Ownership">Whose it is.</param>
/// <param name="Comment">Its comment.</param>
/// <param name="Quotable">Whether its names can be quoted.</param>
/// <param name="Number">The number the database gave it.</param>
/// <param name="Message">Its message, or <see langword="null" /> when it has none or the visitor may not read definitions here.</param>
/// <param name="DefinitionAvailable">Whether this visitor may read its definition.</param>
internal sealed record DatabaseExceptionSummary(
    string Schema,
    string Name,
    DatabaseObjectOwnership Ownership,
    string? Comment,
    bool Quotable,
    int Number,
    string? Message,
    bool DefinitionAvailable)
    : DatabaseObjectSummary(DatabaseObjectKind.Exception, Schema, Name, Ownership, Comment, Quotable);

/// <summary>One object on one side of another's dependencies, as a page shows it (<see cref="CatalogDependency" />).</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Schema">Its schema, or <see langword="null" /> when this visitor may not see it.</param>
/// <param name="Name">Its name, or <see langword="null" /> likewise.</param>
/// <param name="Part">The column or routine involved.</param>
/// <param name="Through">What holds the dependency on the using side.</param>
/// <param name="Table">For a trigger, the table it is on; empty for one on the database.</param>
/// <param name="Visible">Whether it is named.</param>
internal sealed record DatabaseDependencyInfo(
    DatabaseObjectKind Kind,
    string? Schema,
    string? Name,
    string? Part,
    string? Through,
    string? Table,
    bool Visible);

/// <summary>What an object uses and what uses it, direct only.</summary>
/// <param name="Uses">What it uses.</param>
/// <param name="UsedBy">What uses it.</param>
/// <param name="Truncated">Whether either list was cut.</param>
/// <param name="Unread">Why neither list could be read, where they could not: both are then empty.</param>
internal sealed record DatabaseUses(
    IReadOnlyList<DatabaseDependencyInfo> Uses,
    IReadOnlyList<DatabaseDependencyInfo> UsedBy,
    bool Truncated,
    string? Unread = null);

/// <summary>One foreign key, seen from one end.</summary>
/// <param name="Name">The constraint name.</param>
/// <param name="Schema">The pointing table's schema.</param>
/// <param name="Table">The pointing table.</param>
/// <param name="Columns">The pointing columns.</param>
/// <param name="LinkedSchema">The referenced table's schema, or <see langword="null" /> when this visitor may not see it.</param>
/// <param name="LinkedTable">The referenced table, or <see langword="null" /> likewise.</param>
/// <param name="LinkedColumns">The referenced columns - empty when the table is not named.</param>
/// <param name="LinkedVisible">Whether the referenced end is one this visitor may see.</param>
/// <param name="OtherEndOwnership">Whose the far end is, when it is visible.</param>
/// <param name="Validated"><see langword="false" /> for a <c>NOT VALID</c> key.</param>
/// <param name="OnDelete">The delete action, in SQL words (<c>no action</c>, <c>cascade</c>, ...).</param>
/// <param name="OnUpdate">The update action, likewise.</param>
internal sealed record DatabaseForeignKeyInfo(
    string Name,
    string Schema,
    string Table,
    IReadOnlyList<string> Columns,
    string? LinkedSchema,
    string? LinkedTable,
    IReadOnlyList<string> LinkedColumns,
    bool LinkedVisible,
    DatabaseObjectOwnership? OtherEndOwnership,
    bool Validated,
    string OnDelete,
    string OnUpdate)
{
    /// <summary>
    /// Whether an index on the pointing table serves its lookup - <see langword="false" /> only when none leads with any of
    /// its columns (<c>ForeignKeyCoverage.Judge</c>, T15's rule, W5-B1) - or <see langword="null" /> when that was not read,
    /// so the Keys tab says nothing either way.
    /// </summary>
    public bool? Covered { get; init; }

    /// <summary>
    /// Whether the last column of each side is a <c>PERIOD</c> (server version 18+, <c>pg_constraint.conperiod</c>): a temporal
    /// foreign key, which references a <c>WITHOUT OVERLAPS</c> key and holds while the referencing range is covered by the
    /// referenced ones. <see langword="false" /> below 18.
    /// </summary>
    public bool Period { get; init; }

    /// <summary>
    /// <paramref name="columns" /> as the key spells them: comma-separated, with a <c>PERIOD</c> key's last one
    /// <c>PERIOD column</c>, as <c>FOREIGN KEY (id, PERIOD valid_at)</c> is written.
    /// </summary>
    /// <param name="columns">This end's columns, <see cref="Columns" /> or <see cref="LinkedColumns" />.</param>
    public string ColumnText(IReadOnlyList<string> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        return Period && columns.Count > 0
            ? string.Join(", ", columns.Take(columns.Count - 1).Append("PERIOD " + columns[^1]))
            : string.Join(", ", columns);
    }
}

/// <summary>One relation a view reads.</summary>
/// <param name="Schema">Its schema, or <see langword="null" /> when this visitor may not see it.</param>
/// <param name="Name">Its name, or <see langword="null" /> likewise.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Depth">One when the view reads it directly.</param>
/// <param name="Visible">Whether it is named.</param>
/// <param name="Ownership">Whose it is, when named.</param>
internal sealed record DatabaseViewDependency(
    string? Schema,
    string? Name,
    DatabaseObjectKind Kind,
    int Depth,
    bool Visible,
    DatabaseObjectOwnership? Ownership);

/// <summary>Everything the object detail view shows about one relation.</summary>
/// <param name="Relation">The relation, or <see langword="null" /> when it could not be shown.</param>
/// <param name="Columns">Its columns.</param>
/// <param name="RowKey">Its row key, or <see langword="null" /> when it has none.</param>
/// <param name="Constraints">Its constraints, foreign keys excepted.</param>
/// <param name="Indexes">Its indexes.</param>
/// <param name="Triggers">Its triggers.</param>
/// <param name="ForeignKeysOut">Its foreign keys.</param>
/// <param name="ForeignKeysIn">Keys pointing at it from tables this visitor may see.</param>
/// <param name="Dependencies">For a view, what it reads.</param>
/// <param name="Access">The gate.</param>
/// <param name="Refusal">Why <see cref="Relation" /> is missing.</param>
/// <param name="Reason">The sentence.</param>
internal sealed record DatabaseObjectDetail(
    DatabaseRelationSummary? Relation,
    IReadOnlyList<DatabaseColumnInfo> Columns,
    DatabaseRowKey? RowKey,
    IReadOnlyList<DatabaseConstraintInfo> Constraints,
    IReadOnlyList<DatabaseIndexInfo> Indexes,
    IReadOnlyList<DatabaseTriggerSummary> Triggers,
    IReadOnlyList<DatabaseForeignKeyInfo> ForeignKeysOut,
    IReadOnlyList<DatabaseForeignKeyInfo> ForeignKeysIn,
    IReadOnlyList<DatabaseViewDependency> Dependencies,
    DatabaseAccessState Access,
    DatabaseRefusal Refusal,
    string? Reason)
{
    /// <summary>Whether there is a relation to show.</summary>
    public bool Found => Relation is not null;

    /// <summary>What it uses and what uses it, or <see langword="null" /> where the engine records no dependencies, and no tab is drawn.</summary>
    public DatabaseUses? Uses { get; init; }

    /// <summary>Nothing to show, and this is why.</summary>
    public static DatabaseObjectDetail Unavailable(
        DatabaseRefusal refusal,
        string reason,
        DatabaseAccessState? access = null) =>
        new(null, [], null, [], [], [], [], [], [], access ?? DatabaseAccessState.Unknown, refusal, reason);
}

/// <summary>A definition, or why it cannot be shown.</summary>
/// <param name="Ref">What was asked for.</param>
/// <param name="Sql">View SQL, a function body, a trigger definition - or <see langword="null" />.</param>
/// <param name="Type">For a type, its description instead of text.</param>
/// <param name="Refusal">Why there is nothing, or <see cref="DatabaseRefusal.None" />.</param>
/// <param name="Reason">The sentence.</param>
internal sealed record DatabaseObjectDefinition(
    DatabaseObjectRef Ref,
    string? Sql,
    DatabaseTypeSummary? Type,
    DatabaseRefusal Refusal,
    string? Reason)
{
    /// <summary>Whether there is something to show.</summary>
    public bool Found => Refusal == DatabaseRefusal.None && (Sql is not null || Type is not null);

    /// <summary>Whether the text was composed from the catalog rather than kept by the database (<see cref="CatalogDefinition.Composed" />).</summary>
    public bool Composed { get; init; }

    /// <summary>Nothing to show, and this is why.</summary>
    public static DatabaseObjectDefinition Unavailable(DatabaseObjectRef reference, DatabaseRefusal refusal, string reason) =>
        new(reference, null, null, refusal, reason);
}

/// <summary>A sequence's last value, read on demand, or why it cannot be shown.</summary>
/// <param name="Ref">The sequence asked about.</param>
/// <param name="LastValue">
/// Its last value, or <see langword="null" /> - with <see cref="Refusal" /> <see cref="DatabaseRefusal.None" />
/// - when it has never been called.
/// </param>
/// <param name="Refusal">Why there is no value, or <see cref="DatabaseRefusal.None" />.</param>
/// <param name="Reason">The sentence.</param>
internal sealed record DatabaseSequenceValue(
    DatabaseObjectRef Ref,
    long? LastValue,
    DatabaseRefusal Refusal,
    string? Reason)
{
    /// <summary>Whether the value was read - it may still be <see langword="null" />, for a sequence never called.</summary>
    public bool Found => Refusal == DatabaseRefusal.None;

    /// <summary>
    /// What its headroom is judged by, read with the value (W5-B1): the sequence's own range and step, the columns it feeds,
    /// and when it was read - or <see langword="null" /> where none was read.
    /// </summary>
    public SequenceHeadroomFacts? Headroom { get; init; }

    /// <summary>No value, and this is why.</summary>
    public static DatabaseSequenceValue Unavailable(DatabaseObjectRef reference, DatabaseRefusal refusal, string reason) =>
        new(reference, null, refusal, reason);
}

/// <summary>What a sequence's headroom is judged by, read beside its value - every part of it from the catalog (W5-B1).</summary>
/// <param name="DataType">The sequence's own type.</param>
/// <param name="Start"><c>seqstart</c>.</param>
/// <param name="Increment"><c>seqincrement</c>: negative for a descending sequence.</param>
/// <param name="Minimum"><c>seqmin</c>.</param>
/// <param name="Maximum"><c>seqmax</c>.</param>
/// <param name="Cycles"><c>seqcycle</c>: it wraps at its limit rather than failing.</param>
/// <param name="ColumnTypes">The types of the columns it feeds, or <see langword="null" />.</param>
/// <param name="ColumnMaximum">
/// The narrowest of those columns' ranges' maximum - an <c>integer</c> column on a <c>bigint</c> sequence is judged against
/// <c>integer</c>'s - or <see langword="null" /> for none.
/// </param>
/// <param name="ReadAt">When it was read, by the server's clock.</param>
internal sealed record SequenceHeadroomFacts(
    string DataType,
    long Start,
    long Increment,
    long Minimum,
    long Maximum,
    bool Cycles,
    string? ColumnTypes,
    long? ColumnMaximum,
    DateTimeOffset ReadAt);

/// <summary>How far a sequence is through the range it may use, and - from two reads - how long it has left.</summary>
/// <param name="Used">The share of the range used.</param>
/// <param name="Limit">The value it fails at: the narrower of its own limit and its columns' range.</param>
/// <param name="LimitIsColumn">Whether the limit is a column's range rather than the sequence's own.</param>
/// <param name="Remaining">How many more values it can hand out before the limit.</param>
/// <param name="PerSecond">How many values a second it handed out between the two reads, or <see langword="null" /> for one read.</param>
/// <param name="Left">At that rate, how long until the limit, or <see langword="null" />.</param>
internal sealed record SequenceHeadroomReading(double Used, long Limit, bool LimitIsColumn, double Remaining, double? PerSecond, TimeSpan? Left);

/// <summary>A sequence's headroom, from its value and its catalog row - pure, for the Sequences list's on-demand read (W5-B1).</summary>
internal static class SequenceHeadroom
{
    /// <summary>
    /// The headroom of a sequence whose last value is <paramref name="lastValue" /> (<see langword="null" /> for one never
    /// called), and - with <paramref name="previous" />, an earlier read in this session - its rate and time left.
    /// </summary>
    /// <param name="lastValue">The value just read.</param>
    /// <param name="facts">Its range, step and columns, read with it.</param>
    /// <param name="previous">An earlier read of the same sequence: its value and when.</param>
    public static SequenceHeadroomReading Of(long? lastValue, SequenceHeadroomFacts facts, (long? Value, DateTimeOffset At)? previous = null)
    {
        ArgumentNullException.ThrowIfNull(facts);

        bool ascending = facts.Increment >= 0;
        long? columnMinimum = facts.ColumnMaximum is { } maximum ? -maximum - 1 : null;

        long limit = ascending
            ? Math.Min(facts.Maximum, facts.ColumnMaximum ?? long.MaxValue)
            : Math.Max(facts.Minimum, columnMinimum ?? long.MinValue);
        bool limitIsColumn = ascending
            ? facts.ColumnMaximum is { } columnMax && columnMax < facts.Maximum
            : columnMinimum is { } columnMin && columnMin > facts.Minimum;

        // Never called: nothing used yet - the first value is the start.
        double value = lastValue ?? ((double) facts.Start - facts.Increment);
        double origin = ascending ? facts.Minimum : facts.Maximum;
        double span = Math.Abs((double) limit - origin);
        double used = lastValue is null ? 0 : span <= 0 ? 1 : Math.Clamp(Math.Abs(value - origin) / span, 0, 1);
        double remaining = Math.Max(0, ascending ? limit - value : value - limit);

        double? perSecond = null;
        TimeSpan? left = null;

        if (previous is { } earlier && facts.ReadAt > earlier.At)
        {
            double before = earlier.Value ?? ((double) facts.Start - facts.Increment);
            double moved = ascending ? value - before : before - value;
            double seconds = (facts.ReadAt - earlier.At).TotalSeconds;

            if (moved >= 0 && seconds > 0)
            {
                perSecond = moved / seconds;
                left = perSecond > 0 && remaining / perSecond.Value < TimeSpan.MaxValue.TotalSeconds
                    ? TimeSpan.FromSeconds(remaining / perSecond.Value)
                    : null;
            }
        }

        return new SequenceHeadroomReading(used, limit, limitIsColumn, remaining, perSecond, left);
    }

    /// <summary>A share, to a tenth of a percent: "0.4%", "51.0%".</summary>
    public static string Percent(double share) => (share * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>How long is left, as a person says it: "about 3 years", "about 40 days", "about 5 hours", "under two hours".</summary>
    public static string Describe(TimeSpan left) => left switch
    {
        _ when left >= TimeSpan.FromDays(730) => "about " + ((int) (left.TotalDays / 365.25)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " years",
        _ when left >= TimeSpan.FromDays(2) => "about " + ((int) left.TotalDays).ToString(System.Globalization.CultureInfo.InvariantCulture) + " days",
        _ when left >= TimeSpan.FromHours(2) => "about " + ((int) left.TotalHours).ToString(System.Globalization.CultureInfo.InvariantCulture) + " hours",
        _ => "under two hours",
    };
}

/// <summary>Whether a <c>SECURITY DEFINER</c> routine pins its <c>search_path</c> - the database browser's badge (W5-B1, B0 §9).</summary>
internal static class RoutineSecurity
{
    /// <summary>
    /// Whether <paramref name="config" /> (<c>pg_proc.proconfig</c>, <c>name=value</c>) sets <c>search_path</c> - to anything,
    /// <c>""</c> included, which leaves only <c>pg_catalog</c> and the temporary schema and is the tightest pin of all.
    /// </summary>
    public static bool PinsSearchPath(IReadOnlyList<string> config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.Any(static x => x.StartsWith("search_path=", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The badge's title: why an unpinned <c>SECURITY DEFINER</c> routine is the classic hole.</summary>
    public const string UnpinnedReason =
        "Runs with its owner's privileges and does not pin search_path, so the caller's search_path decides what its unqualified "
        + "names resolve to - a caller who can create a schema or a temporary object can make it call theirs. Add SET search_path "
        + "to it (SET search_path = '' and schema-qualified names is the tightest).";
}

/// <summary>
/// What one visitor may know and read of another registered store's objects in the resolved database.
/// </summary>
/// <param name="IdentityVisible">
/// Whether the visitor passes that store's store policy for the database with no tenant. When not, its
/// objects are still classified as the store's - so their rows are still never read raw - but its store key
/// and collection aliases are blanked: the resolver answers a refused store and an unknown one alike, and
/// an ownership badge must not tell them apart either.
/// </param>
/// <param name="Rows">
/// Whether its store-managed relational tables (projections, <c>ExtendedSchemaObjects</c>) may have their
/// rows read: that store's store policy, and the write policy with <c>BrowseDatabase</c> named, both for
/// the database with no tenant.
/// </param>
internal sealed record DatabaseStoreAccess(bool IdentityVisible, DatabaseRowAccess Rows)
{
    /// <summary>Everything allowed - the answer for a host with no store policy.</summary>
    public static DatabaseStoreAccess Open { get; } = new(true, DatabaseRowAccess.Granted);
}

/// <summary>Kind arithmetic, in one place.</summary>
internal static class DatabaseObjectKinds
{
    /// <summary>The tab a kind is listed under.</summary>
    public static DatabaseObjectCategory CategoryOf(DatabaseObjectKind kind) => kind switch
    {
        DatabaseObjectKind.Table or DatabaseObjectKind.PartitionedTable or DatabaseObjectKind.ForeignTable
            => DatabaseObjectCategory.Tables,
        DatabaseObjectKind.View or DatabaseObjectKind.MaterializedView => DatabaseObjectCategory.Views,
        DatabaseObjectKind.Function or DatabaseObjectKind.Procedure or DatabaseObjectKind.Aggregate
            or DatabaseObjectKind.WindowFunction => DatabaseObjectCategory.Functions,
        DatabaseObjectKind.Trigger => DatabaseObjectCategory.Triggers,
        DatabaseObjectKind.Sequence => DatabaseObjectCategory.Sequences,
        DatabaseObjectKind.Package => DatabaseObjectCategory.Packages,
        DatabaseObjectKind.Exception => DatabaseObjectCategory.Exceptions,
        _ => DatabaseObjectCategory.Types,
    };

    /// <summary>Whether the kind is a relation, with columns and, perhaps, rows.</summary>
    public static bool IsRelation(DatabaseObjectKind kind) =>
        CategoryOf(kind) is DatabaseObjectCategory.Tables or DatabaseObjectCategory.Views;

    /// <summary>Whether the kind is a routine.</summary>
    public static bool IsRoutine(DatabaseObjectKind kind) => CategoryOf(kind) == DatabaseObjectCategory.Functions;
}
