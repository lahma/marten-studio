namespace DataStudio.Postgres.Services;

/// <summary>
/// The addresses of the Postgres module's pages (the whole address below the mount, <c>postgres/plan</c>) and the query-string names a link to one carries, for what the diagnostics engine
/// says and a UI draws: a finding's link, <c>GetStudioPath</c>, the remedies that name a page. The query-string names a link carries are
/// <c>DatabasePageRoutes</c>'s, in the database core.
/// </summary>
/// <remarks>
/// <para>
/// <b>One spelling.</b> The UI's own link classes (<c>DatabaseLinks</c>, <c>PlanLinks</c>) build the visitor's links around
/// these, and the engine builds the host's mount-relative strings from the same constants, so the two cannot drift. A route
/// is relative to wherever a UI is mounted and meaningless where none is; it starts with <see cref="PostgresRoutes.Root" />.
/// </para>
/// </remarks>
internal static class StudioPageRoutes
{
    /// <summary>The Plan page's address below the mount.</summary>
    public const string Plan = PostgresRoutes.Root + "/plan";

    /// <summary>Database › Connection's address below the mount (1.1).</summary>
    public const string Connection = PostgresRoutes.Root + "/database/connection";

    /// <summary>The database browser: the schemas, the kind tabs and the grids.</summary>
    public const string DatabaseBrowser = PostgresRoutes.Root + "/database";
}
