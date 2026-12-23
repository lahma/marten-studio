using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Npgsql;

namespace DataStudio.Postgres.Services.Health;

/// <summary>
/// What a check's gatherer is handed: the database being swept, the studio's settings, and the only way
/// to query it.
/// </summary>
/// <remarks>
/// <para>
/// <b>About the database, never about a visitor.</b> A sweep's result is shared by every circuit that
/// watches the database (D10), so nothing here knows who is looking: <see cref="HealthCheckContextBase.Services" /> is a scope the
/// sweep created for itself from the root container, not a circuit's, and the scope is resolved for the
/// database as a whole (<c>TenantId = null</c>). Who is shown what is decided afterwards, per visitor
/// (<see cref="HealthGate" />). A gatherer that asked for <c>StudioAuthorization</c> or the circuit's state
/// would be answering one visitor's question into everybody's cache.
/// </para>
/// <para>
/// <b>What the source is, through seams.</b> <see cref="HealthCheckContextBase.Source" /> is the resolved source and <see cref="HealthCheckContextBase.Target" /> its
/// database; what only a studio knows - its tables (<see cref="IHealthTableSource" />), its lock labels
/// (<see cref="ISessionLockLabeler" />), its daemon's facts (<see cref="IHorizonContributor" />) - a gatherer asks
/// <see cref="HealthCheckContextBase.Services" /> for. A studio adds its own reading of the context as C# extension members over this type
/// (the Marten module's <c>Store</c>, <c>StoreOptions</c>, <c>Database</c>, <c>Runtime</c>), and a check of that studio's
/// own assembly is only ever handed that studio's sources.
/// </para>
/// <para>
/// <b>SQL only through <see cref="Sql" />.</b> Its statements come from the builders under
/// <c>Internal/Sql/</c>, and it runs each in a read-only transaction under the studio's
/// <c>statement_timeout</c> and <c>lock_timeout</c>, as <c>SqlConsoleRole</c> when one is set - the role the
/// catalog reads use. The one exception is the statement checks' read of <c>pg_stat_statements</c>, which is the
/// store's own role's by design (<see cref="HealthSqlRunner.QueryAsApplicationRoleAsync{T}" /> says why); and one
/// statement runs outside a transaction, the second try at taking T02's plan back
/// (<see cref="HealthSqlRunner.ExecuteOutsideTransactionAsync" />), which reads nothing. Opening a
/// connection, a Marten session or a Weasel migration of any kind is not
/// something a gatherer does; nor is anything hard rule 14 names.
/// </para>
/// <para>
/// <b>A read several checks need is read once per sweep</b>, through <see cref="HealthCheckContextBase.Shared{T}" />.
/// </para>
/// </remarks>
internal sealed class HealthCheckContext : HealthCheckContextBase
{
    internal HealthCheckContext(
        ResolvedSource source,
        IDiagnosticsSettings settings,
        IStudioRuntime studioRuntime,
        IServiceProvider services,
        HealthSqlRunner sql,
        DateTimeOffset now,
        HealthSweepMemo memo,
        CancellationToken sweepToken)
        : base(source, settings, studioRuntime, services, sql, now, memo, sweepToken)
    {
        Settings = settings;
        Sql = sql;
    }

    /// <summary>The studio's settings.</summary>
    public new IDiagnosticsSettings Settings { get; }

    /// <summary>The only way to query the database.</summary>
    public HealthSqlRunner Sql { get; }
}

/// <summary>What a check's evaluator is handed besides its facts: everything it may use, as data.</summary>
/// <param name="Now">When the facts were read. An evaluator never asks the clock.</param>
/// <param name="StudioRuntime">The libraries the studio's sources run on, for a judgement or a remedy that needs a newer one.</param>
/// <param name="History">
/// The database's samples from regular sweeps, oldest first, this sweep's included when it is a regular one.
/// </param>
internal sealed record HealthEvaluation(DateTimeOffset Now, IStudioRuntime StudioRuntime, HealthHistoryView History)
    : HealthEvaluationBase(Now, StudioRuntime, History)
{
    /// <summary>
    /// How the studio words a table remedy, or <see langword="null" /> for a studio that offers none - pure text, read by
    /// the sweep from its own scope.
    /// </summary>
    public IHealthTableRemedies? TableRemedies { get; init; }

    /// <summary>What the studio can say about a sequential scan of one of its tables (T02), or <see langword="null" />.</summary>
    public IHealthPlanAdvisor? PlanAdvisor { get; init; }

    /// <summary>
    /// The database's statistics window (W5-CAP): since when its counters have counted, and whether they look reset. The sweep
    /// computes it once, after its gatherers, whenever one of them read its signals (<see cref="StatisticsWindow.ReadingAsync" />),
    /// and hands it only to an evaluator at or above <see cref="HealthGate.Database" />, the gate its series are written at.
    /// <see langword="null" /> when no gatherer read it, and in a unit test that does not set it - an evaluator then computes it
    /// from its own facts and <see cref="HealthEvaluationBase.History" /> (<see cref="StatisticsWindow.Compute(StatisticsReading, HealthHistoryView)" />).
    /// </summary>
    public StatisticsWindow? Statistics { get; init; }

    /// <summary>
    /// The studio's own words for a finding (<see cref="IDiagnosticsSettings.Text" />) - an option it names, a remedy that is
    /// code, the tables it judges. The sweep sets it from its settings; there is no default to forget.
    /// </summary>
    public required StudioText Text { get; init; }
}

/// <summary>
/// A test seam, and only that: told about every health statement while its transaction is still open.
/// </summary>
/// <remarks>
/// The live no-lock helper registers one to look at <c>pg_locks</c> from a second connection while the
/// sweep's session still holds whatever it took. Nothing in the studio registers one, so in a host it is
/// absent and costs a null check per statement.
/// </remarks>
internal interface IHealthStatementObserver
{
    /// <summary>Called after a statement has been read to the end, before its transaction rolls back.</summary>
    /// <param name="backendProcessId">The Postgres backend the statement ran on.</param>
    /// <param name="statement">What ran.</param>
    /// <param name="cancellationToken">The check's budget.</param>
    Task ObserveAsync(int backendProcessId, HealthStatement statement, CancellationToken cancellationToken);
}

/// <summary>
/// Runs a check's statements: one read-only transaction each, on the sweep's one connection.
/// </summary>
/// <remarks>
/// <para>
/// <b>One connection per sweep, opened only if a check needs it.</b> A sweep of configuration checks opens
/// none. The connection is the sweep's, not the check's, so ten catalog checks cost one connection and not
/// ten; and each statement is its own transaction, so one that fails - a timeout, a privilege - rolls back
/// alone and the next check runs on a clean session.
/// </para>
/// <para>
/// <b>Recorded.</b> Every statement is kept, text and parameter names, for the finding's "Show SQL" - and is
/// kept even when it fails, which is when somebody most wants to see it.
/// </para>
/// <para>
/// <b>Parameters are cloned.</b> An <see cref="NpgsqlParameter" /> belongs to one command's collection, so a
/// builder that hands out the same <see cref="HealthQuery" /> twice - a cached one, a static one - would
/// otherwise fail on its second use with "already contained by another collection". Each command gets
/// copies, and the query's own parameters are never attached to anything.
/// </para>
/// </remarks>
internal sealed class HealthSqlRunner : IHealthStatementLog
{
    /// <summary>The most rows one statement may return before the check fails, rather than the page.</summary>
    public const int MaxRows = 10_000;

    /// <summary>What a check that read more than <see cref="MaxRows" /> rows fails with.</summary>
    public static readonly string TooManyRows = string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"A health statement returned more than {MaxRows:N0} rows; a check reads a bounded answer.");

    private readonly HealthConnection connection;
    private readonly ReadOnlySqlSession session;
    private readonly ReadOnlySqlSession applicationRoleSession;
    private readonly int commandTimeoutSeconds;
    private readonly IHealthStatementObserver? observer;
    private readonly List<HealthStatement> statements = [];

    internal HealthSqlRunner(
        HealthConnection connection,
        ReadOnlySqlOptions sessionOptions,
        IHealthStatementObserver? observer)
    {
        this.connection = connection;
        session = new ReadOnlySqlSession(sessionOptions);
        applicationRoleSession = new ReadOnlySqlSession(sessionOptions with { Role = null });
        this.observer = observer;

        // A little past the server-side statement_timeout, which is what should fire: it produces 57014 with
        // a message, where a client-side timeout only breaks the connection.
        commandTimeoutSeconds = (int) Math.Ceiling(sessionOptions.StatementTimeout.TotalSeconds) + 5;
    }

    /// <summary>Every statement this check has run, or shares through a memo, in order.</summary>
    public IReadOnlyList<HealthStatement> Statements => statements;

    /// <summary>Runs <paramref name="query" /> and maps every row.</summary>
    /// <exception cref="HealthSweepRuleException">It returned more than <see cref="MaxRows" /> rows.</exception>
    public Task<IReadOnlyList<T>> QueryAsync<T>(
        HealthQuery query,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken) =>
        QueryAsync(session, asApplicationRole: false, query, map, cancellationToken);

    /// <summary>
    /// Runs <paramref name="query" /> as the store's own Postgres role - the role its data source connects as -
    /// rather than as <c>SqlConsoleRole</c>, in the same read-only transaction under the same timeouts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>For <c>pg_stat_statements</c>, and nothing else</b> (the statement checks, T02, T22 and T23; R1 decision 3).
    /// Every other health read takes <c>SqlConsoleRole</c>, which is how a host narrows what the studio can see. This
    /// one departs from that on purpose: the statements the advisor is about are Marten's, which run as the store's
    /// own role, and <c>pg_stat_statements</c> shows a role that is neither a superuser, a member of
    /// <c>pg_read_all_stats</c> nor the statement's own user only <c>&lt;insufficient privilege&gt;</c> and a null
    /// <c>queryid</c> for them. A narrowed console role - the very configuration a careful host has - would make the
    /// checks see nothing of the store at all.
    /// </para>
    /// <para>
    /// <b>What keeps it narrow.</b> Only <c>StatementReads</c> calls this, and only with <c>HealthStatementQueries</c>'
    /// <c>Counters</c> and <c>Texts</c> (<c>StatementChecksFenceTests</c> holds both, in source and in IL), which read
    /// <c>pg_stat_statements</c> and its info view, and only the rows whose <c>userid</c> is this same role and whose
    /// <c>dbid</c> is this database - the statements this role ran here, which it could read anyway. So reading as it
    /// shows no other role's statements; an application that connects as the same role is the same role to Postgres,
    /// and its statements are among them. Everything else the checks do stays under <c>SqlConsoleRole</c>: the catalog
    /// reads, and the plan of a statement, which is planned with the console role's privileges exactly as the Query
    /// page's is. A text that still carries a string or dollar-quoted constant as written, or is not a plain query or
    /// write, is withheld outright (<c>StatementReads.Withheld</c>; a numeric constant in a text Postgres kept
    /// un-normalised is the residual it does not catch); every other text is shown with its comments masked, only behind
    /// <c>ViewDatabaseActivity</c>, and through each visitor's own mask (<c>StatementScreen</c>).
    /// </para>
    /// </remarks>
    /// <exception cref="HealthSweepRuleException">It returned more than <see cref="MaxRows" /> rows.</exception>
    public Task<IReadOnlyList<T>> QueryAsApplicationRoleAsync<T>(
        HealthQuery query,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken) =>
        QueryAsync(applicationRoleSession, asApplicationRole: true, query, map, cancellationToken);

    private async Task<IReadOnlyList<T>> QueryAsync<T>(
        ReadOnlySqlSession readOnly,
        bool asApplicationRole,
        HealthQuery query,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(map);

        HealthStatement statement = new(query.Shown ?? query.Sql, query.ParameterNames);
        statements.Add(statement);

        NpgsqlConnection open = await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await readOnly.InTransactionAsync(
                    open,
                    async (transaction, token) =>
                    {
                        // search_path to pg_catalog and DateStyle to ISO, in one statement (HealthSessionQueries).
                        await HealthSessionQueries.PinSessionAsync(open, transaction, commandTimeoutSeconds, token)
                            .ConfigureAwait(false);

                        List<T> rows = [];

                        await using (NpgsqlCommand command = new(query.Sql, open, transaction) { CommandTimeout = commandTimeoutSeconds })
                        {
                            foreach (NpgsqlParameter parameter in query.Parameters)
                            {
                                command.Parameters.Add(parameter.Clone());
                            }

                            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);

                            while (await reader.ReadAsync(token).ConfigureAwait(false))
                            {
                                if (rows.Count == MaxRows)
                                {
                                    throw new HealthSweepRuleException(TooManyRows, TooManyRows);
                                }

                                rows.Add(map(reader));
                            }
                        }

                        if (observer is not null)
                        {
                            await observer.ObserveAsync(open.ProcessID, statement, token).ConfigureAwait(false);
                        }

                        return (IReadOnlyList<T>) rows;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // What Postgres refused a statement read as the application's role is that role's to be granted, not
            // SqlConsoleRole's: said on the exception, which a shared read hands every check that asked for it.
            // The flag rather than the session: only QueryAsApplicationRoleAsync touches that session (StatementChecksFenceTests).
            if (exception is PostgresException && asApplicationRole)
            {
                exception.Data[ApplicationRoleKey] = true;
            }

            if (open.State is not System.Data.ConnectionState.Open)
            {
                // The connection broke under the statement. The next check gets a fresh one.
                await connection.ResetAsync().ConfigureAwait(false);
            }

            throw;
        }
    }

    /// <summary>The <see cref="Exception.Data" /> key that marks a failure of a statement read as the application's role.</summary>
    internal const string ApplicationRoleKey = "DataStudio.Health.ReadAsApplicationRole";

    /// <summary>
    /// Whether <paramref name="exception" /> (or the exception it wraps) is Postgres refusing a statement this runner read as
    /// the application's role (<see cref="QueryAsApplicationRoleAsync{T}" />) rather than as <c>SqlConsoleRole</c>.
    /// </summary>
    internal static bool WasReadAsApplicationRole(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.Data.Contains(ApplicationRoleKey)
            || (exception.InnerException is { } inner && inner.Data.Contains(ApplicationRoleKey));
    }

    /// <summary>
    /// The parameters the server reported at start-up (<c>NpgsqlConnection.PostgresParameters</c>: <c>server_version</c>,
    /// <c>is_superuser</c>, <c>client_encoding</c> and the like), as a <b>copy</b> taken while the sweep's connection is open
    /// (the Connection page's NP-DESIGN §4). It sends nothing, and the connection is opened (once per sweep) if no statement
    /// has yet.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Fenced: only <c>ConnectionFacts</c> calls it. It is not a statement, so it is not recorded in "Show SQL"; a caller that
    /// ran a statement first has the connection already. The read-only session no longer hands out the
    /// <see cref="NpgsqlConnection" /> itself.
    /// </para>
    /// <para>
    /// <b>A copy, never Npgsql's dictionary.</b> <c>PostgresParameters</c> is the connector's own table: Npgsql empties it in
    /// <c>NpgsqlConnector.Cleanup()</c> when the physical connection is closed or broken (not when it returns to the pool, where the
    /// table stays), and the connector's next session rewrites it, so keeping the reference could show another session's values,
    /// or none, once the connection is gone (<see cref="CopyReported" />).
    /// </para>
    /// </remarks>
    internal async Task<IReadOnlyDictionary<string, string>> ReportedParametersAsync(CancellationToken cancellationToken)
    {
        NpgsqlConnection open = await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return CopyReported(open.PostgresParameters);
    }

    /// <summary>A snapshot of the parameters the server reported, independent of the connection they were read from.</summary>
    /// <param name="reported">Npgsql's live table (<c>NpgsqlConnection.PostgresParameters</c>).</param>
    internal static IReadOnlyDictionary<string, string> CopyReported(IReadOnlyDictionary<string, string> reported)
    {
        ArgumentNullException.ThrowIfNull(reported);

        return new Dictionary<string, string>(reported, StringComparer.Ordinal);
    }

    /// <summary>Runs <paramref name="query" /> and reads the first column of its first row.</summary>
    public async Task<T?> ScalarAsync<T>(HealthQuery query, CancellationToken cancellationToken)
    {
        IReadOnlyList<T?> rows = await QueryAsync(
                query,
                static reader => reader.IsDBNull(0) ? default : reader.GetFieldValue<T>(0),
                cancellationToken)
            .ConfigureAwait(false);

        return rows.Count == 0 ? default : rows[0];
    }

    /// <summary>
    /// Runs <paramref name="query" /> on the sweep's connection outside any transaction - for the one statement that
    /// must still work when a transaction did not: the <c>deallocate</c> of T02's plan, after the one in a read-only
    /// transaction failed (<c>ExpensiveStatementsCheck.ForgetAsync</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Fenced, like <see cref="QueryAsApplicationRoleAsync{T}" />.</b> Only <c>ExpensiveStatementsCheck</c> calls this,
    /// and only with <c>HealthStatementQueries.Deallocate()</c> (<c>StatementChecksFenceTests</c>, in source and in IL). A
    /// <c>deallocate</c> is session-level: it reads and writes no relation, takes no lock and needs no role, so it is the
    /// one health statement that runs without <c>SET TRANSACTION READ ONLY</c>, <c>SET LOCAL ROLE</c> or a pinned
    /// <c>search_path</c>. The command timeout and the caller's own bound still apply, and "Show SQL" records it.
    /// </para>
    /// <para>
    /// A connection that broke under it is dropped, as <see cref="QueryAsync{T}(HealthQuery, Func{NpgsqlDataReader, T}, CancellationToken)" />
    /// drops one; a broken connection is never returned to the pool, and its session's prepared statements end with it.
    /// </para>
    /// </remarks>
    internal async Task ExecuteOutsideTransactionAsync(HealthQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        statements.Add(new HealthStatement(query.Shown ?? query.Sql, query.ParameterNames));

        NpgsqlConnection open = await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await using NpgsqlCommand command = new(query.Sql, open) { CommandTimeout = commandTimeoutSeconds };

            foreach (NpgsqlParameter parameter in query.Parameters)
            {
                command.Parameters.Add(parameter.Clone());
            }

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (open.State is not System.Data.ConnectionState.Open)
        {
            await connection.ResetAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Adds statements a shared read ran for somebody else to this check's "Show SQL".</summary>
    public void Attribute(IEnumerable<HealthStatement> shared)
    {
        foreach (HealthStatement statement in shared)
        {
            if (!statements.Contains(statement))
            {
                statements.Add(statement);
            }
        }
    }
}

/// <summary>The sweep's one connection, opened on first use and disposed with the sweep.</summary>
/// <remarks>
/// <para>
/// <b>The primary.</b> It is opened for <see cref="StudioConnectionUsage.ReadWrite" />, which on a multi-host data
/// source targets the host the application writes to, even though every read on it runs inside a read-only transaction.
/// A health read describes the database the application writes to - its sessions, its locks, its counters -
/// and a standby's would be a different database's numbers under this one's name.
/// </para>
/// <para>
/// A database that refused the connection once is not asked again within the same sweep: every later check
/// gets the same failure straight away, rather than each waiting out its own connect timeout against a
/// server that is down.
/// </para>
/// </remarks>
internal sealed class HealthConnection : IAsyncDisposable
{
    private readonly IStudioDatabase database;
    private NpgsqlConnection? connection;
    private System.Runtime.ExceptionServices.ExceptionDispatchInfo? openFailure;

    public HealthConnection(IStudioDatabase database) => this.database = database;

    /// <summary>Whether a check has needed it yet, for a test and for nothing else.</summary>
    internal bool WasOpened { get; private set; }

    /// <summary>The open connection, opening it if this is the first statement of the sweep.</summary>
    public async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (connection is { State: System.Data.ConnectionState.Open } open)
        {
            return open;
        }

        openFailure?.Throw();

        await ResetAsync().ConfigureAwait(false);

        NpgsqlConnection fresh = database.CreateNpgsqlConnection(StudioConnectionUsage.ReadWrite);

        try
        {
            await PostgresFailure.OpenAsync(fresh, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await fresh.DisposeAsync().ConfigureAwait(false);

            if (PostgresFailure.IsConnectionFailure(exception))
            {
                openFailure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
            }

            throw;
        }

        connection = fresh;
        WasOpened = true;
        return fresh;
    }

    /// <summary>Drops the connection, so the next statement opens another.</summary>
    public async Task ResetAsync()
    {
        NpgsqlConnection? old = connection;
        connection = null;

        if (old is not null)
        {
            await old.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await ResetAsync().ConfigureAwait(false);
}
