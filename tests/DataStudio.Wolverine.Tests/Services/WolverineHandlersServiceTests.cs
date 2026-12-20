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

    [Fact]
    public void An_endpoint_takes_this_nodes_sender_and_listener_by_its_address_and_one_this_node_has_no_agent_for_takes_none()
    {
        WolverineSendingAgentInfo latched = new("local://orders", true, true, Now.AddMinutes(-3));
        WolverineListenerInfo paused = new("local://orders", WolverineListenerStatus.Paused, 4, Now.AddMinutes(-1), false);

        WolverineHandlersPage page = Service(agents: new WolverineAgentsSnapshot([latched], [paused]), clock: new FixedTimeProvider(Now)).Read(new WolverineHandlersFilter());

        page.Endpoints.Single(static x => x.Uri == "local://orders").Sender.Should().Be(latched);
        page.Endpoints.Single(static x => x.Uri == "local://orders").Listener.Should().Be(paused);
        page.Endpoints.Single(static x => x.Uri == "local://replies").Sender.Should().BeNull();
        page.Endpoints.Single(static x => x.Uri == "local://replies").Listener.Should().BeNull("an endpoint this node has not started shows nothing: another node may have it");
        page.Now.Should().Be(Now);
        (page.LatchedSenders, page.ListenersNotAccepting, page.NeedsAttention, page.SystemNeedsAttention).Should().Be((1, 1, true, false));
    }

    [Fact]
    public void An_address_is_matched_before_it_is_cleaned_and_a_latched_sender_wins_over_one_that_is_not()
    {
        WolverineHandlersSnapshot snapshot = new([], [FakeHandlerParts.Endpoint("https://hooks.example.com/services/T0000000000000000000/B000000000000000000/secretsecretsecret1234")], []);
        string raw = snapshot.Endpoints[0].Uri;

        WolverineHandlersPage page = Service(snapshot, new WolverineAgentsSnapshot([new WolverineSendingAgentInfo(raw, false, false, null), new WolverineSendingAgentInfo(raw.ToUpperInvariant(), true, false, null)], [])).Read(new WolverineHandlersFilter());

        page.Endpoints.Should().ContainSingle().Which.Uri.Should().NotContain("secretsecret");
        page.Endpoints[0].Sender.Should().NotBeNull().And.Match<WolverineSendingAgentInfo>(static x => x.Latched);
    }

    [Fact]
    public void A_latched_sender_or_a_listener_that_is_not_accepting_of_wolverines_own_endpoints_says_so()
    {
        WolverineAgentsSnapshot agents = new([], [new WolverineListenerInfo("local://replies", WolverineListenerStatus.TooBusy, 0, null, false)]);

        WolverineHandlersPage page = Service(agents: agents).Read(new WolverineHandlersFilter());

        (page.ListenersNotAccepting, page.SystemNeedsAttention).Should().Be((1, true));
        Service(agents: new WolverineAgentsSnapshot([], [new WolverineListenerInfo("local://replies", WolverineListenerStatus.Accepting, 0, null, false)])).Read(new WolverineHandlersFilter()).NeedsAttention.Should().BeFalse();
    }
}
