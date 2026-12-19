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

    /// <summary>Every dead letter the list's filter matches, which the visitor confirmed by its count.</summary>
    Filter,
}

/// <summary>How a write ended, as the audit says it (events 9700 and 9701).</summary>
internal enum WolverineWriteOutcome
{
    /// <summary>Wolverine ran it.</summary>
    Succeeded,

    /// <summary>It was tried and did not finish, or the store could not be read first.</summary>
    Failed,

    /// <summary>Nothing was written: the count had changed, or nothing (or too much) was named.</summary>
    NotRun,

    /// <summary>The operation was sent and did not answer in time, or the store could not be reached while it ran: the statement may have run.</summary>
    Unknown,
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

    /// <summary>Nothing was written because no dead letter, or too many, were named.</summary>
    Rejected,

    /// <summary>Nothing was written because the matching count differs from the one the visitor confirmed.</summary>
    CountChanged,

    /// <summary>The write, or the read before it, did not finish.</summary>
    Failed,

    /// <summary>The operation did not answer in time, or the store could not be reached while it ran: it may have run, so the page reloads.</summary>
    Unknown,
}

/// <summary>A write the visitor asked for: what it does, to which store (as the visitor's address spells it, which is never trusted) and to what.</summary>
/// <param name="Capability">Replay or discard.</param>
/// <param name="Store">The store as the visitor's address spells it.</param>
/// <param name="Scope">One dead letter, the selected rows or a filtered set.</param>
/// <param name="Ids">The dead letter, or the rows selected; empty for a filtered set.</param>
/// <param name="Filter">The list's filter, for a filtered set.</param>
/// <param name="Confirmed">How many the visitor confirmed, for a filtered set.</param>
/// <param name="ArchivedIds">
/// Of <paramref name="Ids" />, the ones the page's own rows say are archived, which a replay of selected rows leaves out (Wolverine skips an archived dead letter by id and marks nothing). The claim only ever narrows a replay: an id
/// named here that is not archived is not replayed, and one left out that is archived is skipped by Wolverine itself, so a wrong claim can never write more than was selected. A discard ignores it.
/// </param>
internal sealed record WolverineWriteRequest(WolverineCapability Capability, string? Store, WolverineWriteScope Scope, IReadOnlyList<Guid> Ids, WolverineDeadLetterFilter? Filter, int Confirmed, IReadOnlyList<Guid>? ArchivedIds = null)
{
    /// <summary>A write on one dead letter.</summary>
    /// <param name="capability">Replay or discard.</param>
    /// <param name="store">The store as the address spells it.</param>
    /// <param name="id">The dead letter.</param>
    public static WolverineWriteRequest OfOne(WolverineCapability capability, string? store, Guid id) => new(capability, store, WolverineWriteScope.One, [id], null, 0);

    /// <summary>A write on the rows selected on a page.</summary>
    /// <param name="capability">Replay or discard.</param>
    /// <param name="store">The store as the address spells it.</param>
    /// <param name="ids">The rows.</param>
    /// <param name="archivedIds">Of <paramref name="ids" />, the rows the page knows to be archived (see <see cref="ArchivedIds" />); <see langword="null" /> for none.</param>
    public static WolverineWriteRequest OfSelected(WolverineCapability capability, string? store, IReadOnlyList<Guid> ids, IReadOnlyList<Guid>? archivedIds = null) => new(capability, store, WolverineWriteScope.Selected, ids, null, 0, archivedIds);

    /// <summary>A write on everything a filter matches.</summary>
    /// <param name="capability">Replay or discard.</param>
    /// <param name="store">The store as the address spells it.</param>
    /// <param name="filter">The list's filter.</param>
    /// <param name="confirmed">The count the visitor read and confirmed.</param>
    public static WolverineWriteRequest OfMatching(WolverineCapability capability, string? store, WolverineDeadLetterFilter filter, int confirmed) =>
        new(capability, store, WolverineWriteScope.Filter, [], filter, confirmed);
}

/// <summary>What a write answered: its status, the one sentence a page shows where the action was, and the counts.</summary>
/// <param name="Status">What happened.</param>
/// <param name="Sentence">The outcome in one sentence.</param>
/// <param name="Affected">How many Wolverine affected, or <see langword="null" /> when it did not report.</param>
/// <param name="CountNow">For a set whose count changed, the count now.</param>
internal sealed record WolverineWriteResult(WolverineWriteStatus Status, string Sentence, int? Affected = null, int? CountNow = null)
{
    /// <summary>Whether Wolverine ran it.</summary>
    public bool Succeeded => Status == WolverineWriteStatus.Done;
}

/// <summary>
/// The module's only writes (D57, hard rules 5 and 18): replay and discard of dead letters, each over one dead letter, the rows selected on a page or everything the list's filter matches. The order is fixed, and each step refuses
/// before the next one runs: the capability (<see cref="WolverineCapabilityGuard.Require" />), the store from the catalog (never the visitor's spelling), the authorization (the store policy and then the write policy, with the
/// capability named), for a filtered set the recount of what it matches, the operation, and the audit entry, written when it ran, when it failed, when it was refused and when it was not run. The pages only hide or disable
/// the controls: the service is what refuses.
/// </summary>
/// <remarks>
/// Wolverine is asked on the store's own <c>IDeadLetters</c> (never a composite's) with <c>ReplayMatchingAsync</c> or <c>DiscardMatchingAsync</c>, and never with <c>ReplayAsync</c>, <c>DiscardAsync</c>, <c>EditAndReplayAsync</c>,
/// <c>ArchiveMatchingAsync</c> or <c>RestoreMatchingAsync</c>. One dead letter and selected rows are named by their ids and by nothing else; a filtered set by the list's own filters, built by the function that builds the list's query, and never by
/// a header, a tenant or ids. A query with no ids would match everything, so a write on ids that names none is refused before Wolverine is asked.
/// </remarks>
/// <param name="catalog">The stores Wolverine holds.</param>
/// <param name="capabilities">Whether a capability is on.</param>
/// <param name="authorization">The module's policies.</param>
/// <param name="deadLetters">The reads: the whole-store question and the dead letter by its id.</param>
/// <param name="reads">The runner every call of a store goes through.</param>
/// <param name="actions">The audit entries.</param>
internal sealed class WolverineDeadLetterWrites(
    WolverineStoreCatalog catalog,
    WolverineCapabilityGuard capabilities,
    WolverineAuthorization authorization,
    WolverineDeadLettersService deadLetters,
    WolverineReads reads,
    WolverineActionLog actions)
{
    /// <summary>The most dead letters a write on selected rows takes: a page of the list.</summary>
    public const int MaxSelected = WolverineDeadLettersService.PageSize;

    /// <summary>Replays or discards dead letters, in the order of the class's summary.</summary>
    /// <param name="request">What the visitor asked for.</param>
    /// <param name="cancellationToken">Abandons the write until the operation starts; from step 5 on it is not passed on, so that a write the visitor confirmed always reaches its audit entry (hard rule 5).</param>
    public async Task<WolverineWriteResult> WriteAsync(WolverineWriteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        WolverineCapability capability = request.Capability;
        string action = capability.ToString();
        WolverineStoreEntry? entry = Find(request.Store);
        string auditStore = entry?.Store ?? WolverineText.UnknownStore;
        string scope = ScopeName(request.Scope);
        string filterWords = request.Scope == WolverineWriteScope.Filter && request.Filter is not null ? Words(request.Filter) : string.Empty;
        string target = Target(request, filterWords);
        int? confirmed = request.Scope == WolverineWriteScope.Filter ? request.Confirmed : null;

        // 1. The capability.
        try
        {
            capabilities.Require(capability);
        }
        catch (WolverineCapabilityDeniedException denied)
        {
            actions.RecordCapabilityDenied(auditStore, null, denied, action, target);

            return new WolverineWriteResult(WolverineWriteStatus.NotAvailable, denied.VisitorText);
        }

        // 2. The store, from the catalog: the visitor's spelling only finds it.
        if (entry is null)
        {
            actions.RecordStoreDenied(auditStore, null, action, target, capability);

            return NotFound();
        }

        // 3. The authorization: the store policy, then the write policy with the capability named.
        string? tenant;

        if (request.Scope == WolverineWriteScope.One)
        {
            Guid id = request.Ids.Count == 1 ? request.Ids[0] : Guid.Empty;

            if (id == Guid.Empty)
            {
                actions.RecordStoreDenied(entry.Store, null, action, target, capability);

                return NotFound();
            }

            WolverineReadResult<WolverineLoadedDeadLetter?> read = await reads.RunAsync(entry.Store, token => WolverineDeadLettersService.LoadOneAsync(entry, id, token), cancellationToken);

            if (read.Failure is { } readFailure)
            {
                return Failed(capability, entry, null, scope, target, filterWords, confirmed, readFailure);
            }

            if (read.Value is not { } loaded)
            {
                actions.RecordStoreDenied(entry.Store, null, action, target, capability);

                return NotFound();
            }

            tenant = loaded.TenantId;

            bool allowed = await authorization.IsAuthorizedAsync(entry.Store, tenant, capability, cancellationToken)
                || (tenant is null && entry.ExclusiveTenant is { } only && await authorization.IsAuthorizedAsync(entry.Store, only, capability, cancellationToken));

            if (!allowed)
            {
                actions.RecordStoreDenied(entry.Store, tenant, action, target, capability);

                return NotFound();
            }

            // Wolverine's replay skips an archived dead letter by id and marks nothing: read back from the row itself, the one is refused, never "replayed" as nothing.
            if (capability == WolverineCapability.ReplayDeadLetters && loaded.Archived)
            {
                actions.RecordWritten(capability, entry.Store, tenant, scope, target, target, confirmed, null, WolverineWriteOutcome.NotRun, "archived", WolverineText.AuditArchivedRowsNotReplayed);

                return new WolverineWriteResult(WolverineWriteStatus.Rejected, WolverineText.ReplayArchivedFirst);
            }
        }
        else
        {
            WolverineRowAccess access = await deadLetters.AccessAsync(entry, cancellationToken);
            tenant = access == WolverineRowAccess.Tenant ? entry.ExclusiveTenant : null;

            if (access == WolverineRowAccess.NeedsWholeStore || !await authorization.IsAuthorizedAsync(entry.Store, tenant, capability, cancellationToken))
            {
                actions.RecordStoreDenied(entry.Store, tenant, action, target, capability);

                return NotFound();
            }
        }

        // From here to the operation the caller may leave: a visitor who has gone after the authorization passed has asked for a write that was not run, and the audit says so once.
        WolverineDeadLetterFilter? effective = request.Filter;
        Guid[] ids;
        try
        {
            // What is named: a query with no ids matches everything, so a write on ids names at least one and at most a page.
            ids = request.Scope == WolverineWriteScope.Filter ? [] : [.. request.Ids.Where(static x => x != Guid.Empty).Distinct()];
            int named = ids.Length;

            // A replay of selected rows leaves the archived ones out (the page's own rows say which): Wolverine skips them by id and marks nothing, so none is sent, and a replay whose every row is archived is refused.
            if (request.Scope == WolverineWriteScope.Selected && capability == WolverineCapability.ReplayDeadLetters && request.ArchivedIds is { Count: > 0 } archivedIds)
            {
                HashSet<Guid> archived = [.. archivedIds];
                ids = [.. ids.Where(x => !archived.Contains(x))];
            }

            if (request.Scope == WolverineWriteScope.Selected && named > 0 && ids.Length == 0)
            {
                actions.RecordWritten(capability, entry.Store, tenant, scope, target, target, confirmed, null, WolverineWriteOutcome.NotRun, "archived", WolverineText.AuditArchivedRowsNotReplayed);

                return new WolverineWriteResult(WolverineWriteStatus.Rejected, WolverineText.ReplayArchivedFirst);
            }

            if (request.Scope == WolverineWriteScope.Filter ? request.Filter is null : ids.Length is 0 || ids.Length > MaxSelected)
            {
                string sentence = ids.Length > MaxSelected ? WolverineText.TooManySelected(WolverineDisplay.Number(MaxSelected)) : WolverineText.NothingSelected;
                actions.RecordWritten(capability, entry.Store, tenant, scope, target, filterWords.Length > 0 ? filterWords : target, confirmed, null, WolverineWriteOutcome.NotRun, "rejected", WolverineText.AuditNothingRun);

                return new WolverineWriteResult(WolverineWriteStatus.Rejected, sentence);
            }

            // Wolverine's replay (ReplayMatchingAsync, read in 7.0.0) always leaves archived dead letters out, whatever the query says: under "archived: only" it would mark none, and under "archived: any" only the unarchived
            // ones. So a replay of a set is refused under "only" (archived dead letters must be restored first), and under "any" is counted and run as the unarchived ones, which is what it marks.
            if (request.Scope == WolverineWriteScope.Filter && capability == WolverineCapability.ReplayDeadLetters && effective is not null)
            {
                if (effective.Archived == WolverineArchived.Only)
                {
                    actions.RecordWritten(capability, entry.Store, tenant, scope, target, filterWords, confirmed, null, WolverineWriteOutcome.NotRun, "archived", WolverineText.AuditArchivedNotReplayed);

                    return new WolverineWriteResult(WolverineWriteStatus.Rejected, WolverineText.ReplayArchivedFirst);
                }

                if (effective.Archived == WolverineArchived.Any)
                {
                    effective = effective with { Archived = WolverineArchived.Exclude };
                }
            }

            // 4. A filtered set is counted again, under the same query, immediately before the operation.
            if (request.Scope == WolverineWriteScope.Filter)
            {
                WolverineDeadLetterFilter filter = effective!;
                WolverineReadResult<int> counted = await reads.RunAsync(entry.Store, token => WolverineDeadLettersService.CountMatchingAsync(entry, filter, token), cancellationToken);

                if (counted.Failure is { } countFailure)
                {
                    return Failed(capability, entry, tenant, scope, target, filterWords, confirmed, countFailure);
                }

                if (counted.Value != request.Confirmed)
                {
                    actions.RecordWritten(capability, entry.Store, tenant, scope, target, filterWords, confirmed, null, WolverineWriteOutcome.NotRun, "count changed", WolverineText.AuditCountChanged);

                    return new WolverineWriteResult(
                        WolverineWriteStatus.CountChanged,
                        WolverineText.CountChanged(WolverineDisplay.Number(counted.Value), WolverineDisplay.Number(request.Confirmed)),
                        CountNow: counted.Value);
                }
            }

            // A visitor who has left by now is told so: nothing has been written, and nothing is from here on abandoned.
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            actions.RecordWritten(capability, entry.Store, tenant, scope, target, filterWords.Length > 0 ? filterWords : target, confirmed, null, WolverineWriteOutcome.NotRun, "abandoned", WolverineText.AuditAbandoned);

            throw;
        }

        // 5. The operation: one statement, on the store's own dead letters. From here the caller's token is not passed on (a page left, a closed tab and Back cancel it): Npgsql's cancel request can lose the race, so
        // the statement may commit, and a write that may have run must reach its audit entry whatever the visitor does. The operation's only cancellation is the runner's own QueryTimeout.
        WolverineReadResult<WolverineOperation> run = await reads.RunAsync(entry.Store, token => OperateAsync(entry, capability, ids, effective, token), CancellationToken.None);

        if (run.Failure is { } failure)
        {
            // A statement that timed out, whose connection was lost or that failed with anything but a server's answer (a SQLSTATE) may have committed: only a server's refusal proves it did not run.
            return failure is WolverineReadFailure.TimedOut or WolverineReadFailure.Unreachable || !WolverineReads.IsServerError(run.Error)
                ? MayHaveRun(capability, entry, tenant, scope, target, filterWords, confirmed, failure)
                : Failed(capability, entry, tenant, scope, target, filterWords, confirmed, failure);
        }

        // 6. The audit entry.
        int? affected = run.Value!.Affected;
        string done = AuditAction(capability, past: true);
        actions.RecordWritten(capability, entry.Store, tenant, scope, target, filterWords.Length > 0 ? filterWords : target, confirmed, affected, WolverineWriteOutcome.Succeeded, "none", WolverineText.AuditDone(done, affected is { } n ? WolverineDisplay.Number(n) : WolverineText.NotReported));

        return new WolverineWriteResult(WolverineWriteStatus.Done, Sentence(capability, affected), affected);
    }

    /// <summary>The query a write on ids sends: those ids and nothing else (a query with no ids matches everything, so an empty list is never given).</summary>
    /// <param name="ids">The dead letters named.</param>
    internal static DeadLetterEnvelopeQuery QueryOf(Guid[] ids) => new(ids);

    /// <summary>The filter in words, for the dialog and the audit: each filter that is set, then <see cref="WolverineText.NoFilterWords" /> for none.</summary>
    /// <param name="filter">The list's filter.</param>
    public static string Words(WolverineDeadLetterFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        List<string> parts = [];

        Add(parts, filter.MessageType, WolverineText.FilterWordType);
        Add(parts, filter.ExceptionType, WolverineText.FilterWordException);
        Add(parts, filter.ExceptionMessage, WolverineText.FilterWordMessage);
        Add(parts, filter.Endpoint, WolverineText.FilterWordEndpoint);
        Add(parts, filter.From?.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), WolverineText.FilterWordFrom);
        Add(parts, filter.To?.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), WolverineText.FilterWordTo);

        if (filter.Replayable is { } replayable)
        {
            parts.Add(WolverineText.FilterWordReplayable(replayable));
        }

        if (filter.Archived != WolverineArchived.Exclude)
        {
            parts.Add(WolverineText.FilterWordArchived(filter.Archived == WolverineArchived.Only));
        }

        Add(parts, filter.FailureGroup, WolverineText.FilterWordFailureGroup);

        return parts.Count == 0 ? WolverineText.NoFilterWords : string.Join("; ", parts);
    }

    private static void Add(List<string> parts, string? value, Func<string, string> words)
    {
        if (value is not null)
        {
            parts.Add(words(value));
        }
    }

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

    private static async Task<WolverineOperation> OperateAsync(WolverineStoreEntry entry, WolverineCapability capability, Guid[] ids, WolverineDeadLetterFilter? filter, CancellationToken cancellationToken)
    {
        // The query is built before anything is sent: ids alone for one dead letter and selected rows, the list's own filters (and no header, tenant or ids) for a set.
        DeadLetterEnvelopeQuery query = filter is null ? QueryOf(ids) : WolverineDeadLettersService.BuildFilterQuery(entry, filter);
        IDeadLetters store = entry.MessageStore.DeadLetters;

        Task<DeadLetterOperationResult> write = capability == WolverineCapability.ReplayDeadLetters
            ? store.ReplayMatchingAsync(query, cancellationToken)
            : store.DiscardMatchingAsync(query, cancellationToken);

        // Wolverine's own task is awaited as a plain Task, so that no type of its is in the compiler's awaiter machinery; a write abandoned at the timeout is one statement, and the audit says it failed.
        await WolverineDeadLettersService.Observed(write).WaitAsync(cancellationToken).ConfigureAwait(false);

        return new WolverineOperation(write.Result.Affected);
    }

    private WolverineWriteResult Failed(WolverineCapability capability, WolverineStoreEntry entry, string? tenant, string scope, string target, string filterWords, int? confirmed, WolverineReadFailure failure)
    {
        string kind = failure.ToString();
        string gerund = AuditAction(capability, past: false);

        actions.RecordWritten(capability, entry.Store, tenant, scope, target, filterWords.Length > 0 ? filterWords : target, confirmed, null, WolverineWriteOutcome.Failed, kind, WolverineText.AuditFailed(gerund, kind));

        return new WolverineWriteResult(WolverineWriteStatus.Failed, WolverineText.WriteFailed(gerund, WolverineDisplay.Failure(failure)));
    }

    private WolverineWriteResult MayHaveRun(WolverineCapability capability, WolverineStoreEntry entry, string? tenant, string scope, string target, string filterWords, int? confirmed, WolverineReadFailure failure)
    {
        string kind = failure.ToString();
        string gerund = AuditAction(capability, past: false);

        actions.RecordWritten(capability, entry.Store, tenant, scope, target, filterWords.Length > 0 ? filterWords : target, confirmed, null, WolverineWriteOutcome.Unknown, kind, WolverineText.AuditMayHaveRun(gerund, kind));

        return new WolverineWriteResult(WolverineWriteStatus.Unknown, WolverineText.WriteMayHaveRun(gerund));
    }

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

    private static string ScopeName(WolverineWriteScope scope) => scope switch
    {
        WolverineWriteScope.One => WolverineText.ScopeOne,
        WolverineWriteScope.Selected => WolverineText.ScopeSelected,
        _ => WolverineText.ScopeFilter,
    };

    private static string Target(WolverineWriteRequest request, string filterWords) => request.Scope switch
    {
        WolverineWriteScope.One => request.Ids.Count == 1 ? request.Ids[0].ToString("D", CultureInfo.InvariantCulture) : string.Empty,
        WolverineWriteScope.Selected => WolverineText.AuditSelected(WolverineDisplay.Number(request.Ids.Where(static x => x != Guid.Empty).Distinct().Count())),
        _ => WolverineText.AuditFilter(WolverineDisplay.Number(request.Confirmed), filterWords),
    };

    /// <summary>What Wolverine answered: the count it affected, or none when the store does not report it.</summary>
    private sealed record WolverineOperation(int? Affected);
}
