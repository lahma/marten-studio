using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Runtime;
using Wolverine.Transports;

namespace DataStudio.Wolverine.Tests.Modules;

/// <summary>
/// The real reading of this node's agents (<c>WolverineRuntimeAgentParts</c>, 3.1.2, issue #267): the plain members it copies, over fakes that throw on any method of either interface (so a read that paused, started, latched or enqueued fails
/// here and not only in the allow-list), and a host with no Wolverine or no started agent.
/// </summary>
public class WolverineRuntimeAgentPartsTests
{
    private static readonly DateTimeOffset Moved = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_latched_sender_a_paused_listener_a_faulted_one_and_an_accepting_one_are_copied_from_their_plain_members_and_no_method_is_called()
    {
        WolverineAgentsSnapshot snapshot = WolverineRuntimeAgentParts.Map(
            [new FakeSendingAgent("kafka://topic/orders", latched: true, durable: true), new FakeSendingAgent("http://example.com/hook", latched: false, durable: false)],
            [
                new FakeListeningAgent("kafka://topic/in", ListeningStatus.Paused, queue: 4, lastActivity: Moved),
                new FakeListeningAgent("rabbitmq://queue/work", ListeningStatus.Accepting, queue: 2, faulted: true),
                new FakeListeningAgent("local://orders/", ListeningStatus.Accepting),
                new FakeListeningAgent("kafka://topic/busy", ListeningStatus.TooBusy),
                new FakeListeningAgent("kafka://topic/off", ListeningStatus.Stopped),
                new FakeListeningAgent("kafka://topic/latched", ListeningStatus.GloballyLatched),
                new FakeListeningAgent("kafka://topic/new", ListeningStatus.Unknown),
                new FakeListeningAgent("kafka://topic/future", (ListeningStatus) 99),
            ]);

        snapshot.Senders.Should().Equal(
            new WolverineSendingAgentInfo("kafka://topic/orders", true, true),
            new WolverineSendingAgentInfo("http://example.com/hook", false, false));

        snapshot.Listeners.Select(static x => (x.Uri, x.Status, x.QueueCount, x.ReceiverHasFaulted)).Should().Equal(
            ("kafka://topic/in", WolverineListenerStatus.Paused, 4, false),
            ("rabbitmq://queue/work", WolverineListenerStatus.Accepting, 2, true),
            ("local://orders/", WolverineListenerStatus.Accepting, 0, false),
            ("kafka://topic/busy", WolverineListenerStatus.TooBusy, 0, false),
            ("kafka://topic/off", WolverineListenerStatus.Stopped, 0, false),
            ("kafka://topic/latched", WolverineListenerStatus.GloballyLatched, 0, false),
            ("kafka://topic/new", WolverineListenerStatus.Unknown, 0, false),
            ("kafka://topic/future", WolverineListenerStatus.Unknown, 0, false));

        snapshot.Listeners[0].LastQueueActivityAt.Should().Be(Moved);
        snapshot.Listeners[1].LastQueueActivityAt.Should().BeNull("Wolverine's default is the minimum time, which is not a time");
        snapshot.LatchedSenders.Should().Be(1);
        snapshot.LatchedDurableSenders.Should().Be(1);
        snapshot.ListenersNeedingAttention.Should().Be(3, "a faulted receiver, a too busy listener and one latched on every node; a paused, a stopped and an unknown one are not attention");
    }

    [Fact]
    public void A_local_queue_is_a_listener_read_from_its_circuit_and_never_a_latched_sender()
    {
        // The sample's SyncInventory queue: a DurableLocalQueue paused for thirty minutes by an error policy. It is in ActiveSendingAgents(), no ListeningAgent owns it, and its Latched (which its fake throws on) describes its receiver.
        WolverineAgentsSnapshot snapshot = WolverineRuntimeAgentParts.Map(
            [new FakeLocalQueue("local://datastudio.sample.wolverine.messaging.syncinventory/", ListeningStatus.Paused, queue: 7), new FakeLocalQueue("local://default/"), new FakeSendingAgent("kafka://topic/orders")],
            []);

        snapshot.Senders.Should().Equal(new WolverineSendingAgentInfo("kafka://topic/orders", false, true));
        snapshot.Listeners.Select(static x => (x.Uri, x.Status, x.QueueCount, x.LastQueueActivityAt, x.ReceiverHasFaulted)).Should().Equal(
            ("local://datastudio.sample.wolverine.messaging.syncinventory/", WolverineListenerStatus.Paused, 7, null, false),
            ("local://default/", WolverineListenerStatus.Accepting, 0, null, false));
        (snapshot.LatchedSenders, snapshot.LatchedDurableSenders, snapshot.ListenersNeedingAttention).Should().Be((0, 0, 0), "a paused queue resumes by itself and is no latched sender");
    }

    [Fact]
    public void A_local_queue_that_is_too_busy_is_shown_in_the_warning_tone_and_is_not_attention_and_a_listener_that_is_too_busy_is()
    {
        // A node that gives up a global-partition slot latches the slot's companion durable local queue, which Wolverine reports as TooBusy until this node takes the slot back: shown, not counted.
        WolverineAgentsSnapshot queue = WolverineRuntimeAgentParts.Map([new FakeLocalQueue("local://orders/", ListeningStatus.TooBusy, queue: 3)], []);
        WolverineAgentsSnapshot listener = WolverineRuntimeAgentParts.Map([], [new FakeListeningAgent("kafka://topic/in", ListeningStatus.TooBusy)]);

        queue.Senders.Should().BeEmpty();
        queue.Listeners.Should().ContainSingle().Which.Should().Match<WolverineListenerInfo>(static x => x.IsLocalQueue && x.ShowsWarning && !x.NeedsAttention);
        queue.ListenersNeedingAttention.Should().Be(0);
        listener.Listeners.Should().ContainSingle().Which.Should().Match<WolverineListenerInfo>(static x => !x.IsLocalQueue && x.ShowsWarning && x.NeedsAttention);
        listener.ListenersNeedingAttention.Should().Be(1);
    }

    [Fact]
    public void Only_a_durable_latched_sender_waits_in_the_outbox_and_one_address_counts_once()
    {
        WolverineAgentsSnapshot snapshot = new(
            [
                new WolverineSendingAgentInfo("kafka://topic/orders", true, true),
                new WolverineSendingAgentInfo("KAFKA://topic/orders", true, true),
                new WolverineSendingAgentInfo("http://example.com/hook", true, false),
                new WolverineSendingAgentInfo("kafka://topic/audit", false, true),
            ],
            []);

        (snapshot.LatchedSenders, snapshot.LatchedDurableSenders).Should().Be((2, 1));
    }

    [Theory]
    [InlineData("Accepting", false, false)]
    [InlineData("Accepting", true, true)]
    [InlineData("TooBusy", false, true)]
    [InlineData("GloballyLatched", false, true)]
    [InlineData("Paused", false, false)]
    [InlineData("Stopped", false, false)]
    [InlineData("Unknown", false, false)]
    public void A_listener_needs_attention_when_it_is_too_busy_or_latched_everywhere_or_its_receiver_faulted_and_a_paused_stopped_or_unknown_one_does_not(string status, bool faulted, bool attention) =>
        new WolverineListenerInfo("a://b/", Enum.Parse<WolverineListenerStatus>(status), 0, null, faulted).NeedsAttention.Should().Be(attention);

    [Theory]
    [InlineData("TooBusy", false, false, true)]
    [InlineData("GloballyLatched", false, true, true)]
    [InlineData("Accepting", true, true, true)]
    [InlineData("Paused", false, false, false)]
    [InlineData("Accepting", false, false, false)]
    public void A_local_queue_is_attention_when_it_is_latched_everywhere_or_faulted_and_a_too_busy_one_is_shown_in_the_warning_tone_and_not_counted(string status, bool faulted, bool attention, bool warns)
    {
        WolverineListenerInfo queue = new("a://b/", Enum.Parse<WolverineListenerStatus>(status), 0, null, faulted, IsLocalQueue: true);

        (queue.NeedsAttention, queue.ShowsWarning).Should().Be((attention, warns));
    }

    [Fact]
    public void A_faulted_receiver_is_not_accepting_whatever_the_status_says()
    {
        new WolverineListenerInfo("a://b/", WolverineListenerStatus.Accepting, 0, null, true).IsAccepting.Should().BeFalse();
        new WolverineListenerInfo("a://b/", WolverineListenerStatus.Accepting, 0, null, false).IsAccepting.Should().BeTrue();
    }

    [Fact]
    public void A_host_with_no_wolverine_has_no_agent()
    {
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        new WolverineRuntimeAgentParts(services).Read().Should().Be(WolverineAgentsSnapshot.Empty);
    }

    [Fact]
    public void A_real_wolverine_runtime_that_has_not_started_holds_no_agent_and_the_read_starts_none()
    {
        using IHost host = Host.CreateDefaultBuilder()
            .UseEnvironment(Environments.Production)
            .UseWolverine(static options =>
            {
                options.ServiceName = "wm-agents";
                options.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
                options.Discovery.DisableConventionalDiscovery();
            })
            .Build();

        WolverineAgentsSnapshot snapshot = new WolverineRuntimeAgentParts(host.Services).Read();

        snapshot.Senders.Should().BeEmpty();
        snapshot.Listeners.Should().BeEmpty();
        host.Services.GetRequiredService<IWolverineRuntime>().Endpoints.ActiveListeners().Should().BeEmpty("reading started nothing");
    }
}
