using DataStudio.Database.Services.Health;
using DataStudio.Database.Services;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Server;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace DataStudio.Postgres.Services.Health;

/// <summary>
/// What the health sweep asks of Postgres (<see cref="IHealthEngine" />): a sweep's one connection and its read-only session, each
/// check's context, the Aurora and statistics-window samples, what a <see cref="PostgresException" /> means and who grants what was refused.
/// </summary>
/// <remarks>
/// <b>What the studio says, it says through the sweep's own scope.</b> How it words a table remedy
/// (<see cref="IHealthTableRemedies" />) and what it can say of a plan (<see cref="IHealthPlanAdvisor" />) are read from
/// the scope the sweep creates and handed to every evaluator in <see cref="HealthEvaluation" />, with the studio's runtime.
/// </remarks>
internal sealed class PostgresHealthEngine : IHealthEngine
{
    private readonly HealthCheckRegistry registry;
    private readonly IDiagnosticsSettings settings;
    private readonly StudioLogThrottle throttle;
    private readonly IHealthStatementObserver? observer;

    public PostgresHealthEngine(
        HealthCheckRegistry registry,
        IDiagnosticsSettings settings,
        StudioLogThrottle throttle,
        IHealthStatementObserver? observer = null)
    {
        this.registry = registry;
        this.settings = settings;
        this.throttle = throttle;
        this.observer = observer;
    }

    /// <inheritdoc />
    public HealthRegistry Registry => registry;

    /// <inheritdoc />
    /// <remarks>The sweeper's name when it was this assembly's, which a host's log filters may name.</remarks>
    public string SweeperLogCategory => "DataStudio.Postgres.Services.Health.HealthSweeper";

    /// <inheritdoc />
    public IHealthEngineSweep BeginSweep(HealthEngineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Sweep(this, request);
    }

    /// <summary>What an exception of Npgsql or of Postgres means to a check, or <see langword="null" /> for any other.</summary>
    /// <param name="exception">What was thrown.</param>
    /// <param name="budgetExpired">Whether the check's budget had run out, which is then the sweeper's sentence.</param>
    internal static (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception, bool budgetExpired)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (PostgresFailure.IsStudioBusy(exception))
        {
            // Issue #44: the studio's own visitors held its share of the pool; the database answered nobody nothing.
            return (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                PostgresFailure.CouldNotConnect(exception) + " The check is tried again at the next interval.", null, null,
                UnavailableReason: HealthUnavailableReason.StudioBusy));
        }

        if (exception is OperationCanceledException && budgetExpired)
        {
            return null;
        }

        PostgresException? postgres = exception as PostgresException ?? exception.InnerException as PostgresException;

        if (postgres is not null)
        {
            string? expected = postgres.SqlState switch
            {
                PostgresErrorCodes.InsufficientPrivilege =>
                    "The role the studio reads as may not read what this check needs, so it was not checked.",
                PostgresErrorCodes.QueryCanceled =>
                    "The check's statement ran out of its statement_timeout; it is tried again at the next interval.",
                PostgresErrorCodes.LockNotAvailable =>
                    "The check's statement waited too long for a lock somebody else holds; it is tried again at the next interval.",
                _ => null,
            };

            return expected is not null
                ? (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                    expected,
                    postgres.SqlState,
                    postgres.MessageText,
                    UnavailableReason: postgres.SqlState == PostgresErrorCodes.InsufficientPrivilege
                        ? HealthUnavailableReason.HostChoice
                        : HealthUnavailableReason.TimedOut))
                : (HealthCheckOutcome.Failed, new HealthCheckProblem(
                    "Postgres refused the check's statement (SQLSTATE " + postgres.SqlState + ").", postgres.SqlState, postgres.MessageText));
        }

        if (PostgresFailure.IsTimeout(exception))
        {
            return (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                "The check's statement timed out; it is tried again at the next interval.", null, null,
                UnavailableReason: HealthUnavailableReason.TimedOut));
        }

        if (PostgresFailure.IsConnectionFailure(exception))
        {
            // Npgsql's or the socket's words, not Postgres', or the type of what the host's own connection code threw: carried apart, and shown at the database-wide gate.
            return (HealthCheckOutcome.Failed, new HealthCheckProblem(
                PostgresFailure.CouldNotConnect(exception), null, null, PostgresFailure.Words(exception, PostgresText.DiagnosticsInstance, DatabaseLog.HealthCheckFailedEvent)));
        }

        return null;
    }

    /// <summary>One sweep's connection, session options and seams.</summary>
    private sealed class Sweep : IHealthEngineSweep
    {
        private readonly PostgresHealthEngine engine;
        private readonly HealthEngineRequest request;
        private readonly ReadOnlySqlOptions sessionOptions;
        private readonly HealthConnection connection;
        private readonly IHealthTableRemedies? tableRemedies;
        private readonly IHealthPlanAdvisor? planAdvisor;
        private StatisticsWindow? statistics;

        public Sweep(PostgresHealthEngine engine, HealthEngineRequest request)
        {
            this.engine = engine;
            this.request = request;

            sessionOptions = new ReadOnlySqlOptions
            {
                StatementTimeout = request.StatementTimeout,
                Role = engine.settings.SqlConsoleRole,
            };

            if (request.LockTimeout is { } lockTimeout)
            {
                sessionOptions = sessionOptions with { LockTimeout = lockTimeout };
            }

            connection = new HealthConnection(request.Source.Target);

            // How the studio words what its evaluators conclude: read once for the sweep, from its own scope.
            tableRemedies = request.Services.GetService<IHealthTableRemedies>();
            planAdvisor = request.Services.GetService<IHealthPlanAdvisor>();
        }

        public HealthCheckContextBase CreateContext() => Context();

        /// <summary>
        /// Aurora's wait profile and this database's commit latency (issue #8 A4, W5-AUR): no check judges them, so a regular sweep
        /// of an Aurora database reads them itself, once its gatherers have run - through this sweep's memo, so the platform read
        /// the checks made is not repeated - and samples them at the database-wide gate for the page's window deltas. The Server
        /// page reads its own facts (AuroraFactsCache, one read per HealthInterval) and takes only these samples from the sweep.
        /// </summary>
        public async Task<IReadOnlyList<HealthSamplePart>> SampleAfterGatherAsync(CancellationToken cancellationToken)
        {
            if (!request.Memo.TryGetCompleted<PostgresServerFacts>(HealthServerQueries.PlatformKey, out PostgresServerFacts? server)
                || server.Platform.Kind != PostgresPlatformKind.AmazonAurora)
            {
                return [];
            }

            return await AuroraSamplesAsync(Context(), server, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// The statistics window (W5-CAP), when a gatherer read its signals: computed once, against the history before this
        /// sweep's sample, and written into that sample - at the database-wide gate, the window's own - for the next sweep to
        /// compare with. No check writes a stats. series, so these never meet a check's.
        /// </summary>
        public HealthPreHistory SampleBeforeHistory(Func<HealthHistoryView> previous)
        {
            if (!request.Memo.TryGetCompleted<StatisticsReading>(StatisticsWindow.ReadingKey, out StatisticsReading? reading))
            {
                return HealthPreHistory.None;
            }

            statistics = StatisticsWindow.Compute(reading, previous());
            return new HealthPreHistory([.. statistics.Sample(reading)], statistics);
        }

        public HealthEvaluationBase CreateEvaluation(HealthGate gate, HealthHistoryView history) =>
            new HealthEvaluation(request.Now, request.StudioRuntime, history)
            {
                TableRemedies = tableRemedies,
                PlanAdvisor = planAdvisor,
                Text = engine.settings.Text,

                // Database-wide numbers, so only for an evaluator at or above that gate - as its series are.
                Statistics = gate >= HealthGate.Database ? statistics : null,
            };

        public HealthCoverage? Coverage() =>
            request.Memo.TryGetCompleted<IStudioTableSet>(HealthTables.SetKey, out IStudioTableSet? judged)
                ? new HealthCoverage(PostgresHealthAreas.Of(HealthArea.Tables), judged.Coverage, judged.OwnSchemasCoverage)
                : null;

        public (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception, bool budgetExpired) =>
            PostgresHealthEngine.Classify(exception, budgetExpired);

        public async Task<HealthCheckProblem> CompleteProblemAsync(
            HealthCheckContextBase context,
            HealthCheckInfo info,
            Exception exception,
            HealthCheckProblem problem) =>
            problem.SqlState == PostgresErrorCodes.InsufficientPrivilege
                ? await NamingTheGrantAsync((HealthCheckContext) context, info, HealthSqlRunner.WasReadAsApplicationRole(exception), problem).ConfigureAwait(false)
                : problem;

        public bool IsConnectionFailure(Exception exception) => PostgresFailure.IsConnectionFailure(exception);

        public ValueTask DisposeAsync() => connection.DisposeAsync();

        /// <summary>A check's context, with a runner of its own over the sweep's connection.</summary>
        private HealthCheckContext Context() => new(
            request.Source,
            engine.settings,
            request.StudioRuntime,
            request.Services,
            new HealthSqlRunner(connection, sessionOptions, engine.observer),
            request.Now,
            request.Memo,
            request.SweepToken);

        /// <summary>
        /// What an Aurora database adds to the sweep's sample (<see cref="Aurora.AuroraSamples" />): what of the waits and the
        /// commit latency could be read - asked only once a check has read the server facts and they say Aurora, so the sweep
        /// never reads anything on another platform. A failure is a value - fewer series this sweep - at Debug for a state the
        /// host chose and event 9501 at the throttle's level otherwise; nothing escapes but cancellation of the sweep itself.
        /// </summary>
        private async Task<IReadOnlyList<HealthSamplePart>> AuroraSamplesAsync(HealthCheckContext context, PostgresServerFacts server, CancellationToken cancellationToken)
        {
            Aurora.AuroraWaitProfile? waits = await AuroraReadAsync(context, "waits", Aurora.AuroraWaitProfile.SharedAsync, cancellationToken).ConfigureAwait(false);
            Aurora.AuroraDatabaseActivity? database = await AuroraReadAsync(context, "commit latency", Aurora.AuroraDatabaseActivity.SharedAsync, cancellationToken).ConfigureAwait(false);

            return [.. Aurora.AuroraSamples.Of(server, waits, database)];
        }

        private async Task<T?> AuroraReadAsync<T>(HealthCheckContext context, string section, Func<HealthCheckContext, Task<T>> read, CancellationToken cancellationToken)
            where T : class
        {
            ILogger logger = request.Logger;

            try
            {
                return await read(context).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                (HealthCheckOutcome outcome, HealthCheckProblem problem) = HealthSweeper.Classify(exception, false);

                if (outcome != HealthCheckOutcome.Failed)
                {
                    if (logger.IsEnabled(LogLevel.Debug))
                    {
                        logger.LogDebug(exception, "Data Studio did not sample Aurora's {Section} of {DatabaseId}", section, context.DatabaseId);
                    }
                }
                else
                {
                    LogLevel level = engine.throttle.WarningOrDebug("Aurora.Read", context.StoreKey, context.DatabaseId, StudioLogThrottle.KindOf(exception));

                    logger.AuroraReadFailed(level, exception, section, context.StoreKey, context.DatabaseId, problem.SqlState);
                }

                return null;
            }
        }

        /// <summary>
        /// A privilege Postgres refused (<c>42501</c>), worded as every "not checked" row is (W5 §2.6): the role the refused
        /// statement ran as, whose each kind of object is to grant, and who grants a monitoring role on this platform
        /// (<see cref="PostgresGrants.Refused" />), with what was refused left to Postgres' own words - from the sweep's one
        /// grant read and its one platform read. Should either read fail, the row keeps the sentence it had, which names
        /// neither, and the log says why at Debug.
        /// </summary>
        /// <param name="context">The refused check's context, whose runner the two shared reads go through.</param>
        /// <param name="info">The refused check.</param>
        /// <param name="asApplicationRole">
        /// Whether the refused statement was read as the application's role, which names the login (<see cref="PostgresGrants.LoginRole" />)
        /// rather than <c>SqlConsoleRole</c>.
        /// </param>
        /// <param name="problem">The row as <see cref="PostgresHealthEngine.Classify" /> worded it.</param>
        private async Task<HealthCheckProblem> NamingTheGrantAsync(
            HealthCheckContext context,
            HealthCheckInfo info,
            bool asApplicationRole,
            HealthCheckProblem problem)
        {
            ILogger logger = request.Logger;

            try
            {
                PostgresGrants grants = await PostgresGrants.SharedAsync(context).ConfigureAwait(false);
                PostgresServerFacts server = await PostgresServerFacts.SharedAsync(context).ConfigureAwait(false);

                return problem with { Reason = PostgresGrants.Refused(server.Platform, grants.RoleOf(asApplicationRole, engine.settings.SqlConsoleRole)) };
            }
            catch (Exception exception)
            {
                // Including a cancellation: this runs inside the check's own catch, and the sweep's loop is what rethrows
                // a cancellation of the whole sweep, at its next turn - nothing here may escape the sweep.
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug(exception, "Data Studio could not name the grant health check {Code} was refused on {DatabaseId}", info.Code, context.DatabaseId);
                }

                return problem;
            }
        }
    }
}

/// <summary>What the sweeper says of an exception when it is Postgres being swept, as a member of <see cref="HealthSweeper" />.</summary>
internal static class PostgresHealthSweeper
{
    extension(HealthSweeper)
    {
        /// <summary>Which outcome an exception is, and the problem a visitor is shown.</summary>
        /// <param name="exception">What was thrown.</param>
        /// <param name="budgetExpired">Whether the check's budget had run out.</param>
        public static (HealthCheckOutcome Outcome, HealthCheckProblem Problem) Classify(Exception exception, bool budgetExpired) =>
            HealthSweeper.ClassifyWith(PostgresHealthEngine.Classify, exception, budgetExpired);
    }
}
