namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>The SQLite module's addresses below the mount.</summary>
internal static class SqliteRoutes
{
    /// <summary>The SQLite module's segment: its key, its page assembly's compile-time root without the slash, and its home route.</summary>
    public const string Root = "sqlite";

    /// <summary>The Health page's address below the mount.</summary>
    public const string Health = Root + "/health";

    /// <summary>The address of one SQLite page below the mount: <c>Page("database/connection")</c> is <c>sqlite/database/connection</c>.</summary>
    /// <param name="relative">The page's path below the module's segment, with no leading slash.</param>
    public static string Page(string relative) => Root + "/" + relative;
}
