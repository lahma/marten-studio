using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;

namespace DataStudio.Wolverine.Services;

/// <summary>What a write on dead letters is aimed at.</summary>
internal enum WolverineWriteScope
{
    /// <summary>One dead letter, by its id (its page).</summary>
    One,

    /// <summary>The rows selected on a page of the list: at most a page, named by their ids.</summary>
    Selected,
}

/// <summary>How a write ended, as the audit says it (events 9700 and 9701).</summary>
internal enum WolverineWriteOutcome
{
    /// <summary>Wolverine ran it.</summary>
    Succeeded,

    /// <summary>It was tried and did not finish, the store could not be read first, or the host's write hook failed before it.</summary>
    Failed,

    /// <summary>Nothing was written: nothing (or too much) was named, or only archived rows were, the visitor left first, or the host's write hook did not run it (#313).</summary>
    NotRun,

    /// <summary>The operation was sent and did not answer in time, the store could not be reached while it ran, or the host's write hook failed after it: the change may stand.</summary>
    Unknown,

    /// <summary>A replay gate of the host refused the replay (#254), or asked for a confirmation that was not given (#314): nothing was marked.</summary>
    Refused,
}

/// <summary>What a write returns to the page.</summary>
internal enum WolverineWriteStatus
{
    /// <summary>Wolverine ran it.</summary>
    Done,

    /// <summary>The capability is off, or a master switch is on.</summary>
    NotAvailable,

    /// <summary>The store or the dead letter is missing, or the visitor may not write it: they read alike.</summary>
    NotFound,

    /// <summary>Nothing was written: no dead letter, too many or only archived ones were named, or the host's write hook did not run it.</summary>
    Rejected,

    /// <summary>The write, or the read before it, did not finish.</summary>
    Failed,

    /// <summary>The operation did not answer in time, the store could not be reached while it ran, or the host's write hook failed after it: the change may stand, so the page reloads.</summary>
    Unknown,

    /// <summary>A replay gate of the host refused the replay, or asked for a confirmation that was not given, so nothing was marked: the sentence names the types and the reasons.</summary>
    Refused,
}

/// <summary>What the visitor was shown and ticked before the replay of one dead letter (#314). It is made by <see cref="WolverineDeadLetterWrites.OfferConfirmationAsync" /> and good for that dead letter only.</summary>
/// <param name="Store">The store's address as the catalog lists it.</param>
/// <param name="Id">The dead letter.</param>
/// <param name="ReceivedAt">The endpoint it was received at: another dead letter may have the same id (<see cref="IWolverineDurabilityParts.OneIdAtSeveralEndpoints" />).</param>
/// <param name="Lines">The host's lines as they were shown.</param>
internal sealed record WolverineReplayConfirmed(string Store, Guid Id, string? ReceivedAt, IReadOnlyList<string> Lines)
{
    /// <summary>The lines as the audit record keeps them, one per line.</summary>
    public string Text => string.Join('\n', Lines);
}

/// <summary>What the page is given to show when a replay has to be confirmed: the lines, or why there are none; neither when it no longer has to be.</summary>
/// <param name="ToConfirm">The lines, for the request to carry once the visitor ticked them.</param>
/// <param name="Problem">Why the dead letter cannot be replayed now, as a sentence.</param>
internal sealed record WolverineConfirmationOffer(WolverineReplayConfirmed? ToConfirm, string? Problem)
{
    /// <summary>The gates allow the replay as it is.</summary>
    public static WolverineConfirmationOffer NotNeeded { get; } = new(null, null);

    /// <summary>Nothing can be confirmed.</summary>
    /// <param name="problem">Why, as a sentence.</param>
    public static WolverineConfirmationOffer Of(string problem) => new(null, problem);
}

/// <summary>A write the visitor asked for: what it does, to which store (as the visitor's address spells it, which is never trusted) and to what.</summary>
/// <param name="Capability">Replay or discard.</param>
/// <param name="Store">The store as the visitor's address spells it.</param>
/// <param name="Scope">One dead letter or the selected rows.</param>
/// <param name="Ids">The dead letter, or the rows selected.</param>
/// <param name="ArchivedIds">
/// Of <paramref name="Ids" />, the ones the page's own rows say are archived, which a replay of selected rows leaves out (Wolverine skips an archived dead letter by id and marks nothing). The claim only ever narrows a replay: an id
/// named here that is not archived is not replayed, and one left out that is archived is skipped by Wolverine itself, so a wrong claim can never write more than was selected. A discard ignores it.
/// </param>
/// <param name="Confirmed">What the visitor confirmed before the replay of one dead letter; it counts for that dead letter only, and never for selected rows.</param>
/// <param name="ReceivedAt">
/// The endpoint of the one dead letter the visitor was shown, or of every row selected. Where one id may be a dead letter at several, the write is held to it, and is not run when another one is read; <see langword="null" /> when the page
/// knows none, or the rows selected are of several.
/// </param>
internal sealed record WolverineWriteRequest(
    WolverineCapability Capability,
    string? Store,
    WolverineWriteScope Scope,
    IReadOnlyList<Guid> Ids,
    IReadOnlyList<Guid>? ArchivedIds = null,
    WolverineReplayConfirmed? Confirmed = null,
    string? ReceivedAt = null)
{
    /// <summary>A write on one dead letter.</summary>
    /// <param name="capability">Replay or discard.</param>
    /// <param name="store">The store as the address spells it.</param>
    /// <param name="id">The dead letter.</param>
    /// <param name="confirmed">What the visitor confirmed before a replay, if anything.</param>
    /// <param name="receivedAt">The endpoint of the dead letter the visitor was shown (see <see cref="ReceivedAt" />).</param>
    public static WolverineWriteRequest OfOne(WolverineCapability capability, string? store, Guid id, WolverineReplayConfirmed? confirmed = null, string? receivedAt = null) =>
        new(capability, store, WolverineWriteScope.One, [id], Confirmed: confirmed, ReceivedAt: receivedAt);

    /// <summary>A write on the rows selected on a page.</summary>
    /// <param name="capability">Replay or discard.</param>
    /// <param name="store">The store as the address spells it.</param>
    /// <param name="ids">The rows.</param>
    /// <param name="archivedIds">Of <paramref name="ids" />, the rows the page knows to be archived (see <see cref="ArchivedIds" />); <see langword="null" /> for none.</param>
    /// <param name="receivedAt">The endpoint every one of the rows was received at, or <see langword="null" /> when they are of several (see <see cref="ReceivedAt" />).</param>
    public static WolverineWriteRequest OfSelected(WolverineCapability capability, string? store, IReadOnlyList<Guid> ids, IReadOnlyList<Guid>? archivedIds = null, string? receivedAt = null) =>
        new(capability, store, WolverineWriteScope.Selected, ids, archivedIds, ReceivedAt: receivedAt);
}

/// <summary>What a write answered: its status, the one sentence a page shows where the action was, and the count.</summary>
/// <param name="Status">What happened.</param>
/// <param name="Sentence">The outcome in one sentence.</param>
/// <param name="Affected">How many Wolverine affected, or <see langword="null" /> when it did not report.</param>
/// <param name="AuditFailed">Whether a sink of the host's did not take the audit record: the sentence says so, and what was written stands.</param>
internal sealed record WolverineWriteResult(WolverineWriteStatus Status, string Sentence, int? Affected = null, bool AuditFailed = false)
{
    /// <summary>Whether Wolverine ran it.</summary>
    public bool Succeeded => Status == WolverineWriteStatus.Done;
}

/// <summary>What a write was, for the audit: the one record the ring, the log and the host's sinks are all written from.</summary>
/// <param name="Capability">Replay or discard.</param>
/// <param name="Store">The store's address as the catalog lists it.</param>
/// <param name="TenantId">The tenant the write named, or <see langword="null" />.</param>
/// <param name="Scope">What it was aimed at.</param>
/// <param name="ScopeName">The scope's word in the log.</param>
/// <param name="Target">The dead letter's id, or how many rows were selected: the ring's target and the log's.</param>
/// <param name="Ids">The dead letter, or the rows named.</param>
internal sealed record WolverineWriteAudit(WolverineCapability Capability, string Store, string? TenantId, WolverineWriteScope Scope, string ScopeName, string Target, IReadOnlyList<Guid> Ids)
{
    /// <summary>The distinct message types of <see cref="Ids" />, as far as they were read (#316).</summary>
    public IReadOnlyList<string> MessageTypes { get; init; } = [];

    /// <summary>The lines the visitor confirmed, when the request carried them for this dead letter (#314); otherwise <see langword="null" />.</summary>
    public string? Confirmation { get; init; }

    /// <summary>What was done, as the host is told it.</summary>
    public WolverineAuditAction Action => Capability == WolverineCapability.ReplayDeadLetters ? WolverineAuditAction.Replay : WolverineAuditAction.Discard;

    /// <summary>The store, the tenant and the capability, as the host is told them.</summary>
    public WolverineStoreResource Resource => new(Store, TenantId, Capability.ToString());

    /// <summary>What it was aimed at, as the host is told it.</summary>
    public WolverineAuditTarget AuditTarget => Scope == WolverineWriteScope.One ? WolverineAuditTarget.One : WolverineAuditTarget.Selected;
}

/// <summary>
/// The module's only writes (D57, hard rules 5 and 18): replay and discard of dead letters, each over one dead letter or the rows selected on a page. The order is fixed, and each step refuses
/// before the next one runs: the capability (<see cref="WolverineCapabilityGuard.Require" />), the store from the catalog (never the visitor's spelling), the authorization (the store policy and then the write policy, with the
/// capability named), for a replay the host's replay gates (each message type and endpoint the replay would touch, read first for selected rows) and what they ask the visitor to confirm, the operation (inside the host's write hook), and the audit entry, written when it ran, when it failed, when it was refused and when it was not run. The pages only hide or disable
/// the controls: the service is what refuses.
/// </summary>
/// <remarks>
/// Wolverine is asked on the store's own <c>IDeadLetters</c> (never a composite's) with <c>ReplayMatchingAsync</c> or <c>DiscardMatchingAsync</c>, and never with <c>ReplayAsync</c>, <c>DiscardAsync</c>, <c>EditAndReplayAsync</c>,
/// <c>ArchiveMatchingAsync</c> or <c>RestoreMatchingAsync</c>. Dead letters are named by their ids, and by the endpoint they were received at in an application where one id may be a dead letter at several
/// (<see cref="IWolverineDurabilityParts.OneIdAtSeveralEndpoints" />), so that the statement touches no row the gates were not asked about. A query with no ids would match
/// everything, so a write that names none is refused before Wolverine is asked.
/// </remarks>
/// <param name="catalog">The stores Wolverine holds.</param>
/// <param name="capabilities">Whether a capability is on.</param>
/// <param name="authorization">The module's policies.</param>
/// <param name="deadLetters">The reads: the whole-store question and the dead letter by its id.</param>
/// <param name="reads">The runner every call of a store goes through.</param>
/// <param name="actions">The audit entries.</param>
/// <param name="gates">The host's replay gates, asked before a replay runs (#254).</param>
/// <param name="confirmations">What the visitor confirms before a replay a gate asks to have confirmed (#314).</param>
/// <param name="hooks">The host's own step around the operation (#313).</param>
/// <param name="durability">Whether an id names one row.</param>
internal sealed class WolverineDeadLetterWrites(
    WolverineStoreCatalog catalog,
    WolverineCapabilityGuard capabilities,
    WolverineAuthorization authorization,
    WolverineDeadLettersService deadLetters,
    WolverineReads reads,
    WolverineActionLog actions,
    WolverineReplayGates gates,
    WolverineReplayConfirmations confirmations,
    WolverineWriteHooks hooks,
    IWolverineDurabilityParts durability)
{
    /// <summary>The most dead letters a write on selected rows takes: a page of the list.</summary>
    public const int MaxSelected = WolverineDeadLettersService.PageSize;

    /// <summary>The most refused message types a sentence names; the count of the rest follows.</summary>
    internal const int RefusalsNamed = 3;

    /// <summary>
    /// What the visitor has to confirm before one dead letter is replayed whose gate asks for it (#314), asked for when they press Replay. It passes the checks a replay does, in the same order (the capability, the store, the policies, the archive and
    /// the gates), before the host is asked: a refusal by a capability or a policy is audited as a replay's is, and nothing else is, since nothing was tried yet.
    /// </summary>
    /// <param name="store">The store as the visitor's address spells it.</param>
    /// <param name="id">The dead letter.</param>
    /// <param name="receivedAt">The endpoint of the dead letter the visitor was shown (see <see cref="WolverineWriteRequest.ReceivedAt" />).</param>
    /// <param name="cancellationToken">Abandons the question: the dialog closed, or the page was left.</param>
    public async Task<WolverineConfirmationOffer> OfferConfirmationAsync(string? store, Guid id, string? receivedAt, CancellationToken cancellationToken)
    {
        const WolverineCapability capability = WolverineCapability.ReplayDeadLetters;
        string target = id.ToString("D", CultureInfo.InvariantCulture);

        if (!Admits(capability, store, target, out WolverineStoreEntry? entry, out WolverineWriteResult? refused))
        {
            return WolverineConfirmationOffer.Of(refused.Sentence);
        }

        WolverineOneRead one = await ReadOneAsync(entry, capability, id, target, cancellationToken);

        if (one.Failure is { } failure)
        {
            return WolverineConfirmationOffer.Of(WolverineText.ConfirmationReadFailed(WolverineDisplay.Failure(failure)));
        }

        if (one.Loaded is not { } loaded)
        {
            return WolverineConfirmationOffer.Of(WolverineText.WriteNotFound);
        }

        WolverineReplaySubject subject = WolverineDeadLettersService.SubjectOf(loaded);

        if (IsAnotherEndpoint(receivedAt, subject))
        {
            return WolverineConfirmationOffer.Of(WolverineText.WriteAnotherEndpoint);
        }

        if (loaded.Archived)
        {
            return WolverineConfirmationOffer.Of(WolverineText.ReplayArchivedOneFirst);
        }

        WolverineReplayAnswers answers = await gates.CheckAsync([subject], entry.Store, loaded.TenantId, logFailures: true, cancellationToken);

        if (answers.Refused.Count > 0)
        {
            return WolverineConfirmationOffer.Of(WolverineText.ReplayRefusedHint(WolverineReplayGates.Describe(answers.Refused, RefusalsNamed)));
        }

        if (answers.ToConfirm.Count == 0)
        {
            return WolverineConfirmationOffer.NotNeeded;
        }

        IReadOnlyList<string> lines = await confirmations.DescribeAsync(entry.Store, loaded.TenantId, id, subject.MessageType, cancellationToken);

        return lines.Count == 0
            ? WolverineConfirmationOffer.Of(WolverineText.CannotConfirm)
            : new WolverineConfirmationOffer(new WolverineReplayConfirmed(entry.Store, id, subject.ReceivedAt, lines), null);
    }

    /// <summary>Replays or discards dead letters, in the order of the class's summary.</summary>
    /// <param name="request">What the visitor asked for.</param>
    /// <param name="cancellationToken">Abandons the write until the operation starts; from step 5 on it is not passed on, so that a write the visitor confirmed always reaches its audit entry (hard rule 5).</param>
    public async Task<WolverineWriteResult> WriteAsync(WolverineWriteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        WolverineCapability capability = request.Capability;
        bool one = request.Scope == WolverineWriteScope.One;
        bool replay = capability == WolverineCapability.ReplayDeadLetters;
        string target = Target(request);

        // 1 and 2. The capability, then the store from the catalog.
        if (!Admits(capability, request.Store, target, out WolverineStoreEntry? entry, out WolverineWriteResult? refused))
        {
            return refused;
        }

        // The record every outcome below is written from; the tenant, the message types and the confirmation join it as they become known.
        Guid[] named = [.. request.Ids.Where(static x => x != Guid.Empty).Distinct()];
        WolverineWriteAudit audit = new(capability, entry.Store, null, request.Scope, ScopeName(request.Scope), target, named);

        // What is known of the dead letters named, by their ids; null until something needed it and it was read.
        IReadOnlyDictionary<Guid, WolverineReplaySubject>? subjects = null;

        // The endpoint the statement is held to, where one id may be a dead letter at several: the one the rows selected were shown at, or that of the one dead letter read below.
        string? receivedAt = durability.OneIdAtSeveralEndpoints ? request.ReceivedAt : null;

        // 3. The authorization: the store policy, then the write policy with the capability named.
        if (one)
        {
            Guid id = request.Ids.Count == 1 ? request.Ids[0] : Guid.Empty;
            WolverineOneRead read = await ReadOneAsync(entry, capability, id, target, cancellationToken);

            if (read.Failure is { } readFailure)
            {
                return await FailedAsync(audit, readFailure);
            }

            if (read.Loaded is not { } loaded)
            {
                return NotFound();
            }

            WolverineReplaySubject subject = WolverineDeadLettersService.SubjectOf(loaded);
            subjects = new Dictionary<Guid, WolverineReplaySubject> { [id] = subject };
            receivedAt = durability.OneIdAtSeveralEndpoints ? subject.ReceivedAt : null;
            audit = audit with
            {
                TenantId = loaded.TenantId,
                MessageTypes = [subject.MessageType],
                Confirmation = replay && request.Confirmed is { Lines.Count: > 0 } confirmed && confirmed.Id == id && string.Equals(confirmed.Store, entry.Store, StringComparison.Ordinal)
                    && string.Equals(confirmed.ReceivedAt, subject.ReceivedAt, StringComparison.Ordinal) ? confirmed.Text : null,
            };

            // Wolverine reads by the id alone, so the row read now may be another endpoint's than the one the visitor was shown and asked to write.
            if (IsAnotherEndpoint(request.ReceivedAt, subject))
            {
                return await NotRunAsync(audit, "another endpoint", WolverineText.AuditAnotherEndpoint, WolverineText.WriteAnotherEndpoint);
            }

            // Wolverine's replay skips an archived dead letter by id and marks nothing: read back from the row itself, the one is refused, never "replayed" as nothing.
            if (replay && loaded.Archived)
            {
                return await NotRunAsync(audit, "archived", WolverineText.AuditArchivedRowsNotReplayed, WolverineText.ReplayArchivedFirst);
            }
        }
        else
        {
            WolverineRowAccess access = await deadLetters.AccessAsync(entry, cancellationToken);
            audit = audit with { TenantId = access == WolverineRowAccess.Tenant ? entry.ExclusiveTenant : null };

            if (!await authorization.MayWriteRowsAsync(entry, access, capability, cancellationToken))
            {
                actions.RecordStoreDenied(entry.Store, audit.TenantId, capability.ToString(), target, capability);

                return NotFound();
            }
        }

        // From here to the operation the caller may leave: a visitor who has gone after the authorization passed has asked for a write that was not run, and the audit says so once.
        Guid[] ids = named;

        try
        {
            // A replay of selected rows leaves the archived ones out (the page's own rows say which): Wolverine skips them by id and marks nothing, so none is sent, and a replay whose every row is archived is refused.
            if (!one && replay && request.ArchivedIds is { Count: > 0 } archivedIds)
            {
                HashSet<Guid> archived = [.. archivedIds];
                ids = [.. ids.Where(x => !archived.Contains(x))];
            }

            if (!one && named.Length > 0 && ids.Length == 0)
            {
                return await NotRunAsync(audit, "archived", WolverineText.AuditArchivedRowsNotReplayed, WolverineText.ReplayArchivedFirst);
            }

            // What is named: a query with no ids matches everything, so a write on ids names at least one and at most a page.
            if (named.Length is 0 || named.Length > MaxSelected)
            {
                return await NotRunAsync(audit, "rejected", WolverineText.AuditNothingRun, named.Length > MaxSelected ? WolverineText.TooManySelected(WolverineDisplay.Number(MaxSelected)) : WolverineText.NothingSelected);
            }

            // The rows selected are read before the write for what needs their types: the gates of a replay (which need no more than the rows it sends), and the host's audit record and hook (a discard deletes the rows). With none
            // of them registered nothing more is read. A read is never selected by message ids (hard rule 18): each is read by its id, one after the other, under one runner.
            bool gated = replay && gates.Any;

            if (!one && (gated || actions.HasSinks || hooks.Any))
            {
                Guid[] wanted = actions.HasSinks ? named : ids;
                WolverineReadResult<IReadOnlyDictionary<Guid, WolverineReplaySubject>> read = await reads.RunAsync(entry.Store, token => WolverineDeadLettersService.SubjectsOfAsync(entry, wanted, token), cancellationToken);

                // A gate that cannot be asked allows nothing; a record without the types is still a record, and no reason to keep an operator from the write.
                if (gated && read.Failure is { } typesFailure)
                {
                    return await FailedAsync(audit, typesFailure);
                }

                subjects = read.Value;
                audit = audit with { MessageTypes = TypesOf(subjects, named) };
            }

            // 4. The host's replay gates (#254), asked about every message type and endpoint the replay would touch, before Wolverine is called.
            if (gated)
            {
                // Only what was read is sent: a row that was gone, and is back under its id by the time the statement runs, is one no gate was asked about.
                ids = [.. ids.Where(subjects!.ContainsKey)];
                WolverineReplaySubject[] touched = [.. ids.Select(x => subjects[x])];

                if (touched.Length == 0)
                {
                    // Every row named is gone: Wolverine would skip them all, and no gate was asked about anything.
                    bool recorded = await actions.RecordWrittenAsync(audit, null, WolverineWriteOutcome.NotRun, "not found", WolverineText.AuditNoneNamedExists);

                    return Finish(NotFound(), recorded);
                }

                if (!one && durability.OneIdAtSeveralEndpoints)
                {
                    // One statement cannot pair each id with its endpoint, and an id alone may name a row at an endpoint that was not read: the rows of one endpoint are sent, held to it, and a mixed selection is not. The gates
                    // are asked about what was read, so a row read at another endpoint than it was selected at is not replayed on their answer.
                    if (touched.Any(x => IsAnotherEndpoint(receivedAt, x)))
                    {
                        return await NotRunAsync(audit, "another endpoint", WolverineText.AuditAnotherEndpoint, WolverineText.ReplayedNoneAnotherEndpoint);
                    }

                    string?[] endpoints = [.. touched.Select(static x => x.ReceivedAt).Distinct(StringComparer.Ordinal)];

                    if (endpoints.Length > 1)
                    {
                        return await NotRunAsync(audit, "several endpoints", WolverineText.AuditSeveralEndpoints, WolverineText.ReplayedNoneSeveralEndpoints);
                    }

                    receivedAt = endpoints[0];
                }

                WolverineReplayAnswers answers = await gates.CheckAsync(touched, entry.Store, audit.TenantId, logFailures: true, cancellationToken);

                if (answers.Refused.Count > 0)
                {
                    return await RefusedAsync(
                        audit,
                        "refused",
                        WolverineText.AuditReplayRefused(WolverineReplayGates.Names(answers.Refused, RefusalsNamed)),
                        answers.Refused,
                        WolverineText.ReplayRefused(WolverineReplayGates.Describe(answers.Refused, RefusalsNamed)));
                }

                // A replay a gate wants confirmed runs for one dead letter, and only with the lines its visitor was shown (#314): the page's checkbox is a convenience, and this is the check.
                if (answers.ToConfirm.Count > 0 && audit.Confirmation is null)
                {
                    string described = WolverineReplayGates.Describe(answers.ToConfirm, RefusalsNamed);

                    return await RefusedAsync(
                        audit,
                        "not confirmed",
                        WolverineText.AuditReplayNotConfirmed(WolverineReplayGates.Names(answers.ToConfirm, RefusalsNamed)),
                        answers.ToConfirm,
                        one ? WolverineText.ReplayNotConfirmed(described) : WolverineText.ReplayOneByOne(described));
                }
            }

            // A visitor who has left by now is told so: nothing has been written, and nothing is from here on abandoned.
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await actions.RecordWrittenAsync(audit, null, WolverineWriteOutcome.NotRun, "abandoned", WolverineText.AuditAbandoned);

            throw;
        }

        // 5. The operation: one statement, on the store's own dead letters, inside the host's write hook when it has one (#313). From here the caller's token is not passed on (a page left, a closed tab and Back cancel it): Npgsql's
        // cancel request can lose the race, so the statement may commit, and a write that may have run must reach its audit entry whatever the visitor does. The only cancellation of the two is the runner's own QueryTimeout.
        WolverineWriteContext context = new()
        {
            Action = audit.Action,
            Resource = audit.Resource,
            Target = audit.AuditTarget,
            Ids = [.. ids],
            MessageTypes = TypesOf(subjects, ids),
            Confirmation = audit.Confirmation,
        };

        WolverineReadResult<WolverineHookedWrite> run = await reads.RunAsync(
            entry.Store,
            budget => hooks.RunAsync(context, token => OperateAsync(entry, capability, QueryOf(ids, receivedAt), token), budget),
            CancellationToken.None);

        if (run.Failure is { } failure)
        {
            // A statement that timed out, whose connection was lost or that failed with anything but a server's answer (a SQLSTATE) may have committed: only a server's refusal proves it did not run.
            return failure is WolverineReadFailure.TimedOut or WolverineReadFailure.Unreachable || !WolverineReads.IsServerError(run.Error)
                ? await MayHaveRunAsync(audit, failure)
                : await FailedAsync(audit, failure);
        }

        // 6. The audit entry.
        string gerund = AuditAction(capability, past: false);

        switch (run.Value!.Outcome)
        {
            case WolverineHookOutcome.Skipped:
                return await NotRunAsync(audit, "hook skipped", WolverineText.AuditSkippedByHook, WolverineText.WriteSkippedByHook(gerund));

            case WolverineHookOutcome.FailedBefore:
                return Finish(
                    new WolverineWriteResult(WolverineWriteStatus.Failed, WolverineText.WriteHookFailedBefore(gerund)),
                    await actions.RecordWrittenAsync(audit, null, WolverineWriteOutcome.Failed, "hook failed", WolverineText.AuditHookFailedBefore(gerund)));

            case WolverineHookOutcome.FailedAfter:
                return Finish(
                    new WolverineWriteResult(WolverineWriteStatus.Unknown, WolverineText.WriteHookFailedAfter(gerund)),
                    await actions.RecordWrittenAsync(audit, null, WolverineWriteOutcome.Unknown, "hook failed", WolverineText.AuditHookFailedAfter(gerund)));
        }

        int? affected = run.Value.Affected;
        string done = AuditAction(capability, past: true);
        bool audited = await actions.RecordWrittenAsync(audit, affected, WolverineWriteOutcome.Succeeded, "none", WolverineText.AuditDone(done, affected is { } n ? WolverineDisplay.Number(n) : WolverineText.NotReported));

        return Finish(new WolverineWriteResult(WolverineWriteStatus.Done, Sentence(capability, affected), affected), audited);
    }

    /// <summary>Steps 1 and 2, for a write and for the question before one: the capability is on, and the store is one of the catalog's (the visitor's spelling only finds it). A refusal is audited here.</summary>
    private bool Admits(WolverineCapability capability, string? store, string target, [NotNullWhen(true)] out WolverineStoreEntry? entry, [NotNullWhen(false)] out WolverineWriteResult? refused)
    {
        entry = Find(store);
        string auditStore = entry?.Store ?? WolverineText.UnknownStore;

        try
        {
            capabilities.Require(capability);
        }
        catch (WolverineCapabilityDeniedException denied)
        {
            actions.RecordCapabilityDenied(auditStore, null, denied, capability.ToString(), target);
            refused = new WolverineWriteResult(WolverineWriteStatus.NotAvailable, denied.VisitorText);

            return false;
        }

        if (entry is null)
        {
            actions.RecordStoreDenied(auditStore, null, capability.ToString(), target, capability);
            refused = NotFound();

            return false;
        }

        refused = null;

        return true;
    }

    /// <summary>Step 3 for one dead letter: it is read by its id, and the store policy and then the write policy are asked with its own tenant. A missing one and a refused one read alike, and are audited here.</summary>
    private async Task<WolverineOneRead> ReadOneAsync(WolverineStoreEntry entry, WolverineCapability capability, Guid id, string target, CancellationToken cancellationToken)
    {
        WolverineLoadedDeadLetter? loaded = null;

        if (id != Guid.Empty)
        {
            WolverineReadResult<WolverineLoadedDeadLetter?> read = await reads.RunAsync(entry.Store, token => WolverineDeadLettersService.LoadOneAsync(entry, id, token), cancellationToken);

            if (read.Failure is { } failure)
            {
                return new WolverineOneRead(null, failure);
            }

            loaded = read.Value;
        }

        if (loaded is null || !await authorization.MayWriteOneAsync(entry, loaded.TenantId, capability, cancellationToken))
        {
            actions.RecordStoreDenied(entry.Store, loaded?.TenantId, capability.ToString(), target, capability);

            return new WolverineOneRead(null, null);
        }

        return new WolverineOneRead(loaded, null);
    }

    /// <summary>The distinct message types of these dead letters, as far as they were read.</summary>
    private static string[] TypesOf(IReadOnlyDictionary<Guid, WolverineReplaySubject>? subjects, Guid[] ids) =>
        subjects is null ? [] : [.. ids.Where(subjects.ContainsKey).Select(x => subjects[x].MessageType).Distinct(StringComparer.Ordinal)];

    /// <summary>The query a write on ids sends: those ids, at that endpoint when one is given, and nothing else (a query with no ids matches everything, so an empty list is never given).</summary>
    /// <param name="ids">The dead letters named.</param>
    /// <param name="receivedAt">The endpoint they were received at, exactly as Wolverine stored it, or <see langword="null" /> where the ids are enough.</param>
    internal static DeadLetterEnvelopeQuery QueryOf(Guid[] ids, string? receivedAt = null)
    {
        DeadLetterEnvelopeQuery query = new(ids);

        if (receivedAt is not null)
        {
            query.ReceivedAt = receivedAt;
        }

        return query;
    }

    /// <summary>Whether Wolverine, which reads by the id alone, answered with the same message's dead letter at another endpoint than the one the visitor was shown.</summary>
    private bool IsAnotherEndpoint(string? shown, WolverineReplaySubject read) =>
        shown is not null && durability.OneIdAtSeveralEndpoints && !string.Equals(shown, read.ReceivedAt, StringComparison.Ordinal);

    private WolverineStoreEntry? Find(string? store)
    {
        if (store is null)
        {
            return null;
        }

        foreach (WolverineStoreEntry entry in catalog.Stores().Stores)
        {
            if (string.Equals(entry.Store, store, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    private static async Task<int?> OperateAsync(WolverineStoreEntry entry, WolverineCapability capability, DeadLetterEnvelopeQuery query, CancellationToken cancellationToken)
    {
        IDeadLetters store = entry.MessageStore.DeadLetters;

        Task<DeadLetterOperationResult> write = capability == WolverineCapability.ReplayDeadLetters
            ? store.ReplayMatchingAsync(query, cancellationToken)
            : store.DiscardMatchingAsync(query, cancellationToken);

        // Wolverine's own task is awaited as a plain Task, so that no type of its is in the compiler's awaiter machinery; a write abandoned at the timeout is one statement, and the audit says it failed.
        await WolverineDeadLettersService.Observed(write).WaitAsync(cancellationToken).ConfigureAwait(false);

        return write.Result.Affected;
    }

    private async Task<WolverineWriteResult> NotRunAsync(WolverineWriteAudit write, string kind, string message, string sentence)
    {
        bool recorded = await actions.RecordWrittenAsync(write, null, WolverineWriteOutcome.NotRun, kind, message);

        return Finish(new WolverineWriteResult(WolverineWriteStatus.Rejected, sentence), recorded);
    }

    private async Task<WolverineWriteResult> RefusedAsync(WolverineWriteAudit write, string kind, string message, IReadOnlyList<WolverineReplayAnswer> because, string sentence)
    {
        bool recorded = await actions.RecordWrittenAsync(write, null, WolverineWriteOutcome.Refused, kind, message, WolverineReplayGates.Lines(because));

        return Finish(new WolverineWriteResult(WolverineWriteStatus.Refused, sentence), recorded);
    }

    private async Task<WolverineWriteResult> FailedAsync(WolverineWriteAudit write, WolverineReadFailure failure)
    {
        string kind = failure.ToString();
        string gerund = AuditAction(write.Capability, past: false);

        bool recorded = await actions.RecordWrittenAsync(write, null, WolverineWriteOutcome.Failed, kind, WolverineText.AuditFailed(gerund, kind));

        return Finish(new WolverineWriteResult(WolverineWriteStatus.Failed, WolverineText.WriteFailed(gerund, WolverineDisplay.Failure(failure))), recorded);
    }

    private async Task<WolverineWriteResult> MayHaveRunAsync(WolverineWriteAudit write, WolverineReadFailure failure)
    {
        string kind = failure.ToString();
        string gerund = AuditAction(write.Capability, past: false);

        bool recorded = await actions.RecordWrittenAsync(write, null, WolverineWriteOutcome.Unknown, kind, WolverineText.AuditMayHaveRun(gerund, kind));

        return Finish(new WolverineWriteResult(WolverineWriteStatus.Unknown, WolverineText.WriteMayHaveRun(gerund)), recorded);
    }

    /// <summary>The page's one sentence says the action ran and the application's audit record could not be written, when a sink of the host's did not take it: what was written stands.</summary>
    private static WolverineWriteResult Finish(WolverineWriteResult result, bool recorded) =>
        recorded ? result : result with { Sentence = result.Sentence + " " + WolverineText.AuditRecordFailed, AuditFailed = true };

    private static WolverineWriteResult NotFound() => new(WolverineWriteStatus.NotFound, WolverineText.WriteNotFound);

    private static string Sentence(WolverineCapability capability, int? affected)
    {
        if (affected is not { } count)
        {
            return capability == WolverineCapability.ReplayDeadLetters ? WolverineText.MarkedReplayableUnreported : WolverineText.DiscardedUnreported;
        }

        string number = WolverineDisplay.Number(count);
        string noun = WolverineDisplay.Noun(count, WolverineText.DeadLetterNoun, WolverineText.DeadLettersNoun);

        return capability == WolverineCapability.ReplayDeadLetters ? WolverineText.MarkedReplayable(number, noun) : WolverineText.DiscardedCount(number, noun);
    }

    private static string AuditAction(WolverineCapability capability, bool past) => capability == WolverineCapability.ReplayDeadLetters
        ? (past ? WolverineText.AuditReplayed : WolverineText.AuditReplaying)
        : (past ? WolverineText.AuditDiscarded : WolverineText.AuditDiscarding);

    private static string ScopeName(WolverineWriteScope scope) => scope == WolverineWriteScope.One ? WolverineText.ScopeOne : WolverineText.ScopeSelected;

    private static string Target(WolverineWriteRequest request) => request.Scope == WolverineWriteScope.One
        ? (request.Ids.Count == 1 ? request.Ids[0].ToString("D", CultureInfo.InvariantCulture) : string.Empty)
        : WolverineText.AuditSelected(WolverineDisplay.Number(request.Ids.Where(static x => x != Guid.Empty).Distinct().Count()));

    /// <summary>One dead letter read for a write by a visitor who may write it; neither value for one that is missing or refused.</summary>
    private sealed record WolverineOneRead(WolverineLoadedDeadLetter? Loaded, WolverineReadFailure? Failure);
}
