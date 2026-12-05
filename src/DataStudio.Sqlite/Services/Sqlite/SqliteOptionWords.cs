namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// The four sentences of the SQLite pages that name an option of the module's host-facing options, spelled from the options type's name and the scope policy's name the host configured:
/// <c>SqliteOptions</c> in a SQLite host, <c>FisherOptions</c> in a Fisher one. <see cref="SqliteWords" /> says them with the SQLite names (its baseline pins that, byte for byte), and the readers
/// and pages say them with the names of the settings they run under, as <see cref="SqliteWords.MeasurementStopped" /> does.
/// </summary>
internal static class SqliteOptionWords
{
    /// <summary>What the Connection page says to a visitor the scope policy refused.</summary>
    /// <param name="optionsName">The options type's name.</param>
    /// <param name="scopePolicyName">The name of the option that holds the scope policy.</param>
    public static string ConnectionNotAuthorized(string optionsName, string scopePolicyName) =>
        "Your account may not see how this database is connected to. The source policy (" + optionsName + "." + scopePolicyName + ") refused it, and the connection of a database belongs to no tenant.";

    /// <summary>What the Storage page says to a visitor the scope policy refused.</summary>
    /// <param name="optionsName">The options type's name.</param>
    /// <param name="scopePolicyName">The name of the option that holds the scope policy.</param>
    public static string StorageNotAuthorized(string optionsName, string scopePolicyName) =>
        "Your account may not see this database's storage. The source policy (" + optionsName + "." + scopePolicyName + ") refused it, and the size of a database belongs to no tenant.";

    /// <summary>What the Storage page says about measuring tables.</summary>
    /// <param name="optionsName">The options type's name.</param>
    public static string MeasureNote(string optionsName) =>
        "Measuring reads every page of the file, for up to QueryTimeout: on a rollback-journal database the application's writes wait meanwhile, and in WAL the -wal file grows. "
        + "It needs " + optionsName + ".Capabilities.BrowseDatabase, is recorded in the Activity log, runs only when you ask, one run at a time, and is not repeated by Refresh.";

    /// <summary>What the page says to a visitor the write policy refused.</summary>
    /// <param name="optionsName">The options type's name.</param>
    public static string MeasureNotAuthorized(string optionsName) =>
        "Your account may not measure the tables here. The write policy (" + optionsName + ".WriteAuthorizationPolicy) refused it: measuring reads every page of the file.";
}
