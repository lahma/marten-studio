using System.Data.Common;

namespace DataStudio.Database.Services.Settings;

/// <summary>
/// The sentences the database kit says in a module's own words: the option names a refusal spells, the words of the owner filter and of the rail,
/// the Relationships screen's captions and the examples panel's lead, and the words of a host source's failure.
/// </summary>
/// <remarks>
/// <para>
/// <b>One per module, read through <see cref="IDatabaseCoreSettings.Text" />.</b> Shared code never spells a module's options type, policy or
/// configuration itself: it reads the sentence here. The engine's <c>StudioText</c> extends this with what Sessions, Statements, Storage, the plan and
/// the health checks say, and every module's words are an instance of it. No shared code falls back to one module's words: it takes the registered
/// settings'.
/// </para>
/// <para>
/// <b>It holds only what differs.</b> A sentence that is the same in every module but for <see cref="OptionsTypeName" /> and
/// <see cref="ModulePages" /> is a computed member written once. A sentence that truly differs is a <see langword="required" /> member each module says in
/// its own words. The actor of a sentence is Data Studio, never a module.
/// </para>
/// </remarks>
internal class DatabaseText
{
    /// <summary>The public options type's name: <c>ModuleOptions</c>.</summary>
    public required string OptionsTypeName { get; init; }

    /// <summary>The module's own pages, where a switch of the module's reaches no further: <c>the store pages</c>.</summary>
    public required string ModulePages { get; init; }

    /// <summary><paramref name="member" /> as a host's registration spells it: <c>ModuleOptions.SqlConsoleRole</c>.</summary>
    /// <param name="member">The member path below the options type.</param>
    public string OptionName(string member) => OptionsTypeName + "." + member;

    /// <summary>
    /// What <paramref name="readOnlyOption" /> turns off: <c>every capability</c> when it is the shell's switch, which turns every
    /// module's off, and <c>every capability of the store pages</c> when it is this module's own, which turns off only this module's.
    /// </summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    public string EveryCapabilityOff(string readOnlyOption) => "every capability" + ReadOnlyReach(readOnlyOption);

    /// <summary>What the Activity ring says of a scope a policy refused.</summary>
    public required string ScopeDeniedEntry { get; init; }

    /// <summary>What the header's Find box offers to find, for a screen reader.</summary>
    public required string FindHint { get; init; }

    /// <summary>What the header's Find box is called, for its placeholder, its accessible name and its button: <c>Find by id</c>. A module whose box finds something else says what.</summary>
    public string FindLabel { get; init; } = "Find by id";

    /// <summary>
    /// What the database notice says is still shown when a policy refuses the database as a whole, in a module whose own schemas are the source's: <c>the structure of the schemas
    /// ModuleOptions.BrowsableSchemas names</c>. A module that has one schema it cannot widen, and no such option, says which instead (the schema's name, as the notice quotes it); empty is the
    /// option's own sentence.
    /// </summary>
    public string OnlySchemaName { get; init; } = string.Empty;

    /// <summary>
    /// Whether the engine has schemas a visitor could name. <see langword="false" /> where it has none: then the one schema that an address and the catalog's records carry is the
    /// module's own invention, and it is never shown - not in a name, a title, a label or a copied text, and no page offers to choose or filter by it. Addresses, dictionary and preference
    /// keys keep it.
    /// </summary>
    /// <remarks>This and the three members below are <see langword="internal" />, not public: they are how a page draws, not words, so the words baselines, which write every public member, stay as they were.</remarks>
    internal bool HasSchemas { get; init; } = true;

    /// <summary>The name a person reads: <c>schema.name</c>, unquoted, or <paramref name="name" /> alone without schemas. Never a key or an address.</summary>
    /// <param name="schema">The object's schema, as the catalog has it.</param>
    /// <param name="name">The object's name, as the catalog has it.</param>
    internal string NameOf(string schema, string name) => HasSchemas ? schema + "." + name : name;

    /// <summary>What stands before a name that is drawn beside its schema: <c>schema.</c>, or nothing without schemas.</summary>
    /// <param name="schema">The object's schema, as the catalog has it.</param>
    internal string SchemaPrefix(string schema) => HasSchemas ? schema + "." : string.Empty;

    /// <summary>
    /// Where a sentence says something is, or is not: <c>in quartz</c>, or <paramref name="everywhere" /> for no one schema, and <c>in this database</c> without schemas - which have
    /// neither a name to say nor any to list.
    /// </summary>
    /// <param name="schema">The one schema the sentence is about, or <see langword="null" /> for every schema.</param>
    /// <param name="everywhere">The words for every schema: <c>in the schemas you can see</c>.</param>
    internal string Place(string? schema, string everywhere) => !HasSchemas ? "in this database" : schema is null ? everywhere : "in " + schema;

    /// <summary>The row filter's help, on a comparison (<c>col = value</c>): how the value is compared, before <see cref="FilterComparisonCode" />.</summary>
    public string FilterComparisonLead { get; init; } = "a comparison in the column's own type: an enum label, a date,";

    /// <summary>The row filter's help, on a comparison: the value the lead's sentence is about, drawn as code.</summary>
    public string FilterComparisonCode { get; init; } = "007";

    /// <summary>The row filter's help, on a comparison: what follows the code, which says what the engine does with such values.</summary>
    public string FilterComparisonTail { get; init; } = "in a text column all mean what they would in psql";

    /// <summary>The row filter's help: the example of two terms, as the filter box reads them, drawn as code.</summary>
    public string FilterExample { get; init; } = "state = WAITING next_fire_time > 0";

    /// <summary>
    /// Whether Find's empty result names the scope as the header's pickers do, with their labels ("Source Default › Database admin")
    /// rather than bare ("Default › primary").
    /// </summary>
    public bool FindNamesScopeLikeThePickers { get; init; }

    /// <summary>
    /// Whether the schemas <c>BrowsableSchemas</c> names exactly are the source's own - their structure shown to anyone the source
    /// policy admits, and never withheld - as a plain data source's are. <see langword="false" /> where the module's configuration
    /// declares which schemas are its own (a store's), and <c>ViewDefinitions</c> is the second way to see the ones named.
    /// </summary>
    public required bool NamedSchemasAreOwn { get; init; }

    /// <summary>
    /// Whether the module's configuration declares tables, keys and sequences of its own (a store's document types), so that
    /// the owner filter always has two sides, the relationships page speaks of declared keys, and the store's own sequences are
    /// structure only. <see langword="false" /> for a source that is whatever its database holds.
    /// </summary>
    public required bool ConfigurationDeclaresTables { get; init; }

    /// <summary>The rail's flag on a source's own schema - <c>M</c> - or <see langword="null" /> to draw none.</summary>
    public required string? OwnSchemaFlag { get; init; }

    /// <summary>The flag's tooltip.</summary>
    public required string? OwnSchemaFlagTitle { get; init; }

    /// <summary>The tooltip of an object the <c>mt_</c> rule calls the store's own.</summary>
    public required string StoreInternalTitle { get; init; }

    /// <summary>
    /// The database page's notice when the database holds objects named like the store's, or <see langword="null" /> for a
    /// module that is the place to browse them.
    /// </summary>
    public required string? StoreNotice { get; init; }

    /// <summary>The owner filter's tooltip on its "Store" side.</summary>
    public required string OwnerFilterStoreTitle { get; init; }

    /// <summary>The owner filter's tooltip on its "Other" side.</summary>
    public required string OwnerFilterOtherTitle { get; init; }

    /// <summary>
    /// What the Tables page's owner column says of an object no store claims and no library is recognised by (#292). Over a store that page knows only whether the store
    /// claims an object, and whose design the rest is (the application's, a library's) is Storage's to judge, so the word names neither. A module with no store on top
    /// says that no library is recognised.
    /// </summary>
    public string OwnerNotAStore { get; init; } = "not a store's";

    /// <summary>The owner filter's label on its side of the objects no store claims (#292): by default <see cref="OwnerNotAStore" />, capitalised as the filter's other labels are. The link token for it stays <c>other</c>.</summary>
    public string OwnerFilterNotAStoreLabel { get; init; } = "Not a store's";

    /// <summary>The sentence a module's <see cref="OwnerFilterOtherTitle" /> ends with: the filter only knows what a store claims, and Storage judges whose design the rest is.</summary>
    public const string OwnerJudgedOnStorage = "Whether it is the application's, a library's or neither is judged on Storage.";

    /// <summary>What a view reading one of the store's own tables says about its rows.</summary>
    public required string StoreDependencyDenial { get; init; }

    /// <summary>What an empty <c>BrowsableSchemas</c> says.</summary>
    public required string BrowseEmptyListDenial { get; init; }

    /// <summary>The store's product name, as a sentence names it.</summary>
    public required string StoreName { get; init; }

    /// <summary>The database engine's name, as a sentence names it.</summary>
    public required string EngineName { get; init; }

    /// <summary>What an aggregate's definition says: that the database prints no body for one.</summary>
    public required string AggregateHasNoBody { get; init; }

    /// <summary>The store's own objects, as a sentence names them: <c>the store's own objects</c>.</summary>
    public required string StoreOwnObjects { get; init; }

    /// <summary>What a definition of an object the store owns says to a visitor <c>ViewDefinitions</c> alone admits.</summary>
    public string StoreDefinitionDenial =>
        "The definitions of " + StoreOwnObjects + " here need " + OptionName("Capabilities.BrowseDatabase") + ": " +
        OptionName("Capabilities.ViewDefinitions") + " covers the host's own objects only.";

    /// <summary>The examples panel's lead.</summary>
    public required string ExamplesIntro { get; init; }

    /// <summary>What the examples panel says with nothing to offer.</summary>
    public required string ExamplesEmpty { get; init; }

    /// <summary>
    /// What the SQL console's page says, by address, while <c>RunSql</c> is off (issue #88): one sentence, with no option, capability or
    /// call in it - the visitor is not the one who can set an option, and the capability chip and the audit name it for the host.
    /// </summary>
    public required string RunSqlUnavailable { get; init; }

    /// <summary>
    /// The note under the SQL console's editor: how a statement is run and what bounds it. A span between backticks is drawn as code, and
    /// nothing else in it is markup.
    /// </summary>
    public required string ConsoleNote { get; init; }

    /// <summary><see cref="StructureStillShownByPolicy" /> in a module over plain data sources.</summary>
    public const string SourceStructureStillShown =
        "The structure is still shown in the database browser - tables, columns, keys and indexes; rows and definitions are not.";

    /// <summary><see cref="StructureStillShownByPolicy" /> in a module over a store, which has schemas of its own and a Schema screen.</summary>
    public const string StoreStructureStillShown =
        "The structure of this store's own schemas - their tables, columns, keys and indexes - is still shown in the database browser, "
        + "as on the Schema screen; rows, definitions and other schemas are not.";

    /// <summary>
    /// What a policy's refusal adds under the service's own sentence: that the structure is still shown, so that a visitor who was just told their account may not
    /// browse knows why tables are listed at all.
    /// </summary>
    public string StructureStillShownByPolicy { get; init; } = SourceStructureStillShown;

    /// <summary><see cref="SqlRefusedMessage" /> in a module with no tenants.</summary>
    public const string SqlRefusal = "Your account may not run SQL against this database as a whole.";

    /// <summary><see cref="SqlRefusedMessage" /> in a module with tenants: a visitor allowed one of them is refused because the console is not limited to one.</summary>
    public const string TenantedSqlRefusal =
        "Your account may not run SQL against this database as a whole, and the SQL console is not limited to one tenant.";

    /// <summary>
    /// What a visitor the policies refuse the console is told, by a plan panel and by the console alike. It names the database rather than the source, because that is
    /// the question that was asked.
    /// </summary>
    public string SqlRefusedMessage { get; init; } = SqlRefusal;

    /// <summary>The accessible name of the hint beside the console's "read-only" mark: what it is that only reads.</summary>
    public string ReadOnlyHintLabel { get; init; } = "About the read-only transaction";

    /// <summary>
    /// The tooltip of the console's Explain button: what the engine plans the statement with, in its own words (the statement it prefixes the typed one with), and that nothing runs.
    /// </summary>
    public required string ExplainTitle { get; init; }

    /// <summary>
    /// The tooltip of the code chip a failed read of a table's rows carries: what the engine calls its code for the failure.
    /// </summary>
    public required string FailureCodeTitle { get; init; }

    /// <summary>What the console's Messages tab says when the engine raised no notices.</summary>
    public required string ConsoleNoNotices { get; init; }

    /// <summary>What the console's Plan tab says when the statement did not return a plan.</summary>
    public required string ConsoleNoPlan { get; init; }

    /// <summary>The status line after an Explain button planned a statement, with <c>{0}</c> for how long it took (<c>1.5 ms</c>).</summary>
    public required string ConsolePlannedStatus { get; init; }

    /// <summary>The status line after an Explain analyze button ran a statement, with <c>{0}</c> for how long it took (<c>1.5 ms</c>).</summary>
    public required string ConsoleAnalyzedStatus { get; init; }

    /// <summary>What an Explain button says of a statement that is an <c>EXPLAIN</c> already.</summary>
    public required string ConsoleAlreadyExplain { get; init; }

    /// <summary>What the console says of a plan drawn as a tree that is larger than the studio draws.</summary>
    public required string ConsolePlanTooLarge { get; init; }

    /// <summary>What the console says of a plan whose lines do not form a tree - a line under itself or under its own descendant - so that it cannot be drawn.</summary>
    public required string ConsolePlanNotATree { get; init; }

    // The words of a marked plan line (a module sets the mark from its own plan's text) and of the line that counts them. A module whose sort is a temporary one, say, says so here.

    /// <summary>The badge of a plan line that reads a whole table.</summary>
    public string PlanFullScanWord { get; init; } = "full scan";

    /// <summary><see cref="PlanFullScanWord" /> counted, for any number but one.</summary>
    public string PlanFullScansWord { get; init; } = "full scans";

    /// <summary>The badge of a plan line that reads through an index.</summary>
    public string PlanIndexWord { get; init; } = "index";

    /// <summary>The badge of a plan line that sorts.</summary>
    public string PlanSortWord { get; init; } = "sort";

    /// <summary><see cref="PlanSortWord" /> counted, for any number but one.</summary>
    public string PlanSortsWord { get; init; } = "sorts";

    /// <summary>What follows the count when the plan was cut at the row limit, so that it does not read as the whole plan's.</summary>
    public string PlanMarksOfLinesShown { get; init; } = "in the lines shown";

    /// <summary>What the legend under a plan says a <see cref="PlanFullScanWord" /> line does.</summary>
    public string PlanFullScanMeaning { get; init; } = "reads a whole table";

    /// <summary>What the legend says a <see cref="PlanIndexWord" /> line does.</summary>
    public string PlanIndexMeaning { get; init; } = "reads through an index";

    /// <summary>What the legend says a <see cref="PlanSortWord" /> line does.</summary>
    public string PlanSortMeaning { get; init; } = "sorts the rows before it gives them";

    /// <summary>
    /// The state of a key between plain tables that the database holds and has not marked unchecked. A module whose database checks a key only when a
    /// connection asks it to says a weaker word.
    /// </summary>
    public string ValidatedKeyState { get; init; } = "enforced";

    /// <summary>The hint on <see cref="ValidatedKeyState" />: what the word means for the rows already there.</summary>
    public string ValidatedKeyTitle { get; init; } = "The database has this constraint and has checked every row against it.";

    /// <summary>The Relationships legend's line for a key between plain tables.</summary>
    public required string RelationshipTableKey { get; init; }

    /// <summary>The caption of the Relationships table, the diagram's accessible form: what each of its rows is.</summary>
    public required string RelationshipTableCaption { get; init; }

    /// <summary>The accessible name of the list, under the Relationships diagram, of what no foreign key reaches.</summary>
    public required string RelationshipIsolatedLabel { get; init; }

    /// <summary>The Relationships screen's note above the foreign keys it cannot draw.</summary>
    public required string RelationshipUnmatchedNote { get; init; }

    /// <summary>
    /// The object detail's Relationships tab on the foreign keys it cannot draw, after "Its foreign keys have" or "These
    /// foreign keys have".
    /// </summary>
    public required string RelationshipNeighbourhoodUnmatched { get; init; }

    /// <summary>What the Relationships screen says when the tables could not be read, before the reason.</summary>
    public required string RelationshipTablesUnavailable { get; init; }

    /// <summary>The words after "every capability" or "every other capability" that say how far <paramref name="readOnlyOption" /> reaches.</summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    protected string ReadOnlyReach(string readOnlyOption)
    {
        ArgumentException.ThrowIfNullOrEmpty(readOnlyOption);
        return string.Equals(readOnlyOption, OptionName("ReadOnly"), StringComparison.Ordinal) ? " of " + ModulePages : string.Empty;
    }

    /// <summary>
    /// The lead of what a page says of a host source's failure when the database refused a read and gave a SQLSTATE, before " (" and the SQLSTATE:
    /// each module's own noun and verb for it. The database's own words are withheld, so only this and the SQLSTATE are said.
    /// </summary>
    public required string HostRefusedReadLead { get; init; }

    /// <summary>What a page says of a host source's failure when the database refused a read: the lead, the SQLSTATE and why the rest is withheld.</summary>
    /// <param name="sqlState">The SQLSTATE the database refused with.</param>
    public string HostRefusedRead(string sqlState) =>
        HostRefusedReadLead + " (" + sqlState + "); its own words are withheld" + WithheldWordsReason;

    /// <summary>
    /// What is said of a <see cref="DbException" /> a host's code threw (<see cref="StudioHostFailure" />): its SQLSTATE (<see cref="HostRefusedRead" />), or, without one, that the database could not
    /// be reached. A module whose provider carries its code elsewhere says its own.
    /// </summary>
    /// <remarks><see langword="internal" />: it is how a driver's exception is read, not words, so the words baselines stay as they were.</remarks>
    /// <param name="exception">The database's refusal. Its message is never said.</param>
    internal virtual string HostFailure(DbException exception) =>
        exception.SqlState is { } state ? HostRefusedRead(state) : "the database could not be reached";

    /// <summary>
    /// The code <paramref name="exception" /> carries, as it is said beside the exception's type (<see cref="StudioHostFailure.Thrown" />): its SQLSTATE, or <see langword="null" /> without one. A
    /// module whose provider carries its code elsewhere says its own.
    /// </summary>
    /// <param name="exception">The database's refusal.</param>
    internal virtual string? FailureCode(DbException exception) => exception.SqlState;

    // ---------------------------------------------------------------------------------------------------------------
    // The nouns every computed sentence below is written over (the options type's name and the module's pages are above).

    /// <summary>A source in a sentence: <c>store</c>.</summary>
    public required string SourceNoun { get; init; }

    /// <summary>
    /// The source, possessive, before "own role", "own schemas" or "most expensive statements": <c>the store's</c>.
    /// </summary>
    public required string SourcePossessive { get; init; }

    /// <summary>The policy asked, with the scope as the resource, before anything of a source is listed: <c>StoreAuthorizationPolicy</c>.</summary>
    public required string ScopePolicyName { get; init; }

    /// <summary>K07: the policy that decides which source a visitor reaches, before " or write policy": <c>store</c>.</summary>
    public required string ScopePolicyNoun { get; init; }

    /// <summary>
    /// What a refusal of a source says when the module has tenants, after "this store and database": <c> as a whole, with no tenant
    /// selected</c> - or empty for a module with none.
    /// </summary>
    public required string TenantlessScopeClause { get; init; }

    /// <summary>
    /// Whether the module has tenants at all (<see cref="TenantlessScopeClause" /> is not empty). Where it has none, a scope's tenant part is not drawn: "all" of no tenants is a word with
    /// nothing to say.
    /// </summary>
    public bool HasTenants => TenantlessScopeClause.Length != 0;

    /// <summary>The option that switches <paramref name="capability" /> on: <c>ModuleOptions.Capabilities.BrowseDatabase</c>.</summary>
    /// <param name="capability">The capability's name.</param>
    public string CapabilityOption(string capability) => OptionName("Capabilities." + capability);

    /// <summary>The scope policy as a host spells it: <c>ModuleOptions.StoreAuthorizationPolicy</c>.</summary>
    public string ScopePolicyOption => OptionName(ScopePolicyName);

    // ---------------------------------------------------------------------------------------------------------------
    // The database browser's refusals.

    /// <summary>What <c>ReadOnly</c> says about the database browser.</summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    public string BrowseReadOnlyDenial(string readOnlyOption) =>
        ReadOnlyTurnsOff(readOnlyOption, CapabilityOption("BrowseDatabase"));

    /// <summary>What a <c>BrowseDatabase</c> that is off says.</summary>
    public required string BrowseCapabilityDenial { get; init; }

    /// <summary>What the write policy's refusal of <c>BrowseDatabase</c> says.</summary>
    public string BrowseWritePolicyDenial =>
        "Your account may not browse the database here. " + WritePolicyRefused("BrowseDatabase", null);

    /// <summary>What the scope policy's refusal of the database as a whole says.</summary>
    public string BrowseStorePolicyDenial => "Your account may not browse the database here. " + ScopePolicyRefused(null);

    /// <summary>
    /// What <c>ReadOnly</c> says about a definition: it turns both ways in - <c>ViewDefinitions</c> and <c>BrowseDatabase</c> - off.
    /// </summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    public string DefinitionReadOnlyDenial(string readOnlyOption) =>
        ReadOnlyTurnsOff(readOnlyOption, CapabilityOption("ViewDefinitions") + " and " + CapabilityOption("BrowseDatabase"));

    /// <summary>What it says of a definition when both <c>ViewDefinitions</c> and <c>BrowseDatabase</c> are off.</summary>
    public required string DefinitionCapabilityDenial { get; init; }

    /// <summary>
    /// What the write policy's refusal of a definition says: <paramref name="capabilities" /> is the capability, or both,
    /// the policy was asked about and refused - never one that is off, which nobody asked.
    /// </summary>
    /// <param name="capabilities">The names, as <c>ViewDefinitions</c>, <c>BrowseDatabase</c> or <c>ViewDefinitions and BrowseDatabase</c>.</param>
    public string DefinitionWritePolicyDenialFor(string capabilities) =>
        "Your account may not read definitions here. " + WritePolicyRefused(capabilities, null);

    /// <summary>What a relation the connection's own role may not read says, when no <c>SqlConsoleRole</c> is set.</summary>
    public virtual string NoSelectPrivilege =>
        char.ToUpperInvariant(SourcePossessive[0]) + SourcePossessive[1..] + " " + EngineName + " role has no SELECT privilege on it.";

    /// <summary>What a relation the named role may not read says.</summary>
    /// <param name="role">The role reads run as.</param>
    public string NoSelectPrivilegeForRole(string role) =>
        "The role '" + role + "' (" + OptionName("SqlConsoleRole") + ") has no SELECT privilege on it.";

    /// <summary>What a sequence value refused for the reading role's want of a privilege says, when no <c>SqlConsoleRole</c> is set.</summary>
    public virtual string SequenceNoPrivilege =>
        char.ToUpperInvariant(SourcePossessive[0]) + SourcePossessive[1..] + " " + EngineName + " role has neither SELECT nor USAGE on it.";

    /// <summary>What a sequence value refused for the named role's want of a privilege says.</summary>
    /// <param name="role">The role reads run as.</param>
    public string SequenceNoPrivilegeForRole(string role) =>
        "The role '" + role + "' (" + OptionName("SqlConsoleRole") + ") has neither SELECT nor USAGE on it.";

    /// <summary>What a sequence value refused says to a visitor who may not be told which role it is.</summary>
    public string SequenceNoPrivilegeUnnamed { get; init; } = "The role the studio reads as has neither SELECT nor USAGE on it.";

    // ---------------------------------------------------------------------------------------------------------------
    // What the gate says of a relation whose rows it will not read.

    /// <summary>What a view that reaches into a withheld schema says.</summary>
    public string WithheldDependencyDenial { get; init; } = "It reads from a schema you cannot see.";

    /// <summary>What a view that calls a function says, while any document type may be hidden.</summary>
    public string OpaqueDependencyDenial { get; init; } =
        "It calls a function; the studio cannot tell what that function reads.";

    /// <summary>What a view over a hidden type's table says.</summary>
    public required string HiddenDependencyDenial { get; init; }

    /// <summary>What a partitioned table with a foreign partition, or a table with a foreign child, says.</summary>
    public required string ForeignDescendantDenial { get; init; }

    /// <summary>What a view whose rows would be read from a foreign table says.</summary>
    public required string ForeignViewDenial { get; init; }

    /// <summary>What a relation whose partitions or children sit in a withheld schema says about its rows.</summary>
    public string WithheldDescendantDenial { get; init; } =
        "Some of its rows are stored in a partition or child table in a schema you cannot see, so they are " +
        "not shown.";

    /// <summary>What a view over such a relation says about its rows.</summary>
    public string WithheldDescendantViewDenial { get; init; } =
        "This view reads a table some of whose rows are stored in a partition or child table in a schema you " +
        "cannot see, so its rows are not shown.";

    /// <summary>
    /// What a view that calls a function the studio cannot see into says about its rows, while some schema
    /// the reading role may read is withheld from this visitor.
    /// </summary>
    public required string OpaqueWithheldDenial { get; init; }

    /// <summary>What a view over a document table no store declares says, while hiding is configured.</summary>
    public required string UndeclaredDocumentDenial { get; init; }

    /// <summary>What another store's refused store policy says about that store's rows.</summary>
    public required string OtherStorePolicyDenial { get; init; }

    /// <summary>What another store's refused write policy says about that store's rows.</summary>
    public required string OtherStoreWritePolicyDenial { get; init; }

    // ---------------------------------------------------------------------------------------------------------------
    // What the pages say of where a number comes from and what an engine's own feature is.

    /// <summary>The tooltip of a relation's estimated row count, which is never counted (D8).</summary>
    public required string EstimatedRowsTitle { get; init; }

    /// <summary>The tooltip of the rail's estimated row count of a relation.</summary>
    public required string EstimatedRowsBadgeTitle { get; init; }

    /// <summary>What stands where a table's row estimate would, when there is none.</summary>
    public virtual string NoRowEstimate => "not analyzed";

    /// <summary>The tooltip of <see cref="NoRowEstimate" />.</summary>
    public virtual string NoRowEstimateTitle => EngineName + " has never analyzed this table, so there is no estimate. ANALYZE gives it one.";

    /// <summary>What a type that somebody declared is called; its plural is this with an <c>s</c>.</summary>
    public virtual string UserTypeNoun => "type";

    /// <summary>What the SQL console says after <c>Cancelled.</c> about what a cancel does on this server, or <see langword="null" /> for nothing.</summary>
    public virtual string? CancelledNote => null;

    /// <summary>The tooltip of a relation's estimated size.</summary>
    public required string EstimatedSizeTitle { get; init; }

    /// <summary>
    /// Whether the engine's catalog read says how big a relation is. <see langword="false" /> where it never measures one (measuring one reads every page of a table), and then the
    /// browser draws no Size column, offers no sort by size and says nothing of a size in a header - a size the engine does not know is never "0 B".
    /// </summary>
    public bool KnowsRelationSizes { get; init; } = true;

    /// <summary>
    /// Whether the engine binds a filter value by the kind the visitor wrote it as - a quoted value is a text, an unquoted one a number - and not by the column's own type. <see langword="true" /> and the filter's chips keep the quotes, so <c>k = "5"</c> and <c>k = 5</c> do not look alike while matching different rows.
    /// </summary>
    public bool FilterValuesHaveKinds { get; init; }

    /// <summary>
    /// Whether the engine's triggers call a function and can be switched into states - and then the Triggers grid draws a Function column and a State column. <see langword="false" /> where a
    /// trigger is only its own body and is never disabled, and then the grid draws neither and a trigger's definition is its own text.
    /// </summary>
    public bool HasTriggerFunctions { get; init; } = true;

    /// <summary>Whether the engine keeps a comment on an object. <see langword="false" /> where it does not, and then the browser draws no Comment column.</summary>
    public bool HasObjectComments { get; init; } = true;

    /// <summary>
    /// Whether an object has an owner worth a column: <see langword="true" /> where a store or a library can own it (the Owner column, the chip beside an object's name, the owner sort). <see langword="false" />
    /// where every object is the application's own and the chip could only say <c>other</c>, and then the browser draws none.
    /// </summary>
    public bool HasObjectOwners { get; init; } = true;

    /// <summary>
    /// Whether the engine keeps an index's size and how often and when it was scanned - and then an index table draws a Size, a Scans and a Last scan column and
    /// <see cref="IndexStatisticsNote" /> under it. <see langword="false" /> where it keeps none of them, and then the table draws neither.
    /// </summary>
    public bool HasIndexStatistics { get; init; } = true;

    /// <summary>
    /// Whether the engine keeps the text a table was created with, which the Definition tab then shows beside a view's query under the same two ways in
    /// (<c>ViewDefinitions</c> or <c>BrowseDatabase</c>). <see langword="false" /> where it does not, and then the tab says a table has no definition.
    /// </summary>
    public bool TablesHaveDefinitions { get; init; }

    // Where an engine says how it stores a relation (RelationStorage), a badge says what that changes. The titles are the engine's own words; an engine that fills no storage draws none.

    /// <summary>The title of the badge on a table whose column types the engine enforces (<c>STRICT</c>).</summary>
    public string StrictTableTitle { get; init; } = string.Empty;

    /// <summary>The title of the badge on a table that has no row id and is stored by its primary key (<c>WITHOUT ROWID</c>).</summary>
    public string WithoutRowIdTitle { get; init; } = string.Empty;

    /// <summary>The title of the badge on a virtual table, whose label names its module.</summary>
    public string VirtualTableTitle { get; init; } = string.Empty;

    /// <summary>The title of the badge on a shadow table, whose label names the virtual table it belongs to.</summary>
    public string ShadowTableTitle { get; init; } = string.Empty;

    /// <summary>The title of the badge on a table the engine keeps for its own bookkeeping.</summary>
    public string InternalTableTitle { get; init; } = string.Empty;

    /// <summary>
    /// The name of the catalog an estimate is read from, in the Relationships screen's note: <c>counts are pg_class estimates</c>.
    /// Null when the engine keeps no estimate of a table's rows, and the note then says that.
    /// </summary>
    public required string? RelationshipCountSource { get; init; }

    /// <summary>The badge of a virtual generated column: what the engine calls a column computed when it is read.</summary>
    public virtual string VirtualColumnBadge => "virtual";

    /// <summary>The tooltip of a virtual generated column.</summary>
    public required string VirtualGeneratedColumnTitle { get; init; }

    /// <summary>The note under the indexes: what their sizes and scan counts are as of.</summary>
    public required string IndexStatisticsNote { get; init; }

    /// <summary>What a key declared <c>WITHOUT OVERLAPS</c> means, in its badge's title.</summary>
    public required string TemporalKeyTitle { get; init; }

    /// <summary>What a foreign key declared <c>PERIOD</c> means, in its badge's title.</summary>
    public required string TemporalForeignKeyTitle { get; init; }

    // ---------------------------------------------------------------------------------------------------------------
    // What a failed read says.

    /// <summary>What a failed catalog read says: the lead, before the engine's own words (masked) or its code.</summary>
    /// <param name="detail">What the engine said, masked through the visitor's gate.</param>
    public static string CatalogReadFailed(string detail) => "The catalog could not be read: " + detail;

    /// <summary>
    /// What a page is told when resolving the scope itself failed because the engine refused a read: its code, never its words - no gate has been
    /// read to mask a schema they name.
    /// </summary>
    /// <param name="code">The engine's code for the refusal.</param>
    public string ScopeReadRefused(string code) =>
        "The scope could not be resolved: " + EngineName + " refused a read (" + code + "). Its own words are withheld" + WithheldWordsReason + ".";

    /// <summary>What the object page's "Uses" tab says when it could not be read, before what the catalog's failure says.</summary>
    public string UsesNotRead { get; init; } = "What this object uses, and what uses it, could not be read.";

    /// <summary>What a page is told when resolving the scope failed because the engine could not be reached.</summary>
    public string ScopeReadUnreachable { get; init; } = "The scope could not be resolved: the database could not be reached.";

    /// <summary>What a page is told of any other failure of resolving the scope.</summary>
    /// <param name="message">What may be said of it (<see cref="StudioHostFailure" />).</param>
    public static string ScopeReadFailed(string message) => "The scope could not be resolved: " + message;

    // ---------------------------------------------------------------------------------------------------------------
    // What the row reads, the gate's row refusals and Relationships say.

    /// <summary>Why the rows of a store's document table are not read raw.</summary>
    public required string StoreDocumentRowsDenial { get; init; }

    /// <summary>Why the rows of a store's event tables are not read raw.</summary>
    public required string StoreEventStoreRowsDenial { get; init; }

    /// <summary>Why the rows of a store's own bookkeeping tables are not read raw.</summary>
    public required string StoreInfrastructureRowsDenial { get; init; }

    /// <summary>Why a foreign key that points at a table the studio does not draw is not drawn.</summary>
    public required string RelationshipUnplacedTarget { get; init; }

    /// <summary>Why a foreign key on a table the studio does not draw is not drawn.</summary>
    public required string RelationshipUnplacedSource { get; init; }

    /// <summary>Why a foreign table is listed and never read.</summary>
    /// <param name="server">The foreign server, or <see langword="null" /> when the catalog did not say.</param>
    public virtual string ForeignTableRowsDenial(string? server) =>
        "A foreign table is listed, never read: reading it would reach the remote server" + (server is null ? string.Empty : " '" + server + "'") + ".";

    /// <summary>Why a relation whose name cannot be quoted is listed and never read.</summary>
    public string UnquotableRowsDenial { get; init; } =
        "Its name cannot be put into SQL safely (it contains a double quote), so the studio lists it and never reads it.";

    /// <summary>What a routine's or trigger's definition says when its text names a table the host hides.</summary>
    public required string HiddenTableNamedDenial { get; init; }

    /// <summary>The title of the badge on a foreign key no index covers: why it matters.</summary>
    public required string ForeignKeyUncoveredTitle { get; init; }

    /// <summary>What a reference check says of an outbound key whose far end is a store's document.</summary>
    public required string OutboundStoreDocumentReason { get; init; }

    /// <summary>What a reference check says of an inbound key whose pointing table is a store's document table.</summary>
    public required string InboundStoreDocumentReason { get; init; }

    /// <summary>What a reference check says when the row a foreign key that was never validated names does not exist.</summary>
    public required string RowNamedByUnvalidatedKeyMissing { get; init; }

    /// <summary>The clause that says why a column cannot be sorted by: "<c>'x' is T, </c>this<c>, so it cannot be sorted by.</c>"</summary>
    public required string UnsortableColumnClause { get; init; }

    /// <summary>The clause that says why a comparison on a column is refused: "<c>'x' is T, </c>this<c>. Use ~ or is:null on it.</c>"</summary>
    public required string UncomparableColumnClause { get; init; }

    /// <summary>What the paging note says of a partitioned table with no key, whose rows share no locator.</summary>
    /// <param name="locatorName">The engine's name for its locator.</param>
    public virtual string PartitionedPagingNote(string locatorName) =>
        "A partitioned table with no key pages by offset: a " + locatorName + " repeats from one partition to the next.";

    /// <summary>What the paging note says when the engine could not walk a keyless relation by its locator and gave no reason.</summary>
    public string NoLocatorPagingNote { get; init; } = "A table with no key pages by offset.";

    /// <summary>What the engine's locator is, as a noun after "the row's": where a row lies, unless the engine keeps one that is no place.</summary>
    public string LocatorNoun { get; init; } = "physical position";

    /// <summary>What Relationships says when the engine refused a read and no gate has been read to mask a schema its words name.</summary>
    /// <param name="code">The engine's code for the refusal.</param>
    public string RelationshipsReadRefusedWithheld(string code) =>
        code + ": " + EngineName + " refused a read. Its own words are withheld" + WithheldWordsReason + ".";

    // ---------------------------------------------------------------------------------------------------------------
    // The one shape the computed sentences share.

    /// <summary>Why the engine's own words are withheld from a refusal no gate could mask: they may name a schema. Without schemas there is nothing to say of one.</summary>
    private string WithheldWordsReason => HasSchemas ? ": the schemas they may name could not be checked for you" : string.Empty;

    protected string ReadOnlyTurnsOff(string readOnlyOption, string what) =>
        readOnlyOption + " is true, which turns " + what + " off with every other capability" + ReadOnlyReach(readOnlyOption) + ".";

    /// <summary>
    /// "The write policy (…, or … when no write policy is set) refused <paramref name="what" /> for this store and database…", ending with a full stop: the one sentence every refusal of a question
    /// that names a capability says, after what the visitor may not see. It names both options because the scope policy answers that question where the host set no write policy.
    /// </summary>
    /// <param name="what">The capability, or capabilities, the policy was asked about.</param>
    /// <param name="because">Why a source as a whole belongs to no tenant, or <see langword="null" /> for none.</param>
    public string WritePolicyRefused(string what, string? because) =>
        "The write policy (" + OptionName("WriteAuthorizationPolicy") + ", or " + ScopePolicyName + " when no write policy is set) refused "
        + what + " for this " + SourceNoun + " and database" + Scope(because);

    /// <summary>
    /// "The store policy (…) refused this store and database…", ending with a full stop: the one sentence every refusal by the scope policy
    /// says, after what the visitor may not see.
    /// </summary>
    /// <param name="because">Why a source as a whole belongs to no tenant, or <see langword="null" /> for none.</param>
    public string ScopePolicyRefused(string? because) =>
        "The " + ScopePolicyNoun + " policy (" + ScopePolicyOption + ") refused this " + SourceNoun + " and database" + Scope(because);

    /// <summary>What closes a refusal of a source: " for this …" is the caller's; this is the tenant clause and the full stop.</summary>
    private string Scope(string? because) =>
        TenantlessScopeClause.Length == 0
            ? "."
            : TenantlessScopeClause + (because is null ? string.Empty : ": " + because) + ".";
}
