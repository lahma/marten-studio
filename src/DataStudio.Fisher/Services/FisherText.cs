using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's words: every sentence the shared studio says in the module's own (<see cref="DatabaseText" />). The pages the module brings are the SQLite module's, so the words
/// are SQLite's, spelled with this module's options type and the name of its store policy, which is what a host reads to set an option.
/// </summary>
/// <remarks>
/// The actor of a sentence is Data Studio, never a module, and no sentence names another module's product or driver (<c>ProductNamesTests</c>, <c>FisherWordsTests</c>).
/// </remarks>
internal static class FisherText
{
    /// <summary>The options type's name, as a host's registration spells it.</summary>
    public const string OptionsName = "FisherOptions";

    /// <summary>The name of the option that holds the policy which decides which store a visitor may reach.</summary>
    public const string ScopePolicyOptionName = "StoreAuthorizationPolicy";

    /// <summary>The Fisher module's words: the one instance.</summary>
    public static DatabaseText Instance { get; } = SqliteText.Create(OptionsName, ScopePolicyOptionName);
}

/// <summary>
/// The sentences the Fisher module itself says to a host or a visitor - a store that is not there, a file that has not been created, a tenant registry the studio could not read - as one
/// place for them to be read, pinned and reworded (<c>FisherWordsTests</c>), beside <see cref="FisherText" />, which holds the words the shared studio says in this module's name.
/// No sentence names another module's product or driver, and none carries a connection string: a file is named by its path's file name, never by its path.
/// </summary>
internal static class FisherWords
{
    /// <summary>A store that could not be built, or whose databases could not be listed, said of a sweep with no visitor.</summary>
    /// <param name="key">The store's key.</param>
    public static string StoreNotReached(string key) =>
        "Fisher store '" + key + "' could not be built, or its databases listed; the server log says why (event 9210 or 9213).";

    /// <summary>A store key the registry does not hold.</summary>
    /// <param name="key">The key, already bounded by the caller where a visitor chose it.</param>
    public static string NoStoreRegistered(string key) => "No Fisher store is registered under '" + key + "'.";

    /// <summary>A store that would not build; the exception's type, never its words, which may be the host's own.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string StoreCouldNotBeBuilt(string exceptionType) =>
        "the store could not be built (" + exceptionType + "): the application's own log and its Fisher configuration say why.";

    /// <summary>A database whose file is not there, which the studio shows and never opens.</summary>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="file">The file's name, without its directory.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string DatabaseNotCreated(string database, string file, string storeKey) =>
        "The database '" + database + "' of store '" + storeKey + "' has not been created: its file '" + file + "' does not exist yet, and Data Studio never creates one.";

    /// <summary>A scope that names a tenant the database does not hold.</summary>
    /// <param name="tenant">The tenant, escaped and bounded.</param>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string NotATenant(string tenant, string database, string storeKey) =>
        "'" + tenant + "' is not a tenant of database '" + database + "' in Fisher store '" + storeKey + "'.";

    /// <summary>A scope that names a database the store does not hold.</summary>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string NoDatabase(string database, string storeKey) =>
        "Fisher store '" + storeKey + "' has no database with the identity '" + database + "'.";

    /// <summary>The tenant registry's file is not there, so no tenant of it is listed.</summary>
    /// <param name="file">The registry file's name, without its directory.</param>
    public static string RegistryNotCreated(string file) =>
        "The tenant registry has not been created: its file '" + file + "' or its tenants table does not exist yet, and Data Studio never creates one.";

    /// <summary>The tenant registry was handed to Fisher as a data source, so there is no connection string for the studio to read it with.</summary>
    public static string RegistryNotReadable =>
        "The tenant registry is not readable by Data Studio: the application gave it to Fisher as a data source and not as a connection string, so its tenants are not listed.";

    /// <summary>The tenant registry could not be read this time.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string RegistryReadFailed(string exceptionType) =>
        "The tenant registry could not be read (" + exceptionType + "), so its tenants are not listed.";

    /// <summary>The tenants of a database found in its tenant columns are only some of them: the database has more tenanted tables than the studio reads.</summary>
    /// <param name="tables">How many tables are read.</param>
    public static string TenantListIncomplete(int tables) =>
        "Only the tenants in the first " + tables.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + " tables that carry a tenant are listed, so the list may be incomplete: type the tenant to use one that is not in it.";

    /// <summary>A listing of a store's databases cut at the studio's bound.</summary>
    /// <param name="count">How many databases are listed.</param>
    public static string DatabasesListingCapped(int count) =>
        "Only the first " + count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " databases of the store are listed.";
    /// <summary>
    /// What a table with Fisher's own prefix is called when no registered store declares it any more: the configuration that made it is gone, and the table is not the application's.
    /// </summary>
    public const string LeftOverByRemovedType = "left over by a removed Fisher type";

    /// <summary>The module's declarations are asked about something that is not a Fisher store.</summary>
    public const string NotAFisherSource = "Data Studio's Fisher module declares the objects of a Fisher store only.";

    /// <summary>What every sentence about a classification that could not be made adds: the studio shows nothing rather than a guess.</summary>
    public const string NoClassificationConsequence = "The studio cannot tell its tables from anybody else's, so it shows no classification until it can.";

    /// <summary>A store's configuration that could not be read, named: the visitor's own store, or another that its store policy admits. The exception's type, never its words.</summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string DeclarationsUnreadable(string storeKey, string exceptionType) =>
        "The configuration of Fisher store '" + storeKey + "' could not be read (" + exceptionType + "). " + NoClassificationConsequence;

    /// <summary>Another store's configuration that could not be read, unnamed: its key is not everybody's to learn.</summary>
    public static string OtherDeclarationsUnreadable =>
        "The configuration of a registered Fisher store could not be read. " + NoClassificationConsequence;

    /// <summary>Another store that would not build, unnamed: its key is not everybody's to learn.</summary>
    public static string OtherStoreNotBuilt =>
        "A registered Fisher store could not be built. " + NoClassificationConsequence;

    /// <summary>Another store that would not build, named, and why in the registry's own words.</summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="reason">The registry's sentence.</param>
    public static string OtherStoreNotBuiltNamed(string storeKey, string reason) =>
        "Fisher store '" + storeKey + "': " + reason + " " + NoClassificationConsequence;

    /// <summary>The store's tenant source is the application's own, which Data Studio does not ask to list its tenants.</summary>
    public static string SourceNotListed =>
        "The store's tenants come from a source of the application's own, which Data Studio does not ask to list: only the default tenant is shown.";
}
