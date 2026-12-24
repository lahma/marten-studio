using System.Globalization;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Services;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>What the monitoring page reads of the database behind a scope, past the gates <c>ViewDatabaseActivity</c> stands behind.</summary>
internal interface IFirebirdActivityService
{
    /// <summary>
    /// The database's transaction numbers, which name nobody, behind the source policy alone, and whether the details would be read. With the capability off nothing is
    /// resolved or read. Never audited.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FirebirdActivitySummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>
    /// The connections, transactions, running statements and table reads, behind the capability, the source policy and the write policy; each refusal is audited, and the
    /// first read of a database in a circuit.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FirebirdActivityDetails> GetDetailsAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>The plan the engine keeps of one running statement, behind the same gates.</summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="statementId">The statement.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FirebirdStatementPlan> GetPlanAsync(StudioScope scope, long statementId, CancellationToken cancellationToken = default);
}

/// <summary><see cref="IFirebirdActivityService" />: the kit's gate of a read of other connections, over one snapshot of the monitoring tables.</summary>
/// <remarks>Scoped, like every data service: what it has recorded as read is its circuit's.</remarks>
internal sealed class FirebirdActivityService : IFirebirdActivityService
{
    /// <summary>The key of the one read that gives every list.</summary>
    private const string Lists = "lists";

    private readonly DatabaseActivityGate gate;
    private readonly IFirebirdActivitySnapshots snapshots;
    private readonly StudioActionLog audit;
    private readonly ILogger<FirebirdActivityService> logger;
    private readonly TableRowAuditLedger ledger = new();

    public FirebirdActivityService(
        IDatabaseSettings settings,
        StudioCapabilityGuard capabilities,
        StudioAuthorization authorization,
        StudioSourceResolver resolver,
        StudioActionLog audit,
        IFirebirdActivitySnapshots snapshots,
        ILogger<FirebirdActivityService> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(logger);

        gate = new DatabaseActivityGate(settings, capabilities, authorization, resolver, audit);
        this.snapshots = snapshots;
        this.audit = audit;
        this.logger = logger;
    }

    private static ActivityDenials Denials => new(
        FirebirdText.Instance.ActivityCapabilityDenial,
        FirebirdText.Instance.ActivityReadOnlyDenial,
        FirebirdText.Instance.ActivityStorePolicyDenial,
        FirebirdText.Instance.ActivityWritePolicyDenial);

    /// <inheritdoc />
    public async Task<FirebirdActivitySummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (gate.Closed(Denials) is { } closed)
        {
            return new FirebirdActivitySummary(closed.Refusal, closed.Denial, closed, null, null);
        }

        ActivityGrant grant = await gate.ResolveAsync(scope, Denials, cancellationToken).ConfigureAwait(false);

        if (grant is not { Resolved: { } resolved, Scope: { } whole })
        {
            return new FirebirdActivitySummary(grant.Refusal, grant.Reason, null, null, null);
        }

        ActivityAccess access = await gate.AccessAsync(whole, Denials, cancellationToken).ConfigureAwait(false);
        (FirebirdActivitySnapshot? snapshot, string? failure) = await ReadAsync(resolved, cancellationToken).ConfigureAwait(false);

        return snapshot is null
            ? new FirebirdActivitySummary(DatabaseRefusal.Unavailable, failure, access, null, null)
            : new FirebirdActivitySummary(DatabaseRefusal.None, null, access, snapshot.Gap, snapshot.ReadAt);
    }

    /// <inheritdoc />
    public async Task<FirebirdActivityDetails> GetDetailsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ActivityGrant grant = await gate.AdmitAsync(scope, FirebirdWords.ActivityAction, FirebirdWords.ActivityTarget, Denials, cancellationToken)
            .ConfigureAwait(false);

        if (grant is not { Resolved: { } resolved, Scope: { } whole })
        {
            return new FirebirdActivityDetails(grant.Refusal, grant.Reason, null);
        }

        (FirebirdActivitySnapshot? snapshot, string? failure) = await ReadAsync(resolved, cancellationToken).ConfigureAwait(false);

        if (snapshot is null)
        {
            Record(resolved, whole, Lists, FirebirdWords.ActivityTarget, StudioActionOutcome.Failed, failure!);
            return new FirebirdActivityDetails(DatabaseRefusal.Unavailable, failure, null);
        }

        Record(
            resolved,
            whole,
            Lists,
            FirebirdWords.ActivityTarget,
            StudioActionOutcome.Succeeded,
            FirebirdWords.ActivityRead(snapshot.Connections.Count, snapshot.Transactions.Count, snapshot.Statements.Count));
        return new FirebirdActivityDetails(DatabaseRefusal.None, null, snapshot);
    }

    /// <inheritdoc />
    public async Task<FirebirdStatementPlan> GetPlanAsync(StudioScope scope, long statementId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ActivityGrant grant = await gate.AdmitAsync(scope, FirebirdWords.ActivityAction, FirebirdWords.ActivityPlanTarget(statementId, null), Denials, cancellationToken)
            .ConfigureAwait(false);

        if (grant is not { Resolved: { } resolved, Scope: { } whole })
        {
            return new FirebirdStatementPlan(statementId, grant.Refusal, grant.Reason, null);
        }

        FirebirdDatabase database = Own(resolved);
        string read = "plan " + statementId.ToString(CultureInfo.InvariantCulture);
        FirebirdRunningPlan? plan;

        try
        {
            plan = await snapshots.PlanAsync(database, statementId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            string failure = Failure(exception, resolved);

            Record(resolved, whole, read, FirebirdWords.ActivityPlanTarget(statementId, null), StudioActionOutcome.Failed, failure);
            return new FirebirdStatementPlan(statementId, DatabaseRefusal.Unavailable, failure, null);
        }

        Record(
            resolved,
            whole,
            read,
            FirebirdWords.ActivityPlanTarget(statementId, plan?.ConnectionId),
            StudioActionOutcome.Succeeded,
            plan is null ? FirebirdWords.ActivityPlanMissing : FirebirdWords.ActivityPlanRead);

        return plan?.Plan switch
        {
            null => new FirebirdStatementPlan(statementId, DatabaseRefusal.None, await NoStatementAsync(resolved, cancellationToken).ConfigureAwait(false), null),
            "" => new FirebirdStatementPlan(statementId, DatabaseRefusal.None, FirebirdWords.ActivityNoPlan, null),
            _ => new FirebirdStatementPlan(statementId, DatabaseRefusal.None, null, plan.Plan),
        };
    }

    /// <summary>
    /// What to say of a statement that is not there: that it has ended, where the snapshot sees every connection, and else that this login may not see it, too. The
    /// snapshot is the one the page reads, so this costs no read of its own while that one is fresh.
    /// </summary>
    private async Task<string> NoStatementAsync(ResolvedSource resolved, CancellationToken cancellationToken)
    {
        (FirebirdActivitySnapshot? snapshot, _) = await ReadAsync(resolved, cancellationToken).ConfigureAwait(false);

        return snapshot is { SeesEveryConnection: true } ? FirebirdWords.ActivityStatementEnded : FirebirdWords.ActivityStatementGone;
    }

    private async Task<(FirebirdActivitySnapshot? Snapshot, string? Failure)> ReadAsync(ResolvedSource resolved, CancellationToken cancellationToken)
    {
        FirebirdDatabase database = Own(resolved);

        try
        {
            return (await snapshots.GetAsync(resolved.Source.Key, database, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return (null, Failure(exception, resolved));
        }
    }

    private static FirebirdDatabase Own(ResolvedSource resolved) =>
        resolved.Target as FirebirdDatabase ?? throw new FirebirdModuleException(FirebirdWords.ReadsOnlyItsOwnDatabases);

    private string Failure(Exception exception, ResolvedSource resolved)
    {
        // The page says neither Firebird's words nor a path, as the overview; the server log has the exception, at Debug.
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(exception, "Data Studio could not read the Firebird activity of source {StoreKey}, database {DatabaseId}", resolved.Source.Key, resolved.Target.Identity);
        }

        return FirebirdWords.ActivityUnreadable(StudioHostFailure.Words(exception, FirebirdText.Instance));
    }

    /// <summary>One entry for what was read and how it went. A page that refreshes adds none until the outcome is another one.</summary>
    /// <param name="resolved">The database.</param>
    /// <param name="whole">The scope that was asked.</param>
    /// <param name="read">What tells this read from the others: the lists' are one, and each statement's plan is one of its own.</param>
    /// <param name="target">What was to be read, in words.</param>
    /// <param name="outcome">How it went.</param>
    /// <param name="message">What the entry says of it.</param>
    private void Record(ResolvedSource resolved, StudioScope whole, string read, string target, StudioActionOutcome outcome, string message)
    {
        if (ledger.TryRecord(TableRowAuditLedger.Key(resolved.Source.Key, resolved.Target.Identity, "mon$", read, "activity"), outcome.ToString(), out _))
        {
            audit.Record(FirebirdWords.ActivityAction, target, outcome, message, StudioCapability.ViewDatabaseActivity, whole);
        }
    }
}
