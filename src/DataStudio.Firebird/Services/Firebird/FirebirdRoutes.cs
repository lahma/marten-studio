namespace DataStudio.Firebird.Services.Firebird;

/// <summary>The Firebird module's addresses below the mount.</summary>
internal static class FirebirdRoutes
{
    /// <summary>The Firebird module's segment: its key, its page assembly's compile-time root without the slash, and its home route.</summary>
    public const string Root = "firebird";

    /// <summary>The Health page's address below the mount.</summary>
    public const string Health = Root + "/health";

    /// <summary>The Monitoring page's address below the mount.</summary>
    public const string Monitoring = Root + "/activity";

    /// <summary>The address of one Firebird page below the mount: <c>Page("database")</c> is <c>firebird/database</c>.</summary>
    /// <param name="relative">The page's path below the module's segment, with no leading slash.</param>
    public static string Page(string relative) => Root + "/" + relative;
}
