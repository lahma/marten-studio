using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>The Message handlers reads (D57): the configuration Wolverine holds, filtered by message type and handler type with the case ignored, in order, and the filter's address.</summary>
public class WolverineHandlersServiceTests
{
    private static WolverineHandlersSnapshot Snapshot() => new(
        [
            FakeHandlerParts.Chain("Orders.PlaceOrder", "Orders.PlaceOrderHandler"),
            FakeHandlerParts.Chain("Billing.Charge", "Billing.ChargeHandler", saga: "Billing.ChargeSaga"),
            FakeHandlerParts.Chain("Billing.Charge", "Billing.AuditHandler"),
            FakeHandlerParts.Chain("Orders.Cancel", "Orders.CancelHandler", sticky: "rabbitmq://queue/cancel"),
        ],
        [FakeHandlerParts.Endpoint("local://orders"), FakeHandlerParts.Endpoint("local://replies", system: true)],
        ["Orders", "Billing"]);

    private static WolverineHandlersService Service(WolverineHandlersSnapshot? snapshot = null, WolverineAgentsSnapshot? agents = null, TimeProvider? clock = null) => new(new FakeHandlerParts(snapshot ?? Snapshot()), new FakeAgentParts(agents), clock);

    [Fact]
    public void Every_chain_is_listed_by_message_type_then_handler_and_endpoints_by_address()
    {
        WolverineHandlersPage page = Service().Read(new WolverineHandlersFilter());

        page.Chains.Select(static x => (x.MessageType, x.Handlers[0].HandlerType)).Should().Equal(
            ("Billing.Charge", "Billing.AuditHandler"),
            ("Billing.Charge", "Billing.ChargeHandler"),
            ("Orders.Cancel", "Orders.CancelHandler"),
            ("Orders.PlaceOrder", "Orders.PlaceOrderHandler"));
        page.Endpoints.Select(static x => x.Uri).Should().Equal("local://orders", "local://replies");
        (page.TotalChains, page.NoHandlers).Should().Be((4, false));
        page.SearchedAssemblies.Should().Equal("Orders", "Billing");
    }

    [Theory]
    [InlineData("charge", null, 2)]
    [InlineData("ORDERS", null, 2)]
    [InlineData(null, "ChargeSaga", 1)]
    [InlineData(null, "auditHandler", 1)]
    [InlineData("charge", "audit", 1)]
    [InlineData("nothing", null, 0)]
    public void A_filter_keeps_the_chains_whose_names_contain_its_text_ignoring_case(string? message, string? handler, int expected)
    {
        WolverineHandlersPage page = Service().Read(new WolverineHandlersFilter { MessageType = message, HandlerType = handler });

        page.Chains.Should().HaveCount(expected);
        page.TotalChains.Should().Be(4, "the total is before the filter, so that a filter that matches nothing is not taken for a host with no handler");
        page.NoHandlers.Should().BeFalse();
    }

    [Fact]
    public void A_host_with_no_chain_has_no_handlers_and_its_searched_assemblies()
    {
        WolverineHandlersPage page = Service(new WolverineHandlersSnapshot([], [], ["Orders.Api"])).Read(new WolverineHandlersFilter());

        (page.NoHandlers, page.Chains.Count).Should().Be((true, 0));
        page.SearchedAssemblies.Should().Equal("Orders.Api");
    }

    [Fact]
    public void The_count_of_http_endpoints_travels_with_the_page()
    {
        Service(new WolverineHandlersSnapshot([], [], ["Orders.Api"], 5)).Read(new WolverineHandlersFilter()).HttpEndpoints.Should().Be(5);
        Service(new WolverineHandlersSnapshot([], [], [])).Read(new WolverineHandlersFilter()).HttpEndpoints.Should().Be(0);
    }

    [Theory]
    [InlineData("?type=Orders&handler=Cancel", "Orders", "Cancel")]
    [InlineData("?type=&handler=%20%20", null, null)]
    public void An_address_round_trips_and_an_empty_or_blank_value_is_absent(string query, string? message, string? handler)
    {
        WolverineHandlersFilter filter = WolverineHandlersFilter.FromAddress("https://host/studio/wolverine/handlers" + query);

        (filter.MessageType, filter.HandlerType).Should().Be((message, handler));
        WolverineHandlersFilter.FromAddress("https://host/" + filter.Href(null, null)).Should().Be(filter);
    }

    [Fact]
    public void A_value_longer_than_a_name_the_log_keeps_is_absent()
    {
        WolverineHandlersFilter.FromAddress("https://host/studio/wolverine/handlers?type=" + new string('x', 5000)).MessageType.Should().BeNull();
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private const string SecretAddress = "https://hooks.example.com/services/T0000000000000000000/B000000000000000000/secretsecretsecret1234";

    [Fact]
    public void An_endpoint_takes_this_nodes_sender_and_listener_by_its_address_and_one_this_node_has_no_agent_for_takes_none()
    {
        WolverineSendingAgentInfo latched = new("local://orders", true, true);
        WolverineListenerInfo paused = new("local://orders", WolverineListenerStatus.Paused, 4, Now.AddMinutes(-1), false);

        WolverineHandlersPage page = Service(agents: new WolverineAgentsSnapshot([latched], [paused]), clock: new FixedTimeProvider(Now)).Read(new WolverineHandlersFilter());

        page.Endpoints.Single(static x => x.Uri == "local://orders").Sender.Should().Be(latched);
        page.Endpoints.Single(static x => x.Uri == "local://orders").Listener.Should().Be(paused);
        page.Endpoints.Single(static x => x.Uri == "local://replies").Sender.Should().BeNull();
        page.Endpoints.Single(static x => x.Uri == "local://replies").Listener.Should().BeNull("an endpoint this node has not started shows nothing: another node may have it");
        page.AgentRows.Should().BeEmpty();
        page.Now.Should().Be(Now);
        (page.LatchedSenders, page.ListenersNeedingAttention, page.NeedsAttention, page.SystemNeedsAttention).Should().Be((1, 0, true, false), "a paused listener is not attention");
    }

    [Fact]
    public void An_address_is_matched_raw_and_only_the_cleaned_address_stays_in_the_model_and_a_latched_sender_wins_over_one_that_is_not()
    {
        WolverineHandlersSnapshot snapshot = new([], [FakeHandlerParts.Endpoint(SecretAddress)], []);

        WolverineHandlersPage page = Service(
            snapshot,
            new WolverineAgentsSnapshot([new WolverineSendingAgentInfo(SecretAddress, false, false), new WolverineSendingAgentInfo(SecretAddress.ToUpperInvariant(), true, false)], [new WolverineListenerInfo(SecretAddress, WolverineListenerStatus.Accepting, 0, null, false)])).Read(new WolverineHandlersFilter());

        WolverineEndpointInfo row = page.Endpoints.Should().ContainSingle().Which;
        row.Sender.Should().NotBeNull().And.Match<WolverineSendingAgentInfo>(static x => x.Latched);
        page.AgentRows.Should().BeEmpty("both agents matched the endpoint");

        // Nothing raw is left anywhere a later edit could render: not in the row, its agents, or any text of the page's model.
        (row.Uri + row.Name + row.Sender!.Destination + row.Listener!.Uri).Should().NotContain("secretsecret").And.NotContain("T0000000000000000000");
        row.Sender.Destination.Should().BeEquivalentTo(WolverineDisplay.Address(SecretAddress), "the latched one, which answered in capitals, is the one kept");
        row.Listener.Uri.Should().Be(WolverineDisplay.Address(SecretAddress));
    }

    [Fact]
    public void An_agent_whose_address_matches_no_endpoint_has_a_row_of_its_own_with_its_cleaned_address_its_state_and_no_name_and_both_pages_count_it()
    {
        WolverineAgentsSnapshot node = new(
            [new WolverineSendingAgentInfo(SecretAddress, true, true), new WolverineSendingAgentInfo("kafka://topic/orphan", false, true)],
            [new WolverineListenerInfo("kafka://topic/orphan", WolverineListenerStatus.TooBusy, 5, null, false), new WolverineListenerInfo("kafka://topic/lonely", WolverineListenerStatus.Paused, 0, null, false)]);

        WolverineHandlersPage page = Service(agents: node).Read(new WolverineHandlersFilter());

        page.Endpoints.Select(static x => x.Uri).Should().Equal("local://orders", "local://replies");
        page.AgentRows.Select(static x => x.Uri).Should().Equal(WolverineDisplay.Address(SecretAddress), "kafka://topic/orphan", "kafka://topic/lonely");
        page.AgentRows.Should().OnlyContain(static x => x.AgentOnly && x.Name.Length == 0 && !x.IsSystem && x.NameRepeatsAddress);
        page.AgentRows[0].Sender.Should().Be(new WolverineSendingAgentInfo(WolverineDisplay.Address(SecretAddress), true, true));
        page.AgentRows[1].Sender!.Latched.Should().BeFalse();
        page.AgentRows[1].Listener!.Status.Should().Be(WolverineListenerStatus.TooBusy);
        page.AgentRows.Select(static x => x.Uri + x.Sender?.Destination + x.Listener?.Uri).Should().OnlyContain(static x => !x.Contains("secretsecret", StringComparison.Ordinal));
        page.Rows.Select(static x => x.Uri).Should().BeInAscendingOrder(StringComparer.Ordinal);

        // The Message stores page counts the same agents: a latched sender and a listener needing attention are the same in both, whether or not an endpoint lists them.
        (page.LatchedSenders, page.ListenersNeedingAttention).Should().Be((node.LatchedSenders, node.ListenersNeedingAttention));
        (page.LatchedSenders, page.ListenersNeedingAttention, page.NeedsAttention).Should().Be((1, 1, true));
    }

    [Fact]
    public void A_listener_that_needs_attention_on_wolverines_own_endpoint_says_so_and_a_paused_or_stopped_one_does_not()
    {
        WolverineAgentsSnapshot busy = new([], [new WolverineListenerInfo("local://replies", WolverineListenerStatus.TooBusy, 0, null, false)]);

        (Service(agents: busy).Read(new WolverineHandlersFilter()).SystemNeedsAttention).Should().BeTrue();

        foreach (WolverineListenerStatus calm in new[] { WolverineListenerStatus.Accepting, WolverineListenerStatus.Paused, WolverineListenerStatus.Stopped, WolverineListenerStatus.Unknown })
        {
            WolverineHandlersPage page = Service(agents: new WolverineAgentsSnapshot([], [new WolverineListenerInfo("local://replies", calm, 0, null, false)])).Read(new WolverineHandlersFilter());

            page.NeedsAttention.Should().BeFalse(calm.ToString());
        }
    }

    [Theory]
    [InlineData("local://orders/", "orders", true)]
    [InlineData("local://orders/", "local://orders/", true)]
    [InlineData("local://orders", "local://orders/", true)]
    [InlineData("stub://replies/", "replies", true)]
    [InlineData("local://webhooks/?code=•••", "webhooks?code=•••", true)]
    [InlineData("kafka://topic/payments", "payments", true)]
    [InlineData("kafka://topic/payments", "topic/payments", false)]
    [InlineData("kafka://topic/payments", "payments-in", false)]
    [InlineData("kafka://topic/payments", "pay", false)]
    [InlineData("kafka://topic/payments", "topic", false)]
    [InlineData("local://orders/", "ord", false)]
    [InlineData("https://h/hook/?code=•••", "https://h/hook?code=•••", true)]
    [InlineData("https://h/hook?code=•••", "https://h/hook/?code=•••", true)]
    [InlineData("https://h/hook/?code=•••", "hook?code=•••", true)]
    [InlineData("https://h/hook/?code=•••", "hook?code=other", false)]
    public void A_name_repeats_its_address_only_when_it_is_the_whole_address_or_its_last_segment(string uri, string name, bool repeats) =>
        (FakeHandlerParts.Endpoint(uri) with { Name = name }).NameRepeatsAddress.Should().Be(repeats);

    [Theory]
    [InlineData("https://host/studio/wolverine/handlers#ms-wm-endpoints", true)]
    [InlineData("https://host/studio/wolverine/handlers?mstore=x#ms-wm-endpoints", true)]
    [InlineData("https://host/studio/wolverine/handlers#ms%2Dwm%2Dendpoints", true)]
    [InlineData("https://host/studio/wolverine/handlers#other", false)]
    [InlineData("https://host/studio/wolverine/handlers#", false)]
    [InlineData("https://host/studio/wolverine/handlers", false)]
    [InlineData("https://host/studio/wolverine/handlers#ms-wm-endpoints-and-more", false)]
    public void An_address_names_the_endpoints_panel_only_by_its_fragment(string uri, bool names) => WolverineAddress.NamesEndpointsPanel(uri).Should().Be(names);
}
