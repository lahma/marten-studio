using System.Reflection;

using Wolverine.Logging;
using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;
using Wolverine.Runtime.Agents;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A <c>Wolverine.Persistence.Durability.IMessageStore</c> that answers the three members the store catalog reads (<c>Uri</c>, <c>Role</c>, <c>TenantIds</c>) and <c>HasDisposed</c>, and throws on any other:
/// the interface has some thirty members and a test of the catalog needs none of them. A <see cref="DispatchProxy" />, which is the BCL's, so no mocking package is needed.
/// </summary>
public class FakeMessageStore : DispatchProxy
{
    private Uri uri = new("wolverinedb://unset");
    private MessageStoreRole role = MessageStoreRole.Main;
    private List<string> tenantIds = [];
    private int tenantIdFailures;
    private Func<Task<PersistedCounts>>? fetch;
    private IMessageStoreAdmin? admin;
    private int fetchCalls;
    private IDeadLetters? deadLetters;
    private IScheduledMessages? scheduledMessages;
    private INodeAgentPersistence? nodes;

    /// <summary>Makes a store.</summary>
    /// <param name="uri">The store's <c>Uri</c>, as Wolverine writes it.</param>
    /// <param name="role">The store's role.</param>
    /// <param name="tenantIds">The tenant ids it holds.</param>
    public static IMessageStore Make(string uri, MessageStoreRole role = MessageStoreRole.Main, params string[] tenantIds)
    {
        IMessageStore store = Create<IMessageStore, FakeMessageStore>();
        FakeMessageStore fake = (FakeMessageStore) (object) store;
        fake.uri = new Uri(uri);
        fake.role = role;
        fake.tenantIds = [.. tenantIds];

        return store;
    }

    /// <summary>Makes the next <paramref name="times" /> reads of the store's <c>TenantIds</c> throw an <see cref="ArgumentException" />, as copying a list that grows during the copy does.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    /// <param name="times">How many reads fail.</param>
    public static void FailTenantIds(IMessageStore store, int times) => ((FakeMessageStore) (object) store).tenantIdFailures = times;

    /// <summary>Makes the store's admin answer <c>FetchCountsAsync</c> with what <paramref name="fetch" /> gives, counting the calls.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    /// <param name="fetch">The answer, which may be slow, fail or never come.</param>
    public static void Counts(IMessageStore store, Func<Task<PersistedCounts>> fetch) => ((FakeMessageStore) (object) store).fetch = fetch;

    /// <summary>Makes the store's admin answer <c>FetchCountsAsync</c> with these counts.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    /// <param name="counts">The counts.</param>
    public static void Counts(IMessageStore store, PersistedCounts counts) => Counts(store, () => Task.FromResult(counts));

    /// <summary>Gives the store dead letters a test fills and reads, and returns them.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    public static FakeDeadLetters DeadLettersOf(IMessageStore store)
    {
        FakeMessageStore fake = (FakeMessageStore) (object) store;
        fake.deadLetters ??= FakeDeadLetters.Make(out _);

        return (FakeDeadLetters) (object) fake.deadLetters;
    }

    /// <summary>Gives the store scheduled messages a test fills and reads, and returns them.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    public static FakeScheduledMessages ScheduledOf(IMessageStore store)
    {
        FakeMessageStore fake = (FakeMessageStore) (object) store;
        fake.scheduledMessages ??= FakeScheduledMessages.Make(out _);

        return (FakeScheduledMessages) (object) fake.scheduledMessages;
    }

    /// <summary>Gives the store node persistence a test fills and reads, and returns it.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    public static FakeNodes NodesOf(IMessageStore store)
    {
        FakeMessageStore fake = (FakeMessageStore) (object) store;
        fake.nodes ??= FakeNodes.Make();

        return (FakeNodes) (object) fake.nodes;
    }

    /// <summary>Makes the store answer <c>Nodes</c> with <paramref name="persistence" />, which a test names (Wolverine's own null node persistence, for one).</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    /// <param name="persistence">The node persistence.</param>
    public static void SetNodes(IMessageStore store, INodeAgentPersistence persistence) => ((FakeMessageStore) (object) store).nodes = persistence;

    /// <summary>How many times the store's admin was asked for its counts.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    public static int FetchCalls(IMessageStore store) => Volatile.Read(ref ((FakeMessageStore) (object) store).fetchCalls);

    /// <summary>The list the store hands out as its <c>TenantIds</c>, which a test changes to prove the catalog copied it.</summary>
    /// <param name="store">A store made by <see cref="Make" />.</param>
    public static List<string> TenantIdsOf(IMessageStore store) => ((FakeMessageStore) (object) store).tenantIds;

    private static IMessageStoreAdmin AdminOf(FakeMessageStore owner)
    {
        IMessageStoreAdmin proxy = Create<IMessageStoreAdmin, FakeAdmin>();
        ((FakeAdmin) (object) proxy).Owner = owner;

        return proxy;
    }

    /// <summary>The admin of a fake store: it answers <c>FetchCountsAsync</c> and throws on any other member, as the store does.</summary>
    public class FakeAdmin : DispatchProxy
    {
        internal FakeMessageStore Owner { get; set; } = null!;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != "FetchCountsAsync")
            {
                throw new NotSupportedException("The fake admin answers FetchCountsAsync only; the module asked for " + targetMethod?.Name);
            }

            Interlocked.Increment(ref Owner.fetchCalls);

            return (Owner.fetch ?? throw new InvalidOperationException("No counts were set on the fake store"))();
        }
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "get_Uri" => uri,
        "get_Role" => role,
        "get_TenantIds" => tenantIdFailures-- > 0 ? throw new ArgumentException("Destination array was not long enough.") : tenantIds,
        "get_HasDisposed" => false,
        "get_Admin" => admin ??= AdminOf(this),
        "get_ScheduledMessages" => scheduledMessages ?? throw new InvalidOperationException("No scheduled messages were set on the fake store"),
        "get_Nodes" => nodes ?? throw new InvalidOperationException("No node persistence was set on the fake store"),
        "get_DeadLetters" => deadLetters ?? throw new InvalidOperationException("No dead letters were set on the fake store"),
        _ => throw new NotSupportedException("The fake message store answers Uri, Role, TenantIds and HasDisposed only; the catalog asked for " + targetMethod?.Name),
    };
}
