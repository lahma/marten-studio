using System.Globalization;

using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Services;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services.Query;

/// <summary>
/// The read-only SQL console's gate, audit and log, for every database module: one statement, against the database a scope names, in the
/// engine's own guarded session (<see cref="IDatabaseConsoleEngine" />).
/// </summary>
/// <remarks>
/// <para>
/// <b>The gate, in this order, and the order is the security property:</b>
/// <see cref="StudioCapabilityGuard.Require" /> for <see cref="StudioCapability.RunSql" />, then
/// <see cref="StudioSourceResolver.ResolveAsync" /> with the capability named so the studio's write policy is the policy asked - against the
/// scope's database as a whole, never its tenant (<see cref="SqlScope" />), because nothing narrows a typed statement to a tenant - then the
/// engine's own refusal before the run (<see cref="IDatabaseConsoleEngine.RefuseBeforeRun" />), then the engine's advisory guard for a nicer
/// message, and only then the statement, in the engine's guarded session, which is what actually makes it safe (D13, D52). The parser is a nicer
/// error, not the boundary. Every outcome is audited, failures included (hard rule 5), and logged as 9204 or 9205 with the whole statement.
/// </para>
/// <para>
/// <b>It is written once.</b> The run, a plan fetched through the same gate and a what-if all ask <see cref="AdmitAsync" />, so no module has a
/// copy of the order to keep in step with this one.
/// </para>
/// </remarks>
internal sealed class DatabaseConsoleService : IDatabaseConsoleService
{
    /// <summary>What the audit ring calls a SQL console run.</summary>
    internal const string RunSqlAction = "RunSql";

    /// <summary>How much of a statement goes into the audit ring's target column.</summary>
    internal const int AuditTargetLength = 200;

    /// <summary>The reason an Explain button gives for a statement that is an <c>EXPLAIN</c> already.</summary>
    internal const string AlreadyExplainReason = "AlreadyExplain";

    /// <summary>What the audit ring says of a connection failure an engine reported with no error of its own.</summary>
    internal const string ConnectionFailedMessage = "The connection to the database failed.";

    /// <summary>The state of that failure: the engine gave none.</summary>
    internal const string ConnectionFailedState = "CONNECTION";

    private readonly StudioSourceResolver resolver;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioActionLog audit;
    private readonly IDatabaseSettings settings;
    private readonly IDatabaseConsoleEngine engine;
    private readonly ILogger<DatabaseConsoleService> logger;
    private readonly AuthenticationStateProvider authenticationStateProvider;

    public DatabaseConsoleService(
        StudioSourceResolver resolver,
        StudioCapabilityGuard capabilities,
        StudioActionLog audit,
        IDatabaseSettings settings,
        IDatabaseConsoleEngine engine,
        ILogger<DatabaseConsoleService> logger,
        AuthenticationStateProvider authenticationStateProvider)
    {
        this.resolver = resolver;
        this.capabilities = capabilities;
        this.audit = audit;
        this.settings = settings;
        this.engine = engine;
        this.logger = logger;
        this.authenticationStateProvider = authenticationStateProvider;
    }

    /// <inheritdoc />
    public async Task<SqlConsoleResult> RunSqlAsync(StudioScope scope, SqlConsoleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        return await ExecuteAsync(scope, new ConsoleRequest(request.Statement, RunSqlAction, request.Explain), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The scope <c>RunSql</c> is authorized against: <paramref name="scope" /> with no tenant - the database as a whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A tenant does not narrow the SQL console, so it does not narrow what the console is authorized for.</b> A
    /// statement somebody typed is sent as it is: nothing puts a tenant predicate into it, and
    /// <c>select * from mt_doc_order</c> from a scope on <c>acme</c> returns every tenant's orders. Authorizing
    /// <c>(source, database, acme)</c> for that let a host whose policy grants one tenant hand the whole database to
    /// anyone it granted a tenant - the rule D27 already applies to the database browser: a read nothing filters by
    /// tenant is asked with <c>TenantId = null</c>.
    /// </para>
    /// <para>
    /// There is no "exclusively this tenant's database" exception here, as there is for a daemon operation. A console
    /// statement is bounded by the connection's role and not by the tenants a database lists - it reads every schema
    /// and table that role can, and <c>SqlConsoleRole</c> is the boundary for that (D13) - so the question is about
    /// what the console is, not about which tenants the database happens to hold.
    /// </para>
    /// <para>
    /// Every <c>RunSql</c> question is asked against this one scope: the console run, a plan fetched through it, and
    /// any page's own "may this visitor run SQL here" question, so the console a page shows and the console the
    /// service runs never disagree.
    /// </para>
    /// </remarks>
    internal static StudioScope SqlScope(StudioScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return scope.TenantId is null ? scope : scope with { TenantId = null };
    }

    /// <summary>
    /// Whether the console would admit this visitor on the scope's database: <c>RunSql</c> on, then the scope policy and the write policy asked against <see cref="SqlScope" />.
    /// A page asks it before it offers a way to the console; it is not the gate, which is the console's own at every run.
    /// </summary>
    /// <param name="capabilities">The process's capabilities.</param>
    /// <param name="authorization">The visitor's authorization.</param>
    /// <param name="scope">The page's scope.</param>
    /// <param name="cancellationToken">Cancels the policy questions.</param>
    internal static async Task<bool> AdmitsAsync(
        StudioCapabilityGuard capabilities,
        StudioAuthorization authorization,
        StudioScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(authorization);

        if (!capabilities.IsEnabled(StudioCapability.RunSql))
        {
            return false;
        }

        StudioScope sqlScope = SqlScope(scope);

        return await authorization.IsAuthorizedAsync(sqlScope, capability: null, cancellationToken).ConfigureAwait(false)
            && await authorization.IsAuthorizedAsync(sqlScope, StudioCapability.RunSql, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The statement as the audit ring's target: enough to recognise it, on one line. The <em>whole</em> statement
    /// goes to the application's own log (event 9204 or 9205), which is the record that survives a restart.
    /// </summary>
    internal static string Target(string? statement)
    {
        string collapsed = string.Join(' ', (statement ?? string.Empty).Split(
            ['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        return collapsed.Length <= AuditTargetLength ? collapsed : collapsed[..AuditTargetLength] + "…";
    }

    /// <summary>What the audit ring says a successful read returned: <c>12 rows in 3 ms</c>.</summary>
    internal static string Outcome(int rows, TimeSpan duration) =>
        rows.ToString(CultureInfo.InvariantCulture) + (rows == 1 ? " row in " : " rows in ") +
        ((long) duration.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";

    /// <summary>
    /// The gate, and then the statement. Everything that reaches the engine through the console path goes through here.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The guard reads what was typed; the console sends the engine's wrapped statement.</b> The guard checks the statement itself, so a
    /// refusal points at the editor's own characters; a statement that is an <c>EXPLAIN</c> already is refused for an Explain button, and
    /// every other one the guard lets through is sent as <see cref="IDatabaseConsoleEngine.Wrap" /> makes it. The audit's target and event
    /// 9204 or 9205 carry the statement as sent - what ran is what is recorded.
    /// </para>
    /// <para>
    /// <b>An Explain that runs the statement is a <c>RunSql</c> run like any other (K1)</b>: the same capability, the same write policy and
    /// the same guarded session.
    /// </para>
    /// </remarks>
    /// <param name="scope">The scope the statement runs in; its tenant is ignored, never applied (<see cref="SqlScope" />).</param>
    /// <param name="request">The statement, what the audit ring calls it, and what an Explain button asked for.</param>
    /// <param name="cancellationToken">The token.</param>
    /// <exception cref="StudioCapabilityDeniedException"><c>RunSql</c> is off, or the studio is read-only. Nothing is sent.</exception>
    /// <exception cref="StudioNotAuthorizedException">The write policy refused the database as a whole. Nothing is sent.</exception>
    internal async Task<SqlConsoleResult> ExecuteAsync(StudioScope scope, ConsoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        ConsoleSent sent = request.Explain == SqlExplain.None || string.IsNullOrWhiteSpace(request.Statement)
            ? new ConsoleSent(request.Statement, 0)
            : engine.Wrap(request.Statement, request.Explain);
        string target = Target(sent.Text);
        string user = UserName();

        ConsoleAdmission admission = await AdmitAsync(
                scope, request.Statement, request.Action, target, sent.Text, user, refuseExplain: request.Explain != SqlExplain.None, refusalsAsValues: false, cancellationToken)
            .ConfigureAwait(false);

        if (admission.Rejection is { } rejection)
        {
            return SqlConsoleResult.Refused(rejection, settings.MaxSqlConsoleRows);
        }

        return await RunAsync(admission.Resolved!, admission.Scope, request, sent.Text, user, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The gate, in the order that is the security property - the capability, the scope with the write policy, the engine's refusal before the
    /// run, the advisory guard - for everything that reaches the engine through the console: a run (<see cref="ExecuteAsync" />), a plan
    /// fetched through the same gate and a what-if.
    /// </summary>
    /// <remarks>
    /// <b>A refusal is thrown or returned, never both.</b> A run throws the capability's and the scope's, audited and logged, and lets an
    /// unavailable source propagate as it always did; a caller that answers with a value (<paramref name="refusalsAsValues" />, the what-if's)
    /// gets each of them back as a <see cref="ConsoleAdmission" />, the unavailable source audited too, and the guard's refusal logged by its
    /// message rather than its name. The guard's and the engine's refusals are a value either way, audited and logged.
    /// </remarks>
    /// <param name="scope">The scope the visitor is on; its tenant is ignored (<see cref="SqlScope" />).</param>
    /// <param name="statement">The statement as typed, which the guard reads.</param>
    /// <param name="action">What the audit ring calls it.</param>
    /// <param name="target">The audit target: the statement as it would be sent, on one line.</param>
    /// <param name="sent">The whole statement as it would be sent, for the log.</param>
    /// <param name="user">The visitor, for the log.</param>
    /// <param name="refuseExplain">Whether a statement that is an <c>EXPLAIN</c> already is refused: it is, for an Explain button.</param>
    /// <param name="refusalsAsValues">Whether a capability, scope or unavailable-source refusal is returned instead of thrown.</param>
    /// <param name="cancellationToken">The token.</param>
    internal async Task<ConsoleAdmission> AdmitAsync(
        StudioScope scope,
        string statement,
        string action,
        string target,
        string sent,
        string user,
        bool refuseExplain,
        bool refusalsAsValues,
        CancellationToken cancellationToken)
    {
        // 1. The capability. Refused before anything is resolved, and recorded either way.
        try
        {
            capabilities.Require(StudioCapability.RunSql);
        }
        catch (StudioCapabilityDeniedException denied)
        {
            audit.RecordCapabilityDenied(denied, action, target);
            logger.SqlRejected(user, scope.StoreKey, scope.DatabaseId, denied.Message, sent);

            if (!refusalsAsValues)
            {
                throw;
            }

            return new ConsoleAdmission(ConsoleAdmissionKind.CapabilityDenied, null, scope, null, denied);
        }

        // 2. The scope, with the capability named so the write policy is the one asked. It is a read, but it is the
        //    dangerous read, and D13 is explicit that it is treated as a write. And it is asked without the tenant:
        //    nothing narrows a statement to one, so the database as a whole is what it reads and what it is
        //    authorized for (SqlScope). The audit and the log name that scope too, success and refusal alike, because
        //    it is what was asked and what ran.
        StudioScope sqlScope = SqlScope(scope);
        ResolvedSource resolved;

        try
        {
            resolved = await resolver
                .ResolveAsync(sqlScope, nameof(StudioCapability.RunSql), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException denied)
        {
            audit.RecordScopeDenied(denied.Scope, WritePolicyName(), action, target, StudioCapability.RunSql);
            logger.SqlRejected(
                user, sqlScope.StoreKey, sqlScope.DatabaseId, "not authorized for this database as a whole", sent);

            if (!refusalsAsValues)
            {
                throw;
            }

            return new ConsoleAdmission(ConsoleAdmissionKind.ScopeDenied, null, sqlScope, null, denied);
        }
        catch (Exception exception) when (refusalsAsValues && exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            audit.Record(action, target, StudioActionOutcome.Failed, exception.Message, StudioCapability.RunSql, sqlScope);

            return new ConsoleAdmission(ConsoleAdmissionKind.Unavailable, null, sqlScope, null, exception);
        }

        // 3. What the engine cannot do at all, before any statement is read or any connection is made: audited under the scope it was
        //    asked about, like the guard's own refusal.
        if (engine.RefuseBeforeRun() is { } unable)
        {
            SqlRejection refusal = new(unable.Reason, unable.Message, null, 0);

            audit.Record(action, target, StudioActionOutcome.Refused, unable.Message, StudioCapability.RunSql, sqlScope);
            logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, refusalsAsValues ? unable.Message : unable.Reason, sent);

            return new ConsoleAdmission(ConsoleAdmissionKind.Rejected, resolved, sqlScope, refusal, null);
        }

        // 4. The advisory guard, over the statement as typed. Not the security boundary - the engine's session is - but it
        //    is what turns "delete from …" into a sentence instead of an engine's error.
        ConsoleGuardResult guard = engine.Check(statement);
        SqlRejection? refused = !guard.Allowed
            ? SqlRejection.From(guard)
            : refuseExplain && guard.IsExplain
                ? new SqlRejection(AlreadyExplainReason, settings.Text.ConsoleAlreadyExplain, guard.Token, guard.Position)
                : null;

        if (refused is { } rejection)
        {
            audit.Record(action, target, StudioActionOutcome.Refused, rejection.Message, StudioCapability.RunSql, sqlScope);
            logger.SqlRejected(user, sqlScope.StoreKey, sqlScope.DatabaseId, refusalsAsValues ? rejection.Message : rejection.Reason, sent);

            return new ConsoleAdmission(ConsoleAdmissionKind.Rejected, resolved, sqlScope, rejection, null);
        }

        return new ConsoleAdmission(ConsoleAdmissionKind.Admitted, resolved, sqlScope, null, null);
    }

    /// <summary>The visitor, as the log names them.</summary>
    internal string UserName()
    {
        // Read from the already-completed task, exactly as StudioActionLog does: every caller is a step of a service
        // method and a circuit's authentication state is settled long before a click.
        return StudioVisitor.NameOf(authenticationStateProvider);
    }

    /// <summary>The policy a console refusal names: the write policy, which falls back to the scope policy.</summary>
    internal string WritePolicyName() => settings.WritePolicy ?? settings.ScopePolicy ?? "(none)";

    private async Task<SqlConsoleResult> RunAsync(
        ResolvedSource resolved,
        StudioScope scope,
        ConsoleRequest request,
        string statement,
        string user,
        CancellationToken cancellationToken)
    {
        string action = request.Action;
        string target = Target(statement);
        int maxRows = settings.MaxSqlConsoleRows;
        ConsoleOutcome outcome;

        try
        {
            outcome = await engine
                .RunAsync(
                    resolved,
                    new ConsoleStatement(request.Statement, statement, request.Explain, request.Binding),
                    new ConsoleLimits(maxRows, settings.QueryTimeout, ConsoleCellCaps.Default),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            audit.Record(action, target, StudioActionOutcome.Failed, "cancelled", StudioCapability.RunSql, scope);
            throw;
        }

        if (outcome.ConnectionFailed)
        {
            // The connection itself, rather than the statement: nothing ran, and the page says so with the same shape it uses for an
            // engine's error. An engine that says so and gives no error is still a failure - never a success of no rows (REVIEW-2G, B1).
            SqlError failure = outcome.Error ?? new SqlError(ConnectionFailedState, ConnectionFailedMessage, 0, null, null);

            audit.Record(action, target, StudioActionOutcome.Failed, failure.MessageText, StudioCapability.RunSql, scope);
            logger.SqlRejected(user, scope.StoreKey, scope.DatabaseId, failure.MessageText, statement);

            return new SqlConsoleResult([], [], false, maxRows, TimeSpan.Zero, outcome.Notices, failure, null) { ConnectionFailed = true };
        }

        long elapsed = (long) outcome.Duration.TotalMilliseconds;

        if (outcome.Rejection is { } refused)
        {
            // The engine's session refused it, from what only the database could say: nothing ran, and it is recorded as the guard's refusal is.
            audit.Record(action, target, StudioActionOutcome.Refused, refused.Message, StudioCapability.RunSql, scope);
            logger.SqlRejected(user, scope.StoreKey, scope.DatabaseId, refused.Reason, statement);

            return SqlConsoleResult.Refused(refused, maxRows);
        }

        if (outcome.Error is { } error)
        {
            string reason = QuerySqlErrors.Summarize(error);

            audit.Record(action, target, StudioActionOutcome.Failed, reason, StudioCapability.RunSql, scope);
            logger.SqlRejected(user, scope.StoreKey, scope.DatabaseId, reason, statement);
        }
        else
        {
            string summary = Outcome(outcome.Rows.Count, outcome.Duration);

            audit.Record(action, target, StudioActionOutcome.Succeeded, summary, StudioCapability.RunSql, scope);
            logger.SqlExecuted(user, scope.StoreKey, scope.DatabaseId, elapsed, outcome.Rows.Count, statement);
        }

        // A plan drawn as a tree is bounded here, once, whatever the engine: past the bound, or with lines that form no tree, it is not drawn and the
        // result says which. A tree with no line is no plan (REVIEW-2G, B2), so the grid and Export stay.
        IReadOnlyList<ConsolePlanNode>? tree = outcome.PlanTree is { Count: > 0 } ? outcome.PlanTree : null;
        string? unavailable = outcome.PlanUnavailable;

        if (tree is not null)
        {
            ConsolePlanTreeProblem problem = ConsolePlanTree.Build(tree, out _);

            if (problem != ConsolePlanTreeProblem.None)
            {
                tree = null;
                unavailable = problem == ConsolePlanTreeProblem.NotATree ? settings.Text.ConsolePlanNotATree : settings.Text.ConsolePlanTooLarge;
            }
        }

        return new SqlConsoleResult(outcome.Columns, outcome.Rows, outcome.Truncated, maxRows, outcome.Duration, outcome.Notices, outcome.Error, null)
        {
            PlanJson = outcome.PlanJson,
            PlanTree = tree,
            PlanUnavailable = unavailable,
            PlanBesideRows = outcome.PlanBesideRows,
            PlanCut = outcome.PlanCut,
            Reads = outcome.Reads,
        };
    }
}

/// <summary>What one run is: the statement as typed, what the audit ring calls it, and what an Explain button asked for.</summary>
/// <param name="Statement">The statement as typed.</param>
/// <param name="Action">What the audit ring calls it.</param>
/// <param name="Explain">As typed (<see cref="SqlExplain.None" />: every studio screen's own statement), planned, or planned and run.</param>
internal sealed record ConsoleRequest(string Statement, string Action, SqlExplain Explain = SqlExplain.None)
{
    /// <summary>
    /// The engine's own binding for a composed statement's values - a plan fetched for a statement a studio composed has to bind the very same
    /// values its read bound, or it would be planning a different statement. The kit never reads it; the engine casts it once.
    /// </summary>
    public object? Binding { get; init; }
}

/// <summary>How an admission ended.</summary>
internal enum ConsoleAdmissionKind
{
    /// <summary>The gate let the statement through.</summary>
    Admitted,

    /// <summary><c>RunSql</c> is off, or the studio is read-only.</summary>
    CapabilityDenied,

    /// <summary>The write policy refused the database as a whole.</summary>
    ScopeDenied,

    /// <summary>The source or store the scope names is not there.</summary>
    Unavailable,

    /// <summary>The engine or its guard refused the statement; <see cref="ConsoleAdmission.Rejection" /> says why.</summary>
    Rejected,
}

/// <summary>What the gate let through: the resolved database, the scope it was asked about, and the refusal if there was one.</summary>
/// <param name="Kind">How it ended.</param>
/// <param name="Resolved">The resolved database, for <see cref="ConsoleAdmissionKind.Admitted" /> and <see cref="ConsoleAdmissionKind.Rejected" />.</param>
/// <param name="Scope">The scope the gate asked about: the database as a whole.</param>
/// <param name="Rejection">The refusal of the engine or its guard.</param>
/// <param name="Denial">The exception behind a capability, scope or unavailable-source refusal.</param>
internal readonly record struct ConsoleAdmission(
    ConsoleAdmissionKind Kind,
    ResolvedSource? Resolved,
    StudioScope Scope,
    SqlRejection? Rejection,
    Exception? Denial);
