namespace DataStudio.Fisher.Services;

/// <summary>The sentences of the projections area: the daemon card and the orphaned rows (D49: every sentence a visitor sees is here, never inline).</summary>
internal static partial class FisherWords
{
    /// <summary>The daemon card for a store whose projections an external system runs.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonExternallyManaged(string storeKey) =>
        "The async projections of Fisher store '" + storeKey + "' are run by an external system (its daemon mode is ExternallyManaged), and which node runs each agent is that system's to say.";

    /// <summary>The daemon card when the application registered no projection coordinator: the daemon, if there is one, runs elsewhere.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonNoCoordinator(string storeKey) =>
        "No projection coordinator is registered in this process for Fisher store '" + storeKey + "': its async daemon, if there is one, runs in another process, or the application did not call AddAsyncDaemon(). The progress below is read from the file either way.";

    /// <summary>The daemon card for a file whose daemon the studio does not look for: a runtime tenant's, or a tenancy of the application's own.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonNotLookedFor(string database, string storeKey) =>
        "Data Studio does not look for the daemon of database '" + database + "' of Fisher store '" + storeKey + "': its tenancy builds the file's database when it is asked, and asking the coordinator for the daemon of a database it has none for makes it look for new tenants and start their projections. The progress below is read from the file.";

    /// <summary>The daemon card for a coordinator that holds a daemon for the file.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonHosted(string storeKey) =>
        "The application's projection coordinator runs the async daemon of Fisher store '" + storeKey + "' in this process.";

    /// <summary>The daemon card for a coordinator that has no daemon for the file yet: its host has not started, or the file is not one it runs.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonNoneForFile(string database, string storeKey) =>
        "The application's projection coordinator has no daemon for database '" + database + "' of Fisher store '" + storeKey + "': its daemons exist only once the host has started, and only for the files the store runs.";

    /// <summary>The refusal for a projection the store does not register; the name is the visitor's, escaped and bounded.</summary>
    /// <param name="projectionName">The name that was asked for.</param>
    public static string UnknownProjection(string projectionName) =>
        "This store has no projection named '" + projectionName + "'.";

    /// <summary>What the orphan's row says in place of the removal call when its removal would reach a registered projection.</summary>
    /// <param name="projection">The registered projection's name, escaped and bounded.</param>
    public static string OrphanNotOfferedLiveProjection(string projection) =>
        "No removal call is shown: Fisher's removal also deletes the parked identities and slice-index rows of the version this name belongs to, and " + projection + " is registered at that version.";

    /// <summary>The explanation of the high-water mark: a Fisher file keeps no open transactions to ask about.</summary>
    public static string HighWaterNotExplained =>
        "Fisher numbers its events from the events table's own key, so no open transaction can hold a gap, and a SQLite file has no sessions or locks to ask: there is nothing to explain here.";

    /// <summary>The Overview's tile when the projection summary could not be read.</summary>
    /// <param name="exceptionType">The failure's type name.</param>
    public static string SummaryUnreadable(string exceptionType) => "The projections could not be read (" + exceptionType + ").";
}
