using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// Scheduled messages (D55, the list shape; D57) rendered in the real shell over a fake of what Wolverine holds: every settled state has exactly one <c>data-ms-main</c>, the table with each due time both ways, the filters
/// (entered in the circuit's zone, written to the address in UTC), the grouped view, the paging and the whole-store sentence a tenant-only visitor gets.
/// </summary>
public class WolverineScheduledPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Shared = "wolverinedb://postgresql/localhost/two/wolverine";

    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private static (WolverineShellContext Context, FakeScheduledMessages Items) Rig(string uri = Main, MessageStoreRole role = MessageStoreRole.Main, string[]? tenants = null, bool policy = false, bool durable = false)
    {
        IMessageStore store = durable ? FakeDurableStore.Make(uri, role, tenants ?? []) : FakeMessageStore.Make(uri, role, tenants ?? []);
        FakeScheduledMessages items = durable ? FakeDurableStore.Of(store).Scheduled : FakeMessageStore.ScheduledOf(store);

        return (
            new WolverineShellContext(
                new FakeStoreParts { Main = store },
                policy ? static o => o.StoreAuthorizationPolicy = "stores" : null,
                services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(Now)))),
            items);
    }

    private static IRenderedComponent<WolverineScheduled> Open(WolverineShellContext context, string query = "")
    {
        context.Navigate("studio/wolverine/scheduled" + query);
        IRenderedComponent<WolverineScheduled> page = context.Render<WolverineScheduled>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    private static string[] Row(IRenderedComponent<WolverineScheduled> page, int index) => [.. page.FindAll("table.ms-table tbody tr")[index].QuerySelectorAll("td").Select(static x => Text(x))];

    [Fact]
    public void The_table_has_each_due_time_both_ways_the_exact_time_on_hover_and_a_row_past_due_is_a_warning_chip()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        items.Items.AddRange([
            FakeScheduledMessages.Message("Orders.Remind", Now.AddMinutes(-3), attempts: 2), FakeScheduledMessages.Message("Orders.Expire", Now.AddMinutes(5), tenant: null)]);

        IRenderedComponent<WolverineScheduled> page = Open(context);

        page.Find("h1").TextContent.Should().Be("Scheduled messages");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Due", "Sent at", "Message type", "Address", "Attempts", "Details");
        Row(page, 0).Should().Equal("3 minutes ago past due", "18 days ago", "Remind", "local://orders/", "2", "Show");
        Row(page, 1).Should().Equal("in 5 minutes", "18 days ago", "Expire", "local://orders/", "0", "Show");
        page.FindAll("table.ms-table tbody tr")[0].QuerySelector("td span[title]")!.GetAttribute("title").Should().Be("2026-12-19 11:57:00", "the exact time, in the circuit's zone");
        page.FindAll(".ms-chip-warning").Should().ContainSingle().Which.TextContent.Should().Be("past due");
        page.FindAll("[class*='stripe']").Should().BeEmpty("a state chip, not a stripe");
        Text(page.Find(".ms-fact-line")).Should().Contain("2 scheduled messages");
    }

    [Fact]
    public void A_row_has_its_sent_time_relative_with_the_exact_time_on_hover_and_a_year_one_time_is_not_recorded_in_muted_words()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        items.Items.AddRange([
            FakeScheduledMessages.Message("Orders.Remind", Now.AddMinutes(1), sentAt: Now.AddMinutes(-3)),
            FakeScheduledMessages.Message("Orders.Expire", Now.AddMinutes(2), sentAt: DateTimeOffset.MinValue)]);

        IRenderedComponent<WolverineScheduled> page = Open(context);

        AngleSharp.Dom.IElement recorded = page.FindAll("table.ms-table tbody tr")[0].QuerySelectorAll("td")[1];
        Text(recorded).Should().Be("3 minutes ago");
        recorded.QuerySelector("span[title]")!.GetAttribute("title").Should().Be("2026-12-19 11:57:00");
        AngleSharp.Dom.IElement none = page.FindAll("table.ms-table tbody tr")[1].QuerySelectorAll("td")[1];
        Text(none).Should().Be("Not recorded");
        none.QuerySelector("span")!.ClassList.Should().Contain("ms-muted");
        page.Markup.Should().NotContain("0001", "the first year is never drawn as a time");
    }

    [Fact]
    public void A_row_opens_in_place_to_every_fact_of_the_summary_and_one_sentence_that_says_why_there_is_no_body_or_headers()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"]);
        using WolverineShellContext owner = context;
        ScheduledMessageSummary message = FakeScheduledMessages.Message("Orders.Remind", Now.AddMinutes(5), tenant: "t1", sentAt: Now.AddMinutes(-3), sagaId: "saga-7", groupId: "booking/42", cancellable: false);
        items.Items.Add(message);
        IRenderedComponent<WolverineScheduled> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1");

        page.FindAll("table.ms-table tbody tr").Should().ContainSingle("a closed row has no detail row");
        page.Find("table.ms-table tbody button").GetAttribute("aria-expanded").Should().Be("false");

        page.Find("table.ms-table tbody button").Click();

        page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);
        page.Find("table.ms-table tbody button").GetAttribute("aria-expanded").Should().Be("true");
        IElement details = page.Find("table.ms-table tbody tr:nth-child(2) td");
        details.GetAttribute("colspan").Should().Be("7", "the detail row spans every column of the table, the tenant's included");
        details.GetAttribute("role").Should().Be("group");
        string[] facts = [.. details.QuerySelectorAll(".ms-kv-row").Select(static x => Text(x.QuerySelector(".ms-kv-key")!) + ": " + Text(x.QuerySelector(".ms-kv-value")!))];
        facts[0].Should().StartWith("Envelope id: " + message.Id.ToString("D"));
        facts[1..].Should().Equal("Sent at: 2026-12-19 11:57:00", "Saga id: saga-7", "Group id: booking/42", "Tenant: t1", "Source: store", "Can be cancelled: no");
        details.QuerySelector("code")!.TextContent.Should().Be(message.Id.ToString("D"));
        details.QuerySelector(".ms-copy-button")!.GetAttribute("aria-label").Should().Be("Copy envelope id");
        Text(details.QuerySelector("p")!).Should().Be("Wolverine's scheduled-message API returns no body and no headers, and the studio reads a store only through Wolverine's API, so they are not shown.");

        page.Find("table.ms-table tbody button").Click();

        page.FindAll("table.ms-table tbody tr").Should().ContainSingle();
    }

    [Fact]
    public void A_row_with_none_of_the_optional_facts_opens_to_the_ones_it_has_and_a_year_one_sent_time_says_not_recorded()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        items.Items.Add(FakeScheduledMessages.Message("Orders.Remind", Now.AddMinutes(5), sentAt: DateTimeOffset.MinValue));
        IRenderedComponent<WolverineScheduled> page = Open(context);

        page.Find("table.ms-table tbody button").Click();

        IElement details = page.Find("table.ms-table tbody tr:nth-child(2) td");
        details.GetAttribute("colspan").Should().Be("6");
        string[] keys = [.. details.QuerySelectorAll(".ms-kv-key").Select(static x => Text(x))];
        keys.Should().Equal("Envelope id", "Sent at", "Source", "Can be cancelled");
        Text(details.QuerySelectorAll(".ms-kv-value")[1]).Should().Be("Not recorded");
        details.QuerySelectorAll(".ms-kv-value")[1].ClassList.Should().Contain("ms-muted");
        Text(details.QuerySelectorAll(".ms-kv-value")[3]).Should().Be("yes");
    }

    [Fact]
    public void An_opened_row_stays_open_when_the_page_is_refreshed()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        items.Items.AddRange([FakeScheduledMessages.Message("A.One", Now.AddMinutes(1)), FakeScheduledMessages.Message("B.Two", Now.AddMinutes(2))]);
        IRenderedComponent<WolverineScheduled> page = Open(context);
        page.FindAll("table.ms-table tbody button[aria-expanded]")[1].Click();

        page.FindAll("button").Single(static x => x.TextContent.Trim() == "Refresh").Click();

        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().HaveCount(3));
        page.FindAll("table.ms-table tbody button[aria-expanded]").Select(static x => x.GetAttribute("aria-expanded")).Should().Equal("false", "true");
    }

    [Fact]
    public void A_settled_page_has_exactly_one_main_no_inline_style_and_the_table_in_its_own_scroll_region()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig(durable: true);
        using WolverineShellContext owner = context;
        items.Items.Add(FakeScheduledMessages.Message());
        FakeDurableStore.Of((IMessageStore) context.Parts.Main!).Due.Add(FakeDurableStore.Stuck());

        IRenderedComponent<WolverineScheduled> page = Open(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("table.ms-table").Should().NotBeNull();
        page.FindAll("[style]").Where(static x => x.Closest(".ms-menu-button, .ms-hint") is null).Should().BeEmpty();
        page.FindAll("table.ms-table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"));
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue();
        page.FindAll("button.ms-btn-primary, button.ms-button-primary").Should().BeEmpty();
        Text(page.Find(".ms-fact-line")).Should().Contain("1 scheduled message").And.Contain("1 due now");
    }

    [Theory]
    [InlineData("", "This message store has no scheduled messages.")]
    [InlineData("?from=2030-01-01T00:00Z", "No scheduled message matches these filters.")]
    public void A_store_or_a_filter_with_no_scheduled_messages_is_one_empty_state_that_is_the_main(string query, string sentence)
    {
        (WolverineShellContext context, FakeScheduledMessages _) = Rig();
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineScheduled> page = Open(context, query);

        Text(page.Find("[data-ms-main]")).Should().Contain("No scheduled messages match").And.Contain(sentence);
        page.FindAll("table").Should().BeEmpty();
    }

    [Fact]
    public void A_page_that_has_not_read_yet_shows_the_loading_line_and_no_main()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        TaskCompletionSource never = new();
        items.Before = () => never.Task;
        context.Navigate("studio/wolverine/scheduled");

        IRenderedComponent<WolverineScheduled> page = context.Render<WolverineScheduled>();

        Polling.Until(() => items.Queries.Count == 1, "the page to query the scheduled messages");
        page.FindAll("[data-ms-main]").Should().BeEmpty();

        never.SetResult();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
    }

    [Fact]
    public void A_filter_writes_the_address_and_the_boxes_are_the_circuits_zone_while_the_address_is_utc()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        items.Items.AddRange([FakeScheduledMessages.Message("A.One", Now.AddHours(1)), FakeScheduledMessages.Message("B.Two", Now.AddHours(2))]);
        IRenderedComponent<WolverineScheduled> page = Open(context);

        page.FindAll("#ms-wsm-type").Should().BeEmpty("a message type filter is applied by Wolverine in memory over every row: the page has none");

        page.Find("#ms-wsm-from").Change("2026-12-19T13:30");

        context.CurrentUri.Should().Contain("from=2026-12-19T13%3A30Z", "the circuit is in UTC here, and the address is always UTC with a Z");
        page.FindAll("label").Select(static x => x.TextContent).Should().Contain("Due from (UTC)");
    }

    [Fact]
    public void The_grouped_view_counts_per_message_type_and_a_type_links_nowhere_since_no_type_filter_is_sent()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        items.Items.AddRange([FakeScheduledMessages.Message("A.One"), FakeScheduledMessages.Message("B.Two"), FakeScheduledMessages.Message("B.Two")]);

        IRenderedComponent<WolverineScheduled> page = Open(context, "?group=type");

        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Message type", "Scheduled messages");
        Row(page, 0).Should().Equal("Two", "2");
        Row(page, 1).Should().Equal("One", "1");
        Text(page.Find(".ms-fact-line")).Should().Contain("2 message types").And.Contain("3 scheduled messages");
        page.FindAll("table.ms-table tbody tr a").Should().BeEmpty();
    }

    [Fact]
    public void More_than_fifty_are_paged_and_the_pager_names_the_exact_total()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        items.Items.AddRange(Enumerable.Range(0, 120).Select(static i => FakeScheduledMessages.Message(due: Now.AddMinutes(i))));

        IRenderedComponent<WolverineScheduled> page = Open(context, "?page=3");

        page.FindAll("table.ms-table tbody tr").Should().HaveCount(20);
        Text(page.Find(".ms-fact-line")).Should().Contain("120 scheduled messages");
        page.FindAll(".ms-pagination, nav[aria-label]").Should().NotBeEmpty();
    }

    [Fact]
    public void A_tenant_only_visitor_of_a_shared_store_gets_the_whole_store_sentence_in_place_of_every_row_and_count()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        using WolverineShellContext owner = context;
        items.Items.Add(FakeScheduledMessages.Message("Secret.Message", tenant: "t2"));
        context.Authorization.Allow(static resource => resource.TenantId == "t1");

        IRenderedComponent<WolverineScheduled> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1");

        Text(page.Find("[data-ms-main]")).Should().Be("These messages are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.");
        page.FindAll("table, .ms-fact-line, form").Should().BeEmpty();
        page.Markup.Should().NotContain("Secret").And.NotContain("t2");
        items.Queries.Should().BeEmpty();
    }

    [Fact]
    public void A_shared_store_says_in_one_line_that_the_list_is_every_tenants_and_each_row_names_its_tenant()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"]);
        using WolverineShellContext owner = context;
        items.Items.AddRange([FakeScheduledMessages.Message(tenant: "t1"), FakeScheduledMessages.Message(tenant: "t2")]);

        IRenderedComponent<WolverineScheduled> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1");

        Text(page.Find(".ms-line-disclosure-text")).Should().Contain("every tenant's");
        page.FindAll("table thead th").Select(static x => x.TextContent).Should().Contain("Tenant");
        page.FindAll("table thead th").Select(static x => x.TextContent).Should().Equal("Due", "Sent at", "Message type", "Tenant", "Address", "Attempts", "Details");
    }

    [Fact]
    public void A_read_that_fails_is_one_error_that_is_the_main()
    {
        (WolverineShellContext context, FakeScheduledMessages items) = Rig();
        using WolverineShellContext owner = context;
        context.Options.QueryTimeout = TimeSpan.FromMilliseconds(200);
        items.Before = static () => new TaskCompletionSource().Task;

        IRenderedComponent<WolverineScheduled> page = Open(context);

        Text(page.Find("[data-ms-main]")).Should().Contain("Could not read the scheduled messages of this store.");
    }
}
