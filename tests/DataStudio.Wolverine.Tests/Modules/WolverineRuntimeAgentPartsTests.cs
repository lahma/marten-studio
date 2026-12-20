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
    private static readonly DateTimeOffset Sent = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_latched_sender_a_paused_listener_a_faulted_one_and_an_accepting_one_are_copied_from_their_plain_members_and_no_method_is_called()
    {
        WolverineAgentsSnapshot snapshot = WolverineRuntimeAgentParts.Map(
            [new FakeSendingAgent("kafka://topic/orders", latched: true, durable: true, lastSent: Sent), new FakeSendingAgent("local://replies/", latched: false, durable: false)],
            [
                new FakeListeningAgent("kafka://topic/in", ListeningStatus.Paused, queue: 4, lastActivity: Sent),
                new FakeListeningAgent("rabbitmq://queue/work", ListeningStatus.Accepting, queue: 2, faulted: true),
                new FakeListeningAgent("local://orders/", ListeningStatus.Accepting),
                new FakeListeningAgent("kafka://topic/busy", ListeningStatus.TooBusy),
                new FakeListeningAgent("kafka://topic/off", ListeningStatus.Stopped),
                new FakeListeningAgent("kafka://topic/latched", ListeningStatus.GloballyLatched),
                new FakeListeningAgent("kafka://topic/new", ListeningStatus.Unknown),
                new FakeListeningAgent("kafka://topic/future", (ListeningStatus) 99),
            ]);

        snapshot.Senders.Should().Equal(
            new WolverineSendingAgentInfo("kafka://topic/orders", true, true, Sent),
            new WolverineSendingAgentInfo("local://replies/", false, false, null));

        snapshot.Listeners.Select(static x => (x.Uri, x.Status, x.QueueCount, x.ReceiverHasFaulted)).Should().Equal(
            ("kafka://topic/in", WolverineListenerStatus.Paused, 4, false),
            ("rabbitmq://queue/work", WolverineListenerStatus.Accepting, 2, true),
            ("local://orders/", WolverineListenerStatus.Accepting, 0, false),
            ("kafka://topic/busy", WolverineListenerStatus.TooBusy, 0, false),
            ("kafka://topic/off", WolverineListenerStatus.Stopped, 0, false),
            ("kafka://topic/latched", WolverineListenerStatus.GloballyLatched, 0, false),
            ("kafka://topic/new", WolverineListenerStatus.Unknown, 0, false),
            ("kafka://topic/future", WolverineListenerStatus.Unknown, 0, false));

        snapshot.Listeners[0].LastQueueActivityAt.Should().Be(Sent);
        snapshot.Listeners[1].LastQueueActivityAt.Should().BeNull("Wolverine's default is the minimum time, which is not a time");
        snapshot.LatchedSenders.Should().Be(1);
        snapshot.ListenersNotAccepting.Should().Be(7, "paused, faulted, too busy, stopped, latched and two unknown do not take messages; the one accepting listener does");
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
