using System.Reflection;

using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>A message store that also answers what a durability pass asks of it: the two interfaces the Stuck messages page reads through (a store that implements neither is a plain <see cref="FakeMessageStore" />).</summary>
public interface IFakeDurableStore : IMessageStore, IDurabilityPassInboxSource, IStaleOutgoingSource;

/// <summary>
/// A store over the lists a test fills: it answers the three members the catalog reads, its scheduled messages, and the six members of the two durability interfaces the module reads (recording each call with its limit and its
/// stale-before time), and throws on any other, <c>RestartStaleOutgoingAsync</c>, <c>TryClaimIncomingAsync</c> and <c>ReassignIncomingAsync</c> among them: a page that claimed, restarted or reassigned a row would fail the
/// test that read it. A <see cref="DispatchProxy" />, which is the BCL's.
/// </summary>
public class FakeDurableStore : DispatchProxy
{
    private readonly Lock gate = new();
    private readonly List<(string Member, DateTimeOffset? Time, int? Limit)> calls = [];
    private Uri uri = new("wolverinedb://unset");
    private MessageStoreRole role = MessageStoreRole.Main;
    private List<string> tenantIds = [];
    private IScheduledMessages? scheduled;

    /// <summary>The inbox rows no live node is handling.</summary>
    public List<Envelope> Incoming { get; } = [];

    /// <summary>The outbox rows no node owns.</summary>
    public List<Envelope> Outgoing { get; } = [];

    /// <summary>The scheduled inbox rows that are due.</summary>
    public List<Envelope> Due { get; } = [];

    /// <summary>When set, every read waits for it first: a test makes a read slow, fail or never come.</summary>
    public Func<Task>? Before { get; set; }

    /// <summary>The scheduled messages the store holds.</summary>
    public FakeScheduledMessages Scheduled { get; private set; } = null!;

    /// <summary>Every call of the two durability interfaces, in order: the member, the time it was given (stale-before or now) and its limit.</summary>
    public IReadOnlyList<(string Member, DateTimeOffset? Time, int? Limit)> Calls
    {
        get
        {
            lock (gate)
            {
                return [.. calls];
            }
        }
    }

    /// <summary>Makes a store.</summary>
    /// <param name="uri">The store's <c>Uri</c>.</param>
    /// <param name="role">The store's role.</param>
    /// <param name="tenantIds">The tenant ids it holds.</param>
    public static IFakeDurableStore Make(string uri, MessageStoreRole role = MessageStoreRole.Main, params string[] tenantIds)
    {
        IFakeDurableStore store = Create<IFakeDurableStore, FakeDurableStore>();
        FakeDurableStore fake = Of(store);
        fake.uri = new Uri(uri);
        fake.role = role;
        fake.tenantIds = [.. tenantIds];
        fake.scheduled = FakeScheduledMessages.Make(out FakeScheduledMessages items);
        fake.Scheduled = items;

        return store;
    }

    /// <summary>The object a test fills and reads.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    public static FakeDurableStore Of(IMessageStore store) => (FakeDurableStore) (object) store;

    /// <summary>One stuck envelope, as a database store reads it back (its body is not part of what the module reads).</summary>
    /// <param name="messageType">The message type's name.</param>
    /// <param name="sentAt">When it was sent.</param>
    /// <param name="owner">The node that owns it, or 0.</param>
    /// <param name="attempts">How many attempts it has had.</param>
    /// <param name="tenant">The tenant.</param>
    /// <param name="scheduled">When it was scheduled for.</param>
    public static Envelope Stuck(string messageType = "Orders.PlaceOrder", DateTimeOffset? sentAt = null, int owner = 0, int attempts = 1, string? tenant = null, DateTimeOffset? scheduled = null) => new()
    {
        Id = Guid.NewGuid(),
        MessageType = messageType,
        SentAt = sentAt ?? new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
        OwnerId = owner,
        Attempts = attempts,
        TenantId = tenant,
        ScheduledTime = scheduled,
        Destination = new Uri("local://orders/"),
    };

    private async Task<int> CountAsync(string member, DateTimeOffset? time, List<Envelope> items)
    {
        Record(member, time, null);

        if (Before is not null)
        {
            await Before();
        }

        return items.Count;
    }

    private async Task<IReadOnlyList<Envelope>> LoadAsync(string member, DateTimeOffset? time, int limit, List<Envelope> items)
    {
        Record(member, time, limit);

        if (Before is not null)
        {
            await Before();
        }

        return [.. items.Take(limit)];
    }

    private void Record(string member, DateTimeOffset? time, int? limit)
    {
        lock (gate)
        {
            calls.Add((member, time, limit));
        }
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "get_Uri" => uri,
        "get_Role" => role,
        "get_TenantIds" => tenantIds,
        "get_HasDisposed" => false,
        "get_ScheduledMessages" => scheduled,
        "CountRecoverableIncomingAsync" => CountAsync(targetMethod.Name, (DateTimeOffset?) args![0], Incoming),
        "LoadRecoverableIncomingAsync" => LoadAsync(targetMethod.Name, (DateTimeOffset?) args![0], (int) args[2]!, Incoming),
        "CountStaleOutgoingAsync" => CountAsync(targetMethod.Name, (DateTimeOffset?) args![0], Outgoing),
        "LoadStaleOutgoingAsync" => LoadAsync(targetMethod.Name, (DateTimeOffset?) args![0], (int) args[2]!, Outgoing),
        "CountDueScheduledAsync" => CountAsync(targetMethod.Name, (DateTimeOffset) args![0]!, Due),
        "LoadDueScheduledAsync" => LoadAsync(targetMethod.Name, (DateTimeOffset) args![0]!, (int) args[2]!, Due),
        _ => throw new NotSupportedException("The fake durable store answers Uri, Role, TenantIds, ScheduledMessages and the six reads of a durability pass only; the module asked for " + targetMethod?.Name),
    };
}
