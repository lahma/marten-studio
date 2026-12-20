using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;

namespace DataStudio.Wolverine.Services;

/// <summary>One scheduled message of the table: the studio's own values.</summary>
/// <param name="Id">The envelope's id.</param>
/// <param name="MessageType">The message type's name.</param>
/// <param name="ScheduledTime">When it is due, or <see langword="null" />.</param>
/// <param name="Destination">Where it goes, or <see langword="null" />.</param>
/// <param name="Attempts">How many times it was attempted.</param>
/// <param name="TenantId">The tenant it was scheduled for, or <see langword="null" /> (Wolverine's default tenant is none).</param>
/// <param name="Source">Where Wolverine holds it, in words.</param>
/// <param name="PastDue">Whether its time had passed when the page was read.</param>
/// <param name="SentAt">When it was scheduled, or <see langword="null" /> when Wolverine recorded none (the first year).</param>
/// <param name="SagaId">The saga that scheduled it, or <see langword="null" />.</param>
/// <param name="GroupId">The group id it was scheduled with, or <see langword="null" />.</param>
/// <param name="IsCancellable">Whether Wolverine says it can still be cancelled or rescheduled (the studio does neither).</param>
internal sealed record WolverineScheduledRow(Guid Id, string MessageType, DateTimeOffset? ScheduledTime, string? Destination, int Attempts, string? TenantId, string Source, bool PastDue, DateTimeOffset? SentAt, string? SagaId, string? GroupId, bool IsCancellable);

/// <summary>A page of a store's scheduled messages.</summary>
/// <param name="Rows">The page's rows.</param>
/// <param name="Total">Wolverine's exact count of what the filter matches.</param>
/// <param name="DueNow">How many scheduled messages of the store are due now, or <see langword="null" /> when the store does not say.</param>
/// <param name="ShowsEveryTenant">Whether the store is shared by its tenants: the list is every tenant's.</param>
/// <param name="Now">The page's clock, which the due times are shown against.</param>
/// <param name="ShowsSource">Whether any row is held somewhere other than the store (a store's own query answers only the store).</param>
internal sealed record WolverineScheduledPage(IReadOnlyList<WolverineScheduledRow> Rows, int Total, int? DueNow, bool ShowsEveryTenant, DateTimeOffset Now, bool ShowsSource);

/// <summary>One group of the grouped table: a message type and how many scheduled messages it has.</summary>
/// <param name="MessageType">The message type's name.</param>
/// <param name="Count">How many.</param>
internal sealed record WolverineScheduledGroup(string MessageType, int Count);

/// <summary>The scheduled messages counted per message type.</summary>
/// <param name="Groups">The groups, the largest first.</param>
/// <param name="DueNow">How many are due now, or <see langword="null" /> when the store does not say.</param>
/// <param name="ShowsEveryTenant">Whether the store is shared by its tenants.</param>
internal sealed record WolverineScheduledGroups(IReadOnlyList<WolverineScheduledGroup> Groups, int? DueNow, bool ShowsEveryTenant);

/// <summary>
/// The Scheduled messages page's reads (D57): the store's own <c>IScheduledMessages</c> (never a composite's, never <c>IWolverineRuntime.QueryScheduledAsync</c>), 50 a page with the filters of the address and no more:
/// <b>never</b> a message type (Wolverine filters it in memory), <b>never</b> a tenant (it only routes a query to a tenant's database), <b>never</b> a saga id (Wolverine filters it in memory), <b>never</b> a group id and
/// <b>never</b> message ids. Authorized as a whole-store read unless the
/// store is exclusively one tenant's database. It never cancels or reschedules a message.
/// </summary>
/// <remarks>
/// A message type filter is applied by Wolverine in memory at 7.0.0 (a scheduled send held for an endpoint without native scheduling carries its real type only in its stored body, GH-6191): Wolverine reads the rows of that
/// stored type and every wrapper row, bodies included, before it pages the matches, which <c>QueryTimeout</c> bounds in time and not in memory. So the page sends none: its counts per message type stand in for it.
/// </remarks>
/// <param name="authorization">The module's policies.</param>
/// <param name="reads">The runner every read goes through.</param>
/// <param name="clock">The clock; the host's <c>TimeProvider</c> when it registered one, else the system's. The module registers none of its own (registering must not change the host).</param>
internal sealed class WolverineScheduledMessagesService(WolverineAuthorization authorization, WolverineReads reads, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    /// <summary>Scheduled messages on a page.</summary>
    public const int PageSize = 50;

    /// <summary>What the visitor may read of the store's scheduled messages.</summary>
    /// <param name="entry">The store.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public ValueTask<WolverineRowAccess> AccessAsync(WolverineStoreEntry entry, CancellationToken cancellationToken) => authorization.ReadAccessAsync(entry, cancellationToken);

    /// <summary>One page of the scheduled messages of <paramref name="entry" /> that <paramref name="filter" /> selects.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view the address names.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<WolverineDeadLetterListing<WolverineScheduledPage>> ListAsync(WolverineStoreEntry entry, WolverineScheduledFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(filter);

        WolverineRowAccess access = await AccessAsync(entry, cancellationToken);

        if (access is WolverineRowAccess.NeedsWholeStore)
        {
            return new WolverineDeadLetterListing<WolverineScheduledPage>(access, null, null);
        }

        DateTimeOffset now = time.GetUtcNow();
        Task<int?> due = DueNowAsync(entry, now, cancellationToken);
        WolverineReadResult<WolverineScheduledRead> read = await reads.RunAsync(entry.Store, token => QueryRowsAsync(entry, filter, now, token), cancellationToken);
        int? dueNow = await due;

        if (read.Failure is { } failure)
        {
            return new WolverineDeadLetterListing<WolverineScheduledPage>(access, null, failure);
        }

        IReadOnlyList<WolverineScheduledRow> page = read.Value!.Rows;

        return new WolverineDeadLetterListing<WolverineScheduledPage>(
            access,
            new WolverineScheduledPage(page, read.Value.Total, dueNow, WolverineDeadLettersService.SharedByTenants(entry, page.Any(static x => x.TenantId is not null)), now, page.Any(static x => x.Source != WolverineText.SourceStore)),
            null);
    }

    /// <summary>What one query answered: the page's rows and Wolverine's exact count of what the filter matches.</summary>
    private sealed record WolverineScheduledRead(IReadOnlyList<WolverineScheduledRow> Rows, int Total);

    /// <summary>The scheduled messages of <paramref name="entry" /> counted per message type.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<WolverineDeadLetterListing<WolverineScheduledGroups>> GroupsAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        WolverineRowAccess access = await AccessAsync(entry, cancellationToken);

        if (access is WolverineRowAccess.NeedsWholeStore)
        {
            return new WolverineDeadLetterListing<WolverineScheduledGroups>(access, null, null);
        }

        Task<int?> due = DueNowAsync(entry, time.GetUtcNow(), cancellationToken);
        WolverineReadResult<IReadOnlyList<WolverineScheduledGroup>> groups = await reads.RunAsync(entry.Store, token => SummarizeAsync(entry, token), cancellationToken);
        int? dueNow = await due;

        return groups.Failure is { } failure
            ? new WolverineDeadLetterListing<WolverineScheduledGroups>(access, null, failure)
            : new WolverineDeadLetterListing<WolverineScheduledGroups>(access, new WolverineScheduledGroups(groups.Value!, dueNow, WolverineDeadLettersService.SharedByTenants(entry, false)), null);
    }

    /// <summary>The query a view sends to Wolverine: the page and its size and the due time's bounds, and nothing else (never a message type).</summary>
    /// <param name="filter">The view.</param>
    internal static ScheduledMessageQuery BuildQuery(WolverineScheduledFilter filter)
    {
        ScheduledMessageQuery query = new()
        {
            PageNumber = filter.Page,
            PageSize = PageSize,
            ExecutionTimeFrom = filter.From,
            ExecutionTimeTo = filter.To,
        };

        return query;
    }

    private async Task<int?> DueNowAsync(WolverineStoreEntry entry, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (entry.MessageStore is not IDurabilityPassInboxSource)
        {
            return null;
        }

        WolverineReadResult<int> due = await reads.RunAsync(entry.Store, token => CountDueAsync(entry, now, token), cancellationToken);

        return due.Failure is null ? due.Value : null;
    }

    private static async Task<int> CountDueAsync(WolverineStoreEntry entry, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Task<int> count = ((IDurabilityPassInboxSource) entry.MessageStore).CountDueScheduledAsync(now, [], cancellationToken);
        await WolverineDeadLettersService.Observed(count).WaitAsync(cancellationToken).ConfigureAwait(false);

        return count.Result;
    }

    private static async Task<WolverineScheduledRead> QueryRowsAsync(WolverineStoreEntry entry, WolverineScheduledFilter filter, DateTimeOffset now, CancellationToken cancellationToken)
    {
        IScheduledMessages scheduled = entry.MessageStore.ScheduledMessages;

        Task<ScheduledMessageResults> fetch = scheduled.QueryAsync(BuildQuery(filter), cancellationToken);
        await WolverineDeadLettersService.Observed(fetch).WaitAsync(cancellationToken).ConfigureAwait(false);
        ScheduledMessageResults results = fetch.Result;

        List<WolverineScheduledRow> rows = [];

        foreach (ScheduledMessageSummary message in results.Messages)
        {
            DateTimeOffset? due = message.ScheduledTime;

            rows.Add(new WolverineScheduledRow(
                message.Id,
                message.MessageType ?? string.Empty,
                due,
                message.Destination is { } destination ? WolverineDisplay.Address(destination) : null,
                message.Attempts,
                WolverineTenant.Normalize(message.TenantId),
                SourceWords(message.Source),
                due is { } time && time <= now,
                WolverineDisplay.Recorded(message.SentAt),
                Empty(message.SagaId),
                Empty(message.GroupId),
                message.IsCancellable));
        }

        return new WolverineScheduledRead(rows, results.TotalCount);
    }

    private static async Task<IReadOnlyList<WolverineScheduledGroup>> SummarizeAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        // The service name only labels what comes back (read in 7.0.0's MessageDatabase): none is given.
        Task<IReadOnlyList<ScheduledMessageCount>> fetch = entry.MessageStore.ScheduledMessages.SummarizeAsync(string.Empty, cancellationToken);
        await WolverineDeadLettersService.Observed(fetch).WaitAsync(cancellationToken).ConfigureAwait(false);

        List<WolverineScheduledGroup> groups = [];

        foreach (ScheduledMessageCount count in fetch.Result)
        {
            groups.Add(new WolverineScheduledGroup(count.MessageType, count.Count));
        }

        groups.Sort(static (left, right) => right.Count != left.Count ? right.Count.CompareTo(left.Count) : string.CompareOrdinal(left.MessageType, right.MessageType));

        return groups;
    }

    private static string? Empty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static string SourceWords(ScheduledMessageSource source) => source switch
    {
        ScheduledMessageSource.InMemory => WolverineText.SourceInMemory,
        ScheduledMessageSource.Outbox => WolverineText.SourceOutbox,
        ScheduledMessageSource.Native => WolverineText.SourceNative,
        _ => WolverineText.SourceStore,
    };
}
