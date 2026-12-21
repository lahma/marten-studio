using System.Net.Sockets;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Microsoft.Extensions.Logging;

using Npgsql;
using DataStudio.Services;

namespace DataStudio.Postgres.Services.Query;

/// <summary>
/// The Postgres module's SQL console service: the kit's console (<see cref="DatabaseConsoleService" />) - its gate, audit and log, written once
/// (D51) - and the two things only Postgres has on top of it: the Plan page's plans (<see cref="PlanAsync" />) and X2's what-if
/// (<see cref="WhatIfAsync(StudioScope, string, HypotheticalIndex, CancellationToken)" />, <see cref="PlanWhatIfAsync" />).
/// </summary>
/// <remarks>
/// <para>
/// <b>The gate is the kit's</b> (<see cref="DatabaseConsoleService.AdmitAsync" />): <see cref="StudioCapabilityGuard.Require" /> for
/// <see cref="StudioCapability.RunSql" />, then the scope with the capability named and no tenant (<see cref="SqlScope" />), then the engine's
/// guard (<see cref="ReadOnlySqlGuard" /> through <see cref="PostgresConsoleEngine" />), and only then the statement, inside
/// <see cref="ReadOnlySqlSession" />'s read-only transaction, which is what actually makes it safe (D13). Every outcome is audited, failures
/// included (hard rule 5), and logged as 9204 or 9205 with the whole statement.
/// </para>
/// <para>
/// <b>Shared by every studio on Postgres.</b> A studio's own screens that need a statement planned through the same gate - the Marten module's
/// Mode A <c>EXPLAIN</c> - go through <see cref="ExecuteAsync" /> with their own audit action and their own bound values.
/// </para>
/// </remarks>
internal sealed class SqlConsoleService : ISqlConsoleService
{
    /// <summary>What the audit ring calls a SQL console run.</summary>
    internal const string RunSqlAction = DatabaseConsoleService.RunSqlAction;

    /// <summary>How much of a statement goes into the audit ring's target column.</summary>
    internal const int AuditTargetLength = DatabaseConsoleService.AuditTargetLength;

    /// <summary>What a visitor the policies refuse the console is told - by a plan panel and by the console tab alike.</summary>
    internal const string SqlRefusedMessage = DatabaseConsoleService.SqlRefusedMessage;

    /// <summary>The reason an Explain button gives for a statement that is an <c>EXPLAIN</c> already.</summary>
    internal const string AlreadyExplainReason = DatabaseConsoleService.AlreadyExplainReason;

    /// <summary>What an Explain button says of a statement that is an <c>EXPLAIN</c> already: the Postgres module's words.</summary>
    internal static string AlreadyExplainMessage => PostgresText.Instance.ConsoleAlreadyExplain;

    private readonly DatabaseConsoleService console;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioActionLog audit;
    private readonly IStudioSettings settings;
    private readonly ILogger<SqlConsoleService> logger;
    private readonly HypotheticalIndexReader hypothetical;

    public SqlConsoleService(
        DatabaseConsoleService console,
        StudioCapabilityGuard capabilities,
        StudioActionLog audit,
        IStudioSettings settings,
        ILogger<SqlConsoleService> logger,
        HypotheticalIndexReader? hypothetical = null)
    {
        this.console = console;
        this.capabilities = capabilities;
        this.audit = audit;
        this.settings = settings;
        this.logger = logger;
        this.hypothetical = hypothetical ?? new HypotheticalIndexReader(settings, Microsoft.Extensions.Logging.Abstractions.NullLogger<HypotheticalIndexReader>.Instance);
    }

    /// <summary>What the audit ring calls a what-if from the console (X2): a <c>RunSql</c> run, recorded by capability and statement.</summary>
    internal const string WhatIfAction = "RunSql what-if";

    /// <inheritdoc />
    public Task<WhatIfResult> WhatIfAsync(StudioScope scope, string statement, HypotheticalIndex index, CancellationToken cancellationToken = default) =>
        WhatIfAsync(scope, statement, null, index, WhatIfAction, cancellationToken);

    /// <summary>
    /// X2: the console's gate, as <see cref="ExecuteAsync" /> asks it - the capability, the write policy for the database as a whole,
    /// the statement guard - then the statement planned before and after one hypothetical index, in the read-only transaction
    /// (<see cref="HypotheticalIndexReader" />). Every refusal is a value, and audited under <c>RunSql</c> with the statement's
    /// target, as a console run is; the outcome names no index.
    /// </summary>
    /// <param name="scope">The scope; its tenant is ignored (<see cref="SqlScope" />).</param>
    /// <param name="statement">The statement as typed, or as a studio screen composed it.</param>
    /// <param name="bind">Binds a composed statement's values - Mode A's - so the plan is the one its read ran.</param>
    /// <param name="index">The index to imagine. Only one the studio's builder writes is imagined: its definition is built again from its parts.</param>
    /// <param name="action">What the audit ring calls it.</param>
    /// <param name="cancellationToken">Cancels the what-if; never the reset after it.</param>
    internal async Task<WhatIfResult> WhatIfAsync(
        StudioScope scope,
        string statement,
        Action<NpgsqlCommand>? bind,
        HypotheticalIndex index,
        string action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(index);

        statement ??= string.Empty;
        string sent = ExplainStatements.Wrap(statement, SqlExplain.Plan);
        string target = Target(sent);
        string user = console.UserName();

        // 1-3. The console's gate, whole - the capability, the write policy for the database as a whole, the guard - asked as values.
        ConsoleAdmission admission = await console
            .AdmitAsync(scope, statement, action, target, sent, user, refuseExplain: true, refusalsAsValues: true, cancellationToken)
            .ConfigureAwait(false);

        if (Refusal(admission, index) is { } gated)
        {
            return gated;
        }

        StudioScope sqlScope = admission.Scope;
        ResolvedSource resolved = admission.Resolved!;

        // An index only the studio's builder wrote.
        if (!IsBuilt(index))
        {
            audit.Record(action, target, StudioActionOutcome.Refused, NotBuiltMessage, StudioCapability.RunSql, sqlScope);
            logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, NotBuiltMessage, sent);

            return WhatIfResult.NotCompared(index, NotBuiltMessage);
        }

        int commandTimeout = (int) Math.Ceiling(settings.QueryTimeout.TotalSeconds) + 5;
        HypotheticalIndexPlanner planner = new(
            (connection, transaction, token) => ExplainStatements.ReadPlanAsync(connection, transaction, sent, bind, commandTimeout, token));

        return await ReadWhatIfAsync(resolved, sqlScope, index, planner, action, target, sent, user, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The what-if itself, after the gate: <see cref="HypotheticalIndexReader" /> plans with <paramref name="planner" /> before and
    /// after the index, and the outcome is audited under <paramref name="action" /> and logged - the one tail the console's what-if
    /// and the Plan page's (<see cref="PlanWhatIfAsync" />) share.
    /// </summary>
    private async Task<WhatIfResult> ReadWhatIfAsync(
        ResolvedSource resolved,
        StudioScope sqlScope,
        HypotheticalIndex index,
        HypotheticalIndexPlanner planner,
        string action,
        string target,
        string sent,
        string user,
        CancellationToken cancellationToken)
    {
        WhatIfResult result;

        try
        {
            HypotheticalIndexRead read = await hypothetical.ReadAsync(resolved.Target, index, planner, cancellationToken).ConfigureAwait(false);
            result = WhatIfResult.From(index, read);
        }
        catch (OperationCanceledException)
        {
            audit.Record(action, target, StudioActionOutcome.Failed, "cancelled", StudioCapability.RunSql, sqlScope);
            throw;
        }
        catch (PostgresException exception)
        {
            result = WhatIfResult.NotCompared(index, WhatIfResult.Failed(exception.SqlState), HypotheticalIndexState.Available);
        }
        catch (WhatIfPlanFailedException exception)
        {
            // The page's own statement was refused by Postgres in one of the two plans: its SQLSTATE, never its words.
            result = WhatIfResult.NotCompared(index, WhatIfResult.Failed(exception.SqlState), HypotheticalIndexState.Available);
        }
        catch (Exception exception) when (exception is NpgsqlException or SocketException or InvalidOperationException)
        {
            result = WhatIfResult.NotCompared(index, "Not compared: the what-if failed (" + exception.GetType().Name + ").");
        }

        bool compared = result.Before is not null;
        audit.Record(action, target, compared ? StudioActionOutcome.Succeeded : StudioActionOutcome.Failed, result.Outcome(), StudioCapability.RunSql, sqlScope);

        if (compared)
        {
            logger.SqlExecuted(user, sqlScope.StoreKey, sqlScope.DatabaseId, 0, 0, sent);
        }
        else
        {
            logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, result.Outcome(), sent);
        }

        return result;
    }

    /// <summary>Postgres refused the Plan page's statement while a what-if planned it; carries the SQLSTATE to <see cref="ReadWhatIfAsync" />.</summary>
    private sealed class WhatIfPlanFailedException(string sqlState) : Exception("Postgres refused the statement the what-if planned.")
    {
        public string SqlState { get; } = sqlState;
    }

    /// <inheritdoc />
    public async Task<WhatIfResult> PlanWhatIfAsync(StudioScope scope, PlanRunRequest request, HypotheticalIndex index, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(index);

        string statement = request.Statement ?? string.Empty;
        int placeholders = PlanStatements.Placeholders(statement);

        // A hypothetical index serves EXPLAIN alone, never EXPLAIN ANALYZE: both plans are plain. The what-if changes no setting and
        // keeps the host's own timeout - hypopg's reader holds it - whatever the request carried for its own plans.
        PlanRunRequest plain = request with
        {
            Mode = request.Mode == PlanMode.Analyze ? PlanMode.Plan : request.Mode,
            SessionSettings = [],
            TimeoutSeconds = null,
            OfferSettings = false,
        };

        string sent = PlanStatements.Build(statement, plain.Mode, plain.Options, placeholders, int.MaxValue).Described;
        string target = Target(sent);
        string user = console.UserName();
        const string action = WhatIfAction;

        // 1-3. The console's gate, whole, asked as values.
        ConsoleAdmission admission = await console
            .AdmitAsync(scope, statement, action, target, sent, user, refuseExplain: true, refusalsAsValues: true, cancellationToken)
            .ConfigureAwait(false);

        if (Refusal(admission, index) is { } gated)
        {
            return gated;
        }

        StudioScope sqlScope = admission.Scope;
        ResolvedSource resolved = admission.Resolved!;

        // The request's own checks (values, placeholders), and an index only the builder wrote - re-derived here from its parts, never
        // taken from the page.
        string? refused = PlanRequests.Refusal(plain, placeholders)?.Message ?? (!IsBuilt(index) ? NotBuiltMessage : null);

        if (refused is not null)
        {
            audit.Record(action, target, StudioActionOutcome.Refused, refused, StudioCapability.RunSql, sqlScope);
            logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, refused, sent);

            return WhatIfResult.NotCompared(index, refused);
        }

        int commandTimeout = (int) Math.Ceiling(settings.QueryTimeout.TotalSeconds) + 5;
        ReadOnlySqlSession cleanup = new(new ReadOnlySqlOptions { StatementTimeout = settings.QueryTimeout, Role = settings.SqlConsoleRole, MaxRows = 1 });

        HypotheticalIndexPlanner planner = new(
            async (connection, transaction, token) =>
            {
                PlanStatementSet statements = PlanStatements.Build(statement, plain.Mode, plain.Options, placeholders, connection.PostgreSqlVersion.Major * 10_000);
                PlanQueryOutcome outcome = await PlanRunQueries.RunAsync(connection, transaction, statements, plain.Values, commandTimeout, token).ConfigureAwait(false);

                // An error aborts the transaction: the reader resets hypopg in one of its own if it was asked, and AfterFailureAsync
                // takes back a prepared statement the failed plan still held.
                return outcome.Error is { } error ? throw new WhatIfPlanFailedException(error.SqlState) : outcome.Json;
            },
            AfterFailureAsync: connection => PlanRunner.ForgetAsync(connection, cleanup, commandTimeout, null));

        return await ReadWhatIfAsync(resolved, sqlScope, index, planner, action, target, sent, user, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What a what-if says of an index the studio's builder did not write.</summary>
    internal const string NotBuiltMessage =
        "Not compared: the studio imagines only an index its own builder writes from a plan's table and columns.";

    /// <summary>Whether <paramref name="index" /> is one <see cref="MigrationSqlText.CreateIndex" /> writes, from its own parts.</summary>
    internal static bool IsBuilt(HypotheticalIndex index) =>
        index.Origin == HypotheticalIndexOrigin.Plan
        && MigrationSqlText.CreateIndex(index.Schema, index.Table, index.Columns) is { } built
        && string.Equals(built, index.Definition, StringComparison.Ordinal);

    /// <inheritdoc />
    public Task<SqlConsoleResult> RunSqlAsync(
        StudioScope scope,
        SqlConsoleRequest request,
        CancellationToken cancellationToken = default) =>
        console.RunSqlAsync(scope, request, cancellationToken);

    /// <summary>The scope <c>RunSql</c> is authorized against: the database as a whole, never its tenant (<see cref="DatabaseConsoleService.SqlScope" />).</summary>
    internal static StudioScope SqlScope(StudioScope scope) => DatabaseConsoleService.SqlScope(scope);

    /// <summary>The statement as the audit ring's target: enough to recognise it, on one line (<see cref="DatabaseConsoleService.Target" />).</summary>
    internal static string Target(string? statement) => DatabaseConsoleService.Target(statement);

    /// <summary>What the audit ring says a successful read returned: <c>12 rows in 3 ms</c>.</summary>
    internal static string Outcome(int rows, TimeSpan duration) => DatabaseConsoleService.Outcome(rows, duration);

    /// <summary>
    /// The gate, and then the statement, for every screen of a studio that composes a statement of its own and has it planned or run
    /// through the console - the Marten module's Mode A <c>EXPLAIN</c>. The gate and the run are the kit's
    /// (<see cref="DatabaseConsoleService.ExecuteAsync" />); <paramref name="bind" /> is the Postgres engine's binding for the statement's values.
    /// </summary>
    /// <param name="scope">The scope the statement runs in; its tenant is ignored, never applied (<see cref="SqlScope" />).</param>
    /// <param name="statement">The statement as typed - and, unless <paramref name="explain" /> asks otherwise, exactly as sent.</param>
    /// <param name="action">What the audit ring calls it.</param>
    /// <param name="bind">
    /// Binds the statement's parameters, when it has any. The console itself never does - what somebody typed is sent
    /// verbatim - but a plan fetched for a statement a studio composed has to bind the very same values its read
    /// bound, or it would be planning a different statement.
    /// </param>
    /// <param name="explain">
    /// As typed (<see cref="SqlExplain.None" />: every studio screen's own statement), planned, or planned and run - the
    /// console's Explain buttons (X1).
    /// </param>
    /// <param name="cancellationToken">The token.</param>
    /// <exception cref="StudioCapabilityDeniedException"><c>RunSql</c> is off, or the studio is read-only. Nothing is sent.</exception>
    /// <exception cref="StudioNotAuthorizedException">The write policy refused the database as a whole. Nothing is sent.</exception>
    internal Task<SqlConsoleResult> ExecuteAsync(
        StudioScope scope,
        string statement,
        string action,
        Action<NpgsqlCommand>? bind,
        SqlExplain explain,
        CancellationToken cancellationToken) =>
        console.ExecuteAsync(scope, new ConsoleRequest(statement, action, explain) { Binding = bind }, cancellationToken);

    /// <summary>
    /// The what-if's refusals of the gate as the values it answers with, or <see langword="null" /> for a statement the gate admitted.
    /// </summary>
    private WhatIfResult? Refusal(ConsoleAdmission admission, HypotheticalIndex index) => admission.Kind switch
    {
        ConsoleAdmissionKind.CapabilityDenied =>
            WhatIfResult.Refused(index, capabilities.ReadOnly ? DatabaseRefusal.ReadOnly : DatabaseRefusal.CapabilityOff, admission.Denial!.Message),
        ConsoleAdmissionKind.ScopeDenied => WhatIfResult.Refused(index, DatabaseRefusal.WritePolicy, SqlRefusedMessage),
        ConsoleAdmissionKind.Unavailable => WhatIfResult.Refused(index, DatabaseRefusal.Unavailable, admission.Denial!.Message),
        ConsoleAdmissionKind.Rejected => WhatIfResult.NotCompared(index, admission.Rejection!.Message),
        _ => null,
    };

    /// <inheritdoc />
    public async Task<PlanRunResult> PlanAsync(StudioScope scope, PlanRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        string statement = request.Statement ?? string.Empty;
        int placeholders = PlanStatements.Placeholders(statement);

        // What would be sent, with the newest server's options - the version is not known until a connection is made, and a
        // refusal before then is recorded as what was asked.
        string sent = PlanStatements.Build(statement, request.Mode, request.Options, placeholders, int.MaxValue).Described;
        string target = Target(sent);
        string user = console.UserName();

        // The console's gate, whole: the capability, the write policy for the database as a whole, and the guard over what was
        // typed - which refuses a write in every mode, so a write is never analyzed (and the read-only transaction, which is
        // what actually refuses one the guard misses, is the one every run below goes through).
        ConsoleAdmission admission = await console
            .AdmitAsync(scope, statement, RunSqlAction, target, sent, user, refuseExplain: true, refusalsAsValues: false, cancellationToken)
            .ConfigureAwait(false);

        if (admission.Rejection is { } guarded)
        {
            return PlanRunResult.Refused(guarded, placeholders);
        }

        StudioScope sqlScope = admission.Scope;

        if (PlanRequests.Refusal(request, placeholders) is { } refused)
        {
            audit.Record(RunSqlAction, target, StudioActionOutcome.Refused, refused.Message, StudioCapability.RunSql, sqlScope);
            logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, refused.Reason, sent);

            return PlanRunResult.Refused(refused, placeholders);
        }

        List<string> notices = [];

        void OnNotice(object? sender, NpgsqlNoticeEventArgs args)
        {
            // Synchronous by construction (hard rule 6).
            if (notices.Count < 50)
            {
                notices.Add(args.Notice.Severity + ": " + args.Notice.MessageText);
            }
        }

        // 0.10-B: the run's own statement_timeout, never above the host's - the clamp is decided here, where the run is.
        TimeSpan timeout = PlanRequests.EffectiveTimeout(request, settings.QueryTimeout);
        TimeSpan? overridden = request.TimeoutSeconds is not null && timeout != settings.QueryTimeout ? timeout : null;
        string changes = PlanRunner.Changes(request, overridden);
        string changesForLog = PlanRunner.Changes(request, overridden, escape: false);

        var session = new ReadOnlySqlSession(new ReadOnlySqlOptions
        {
            StatementTimeout = timeout,
            MaxRows = 1,
            Role = settings.SqlConsoleRole,
        });

        int commandTimeout = (int) Math.Ceiling(timeout.TotalSeconds) + 5;

        await using NpgsqlConnection connection = admission.Resolved!.Target.CreateNpgsqlConnection(StudioConnectionUsage.Read);
        connection.Notice += OnNotice;

        try
        {
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

            PlanRunResult result = await PlanRunner
                .RunAsync(
                    connection,
                    session,
                    request,
                    placeholders,
                    commandTimeout,
                    notices,
                    exception => logger.LogDebug(exception, "A plan could not take its prepared statement back; that one session keeps it until it is next reset or planned on"),
                    cancellationToken)
                .ConfigureAwait(false);

            result = result with { TimeoutSeconds = timeout.TotalSeconds };

            // The settings a run changed are named in what is recorded, a value being what a visitor typed - and escaped once: the audit
            // ring's text is escaped by Changes, the log's by SqlExecuted and SqlRejected, which escape the whole text they are given.
            string recorded = changesForLog.Length == 0 ? sent : sent + "\n-- changed:" + changesForLog;

            if (result.Error is { } error)
            {
                string summary = QuerySqlErrors.Summarize(error);

                audit.Record(RunSqlAction, target, StudioActionOutcome.Failed, summary + changes, StudioCapability.RunSql, sqlScope);
                logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, summary + changesForLog, recorded);
            }
            else
            {
                audit.Record(RunSqlAction, target, StudioActionOutcome.Succeeded, PlanRunner.Outcome(request.Mode, result.Duration, request, overridden), StudioCapability.RunSql, sqlScope);
                logger.SqlExecuted(user, sqlScope.StoreKey, sqlScope.DatabaseId, (long) result.Duration.TotalMilliseconds, 1, recorded);
            }

            return result;
        }
        catch (Exception exception) when (exception is (NpgsqlException and not PostgresException) or SocketException)
        {
            // The connection itself, rather than the statement: nothing ran, and the page says so with the same shape it uses
            // for a SQLSTATE.
            audit.Record(RunSqlAction, target, StudioActionOutcome.Failed, exception.Message, StudioCapability.RunSql, sqlScope);
            logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, exception.Message, sent);

            return new PlanRunResult
            {
                Error = new SqlError("08006", exception.Message, 0, null, null),
                Notices = notices,
                Placeholders = placeholders,
            };
        }
        catch (OperationCanceledException)
        {
            audit.Record(RunSqlAction, target, StudioActionOutcome.Failed, "cancelled", StudioCapability.RunSql, sqlScope);
            throw;
        }
        finally
        {
            connection.Notice -= OnNotice;
        }
    }
}
