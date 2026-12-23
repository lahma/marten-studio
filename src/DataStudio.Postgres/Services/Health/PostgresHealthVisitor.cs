using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Npgsql;

namespace DataStudio.Postgres.Services.Health;

/// <summary>What the Postgres module says and reads about a visitor's report (<see cref="IHealthVisitorModule" />).</summary>
internal sealed class PostgresHealthVisitor : IHealthVisitorModule
{
    private readonly IStudioSettings settings;
    private readonly StudioDatabaseTime meter;

    public PostgresHealthVisitor(IStudioSettings settings, StudioDatabaseTime? meter = null)
    {
        this.settings = settings;
        this.meter = meter ?? StudioDatabaseTime.Shared;
    }

    /// <inheritdoc />
    /// <remarks>The service's name when it was this module's, which a host's log filters may name.</remarks>
    public string LogCategory => "DataStudio.Postgres.Services.Health.HealthService";

    /// <inheritdoc />
    /// <remarks>The reader's name when it was this module's, which a host's log filters may name.</remarks>
    public string BadgeLogCategory => "DataStudio.Postgres.Services.Live.NavIndicatorService";

    /// <inheritdoc />
    public string DatabaseGateReason => settings.Text.DatabaseGateReason;

    /// <inheritdoc />
    /// <remarks>
    /// The studio's own footprint in the database, its share of the pool, the server's line and whether the statistics look
    /// reset: every one of them a number about the database, so for the database-wide gate alone.
    /// </remarks>
    public object? ReportPart(ResolvedSource whole, HealthSweep regular)
    {
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(regular);

        return new PostgresHealthReportPart(
            HealthServerLine.Of(regular),
            regular.Statistics is { LooksReset: true } window
                ? "The statistics look reset since the last check: " + (window.Signal ?? window.ReasonText) + ". Rates and verdicts that "
                  + "need a long window are judged again once the counters have counted long enough."
                : null,
            meter.Total(CostKey(whole.Target)),
            StudioConnectionPools.Of(whole.Target.NpgsqlDataSource()) is { } share
                ? new StudioConnectionShare(share.Max, share.InUse, share.Configured, share.PoolSize)
                : null);
    }

    /// <summary>
    /// The key the studio-cost meter files this database under - read off an unopened connection's settings,
    /// which costs no I/O.
    /// </summary>
    private static string CostKey(IStudioDatabase database)
    {
        using NpgsqlConnection connection = database.CreateNpgsqlConnection(StudioConnectionUsage.ReadWrite);
        return StudioDatabaseTime.KeyOf(connection);
    }
}
