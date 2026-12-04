using DataStudio.Database.Services.Settings;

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

    private SqliteText()
    {
    }

    /// <summary>The SQLite module's words: the one instance.</summary>
    public static SqliteText Instance { get; } = new()
    {
        OptionsTypeName = OptionsName,
        ModulePages = "the SQLite pages",
        ScopeDeniedEntry = "Not authorized for this data source or database.",
        FindHint = "An exact table or view name",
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
        BrowseEmptyListDenial = "No schema is browsable here: a SQLite database has one, main, and it is not listed.",
        StoreName = "the store library",
        EngineName = "SQLite",
        AggregateHasNoBody = "SQLite keeps no body for an aggregate or any other function: a function is code in the application.",
        StoreOwnObjects = "a store library's own objects",
        ExamplesIntro = "Catalog reads that run against any SQLite database. Click one to load it.",
        ExamplesEmpty = "There is no example to offer.",
        RelationshipTableKey = "A foreign key - declared in the table's definition.",
        RelationshipTableCaption =
            "Every foreign key between the tables on the diagram, with the end that points, the end pointed at, the columns, "
            + "and what a delete does.",
        RelationshipIsolatedLabel = "Tables with no foreign key",
        RelationshipUnmatchedNote =
            "These foreign keys have an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipNeighbourhoodUnmatched = "an end in a table this studio does not draw, so there is nothing to draw them between.",
        RelationshipTablesUnavailable = "No table is drawn:",
        HostRefusedReadLead = "SQLite refused a read",
    };

    /// <summary>
    /// What a page says of a host source's failure when SQLite refused a read and gave a result code: SQLite's own words are withheld, because they can name a path or a
    /// table no gate has been read to mask, and only the code is said.
    /// </summary>
    /// <param name="resultCode">SQLite's primary result code.</param>
    public string HostRefusedReadCode(string resultCode) =>
        HostRefusedReadLead + " (" + resultCode + "); its own words are withheld: the paths and names they may carry could not be checked for you";
}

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

    /// <summary>The sentence a data source's one database is refused with when the module would write.</summary>
    public static string NeverWrites => "The SQLite module never writes.";

    /// <summary>A source's key the registry does not hold.</summary>
    /// <param name="key">The key, already bounded by the caller where a visitor chose it.</param>
    public static string NoDataSourceRegistered(string key) => "No data source is registered under '" + key + "'.";

    /// <summary>What a host's data source factory answered when it returned nothing.</summary>
    public static string FactoryReturnedNoDataSource => "The factory returned no data source.";

    /// <summary>What a host's database source factory answered when it returned nothing.</summary>
    public static string FactoryReturnedNoDatabaseSource => "The factory returned no database source.";

    /// <summary>A data source whose connections are not SQLite's.</summary>
    public static string NotASqliteDataSource => "The data source does not create SQLite connections.";

    /// <summary>The container the module resolves from does not resolve keyed services.</summary>
    public static string NoKeyedServices => "The application's service provider does not support keyed services.";

    /// <summary>A source the container registers with a lifetime the module cannot keep for the life of the process.</summary>
    /// <param name="typeName">The registered type's name.</param>
    /// <param name="registration">What says it is keyed: <c> under the key 'x'</c>, or empty.</param>
    /// <param name="lifetime">The lifetime it was registered with.</param>
    public static string SingletonRequired(string typeName, string registration, string lifetime) =>
        typeName + registration + " is registered as " + lifetime + ", and Data Studio keeps what a "
        + "source's factory answers for the life of the process: register it as a singleton, or the studio would hold "
        + "one scope's instance for every visitor.";

    /// <summary>A listed database opened through the wrong door.</summary>
    /// <param name="identity">The database's name.</param>
    /// <param name="sourceKey">The source that listed it.</param>
    public static string ListedNotOpened(string identity, string sourceKey) =>
        "The database '" + identity + "' of source '" + sourceKey + "' has been listed, not opened: resolve the scope first.";

    /// <summary>A scope that names a tenant of a source that has none.</summary>
    /// <param name="tenant">The tenant, escaped and bounded.</param>
    /// <param name="sourceKey">The source's key.</param>
    public static string NoTenants(string tenant, string sourceKey) =>
        "'" + tenant + "' is not a tenant of data source '" + sourceKey + "': the SQLite module's sources have no tenants.";

    /// <summary>A scope that names no database.</summary>
    /// <param name="sourceKey">The source's key.</param>
    public static string ScopeNamesNoDatabase(string sourceKey) =>
        "The scope names no database of data source '" + sourceKey + "': the SQLite module resolves a database only by its name.";

    /// <summary>A host's database that could not be opened.</summary>
    /// <param name="identity">The name, escaped and bounded.</param>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string DatabaseCouldNotBeOpened(string identity, string reason) =>
        "its database '" + identity + "' could not be opened: " + reason;

    /// <summary>What a page says when the overview could not read a database.</summary>
    /// <param name="reason">What a page may say of the failure (<c>SqliteHostFailure.Words</c>).</param>
    public static string OverviewUnreadable(string reason) => "The database could not be read: " + reason;

    /// <summary>A scope resolved to a database that is not one of this module's.</summary>
    public static string ReadsOnlyItsOwnDatabases => "The SQLite module reads only the SQLite databases of its own sources.";

    /// <summary>What the Query page says while the module has no SQL console.</summary>
    public static string QueryUnavailable => "Running SQL is not available here yet.";

    /// <summary>The refusal of a source name that is not a key.</summary>
    public static string SourceNameNotAKey =>
        SqliteText.OptionsName + ".AddDataSource and AddDatabaseSource names must each be a letter or digit followed by at most 63 letters, digits, '.', '_' or '-': the name travels in the URL and keys every cache";

    /// <summary>The refusal of a source named <c>default</c>.</summary>
    public static string SourceNamedDefault =>
        SqliteText.OptionsName + ".AddDataSource and AddDatabaseSource cannot name a source 'default': it is the application's unkeyed DbDataSource's, listed unless IncludeDefaultDataSource is false";

    /// <summary>The refusal of two sources of one name.</summary>
    public static string SourceNamesNotUnique => SqliteText.OptionsName + ".AddDataSource and AddDatabaseSource names must be unique, ignoring case, across both";
}
