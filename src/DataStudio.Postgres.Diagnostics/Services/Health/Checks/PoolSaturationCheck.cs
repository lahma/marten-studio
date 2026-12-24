using System.Globalization;
using DataStudio.Database.Services.Health;

using DataStudio.Postgres.Services.Sources;
using DataStudio.Postgres.Services.Database;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Postgres.Services.Health.Checks;

/// <summary>What C01 reads.</summary>
/// <param name="Pooling">Whether the database's data source pools at all.</param>
/// <param name="ConfiguredMax">Its connection string's <c>Max Pool Size</c>.</param>
/// <param name="Used">Connections lent out, as Npgsql's pool reports it.</param>
/// <param name="Idle">Connections open and idle.</param>
/// <param name="ReportedMax">The ceiling Npgsql reports, which wins over the configured one when present.</param>
/// <param name="PoolsInProcess">How many Npgsql pools the process has, for the caveat.</param>
/// <param name="ReadAt">When the pool was read.</param>
internal sealed record PoolFacts(
    bool Pooling,
    int ConfiguredMax,
    int Used,
    int Idle,
    int? ReportedMax,
    int PoolsInProcess,
    DateTimeOffset ReadAt)
{
    /// <summary>
    /// The Npgsql instruments the pool was read from, which the caveat names: Npgsql 8 and 9's unless the process's
    /// Npgsql published 10's.
    /// </summary>
    public NpgsqlPoolInstruments Instruments { get; init; } = NpgsqlPoolInstruments.UpToNpgsql9;

    /// <summary>
    /// Issue #44: how many of the pool's connections the studio held at the reading, and its cap - or <see langword="null" />
    /// when no studio share is kept for this pool.
    /// </summary>
    public (int InUse, int Max)? Studio { get; init; }

    /// <summary>
    /// Issue #49: the data source's <c>Maximum Pool Size</c> when it, and not <c>MaxStudioConnections</c>, held the studio's cap
    /// (<see cref="Studio" />'s <c>Max</c>); otherwise <see langword="null" />.
    /// </summary>
    public int? StudioPoolSize { get; init; }

    /// <summary>The ceiling the pool is judged against.</summary>
    public int Max => ReportedMax is > 0 ? ReportedMax.Value : ConfiguredMax;

    /// <summary>Whether every connection is lent out.</summary>
    public bool Saturated => Pooling && Max > 0 && Used >= Max;
}

/// <summary>
/// C01: this process's connection pool to the database is (nearly) used up - read in process, from Npgsql's own
/// pool counters.
/// </summary>
/// <remarks>
/// <para>
/// Tier 0: no SQL. <see cref="SessionPoolObserver" /> listens to Npgsql's two observable pool instruments - by
/// either of their names, Npgsql 8 and 9's or Npgsql 10's (<see cref="NpgsqlPoolInstruments" />) - for as long as
/// this gatherer holds a lease, and reads them once. Synchronous instruments are never enabled, so nothing is
/// recorded per command - which is also why "pending requests" is not read: Npgsql 9.0.4 and 10.0.3 both keep that
/// one as a synchronous counter. A pool lent out to its ceiling on two consecutive samples is the same
/// condition seen from the other side: every request that wants a connection then is waiting.
/// </para>
/// <para>
/// The pool is matched to the database by Npgsql's pool name tag (<c>pool.name</c>, from Npgsql 10
/// <c>db.client.connection.pool.name</c>), which is the data source's connection string unless the host named the
/// data source, and then its name (issue #86); a pool the data source's name or connection string does not find is not
/// guessed at, and the check says so (<see cref="HealthCheckUnavailableException" />). The caveat names the instruments that were read, so a host on Npgsql 9 reads what it always
/// has.
/// </para>
/// </remarks>
[HealthCheck("C01", HealthArea.Connections, HealthCostTier.InProcess, "Connection pool saturated", Reads = "pool")]
internal sealed class PoolSaturationCheck : HealthCheck<PoolFacts>
{
    /// <summary>Whether the pool was fully lent out, by sweep.</summary>
    internal const string SaturatedSeries = "connections.pool-saturated";

    /// <summary>Connections lent out, by sweep.</summary>
    internal const string UsedSeries = "connections.pool-used";

    /// <summary>The ceiling, by sweep.</summary>
    internal const string MaxSeries = "connections.pool-max";

    /// <summary>
    /// Why C01 is unavailable when the data source's pool is not among the meter's. The same text on every Npgsql: on 11 a pool is named
    /// after its <c>Application Name</c> when it has one, on 9 and 10 only <c>NpgsqlDataSourceBuilder.Name</c> or the connection string
    /// named it.
    /// </summary>
    internal const string PoolNotReported =
        "This database's Npgsql pool is not among the pools Npgsql reports in this process, by its data source's name "
        + "(NpgsqlDataSourceBuilder.Name), its Application Name on Npgsql 11, or its connection string. The pool is not judged.";

    /// <inheritdoc />
    public override Task<PoolFacts> GatherAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        DatabasePoolSettings settings = DatabasePoolSettings.Of(context.Target)
            ?? throw new HealthCheckUnavailableException(
                "This database's data source is not one the studio can read pool settings from, so its pool is not judged.");

        if (!settings.Pooling)
        {
            return Task.FromResult(new PoolFacts(false, settings.MaxPoolSize, 0, 0, null, 0, context.Now));
        }

        SessionPoolObserver observer = context.Services.GetService<SessionPoolObserver>()
            ?? throw new HealthCheckUnavailableException("The studio's pool observer is not registered in this container.");

        using SessionPoolLease lease = observer.Lease();
        IReadOnlyList<NpgsqlPoolReading> pools = lease.Read();

        NpgsqlPoolReading? mine = pools.FirstOrDefault(x => DatabasePoolSettings.IsPoolOf(context.Target, x.PoolName))
            ?? throw new HealthCheckUnavailableException(PoolNotReported);

        if (mine.IsAmbiguous)
        {
            throw new HealthCheckUnavailableException(context.Settings.Text.AmbiguousPoolNotChecked);
        }

        return Task.FromResult(new PoolFacts(true, settings.MaxPoolSize, mine.Used, mine.Idle, mine.Max, pools.Count, context.Now)
        {
            Instruments = mine.Instruments,
            Studio = Internal.Sql.StudioConnectionPools.Of(context.Target.NpgsqlDataSource()) is { } share ? (share.InUse, share.Max) : null,
            StudioPoolSize = Internal.Sql.StudioConnectionPools.Of(context.Target.NpgsqlDataSource())?.PoolSize,
        });
    }

    /// <inheritdoc />
    public override IEnumerable<HealthSamplePart> Sample(PoolFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (!facts.Pooling || facts.Max <= 0)
        {
            yield break;
        }

        yield return new HealthSamplePart(UsedSeries, facts.Used);
        yield return new HealthSamplePart(MaxSeries, facts.Max);
        yield return new HealthSamplePart(SaturatedSeries, facts.Saturated ? 1 : 0);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(PoolFacts facts, HealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        if (!facts.Pooling)
        {
            return HealthVerdict.Quiet(
                "This database's data source does not pool (Pooling=false): every connection is a new physical one, so there is no pool to use up.");
        }

        if (facts.Max <= 0)
        {
            return HealthVerdict.Quiet("Npgsql reports no ceiling for this database's pool.");
        }

        double share = (double) facts.Used / facts.Max;
        string usage = facts.Used.ToString(CultureInfo.InvariantCulture) + " of " + facts.Max.ToString(CultureInfo.InvariantCulture);

        IReadOnlyList<(DateTimeOffset At, double Value)> points = evaluation.History.Trend(SaturatedSeries).Points;

        // The history holds this sweep's own sample when the sweep kept one: a regular sweep whose sample is far
        // enough from the last. When it did not - too close to the previous one, or a unit test with no history -
        // this sweep's reading counts on its own, after the samples before it.
        bool thisSweepRecorded = points.Count > 0 && points[^1].At == evaluation.Now;
        int saturatedInARow = 0;

        if (facts.Saturated)
        {
            for (int i = points.Count - 1 - (thisSweepRecorded ? 1 : 0); i >= 0 && points[i].Value >= 1; i--)
            {
                saturatedInARow++;
            }

            saturatedInARow++;
        }

        bool critical = facts.Saturated && saturatedInARow >= ConnectionThresholds.PoolSaturatedSamples;

        if (!critical && share <= ConnectionThresholds.PoolUsedWarning)
        {
            return HealthVerdict.Quiet(usage + " connections of this process's pool are in use.");
        }

        List<HealthEvidence> evidence =
        [
            new("In use", usage + " (" + SessionText.Percent(share) + ")"),
            new("Idle in the pool", facts.Idle.ToString(CultureInfo.InvariantCulture)),
            new("Max Pool Size", facts.Max.ToString(CultureInfo.InvariantCulture)),
        ];

        // Issue #44: so the remedy is not "raise Max Pool Size" when the cause was somebody's console.
        if (facts.Studio is { } studio)
        {
            evidence.Add(new HealthEvidence(
                "Held by the studio",
                studio.InUse.ToString(CultureInfo.InvariantCulture) + " of them (it holds at most " + studio.Max.ToString(CultureInfo.InvariantCulture)
                + ", MaxStudioConnections"
                + (facts.StudioPoolSize is { } poolSize
                    ? ", held to the data source's Maximum Pool Size of " + poolSize.ToString(CultureInfo.InvariantCulture)
                    : string.Empty)
                + ")"));
        }

        if (facts.Saturated)
        {
            evidence.Add(new HealthEvidence(
                "Fully used",
                saturatedInARow.ToString(CultureInfo.InvariantCulture) + " consecutive sample" + (saturatedInARow == 1 ? string.Empty : "s")));
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "C01",
            Severity = critical ? HealthSeverity.Critical : HealthSeverity.Warning,
            Title = critical
                ? "This process's connection pool to the database has been fully in use on consecutive checks"
                : "This process's connection pool to the database is nearly used up",
            WhyItMatters =
                evaluation.Text.PoolBorrowers + " borrows its connection from this pool. When all of "
                + "them are lent out, the next one waits inside Npgsql for up to its Timeout and then fails with \"The connection "
                + "pool has been exhausted\" - so the application stalls while Postgres itself looks idle. A pool that fills up is "
                + "more often connections held too long (idle in a transaction, C04; long statements, C05; sessions that are never "
                + "disposed) than a ceiling that is too low.",
            Evidence = evidence,
            Caveat =
                "Read in this process from Npgsql's own pool counters (" + facts.Instruments.Usage + " and " + facts.Instruments.Max + ") at "
                + EvidenceTime.Utc(facts.ReadAt) + ", including the studio's own connection while it "
                + "checks. Other processes on this database have pools of their own, which this does not see. Npgsql counts waiting "
                + "requests only per request, which the studio never listens to, so \"fully in use\" is read from the pool reaching its "
                + "ceiling on consecutive checks, one HealthInterval apart.",
            Remedy = new HealthRemedy(evaluation.Text.PoolRemedyCode, evaluation.Text.PoolRemedyExplanation),
        });
    }
}
