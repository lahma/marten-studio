using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Services.Health;

/// <summary>
/// Which server answered the regular sweep, and the compute capacity the host's source reported for it (issue #8 A1, A8) - one
/// line on the Health page, both Overviews and the Server page, for a visitor through the database-wide gate.
/// </summary>
/// <param name="AnsweredBy">
/// "instance studio-test-instance-2 (a reader), Aurora 16.4.1" (<see cref="PostgresServerFacts.AnsweredBy" />), or
/// <see langword="null" /> on a platform that names no instance.
/// </param>
/// <param name="StartedAt">When that server started, or <see langword="null" /> when it was not read.</param>
/// <param name="Capacity">"4.5 ACU (min 0.5, max 16), measured 2026-11-04 12:01:00 UTC", or <see langword="null" /> without a reading.</param>
/// <param name="CapacityUnknown">Why a registered source gave none this interval, or <see langword="null" />.</param>
internal sealed record HealthServerLine(string? AnsweredBy, DateTimeOffset? StartedAt, string? Capacity, string? CapacityUnknown)
{
    /// <summary>The capacity <see cref="Capacity" /> words, as the host's source reported it, for the studio's snapshot download.</summary>
    public PostgresComputeCapacity? Compute { get; init; }

    /// <summary>
    /// What the regular sweep read of the server and its capacity (its shared reads), or <see langword="null" /> when it read
    /// nothing worth a line: no instance to name, and no capacity source registered.
    /// </summary>
    public static HealthServerLine? Of(HealthSweep sweep)
    {
        ArgumentNullException.ThrowIfNull(sweep);

        sweep.TryShared(HealthServerQueries.PlatformKey, out PostgresServerFacts? server);
        sweep.TryShared(Aurora.CapacityReading.Key, out Aurora.CapacityReading? capacity);

        string? answeredBy = server?.AnsweredBy;
        string? reading = capacity?.Text;
        string? unknown = capacity is { SourceRegistered: true, Capacity: null } ? "capacity unknown this interval: " + capacity.Unknown : null;

        return answeredBy is null && reading is null && unknown is null
            ? null
            : new HealthServerLine(answeredBy, answeredBy is null ? null : server?.StartedAt, reading, unknown) { Compute = capacity?.Capacity };
    }
}

/// <summary>What the Postgres family adds to a health report for a visitor through the database-wide gate (<see cref="HealthReport.Engine" />).</summary>
/// <param name="Server">Which server answered and its capacity.</param>
/// <param name="StatisticsReset">That the statistics look reset since the last check.</param>
/// <param name="Cost">What the studio itself spent in this database lately.</param>
/// <param name="StudioConnections">The studio's share of the database's pool.</param>
internal sealed record PostgresHealthReportPart(
    HealthServerLine? Server = null,
    string? StatisticsReset = null,
    StudioCost? Cost = null,
    StudioConnectionShare? StudioConnections = null)
{
    /// <summary>A part with nothing in it.</summary>
    public static PostgresHealthReportPart None { get; } = new();

    /// <summary>The part a report holds, or one with nothing in it.</summary>
    /// <param name="report">The report.</param>
    public static PostgresHealthReportPart Of(HealthReport report) => report.Engine as PostgresHealthReportPart ?? None;
}

/// <summary>The Postgres family's parts of a health report, under the names they are read by - C# 14 extension members.</summary>
internal static class PostgresHealthReport
{
    extension(HealthReport report)
    {
        /// <summary>
        /// Which server answered and its capacity, for a visitor through the database-wide gate - an instance id is the cluster's
        /// own name for one of its instances, database-wide information (D29) - or <see langword="null" />.
        /// </summary>
        public HealthServerLine? Server
        {
            get => PostgresHealthReportPart.Of(report).Server;
            set => report.Engine = PostgresHealthReportPart.Of(report) with { Server = value };
        }

        /// <summary>
        /// "The statistics look reset since the last check: another instance answered; its counters started at ...": said once,
        /// in the sweep that first sees a reset, so a failover reads as such and not as a quiet database - for a visitor through
        /// the database-wide gate, the window's own. <see langword="null" /> otherwise.
        /// </summary>
        public string? StatisticsReset
        {
            get => PostgresHealthReportPart.Of(report).StatisticsReset;
            set => report.Engine = PostgresHealthReportPart.Of(report) with { StatisticsReset = value };
        }

        /// <summary>
        /// What the studio itself spent in this database in the last five minutes, or <see langword="null" /> for a
        /// visitor short of the database-wide gate - it is a number about the database as a whole.
        /// </summary>
        public StudioCost? Cost
        {
            get => PostgresHealthReportPart.Of(report).Cost;
            set => report.Engine = PostgresHealthReportPart.Of(report) with { Cost = value };
        }

        /// <summary>
        /// Issue #44: the studio's share of this database's pool - how many of its connections the studio may hold at a time
        /// (<c>MaxStudioConnections</c>, never above the data source's <c>Maximum Pool Size</c>, issue #49) and how many it holds now - or
        /// <see langword="null" /> when the source exposes no pool, or under the same gate as the cost.
        /// </summary>
        public StudioConnectionShare? StudioConnections
        {
            get => PostgresHealthReportPart.Of(report).StudioConnections;
            set => report.Engine = PostgresHealthReportPart.Of(report) with { StudioConnections = value };
        }
    }
}
