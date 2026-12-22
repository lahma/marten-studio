using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;
using Wolverine.Transports;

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

    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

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

                    // The clock the page tells an agent's time against, held still: a time in a test is relative to Now and never to the wall clock.
                    services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(Now)));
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
    public void A_batch_handlers_message_type_is_shown_by_its_short_name_with_a_batch_chip_and_a_plain_handlers_has_none()
    {
        WolverineHandlersSnapshot snapshot = new(
            [
                FakeHandlerParts.Chain("Some.Namespace.LabelQueueItemsAdded[]", "Some.Namespace.LabelQueueItemsAddedBatchHandler"),
                FakeHandlerParts.Chain("Some.Namespace.LabelQueueItemsRemoved", "Some.Namespace.LabelQueueItemsRemovedHandler"),
                FakeHandlerParts.Chain("Some.Namespace.Jagged[][]", "Some.Namespace.JaggedHandler"),
            ],
            [],
            ["Orders.Api"]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(snapshot);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);
        IElement[] rows = [.. page.Find("[data-ms-main] table.ms-table").QuerySelectorAll("tbody tr")];

        Text(rows[0].QuerySelectorAll("td")[0]).Should().StartWith("Jagged[][]");
        rows[0].QuerySelector("td .ms-chip")!.GetAttribute("title").Should().Be("Wolverine hands this handler the messages of type Jagged[] in batches.", "what is batched is an array: the last brackets come off, not all of them");

        Text(rows[1].QuerySelectorAll("td")[0]).Should().StartWith("LabelQueueItemsAdded[]").And.EndWith("batch");
        rows[1].QuerySelectorAll("td")[0].GetAttribute("title").Should().Be("Some.Namespace.LabelQueueItemsAdded[]");
        IElement chip = rows[1].QuerySelector("td .ms-chip")!;
        chip.ClassList.Should().Contain(["ms-chip", "ms-wm-batch"]).And.NotContain(["ms-chip-sm", "ms-chip-quiet", "ms-chip-ink", "ms-chip-xs"]);
        chip.TextContent.Should().Be("batch");
        chip.GetAttribute("title").Should().Be("Wolverine hands this handler the messages of type LabelQueueItemsAdded in batches.");
        chip.GetAttribute("aria-label").Should().Be("Wolverine hands this handler the messages of type LabelQueueItemsAdded in batches.");

        Text(rows[2].QuerySelectorAll("td")[0]).Should().Be("LabelQueueItemsRemoved");
        rows[2].QuerySelectorAll("td")[0].QuerySelector(".ms-chip").Should().BeNull();
    }

    [Fact]
    public async Task The_endpoints_are_a_folded_panel_below_with_wolverines_own_folded_away_until_asked_for()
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

        await panel.QuerySelector("input[type=checkbox]")!.ChangeAsync(true);

        page.Find("details.ms-collapsible").QuerySelectorAll("tbody tr").Select(static x => Text(x.QuerySelectorAll("td")[0])).Should().Equal("local://orders", "local://replies", "rabbitmq://queue/cancel");
        Text(page.Find("details.ms-collapsible label")).Should().Be("Show Wolverine's own endpoints (1)");
    }

    [Fact]
    public async Task A_filter_writes_the_address_and_the_address_is_the_view()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig();
        using WolverineShellContext owner = context;
        IRenderedComponent<WolverineHandlers> page = Open(context);

        await page.Find("#ms-wh-message").ChangeAsync("orders");

        context.CurrentUri.Should().Contain("wolverine/handlers?").And.Contain("type=orders");
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(2));

        await page.Find("#ms-wh-handler").ChangeAsync("cancel");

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
        page.FindAll("button.ms-btn-primary").Should().BeEmpty();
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

    private static readonly DateTimeOffset Moved = Now.AddMinutes(-3);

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
            [new WolverineSendingAgentInfo("kafka://topic/orders", true, true), new WolverineSendingAgentInfo("kafka://topic/in", false, true)],
            [
                new WolverineListenerInfo("kafka://topic/in", WolverineListenerStatus.Paused, 4, Moved, false),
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
        rows[1].QuerySelectorAll("td")[4].QuerySelector("span")!.GetAttribute("title").Should().Be("Latched: what it would send waits in the outbox until it recovers.");
        rows[0].QuerySelectorAll("td")[4].QuerySelector("span")!.HasAttribute("title").Should().BeFalse("no time is told of a sender: Wolverine has none that is true");
        rows[0].QuerySelectorAll("td")[4].QuerySelector(".ms-chip").Should().BeNull();

        IElement paused = rows[0].QuerySelectorAll("td")[5].QuerySelector("span")!;
        paused.ClassList.Should().Contain("ms-muted").And.NotContain("ms-chip", "a paused listener resumes by itself: shown in its words, muted, and not attention");
        paused.GetAttribute("title").Should().Be("Its queue last moved 3 minutes ago");
        rows[3].QuerySelectorAll("td")[5].QuerySelector(".ms-chip-warning").Should().NotBeNull("a faulted receiver is attention whatever its status says");
        rows[2].QuerySelectorAll("td")[4].QuerySelector("*").Should().BeNull();
        Text(panel).Should().Contain("Sending and Listening are the view of the node that serves this page").And.Contain("Another node of the application sees its own");
    }

    [Fact]
    public void A_local_queue_listens_and_is_not_a_sender_so_its_columns_agree_and_its_empty_sending_says_why()
    {
        // The sample's queues, as Wolverine builds them: IsListener is false on a local queue, and the node reports the queue as the listener it is.
        WolverineAgentsSnapshot agents = WolverineRuntimeAgentParts.Map([new FakeLocalQueue("local://default/", ListeningStatus.Accepting, queue: 0)], []);
        WolverineHandlersSnapshot snapshot = new(
            [],
            [FakeHandlerParts.Endpoint("local://default/", listener: false), FakeHandlerParts.Endpoint("kafka://topic/in"), FakeHandlerParts.Endpoint("kafka://topic/out", listener: false)],
            ["Orders.Api"]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(snapshot, agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);
        string[][] rows = EndpointRows(page);

        // Columns: address, transport, kind, listener, sending, listening.
        rows.Select(static x => (x[0], x[3], x[4], x[5])).Should().Equal(
            ("kafka://topic/in", "yes", "", ""),
            ("kafka://topic/out", "no", "", ""),
            ("local://default/", "yes", "not a sender: a local queue", "accepting, 0 queued"));
        Text(page.Find("details.ms-collapsible")).Should().Contain("an endpoint this node has not started shows nothing").And.Contain("A local queue is a listener and never a sender");
    }

    [Fact]
    public void A_latched_sender_that_is_not_durable_says_what_it_would_send_waits_in_this_nodes_memory()
    {
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: new WolverineAgentsSnapshot([new WolverineSendingAgentInfo("kafka://topic/orders", true, false)], []));
        using WolverineShellContext owner = context;

        IElement latched = Open(context).Find("details.ms-collapsible").QuerySelectorAll("tbody tr")[1].QuerySelector(".ms-chip-warning")!;

        latched.GetAttribute("title").Should().Be("Latched: what it would send waits in this node's memory.");
    }

    [Fact]
    public void The_panel_names_what_needs_attention_in_its_summary_and_opens_by_itself_and_not_as_the_visitors_choice()
    {
        WolverineAgentsSnapshot agents = new(
            [new WolverineSendingAgentInfo("kafka://topic/orders", true, true)],
            [new WolverineListenerInfo("kafka://topic/in", WolverineListenerStatus.TooBusy, 0, null, false), new WolverineListenerInfo("rabbitmq://queue/work", WolverineListenerStatus.GloballyLatched, 0, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IElement panel = Open(context).Find("details.ms-collapsible");

        Text(panel.QuerySelector("summary")!).Should().Contain("1 sender latched · 2 listeners need attention").And.NotContain("endpoints");
        panel.HasAttribute("open").Should().BeTrue();
        panel.HasAttribute("data-ms-current").Should().BeTrue("the script opens it on arrival whatever was stored, and stores nothing");
        panel.Id.Should().Be("ms-wm-endpoints", "the Message stores page links to the panel");
    }

    private static readonly string[] SenderAddresses = ["kafka://topic/orders", "kafka://topic/in"];

    [Theory]
    [InlineData(1, "Accepting", false, "1 sender latched")]
    [InlineData(2, "Accepting", false, "2 senders latched")]
    [InlineData(0, "TooBusy", false, "1 listener needs attention")]
    [InlineData(0, "Accepting", true, "1 listener needs attention")]
    public void The_summary_says_only_what_needs_attention(int latched, string status, bool faulted, string expected)
    {
        WolverineAgentsSnapshot agents = new(
            [.. SenderAddresses.Take(latched).Select(static x => new WolverineSendingAgentInfo(x, true, true))],
            latched > 0 ? [] : [new WolverineListenerInfo("kafka://topic/in", Enum.Parse<WolverineListenerStatus>(status), 0, null, faulted)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        Text(Open(context).Find("details.ms-collapsible summary .ms-collapsible-summary")).Should().Be(expected);
    }

    [Theory]
    [InlineData("Accepting")]
    [InlineData("Paused")]
    [InlineData("Stopped")]
    [InlineData("Unknown")]
    public void A_node_whose_senders_work_and_whose_listeners_accept_or_are_paused_or_stopped_leaves_the_panel_closed_with_its_count(string status)
    {
        WolverineAgentsSnapshot agents = new(
            [new WolverineSendingAgentInfo("kafka://topic/orders", false, true)],
            [new WolverineListenerInfo("kafka://topic/in", Enum.Parse<WolverineListenerStatus>(status), 0, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IElement panel = Open(context).Find("details.ms-collapsible");

        panel.HasAttribute("open").Should().BeFalse();
        panel.HasAttribute("data-ms-current").Should().BeFalse();
        Text(panel.QuerySelector("summary")!).Should().Contain("5 endpoints");
    }

    [Fact]
    public void A_stopped_or_paused_listener_is_shown_in_its_words_muted()
    {
        WolverineAgentsSnapshot agents = new([], [new WolverineListenerInfo("kafka://topic/in", WolverineListenerStatus.Stopped, 0, null, false), new WolverineListenerInfo("rabbitmq://queue/work", WolverineListenerStatus.Unknown, 1, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        EndpointRows(page).Select(static x => x[5]).Should().Equal("stopped, 0 queued", "", "", "unknown, 1 queued");
        page.Find("details.ms-collapsible").QuerySelectorAll(".ms-muted").Select(static x => x.TextContent).Should().Contain(["stopped, 0 queued", "unknown, 1 queued"]);
        page.FindAll("details.ms-collapsible td .ms-chip").Should().BeEmpty();
    }

    [Fact]
    public void The_sample_queue_that_is_paused_is_a_paused_listener_and_no_latched_sender_so_nothing_opens_by_itself()
    {
        // The sample's SyncInventory queue, as Wolverine builds it: a durable local queue in ActiveSendingAgents(), paused by an error policy. Read through the real mapping, with a fake that throws on its Latched.
        WolverineAgentsSnapshot agents = WolverineRuntimeAgentParts.Map([new FakeLocalQueue("local://syncinventory/", ListeningStatus.Paused, queue: 7)], []);
        WolverineHandlersSnapshot snapshot = new([], [FakeHandlerParts.Endpoint("local://syncinventory/")], ["Orders.Api"]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(snapshot, agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);
        IElement panel = page.Find("details.ms-collapsible");

        EndpointRows(page).Should().ContainSingle().Which.Skip(4).Take(2).Should().Equal("not a sender: a local queue", "paused, 7 queued");
        panel.QuerySelector("tbody td .ms-chip").Should().BeNull();
        panel.HasAttribute("open").Should().BeFalse();
        Text(panel.QuerySelector("summary")!).Should().NotContain("latched").And.Contain("1 endpoint");
    }

    [Fact]
    public void A_too_busy_local_queue_is_drawn_in_the_warning_tone_and_opens_nothing_while_a_too_busy_listener_opens_the_panel()
    {
        // A global-partition slot this node gave up latches the slot's companion durable local queue, which Wolverine reports as TooBusy until the node takes the slot back: shown, not counted.
        WolverineAgentsSnapshot queue = WolverineRuntimeAgentParts.Map([new FakeLocalQueue("local://idle/", ListeningStatus.TooBusy, queue: 4)], []);
        WolverineHandlersSnapshot endpoints = new([], [.. AgentEndpoints().Endpoints.Select(static x => x.Uri == "local://idle" ? x with { Uri = "local://idle/", Name = "local://idle/" } : x)], ["Orders.Api"]);
        (WolverineShellContext quietContext, FakeHandlerParts _) = Rig(endpoints, agents: queue);
        using WolverineShellContext quietOwner = quietContext;

        IElement quiet = Open(quietContext).Find("details.ms-collapsible");

        quiet.HasAttribute("open").Should().BeFalse("a too busy local queue is not attention");
        quiet.HasAttribute("data-ms-current").Should().BeFalse();
        Text(quiet.QuerySelector("summary")!).Should().Contain("5 endpoints").And.NotContain("attention");
        IElement cell = quiet.QuerySelectorAll("tbody tr").Single(static x => Text(x.QuerySelectorAll("td")[0]) == "local://idle/").QuerySelectorAll("td")[5];
        Text(cell).Should().Be("too busy, 4 queued");
        cell.QuerySelector(".ms-chip-warning").Should().NotBeNull("it is drawn in the warning tone");
        Text(quiet).Should().Contain("A local queue that is too busy is shown but not counted: a node that gives up a global-partition slot latches that slot's queue until it takes the slot back.");

        WolverineAgentsSnapshot listener = WolverineRuntimeAgentParts.Map([], [new FakeListeningAgent("kafka://topic/in", ListeningStatus.TooBusy)]);
        (WolverineShellContext busyContext, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: listener);
        using WolverineShellContext busyOwner = busyContext;

        IElement busy = Open(busyContext).Find("details.ms-collapsible");

        busy.HasAttribute("open").Should().BeTrue("a too busy listener is attention");
        Text(busy.QuerySelector("summary")!).Should().Contain("1 listener needs attention");
    }

    private const string RevealFunction = "martenStudio.health.revealFinding";

    [Fact]
    public void An_address_that_names_the_panel_brings_it_into_view_once_it_is_drawn_with_the_shells_own_function_and_any_other_address_does_not()
    {
        (WolverineShellContext named, FakeHandlerParts _) = Rig();
        using WolverineShellContext namedOwner = named;

        Open(named, "#ms-wm-endpoints");

        named.JSInterop.Invocations[RevealFunction].Should().ContainSingle().Which.Arguments.Should().Equal("ms-wm-endpoints");

        (WolverineShellContext plain, FakeHandlerParts _) = Rig();
        using WolverineShellContext plainOwner = plain;

        Open(plain);

        plain.JSInterop.Invocations[RevealFunction].Should().BeEmpty("nothing named the panel");
    }

    [Fact]
    public void An_agent_that_matches_no_endpoint_has_a_row_of_its_own_with_its_cleaned_address_its_state_and_no_name_and_the_summary_counts_it()
    {
        WolverineAgentsSnapshot agents = new(
            [new WolverineSendingAgentInfo("https://hooks.example.com/services/T0000000000000000000/B000000000000000000/secretsecretsecret1234", true, true)],
            [new WolverineListenerInfo("kafka://topic/lonely", WolverineListenerStatus.TooBusy, 3, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);
        IElement panel = page.Find("details.ms-collapsible");

        Text(panel.QuerySelector("summary")!).Should().Contain("1 sender latched · 1 listener needs attention");
        panel.HasAttribute("open").Should().BeTrue();
        string[][] rows = EndpointRows(page);
        rows.Should().HaveCount(6, "the four endpoints of the application and the two agents that match none");
        string[] lonely = rows.Single(static x => x[0].StartsWith("kafka://topic/lonely", StringComparison.Ordinal));
        lonely.Skip(1).Should().Equal("", "", "", "", "too busy, 3 queued", "", "");
        string[] hook = rows.Single(static x => x[0].StartsWith("https://", StringComparison.Ordinal));
        hook[4].Should().Be("latched");
        panel.QuerySelectorAll("th").Select(static x => x.TextContent).Should().NotContain("Name", "the agents' rows have no name and the endpoints' names repeat their addresses");
        page.Markup.Should().NotContain("secretsecret").And.NotContain("T0000000000000000000");
    }

    [Fact]
    public void When_one_of_wolverines_own_endpoints_is_what_needs_attention_the_table_shows_it()
    {
        WolverineAgentsSnapshot agents = new([], [new WolverineListenerInfo("local://replies", WolverineListenerStatus.GloballyLatched, 0, null, false)]);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        EndpointRows(page).Select(static x => x[0]).Should().Contain("local://replies");
        Text(page.Find("details.ms-collapsible summary")).Should().Contain("1 listener needs attention");
    }

    [Fact]
    public void The_agents_view_adds_no_main()
    {
        WolverineAgentsSnapshot agents = new([new WolverineSendingAgentInfo("kafka://topic/orders", true, true)], []);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineHandlers> page = Open(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("[style]").Where(static x => x.Closest(".ms-menu-button, .ms-hint") is null).Should().BeEmpty();
    }

    [Fact]
    public void The_agents_columns_ask_the_shells_policy_alone_and_no_store_question_whatever_the_visitor_may_see_of_the_stores()
    {
        WolverineAgentsSnapshot agents = new([new WolverineSendingAgentInfo("kafka://topic/orders", true, true)], []);
        (WolverineShellContext context, FakeHandlerParts _) = Rig(AgentEndpoints(), agents: agents);
        using WolverineShellContext owner = context;
        context.Authorization.Allow(static _ => false);
        context.Authorization.ClearCalls();

        IRenderedComponent<WolverineHandlers> page = Open(context);

        EndpointRows(page).Select(static x => x[4]).Should().Contain("latched", "the agents are this node's memory and configuration, which the shell's policy admits");
        context.Authorization.Calls.Should().BeEmpty("no store policy is asked: nothing is read from a store");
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

        panel.QuerySelectorAll("th").Select(static x => x.TextContent).Should().StartWith(["Address", "Name"], "one name is not the last segment of its address");
        panel.QuerySelectorAll("tbody tr").Select(static x => Text(x.QuerySelectorAll("td")[1])).Should().Equal("payments-in", "orders");
    }

    private sealed class ThrowingParts : IWolverineHandlerParts
    {
        public WolverineHandlersSnapshot Read() => throw new InvalidOperationException("secret");
    }
}
