using DataStudio.Wolverine.Services;

using Wolverine;
using Wolverine.Configuration;
using Wolverine.Transports;
using Wolverine.Transports.Sending;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A sending agent that answers the three plain members the module reads and throws on every other member (<c>LastMessageSentAt</c> among them: it is never read): a read that called a method (enqueue, store and forward) would fail the test that made it, not only the allow-list's ban.
/// </summary>
/// <param name="destination">The address it sends to.</param>
/// <param name="latched">Whether it stopped sending.</param>
/// <param name="durable">Whether it sends through the outbox.</param>
internal sealed class FakeSendingAgent(string destination, bool latched = false, bool durable = true) : ISendingAgent
{
    /// <inheritdoc />
    public Uri Destination { get; } = new(destination);

    /// <inheritdoc />
    public Uri? ReplyUri
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public bool Latched { get; } = latched;

    /// <inheritdoc />
    public bool IsDurable { get; } = durable;

    /// <inheritdoc />
    public bool SupportsNativeScheduledSend => throw new NotSupportedException();

    /// <inheritdoc />
    public Endpoint Endpoint => throw new NotSupportedException();

    /// <inheritdoc />
    public DateTimeOffset LastMessageSentAt => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask EnqueueOutgoingAsync(Envelope envelope) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask StoreAndForwardAsync(Envelope envelope) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask<bool> TryStoreOutgoingAsync(Envelope envelope) => throw new NotSupportedException();
}

/// <summary>
/// A local queue as Wolverine 7 builds it (<c>DurableLocalQueue</c>, <c>BufferedLocalQueue</c>): a sending agent that is also an <c>IListenerCircuit</c> and no <c>ListeningAgent</c>. It answers its address, and <c>Status</c> and <c>QueueCount</c> of its circuit, and throws on
/// every other member: its <c>Latched</c> (which describes its receiving side) and <c>IsDurable</c> are never read, and nothing is called.
/// </summary>
/// <param name="destination">The address it is at.</param>
/// <param name="status">What its receiver is doing.</param>
/// <param name="queue">Its queue count.</param>
internal sealed class FakeLocalQueue(string destination, ListeningStatus status = ListeningStatus.Accepting, int queue = 0) : ISendingAgent, IListenerCircuit
{
    /// <inheritdoc />
    public Uri Destination { get; } = new(destination);

    /// <inheritdoc />
    public ListeningStatus Status { get; } = status;

    /// <inheritdoc />
    public int QueueCount { get; } = queue;

    /// <inheritdoc />
    public Uri? ReplyUri
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public bool Latched => throw new NotSupportedException();

    /// <inheritdoc />
    public bool IsDurable => throw new NotSupportedException();

    /// <inheritdoc />
    public bool SupportsNativeScheduledSend => throw new NotSupportedException();

    /// <inheritdoc />
    public Endpoint Endpoint => throw new NotSupportedException();

    /// <inheritdoc />
    public DateTimeOffset LastMessageSentAt => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask EnqueueOutgoingAsync(Envelope envelope) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask StoreAndForwardAsync(Envelope envelope) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask<bool> TryStoreOutgoingAsync(Envelope envelope) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask PauseAsync(TimeSpan pauseTime) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask PauseWithDrainAsync(TimeSpan pauseTime) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask StartAsync() => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask RestartAsync(bool force = true) => throw new NotSupportedException();

    /// <inheritdoc />
    public Task EnqueueDirectlyAsync(IEnumerable<Envelope> envelopes) => throw new NotSupportedException();
}

/// <summary>A listener that answers the five plain members the module reads and throws on every other member: pausing, starting, stopping and latching it are not things a read does.</summary>
/// <param name="uri">The address it listens on.</param>
/// <param name="status">What it is doing.</param>
/// <param name="queue">Its queue count.</param>
/// <param name="faulted">Whether its receiver faulted.</param>
/// <param name="lastActivity">When its queue last moved.</param>
internal sealed class FakeListeningAgent(string uri, ListeningStatus status = ListeningStatus.Accepting, int queue = 0, bool faulted = false, DateTimeOffset? lastActivity = null) : IListeningAgent
{
    /// <inheritdoc />
    public Uri Uri { get; } = new(uri);

    /// <inheritdoc />
    public ListeningStatus Status { get; } = status;

    /// <inheritdoc />
    public int QueueCount { get; } = queue;

    /// <inheritdoc />
    public DateTimeOffset LastQueueActivityAt { get; } = lastActivity ?? default;

    /// <inheritdoc />
    public bool ReceiverHasFaulted { get; } = faulted;

    /// <inheritdoc />
    public Endpoint Endpoint => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask PauseAsync(TimeSpan pauseTime) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask PauseWithDrainAsync(TimeSpan pauseTime) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask StartAsync() => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask RestartAsync(bool force = true) => throw new NotSupportedException();

    /// <inheritdoc />
    public Task EnqueueDirectlyAsync(IEnumerable<Envelope> envelopes) => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask StopAndDrainAsync() => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask MarkAsTooBusyAndStopReceivingAsync() => throw new NotSupportedException();

    /// <inheritdoc />
    public ValueTask LatchPermanently() => throw new NotSupportedException();
}

/// <summary>What the pages read of this node's agents, written out in a test.</summary>
/// <param name="snapshot">The agents the fake node holds.</param>
internal sealed class FakeAgentParts(WolverineAgentsSnapshot? snapshot = null) : IWolverineAgentParts
{
    /// <summary>How many times a page asked.</summary>
    public int Reads { get; private set; }

    /// <inheritdoc />
    public WolverineAgentsSnapshot Read()
    {
        Reads++;

        return snapshot ?? WolverineAgentsSnapshot.Empty;
    }
}
