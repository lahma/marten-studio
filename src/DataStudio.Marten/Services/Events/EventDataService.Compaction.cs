using JasperFx.MultiTenancy;

using Marten;
using Marten.Storage;

using DataStudio.Marten.Internal.Sql;

using Npgsql;
using DataStudio.Database.Services;
using DataStudio.Services;

namespace DataStudio.Marten.Services.Events;

// F3: stream compaction. In a file of its own so the event service's 1,700 lines are not one more feature
// longer; the class's documentation is EventDataService.cs's.
internal sealed partial class EventDataService
{
    /// <summary>The action name the audit ring records a compaction under.</summary>
    internal const string CompactStreamAction = "Compact stream";

    /// <summary>
    /// What a compaction cancelled from inside after its save began says, before the cancellation's own words: it is one
    /// transaction, so it either committed whole or rolled back - and which, only the stream can say.
    /// </summary>
    internal const string CompactionCancelledInside =
        "The compaction was cancelled from inside Marten after its save had begun. It is one transaction, so it either "
        + "committed whole or rolled back; reload the stream to see which: ";

    /// <inheritdoc />
    public async Task<CompactionPlan> DescribeCompactionAsync(
        StudioScope scope,
        StreamState stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            // The scope is still resolved - the store policy is asked, and the options are this store's - but
            // the stream is the one the page has just read through GetStreamAsync, the same tenant-scoped
            // mt_streams read, rather than a second read of the same row. Never Marten's
            // FetchStreamStateAsync, which opens with EnsureStorageExistsAsync and resolves the type through
            // the cache CompactionAggregates explains the studio must not write to. Nothing here is trusted
            // by the write: CompactStreamAsync reads the stream again.
            ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return Assess(resolved, stream).Plan;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return CompactionPlan.Failed(stream.Id, Describe(scope, exception, "describe the stream's compaction"));
        }
    }

    /// <inheritdoc />
    public async Task<CompactionFold> CheckCompactionFoldAsync(
        StudioScope scope,
        StreamState stream,
        long version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            // Gated as time travel is: the scope is resolved (the store policy is asked) and nothing more. The fold reads
            // events the visitor may already read on this very page, and the answer is a boolean about them.
            ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            (CompactionPlan plan, CompactionAggregate? aggregate) = Assess(resolved, stream);

            if (aggregate is null)
            {
                return CompactionFold.NotChecked(version, plan.Explanation ?? "the stream is not offered for compaction");
            }

            IdParseResult parsed = ParseStreamIdFor(resolved, stream.Id);

            if (!parsed.Success || StreamCompactionRules.IsWholeLogId(parsed.Value))
            {
                return CompactionFold.NotChecked(version, "the stream's id cannot be addressed");
            }

            return await FoldThroughAsync(resolved, aggregate, parsed.Value!, version, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return CompactionFold.NotChecked(version, Describe(scope, exception, "fold the stream before compacting it").Display);
        }
    }

    /// <summary>
    /// Folds one stream through <paramref name="version" /> as Marten's compaction does first - the stream's events up to
    /// that version, folded by the registered aggregation - and says whether anything came out.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The sanctioned fold, on the studio's own read.</b> The events come from <see cref="ReadReplayEventsAsync" /> (the
    /// studio's SQL and Marten's own selector, never <c>session.Events</c>) and are folded by
    /// <see cref="IAggregateFolder.FoldAsync" /> - the path time travel and the stepper use - so nothing here ensures
    /// storage (hard rule 14). The read is time travel's, with its limits: the command timeout, and here the whole call
    /// under <see cref="MartenOptions.QueryTimeout" /> as the stepper's is.
    /// </para>
    /// <para>
    /// <b>Never an error.</b> A stream the studio cannot read the way Marten would, one that takes longer than the budget, or
    /// a projection that throws is <see cref="CompactionFoldOutcome.NotChecked" />, because the caller already has an answer
    /// without it (the dialog goes on to offer the compaction; the service reports the outcome from <c>mt_streams</c>). Only
    /// the caller's own cancellation is let through. The reason names no data: a Postgres message, or the exception's type.
    /// </para>
    /// <para>
    /// <b>Which host.</b> The pre-click fold is a page read (<see cref="ConnectionUsage.Read" />). The one after a save runs
    /// on <see cref="ConnectionUsage.ReadWrite" />, the host the write ran on, so a lagging standby cannot make the
    /// LeftAlone or failure classification describe events the primary has already changed.
    /// </para>
    /// <para>
    /// One difference from Marten, inherited from the replay: on a store whose events are not conjoined, a visitor in a
    /// tenant's scope folds only that tenant's events of the stream, where Marten folds every event of it. A stream another
    /// tenant also appended to needs the database as a whole authorized to be compacted at all (step 2b).
    /// </para>
    /// </remarks>
    private async Task<CompactionFold> FoldThroughAsync(
        ResolvedScope resolved,
        CompactionAggregate aggregate,
        object streamId,
        long version,
        CancellationToken cancellationToken,
        ConnectionUsage usage = ConnectionUsage.Read)
    {
        using CancellationTokenSource budget = Budget(cancellationToken);

        try
        {
            await using IQuerySession session = OpenQuerySession(resolved);

            ReplayEvents replay = await ReadReplayEventsAsync(resolved, session, streamId, version, budget.Token, usage).ConfigureAwait(false);

            if (replay.Refusal is not null)
            {
                return CompactionFold.NotChecked(version, "the studio cannot read this stream's events the way Marten does");
            }

            if (replay.NotInScope)
            {
                return CompactionFold.NotChecked(version, "the stream is not in this scope");
            }

            if (replay.Events.Count == 0)
            {
                return CompactionFold.NotChecked(version, "the studio's read found no events to fold");
            }

            object? folded = await AggregateStreamInvoker.FolderFor(aggregate.Type)
                .FoldAsync(session, null, replay.Events, budget.Token)
                .ConfigureAwait(false);

            return folded is null ? CompactionFold.ToNothing(version) : CompactionFold.Folds(version);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return CompactionFold.NotChecked(
                version,
                "it took longer than the studio's query timeout of "
                + options.Value.QueryTimeout.TotalSeconds.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " s");
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            // A projection's own code or the read failed. Nothing about it is shown but where it came from.
            return CompactionFold.NotChecked(
                version,
                exception is PostgresException postgres ? postgres.MessageText : "the fold threw " + exception.GetType().Name);
        }
    }

    /// <inheritdoc />
    public async Task<string> CompactStreamAsync(
        StudioScope scope,
        string streamId,
        string confirmation,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        string target = streamId ?? string.Empty;

        // Capability, then the scope with the write policy asked about (store, database, tenant,
        // CompactStreams), then the operation, then the audit - on failure as well as on success (hard
        // rule 5). The scope's own tenant is the resource asked about first: compaction reaches one stream,
        // never the database as a whole - but where that stream also holds an event another tenant's session
        // appended, step 2b asks about the database as a whole as well. On a conjoined
        // event store Marten keeps it to that tenant itself - every statement on the session path carries the
        // session's tenant. On any other store it does not: Marten fetches the stream by id alone and deletes and
        // replaces the sequences that fetch returned with no tenant predicate (ConjoinedEventFilter, read at
        // V9.39.0 and V9.50.2), while every append records its session's tenant in mt_streams.tenant_id. There it is step 1's
        // read - narrowed to the scope's tenant whenever mt_streams has the column - that keeps a compaction to
        // one tenant's stream: another tenant's stream of a typed id is not found, and is refused as missing.
        return await MutateAsync(
            scope,
            StudioCapability.CompactStreams,
            CompactStreamAction,
            target,
            async (resolved, token) =>
            {
                IdParseResult parsed = ParseStreamIdFor(resolved, target);
                if (!parsed.Success)
                {
                    throw new StudioRefusedException(parsed.Error ?? "That stream id is not usable.");
                }

                // 0. The id Marten's stream fetch reads as "no filter" is refused before anything is read: the
                //    plan refuses it too, but this is the service and the page's plan is not evidence.
                if (StreamCompactionRules.IsWholeLogId(parsed.Value))
                {
                    throw new StudioRefusedException(StreamCompactionRules.Explain(MartenStoreText.Instance, CompactionUnavailableReason.EmptyStreamId));
                }

                // 1. The stream, read again here rather than trusted from the page: what is refused is decided
                //    where the operation is (hard rule 5), and the page's plan may be a minute old. On the
                //    primary, as the read-back in step 5 is: a standby's row can be behind, and both the
                //    cutoff check and the watermark the verdict is measured from have to be the primary's. And
                //    in the scope: this read, not Marten, is what keeps a compaction on a store with
                //    single-tenanted events to the scope's tenant's stream (see above) - a stream it does not find
                //    is StreamMissing, whose refusal names no tenant and is the one a stream that does not exist gets.
                StreamState stream = await ReadStreamOnPrimaryAsync(resolved.Scope, target, token).ConfigureAwait(false);
                (CompactionPlan plan, CompactionAggregate? aggregate) = Assess(resolved, stream);

                if (plan.Error is { } error)
                {
                    // A stream id two tenants hold asks for a tenant: the studio's own rule, refused. Any other error is a read that failed.
                    throw error.NeedsTenant ? new StudioRefusedException(error.Display) : new InvalidOperationException(error.Display);
                }

                if (!plan.IsOffered || aggregate is null)
                {
                    string explanation = plan.Explanation ?? "This stream cannot be compacted.";

                    // An archived stream is the data's state, which the action does not apply to as it now stands: a failure. Every other reason is the studio's own rule: a refusal.
                    throw plan.Reason == CompactionUnavailableReason.Archived ? new InvalidOperationException(explanation) : new StudioRefusedException(explanation);
                }

                // 2. One tenant or none. A conjoined store's session always has exactly one tenant, and the
                //    "all tenants" scope's would be *DEFAULT* - the default tenant's stream of the same id,
                //    which is the one thing this must never compact in place of the one on screen.
                if (plan.NeedsTenant)
                {
                    throw new StudioRefusedException(StreamCompactionRules.TenantRequired(plan.StreamTenantId));
                }

                // 2b. Reach, not scope: on a store whose events are not conjoined Marten compacts every event of the
                //     stream, whichever tenant's session appended it, so one with another tenant's events asks for the
                //     database as a whole as well (SEC1-fix F1).
                await RequireReachOverOtherTenantsEventsAsync(resolved, parsed.Value!, StudioCapability.CompactStreams, token)
                    .ConfigureAwait(false);

                // 3. What the visitor typed, against the stream's id as the database holds it. The dialog
                //    checks this too; this is the check that counts, because a circuit is a long-lived object
                //    a client can drive.
                if (!StreamCompactionRules.ConfirmationMatches(confirmation, stream.Id))
                {
                    throw new StudioRefusedException(StreamCompactionRules.ConfirmationMismatch);
                }

                // 3b. What runs is bounded by what the dialog described: Marten folds through the dialog's
                //     version and no further, so an event appended since stays after the snapshot. A version
                //     past the stream's end, or one an earlier compaction already folded, is refused; a stream
                //     that has grown since is compacted through the dialog's version, not refused. A version below
                //     1 is input no dialog sends: the studio's own rule, refused, where the stream's state is a failure.
                if (StreamCompactionRules.VersionBelowOneProblem(expectedVersion, stream) is { } belowOne)
                {
                    throw new StudioRefusedException(belowOne);
                }

                if (StreamCompactionRules.CutoffProblem(expectedVersion, stream) is { } cutoff)
                {
                    throw new InvalidOperationException(cutoff);
                }

                // 4. Past the confirmation, on a token of this operation's own (CommitAsync), as the skip and the
                //    rewind are. It is one transaction, so a cancelled compaction rolls back cleanly - but a closed
                //    tab or a dropped circuit is not a decision to abandon something somebody typed a stream id to
                //    start. And a cancellation that surfaces from inside all the same - Marten, Npgsql or the host
                //    shutting down - is not the visitor's: CommitAsync turns it into a failure, which MutateAsync
                //    audits like any other (hard rule 5: on failure as well as on success). As an
                //    OperationCanceledException it was let through unaudited, and nothing said how the compaction the
                //    visitor confirmed had ended (H1). The session's own Timeout (QueryTimeout) still bounds every
                //    statement.
                await using (IDocumentSession session = OpenWriteSession(resolved))
                {
                    try
                    {
                        await CommitAsync(
                                committing => StreamCompactionInvoker.CompactAsync(session, aggregate.Type, parsed.Value!, expectedVersion, committing),
                                CompactionCancelledInside)
                            .ConfigureAwait(false);
                    }
                    catch (Exception exception) when (TagTableRefusal(exception) is { } refusal)
                    {
                        throw new InvalidOperationException(
                            StreamCompactionRules.TaggedStreamRefused(MartenStoreText.Instance, refusal.TableName), refusal);
                    }
                }

                // 5. The truth, read back. Whether this save moved the watermark - against the read in step 1,
                //    not against the dialog's version - is what says whether it compacted, and the watermark
                //    is what says through which version: Marten folds through the last event its fetch
                //    returned, which on a skipping store is below the dialog's version when that event was
                //    skipped. A save that committed nothing is the failure it is. One whose read-back failed is
                //    neither: the save returned, so it is "saved, not confirmed", never a plain failure. On the
                //    primary: an asynchronous standby can still hold the old compacted_version, which would
                //    read as "nothing was compacted" with the events already deleted.
                // Not on the page's token either: the save has returned, and what it did is what the audit must say.
                StreamState after;
                try
                {
                    after = await ReadStreamOnPrimaryAsync(resolved.Scope, target, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    throw new StreamCompactionUnconfirmedException(
                        StreamCompactionRules.Unconfirmed("the stream could not be read back - " + exception.Message), exception);
                }

                (CompactionVerdict verdict, string outcome) = StreamCompactionRules.Verify(MartenStoreText.Instance,
                    expectedVersion, stream.CompactedVersion, after, aggregate.Name, plan.StreamTenantId, plan.SkippedEventsStay);

                // 6. Why nothing moved. From Marten 9.57 (#5797) a stream whose events fold to no aggregate - deleted by its
                //    own aggregate - is left alone: Marten logs and returns, SaveChangesAsync commits an empty unit of work,
                //    and the watermark stays. That is not a failure, and it is told apart from the archive that landed in
                //    between and the stream whose later events are all skipped by folding it through the same version with
                //    the same fold. A fold that cannot be run changes nothing: the verdict stays what Verify said.
                CompactionFold? fold = null;

                if (verdict == CompactionVerdict.NothingCompacted && !after.IsArchived)
                {
                    fold = await FoldThroughAsync(
                            resolved, aggregate, parsed.Value!, expectedVersion, CancellationToken.None, ConnectionUsage.ReadWrite)
                        .ConfigureAwait(false);
                }

                (verdict, outcome) = StreamCompactionRules.Reconcile(MartenStoreText.Instance, verdict, outcome, fold, aggregate.Name, expectedVersion);

                return verdict switch
                {
                    CompactionVerdict.Compacted => outcome,
                    CompactionVerdict.LeftAlone => outcome,
                    CompactionVerdict.Unconfirmed => throw new StreamCompactionUnconfirmedException(outcome),
                    _ => throw new InvalidOperationException(outcome),
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The plan for one stream, and the aggregate it compacts into.</summary>
    private (CompactionPlan Plan, CompactionAggregate? Aggregate) Assess(ResolvedScope resolved, StreamState stream)
    {
        IReadOnlyStoreOptions storeOptions = resolved.Store.Options;

        (CompactionAggregate? aggregate, CompactionUnavailableReason reason) = CompactionAggregates.Resolve(
            CompactionAggregates.Registered(storeOptions), stream.AggregateType, options.Value.IsDocumentTypeVisible);

        CompactionPlan plan = StreamCompactionRules.Plan(MartenStoreText.Instance,
            stream,
            storeOptions.Events.StreamIdentity,
            aggregate,
            reason,
            storeOptions.Events.TenancyStyle == TenancyStyle.Conjoined,
            resolved.TenantId,
            EventTagModel.From(storeOptions).Storage,
            EventSkipping.Enabled(storeOptions),
            storeDeletesTagRows: true);

        return (plan, plan.IsOffered ? aggregate : null);
    }

    /// <summary>
    /// The foreign-key refusal a tagged stream's delete gets from a tag table, wherever Marten wrapped it.
    /// </summary>
    /// <remarks>
    /// <c>23503</c> on a delete is reported against the referencing table, which for this delete can only be
    /// a tag table (<c>mt_event_tag_&lt;suffix&gt;</c>) - matched by table or constraint name so that any other
    /// foreign key violation keeps Postgres' own words.
    /// </remarks>
    private static PostgresException? TagTableRefusal(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } postgres
                && (postgres.TableName?.StartsWith(MartenEventTagNames.TablePrefix, StringComparison.Ordinal) == true
                    || postgres.ConstraintName?.Contains(MartenEventTagNames.TablePrefix, StringComparison.Ordinal) == true))
            {
                return postgres;
            }
        }

        return null;
    }
}
