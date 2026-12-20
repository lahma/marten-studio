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

    private static WolverineHandlersService Service(WolverineHandlersSnapshot? snapshot = null) => new(new FakeHandlerParts(snapshot ?? Snapshot()));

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
}
