using System.Globalization;

namespace DataStudio.Database.Services.Sources;

/// <summary>
/// The sentences the database modules' sources say to a host or a visitor in the same words, once (D49). Where a sentence names
/// its module, the module's name is a parameter. A module whose words baseline pins one of these keeps a member on its own words
/// type that forwards here.
/// </summary>
internal static class StudioSourceWords
{
    /// <summary>A source's key the registry does not hold.</summary>
    /// <param name="key">The key, already bounded by the caller where a visitor chose it.</param>
    public static string NoDataSourceRegistered(string key) => "No data source is registered under '" + key + "'.";

    /// <summary>Why a source or a store could not be built, when the application's code threw: the exception's type, and where its words are.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string BuildThrew(string exceptionType) => Threw(exceptionType, DatabaseLog.StoreUnavailableEvent);

    /// <summary>What may be said of an exception the studio did not write: its type, and the event its words are logged as.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    /// <param name="loggedAs">The event, or <see langword="null" /> where none is written.</param>
    public static string Threw(string exceptionType, int? loggedAs) =>
        loggedAs is { } id
            ? exceptionType + " was thrown; event " + id.ToString(CultureInfo.InvariantCulture) + " in the server log says why"
            : exceptionType + " was thrown";

    /// <summary>What a host's data source factory answered when it returned nothing.</summary>
    public static string FactoryReturnedNoDataSource => "The factory returned no data source.";

    /// <summary>What a host's database source factory answered when it returned nothing.</summary>
    public static string FactoryReturnedNoDatabaseSource => "The factory returned no database source.";

    /// <summary>The container a module resolves from does not resolve keyed services.</summary>
    public static string NoKeyedServices => "The application's service provider does not support keyed services.";

    /// <summary>A source the container registers with a lifetime a module cannot keep for the life of the process.</summary>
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
    /// <param name="module">The module's name.</param>
    public static string NoTenants(string tenant, string sourceKey, string module) =>
        "'" + tenant + "' is not a tenant of data source '" + sourceKey + "': the " + module + " module's sources have no tenants.";

    /// <summary>A scope that names no database.</summary>
    /// <param name="sourceKey">The source's key.</param>
    /// <param name="module">The module's name.</param>
    public static string ScopeNamesNoDatabase(string sourceKey, string module) =>
        "The scope names no database of data source '" + sourceKey + "': the " + module + " module resolves a database only by its name.";

    /// <summary>A host's database that could not be opened.</summary>
    /// <param name="identity">The name, escaped and bounded.</param>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string DatabaseCouldNotBeOpened(string identity, string reason) =>
        "its database '" + identity + "' could not be opened: " + reason;

    /// <summary>A host's database that left the list, as the scope's resolution is told.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="database">The database's name, escaped and bounded.</param>
    public static string ScopeDatabaseGone(string key, string database) => "data source '" + key + "' no longer has a database named '" + database + "'.";

    /// <summary>A data source of one database, asked for another.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="identity">The one database's name.</param>
    /// <param name="asked">The name that was asked for.</param>
    public static string DataSourceIsOneDatabase(string key, string identity, string asked) =>
        "Data source '" + key + "' is one database, named '" + identity + "', not '" + asked + "'.";

    /// <summary>A host's source that lists no database of the name asked for.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="asked">The name that was asked for.</param>
    public static string DataSourceListsNoDatabase(string key, string asked) => "Data source '" + key + "' lists no database named '" + asked + "'.";

    /// <summary>A host's database that left the list between the listing and the opening, as an unattended caller is told.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="database">The database's name.</param>
    public static string DatabaseGone(string key, string database) => "Data source '" + key + "' no longer has a database named '" + database + "'.";

    /// <summary>A host's database that could not be handed over, as an unattended caller is told.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="database">The database's name.</param>
    public static string DatabaseNotHandedOver(string key, string database) =>
        "Data source '" + key + "' could not hand over database '" + database + "': the host's database source failed or took too long.";

    /// <summary>A host's database source that did not hand over a database in time.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="database">The database's name, escaped and bounded.</param>
    /// <param name="timeout">The budget that ran out.</param>
    public static string SourceDidNotHandOver(string key, string database, TimeSpan timeout) =>
        "The database source '" + key + "' did not hand over database '" + database + "' within " + Seconds(timeout) + " s.";

    /// <summary>A host's database source that did not list its databases in time.</summary>
    /// <param name="key">The source's key.</param>
    /// <param name="timeout">The budget that ran out.</param>
    public static string SourceDidNotList(string key, TimeSpan timeout) =>
        "The database source '" + key + "' did not list its databases within " + Seconds(timeout) + " s.";

    private static string Seconds(TimeSpan timeout) => timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture);
}
