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
        HostRefusedReadLead + " (" + sqlState + "); its own words are withheld: the schemas they may name could not be checked for you";
}
