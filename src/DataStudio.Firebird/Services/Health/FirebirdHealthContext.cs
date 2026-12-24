using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Health;

/// <summary>
/// What a Firebird check reads through: the database being swept, the module's one way to read it (D58), and the monitoring page's snapshot of the <c>MON$</c>
/// tables, which is read once for every check of a sweep that asks.
/// </summary>
internal sealed class FirebirdHealthContext : HealthCheckContextBase
{
    /// <summary>The shared read of the monitoring tables, which the sweep itself takes up once the checks have run.</summary>
    internal const string ActivityKey = "firebird.activity";

    private const string IndexesKey = "firebird.indexes";

    private readonly FirebirdReader reader;
    private readonly IFirebirdActivitySnapshots snapshots;

    /// <summary>The context of one check of one sweep.</summary>
    public FirebirdHealthContext(
        ResolvedSource source,
        IHealthSettings settings,
        IStudioRuntime studioRuntime,
        IServiceProvider services,
        DateTimeOffset now,
        HealthSweepMemo memo,
        FirebirdReader reader,
        IFirebirdActivitySnapshots snapshots,
        CancellationToken sweepToken)
        : base(source, settings, studioRuntime, services, NoHealthStatements.Instance, now, memo, sweepToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(snapshots);
        this.reader = reader;
        this.snapshots = snapshots;
    }

    /// <summary>The database.</summary>
    /// <exception cref="HealthCheckUnavailableException">The source's database is not one of Firebird's.</exception>
    public FirebirdDatabase Database =>
        Target as FirebirdDatabase ?? throw new HealthCheckUnavailableException(FirebirdWords.ReadsOnlyItsOwnDatabases);

    /// <summary>Runs <paramref name="work" /> in a read-only transaction of the module's reader.</summary>
    /// <param name="work">The statements.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public Task<T> ReadAsync<T>(Func<FirebirdReadSession, CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        reader.ReadAsync(Database, work, cancellationToken);

    /// <summary>One snapshot of the monitoring tables, the monitoring page's own, read in one transaction.</summary>
    public Task<FirebirdActivitySnapshot> ActivityAsync()
    {
        FirebirdDatabase database = Database;

        return Shared(ActivityKey, token => snapshots.GetAsync(StoreKey, database, token));
    }

    /// <summary>The snapshot, for a check that needs what other users' connections do.</summary>
    /// <exception cref="HealthCheckUnavailableException">The login is shown only its own user's connections, which says nothing of the others.</exception>
    public async Task<FirebirdActivitySnapshot> EveryConnectionAsync()
    {
        FirebirdActivitySnapshot snapshot = await ActivityAsync().ConfigureAwait(false);

        return snapshot.SeesEveryConnection ? snapshot : throw new HealthCheckUnavailableException(FirebirdWords.HealthSeesOwnConnectionsOnly);
    }

    /// <summary>Every index of the application's tables, read once a sweep.</summary>
    public Task<IReadOnlyList<FirebirdHealthIndexRow>> IndexesAsync() =>
        Shared(IndexesKey, token => ReadAsync(FirebirdHealthQueries.ReadIndexesAsync, token));
}

/// <summary>What a Firebird evaluator is handed besides its facts.</summary>
/// <param name="Now">When the facts were read.</param>
/// <param name="StudioRuntime">The libraries the module's sources run on.</param>
/// <param name="History">The database's samples.</param>
internal sealed record FirebirdHealthEvaluation(DateTimeOffset Now, IStudioRuntime StudioRuntime, HealthHistoryView History)
    : HealthEvaluationBase(Now, StudioRuntime, History);

/// <summary>The base of the Firebird module's checks: the framework's, over the module's context and evaluation.</summary>
/// <typeparam name="TFacts">What the gatherer reads and the evaluator judges.</typeparam>
internal abstract class FirebirdHealthCheck<TFacts> : HealthCheck<TFacts, FirebirdHealthContext, FirebirdHealthEvaluation>
    where TFacts : notnull;
