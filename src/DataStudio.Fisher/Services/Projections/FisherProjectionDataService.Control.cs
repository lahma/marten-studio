using Fisher;
using Fisher.Storage;

using JasperFx;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Projections;
using DataStudio.Services;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// What a control or a correction says when the studio declines it by a sentence of its own, before anything ran: audited as a refusal, and shown whole.
/// </summary>
internal sealed class FisherControlRefusedException : InvalidOperationException
{
    /// <param name="sentence">The studio's own sentence, already escaped and bounded where it names anything a visitor could shape.</param>
    public FisherControlRefusedException(string sentence) : base(sentence)
    {
    }
}

/// <summary>
/// What a control or a correction says when it ran, or was attempted, and its read-back found it did not take (a progression row still there after its removal): audited as a failure, and shown
/// whole like <see cref="FisherControlRefusedException" />.
/// </summary>
internal sealed class FisherControlFailedException : InvalidOperationException
{
    /// <param name="sentence">The studio's own sentence.</param>
    public FisherControlFailedException(string sentence) : base(sentence)
    {
    }
}

/// <summary>The writes of the projections area: daemon control, rebuilds, and the progression corrections.</summary>
internal sealed partial class FisherProjectionDataService
{
    /// <inheritdoc />
    public Task<DaemonControlResult> StartAgentAsync(StudioScope scope, string shardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shardName);

        return AgentControlAsync(
            scope,
            FisherWords.StartAgentAction,
            shardName,
            (daemon, resolved, token) => StartAgentCheckedAsync(daemon, resolved, shardName, token),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<DaemonControlResult> StopAgentAsync(StudioScope scope, string shardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shardName);

        return AgentControlAsync(
            scope,
            FisherWords.StopAgentAction,
            shardName,
            async (daemon, _, _) =>
            {
                // A stop of a shard no agent runs for does nothing - after a pause, every shard - so that is refused as the no-op it is.
                if (!RunsAgent(daemon, shardName))
                {
                    return DaemonTopologyWording.NothingToStop(shardName, hotCold: false);
                }

                await FisherProjectionControl.StopAsync(daemon, shardName).ConfigureAwait(false);
                return null;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task PauseDaemonAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        CoordinatorControlAsync(
            scope,
            FisherWords.PauseDaemonAction,
            DaemonControlMessages.PauseIsProcessWide,
            async (coordinator, resolved, user) =>
            {
                await FisherProjectionControl.PauseAsync(coordinator).ConfigureAwait(false);

                controlState.RecordPause(new StudioDaemonPause(resolved.StoreKey, user, DateTimeOffset.UtcNow, resolved.File.Identity, resolved.TenantId));
            },
            cancellationToken);

    /// <inheritdoc />
    public Task ResumeDaemonAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        CoordinatorControlAsync(
            scope,
            FisherWords.ResumeDaemonAction,
            DaemonControlMessages.ResumeIsProcessWide,
            async (coordinator, resolved, _) =>
            {
                await FisherProjectionControl.ResumeAsync(coordinator).ConfigureAwait(false);

                // Cleared after the resume rather than before it: a resume that throws leaves the recorded pause standing, which is what the card should keep saying.
                controlState.ClearPause(resolved.StoreKey);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task RestartHighWaterAgentAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        ControlAsync(
            scope,
            StudioCapability.ControlDaemon,
            FisherWords.RestartHighWaterAgentAction,
            FisherProjectionModel.HighWaterMarkRowName,
            static (daemon, token) => FisherProjectionControl.RestartHighWaterAsync(daemon, token),
            cancellationToken);

    /// <inheritdoc />
    public async Task<OperationStart> RebuildAsync(StudioScope scope, string projectionName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        const StudioCapability capability = StudioCapability.RebuildProjections;
        string action = FisherWords.RebuildProjectionAction;

        return await GatedAsync(
            capability,
            action,
            projectionName,
            scope,
            wholeDatabase: false,
            async resolved =>
            {
                // A rebuild empties the projection's storage for the whole file and replays every event in it - every tenant's, whatever tenant the selector is on.
                await reach.RequireWholeFileAsync(resolved, capability, cancellationToken).ConfigureAwait(false);

                FisherDaemonHosting hosting = await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false);
                IProjectionDaemon daemon = DaemonOf(hosting);

                ISubscriptionSource source = FisherProjectionModel.FindSource(resolved.Store, projectionName) ?? throw UnknownProjection(projectionName);

                // "Already rebuilding" is a state: the daemon here is rebuilding it and the studio is not. The daemon's own state, not a rule of the studio's: failed.
                if (RebuildRefusal(daemon, resolved, source) is { } refusal)
                {
                    gate.Record(action, StudioLogValue.Cap(source.Name) ?? string.Empty, StudioActionOutcome.Failed, refusal, capability, scope);
                    return OperationStart.Refused("Rebuild", source.Name, refusal);
                }

                string user = await authorization.UserNameAsync().ConfigureAwait(false);
                string storeKey = resolved.StoreKey;
                string databaseId = resolved.File.Identity;
                string name = source.Name;
                TimeSpan shardTimeout = settings.RebuildShardTimeout;
                bool explicitCoordination = hosting.Coordination == DaemonCoordination.Explicit;

                // Detached, with a cancellation token the tracker owns: a rebuild that a closing browser tab could cancel would leave a projection's tables neither the old shape nor the new one.
                OperationStart start = operations.StartReporting(
                    "Rebuild",
                    name,
                    storeKey,
                    databaseId,
                    user,
                    capability,
                    async token =>
                    {
                        try
                        {
                            return await RebuildAndReportAsync(daemon, name, shardTimeout, explicitCoordination, token).ConfigureAwait(false);
                        }
                        finally
                        {
                            cache.InvalidatePrefix(CachePrefix(resolved));
                        }
                    });

                gate.Record(
                    action,
                    StudioLogValue.Cap(name) ?? string.Empty,
                    StudioActionOutcome.Succeeded,
                    start.Started ? FisherWords.RebuildStarted(start.Id, shardTimeout.ToString()) : FisherWords.RebuildAlreadyRunning(start.Id),
                    capability,
                    scope);

                cache.InvalidatePrefix(CachePrefix(resolved));

                return start;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> CancelOperationAsync(StudioScope scope, string operationId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);

        const StudioCapability capability = StudioCapability.RebuildProjections;
        string action = FisherWords.CancelOperationAction;
        string target = StudioLogValue.Cap(operationId) ?? string.Empty;

        return await GatedAsync(
            capability,
            action,
            target,
            scope,
            wholeDatabase: false,
            async resolved =>
            {
                // The only operation there is to cancel is a rebuild, and a rebuild half-done is every tenant's problem: stopping one is authorized as the rebuild itself was.
                await reach.RequireWholeFileAsync(resolved, capability, cancellationToken).ConfigureAwait(false);

                // An operation is addressed by where it runs: a visitor authorized for one file must not be able to stop a rebuild running against another.
                StudioOperation? operation = operations.Find(operationId);

                if (operation is null
                    || !string.Equals(operation.StoreKey, resolved.StoreKey, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(operation.DatabaseId, resolved.File.Identity, StringComparison.OrdinalIgnoreCase))
                {
                    gate.Record(action, target, StudioActionOutcome.Refused, FisherWords.NoSuchOperation, capability, scope);
                    return false;
                }

                bool cancelled = operations.Cancel(operationId);

                gate.Record(
                    action,
                    StudioLogValue.Cap(operation.Kind + " " + operation.Target) ?? string.Empty,
                    cancelled ? StudioActionOutcome.Succeeded : StudioActionOutcome.Failed,
                    cancelled ? FisherWords.OperationAsked(target) : FisherWords.OperationNoLongerRunning(target),
                    capability,
                    scope);

                return cancelled;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task AdvanceHighWaterMarkAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        const StudioCapability capability = StudioCapability.CorrectProgression;
        string action = FisherWords.AdvanceHighWaterMarkAction;
        string target = TargetOf(scope);

        return GatedAsync(
            capability,
            action,
            target,
            scope,
            wholeDatabase: false,
            async resolved =>
            {
                // One file, and the database Fisher's own tenancy holds for it: a runtime tenant's file has none, and building one would register the tenant.
                FisherDatabase database = resolved.File.FixedDatabase
                    ?? throw new FisherControlRefusedException(FisherWords.CorrectionNeedsAHeldFile(StudioLogValue.Cap(resolved.File.Identity) ?? string.Empty, resolved.StoreKey));

                await reach.RequireWholeFileAsync(resolved, capability, cancellationToken).ConfigureAwait(false);

                global::JasperFx.Events.IEventStore eventStore = FisherStoreRegistry.FindEventStore(resolved.Store, services)
                    ?? throw new FisherControlRefusedException(FisherWords.CorrectionNoEventStore(resolved.StoreKey));

                string user = await authorization.UserNameAsync().ConfigureAwait(false);
                logger.DaemonControlRequested(user, action, target, resolved.StoreKey, resolved.File.Identity);

                FisherHighWaterAdvance advance = await FisherProgressionService.AdvanceHighWaterMarkAsync(eventStore, database, cancellationToken).ConfigureAwait(false);

                gate.Record(
                    action,
                    target,
                    StudioActionOutcome.Succeeded,
                    FisherWords.HighWaterAdvanceOutcome(advance.Outcome.ToString(), advance.PreviousMark, advance.NewMark, advance.SkippedSequences),
                    capability,
                    scope);

                cache.InvalidatePrefix(CachePrefix(resolved));

                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task CorrectProgressionAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        const StudioCapability capability = StudioCapability.CorrectProgression;
        string action = FisherWords.CorrectProgressionAction;

        return GatedAsync(
            capability,
            action,
            TargetOf(scope),
            scope,
            wholeDatabase: false,
            async resolved =>
            {
                string target = TargetOf(scope);
                FisherTenancyKind kind = FisherTenancyReader.KindOf(resolved.Store);

                // Fisher corrects the files it already holds: a dynamic tenancy refreshes, and so registers, the tenants its source lists first, and a tenancy of the application's own is a mystery.
                if (kind is not (FisherTenancyKind.Single or FisherTenancyKind.Separate) || resolved.File.FixedDatabase is null)
                {
                    throw new FisherControlRefusedException(kind is FisherTenancyKind.Single or FisherTenancyKind.Separate
                        ? FisherWords.CorrectionNeedsAHeldFile(StudioLogValue.Cap(resolved.File.Identity) ?? string.Empty, resolved.StoreKey)
                        : FisherWords.CorrectionNeedsAKnownTenancy(resolved.StoreKey));
                }

                // One file: a store with one file corrects it whatever the tenant, and a tenant of a store with files of their own corrects the file Fisher picks for it, which is this one or the
                // write is refused (W-T). Without a tenant, on a store of several files, Fisher corrects every one of them, and the visitor must be allowed each.
                string? tenantId = kind == FisherTenancyKind.Separate ? resolved.TenantId : null;

                if (tenantId is not null && FisherWriteGate.WhichFile(resolved) is { } wrongFile)
                {
                    throw new FisherControlRefusedException(wrongFile);
                }

                string reaches;

                if (kind == FisherTenancyKind.Separate && tenantId is null)
                {
                    await reach.RequireEveryFileOfTheStoreAsync(resolved, capability, cancellationToken).ConfigureAwait(false);
                    target = StudioLogValue.Cap(resolved.StoreKey) ?? string.Empty;
                    reaches = FisherWords.CorrectionEveryFile(target);
                }
                else
                {
                    await reach.RequireWholeFileAsync(resolved, capability, cancellationToken).ConfigureAwait(false);
                    reaches = FisherWords.CorrectionOneFile(StudioLogValue.Cap(resolved.File.Identity) ?? string.Empty);
                }

                string user = await authorization.UserNameAsync().ConfigureAwait(false);
                logger.DaemonControlRequested(user, action, target, resolved.StoreKey, resolved.File.Identity);

                await FisherProgressionService.CorrectProgressionAsync(resolved.Store, tenantId, cancellationToken).ConfigureAwait(false);

                gate.Record(action, target, StudioActionOutcome.Succeeded, FisherWords.CorrectionOutcome(reaches), capability, scope);

                // A correction that reached every file leaves every file's cached reads stale.
                cache.InvalidatePrefix(StorePrefix(resolved));

                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<OrphanRemoval> RemoveOrphanedProgressionAsync(StudioScope scope, string rowName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(rowName);

        const StudioCapability capability = StudioCapability.CorrectProgression;
        string action = FisherWords.RemoveOrphanAction;

        // What the circuit named, until it has been found in the table: the audit dispatchers and the log wrappers cap it.
        string target = StudioLogValue.Cap(rowName) ?? string.Empty;

        // The question is asked of the file as a whole (store, file, no tenant), whatever tenant the URL named: a row is the file's bookkeeping, and its name is withheld from a visitor short of that.
        return await GatedAsync(
            capability,
            action,
            target,
            scope,
            wholeDatabase: true,
            async resolved =>
            {
                // One scope for every entry this removal leaves, a refusal or a failure (GatedAsync files a failure under the resolved scope too, for the same reason): the row is the file's, whatever tenant the URL named.
                StudioScope auditScope = resolved.Scope with { TenantId = null };
                string user = await authorization.UserNameAsync().ConfigureAwait(false);

                OrphanRemoval Refuse(string reason)
                {
                    logger.OrphanedProgressionRemovalRefused(user, rowName, resolved.StoreKey, resolved.File.Identity, reason);
                    gate.Record(action, target, StudioActionOutcome.Refused, reason, capability, auditScope);

                    return new OrphanRemoval(rowName, false, reason);
                }

                // A runtime tenant's file has no database the studio holds: resolving it would register the tenant.
                if (resolved.File.FixedDatabase is not { } database)
                {
                    return Refuse(FisherWords.OrphanRemovalNeedsAHeldFile(StudioLogValue.Cap(resolved.File.Identity) ?? string.Empty, target));
                }

                FisherProgressionRow? row = await ReadRowAsync(resolved, rowName, cancellationToken).ConfigureAwait(false);

                // Asked again at the call, over the row as the file holds it now: a row that is gone, or that a registered projection claims, is not removed.
                ProgressionRowClass? classified = row is null
                    ? null
                    : FisherProjectionModel.ClassifierFor(FisherProjectionModel.RegisteredProjectionsOf(resolved.Store), FisherProjectionModel.AsyncShardsOf(resolved.Store)).Classify(row.Name);

                if (row is null || classified is not { Kind: ProgressionRowKind.Orphan })
                {
                    return Refuse(OrphanWording.RemovalNoLongerOrphan);
                }

                if (classified.ReadByDaemon || FisherStoreText.Instance.OrphanRemovalCall(row.Name) is null)
                {
                    return Refuse(OrphanWording.RemovalNotOffered);
                }

                // Fisher's removal also deletes the parked identities and the slice-index rows of the projection version the name belongs to, for every tenant: for a row that names a registered projection at its
                // registered version that would empty what the running shards read, so it is refused whatever the visitor confirmed.
                if (FisherProjectionModel.RemovalReachesALiveProjection(classified))
                {
                    return Refuse(FisherWords.OrphanRemovalReachesAProjection(StudioLogValue.Cap(row.Name) ?? string.Empty, StudioLogValue.Cap(classified.Projection) ?? string.Empty));
                }

                // Past the re-check the name is the table's own, not the circuit's.
                string name = row.Name;
                string named = StudioLogValue.Cap(name) ?? string.Empty;

                logger.OrphanedProgressionRemovalRequested(user, name, resolved.StoreKey, resolved.File.Identity);

                // Fisher's call returns nothing, so it cannot say that it removed a row, and the window between the re-check and the call is one read away: a row that has gone since is said to have
                // been gone rather than removed.
                if (await ReadRowAsync(resolved, name, cancellationToken).ConfigureAwait(false) is null)
                {
                    string gone = OrphanWording.RemovalAlreadyGone(FisherStoreText.Instance, name);
                    logger.OrphanedProgressionRemovalRefused(user, name, resolved.StoreKey, resolved.File.Identity, gone);
                    gate.Record(action, named, StudioActionOutcome.Failed, gone, capability, auditScope);
                    cache.InvalidatePrefix(CachePrefix(resolved));

                    return new OrphanRemoval(name, false, gone);
                }

                await FisherProgressionService.RemoveRowAsync(database, name, cancellationToken).ConfigureAwait(false);

                // And what the call did, read back: a row still there after a call that did not throw is not "removed".
                if (await ReadRowAsync(resolved, name, cancellationToken).ConfigureAwait(false) is not null)
                {
                    cache.InvalidatePrefix(CachePrefix(resolved));

                    throw new FisherControlFailedException(FisherWords.OrphanStillThere);
                }

                gate.Record(action, named, StudioActionOutcome.Succeeded, FisherWords.OrphanRemoved, capability, auditScope);

                // The file's own bookkeeping changed, for every tenant's view of it.
                cache.InvalidatePrefix(CachePrefix(resolved));

                return new OrphanRemoval(name, true, FisherWords.OrphanRemovedMessage(named));
            },
            cancellationToken,
            failuresFiledUnderTheResolvedScope: true).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------------------------------------
    // The common shape of a write
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// One gated write: the capability, both policies and the scope resolved with the capability named, then <paramref name="work" />. <b>Every refusal of <see cref="FisherWriteGate.AuthorizeAsync" />
    /// is audited there</b> - a capability that is off, a policy that says no, a file that is not there, a store that will not build - and propagates as it was thrown: one refusal is one ring entry, so
    /// none is caught here. What <paramref name="work" /> then refuses or fails at is audited here and rethrown.
    /// </summary>
    private async Task<T> GatedAsync<T>(
        StudioCapability capability,
        string action,
        string target,
        StudioScope scope,
        bool wholeDatabase,
        Func<FisherResolvedScope, Task<T>> work,
        CancellationToken cancellationToken,
        bool failuresFiledUnderTheResolvedScope = false)
    {
        FisherResolvedScope resolved = await gate.AuthorizeAsync(capability, scope, action, target, wholeDatabase, cancellationToken).ConfigureAwait(false);

        try
        {
            return await work(resolved).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException denied)
        {
            // A reach the work asked after the gate: the scope the refusal names, not the one that was asked for, so the entry says which file the visitor could not reach.
            audit.RecordScopeDenied(denied.Scope, authorization.PolicyFor(capability.ToString()) ?? "(none configured)", action, target, capability);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A control the studio's own precondition refused (FisherControlRefusedException, or a projection name the store does not have) is refused; the rest ran, or was attempted, and failed.
            gate.Record(action, target, (exception is FisherControlRefusedException or IStudioRefusal) ? StudioActionOutcome.Refused : StudioActionOutcome.Failed, OutcomeOf(exception), capability, failuresFiledUnderTheResolvedScope ? resolved.Scope with { TenantId = null } : scope);
            throw;
        }
    }

    /// <summary>The audit outcome of a failure: the studio's own sentence where it is one, and otherwise the type of the failure, never its words.</summary>
    private static string OutcomeOf(Exception exception) =>
        exception is FisherControlRefusedException or FisherControlFailedException or StudioDaemonNotHostedException or KeyNotFoundException or StudioOperationRefusedException
            ? StudioLogValue.CapText(exception.Message) ?? string.Empty
            : FisherWords.ControlFailed(exception.GetType().Name);

    private static string TargetOf(StudioScope scope) =>
        scope.TenantId is { Length: > 0 } || scope.DatabaseId is { Length: > 0 }
            ? StudioLogValue.Cap(scope.DatabaseId) ?? "(default database)"
            : StudioLogValue.Cap(scope.StoreKey) ?? "(default store)";

    /// <summary>The daemon of a hosting that has one; otherwise the refusal that explains why it has none.</summary>
    private static IProjectionDaemon DaemonOf(FisherDaemonHosting hosting) =>
        hosting.TryGetDaemon(out IProjectionDaemon? daemon) ? daemon : throw new StudioDaemonNotHostedException(hosting.Explanation);

    /// <summary>One daemon control: the capability, the whole file, the daemon, the call, and the audit entry either way.</summary>
    private Task<bool> ControlAsync(
        StudioScope scope,
        StudioCapability capability,
        string action,
        string target,
        Func<IProjectionDaemon, CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return GatedAsync(
            capability,
            action,
            target,
            scope,
            wholeDatabase: false,
            async resolved =>
            {
                await reach.RequireWholeFileAsync(resolved, capability, cancellationToken).ConfigureAwait(false);

                // Only a hosted daemon is asked: an externally managed store, a coordinator with none for this file and no coordinator at all are each refused with their own explanation.
                IProjectionDaemon daemon = DaemonOf(await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false));

                string user = await authorization.UserNameAsync().ConfigureAwait(false);
                logger.DaemonControlRequested(user, action, target, resolved.StoreKey, resolved.File.Identity);

                await operation(daemon, cancellationToken).ConfigureAwait(false);

                gate.Record(action, target, StudioActionOutcome.Succeeded, FisherWords.ControlDone, capability, scope);
                cache.InvalidatePrefix(CachePrefix(resolved));

                return true;
            },
            cancellationToken);
    }

    /// <summary>
    /// One per-agent control: everything <see cref="ControlAsync" /> does, plus the check that makes the control mean what it says. A refusal is not a capability denial: it is audited as an action
    /// that did not succeed, carrying the reason, and returned as a value for the page to show beside a disabled button.
    /// </summary>
    private Task<DaemonControlResult> AgentControlAsync(
        StudioScope scope,
        string action,
        string target,
        Func<IProjectionDaemon, FisherResolvedScope, CancellationToken, Task<string?>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        const StudioCapability capability = StudioCapability.ControlDaemon;

        return GatedAsync(
            capability,
            action,
            target,
            scope,
            wholeDatabase: false,
            async resolved =>
            {
                // What this one agent processes: every tenant's events in the file, because Fisher numbers its events store-wide and runs one agent a shard.
                await reach.RequireWholeFileAsync(resolved, capability, cancellationToken).ConfigureAwait(false);

                FisherDaemonHosting hosting = await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false);

                if (hosting.State == DaemonHostingState.ExternallyManaged)
                {
                    // Refused as a value to the page: nothing was changed, and the system that runs these projections is the one that starts and stops them. A state of the hosting, not a rule of the studio's: failed.
                    gate.Record(action, target, StudioActionOutcome.Failed, hosting.Explanation, capability, scope);
                    return DaemonControlResult.Refused(hosting.Explanation);
                }

                IProjectionDaemon daemon = DaemonOf(hosting);

                // A coordinator with a leadership loop starts every agent missing from the daemon's table, so a stop is undone within a poll: it is what the pause is for. Fisher's own has no loop, and its
                // Start and Stop mean what they say without one.
                if (hosting.Coordination != DaemonCoordination.Explicit && controlState.Find(resolved.StoreKey) is null)
                {
                    string reason = DaemonControlMessages.AgentControlNeedsPause(
                        TimeSpan.FromMilliseconds(FisherDaemonAccessor.Read(() => resolved.Store.Options.Projections.LeadershipPollingTime, DaemonDefaults.LeadershipPollingMilliseconds)),
                        FisherDaemonAccessor.Read(() => resolved.Store.Options.Projections.AgentPauseTime, TimeSpan.FromMilliseconds(DaemonDefaults.AgentPauseMilliseconds)));

                    gate.Record(action, target, StudioActionOutcome.Refused, reason, capability, scope);
                    return DaemonControlResult.Refused(reason);
                }

                string user = await authorization.UserNameAsync().ConfigureAwait(false);
                logger.DaemonControlRequested(user, action, target, resolved.StoreKey, resolved.File.Identity);

                // A control the daemon did not do is not done: shown as a hint rather than a success, and audited with the daemon's reason as failed - the daemon was called, so it is never refused.
                string? declined;

                try
                {
                    declined = await operation(daemon, resolved, cancellationToken).ConfigureAwait(false);
                }
                catch (StudioRefusedException refused)
                {
                    // The studio's own rule refused the name before the daemon was called: refused, and still a value to the page.
                    gate.Record(action, target, StudioActionOutcome.Refused, StudioLogValue.CapText(refused.Message) ?? string.Empty, capability, scope);

                    return DaemonControlResult.Refused(refused.Message);
                }

                if (declined is { } refusal)
                {
                    gate.Record(action, target, StudioActionOutcome.Failed, StudioLogValue.CapText(refusal) ?? string.Empty, capability, scope);
                    cache.InvalidatePrefix(CachePrefix(resolved));

                    return DaemonControlResult.Refused(refusal);
                }

                gate.Record(action, target, StudioActionOutcome.Succeeded, FisherWords.ControlDone, capability, scope);
                cache.InvalidatePrefix(CachePrefix(resolved));

                return DaemonControlResult.Done;
            },
            cancellationToken);
    }

    /// <summary>
    /// One coordinator control - a pause or a resume - gated, audited and recorded like the daemon controls, but aimed at the store rather than at one file: a pause stops the daemons of every file the
    /// coordinator holds, so the policies are asked for every file of the store before anything is touched, and the first refusal is a scope denial.
    /// </summary>
    private Task<bool> CoordinatorControlAsync(
        StudioScope scope,
        string action,
        string outcome,
        Func<IProjectionCoordinator, FisherResolvedScope, string, Task> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        const StudioCapability capability = StudioCapability.ControlDaemon;
        string target = StudioLogValue.Cap(scope.StoreKey is { Length: > 0 } key ? key : "(default store)") ?? string.Empty;

        return GatedAsync(
            capability,
            action,
            target,
            scope,
            wholeDatabase: false,
            async resolved =>
            {
                await reach.RequireEveryFileOfTheStoreAsync(resolved, capability, cancellationToken).ConfigureAwait(false);

                // The accessor's answer, and not a second opinion formed here: an externally managed store's pause belongs to the system that runs its projections, and a store with no coordinator has
                // nothing to pause.
                FisherDaemonHosting hosting = await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false);

                // Only a daemon hosted here, as the page enables these two controls and as the kit's other module requires: a coordinator the host has not started has no daemons yet, and Fisher's resume
                // of it builds and starts every one - the studio would have started the host's daemons itself.
                if (hosting.State != DaemonHostingState.Hosted || hosting.Coordinator is not { } coordinator)
                {
                    throw new StudioDaemonNotHostedException(hosting.Explanation);
                }

                string user = await authorization.UserNameAsync().ConfigureAwait(false);
                logger.DaemonControlRequested(user, action, target, resolved.StoreKey, resolved.File.Identity);

                await operation(coordinator, resolved, user).ConfigureAwait(false);

                gate.Record(action, target, StudioActionOutcome.Succeeded, outcome, capability, scope);

                // A coordinator control reaches every file of the store, so every one's cached reads go.
                cache.InvalidatePrefix(StorePrefix(resolved));

                return true;
            },
            cancellationToken);
    }

    // ------------------------------------------------------------------------------------------------
    // Starting, stopping, rebuilding
    // ------------------------------------------------------------------------------------------------

    private async Task<string?> StartAgentCheckedAsync(IProjectionDaemon daemon, FisherResolvedScope resolved, string shardName, CancellationToken cancellationToken)
    {
        IReadOnlyList<ShardName> targets = StartTargetsOf(resolved.Store, shardName);
        string shown = StudioLogValue.Cap(shardName) ?? string.Empty;

        if (targets.Count == 0)
        {
            // The studio's own rule, before the daemon is called: refused (and still a value to the page: the control catches it). Not one of the registered shards by name, and never handed to the daemon's string overload, which returns without starting anything during a rebuild and would be audited as a start.
            throw new StudioRefusedException(FisherWords.StartNotRegistered(shown));
        }

        List<string> refusals = [];

        foreach (ShardName target in targets)
        {
            if (await StartOneAsync(daemon, resolved, target, cancellationToken).ConfigureAwait(false) is { } refusal)
            {
                refusals.Add(refusal);
            }
        }

        return refusals.Count == 0 ? null : string.Join(" ", refusals);
    }

    private async Task<string?> StartOneAsync(IProjectionDaemon daemon, FisherResolvedScope resolved, ShardName target, CancellationToken cancellationToken)
    {
        string storeKey = resolved.StoreKey;
        string databaseId = resolved.File.Identity;

        // A start the daemon would make a no-op of - its agent is running already, and the daemon's start is idempotent - is said so rather than audited as a start.
        if (RunsAgentNow(daemon, target.Identity))
        {
            return DaemonTopologyWording.AlreadyRunning(target.Identity);
        }

        if (operations.RunningFor(storeKey, databaseId).FirstOrDefault(x =>
                string.Equals(x.Kind, "Rebuild", StringComparison.Ordinal) && string.Equals(x.Target, target.Name, StringComparison.OrdinalIgnoreCase)) is { } rebuild)
        {
            return RefuseStart(storeKey, databaseId, target, RebuildingReason, true, FisherWords.StartRefusedRebuildingByStudio(StudioLogValue.Cap(target.Identity) ?? string.Empty, StudioLogValue.Cap(target.Name) ?? string.Empty, rebuild.Id));
        }

        if (DaemonLightUp.IsRebuilding(daemon, target))
        {
            return RefuseStart(storeKey, databaseId, target, RebuildingReason, true, FisherWords.StartRefusedRebuildingByDaemon(StudioLogValue.Cap(target.Identity) ?? string.Empty));
        }

        ISubscriptionAgent agent;

        try
        {
            agent = await FisherProjectionControl.StartAsync(daemon, target, cancellationToken).ConfigureAwait(false);
        }
        catch (ShardStartException exception)
        {
            ShardStartRefusal refusal = DaemonLightUp.Describe(exception);

            return RefuseStart(storeKey, databaseId, target, refusal.Reason, refusal.IsTransient, FisherWords.StartDaemonRefused(StudioLogValue.Cap(target.Identity) ?? string.Empty, DaemonLightUp.Explain(refusal)));
        }

        AgentStatus status = FisherDaemonAccessor.Read(() => agent.Status, AgentStatus.Stopped);

        if (status != AgentStatus.Running)
        {
            ShardFailure? failure = FisherDaemonAccessor.Read(() => agent.Failure, null);

            return RefuseStart(
                storeKey,
                databaseId,
                target,
                status == AgentStatus.Paused ? AgentPausedReason : null,
                false,
                FisherWords.StartAgentNotRunning(
                    StudioLogValue.Cap(target.Identity) ?? string.Empty,
                    status.ToString(),
                    failure is { Message.Length: > 0 } ? failure.Category + ": " + failure.Message : string.Empty));
        }

        controlState.ClearStartRefusal(storeKey, databaseId, target.Identity);
        return null;
    }

    private string RefuseStart(string storeKey, string databaseId, ShardName target, string? reason, bool? transient, string message)
    {
        controlState.RecordStartRefusal(new StudioStartRefusal(storeKey, databaseId, target.Identity, reason, transient, message, DateTimeOffset.UtcNow));

        return message;
    }

    private const string RebuildingReason = "Rebuilding";

    private const string AgentPausedReason = "AgentPaused";

    /// <summary>The registered async shards a name asks for: one by its exact identity, or every shard of a projection by its bare name.</summary>
    private static IReadOnlyList<ShardName> StartTargetsOf(IDocumentStore store, string shardName)
    {
        IReadOnlyList<ShardName> registered = [.. FisherProjectionModel.AsyncShardsOf(store).Select(static x => x.Name)];

        return shardName.Contains(':', StringComparison.Ordinal)
            ? [.. registered.Where(x => string.Equals(x.Identity, shardName, StringComparison.Ordinal))]
            : [.. registered.Where(x => string.Equals(x.Name, shardName, StringComparison.OrdinalIgnoreCase))];
    }

    internal static bool RunsAgent(IProjectionDaemon daemon, string shardName) =>
        FisherDaemonAccessor.AgentsOf(daemon).Any(x => string.Equals(x.Name.Identity, shardName, StringComparison.OrdinalIgnoreCase));

    internal static bool RunsAgentNow(IProjectionDaemon daemon, string shardName) =>
        FisherDaemonAccessor.AgentsOf(daemon).Any(x => string.Equals(x.Name.Identity, shardName, StringComparison.OrdinalIgnoreCase) && x.Status == AgentStatus.Running);

    /// <summary>The refusal for a rebuild the daemon says is running and the studio did not start, or <see langword="null" />.</summary>
    private string? RebuildRefusal(IProjectionDaemon daemon, FisherResolvedScope resolved, ISubscriptionSource source)
    {
        bool studioRebuilding = operations.RunningFor(resolved.StoreKey, resolved.File.Identity)
            .Any(x => string.Equals(x.Kind, "Rebuild", StringComparison.Ordinal) && string.Equals(x.Target, source.Name, StringComparison.OrdinalIgnoreCase));

        bool daemonRebuilding = FisherProjectionModel.ShardIdentities(source)
            .Any(identity => ShardName.TryParse(identity, out ShardName? shard) && shard is not null && DaemonLightUp.IsRebuilding(daemon, shard));

        return studioRebuilding || !daemonRebuilding ? null : FisherWords.RebuildAlreadyRunningElsewhere(StudioLogValue.Cap(source.Name) ?? string.Empty);
    }

    /// <summary>
    /// A rebuild, and its result line. The studio always names its own per-shard budget (<see cref="FisherProjectionControl.RebuildAsync" />). Fisher's coordinator has no loop to start the shards a
    /// rebuild stopped, so the result line says to start them from the Start buttons.
    /// </summary>
    internal static async Task<string?> RebuildAndReportAsync(IProjectionDaemon daemon, string projectionName, TimeSpan shardTimeout, bool explicitCoordination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(daemon);

        string notHandedBack = FisherWords.RebuildNotHandedBack(projectionName);

        try
        {
            await FisherProjectionControl.RebuildAsync(daemon, projectionName, shardTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException cancelled)
        {
            throw new StudioOperationCancelledException("Cancelled." + notHandedBack, cancelled);
        }
        catch (Exception failure)
        {
            // A separator between the failure and the sentence after it, whatever punctuation the failure ended with.
            throw new InvalidOperationException(failure.Message.TrimEnd().TrimEnd('.', ':', ';') + "." + notHandedBack, failure);
        }

        // The daemon returns without an error when the token is cancelled mid-rebuild, leaving the replay partial: that is a cancelled operation, not a completed one.
        if (cancellationToken.IsCancellationRequested)
        {
            throw new StudioOperationCancelledException("Cancelled." + notHandedBack);
        }

        return explicitCoordination ? FisherWords.RebuildCompletedNoLoop(projectionName) : null;
    }

    private async Task<FisherProgressionRow?> ReadRowAsync(FisherResolvedScope resolved, string rowName, CancellationToken cancellationToken)
    {
        List<FisherProgressionRow> rows = await reads
            .ReadAsync(
                resolved,
                (connection, schema) =>
                    FisherProgressionQueries.BuildRow(schema, rowName) is { } statement
                        ? FisherReads.Rows(connection, statement, FisherProgressionQueries.Read)
                        : [],
                cancellationToken)
            .ConfigureAwait(false);

        return rows.FirstOrDefault();
    }
}
