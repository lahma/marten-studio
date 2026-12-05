using System.Globalization;
using System.Runtime.CompilerServices;

using Fisher;

using JasperFx.Events;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Services.Json;
using DataStudio.StoreKit.Services.Events;

using StreamState = DataStudio.StoreKit.Services.Events.StreamState;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// Time travel, the projection stepper and the compaction dialog's reads over a Fisher store: a stream's events read with the module's own SQL on the guarded connection, folded with Fisher's own
/// aggregator, and no session opened (D54).
/// </summary>
/// <remarks>
/// <para>
/// <b>Gated as time travel is, because it is time travel.</b> The scope is resolved under the store policy and nothing more: the events are the ones the visitor may already read on the timeline, the
/// fold runs the projection's own code, and nothing is written, started or asked of a daemon.
/// </para>
/// <para>
/// <b>Never a session read.</b> <c>FetchStreamAsync</c> and <c>AggregateStreamAsync</c> open a session and read through Fisher's own connection. The events are read with
/// <see cref="FisherReplayQueries" /> and built with <see cref="FisherReplayEvents" />, which refuses by name what it cannot build the way Fisher does (an upcast, an unmapped stored type, a binary
/// body with no serializer here) and so never folds an aggregate Fisher's own fold would not have built.
/// </para>
/// <para>
/// <b>Bounded.</b> A window is <see cref="StepWindowSize" /> events, read a page at a time with a limit; the events before it are streamed past the fold and never held, except for a projection folded
/// from the start, which keeps at most <see cref="FisherAggregateWalk.FromTheStartLimit" />. A replay holds at most <see cref="MaxReplayEvents" />. Every call runs under the studio's query timeout and
/// running past it is a value on the page.
/// </para>
/// </remarks>
internal sealed class FisherAggregateService
{
    /// <summary>How many steps one window holds.</summary>
    internal const int StepWindowSize = 20;

    /// <summary>How many events the search for the next change looks at, at most.</summary>
    internal const int StepSearchLimit = AggregateStepLimits.SearchLimit;

    /// <summary>The most events a replay to a version reads at once.</summary>
    internal const int MaxReplayEvents = 100_000;

    private readonly FisherScope scopes;
    private readonly FisherReadSession reads;
    private readonly IDatabaseSettings settings;

    /// <summary>The service.</summary>
    /// <param name="scopes">The typed scope resolver.</param>
    /// <param name="reads">The guarded read.</param>
    /// <param name="settings">The studio's settings, for the query timeout.</param>
    public FisherAggregateService(FisherScope scopes, FisherReadSession reads, IDatabaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(settings);

        this.scopes = scopes;
        this.reads = reads;
        this.settings = settings;
    }

    /// <summary>The aggregate types this store's streams can be replayed into.</summary>
    /// <param name="scope">The store, database and tenant.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<IReadOnlyList<AggregateTypeCandidate>> ListAggregateCandidatesAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return FisherAggregateFolders.Candidates(resolved.Store.Options);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return [];
        }
    }

    /// <summary>Replays one stream into one aggregate type as it stood at a version.</summary>
    /// <param name="scope">The store, database and tenant.</param>
    /// <param name="streamId">The stream, as the page names it.</param>
    /// <param name="aggregateTypeFullName">One of the store's aggregate types.</param>
    /// <param name="version">The version replayed to; zero is the whole stream.</param>
    /// <param name="cancellationToken">Cancels the read and the fold.</param>
    public async Task<AggregateSnapshot> AggregateAtVersionAsync(
        StudioScope scope,
        string streamId,
        string aggregateTypeFullName,
        long version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        string typeName = aggregateTypeFullName ?? string.Empty;

        try
        {
            FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            StoreOptions options = resolved.Store.Options;

            // The same list the picker offered, so a type typed into a request that the store does not have is refused as the store's own answer, never resolved from the text.
            AggregateTypeCandidate? candidate = FisherAggregateFolders.Candidates(options)
                .FirstOrDefault(x => string.Equals(x.FullName, typeName, StringComparison.Ordinal));

            if (candidate is null)
            {
                return AggregateSnapshot.Failed(typeName, version, new EventDataError(FisherWords.ReplayNotAnAggregateType(StudioLogValue.Cap(typeName) ?? string.Empty), null, false));
            }

            if (Parse(options, streamId) is { } refusal)
            {
                return AggregateSnapshot.Failed(candidate.Name, version, new EventDataError(refusal.Message, null, false));
            }

            object parsedId = ParsedId(options, streamId);
            using CancellationTokenSource budget = Budget(cancellationToken);

            try
            {
                ReplayRead replay = await ReadReplayAsync(resolved, parsedId, version > 0 ? version : null, budget.Token).ConfigureAwait(false);

                if (replay.NeedsTenant)
                {
                    return AggregateSnapshot.NotFound(candidate.Name, version, AggregateMissingReason.TenantRequired);
                }

                if (replay.Stream is not { } stream)
                {
                    // Not a stream of this scope: the answer a stream that does not exist gets, so a guessed id of another tenant's stream learns nothing.
                    return AggregateSnapshot.NotFound(candidate.Name, version, AggregateMissingReason.StreamMissing);
                }

                if (replay.TooLong)
                {
                    return AggregateSnapshot.Failed(
                        candidate.Name,
                        version,
                        new EventDataError(FisherWords.ReplayTooLong(MaxReplayEvents.ToString("N0", CultureInfo.InvariantCulture)), null, false));
                }

                IFisherAggregateFolder folder = FisherAggregateFolders.FolderFor(candidate.Type);
                object? aggregate;

                try
                {
                    aggregate = await FisherAggregateFolders.AggregateAtVersionAsync(folder, options, parsedId, replay.Events, version, budget.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    StepFailure failure = StepFailure.From(exception);

                    return AggregateSnapshot.Failed(candidate.Name, version, new EventDataError(failure.ExceptionType + ": " + failure.Message, null, false));
                }

                if (aggregate is null)
                {
                    return Missing(candidate.Name, version, stream);
                }

                return new AggregateSnapshot(candidate.Name, version, folder.ToJson(options, aggregate, parsedId), Found: true);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return AggregateSnapshot.Failed(candidate.Name, version, OverBudget("Replaying this stream"));
            }
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return AggregateSnapshot.Failed(typeName, version, Describe(exception, "replay the stream"));
        }
    }

    /// <summary>The stepper: one window of a stream folded into one aggregate type event by event, around a version.</summary>
    /// <param name="scope">The store, database and tenant.</param>
    /// <param name="streamId">The stream, as the page names it.</param>
    /// <param name="aggregateTypeFullName">One of the store's aggregate types.</param>
    /// <param name="version">The version the window is around; below one is the first.</param>
    /// <param name="cancellationToken">Cancels the read and the fold.</param>
    public async Task<StreamStepWindow> StepAsync(
        StudioScope scope,
        string streamId,
        string aggregateTypeFullName,
        long version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        string typeName = aggregateTypeFullName ?? string.Empty;
        long requested = Math.Max(1, version);

        try
        {
            StepOpening opening = await OpenAsync(scope, streamId, typeName, cancellationToken).ConfigureAwait(false);

            if (opening.Source is not { } source)
            {
                return opening.Missing is { } missing
                    ? StreamStepWindow.NotFound(opening.TypeName, requested, missing)
                    : StreamStepWindow.Failed(opening.TypeName, requested, opening.Error!);
            }

            using CancellationTokenSource budget = Budget(cancellationToken);

            try
            {
                StepRun run = await RunStepsAsync(source, requested, budget.Token).ConfigureAwait(false);

                // The fold threw before the window: the stepper stops on that event, so the window is the one that holds it.
                if (run.PrefixFailure is { } stop)
                {
                    run = await RunStepsAsync(source, stop, budget.Token).ConfigureAwait(false);
                }

                // Past the stream's last event: the window that holds the last one.
                else if (run.Steps.Count == 0 && run.Refusal is null && run.LastBefore is { } last)
                {
                    run = await RunStepsAsync(source, last, budget.Token).ConfigureAwait(false);
                }

                if (run.Steps.Count == 0 && run.Refusal is null && run.LastBefore is null)
                {
                    return StreamStepWindow.NotFound(source.Candidate.Name, requested, MissingReason(source.Stream, 0), source.Stream.Version);
                }

                (IReadOnlyList<AggregateStep> steps, string? deadLetterNote) = await WithDeadLettersAsync(source, run.Steps, budget.Token).ConfigureAwait(false);

                return new StreamStepWindow
                {
                    TypeName = source.Candidate.Name,
                    RequestedVersion = requested,
                    Steps = steps,
                    StateBeforeJson = run.StateBefore,
                    HasMore = run.HasMore,
                    HasEarlier = run.LastBefore is not null,
                    Mode = run.Mode,
                    ModeReason = run.ModeReason,
                    StoppedAt = run.StoppedAt,
                    Refusal = run.Refusal,
                    RefusedAt = run.RefusedAt,
                    DeadLetterNote = deadLetterNote,
                };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return StreamStepWindow.Failed(source.Candidate.Name, requested, OverBudget("Folding this stream to the window"));
            }
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return StreamStepWindow.Failed(typeName, requested, Describe(exception, "step the stream"));
        }
    }

    /// <summary>The stepper's search: the first event after <paramref name="afterVersion" /> whose fold changed the value at <paramref name="path" />, or threw.</summary>
    /// <param name="scope">The store, database and tenant.</param>
    /// <param name="streamId">The stream, as the page names it.</param>
    /// <param name="aggregateTypeFullName">One of the store's aggregate types.</param>
    /// <param name="afterVersion">The version to search after.</param>
    /// <param name="path">A dotted path into the aggregate's JSON.</param>
    /// <param name="cancellationToken">Cancels the read and the fold.</param>
    public async Task<StepSearch> FindNextChangeAsync(
        StudioScope scope,
        string streamId,
        string aggregateTypeFullName,
        long afterVersion,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        string typed = (path ?? string.Empty).Trim();
        long after = Math.Max(0, afterVersion);

        if (!FisherStepPaths.TryParse(typed, out IReadOnlyList<JsonPathSegment> segments))
        {
            return new StepSearch { Path = typed, AfterVersion = after, Refusal = FisherWords.StepSearchNeedsAPath };
        }

        string display = FisherStepPaths.Display(segments);

        try
        {
            StepOpening opening = await OpenAsync(scope, streamId, aggregateTypeFullName ?? string.Empty, cancellationToken).ConfigureAwait(false);

            if (opening.Source is not { } source)
            {
                return new StepSearch
                {
                    Path = display,
                    AfterVersion = after,
                    Refusal = opening.Missing is not null ? FisherWords.StepSearchNoSuchStream : null,
                    Error = opening.Error,
                };
            }

            using CancellationTokenSource budget = Budget(cancellationToken);

            try
            {
                return await SearchAsync(source, after, segments, display, budget.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new StepSearch { Path = display, AfterVersion = after, Error = OverBudget("Searching this stream") };
            }
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return new StepSearch { Path = display, AfterVersion = after, Error = Describe(exception, "search the stream") };
        }
    }

    /// <summary>Whether one stream can be compacted from here, and every fact the confirmation dialog states.</summary>
    /// <param name="scope">The store, database and tenant.</param>
    /// <param name="stream">The stream the page has read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<CompactionPlan> DescribeCompactionAsync(StudioScope scope, StreamState stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            // The scope is still resolved - the store policy is asked, and the options are this store's - but the stream is the one the page has just read, not a second read of the same row.
            // Nothing here is trusted by a write: the compaction reads the stream again.
            FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return FisherCompactionAggregates.Assess(resolved.Store, resolved.TenantId, stream).Plan;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return CompactionPlan.Failed(stream.Id, Describe(exception, "describe the stream's compaction"));
        }
    }

    /// <summary>Folds the stream through the version the compaction dialog described, so the dialog can say before the click that the events fold to no aggregate.</summary>
    /// <param name="scope">The store, database and tenant.</param>
    /// <param name="stream">The stream the page has just read.</param>
    /// <param name="version">The version the dialog described.</param>
    /// <param name="cancellationToken">Cancels the read and the fold.</param>
    public async Task<CompactionFold> CheckCompactionFoldAsync(StudioScope scope, StreamState stream, long version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            // Gated as time travel is: the scope is resolved (the store policy is asked) and nothing more. The fold reads events the visitor may already read on this very page.
            FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            StoreOptions options = resolved.Store.Options;

            (CompactionPlan plan, CompactionAggregate? aggregate) = FisherCompactionAggregates.Assess(resolved.Store, resolved.TenantId, stream);

            if (aggregate is null)
            {
                return CompactionFold.NotChecked(version, plan.Explanation ?? FisherWords.FoldCheckNotOffered);
            }

            if (Parse(options, stream.Id) is not null || StreamCompactionRules.IsWholeLogId(ParsedId(options, stream.Id)))
            {
                return CompactionFold.NotChecked(version, FisherWords.FoldCheckNotAddressable);
            }

            using CancellationTokenSource budget = Budget(cancellationToken);

            try
            {
                object parsedId = ParsedId(options, stream.Id);
                ReplayRead replay = await ReadReplayAsync(resolved, parsedId, version > 0 ? version : null, budget.Token).ConfigureAwait(false);

                if (replay.NeedsTenant)
                {
                    return CompactionFold.NotChecked(version, StreamCompactionRules.TenantRequired(stream.TenantId));
                }

                if (replay.Stream is null)
                {
                    return CompactionFold.NotChecked(version, FisherWords.FoldCheckNotInScope);
                }

                if (replay.TooLong)
                {
                    return CompactionFold.NotChecked(version, FisherWords.ReplayTooLong(MaxReplayEvents.ToString("N0", CultureInfo.InvariantCulture)));
                }

                if (replay.Events.Count == 0)
                {
                    return CompactionFold.NotChecked(version, FisherWords.FoldCheckNoEvents);
                }

                object? folded = await FisherAggregateFolders.FolderFor(aggregate.Type).FoldAsync(options, null, replay.Events, budget.Token).ConfigureAwait(false);

                return folded is null ? CompactionFold.ToNothing(version) : CompactionFold.Folds(version);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return CompactionFold.NotChecked(version, FisherWords.FoldCheckOverBudget(Seconds()));
            }
            catch (FisherUnfoldableEventException unfoldable)
            {
                // The studio's own sentence about the event it would not fold; the dialog's wording takes it as the reason.
                return CompactionFold.NotChecked(version, unfoldable.Message);
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
            {
                // A projection's own code or the read failed. Nothing about it is shown but where it came from.
                return CompactionFold.NotChecked(version, FisherWords.FoldCheckThrew(StepFailure.From(exception).ExceptionType));
            }
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return CompactionFold.NotChecked(version, Describe(exception, "fold the stream before compacting it").Display);
        }
    }

    // ---- reading ----

    /// <summary>One replay's read: the stream's row, and its events up to a version.</summary>
    private sealed record ReplayRead(FisherStreamRow? Stream, bool NeedsTenant, bool TooLong, IReadOnlyList<IEvent> Events)
    {
        public static ReplayRead MissingTenant { get; } = new(null, true, false, []);

        public static ReplayRead NotThere { get; } = new(null, false, false, []);
    }

    /// <summary>The stream's row and its events through <paramref name="through" />, read on one connection.</summary>
    private Task<ReplayRead> ReadReplayAsync(FisherResolvedScope resolved, object streamId, long? through, CancellationToken cancellationToken) =>
        reads.ReadAsync(
            resolved,
            (connection, schema) =>
            {
                if (NeedsTenant(schema, resolved.TenantId))
                {
                    return ReplayRead.MissingTenant;
                }

                if (OneStream(connection, schema, streamId, resolved.TenantId) is not { } stream)
                {
                    return ReplayRead.NotThere;
                }

                StoreOptions options = resolved.Store.Options;
                List<IEvent> events = [];
                long after = 0;

                while (!stream.IsArchived)
                {
                    FisherStatement? statement = FisherReplayQueries.BuildReplayEvents(schema, streamId, resolved.TenantId, after, through, FisherReplayQueries.PageSize);

                    if (statement is null)
                    {
                        break;
                    }

                    List<IEvent> page = FisherReads.Rows(connection, statement, row => FisherReplayEvents.Hydrate(options, row, streamId));
                    events.AddRange(page);

                    if (events.Count > MaxReplayEvents)
                    {
                        return new ReplayRead(stream, false, true, []);
                    }

                    if (page.Count < FisherReplayQueries.PageSize)
                    {
                        break;
                    }

                    after = page[^1].Version;
                }

                return new ReplayRead(stream, false, false, events);
            },
            cancellationToken);

    /// <summary>One page of the stepper's events, streamed as the window needs them.</summary>
    private async IAsyncEnumerable<IEvent> ReadStepEventsAsync(StepSource source, long after, long? through, int? limit, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int remaining = limit ?? int.MaxValue;
        StoreOptions options = source.Resolved.Store.Options;

        while (remaining > 0 && !source.Stream.IsArchived)
        {
            int take = Math.Min(FisherReplayQueries.PageSize, remaining);
            long from = after;

            List<IEvent> page = await reads.ReadAsync(
                source.Resolved,
                (connection, schema) =>
                    FisherReplayQueries.BuildReplayEvents(schema, source.StreamId, source.Resolved.TenantId, from, through, take) is { } statement
                        ? FisherReads.Rows(connection, statement, row => FisherReplayEvents.Hydrate(options, row, source.StreamId))
                        : [],
                cancellationToken).ConfigureAwait(false);

            foreach (IEvent @event in page)
            {
                yield return @event;
            }

            remaining -= page.Count;

            if (page.Count < take)
            {
                yield break;
            }

            after = page[^1].Version;
        }
    }

    /// <summary>The scope's stream: its row, narrowed by the tenant, or <see langword="null" /> when there is none.</summary>
    private static FisherStreamRow? OneStream(Microsoft.Data.Sqlite.SqliteConnection connection, FisherSchema schema, object streamId, string? tenantId) =>
        FisherStreamQueries.BuildOne(schema, streamId, tenantId) is { } statement
            ? FisherReads.Rows(connection, statement, FisherStreamQueries.Read).FirstOrDefault()
            : null;

    /// <summary>Whether the scope must name a tenant before the stream can be read: a conjoined store keys a stream by tenant, and one id may be two streams (N6).</summary>
    private static bool NeedsTenant(FisherSchema schema, string? tenantId) =>
        tenantId is null && (schema.ConjoinedEvents || schema.Streams.IsTenantKeyed);

    // ---- the stepper ----

    private async Task<StepOpening> OpenAsync(StudioScope scope, string streamId, string typeName, CancellationToken cancellationToken)
    {
        FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
        StoreOptions options = resolved.Store.Options;

        AggregateTypeCandidate? candidate = FisherAggregateFolders.Candidates(options)
            .FirstOrDefault(x => string.Equals(x.FullName, typeName, StringComparison.Ordinal));

        if (candidate is null)
        {
            // The type name is the visitor's text (?type=), so it reaches the refusal escaped and bounded.
            return StepOpening.Refused(typeName, FisherWords.ReplayNotAnAggregateType(StudioLogValue.Cap(typeName) ?? string.Empty));
        }

        if (Parse(options, streamId) is { } refusal)
        {
            return StepOpening.Refused(candidate.Name, refusal.Message);
        }

        object parsedId = ParsedId(options, streamId);

        // No event store, a stream of another tenant's, and a stream that is not there are one answer, so a guessed id learns nothing; a conjoined store with no tenant selected is its own.
        (FisherStreamRow? row, bool needsTenant) = await reads.ReadAsync(
            resolved,
            (connection, schema) => NeedsTenant(schema, resolved.TenantId) ? (null, true) : (OneStream(connection, schema, parsedId, resolved.TenantId), false),
            cancellationToken).ConfigureAwait(false);

        if (needsTenant)
        {
            return new StepOpening(candidate.Name, null, null, AggregateMissingReason.TenantRequired);
        }

        if (row is null)
        {
            return StepOpening.NotThere(candidate.Name);
        }

        return new StepOpening(
            candidate.Name,
            new StepSource
            {
                Resolved = resolved,
                Candidate = candidate,
                Folder = FisherAggregateFolders.FolderFor(candidate.Type),
                StreamId = parsedId,
                Stream = row,
            },
            null,
            null);
    }

    /// <summary>One walk over the stream to the window around <paramref name="target" />, and the window's steps.</summary>
    private async Task<StepRun> RunStepsAsync(StepSource source, long target, CancellationToken cancellationToken)
    {
        long from = ((target - 1) / StepWindowSize * StepWindowSize) + 1;
        StoreOptions options = source.Resolved.Store.Options;
        FisherAggregateWalk walk = new(source.Folder, options, source.StreamId);
        StepRun run = new() { Mode = walk.Mode, ModeReason = walk.ModeReason };

        // The events before the window, streamed past the fold and never held.
        if (from > 1)
        {
            await foreach (IEvent before in ReadStepEventsAsync(source, 0, from - 1, null, cancellationToken).ConfigureAwait(false))
            {
                FisherWalkOutcome outcome = await walk.FeedAsync(before, cancellationToken).ConfigureAwait(false);
                run.LastBefore = before.Version;

                if (outcome.Kind == FisherWalkOutcomeKind.Failed)
                {
                    run.PrefixFailure = before.Version;
                    return run;
                }

                if (outcome.Kind == FisherWalkOutcomeKind.Refused)
                {
                    return run.Refused(walk, outcome.Refusal!, before.Version);
                }
            }
        }

        run.StateBefore = walk.StateJson();

        // The window: at most one more than it shows, so whether there is another is answered without a count.
        List<IEvent> window = [];
        await foreach (IEvent next in ReadStepEventsAsync(source, from - 1, null, StepWindowSize + 1, cancellationToken).ConfigureAwait(false))
        {
            window.Add(next);
        }

        string? previous = run.StateBefore;

        for (int index = 0; index < Math.Min(StepWindowSize, window.Count); index++)
        {
            IEvent next = window[index];
            FisherWalkOutcome outcome = await walk.FeedAsync(next, cancellationToken).ConfigureAwait(false);

            if (outcome.Kind == FisherWalkOutcomeKind.Refused)
            {
                return run.Refused(walk, outcome.Refusal!, next.Version);
            }

            AggregateStep step = Step(options, next);

            if (outcome.Kind == FisherWalkOutcomeKind.Failed)
            {
                run.Steps.Add(step with { Failure = outcome.Failure });
                run.StoppedAt = next.Version;
                run.Mode = walk.Mode;
                run.ModeReason = walk.ModeReason;
                return run;
            }

            string? after = walk.StateJson();
            run.Steps.Add(step with { StateJson = after, Changes = Changes(previous, after) });
            previous = after;
        }

        run.HasMore = window.Count > StepWindowSize;
        run.Mode = walk.Mode;
        run.ModeReason = walk.ModeReason;
        return run;
    }

    /// <summary>The walk for the search: to the version, then on until the value at the path differs or a fold throws.</summary>
    private async Task<StepSearch> SearchAsync(StepSource source, long after, IReadOnlyList<JsonPathSegment> segments, string display, CancellationToken cancellationToken)
    {
        FisherAggregateWalk walk = new(source.Folder, source.Resolved.Store.Options, source.StreamId);
        StepSearch found = new() { Path = display, AfterVersion = after };

        if (after > 0)
        {
            await foreach (IEvent before in ReadStepEventsAsync(source, 0, after, null, cancellationToken).ConfigureAwait(false))
            {
                FisherWalkOutcome outcome = await walk.FeedAsync(before, cancellationToken).ConfigureAwait(false);

                if (outcome.Kind == FisherWalkOutcomeKind.Failed)
                {
                    // The stepper stops there, so nothing after it changes anything it can show.
                    return found with { FoundVersion = before.Version, FoundFailure = true };
                }

                if (outcome.Kind == FisherWalkOutcomeKind.Refused)
                {
                    return found with { Refusal = outcome.Refusal };
                }
            }
        }

        string value = FisherStepPaths.ValueAt(walk.StateJson(), segments);
        long? scanned = null;
        int count = 0;

        await foreach (IEvent next in ReadStepEventsAsync(source, after, null, StepSearchLimit, cancellationToken).ConfigureAwait(false))
        {
            count++;
            FisherWalkOutcome outcome = await walk.FeedAsync(next, cancellationToken).ConfigureAwait(false);

            if (outcome.Kind == FisherWalkOutcomeKind.Failed)
            {
                return found with { FoundVersion = next.Version, FoundFailure = true };
            }

            if (outcome.Kind == FisherWalkOutcomeKind.Refused)
            {
                return found with { Refusal = outcome.Refusal, ScannedThrough = scanned };
            }

            if (!string.Equals(FisherStepPaths.ValueAt(walk.StateJson(), segments), value, StringComparison.Ordinal))
            {
                return found with { FoundVersion = next.Version };
            }

            scanned = next.Version;
        }

        return found with { ScannedThrough = scanned, ReachedLimit = count >= StepSearchLimit };
    }

    /// <summary>The steps with the dead letters that name their events, or the steps alone and why when the dead letters cannot be read.</summary>
    private async Task<(IReadOnlyList<AggregateStep> Steps, string? Note)> WithDeadLettersAsync(StepSource source, List<AggregateStep> steps, CancellationToken cancellationToken)
    {
        if (steps.Count == 0)
        {
            return (steps, null);
        }

        List<FisherDeadLetterRow> letters;

        try
        {
            long[] sequences = [.. steps.Select(static x => x.Sequence)];

            letters = await reads.ReadAsync(
                source.Resolved,
                (connection, schema) =>
                    FisherReplayQueries.BuildDeadLettersOfEvents(schema, source.Resolved.TenantId, sequences, FisherDeadLetterQueries.MaxMessageCharacters) is { } statement
                        ? FisherReads.Rows(connection, statement, FisherDeadLetterQueries.Read)
                        : [],
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return (steps, FisherWords.StepDeadLettersNotRead(Describe(exception, "read the dead letters of the stepped events").Display));
        }

        return ([.. steps.Select(step => step with
        {
            DeadLetters =
            [
                .. letters
                    .Where(x => x.EventSequence == step.Sequence)
                    .Select(static x => new StepDeadLetter(
                        Guid.TryParse(x.Id, CultureInfo.InvariantCulture, out Guid id) ? id : Guid.Empty,
                        x.ProjectionName,
                        x.ShardName,
                        x.ExceptionType ?? string.Empty,
                        x.ExceptionMessage ?? string.Empty,
                        x.TenantId ?? string.Empty)),
            ],
        })], null);
    }

    /// <summary>One event as a step, before it is folded: what it is, and its body as the aggregate is handed it.</summary>
    private static AggregateStep Step(StoreOptions options, IEvent next) =>
        new(
            next.Sequence,
            next.Version,
            next.EventTypeName,
            next.DotNetTypeName,
            next.Timestamp,
            next.TenantId,
            next.Data is null ? null : options.Serializer.ToJson(next.Data));

    /// <summary>How many values differ, by the JSON toolkit's own differ; null when there is no aggregate on one side.</summary>
    private static int? Changes(string? before, string? after)
    {
        if (before is null || after is null)
        {
            return null;
        }

        JsonDiffResult diff = RoundTripDiffer.Diff(before, after);
        return diff.IsFaulted ? null : diff.Count;
    }

    // ---- shared ----

    /// <summary>Why a replay produced no aggregate for a stream that is in scope: archived, a version past its end, or simply nothing.</summary>
    private static AggregateSnapshot Missing(string typeName, long version, FisherStreamRow stream) =>
        AggregateSnapshot.NotFound(typeName, version, MissingReason(stream, version), stream.Version);

    private static AggregateMissingReason MissingReason(FisherStreamRow stream, long version) =>
        stream.IsArchived ? AggregateMissingReason.StreamArchived
        : version > 0 && version > stream.Version ? AggregateMissingReason.VersionPastEnd
        : AggregateMissingReason.NoAggregate;

    /// <summary>The refusal a stream id the store cannot address gets, or <see langword="null" /> when it can.</summary>
    private static FisherUnfoldableEventException? Parse(StoreOptions options, string? streamId)
    {
        bool isGuid = options.EventGraph.StreamIdentity == StreamIdentity.AsGuid;

        if (isGuid ? !Guid.TryParse(streamId, CultureInfo.InvariantCulture, out _) : string.IsNullOrEmpty(streamId))
        {
            return new FisherUnfoldableEventException(FisherWords.ReplayStreamIdNotUsable(isGuid));
        }

        // Which no stream filter can be limited to: the replay never reads it.
        return StreamCompactionRules.IsWholeLogId(options.EventGraph.StreamIdentity, streamId)
            ? new FisherUnfoldableEventException(FisherWords.ReplayEmptyStreamId)
            : null;
    }

    /// <summary>The stream id as a Guid or a string, as the store's stream identity reads it. <see cref="Parse" /> has accepted it.</summary>
    private static object ParsedId(StoreOptions options, string? streamId) =>
        options.EventGraph.StreamIdentity == StreamIdentity.AsGuid ? Guid.Parse(streamId!, CultureInfo.InvariantCulture) : streamId!;

    /// <summary>The studio's query timeout over the whole call - the reads and the fold - linked to the page's own token.</summary>
    private CancellationTokenSource Budget(CancellationToken cancellationToken)
    {
        CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(settings.QueryTimeout);

        return budget;
    }

    private string Seconds() => settings.QueryTimeout.TotalSeconds.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>What a call that ran past the query timeout says: a value, with Retry offered.</summary>
    private EventDataError OverBudget(string what) => new(FisherWords.FoldOverBudget(what, Seconds()), null, true);

    private static bool IsReadFailure(Exception exception) => exception is not OperationCanceledException;

    /// <summary>Renders a failure: the studio's own sentence where there is one, and only the exception's type where there is not (its words may be the application's own).</summary>
    private static EventDataError Describe(Exception exception, string what) =>
        exception switch
        {
            StudioNotAuthorizedException => new EventDataError(FisherWords.ReplayNotAuthorized, null, false),
            StudioStoreUnavailableException unavailable => new EventDataError(unavailable.Reason, null, true),
            FisherUnfoldableEventException unfoldable => new EventDataError(unfoldable.Message, null, false),
            KeyNotFoundException notFound => new EventDataError(notFound.Message, null, false),
            _ => new EventDataError(FisherWords.ReplayReadFailed(what, exception.GetType().Name), null, true),
        };

    /// <summary>What one stepper read works with.</summary>
    private sealed class StepSource
    {
        public required FisherResolvedScope Resolved { get; init; }

        public required AggregateTypeCandidate Candidate { get; init; }

        public required IFisherAggregateFolder Folder { get; init; }

        public required object StreamId { get; init; }

        public required FisherStreamRow Stream { get; init; }
    }

    /// <summary>A stepper read's source, or why there is none: a refusal, or a stream that is not there.</summary>
    private sealed record StepOpening(string TypeName, StepSource? Source, EventDataError? Error, AggregateMissingReason? Missing)
    {
        public static StepOpening Refused(string typeName, string message) => new(typeName, null, new EventDataError(message, null, false), null);

        public static StepOpening NotThere(string typeName) => new(typeName, null, null, AggregateMissingReason.StreamMissing);
    }

    /// <summary>One walk's result: the window's steps, the aggregate before them, and where the walk stopped.</summary>
    private sealed class StepRun
    {
        public List<AggregateStep> Steps { get; } = [];

        public string? StateBefore { get; set; }

        public bool HasMore { get; set; }

        public AggregateStepMode Mode { get; set; }

        public string? ModeReason { get; set; }

        public long? LastBefore { get; set; }

        public long? PrefixFailure { get; set; }

        public long? StoppedAt { get; set; }

        public string? Refusal { get; set; }

        public long? RefusedAt { get; set; }

        public StepRun Refused(FisherAggregateWalk walk, string reason, long version)
        {
            Refusal = reason;
            RefusedAt = version;
            Mode = walk.Mode;
            ModeReason = walk.ModeReason;

            return this;
        }
    }
}
