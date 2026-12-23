using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;

namespace DataStudio.Sqlite.Services.Health;

/// <summary>
/// The SQLite module's half of the health sweep: its checks, one statement runner a sweep over the guarded connection (D52), and what SQLite's result codes
/// mean to a check. A SQLite database has no statements of its own to show and no session to read.
/// </summary>
internal sealed class SqliteHealthEngine : IHealthEngine
{
    private readonly IHealthSettings settings;
    private readonly TimeProvider timeProvider;
    private readonly Func<string, string>? libraryVersion;

    /// <summary>The engine of the module's checks.</summary>
    public SqliteHealthEngine(SqliteHealthRegistry registry, IHealthSettings settings, TimeProvider? timeProvider = null)
        : this(registry, settings, timeProvider, null)
    {
    }

    /// <summary>The engine with what the library says its version is, for a test of the checks that depend on it.</summary>
    internal SqliteHealthEngine(SqliteHealthRegistry registry, IHealthSettings settings, TimeProvider? timeProvider, Func<string, string>? libraryVersion)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(settings);
        Registry = registry;
        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.libraryVersion = libraryVersion;
    }

    /// <inheritdoc />
    public HealthRegistry Registry { get; }

    /// <inheritdoc />
    public string SweeperLogCategory => "DataStudio.Sqlite.Services.Health.HealthSweeper";

    /// <inheritdoc />
    public IHealthEngineSweep BeginSweep(HealthEngineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Sweep(this, request);
    }

    /// <summary>What an exception of SQLite, or of a runner's budget, means to a check; <see langword="null" /> for any other.</summary>
    /// <remarks>SQLite's own words are never shown: they can name a path or a table no gate has been read to mask (<see cref="Sources.SqliteHostFailure" />).</remarks>
    /// <param name="exception">What was thrown.</param>
    internal static (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is StudioSourceTimeoutException)
        {
            return (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                "The check's read ran out of its timeout; it is tried again at the next interval.", null, null,
                UnavailableReason: HealthUnavailableReason.TimedOut));
        }

        if (exception is SqliteException sqlite)
        {
            string code = SqliteResultCodes.Name(sqlite.SqliteErrorCode, sqlite.SqliteExtendedErrorCode);

            if (sqlite.SqliteErrorCode is SqliteResultCodes.Busy or SqliteResultCodes.Locked)
            {
                return (HealthCheckOutcome.Unavailable, new HealthCheckProblem(
                    "The database was locked by a writer (" + code + "); it is tried again at the next interval.", null, null,
                    UnavailableReason: HealthUnavailableReason.TimedOut));
            }

            return (HealthCheckOutcome.Failed, new HealthCheckProblem(
                "SQLite refused the check's read (" + code + ").", null, null));
        }

        return null;
    }

    private sealed class Sweep : IHealthEngineSweep
    {
        private readonly SqliteHealthEngine engine;
        private readonly HealthEngineRequest request;
        private readonly SqliteStatementRunner runner;

        public Sweep(SqliteHealthEngine engine, HealthEngineRequest request)
        {
            this.engine = engine;
            this.request = request;
            runner = new SqliteStatementRunner(request.StatementTimeout, engine.timeProvider);
        }

        public HealthCheckContextBase CreateContext() =>
            new SqliteHealthContext(
                request.Source, engine.settings, request.StudioRuntime, request.Services, request.Now, request.Memo, runner, request.SweepToken)
            {
                LibraryVersionAs = engine.libraryVersion,
            };

        public HealthEvaluationBase CreateEvaluation(HealthGate gate, HealthHistoryView history) =>
            new SqliteHealthEvaluation(request.Now, request.StudioRuntime, history);

        public (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception, bool budgetExpired) =>
            SqliteHealthEngine.Classify(exception);

        public bool IsConnectionFailure(Exception exception) =>
            exception is SqliteException { SqliteErrorCode: SqliteResultCodes.CantOpen or SqliteResultCodes.NotADatabase };

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
