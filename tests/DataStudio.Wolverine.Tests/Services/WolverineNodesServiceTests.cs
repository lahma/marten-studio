using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;
using Wolverine.Runtime.Agents;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The Nodes and agents reads (D57): the main store only, the two reads of its node persistence and nothing else (the fake throws on any other member: persist, delete, assign, claim, lock, mark a health check), through the
/// shared snapshots, a whole-store read of the main store, the stale arithmetic against <c>StaleNodeTimeout</c>, and the stores and modes that keep no node records.
/// </summary>
public class WolverineNodesServiceTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Other = "wolverinedb://postgresql/localhost/other/wolverine";

    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private sealed record Rig(WolverineShellContext Context, FakeNodes Nodes, WolverineNodesService Service) : IDisposable
    {
        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(WolverineDurabilitySettings? settings = null, Action<WolverineModuleOptions>? configure = null, Action<IMessageStore>? prepare = null, IMessageStore? ancillary = null)
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeNodes nodes = FakeMessageStore.NodesOf(store);
        prepare?.Invoke(store);
        WolverineShellContext context = new(
            ancillary is null ? new FakeStoreParts { Main = store } : new FakeStoreParts { Ancillary = [ancillary] },
            configure,
            services =>
            {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(Now)));
                services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(settings ?? new WolverineDurabilitySettings(null, null, true, null, TimeSpan.FromMinutes(1), "Balanced"))));
            });

        return new Rig(context, nodes, context.Services.GetRequiredService<WolverineNodesService>());
    }

    [Fact]
    public async Task The_nodes_the_restrictions_and_the_hundred_recent_records_of_the_main_store_are_read_and_nothing_else()
    {
        using Rig rig = MakeRig();
        rig.Nodes.Nodes.AddRange([
            FakeNodes.Node(2, Now.AddSeconds(-10), agents: ["wolverinedb://postgresql/localhost/app/wolverine", "event-subscriptions://marten/main/orders"], description: "web-2"),
            FakeNodes.Node(1, Now.AddSeconds(-5), leader: true, description: "web-1")]);
        rig.Nodes.Restrictions.Add(new AgentRestriction(Guid.NewGuid(), new Uri("event-subscriptions://marten/main/orders"), AgentRestrictionType.Pinned, 2));
        rig.Nodes.Restrictions.Add(new AgentRestriction(Guid.NewGuid(), new Uri("wolverinedb://postgresql/localhost/app/wolverine"), AgentRestrictionType.Paused, 0));
        rig.Nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.LeadershipAssumed, Timestamp = Now.AddMinutes(-1), Description = "assumed" });

        WolverineNodesReport report = await rig.Service.ReadAsync(TestContext.Current.CancellationToken);

        report.Availability.Should().Be(WolverineNodesAvailability.Read);
        report.State!.Nodes.Select(static x => (x.Number, x.Description, x.IsLeader, x.Version)).Should().Equal((1, "web-1", true, "1.2.3.4"), (2, "web-2", false, "1.2.3.4"));
        report.State.Nodes[1].Agents.Should().Equal("event-subscriptions://marten/main/orders", "wolverinedb://postgresql/localhost/app/wolverine");
        report.State.Restrictions.Select(static x => (x.Agent, x.Pinned, x.NodeNumber)).Should().Equal(
            ("event-subscriptions://marten/main/orders", true, 2),
            ("wolverinedb://postgresql/localhost/app/wolverine", false, 0));
        report.Records!.Should().ContainSingle().Which.Should().Be(new WolverineNodeRecordRow(Now.AddMinutes(-1), 1, "LeadershipAssumed", "assumed", null));
        report.LeaderNumber.Should().Be(1);
        (rig.Nodes.StateCalls, rig.Nodes.RecordCalls, rig.Nodes.LastRecordCount).Should().Be((1, 1, 100));
    }

    [Fact]
    public async Task A_health_check_older_than_the_stale_node_timeout_is_stale_and_the_boundary_is_not()
    {
        using Rig rig = MakeRig(new WolverineDurabilitySettings(null, null, true, null, TimeSpan.FromMinutes(2), "Balanced"));
        rig.Nodes.Nodes.AddRange([
            FakeNodes.Node(1, Now.AddMinutes(-2), leader: true),
            FakeNodes.Node(2, Now.AddMinutes(-2).AddTicks(-1)),
            FakeNodes.Node(3, Now.AddSeconds(-1)),
            FakeNodes.Node(4, Now.AddHours(-1))]);

        WolverineNodesReport report = await rig.Service.ReadAsync(TestContext.Current.CancellationToken);

        report.StaleNodes.Select(static x => x.Number).Should().Equal(2, 4);
        report.IsStale(report.State!.Nodes[0]).Should().BeFalse("a health check exactly as old as the timeout is not older than it");

        using Rig unknown = MakeRig(new WolverineDurabilitySettings(null, null, true));
        unknown.Nodes.Nodes.Add(FakeNodes.Node(1, Now.AddDays(-9)));

        (await unknown.Service.ReadAsync(TestContext.Current.CancellationToken)).StaleNodes.Should().BeEmpty("a timeout that could not be read judges nothing stale");
    }

    [Fact]
    public async Task A_node_record_that_names_an_agent_has_it_and_the_default_uri_is_none()
    {
        using Rig rig = MakeRig();
        rig.Nodes.Records.AddRange([
            new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.AgentStarted, Timestamp = Now, Description = "x", AgentUri = new Uri("wolverinedb://a/b") },
            new NodeRecord { NodeNumber = 2, RecordType = NodeRecordType.NodeStopped, Timestamp = Now, Description = "y" }]);

        WolverineNodesReport report = await rig.Service.ReadAsync(TestContext.Current.CancellationToken);

        report.Records!.Select(static x => x.Agent).Should().Equal("wolverinedb://a/b", null);
    }

    [Fact]
    public async Task The_reads_are_shared_by_every_ask_within_a_refresh_interval_and_each_failure_is_a_value_of_its_own()
    {
        using Rig rig = MakeRig();
        rig.Nodes.Nodes.Add(FakeNodes.Node(1, Now));

        await rig.Service.ReadAsync(TestContext.Current.CancellationToken);
        await rig.Service.ReadAsync(TestContext.Current.CancellationToken);

        (rig.Nodes.StateCalls, rig.Nodes.RecordCalls).Should().Be((1, 1), "one read each per refresh interval, whatever the number of asks");

        using Rig failing = MakeRig();
        failing.Nodes.BeforeState = static () => throw new InvalidOperationException("secret");
        failing.Nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.NodeStarted, Timestamp = Now });

        WolverineNodesReport report = await failing.Service.ReadAsync(TestContext.Current.CancellationToken);

        (report.State, report.StateFailure).Should().Be(((WolverineNodeState?) null, (WolverineReadFailure?) WolverineReadFailure.Failed));
        report.Records.Should().ContainSingle("the records are their own read");
    }

    [Fact]
    public async Task A_read_that_runs_out_of_time_is_a_value()
    {
        using Rig rig = MakeRig(configure: static o => o.QueryTimeout = TimeSpan.FromSeconds(1));
        rig.Nodes.BeforeState = static () => new TaskCompletionSource().Task;

        WolverineNodesReport report = await rig.Service.ReadAsync(TestContext.Current.CancellationToken);

        report.StateFailure.Should().Be(WolverineReadFailure.TimedOut);
    }

    [Fact]
    public async Task It_is_a_whole_store_read_of_the_main_store_and_a_tenants_access_is_none()
    {
        using Rig rig = MakeRig(configure: static o => o.StoreAuthorizationPolicy = "stores");
        rig.Context.Authorization.Allow(static resource => resource.TenantId == "t1");

        WolverineNodesReport refused = await rig.Service.ReadAsync(TestContext.Current.CancellationToken);

        refused.Availability.Should().Be(WolverineNodesAvailability.NeedsWholeStore);
        (rig.Nodes.StateCalls, rig.Nodes.RecordCalls).Should().Be((0, 0));
        rig.Context.Authorization.Calls.Should().OnlyContain(static x => ((WolverineStoreResource) x.Resource).Store == Main && ((WolverineStoreResource) x.Resource).TenantId == null && ((WolverineStoreResource) x.Resource).Capability == null);

        rig.Context.Authorization.Allow(static _ => true);

        (await rig.Service.ReadAsync(TestContext.Current.CancellationToken)).Availability.Should().Be(WolverineNodesAvailability.Read);
    }

    [Fact]
    public async Task An_application_with_no_main_store_has_no_nodes_to_read()
    {
        IMessageStore ancillary = FakeMessageStore.Make(Other, MessageStoreRole.Ancillary);
        FakeNodes nodes = FakeMessageStore.NodesOf(ancillary);
        using Rig rig = MakeRig(ancillary: ancillary);

        (await rig.Service.ReadAsync(TestContext.Current.CancellationToken)).Availability.Should().Be(WolverineNodesAvailability.NoMainStore);
        nodes.StateCalls.Should().Be(0, "nodes are the main store's: an ancillary store's are never read");
    }

    [Theory]
    [InlineData("MediatorOnly")]
    [InlineData("Serverless")]
    [InlineData("ServerlessWithOutbox")]
    public async Task A_durability_mode_that_registers_no_node_keeps_no_records_and_reads_none(string mode)
    {
        using Rig rig = MakeRig(new WolverineDurabilitySettings(null, null, false, null, TimeSpan.FromMinutes(1), mode));

        WolverineNodesReport report = await rig.Service.ReadAsync(TestContext.Current.CancellationToken);

        (report.Availability, report.ModeWords).Should().Be((WolverineNodesAvailability.KeepsNoRecords, mode));
        (rig.Nodes.StateCalls, rig.Nodes.RecordCalls).Should().Be((0, 0));
    }

    [Fact]
    public async Task A_store_whose_node_persistence_is_wolverines_null_persistence_keeps_no_records()
    {
        using Rig rig = MakeRig(prepare: static store => FakeMessageStore.SetNodes(store, new NullMessageStore().Nodes));

        (await rig.Service.ReadAsync(TestContext.Current.CancellationToken)).Availability.Should().Be(WolverineNodesAvailability.KeepsNoRecords);
    }
}
