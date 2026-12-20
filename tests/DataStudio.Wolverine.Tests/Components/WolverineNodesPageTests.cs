using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;
using Wolverine.Runtime.Agents;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// Nodes and agents (D55, the monitor shape; D57) rendered in the real shell over a fake of what Wolverine holds: every settled state has exactly one <c>data-ms-main</c>, the status line says the nodes, the leader and the
/// stale health checks and links to the first stale node's row, each node's agents open in place grouped by their scheme, the restrictions and the recent records are folded, and a main store that keeps no records, an
/// ancillary-only host and a visitor with no whole-store access each say so in one sentence.
/// </summary>
public class WolverineNodesPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private static readonly WolverineDurabilitySettings Balanced = new(null, null, true, null, TimeSpan.FromMinutes(1), "Balanced");

    private static (WolverineShellContext Context, FakeNodes Nodes) Rig(WolverineDurabilitySettings? settings = null, bool policy = false, bool ancillaryOnly = false, string[]? tenants = null, MessageStoreRole role = MessageStoreRole.Main)
    {
        IMessageStore store = FakeMessageStore.Make(Main, ancillaryOnly ? MessageStoreRole.Ancillary : role, tenants ?? []);
        FakeNodes nodes = FakeMessageStore.NodesOf(store);

        return (
            new WolverineShellContext(
                ancillaryOnly ? new FakeStoreParts { Ancillary = [store] } : new FakeStoreParts { Main = store },
                policy ? static o => o.StoreAuthorizationPolicy = "stores" : null,
                services => services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(settings ?? Balanced)))),
            nodes);
    }

    private static IRenderedComponent<WolverineNodes> Open(WolverineShellContext context, string query = "")
    {
        context.Navigate("studio/wolverine/nodes" + query);
        IRenderedComponent<WolverineNodes> page = context.Render<WolverineNodes>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    [Fact]
    public void One_node_is_a_row_with_its_number_leader_chip_description_times_version_and_agent_count()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig();
        using WolverineShellContext owner = context;
        nodes.Nodes.Add(FakeNodes.Node(3, DateTimeOffset.UtcNow.AddSeconds(-20), leader: true, agents: ["wolverinedb://postgresql/localhost/app/wolverine"], description: "web-3"));

        IRenderedComponent<WolverineNodes> page = Open(context);

        page.Find("h1").TextContent.Should().Be("Nodes and agents");
        Text(page.Find(".ms-fact-line")).Should().Contain("1 node").And.Contain("node 3 leader").And.Contain("0 stale health checks");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Node", "Description", "Started", "Last health check", "Version", "Agents");
        IElement row = page.Find("[data-ms-main] table.ms-table tbody tr");
        row.Id.Should().Be("ms-wn-node-3");
        string[] cells = [.. row.QuerySelectorAll("td").Select(static x => Text(x))];
        cells[0].Should().Be("3 leader");
        cells[1].Should().Be("web-3");
        cells[2].Should().Contain("ago");
        cells[3].Should().Contain("ago").And.NotContain("stale");
        cells[4].Should().Be("1.2.3.4");
        cells[5].Should().Be("Agents (2)");
        row.QuerySelector("button")!.GetAttribute("aria-label").Should().Be("Agents (2) of node 3");
        page.FindAll("code").Should().BeEmpty("the agents open on request");
    }

    [Fact]
    public void A_nodes_agents_open_in_place_grouped_by_the_scheme_of_their_uri_and_close_again()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig();
        using WolverineShellContext owner = context;
        nodes.Nodes.Add(FakeNodes.Node(1, DateTimeOffset.UtcNow, leader: true, agents: ["wolverinedb://postgresql/localhost/app/wolverine", "event-subscriptions://marten/main/orders", "rabbitmq://queue/orders"]));
        nodes.Nodes.Add(FakeNodes.Node(2, DateTimeOffset.UtcNow));
        IRenderedComponent<WolverineNodes> page = Open(context);

        page.FindAll("table.ms-table tbody tr button")[0].Click();

        // Each click's render is awaited, not assumed: under a loaded run the renderer's dispatcher can draw it a moment after Click returns.
        IElement detail = page.WaitForElement("[role=group]");
        Text(detail).Should().StartWith("Leader").And.Contain("Durability").And.Contain("Event subscriptions").And.Contain("Other agents (rabbitmq)");
        detail.QuerySelectorAll("code").Select(static x => x.TextContent).Should().Equal("wolverine://leader/", "wolverinedb://postgresql/localhost/app/wolverine", "event-subscriptions://marten/main/orders", "rabbitmq://queue/orders");
        page.FindAll("table.ms-table tbody tr button")[0].GetAttribute("aria-expanded").Should().Be("true");
        page.FindAll("table.ms-table tbody tr button")[0].GetAttribute("aria-label").Should().Be("Agents (4) of node 1", "the name does not change with the state");
        detail.ParentElement!.TagName.Should().Be("TD", "the group is a div inside the cell");
        detail.TagName.Should().Be("DIV");
        detail.ParentElement.HasAttribute("role").Should().BeFalse();

        page.FindAll("table.ms-table tbody tr button")[1].Click();
        page.WaitForAssertion(() => page.FindAll("[role=group]").Should().HaveCount(2));
        Text(page.FindAll("[role=group]")[1]).Should().Be("This node runs no agent.");

        page.FindAll("table.ms-table tbody tr button")[0].Click();
        page.WaitForAssertion(() => page.FindAll("[role=group]").Should().ContainSingle());
    }

    [Fact]
    public void A_stale_health_check_is_a_chip_and_the_status_line_links_to_the_first_stale_nodes_row()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig();
        using WolverineShellContext owner = context;
        nodes.Nodes.AddRange([FakeNodes.Node(1, DateTimeOffset.UtcNow, leader: true), FakeNodes.Node(2, DateTimeOffset.UtcNow.AddMinutes(-5)), FakeNodes.Node(3, DateTimeOffset.UtcNow.AddHours(-1))]);

        IRenderedComponent<WolverineNodes> page = Open(context);

        Text(page.Find(".ms-fact-line")).Should().Contain("3 nodes").And.Contain("2 stale health checks");
        page.Find(".ms-fact-line a.ms-fact-link").GetAttribute("href").Should().Contain("wolverine/nodes?").And.EndWith("#ms-wn-node-2");
        page.FindAll("table.ms-table tbody tr").Select(static x => x.QuerySelectorAll("td")[3].QuerySelector(".ms-chip-warning") is not null).Should().Equal(false, true, true);
        page.Find("#ms-wn-node-2").Should().NotBeNull("the link has a row to land on");
    }

    [Fact]
    public void The_restrictions_and_the_recent_records_are_folded_panels_below_the_table()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig();
        using WolverineShellContext owner = context;
        nodes.Nodes.Add(FakeNodes.Node(1, DateTimeOffset.UtcNow, leader: true));
        nodes.Restrictions.Add(new AgentRestriction(Guid.NewGuid(), new Uri("event-subscriptions://marten/main/orders"), AgentRestrictionType.Pinned, 1));
        nodes.Restrictions.Add(new AgentRestriction(Guid.NewGuid(), new Uri("rabbitmq://queue/slow"), AgentRestrictionType.Paused, 0));
        nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.AgentStarted, Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2), Description = "wolverine://leader" });

        IRenderedComponent<WolverineNodes> page = Open(context);

        IElement[] panels = [.. page.FindAll("details.ms-collapsible")];
        panels.Select(static x => x.GetAttribute("data-ms-remember")).Should().Equal("wolverine.nodes.restrictions", "wolverine.nodes.records");
        panels.Should().OnlyContain(static x => !x.HasAttribute("open"), "folded by default");
        Text(panels[0].QuerySelector("summary")!).Should().StartWith("Agent restrictions").And.EndWith("2 restrictions");
        panels[0].QuerySelectorAll("tbody tr").Select(static x => Text(x)).Should().Equal("event-subscriptions://marten/main/orders pinned to node 1", "rabbitmq://queue/slow paused");
        Text(panels[1].QuerySelector("summary")!).Should().StartWith("Recent node records").And.EndWith("1 record");
        Text(panels[1].QuerySelector("tbody tr")!).Should().Contain("1").And.Contain("AgentStarted").And.Contain("wolverine://leader");
        panels.Should().OnlyContain(static x => x.Closest("[data-ms-main]") == null, "the table alone is the page's main");
    }

    [Fact]
    public void A_store_with_no_node_is_one_empty_state_that_is_the_main_with_the_mode()
    {
        (WolverineShellContext context, FakeNodes _) = Rig();
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineNodes> page = Open(context);

        Text(page.Find("[data-ms-main]")).Should().Be("Wolverine has registered no node in the main message store (durability mode: Balanced).");
        page.FindAll("table").Should().BeEmpty();
    }

    [Fact]
    public void A_durability_mode_that_keeps_no_records_says_so_with_the_mode_and_reads_nothing()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig(new WolverineDurabilitySettings(null, null, false, null, TimeSpan.FromMinutes(1), "Serverless"));
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineNodes> page = Open(context);

        Text(page.Find("[data-ms-main]")).Should().Contain("keeps no node records").And.Contain("Serverless");
        (nodes.StateCalls, nodes.RecordCalls).Should().Be((0, 0));
    }

    [Fact]
    public void A_visitor_allowed_one_tenant_of_the_main_store_gets_one_sentence_as_the_main_and_nothing_is_read()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig(policy: true, tenants: ["t1", "t2"], role: MessageStoreRole.Tenant);
        using WolverineShellContext owner = context;
        context.Authorization.Allow(static resource => resource.TenantId == "t1");
        nodes.Nodes.Add(FakeNodes.Node(1, DateTimeOffset.UtcNow));

        IRenderedComponent<WolverineNodes> page = Open(context, "?mstore=" + Uri.EscapeDataString(Main) + "&mtenant=t1");

        Text(page.Find("[data-ms-main]")).Should().Be(WolverineText.NodesWholeStoreNeeded);
        (nodes.StateCalls, nodes.RecordCalls).Should().Be((0, 0));
        page.FindAll("table").Should().BeEmpty();
    }

    [Fact]
    public void A_host_with_no_main_store_says_so_as_the_main()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig(ancillaryOnly: true);
        using WolverineShellContext owner = context;

        Text(Open(context).Find("[data-ms-main]")).Should().Be(WolverineText.NodesNoMainStore);
        nodes.StateCalls.Should().Be(0);
    }

    [Fact]
    public void A_settled_page_has_exactly_one_main_no_inline_style_no_primary_and_every_table_in_its_own_scroll_region()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig();
        using WolverineShellContext owner = context;
        nodes.Nodes.Add(FakeNodes.Node(1, DateTimeOffset.UtcNow, leader: true));
        nodes.Restrictions.Add(new AgentRestriction(Guid.NewGuid(), new Uri("rabbitmq://queue/slow"), AgentRestrictionType.Paused, 0));
        nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.NodeStarted, Timestamp = DateTimeOffset.UtcNow });

        IRenderedComponent<WolverineNodes> page = Open(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("[style]").Where(static x => x.Closest(".ms-menu-button, .ms-hint") is null).Should().BeEmpty();
        page.FindAll("table.ms-table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"));
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue();
        page.FindAll("button.ms-btn-primary, button.ms-button-primary").Should().BeEmpty();
        page.Find(".ms-about").TextContent.Should().Contain("wolverine_nodes").And.Contain("assigns, claims, locks and ejects nothing");
    }

    [Fact]
    public void An_assignment_record_is_in_words_naming_the_nodes_as_the_table_does_and_keeps_its_text_as_the_title()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig();
        using WolverineShellContext owner = context;
        WolverineNode first = FakeNodes.Node(1, DateTimeOffset.UtcNow, leader: true);
        WolverineNode second = FakeNodes.Node(2, DateTimeOffset.UtcNow);
        Guid gone = Guid.Parse("8b3fe0ff-818c-4fd4-b164-5311990d200d");
        nodes.Nodes.AddRange([first, second]);
        nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.AssignmentChanged, Timestamp = DateTimeOffset.UtcNow, Description = Command("AssignAgent", "wolverinedb://postgresql/localhost/app/public", second.NodeId) });
        nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.AssignmentChanged, Timestamp = DateTimeOffset.UtcNow, Description = Command("StopRemoteAgent", "wolverine://leader/", gone) });
        nodes.Records.Add(new NodeRecord
        {
            NodeNumber = 1,
            RecordType = NodeRecordType.AssignmentChanged,
            Timestamp = DateTimeOffset.UtcNow,
            Description = $"ReassignAgent {{ AgentUri = wolverine://leader/, OriginalNode = NodeDestination {{ NodeId = {first.NodeId}, ControlUri = tcp://a/ }}, ActiveNode = NodeDestination {{ NodeId = {second.NodeId}, ControlUri = tcp://b/ }}, DestinationNodeId = {first.NodeId} }}",
        });
        nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.AssignmentChanged, Timestamp = DateTimeOffset.UtcNow, Description = "AssignAgents { AgentUris = System.Uri[] }" });

        IRenderedComponent<WolverineNodes> page = Open(context);

        IElement[] cells = [.. page.FindAll("details.ms-collapsible")[1].QuerySelectorAll("tbody tr").Select(static x => x.QuerySelectorAll("td")[3])];
        cells.Select(static x => Text(x)).Should().Equal(
            "wolverinedb://postgresql/localhost/app/public assigned to node 2",
            "wolverine://leader/ stopped on node 8b3fe0ff",
            "wolverine://leader/ moved from node 1 to node 2",
            "AssignAgents { AgentUris = System.Uri[] }");
        cells[0].GetAttribute("title").Should().StartWith("AssignAgent { AgentUri = wolverinedb://postgresql/localhost/app/public");
        cells.Take(3).Select(static x => x.QuerySelector("code")!.TextContent).Should().Equal("wolverinedb://postgresql/localhost/app/public", "wolverine://leader/", "wolverine://leader/");
        cells[0].InnerHtml.Should().EndWith("</code> assigned to node 2");
        cells[3].QuerySelector("code").Should().BeNull("a record in Wolverine's own text is plain text");
    }

    private static string Command(string name, string agent, Guid node) =>
        $"{name} {{ AgentUri = {agent}, Destination = NodeDestination {{ NodeId = {node}, ControlUri = dbcontrol://{node}/ }}, DestinationNodeId = {node} }}";

    [Fact]
    public void A_page_that_has_not_read_yet_shows_the_loading_line_and_no_main_and_a_failed_read_is_the_main()
    {
        (WolverineShellContext context, FakeNodes nodes) = Rig();
        using WolverineShellContext owner = context;
        TaskCompletionSource never = new();
        nodes.BeforeState = () => never.Task;
        context.Navigate("studio/wolverine/nodes");

        IRenderedComponent<WolverineNodes> page = context.Render<WolverineNodes>();

        Polling.Until(() => nodes.StateCalls == 1, "the page to ask the store for its nodes");
        page.FindAll("[data-ms-main]").Should().BeEmpty();

        never.SetException(new InvalidOperationException("secret"));
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
        Text(page.Find("[data-ms-main]")).Should().Contain("Could not read the nodes of the main message store.").And.NotContain("secret");
    }
}
