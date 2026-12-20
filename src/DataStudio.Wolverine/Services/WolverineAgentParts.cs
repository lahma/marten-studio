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

/// <summary>One sending agent of this node: four plain members of Wolverine's <c>ISendingAgent</c>, copied, so that nothing of Wolverine's is kept past the read.</summary>
/// <param name="Destination">The address it sends to (the endpoint's address).</param>
/// <param name="Latched">Whether it stopped sending: what it would send waits, in its outbox when it has one, until it recovers.</param>
/// <param name="IsDurable">Whether it sends through the message store's outbox.</param>
/// <param name="LastMessageSentAt">When it last sent, or <see langword="null" /> when it has not (Wolverine's own default is the minimum time).</param>
internal sealed record WolverineSendingAgentInfo(string Destination, bool Latched, bool IsDurable, DateTimeOffset? LastMessageSentAt);

/// <summary>One listener of this node: five plain members of Wolverine's <c>IListeningAgent</c>, copied.</summary>
/// <param name="Uri">The address it listens on (the endpoint's address).</param>
/// <param name="Status">What it is doing.</param>
/// <param name="QueueCount">The messages it holds that are not yet handled.</param>
/// <param name="LastQueueActivityAt">When its queue last moved, or <see langword="null" /> when Wolverine reports no time.</param>
/// <param name="ReceiverHasFaulted">Whether its receiver faulted for good: it looks alive and drops what it receives.</param>
internal sealed record WolverineListenerInfo(string Uri, WolverineListenerStatus Status, int QueueCount, DateTimeOffset? LastQueueActivityAt, bool ReceiverHasFaulted)
{
    /// <summary>Whether it takes messages: accepting, and its receiver not faulted.</summary>
    public bool IsAccepting => Status == WolverineListenerStatus.Accepting && !ReceiverHasFaulted;
}

/// <summary>What this node's sending agents and listeners are doing, as the serving node sees it: another node sees its own.</summary>
/// <param name="Senders">The sending agents.</param>
/// <param name="Listeners">The listeners.</param>
internal sealed record WolverineAgentsSnapshot(IReadOnlyList<WolverineSendingAgentInfo> Senders, IReadOnlyList<WolverineListenerInfo> Listeners)
{
    /// <summary>The snapshot of a host with no Wolverine, or one that has started no agent.</summary>
    public static WolverineAgentsSnapshot Empty { get; } = new([], []);

    /// <summary>How many sending agents are latched.</summary>
    public int LatchedSenders => Senders.Count(static x => x.Latched);

    /// <summary>How many listeners do not take messages.</summary>
    public int ListenersNotAccepting => Listeners.Count(static x => !x.IsAccepting);
}

/// <summary>What the Message handlers and Message stores pages read of this node's agents: the seam that lets their logic be tested without a host (D57). The real reading is <see cref="WolverineRuntimeAgentParts" />.</summary>
internal interface IWolverineAgentParts
{
    /// <summary>Reads this node's sending agents and listeners from memory. Pure: no IO, and it never throws for a host that has no Wolverine.</summary>
    WolverineAgentsSnapshot Read();
}

/// <summary>
/// The real reading, of the host's own endpoint collection (D57, "Message handlers"): <c>IWolverineRuntime.Endpoints.ActiveSendingAgents()</c> and <c>ActiveListeners()</c>, which are in-memory enumerations of the agents this node
/// has started, and four plain members of each sending agent and five of each listener. It calls no method of either type (pause, start, restart, stop, latch, enqueue, store and forward are banned by
/// <c>WolverineCallAllowListTests</c>), and it sees this node only: another node of the application has its own agents. Read only once the host has started, as every other read of the runtime is.
/// </summary>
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

    /// <summary>Copies what the agents report into the studio's own values: reads four members of each sending agent and five of each listener, and calls no method of either.</summary>
    /// <param name="senders">The node's sending agents.</param>
    /// <param name="listeners">The node's listeners.</param>
    internal static WolverineAgentsSnapshot Map(IEnumerable<ISendingAgent> senders, IEnumerable<IListeningAgent> listeners)
    {
        List<WolverineSendingAgentInfo> sending = [];

        foreach (ISendingAgent agent in senders)
        {
            sending.Add(new WolverineSendingAgentInfo(agent.Destination.ToString(), agent.Latched, agent.IsDurable, WolverineDisplay.Recorded(agent.LastMessageSentAt)));
        }

        List<WolverineListenerInfo> listening = [];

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
