using Fisher.Storage;

using JasperFx.MultiTenancy;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services.Schema;
using DataStudio.StoreKit.Services.Documents;
using DataStudio.StoreKit.Services.Events;

using FisherSessionFactory = JasperFx.Events.IEventStore<global::Fisher.IDocumentSession, global::Fisher.IQuerySession>;
using StreamState = DataStudio.StoreKit.Services.Events.StreamState;
using DataStudio.Services;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// The two writes of <see cref="IEventDataService" /> a Fisher store offers: archiving a stream and compacting one (P402-8), each through Fisher's own API on a session pinned to the file the studio
/// resolved (<see cref="FisherEventWriter" />), and never through a statement of the studio's.
/// </summary>
/// <remarks>
/// <para>
/// <b>The order of both</b> is the write gate's: the capability, the store policy and the write policy, the scope resolved with the capability named, then rule W-T (the file Fisher will pick is the file
/// resolved), the studio's own read of the stream in the scope, and only then Fisher. A refusal past the gate is audited once, as a failure, with the studio's own sentence; so is anything Fisher threw.
/// </para>
/// <para>
/// <b>What the audit records</b> is what was read back from <c>fi_streams</c> after the save, not that nothing threw. There is no un-archive (O4), and an archived stream is not compacted from here (the
/// kit's rule, O10), although Fisher would compact it.
/// </para>
/// </remarks>
internal sealed partial class FisherEventDataService
{
    /// <summary>The action name the audit ring records an archive under.</summary>
    internal const string ArchiveStreamAction = "Archive stream";

    /// <summary>The action name the audit ring records a compaction under.</summary>
    internal const string CompactStreamAction = "Compact stream";

    /// <inheritdoc />
    public async Task ArchiveStreamAsync(StudioScope scope, string streamId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        const StudioCapability capability = StudioCapability.ArchiveStreams;
        string target = StudioLogValue.Cap(streamId) ?? string.Empty;
        FisherResolvedScope resolved = await gate.AuthorizeAsync(capability, scope, ArchiveStreamAction, target, cancellationToken: cancellationToken).ConfigureAwait(false);

        await AuditedAsync(ArchiveStreamAction, target, capability, scope, async () =>
        {
            string outcome = await ArchiveCoreAsync(resolved, streamId ?? string.Empty, cancellationToken).ConfigureAwait(false);

            return outcome;
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> CompactStreamAsync(StudioScope scope, string streamId, string confirmation, long expectedVersion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        const StudioCapability capability = StudioCapability.CompactStreams;
        string target = StudioLogValue.Cap(streamId) ?? string.Empty;
        FisherResolvedScope resolved = await gate.AuthorizeAsync(capability, scope, CompactStreamAction, target, cancellationToken: cancellationToken).ConfigureAwait(false);

        return await AuditedAsync(CompactStreamAction, target, capability, scope, () => CompactCoreAsync(resolved, streamId ?? string.Empty, confirmation, expectedVersion, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>Runs an operation and records one audit entry for it, on success and on failure.</summary>
    private async Task<string> AuditedAsync(string action, string target, StudioCapability capability, StudioScope scope, Func<Task<string>> operation)
    {
        string outcome;

        try
        {
            outcome = await operation().ConfigureAwait(false);
        }
        catch (EventWriteRefused refused)
        {
            gate.Record(action, target, StudioActionOutcome.Refused, WriteAuditText.Sanitize(refused.AuditText), capability, scope);
            throw;
        }
        catch (EventWriteFailed failed)
        {
            // The store was called, or read and could not answer: the studio's own sentence, recorded as a failure, never as a refusal.
            gate.Record(action, target, StudioActionOutcome.Failed, WriteAuditText.Sanitize(failed.AuditText), capability, scope);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            gate.Record(action, target, StudioActionOutcome.Failed, WriteAuditText.Sanitize(exception.GetType().Name + ": " + exception.Message), capability, scope);
            throw;
        }

        gate.Record(action, target, StudioActionOutcome.Succeeded, WriteAuditText.Sanitize(outcome), capability, scope);

        return outcome;
    }

    // ---- archive ----

    private async Task<string> ArchiveCoreAsync(FisherResolvedScope resolved, string streamId, CancellationToken cancellationToken)
    {
        // Rule W-T: the file the session is pinned to is the one the visitor's scope resolved, and that file is the one Fisher keeps this tenant in.
        RefuseUnlessTheFileIsRight(resolved);

        if (ParseStreamId(resolved, streamId) is not { } id)
        {
            throw new EventWriteRefused(FisherWords.NotAStreamId);
        }

        // One tenant or none: a conjoined event store's session always runs as exactly one tenant, and "all tenants" would archive the default tenant's stream of this id, or nothing.
        if (resolved.TenantId is null && resolved.Store.Options.Events.TenancyStyle == TenancyStyle.Conjoined)
        {
            throw new EventWriteRefused(StreamCompactionRules.WriteNeedsTenant("an archive", null));
        }

        // The stream, proved to be in this scope before anything is written: Fisher reports nothing for a stream that is not there, and a missing stream must never be audited as archived.
        StreamState stream = await GetStreamAsync(resolved.Scope, streamId, cancellationToken).ConfigureAwait(false);
        RefuseUnlessTheStreamIsHere(stream);

        string shown = StudioLogValue.Cap(stream.Id) ?? string.Empty;

        if (stream.IsArchived)
        {
            // The stream's own state, read from the file: a conflict with the data's state, so a failure.
            throw new EventWriteFailed(FisherWords.ArchiveAlreadyArchived(shown));
        }

        (FisherDatabase database, FisherSessionFactory factory) = SessionTarget(resolved);

        await FisherEventWriter.ArchiveAsync(factory, database, resolved.TenantId, id, cancellationToken).ConfigureAwait(false);

        // What was found, not what was asked: the save returned, and the flag is what says the stream is archived.
        StreamState after;

        try
        {
            after = await GetStreamAsync(resolved.Scope, streamId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new EventWriteFailed(FisherWords.ArchiveNotConfirmed(shown), FisherWords.ArchiveNotConfirmed(shown) + " (" + exception.GetType().Name + ")");
        }

        if (after is not { Exists: true, IsArchived: true })
        {
            // After Fisher's archive was called: the store was called, so a failure and never a refusal.
            throw new EventWriteFailed(FisherWords.ArchiveNotConfirmed(shown));
        }

        return FisherWords.ArchiveOutcome;
    }

    // ---- compaction ----

    private async Task<string> CompactCoreAsync(FisherResolvedScope resolved, string streamId, string confirmation, long expectedVersion, CancellationToken cancellationToken)
    {
        RefuseUnlessTheFileIsRight(resolved);

        if (ParseStreamId(resolved, streamId) is not { } id)
        {
            throw new EventWriteRefused(FisherWords.NotAStreamId);
        }

        // The id Fisher's stream fetch would read as "no filter" is refused before anything is read: the plan refuses it too, but this is the service and the page's plan is not evidence.
        if (StreamCompactionRules.IsWholeLogId(id))
        {
            throw new EventWriteRefused(StreamCompactionRules.Explain(FisherStoreText.Instance, CompactionUnavailableReason.EmptyStreamId));
        }

        // 1. The stream, read again here rather than trusted from the page, in the scope.
        StreamState stream = await GetStreamAsync(resolved.Scope, streamId, cancellationToken).ConfigureAwait(false);
        RefuseUnlessTheStreamIsHere(stream);

        (CompactionPlan plan, CompactionAggregate? aggregate) = FisherCompactionAggregates.Assess(resolved.Store, resolved.TenantId, stream);

        if (plan.Error is { } error)
        {
            // A stream id two tenants hold is the studio's own rule (choose a tenant), checked before anything is written; any other error is a read that failed.
            throw error.NeedsTenant ? new EventWriteRefused(error.Display) : new EventWriteFailed(error.Display);
        }

        if (!plan.IsOffered || aggregate is null)
        {
            string explanation = plan.Explanation ?? StreamCompactionRules.Explain(FisherStoreText.Instance, plan.Reason);

            // An archived stream is the data's state, which the action does not apply to as it now stands: a failure. Every other reason is the studio's own rule: a refusal.
            throw plan.Reason == CompactionUnavailableReason.Archived ? new EventWriteFailed(explanation) : new EventWriteRefused(explanation);
        }

        // 2. One tenant or none.
        if (plan.NeedsTenant)
        {
            throw new EventWriteRefused(StreamCompactionRules.TenantRequired(plan.StreamTenantId));
        }

        // 3. What the visitor typed, against the stream's id as the file holds it.
        if (!StreamCompactionRules.ConfirmationMatches(confirmation, stream.Id))
        {
            throw new EventWriteRefused(StreamCompactionRules.ConfirmationMismatch);
        }

        // 3b. What runs is bounded by what the dialog described: an event appended since stays after the snapshot. A version below 1 is input no dialog sends: the studio's own rule, refused.
        if (StreamCompactionRules.VersionBelowOneProblem(expectedVersion, stream) is { } belowOne)
        {
            throw new EventWriteRefused(belowOne);
        }

        if (StreamCompactionRules.CutoffProblem(expectedVersion, stream) is { } cutoff)
        {
            // A version the stream has not reached, or one an earlier compaction already folded, is the stream's state as it now stands, not a rule of the studio's: a failure, as in every event-store module (docs/maintainers/authorization.md).
            throw new EventWriteFailed(cutoff);
        }

        (FisherDatabase database, FisherSessionFactory factory) = SessionTarget(resolved);

        // 4. Past the confirmation, on a token of this operation's own: a closed tab or a dropped circuit is not a decision to abandon something somebody typed a stream id to start.
        try
        {
            await FisherEventWriter.CompactAsync(factory, database, resolved.TenantId, aggregate.Type, id, expectedVersion, CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception) when (exception.Message.StartsWith("Cannot compact stream", StringComparison.Ordinal))
        {
            // Fisher's own guard, after Fisher's compaction was called: an async projection or subscription has not processed the events that would be folded. Its words name the stream and the
            // shards, and are shown bounded. The store was called, so it is a failure and never a refusal.
            throw new EventWriteFailed(
                FisherWords.CompactionRefusedByFisher(WriteAuditText.Sanitize(StudioLogValue.CapText(exception.Message), 600)),
                FisherWords.CompactionRefusedByFisherAudit(exception.GetType().Name));
        }

        // 5. The truth, read back: whether this save moved the watermark is what says it compacted, and the watermark says through which version.
        StreamState after;

        try
        {
            after = await GetStreamAsync(resolved.Scope, streamId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new StreamCompactionUnconfirmedException(
                StreamCompactionRules.Unconfirmed(FisherWords.CompactionReadBackFailed(exception.GetType().Name)), exception);
        }

        (CompactionVerdict verdict, string outcome) = StreamCompactionRules.Verify(
            FisherStoreText.Instance, expectedVersion, stream.CompactedVersion, after, aggregate.Name, plan.StreamTenantId, plan.SkippedEventsStay);

        // 6. Why nothing moved: a stream whose events fold to no aggregate is left alone by Fisher, which is not a failure.
        CompactionFold? fold = null;

        if (verdict == CompactionVerdict.NothingCompacted && !after.IsArchived)
        {
            fold = await Aggregates.CheckCompactionFoldAsync(resolved.Scope, after, expectedVersion, CancellationToken.None).ConfigureAwait(false);
        }

        (verdict, outcome) = StreamCompactionRules.Reconcile(FisherStoreText.Instance, verdict, outcome, fold, aggregate.Name, expectedVersion);

        return verdict switch
        {
            CompactionVerdict.Compacted => outcome,
            CompactionVerdict.LeftAlone => outcome,
            CompactionVerdict.Unconfirmed => throw new StreamCompactionUnconfirmedException(outcome),
            _ => throw new EventWriteFailed(outcome),
        };
    }

    // ---- what both share ----

    private static void RefuseUnlessTheFileIsRight(FisherResolvedScope resolved)
    {
        if (FisherWriteGate.WhichFile(resolved) is { } sentence)
        {
            throw new EventWriteRefused(sentence);
        }
    }

    private static void RefuseUnlessTheStreamIsHere(StreamState stream)
    {
        if (stream.Error is { } error)
        {
            // As above: a stream id two tenants hold asks for a tenant (a rule, refused); any other error is a read that failed.
            throw error.NeedsTenant ? new EventWriteRefused(error.Display) : new EventWriteFailed(error.Display);
        }

        if (!stream.Exists)
        {
            throw new EventWriteRefused(StreamCompactionRules.StreamNotInScopeMessage);
        }
    }

    /// <summary>The database a session is pinned to and the factory that opens it, or a refusal in the studio's words.</summary>
    private (FisherDatabase Database, FisherSessionFactory Factory) SessionTarget(FisherResolvedScope resolved)
    {
        (FisherDatabase? database, string? refusal) = FisherSchemaApplier.Find(resolved.Store, resolved.File);

        if (database is null)
        {
            throw new EventWriteRefused(refusal ?? FisherWords.SchemaNoFisherDatabase(resolved.File.FileName));
        }

        FisherSessionFactory? factory = FisherEventWriter.Factory(FisherStoreRegistry.FindEventStore(resolved.Store, services), resolved.Store);

        return factory is null ? throw new EventWriteRefused(FisherWords.EventWriteNoSessionFactory(resolved.StoreKey)) : (database, factory);
    }

    /// <summary>
    /// A failure in the studio's own words, which is what the page shows and the audit records: the store was called, or read, and what came back is not a compaction or a stream. Never a refusal.
    /// </summary>
    private sealed class EventWriteFailed : InvalidOperationException
    {
        public EventWriteFailed(string message, string? audit = null) : base(message) => AuditText = audit ?? message;

        /// <summary>What the audit says: the message, unless the message carries words the log should not.</summary>
        public string AuditText { get; }
    }

    /// <summary>A refusal in the studio's own words, before anything ran, which is what the page shows and the audit records.</summary>
    private sealed class EventWriteRefused : InvalidOperationException
    {
        public EventWriteRefused(string message, string? audit = null) : base(message) => AuditText = audit ?? message;

        /// <summary>What the audit says: the message, unless the message carries words the log should not.</summary>
        public string AuditText { get; }
    }
}
