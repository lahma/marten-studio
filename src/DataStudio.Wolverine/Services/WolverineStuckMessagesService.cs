using Wolverine;
using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Services;

/// <summary>The three kinds of message no node is moving that the Stuck messages page reports (D57).</summary>
internal enum WolverineStuckKind
{
    /// <summary>Inbox rows no live node is handling: released by their node and, with an inbox stale time, held longer than it.</summary>
    IncomingNotHandled,

    /// <summary>Outbox rows owned by no node, oldest first.</summary>
    OutgoingNotSent,

    /// <summary>Scheduled inbox rows whose time has passed.</summary>
    ScheduledPastDue,
}

/// <summary>One envelope of a finding, as the studio holds it: its own values and no body, so that nothing of Wolverine's is kept past the read.</summary>
/// <param name="Id">The envelope's id.</param>
/// <param name="MessageType">The message type's name.</param>
/// <param name="Address">Where an incoming envelope was received or an outgoing one goes, or <see langword="null" />.</param>
/// <param name="Time">The time that makes it stuck: when it was sent, or for a scheduled message when it was due; <see langword="null" /> when Wolverine recorded none (stored at minus infinity).</param>
/// <param name="OwnerId">The node that owns it, or 0 for none.</param>
/// <param name="Attempts">How many times it was attempted.</param>
/// <param name="TenantId">The envelope's tenant, or <see langword="null" /> (Wolverine's default tenant is none).</param>
internal sealed record WolverineStuckRow(Guid Id, string MessageType, string? Address, DateTimeOffset? Time, int OwnerId, int Attempts, string? TenantId);

/// <summary>One kind's answer.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Supported">Whether the store answers this question at all: a store that does not is not shown as zero.</param>
/// <param name="Count">Wolverine's count, or <see langword="null" /> when the store does not answer or the read failed.</param>
/// <param name="Rows">The first rows, at most <see cref="WolverineStuckMessagesService.PageSize" />, with no body.</param>
/// <param name="Failure">Why the count or the rows could not be read, or <see langword="null" />.</param>
internal sealed record WolverineStuckFinding(WolverineStuckKind Kind, bool Supported, int? Count, IReadOnlyList<WolverineStuckRow> Rows, WolverineReadFailure? Failure)
{
    /// <summary>Whether the page opens this finding: it has rows, or it could not be read.</summary>
    public bool Opens => Failure is not null || Count is > 0;
}

/// <summary>What a read of a store's stuck messages gave.</summary>
/// <param name="Access">What the visitor may read: nothing of a store whose rows are the whole store's and need access to all of it is read.</param>
/// <param name="Settings">The durability settings in force.</param>
/// <param name="Findings">The three findings, in the order of <see cref="WolverineStuckKind" />; none when nothing was read.</param>
/// <param name="ShowsEveryTenant">Whether the store is shared by its tenants: the rows are every tenant's.</param>
internal sealed record WolverineStuckReport(WolverineRowAccess Access, WolverineDurabilitySettings Settings, IReadOnlyList<WolverineStuckFinding> Findings, bool ShowsEveryTenant)
{
    /// <summary>Whether the store answers neither question: it says so instead of showing zero.</summary>
    public bool NoSource => Findings.Count > 0 && Findings.All(static x => !x.Supported);
}

/// <summary>
/// The Stuck messages page's reads (D57): what no node is moving, through the store's own <c>IDurabilityPassInboxSource</c> and <c>IStaleOutgoingSource</c> when it implements them (a type test, never a call), the count
/// first and then the first 50 rows of a finding that has any. Every read goes through the runner and is authorized as a whole-store read, unless the store is exclusively one tenant's database. Wolverine's <c>Load*</c>
/// members read bodies, so the module reads the envelope's facts and never its <c>Data</c>; it never calls <c>RestartStaleOutgoingAsync</c>, <c>TryClaimIncomingAsync</c>, <c>ReassignIncomingAsync</c>,
/// <c>TryAcquireDurabilityPassLockAsync</c>, <c>BuildDurabilityPassSteps</c> or <c>ReleaseAllOwnershipAsync</c>.
/// </summary>
/// <param name="authorization">The module's policies.</param>
/// <param name="reads">The runner every read goes through.</param>
/// <param name="durability">The durability settings in force.</param>
/// <param name="clock">The clock; the host's <c>TimeProvider</c> when it registered one, else the system's. The module registers none of its own (registering must not change the host).</param>
internal sealed class WolverineStuckMessagesService(WolverineAuthorization authorization, WolverineReads reads, IWolverineDurabilityParts durability, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    /// <summary>Rows a finding lists.</summary>
    public const int PageSize = 50;

    /// <summary>Reads the three findings of <paramref name="entry" />.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<WolverineStuckReport> ReadAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        WolverineRowAccess access = await authorization.ReadAccessAsync(entry, cancellationToken);
        WolverineDurabilitySettings settings = durability.Settings;

        if (access is WolverineRowAccess.NeedsWholeStore)
        {
            return new WolverineStuckReport(access, settings, [], false);
        }

        DateTimeOffset now = time.GetUtcNow();
        IMessageStore store = entry.MessageStore;
        bool inbox = store is IDurabilityPassInboxSource;
        bool outbox = store is IStaleOutgoingSource;

        // The three at once: a slow store does not hold the others.
        Task<WolverineStuckFinding> incoming = ReadKindAsync(entry, WolverineStuckKind.IncomingNotHandled, inbox, settings, now, cancellationToken);
        Task<WolverineStuckFinding> outgoing = ReadKindAsync(entry, WolverineStuckKind.OutgoingNotSent, outbox, settings, now, cancellationToken);
        Task<WolverineStuckFinding> scheduled = ReadKindAsync(entry, WolverineStuckKind.ScheduledPastDue, inbox, settings, now, cancellationToken);

        WolverineStuckFinding[] findings = await Task.WhenAll(incoming, outgoing, scheduled);

        return new WolverineStuckReport(access, settings, findings, WolverineDeadLettersService.SharedByTenants(entry, findings.Any(static x => x.Rows.Any(static row => row.TenantId is not null))));
    }

    /// <summary>
    /// The moment before which a row of a kind is stale, for the settings in force: now less the kind's stale time, or <see langword="null" /> when none is set. For the scheduled finding it is now less the poll interval of Wolverine's
    /// scheduled-message poller (<c>ScheduledJobPollingTime</c>): a message that fell due a moment ago has not been reached by the poller yet and is not stuck.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="settings">The durability settings.</param>
    /// <param name="now">Now.</param>
    internal static DateTimeOffset? StaleBefore(WolverineStuckKind kind, WolverineDurabilitySettings settings, DateTimeOffset now) => kind switch
    {
        WolverineStuckKind.IncomingNotHandled => settings.InboxStaleTime is { } inbox ? now - inbox : null,
        WolverineStuckKind.OutgoingNotSent => settings.OutboxStaleTime is { } outbox ? now - outbox : null,
        _ => settings.ScheduledJobPollingTime is { } polling ? now - polling : null,
    };

    private async Task<WolverineStuckFinding> ReadKindAsync(WolverineStoreEntry entry, WolverineStuckKind kind, bool supported, WolverineDurabilitySettings settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!supported)
        {
            return new WolverineStuckFinding(kind, false, null, [], null);
        }

        DateTimeOffset? staleBefore = StaleBefore(kind, settings, now);

        WolverineReadResult<int> counted = await reads.RunAsync(entry.Store, token => CountAsync(entry, kind, staleBefore, now, token), cancellationToken);

        if (counted.Failure is { } countFailure)
        {
            return new WolverineStuckFinding(kind, true, null, [], countFailure);
        }

        if (counted.Value == 0)
        {
            return new WolverineStuckFinding(kind, true, 0, [], null);
        }

        WolverineReadResult<IReadOnlyList<WolverineStuckRow>> loaded = await reads.RunAsync(entry.Store, token => LoadAsync(entry, kind, staleBefore, now, token), cancellationToken);

        return new WolverineStuckFinding(kind, true, counted.Value, loaded.Value ?? [], loaded.Failure);
    }

    private static async Task<int> CountAsync(WolverineStoreEntry entry, WolverineStuckKind kind, DateTimeOffset? staleBefore, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IMessageStore store = entry.MessageStore;

        // Awaited as a plain Task and read after it completed, as every read of the module is.
        Task<int> count = kind switch
        {
            WolverineStuckKind.IncomingNotHandled => ((IDurabilityPassInboxSource) store).CountRecoverableIncomingAsync(staleBefore, [], cancellationToken),
            WolverineStuckKind.OutgoingNotSent => ((IStaleOutgoingSource) store).CountStaleOutgoingAsync(staleBefore, [], cancellationToken),
            _ => ((IDurabilityPassInboxSource) store).CountDueScheduledAsync(staleBefore ?? now, [], cancellationToken),
        };

        await WolverineDeadLettersService.Observed(count).WaitAsync(cancellationToken).ConfigureAwait(false);

        return count.Result;
    }

    private static async Task<IReadOnlyList<WolverineStuckRow>> LoadAsync(WolverineStoreEntry entry, WolverineStuckKind kind, DateTimeOffset? staleBefore, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IMessageStore store = entry.MessageStore;

        Task<IReadOnlyList<Envelope>> load = kind switch
        {
            WolverineStuckKind.IncomingNotHandled => ((IDurabilityPassInboxSource) store).LoadRecoverableIncomingAsync(staleBefore, [], PageSize, cancellationToken),
            WolverineStuckKind.OutgoingNotSent => ((IStaleOutgoingSource) store).LoadStaleOutgoingAsync(staleBefore, [], PageSize, cancellationToken),
            _ => ((IDurabilityPassInboxSource) store).LoadDueScheduledAsync(staleBefore ?? now, [], PageSize, cancellationToken),
        };

        await WolverineDeadLettersService.Observed(load).WaitAsync(cancellationToken).ConfigureAwait(false);

        // The facts of each envelope and never its body: Load* reads the body too, and Data is not touched.
        List<WolverineStuckRow> rows = [];

        foreach (Envelope envelope in load.Result)
        {
            DateTimeOffset? when = WolverineDisplay.Recorded(kind == WolverineStuckKind.ScheduledPastDue ? envelope.ScheduledTime ?? envelope.SentAt : envelope.SentAt);

            rows.Add(new WolverineStuckRow(
                envelope.Id,
                envelope.MessageType ?? string.Empty,
                envelope.Destination is { } destination ? WolverineDisplay.Address(destination.ToString()) : null,
                when,
                envelope.OwnerId,
                envelope.Attempts,
                WolverineTenant.Normalize(envelope.TenantId)));
        }

        return rows;
    }
}
