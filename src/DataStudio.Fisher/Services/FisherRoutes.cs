namespace DataStudio.Fisher.Services;

/// <summary>The Fisher module's addresses below the mount.</summary>
internal static class FisherRoutes
{
    /// <summary>The Fisher module's segment: its key, its page assembly's compile-time root without the slash, and its home route.</summary>
    public const string Root = "fisher";

    /// <summary>The address of one of the module's pages below the mount: <c>Page("schema")</c> is <c>fisher/schema</c>.</summary>
    /// <param name="relative">The page's path below the module's segment, with no leading slash.</param>
    public static string Page(string relative) => Root + "/" + relative;

    /// <summary>The Schema page: this file against this host's Fisher options.</summary>
    public static string SchemaRoute => Page("schema");
}
