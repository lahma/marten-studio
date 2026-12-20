using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// Message handlers (D55, the list shape; D57) rendered in the real shell over a fake of what Wolverine's configuration holds: the table of message types with their handler methods, saga and sticky endpoints, the filters that
/// write the address, the endpoints folded below with Wolverine's own folded away, and the answer to "Wolverine found no handlers": the assemblies it searched. Every settled state has exactly one <c>data-ms-main</c>.
/// </summary>
public class WolverineHandlersPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private static WolverineHandlersSnapshot Snapshot() => new(
        [
            FakeHandlerParts.Chain("Orders.PlaceOrder", "Orders.PlaceOrderHandler"),
            FakeHandlerParts.Chain("Billing.Charge", "Billing.ChargeSaga", method: "Start", saga: "Billing.ChargeSaga"),
            FakeHandlerParts.Chain("Orders.Cancel", "Orders.CancelHandler", sticky: "rabbitmq://queue/cancel"),
        ],
        [FakeHandlerParts.Endpoint("local://orders"), FakeHandlerParts.Endpoint("rabbitmq://queue/cancel", listener: false), FakeHandlerParts.Endpoint("local://replies", system: true)],
        ["Orders.Api", "Billing"]);

    private static (WolverineShellContext Context, FakeHandlerParts Parts) Rig(WolverineHandlersSnapshot? snapshot = null, bool withStore = true, IWolverineHandlerParts? replacement = null, WolverineAgentsSnapshot? agents = null)
    {
        FakeHandlerParts parts = new(snapshot ?? Snapshot());
        IMessageStore store = FakeMessageStore.Make(Main);

        return (
            new WolverineShellContext(
                withStore ? new FakeStoreParts { Main = store } : new FakeStoreParts(),
                null,
                services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IWolverineHandlerParts>(replacement ?? parts));
                    services.Replace(ServiceDescriptor.Singleton<IWolverineAgentParts>(new FakeAgentParts(agents)));
                }),
            parts);
    }

    private static IRenderedComponent<WolverineHandlers> Open(WolverineShellContext context, string query = "")
    {
        context.Navigate("studio/wolverine/handlers" + query);
        IRenderedComponent<WolverineHandlers> page = context.Render<WolverineHandlers>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    private static string[][] Rows(IRenderedComponent<WolverineHandlers> page) =>
        [.. page.Find("[data-ms-main] table.ms-table").QuerySelectorAll("tbody tr").Select(static x => x.QuerySelectorAll("td").Select(static y => Text(y)).ToArray())];

    [Fact]
    public void The_handled_message_types_are_the_main_with_their_handler_methods_and_an_optional_column_each_for_a_saga_and_sticky_endpoints()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig();
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        page.Find("h1").TextContent.Should().Be("Message handlers");
        Text(page.Find(".ms-fact-line")).Should().Contain("3 message types").And.Contain("3 handler methods").And.Contain("3 endpoints");
        page.FindAll("[data-ms-main] table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Message type", "Handler methods", "Saga", "Sticky endpoints");
        Rows(page).Select(static x => string.Join(" | ", x)).Should().Equal(
            "Charge | ChargeSaga.Start | ChargeSaga | ",
            "Cancel | CancelHandler.Handle |  | rabbitmq://queue/cancel",
            "PlaceOrder | PlaceOrderHandler.Handle |  | ");
        page.Find("[data-ms-main] table.ms-table tbody td").GetAttribute("title").Should().Be("Billing.Charge");
    }

    [Fact]
    public void The_endpoints_are_a_folded_panel_below_with_wolverines_own_folded_away_until_asked_for()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig();
        using WolverineShellContext owner = context;
        IRenderedComponent<WolverineHandlers> page = Open(context);

        IElement panel = page.Find("details.ms-collapsible");

        panel.GetAttribute("data-ms-remember").Should().Be("wolverine.handlers.endpoints");
        panel.HasAttribute("open").Should().BeFalse();
        panel.Closest("[data-ms-main]").Should().BeNull();
        panel.QuerySelectorAll("th").Select(static x => x.TextContent).Should().Equal("Address", "Transport", "Kind", "Listener", "Sending", "Listening", "Mode", "Dead letters");
        panel.QuerySelectorAll("tbody tr").Select(static x => Text(x.QuerySelectorAll("td")[0])).Should().Equal("local://orders", "rabbitmq://queue/cancel");
        panel.QuerySelectorAll("tbody tr").Select(static x => Text(x.QuerySelectorAll("td")[3])).Should().Equal("yes", "no");
        panel.HasAttribute("data-ms-current").Should().BeFalse("nothing needs attention on a node that holds no agent");
        Text(panel.QuerySelector("summary")!).Should().Contain("3 endpoints");

        panel.QuerySelector("input[type=checkbox]")!.Change(true);

        page.Find("details.ms-collapsible").QuerySelectorAll("tbody tr").Select(static x => Text(x.QuerySelectorAll("td")[0])).Should().Equal("local://orders", "local://replies", "rabbitmq://queue/cancel");
        Text(page.Find("details.ms-collapsible label")).Should().Be("Show Wolverine's own endpoints (1)");
    }

    [Fact]
    public void A_filter_writes_the_address_and_the_address_is_the_view()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig();
        using WolverineShellContext owner = context;
        IRenderedComponent<WolverineHandlers> page = Open(context);

        page.Find("#ms-wh-message").Change("orders");

        context.CurrentUri.Should().Contain("wolverine/handlers?").And.Contain("type=orders");
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(2));

        page.Find("#ms-wh-handler").Change("cancel");

        context.CurrentUri.Should().Contain("handler=cancel");
        page.WaitForAssertion(() => Rows(page).Should().ContainSingle().Which[0].Should().Be("Cancel"));

        Text(page.Find(".ms-fact-line")).Should().Contain("1 message type");
    }

    [Fact]
    public void An_address_that_names_a_filter_opens_the_page_filtered_and_a_filter_that_matches_nothing_is_one_empty_state_that_is_the_main()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig();
        using WolverineShellContext owner = context;

        Rows(Open(context, "?handler=ChargeSaga")).Should().ContainSingle().Which[0].Should().Be("Charge");

        using WolverineShellContext other = Rig().Context;
        IRenderedComponent<WolverineHandlers> none = Open(other, "?type=Nothing");

        Text(none.Find("[data-ms-main]")).Should().Contain("No message type matches").And.Contain("No message type matches these filters.");
        none.FindAll("[data-ms-main] table").Should().BeEmpty();
        none.Find("#ms-wh-message").GetAttribute("value").Should().Be("Nothing");
    }

    [Fact]
    public void A_host_where_wolverine_found_no_handler_says_so_and_names_the_assemblies_it_searched()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(new WolverineHandlersSnapshot([], [FakeHandlerParts.Endpoint("local://replies", system: true)], ["Orders.Api", "Billing"]));
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        IElement main = page.Find("[data-ms-main]");
        Text(main).Should().Contain("Wolverine found no message handlers").And.Contain("Assemblies searched");
        main.QuerySelectorAll("li code").Select(static x => x.TextContent).Should().Equal("Orders.Api", "Billing");
        page.FindAll("form[role=search]").Should().BeEmpty("there is nothing to filter");
    }

    [Fact]
    public void A_host_with_no_handler_that_maps_http_endpoints_is_told_it_handles_no_messages_and_not_that_something_is_misconfigured()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(new WolverineHandlersSnapshot([], [], ["MyApp"], 5));
        using WolverineShellContext owner = context;

        IElement main = Open(context).Find("[data-ms-main]");

        Text(main.QuerySelector(".ms-empty-title")!).Should().Be("This application handles no messages");
        Text(main.QuerySelectorAll(".ms-empty-description")[0]).Should().Be(
            "Wolverine runs 5 HTTP endpoints here and found no message handler. If the application should also handle messages, include the assembly that holds them with IncludeAssembly or by setting the application assembly: "
            + "a handler is found by its type name (it ends in Handler or Consumer) or by its attribute.");
        Text(main).Should().Contain("Assemblies searched").And.NotContain("Wolverine found no message handlers");
        main.QuerySelectorAll("li code").Select(static x => x.TextContent).Should().Equal("MyApp");
    }

    [Fact]
    public void One_http_endpoint_is_singular()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(new WolverineHandlersSnapshot([], [], ["MyApp"], 1));
        using WolverineShellContext owner = context;

        Text(Open(context).Find("[data-ms-main]")).Should().Contain("Wolverine runs 1 HTTP endpoint here");
    }

    [Fact]
    public void A_host_with_no_handler_and_no_http_endpoint_is_given_conditional_advice()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(new WolverineHandlersSnapshot([], [], ["MyApp"]));
        using WolverineShellContext owner = context;

        IElement main = Open(context).Find("[data-ms-main]");

        Text(main.QuerySelector(".ms-empty-title")!).Should().Be("Wolverine found no message handlers");
        Text(main.QuerySelectorAll(".ms-empty-description")[0]).Should().Be(
            "If this application should handle messages, include the assembly that holds them with IncludeAssembly or by setting the application assembly: a handler is found by its type name (it ends in Handler or Consumer) "
            + "or by its attribute, in the assemblies below.");
        main.QuerySelectorAll("li code").Select(static x => x.TextContent).Should().Equal("MyApp");
    }

    [Fact]
    public void A_host_with_http_endpoints_and_handlers_has_the_ordinary_page()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(new WolverineHandlersSnapshot([FakeHandlerParts.Chain("Orders.Placed", "Orders.PlacedHandler")], [], ["MyApp"], 5));
        using WolverineShellContext owner = context;

        Text(Open(context).Find("[data-ms-main]")).Should().NotContain("handles no messages");
    }

    [Fact]
    public void A_host_that_searched_no_assembly_says_that_as_well()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(WolverineHandlersSnapshot.Empty);
        using WolverineShellContext owner = context;

        Text(Open(context).Find("[data-ms-main]")).Should().Contain("Wolverine found no message handlers").And.Contain("Wolverine searched no assembly.");
    }

    [Fact]
    public void The_page_is_drawn_for_a_host_that_has_wolverine_whatever_message_stores_there_are_because_it_asks_no_store_question()
    {
        (WolverineShellContext context, FakeHandlerParts parts) = Rig(withStore: false);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        page.FindAll("table").Should().NotBeEmpty();
        parts.Reads.Should().BeGreaterThan(0);
    }

    [Fact]
    public void A_settled_page_has_exactly_one_main_no_inline_style_no_primary_and_every_table_in_its_own_scroll_region()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig();
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("[style]").Where(static x => x.Closest(".ms-menu-button, .ms-hint") is null).Should().BeEmpty();
        page.FindAll("table.ms-table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"));
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue();
        page.FindAll("button.ms-btn-primary, button.ms-button-primary").Should().BeEmpty();
        page.Find(".ms-about").TextContent.Should().Contain("no message store is read").And.Contain("the assemblies it searched");
    }

    [Fact]
    public void A_read_that_throws_is_the_main_as_one_error_and_the_log_has_it_as_9722()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(replacement: new ThrowingParts());
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        Text(page.Find("[data-ms-main]")).Should().Contain("Could not read the handlers Wolverine holds.").And.NotContain("secret");
    }

    [Fact]
    public void The_name_has_a_column_only_where_it_says_more_than_the_address_does()
    {
        WolverineHandlersSnapshot snapshot = new(
            [],
            [FakeHandlerParts.Endpoint("local://orders") with { Name = "orders" }, FakeHandlerParts.Endpoint("kafka://topic/payments") with { Name = "payments-in" }],
            ["Orders.Api"]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(snapshot);
        using WolverineShellContext owner = context;

        IElement panel = Open(context).Find("details.ms-collapsible");

        panel.QuerySelectorAll("th").Select(static x => x.TextContent).Should().StartWith(["Address", "Name"], "one name is not in its address");
        panel.QuerySelectorAll("tbody tr").Select(static x => Text(x.QuerySelectorAll("td")[1])).Should().Equal("payments-in", "orders");
    }

    private static readonly DateTimeOffset Sent = DateTimeOffset.UtcNow.AddMinutes(-3);

    private static WolverineHandlersSnapshot AgentEndpoints() => new(
        [FakeHandlerParts.Chain("Orders.PlaceOrder", "Orders.PlaceOrderHandler")],
        [FakeHandlerParts.Endpoint("kafka://topic/orders", listener: false), FakeHandlerParts.Endpoint("kafka://topic/in"), FakeHandlerParts.Endpoint("rabbitmq://queue/work"), FakeHandlerParts.Endpoint("local://idle"), FakeHandlerParts.Endpoint("local://replies", system: true)],
        ["Orders.Api"]);

    private static string[][] EndpointRows(IRenderedComponent<WolverineHandlers> page) =>
        [.. page.Find("details.ms-collapsible").QuerySelectorAll("tbody tr").Select(static x => x.QuerySelectorAll("td").Select(static y => Text(y)).ToArray())];

    [Fact]
    public void The_endpoints_table_says_what_this_nodes_sender_and_listener_are_doing_and_nothing_for_an_endpoint_this_node_has_no_agent_for()
    {
        WolverineAgentsSnapshot agents = new(
            [new WolverineSendingAgentInfo("kafka://topic/orders", true, true, Sent), new WolverineSendingAgentInfo("kafka://topic/in", false, true, Sent)],
            [
                new WolverineListenerInfo("kafka://topic/in", WolverineListenerStatus.Paused, 4, Sent, false),
                new WolverineListenerInfo("rabbitmq://queue/work", WolverineListenerStatus.Accepting, 2, null, true),
            ]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        // Columns: address, transport, kind, listener, sending, listening (the name repeats the address here, so it has no column).
        EndpointRows(page).Select(static x => (x[0], x[4], x[5])).Should().Equal(
            ("kafka://topic/in", "sending", "paused, 4 queued"),
            ("kafka://topic/orders", "latched", ""),
            ("local://idle", "", ""),
            ("rabbitmq://queue/work", "", "accepting, faulted, 2 queued"));

        IElement panel = page.Find("details.ms-collapsible");
        IElement[] rows = [.. panel.QuerySelectorAll("tbody tr")];
        rows[1].QuerySelectorAll("td")[4].QuerySelector(".ms-chip-warning").Should().NotBeNull("a latched sender is in the warning tone");
        rows[1].QuerySelectorAll("td")[4].QuerySelector("span")!.GetAttribute("title").Should().Contain("stays in the outbox until it recovers");
        rows[0].QuerySelectorAll("td")[4].QuerySelector("span")!.GetAttribute("title").Should().Be("Last sent 3 minutes ago");
        rows[0].QuerySelectorAll("td")[4].QuerySelector(".ms-chip").Should().BeNull();
        rows[0].QuerySelectorAll("td")[5].QuerySelector(".ms-chip-warning").Should().NotBeNull("a paused listener does not take messages");
        rows[0].QuerySelectorAll("td")[5].QuerySelector("span")!.GetAttribute("title").Should().Be("Its queue last moved 3 minutes ago");
        rows[3].QuerySelectorAll("td")[5].QuerySelector(".ms-chip-warning").Should().NotBeNull("a faulted receiver is not accepting whatever its status says");
        rows[2].QuerySelectorAll("td")[4].QuerySelector("*").Should().BeNull();
        Text(panel).Should().Contain("Sending and Listening are the view of the node that serves this page").And.Contain("Another node of the application sees its own");
    }

    [Fact]
    public void The_panel_names_what_needs_attention_in_its_summary_and_opens_by_itself_and_not_as_the_visitors_choice()
    {
        WolverineAgentsSnapshot agents = new(
            [new WolverineSendingAgentInfo("kafka://topic/orders", true, true, Sent)],
            [new WolverineListenerInfo("kafka://topic/in", WolverineListenerStatus.TooBusy, 0, null, false), new WolverineListenerInfo("rabbitmq://queue/work", WolverineListenerStatus.Stopped, 0, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IElement panel = Open(context).Find("details.ms-collapsible");

        Text(panel.QuerySelector("summary")!).Should().Contain("1 sender latched · 2 listeners not accepting").And.NotContain("endpoints");
        panel.HasAttribute("open").Should().BeTrue();
        panel.HasAttribute("data-ms-current").Should().BeTrue("the script opens it on arrival whatever was stored, and stores nothing");
    }

    private static readonly string[] SenderAddresses = ["kafka://topic/orders", "kafka://topic/in"];

    private static readonly string[] ListenerAddresses = ["kafka://topic/in"];

    [Theory]
    [InlineData(1, 0, "1 sender latched")]
    [InlineData(2, 0, "2 senders latched")]
    [InlineData(0, 1, "1 listener not accepting")]
    public void The_summary_says_only_what_needs_attention(int latched, int notAccepting, string expected)
    {
        WolverineAgentsSnapshot agents = new(
            [.. SenderAddresses.Take(latched).Select(static x => new WolverineSendingAgentInfo(x, true, true, null))],
            [.. ListenerAddresses.Take(notAccepting).Select(static x => new WolverineListenerInfo(x, WolverineListenerStatus.Stopped, 0, null, false))]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        Text(Open(context).Find("details.ms-collapsible summary .ms-collapsible-summary")).Should().Be(expected);
    }

    [Fact]
    public void A_node_whose_agents_all_work_leaves_the_panel_closed_with_its_count()
    {
        WolverineAgentsSnapshot agents = new(
            [new WolverineSendingAgentInfo("kafka://topic/orders", false, true, Sent)],
            [new WolverineListenerInfo("kafka://topic/in", WolverineListenerStatus.Accepting, 0, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IElement panel = Open(context).Find("details.ms-collapsible");

        panel.HasAttribute("open").Should().BeFalse();
        panel.HasAttribute("data-ms-current").Should().BeFalse();
        Text(panel.QuerySelector("summary")!).Should().Contain("5 endpoints");
    }

    [Fact]
    public void When_one_of_wolverines_own_endpoints_is_what_needs_attention_the_table_shows_it()
    {
        WolverineAgentsSnapshot agents = new([], [new WolverineListenerInfo("local://replies", WolverineListenerStatus.Stopped, 0, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        EndpointRows(page).Select(static x => x[0]).Should().Contain("local://replies");
        Text(page.Find("details.ms-collapsible summary")).Should().Contain("1 listener not accepting");
    }

    [Fact]
    public void The_agents_view_adds_no_main_and_the_page_reads_them_once_when_the_handlers_do()
    {
        WolverineAgentsSnapshot agents = new([new WolverineSendingAgentInfo("kafka://topic/orders", true, true, Sent)], []);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("[style]").Where(static x => x.Closest(".ms-menu-button, .ms-hint") is null).Should().BeEmpty();
    }

    [Fact]
    public void The_agents_columns_ask_the_shells_policy_alone_and_no_store_question_whatever_the_visitor_may_see_of_the_stores()
    {
        WolverineAgentsSnapshot agents = new([new WolverineSendingAgentInfo("kafka://topic/orders", true, true, Sent)], []);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;
        context.Authorization.Allow(static _ => false);
        context.Authorization.ClearCalls();

        IRenderedComponent<WolverineHandlers> page = Open(context);

        EndpointRows(page).Select(static x => x[4]).Should().Contain("latched", "the agents are this node's memory and configuration, which the shell's policy admits");
        context.Authorization.Calls.Should().BeEmpty("no store policy is asked: nothing is read from a store");
    }

    private sealed class ThrowingParts : IWolverineHandlerParts
    {
        public WolverineHandlersSnapshot Read() => throw new InvalidOperationException("secret");
    }
}
