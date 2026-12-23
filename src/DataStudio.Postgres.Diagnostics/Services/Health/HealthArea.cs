using DataStudio.Database.Services.Health;

namespace DataStudio.Postgres.Services.Health;

/// <summary>Which part of the store a check is about - how the Health page groups its findings.</summary>
/// <remarks>
/// <para>
/// Declared in the order the page draws them: the daemon first, because "why aren't my projections moving" is
/// the question people ask most; then the store's own data; then the server the store runs on; and the store's
/// configuration last. The value is never persisted - a mute key, a history series and a docs link all name an
/// area by its code or its file - so a member added in the middle moves nothing a visitor kept.
/// </para>
/// <para>
/// <see cref="Replication" /> and <see cref="Server" /> were added in 0.4 (R1, decision 1): what a replication
/// slot holds and what the server is configured to risk are neither the store's tables nor its sessions, and
/// <see cref="HealthArea.Configuration" /> stays the store's own, read with no I/O.
/// </para>
/// </remarks>
internal enum HealthArea
{
    /// <summary>The async daemon, its shards and the high-water mark (D codes).</summary>
    Daemon,

    /// <summary>The event store's traffic and shape (E codes).</summary>
    Events,

    /// <summary>Marten's tables and their indexes (T codes).</summary>
    Tables,

    /// <summary>Connections, sessions and locks (C codes).</summary>
    Connections,

    /// <summary>Replication slots and the WAL they hold (R codes).</summary>
    Replication,

    /// <summary>The Postgres server itself: its version, its settings, its storage (S codes).</summary>
    Server,

    /// <summary>The store's own configuration (K codes).</summary>
    Configuration,
}

/// <summary>
/// The areas of the Postgres family's checks, as the shared health framework takes them: each <see cref="HealthArea" />'s letter, heading,
/// docs file and place, and where this build's docs are published.
/// </summary>
internal static class PostgresHealthAreas
{
    /// <summary>
    /// Where the published docs live for this build (<see cref="HealthDocs" />); the area's file and anchor are appended.
    /// </summary>
    internal static string DocsRoot { get; } = HealthDocs.RootOf(typeof(PostgresHealthAreas));

    private static readonly Dictionary<HealthArea, HealthAreaInfo> ByArea = new HealthAreaInfo[]
    {
        Info(HealthArea.Daemon, 'D', "Daemon and high water"),
        Info(HealthArea.Events, 'E', "Events"),
        Info(HealthArea.Tables, 'T', "Tables and indexes"),
        Info(HealthArea.Connections, 'C', "Connections and sessions"),
        Info(HealthArea.Replication, 'R', "Replication and WAL"),
        Info(HealthArea.Server, 'S', "Server"),
        Info(HealthArea.Configuration, 'K', "Configuration"),
    }.ToDictionary(static x => (HealthArea) x.Order);

    private static readonly Dictionary<char, HealthArea> ByLetter = ByArea.ToDictionary(static x => x.Value.Letter, static x => x.Key);

    /// <summary>The table the registry reads its code letters, areas and docs addresses from.</summary>
    public static HealthAreaTable Table { get; } = new([.. ByArea.Values]);

    /// <summary>An area as the framework takes it.</summary>
    /// <param name="area">The area.</param>
    public static HealthAreaInfo Of(HealthArea area) => ByArea[area];

    /// <summary>The same, read off the value: <c>HealthArea.Tables.AsInfo()</c>.</summary>
    /// <param name="area">The area.</param>
    public static HealthAreaInfo AsInfo(this HealthArea area) => Of(area);

    /// <summary>
    /// The area an info of this table names; <see cref="HealthArea.Daemon" />, the first, for none - which is what an area nobody
    /// stamped has always read as.
    /// </summary>
    /// <param name="info">The info, or <see langword="null" />.</param>
    public static HealthArea AreaOf(HealthAreaInfo? info) => info is null ? default : ByLetter[info.Letter];

    /// <summary>The docs root for an informational version (<see cref="HealthDocs.RootFor" />).</summary>
    internal static string DocsRootFor(string? informationalVersion) => HealthDocs.RootFor(informationalVersion);

    private static HealthAreaInfo Info(HealthArea area, char letter, string title) =>
        new(letter, title, area.ToString().ToLowerInvariant() + ".md", (int) area)
        {
            Name = area.ToString(),
            DocsRoot = DocsRoot,
        };
}

/// <summary>
/// The shared health types as the Postgres family reads them: their area as a <see cref="HealthArea" />, the docs addresses, and the
/// report's parts only this family has - C# 14 extension members, so that call sites read as they always have.
/// </summary>
internal static class PostgresHealthModel
{
    extension(HealthFinding finding)
    {
        /// <summary>The check's area.</summary>
        public HealthArea Area => PostgresHealthAreas.AreaOf(finding.AreaInfo);
    }

    extension(HealthCheckStatus status)
    {
        /// <summary>The check's area.</summary>
        public HealthArea Area => PostgresHealthAreas.AreaOf(status.AreaInfo);
    }

    extension(HealthCheckInfo info)
    {
        /// <summary>The area.</summary>
        public HealthArea Area => PostgresHealthAreas.AreaOf(info.AreaInfo);
    }

    extension(HealthCheckInfo)
    {
        /// <summary>The docs file of an area.</summary>
        /// <param name="area">The area.</param>
        public static string AreaFileName(HealthArea area) => PostgresHealthAreas.Of(area).DocsFile;

        /// <summary>Where the published docs live for this build.</summary>
        public static string DocsRoot => PostgresHealthAreas.DocsRoot;

        /// <summary>The docs root for an informational version.</summary>
        /// <param name="informationalVersion">The version.</param>
        public static string DocsRootFor(string? informationalVersion) => PostgresHealthAreas.DocsRootFor(informationalVersion);
    }

    extension(HealthSweep sweep)
    {
        /// <summary>The statistics window a regular sweep computed, or <see langword="null" />.</summary>
        public StatisticsWindow? Statistics => sweep.Engine as StatisticsWindow;
    }
}
