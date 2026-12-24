using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Health;

/// <summary>
/// The Firebird module's half of the health sweep: its checks, the reader each one reads through (D58), and what Firebird's error codes mean to a check. A
/// database has no statement of another program to show here, so a sweep holds no connection of its own: each read ends with itself.
/// </summary>
internal sealed class FirebirdHealthEngine : IHealthEngine
{
    private readonly IHealthSettings settings;
    private readonly FirebirdReader reader;
    private readonly IFirebirdActivitySnapshots snapshots;

    /// <summary>The engine of the module's checks.</summary>
    public FirebirdHealthEngine(FirebirdHealthRegistry registry, IHealthSettings settings, FirebirdReader reader, IFirebirdActivitySnapshots snapshots)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(snapshots);

        Registry = registry;
        this.settings = settings;
        this.reader = reader;
        this.snapshots = snapshots;
    }

    /// <inheritdoc />
    public HealthRegistry Registry { get; }

    /// <inheritdoc />
    public string SweeperLogCategory => "DataStudio.Firebird.Services.Health.HealthSweeper";

    /// <inheritdoc />
    public IHealthEngineSweep BeginSweep(HealthEngineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Sweep(this, request);
    }

    /// <summary>What an exception of Firebird, or of the reader, means to a check; <see langword="null" /> for any other.</summary>
    /// <remarks>Firebird's own words are never shown: they can name a path or an object no gate has been read to mask (<see cref="StudioHostFailure" />).</remarks>
    /// <param name="exception">What was thrown.</param>
    internal static (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            StudioSourceTimeoutException => (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                "The check's read ran out of its timeout; it is tried again at the next interval.", null, null,
                UnavailableReason: HealthUnavailableReason.TimedOut)),

            // The reader's own words: an application's trigger that cannot run in a read-only transaction, which only the host can change.
            FirebirdTriggerBlockedException blocked => (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                blocked.Message, null, null, UnavailableReason: HealthUnavailableReason.HostChoice)),

            FbException { ErrorCode: FirebirdReader.NoPermission } refused => (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                FirebirdWords.HealthNoPrivilege, refused.SQLSTATE, null, UnavailableReason: HealthUnavailableReason.HostChoice)),

            // The reader's own words again: a database that does not open, a read the server stopped.
            FirebirdModuleException own => (HealthCheckOutcome.Failed, new HealthCheckProblem(own.Message, null, null)),

            // A server that cannot be reached has refused nothing.
            FbException firebird when FirebirdEngine.IsUnreachable(firebird.ErrorCode) => (HealthCheckOutcome.Failed, new HealthCheckProblem(
                FirebirdEngine.UnreachableWords(firebird.ErrorCode), firebird.SQLSTATE, null)),

            FbException firebird => (HealthCheckOutcome.Failed, new HealthCheckProblem(
                "Firebird refused the check's read (SQLSTATE " + (firebird.SQLSTATE ?? "unknown") + ").", firebird.SQLSTATE, null)),

            _ => null,
        };
    }

    private sealed class Sweep : IHealthEngineSweep
    {
        private readonly FirebirdHealthEngine engine;
        private readonly HealthEngineRequest request;

        public Sweep(FirebirdHealthEngine engine, HealthEngineRequest request)
        {
            this.engine = engine;
            this.request = request;
        }

        public HealthCheckContextBase CreateContext() =>
            new FirebirdHealthContext(
                request.Source, engine.settings, request.StudioRuntime, request.Services, request.Now, request.Memo,
                engine.reader, engine.snapshots, request.SweepToken);

        // Since when the database has been as it is (FirebirdHealthWatch), where a check read the monitoring tables: nothing is read for this alone.
        public HealthPreHistory SampleBeforeHistory(Func<HealthHistoryView> previous) =>
            request.Memo.TryGetCompleted<FirebirdActivitySnapshot>(FirebirdHealthContext.ActivityKey, out FirebirdActivitySnapshot? snapshot)
                ? new HealthPreHistory(FirebirdHealthWatch.Sample(snapshot, previous(), request.Now), null)
                : HealthPreHistory.None;

        public HealthEvaluationBase CreateEvaluation(HealthGate gate, HealthHistoryView history) =>
            new FirebirdHealthEvaluation(request.Now, request.StudioRuntime, history);

        public (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception, bool budgetExpired) =>
            FirebirdHealthEngine.Classify(exception);

        public bool IsConnectionFailure(Exception exception) =>
            exception is FirebirdOpenException || (exception is FbException firebird && FirebirdEngine.IsUnreachable(firebird.ErrorCode));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
