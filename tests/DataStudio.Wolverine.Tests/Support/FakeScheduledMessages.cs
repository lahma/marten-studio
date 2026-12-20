using System.Reflection;

using Wolverine.Persistence.Durability.ScheduledMessageManagement;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A store's <c>IScheduledMessages</c> over a list a test fills: it answers the two reads the module makes (<c>QueryAsync</c>, with the message type, the due time's bounds and the paging of the query, and <c>SummarizeAsync</c>), records
/// every query it was asked, and throws on any other member: cancelling or rescheduling a scheduled message is a call the module never makes, and a call it did make would fail the test that read the page. A
/// <see cref="DispatchProxy" />, which is the BCL's.
/// </summary>
public class FakeScheduledMessages : DispatchProxy
{
    private readonly Lock gate = new();
    private readonly List<ScheduledMessageQuery> queries = [];

    /// <summary>The scheduled messages the store holds.</summary>
    public List<ScheduledMessageSummary> Items { get; } = [];

    /// <summary>When set, every read waits for it first: a test makes a read slow, fail or never come.</summary>
    public Func<Task>? Before { get; set; }

    /// <summary>Every query asked of <c>QueryAsync</c>, in order.</summary>
    public IReadOnlyList<ScheduledMessageQuery> Queries
    {
        get
        {
            lock (gate)
            {
                return [.. queries];
            }
        }
    }

    /// <summary>Makes the store's scheduled messages.</summary>
    /// <param name="fake">The object a test fills and reads.</param>
    public static IScheduledMessages Make(out FakeScheduledMessages fake)
    {
        IScheduledMessages proxy = Create<IScheduledMessages, FakeScheduledMessages>();
        fake = (FakeScheduledMessages) (object) proxy;

        return proxy;
    }

    /// <summary>One scheduled message, as a database store reads it back.</summary>
    /// <param name="messageType">The message type's name.</param>
    /// <param name="due">When it is due.</param>
    /// <param name="tenant">The tenant it was scheduled for.</param>
    /// <param name="destination">Where it goes.</param>
    /// <param name="attempts">How many attempts it has had.</param>
    /// <param name="sentAt">When it was scheduled; the first of December 2026 at noon when none is given.</param>
    /// <param name="sagaId">The saga that scheduled it.</param>
    /// <param name="groupId">The group id it was scheduled with.</param>
    /// <param name="cancellable">What Wolverine says of whether it can still be cancelled.</param>
    public static ScheduledMessageSummary Message(string messageType = "Orders.RemindCustomer", DateTimeOffset? due = null, string? tenant = null, string destination = "local://orders/", int attempts = 0, DateTimeOffset? sentAt = null, string? sagaId = null, string? groupId = null, bool cancellable = true) => new()
    {
        Id = Guid.NewGuid(),
        MessageType = messageType,
        ScheduledTime = due ?? new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero),
        Destination = destination,
        Attempts = attempts,
        TenantId = tenant,
        SentAt = sentAt ?? new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
        SagaId = sagaId,
        GroupId = groupId,
        IsCancellable = cancellable,
    };

    private async Task<ScheduledMessageResults> QueryAsync(ScheduledMessageQuery query)
    {
        lock (gate)
        {
            queries.Add(query);
        }

        if (Before is not null)
        {
            await Before();
        }

        List<ScheduledMessageSummary> matching = [.. Items
            .Where(item => (query.MessageType is null || item.MessageType == query.MessageType)
                && (query.ExecutionTimeFrom is null || item.ScheduledTime >= query.ExecutionTimeFrom)
                && (query.ExecutionTimeTo is null || item.ScheduledTime <= query.ExecutionTimeTo))
            .OrderBy(static x => x.ScheduledTime)];
        int page = Math.Max(query.PageNumber, 1);

        return new ScheduledMessageResults
        {
            TotalCount = matching.Count,
            PageNumber = page,
            Messages = [.. matching.Skip((page - 1) * query.PageSize).Take(query.PageSize)],
        };
    }

    private async Task<IReadOnlyList<ScheduledMessageCount>> SummarizeAsync(string serviceName)
    {
        if (Before is not null)
        {
            await Before();
        }

        return [.. Items.GroupBy(static x => x.MessageType ?? string.Empty).Select(group => new ScheduledMessageCount(serviceName, group.Key, new Uri("wolverinedb://fake"), group.Count()))];
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "QueryAsync" => QueryAsync((ScheduledMessageQuery) args![0]!),
        "SummarizeAsync" => SummarizeAsync((string) args![0]!),
        _ => throw new NotSupportedException("The fake scheduled messages answer QueryAsync and SummarizeAsync only; the module asked for " + targetMethod?.Name),
    };
}
