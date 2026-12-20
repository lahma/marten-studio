using Microsoft.Extensions.DependencyInjection;

using Wolverine.Runtime;
using Wolverine.Transports;
using Wolverine.Transports.Sending;

namespace DataStudio.Wolverine.Services;

/// <summary>What a listener of this node is doing, in the studio's own words: a value of Wolverine's <c>ListeningStatus</c> this build does not know reads as <see cref="Unknown" />.</summary>
internal enum WolverineListenerStatus
{
    /// <summary>It takes messages.</summary>
    Accepting,

    /// <summary>It stopped taking messages because its queue is full, and takes them again when the queue has drained.</summary>
    TooBusy,

    /// <summary>It was paused for a fixed time (a circuit breaker, an error policy) and resumes by itself.</summary>
    Paused,

    /// <summary>It is stopped.</summary>
    Stopped,

    /// <summary>It is latched for good, on every node.</summary>
    GloballyLatched,

    /// <summary>Wolverine says nothing of it, or a status this build does not know.</summary>
    Unknown,
}

/// <summary>One sending agent of this node: three plain members of Wolverine's <c>ISendingAgent</c>, copied, so that nothing of Wolverine's is kept past the read. A local queue is not one: it is a listener (<see cref="WolverineListenerInfo" />).</summary>
/// <param name="Destination">The address it sends to (the endpoint's address): raw as Wolverine holds it from the read until the page has matched it to an endpoint, cleaned (<see cref="WolverineDisplay.Address(string)" />) in what the page keeps.</param>
/// <param name="Latched">Whether it stopped sending: what it would send waits until it recovers (in its outbox when it is durable, in this node's memory when it is not).</param>
/// <param name="IsDurable">Whether it sends through the message store's outbox.</param>
internal sealed record WolverineSendingAgentInfo(string Destination, bool Latched, bool IsDurable);

/// <summary>One listener of this node: five plain members of Wolverine's <c>IListeningAgent</c>, or the two getters of <c>IListenerCircuit</c> of a local queue, which listens and is no <c>ListeningAgent</c>; copied.</summary>
/// <param name="Uri">The address it listens on (the endpoint's address): raw until the page has matched it, cleaned in what the page keeps.</param>
/// <param name="Status">What it is doing.</param>
/// <param name="QueueCount">The messages it holds that are not yet handled.</param>
/// <param name="LastQueueActivityAt">When its queue last moved, or <see langword="null" /> when Wolverine reports no time (a local queue reports none).</param>
/// <param name="ReceiverHasFaulted">Whether its receiver faulted for good: it looks alive and drops what it receives.</param>
/// <param name="IsLocalQueue">Whether it is a local queue (a sending agent that is also an <c>IListenerCircuit</c>) and not a listener Wolverine started for a transport.</param>
internal sealed record WolverineListenerInfo(string Uri, WolverineListenerStatus Status, int QueueCount, DateTimeOffset? LastQueueActivityAt, bool ReceiverHasFaulted, bool IsLocalQueue = false)
{
    /// <summary>Whether it takes messages: accepting, and its receiver not faulted.</summary>
    public bool IsAccepting => Status == WolverineListenerStatus.Accepting && !ReceiverHasFaulted;

    /// <summary>
    /// Whether it needs a person's attention: too busy, latched on every node, or its receiver faulted. A paused listener resumes by itself (Wolverine's own documentation of the status) and a stopped one is often deliberate (an exclusive
    /// listener another node holds): both are shown in their words and are not attention, and neither is a status Wolverine did not report. A <b>local queue</b> that is too busy is not attention either: a node that gives up a
    /// global-partition slot latches that slot's companion durable local queue, which Wolverine reports as too busy, and it stays so until this node takes the slot back, so it is shown (<see cref="ShowsWarning" />) and not counted.
    /// </summary>
    public bool NeedsAttention => ReceiverHasFaulted || Status == WolverineListenerStatus.GloballyLatched || (Status == WolverineListenerStatus.TooBusy && !IsLocalQueue);

    /// <summary>Whether its words are drawn in the warning tone: it needs attention, or it is a local queue that is too busy.</summary>
    public bool ShowsWarning => NeedsAttention || Status == WolverineListenerStatus.TooBusy;
}

/// <summary>What this node's sending agents and listeners are doing, as the serving node sees it: another node sees its own.</summary>
/// <param name="Senders">The sending agents.</param>
/// <param name="Listeners">The listeners.</param>
internal sealed record WolverineAgentsSnapshot(IReadOnlyList<WolverineSendingAgentInfo> Senders, IReadOnlyList<WolverineListenerInfo> Listeners)
{
    /// <summary>The snapshot of a host with no Wolverine, or one that has started no agent.</summary>
    public static WolverineAgentsSnapshot Empty { get; } = new([], []);

    /// <summary>How many addresses have a latched sending agent on this node.</summary>
    public int LatchedSenders => Senders.Where(static x => x.Latched).Select(static x => x.Destination).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>How many addresses have a latched sending agent that is durable: what these would send waits in the outbox, which is what the Message stores page's Outgoing column counts.</summary>
    public int LatchedDurableSenders => Senders.Where(static x => x.Latched && x.IsDurable).Select(static x => x.Destination).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>How many listeners need attention.</summary>
    public int ListenersNeedingAttention => Listeners.Count(static x => x.NeedsAttention);
}

/// <summary>What the Message handlers and Message stores pages read of this node's agents: the seam that lets their logic be tested without a host (D57). The real reading is <see cref="WolverineRuntimeAgentParts" />.</summary>
internal interface IWolverineAgentParts
{
    /// <summary>Reads this node's sending agents and listeners from memory. Pure: no IO, and it never throws for a host that has no Wolverine.</summary>
    WolverineAgentsSnapshot Read();
}

/// <summary>
/// The real reading, of the host's own endpoint collection (D57, "Message handlers"): <c>IWolverineRuntime.Endpoints.ActiveSendingAgents()</c> and <c>ActiveListeners()</c>, which are in-memory enumerations of the agents this node
/// has started, and three plain members of each sending agent and five of each listener. It calls no method of either type (pause, start, restart, stop, latch, enqueue, store and forward are banned by
/// <c>WolverineCallAllowListTests</c>), and it sees this node only: another node of the application has its own agents. Read only once the host has started, as every other read of the runtime is.
/// </summary>
/// <remarks>
/// A local queue (<c>DurableLocalQueue</c>, <c>BufferedLocalQueue</c>, both internal to Wolverine) is among <c>ActiveSendingAgents()</c>, no <c>ListeningAgent</c> owns it, and its <c>Latched</c> describes its receiving side (a pause, a latch of
/// the receiver, a faulted receiver), where what is sent to it waits in the inbox. A sending agent that also is an <c>IListenerCircuit</c> (a type test, never a call) is therefore read as a listener, from <c>Status</c> and <c>QueueCount</c> of the circuit,
/// and its <c>Latched</c> is never read: it is no latched sender.
/// </remarks>
/// <param name="services">The application's root service provider.</param>
internal sealed class WolverineRuntimeAgentParts(IServiceProvider services) : IWolverineAgentParts
{
    /// <inheritdoc />
    public WolverineAgentsSnapshot Read()
    {
        IWolverineRuntime? runtime = services.GetService<IWolverineRuntime>();

        if (runtime is null)
        {
            return WolverineAgentsSnapshot.Empty;
        }

        // Each enumeration walks a concurrent map that Wolverine adds to and removes from while the node runs: it is copied once, here, into the studio's own values.
        return Map(runtime.Endpoints.ActiveSendingAgents(), runtime.Endpoints.ActiveListeners());
    }

    /// <summary>Copies what the agents report into the studio's own values: reads three members of each sending agent and five of each listener, the two of a local queue's circuit, and calls no method of any.</summary>
    /// <param name="senders">The node's sending agents.</param>
    /// <param name="listeners">The node's listeners.</param>
    internal static WolverineAgentsSnapshot Map(IEnumerable<ISendingAgent> senders, IEnumerable<IListeningAgent> listeners)
    {
        List<WolverineSendingAgentInfo> sending = [];
        List<WolverineListenerInfo> listening = [];

        foreach (ISendingAgent agent in senders)
        {
            if (agent is IListenerCircuit queue)
            {
                // A local queue: its Latched is its receiving side's, so it is read as a listener and never as a sender.
                listening.Add(new WolverineListenerInfo(agent.Destination.ToString(), StatusOf(queue.Status), queue.QueueCount, null, false, IsLocalQueue: true));
            }
            else
            {
                sending.Add(new WolverineSendingAgentInfo(agent.Destination.ToString(), agent.Latched, agent.IsDurable));
            }
        }

        foreach (IListeningAgent agent in listeners)
        {
            listening.Add(new WolverineListenerInfo(agent.Uri.ToString(), StatusOf(agent.Status), agent.QueueCount, WolverineDisplay.Recorded(agent.LastQueueActivityAt), agent.ReceiverHasFaulted));
        }

        return new WolverineAgentsSnapshot(sending, listening);
    }

    private static WolverineListenerStatus StatusOf(ListeningStatus status) => status switch
    {
        ListeningStatus.Accepting => WolverineListenerStatus.Accepting,
        ListeningStatus.TooBusy => WolverineListenerStatus.TooBusy,
        ListeningStatus.Paused => WolverineListenerStatus.Paused,
        ListeningStatus.Stopped => WolverineListenerStatus.Stopped,
        ListeningStatus.GloballyLatched => WolverineListenerStatus.GloballyLatched,
        _ => WolverineListenerStatus.Unknown,
    };
}
