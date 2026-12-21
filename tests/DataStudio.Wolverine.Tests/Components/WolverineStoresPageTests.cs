using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Logging;
using Wolverine.Persistence.Durability;
using Wolverine.Transports;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// The Message stores page (D55, the monitor shape; D57) rendered in the real shell over a fake of what Wolverine holds: every settled state has exactly one <c>data-ms-main</c>, the table and its numbers, the
/// store and tenant rules of the policies, the failure kinds, the shared snapshots and the rule that authorization is asked before a cached value is served.
/// </summary>
public class WolverineStoresPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Billing = "wolverinedb://postgresql/localhost/billing/wolverine";

    private static PersistedCounts Counts(int incoming, int scheduled, int outgoing, int deadLetter, int handled, int? due = null, DateTimeOffset? oldest = null) =>
        new() { Incoming = incoming, Scheduled = scheduled, ScheduledDue = due, Outgoing = outgoing, OldestOutgoing = oldest, DeadLetter = deadLetter, Handled = handled };

    private static (FakeStoreParts Parts, IMessageStore Main, IMessageStore Billing) TwoStores()
    {
        IMessageStore main = FakeMessageStore.Make(Main);
        IMessageStore billing = FakeMessageStore.Make(Billing, MessageStoreRole.Tenant, "red");
        FakeMessageStore.Counts(main, Counts(1_234, 5, 6, 14, 7_000, due: 2));
        FakeMessageStore.Counts(billing, Counts(0, 0, 0, 0, 3));

        return (new FakeStoreParts { Main = main, Ancillary = [billing] }, main, billing);
    }

    private static async Task<IRenderedComponent<WolverineHome>> OpenAsync(WolverineShellContext context, string address = "studio/wolverine")
    {
        context.Navigate(address);
        IRenderedComponent<WolverineHome> page = context.Render<WolverineHome>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
        await Task.CompletedTask;

        return page;
    }

    private static string[] Row(IRenderedComponent<WolverineHome> page, int index) =>
        [.. page.FindAll("table.ms-table tbody tr")[index].QuerySelectorAll("td").Select(static x => Regex(CellText(x)))];

    /// <summary>A cell's text without the notes beside it (a hint's popover holds a sentence the cell's value is not).</summary>
    private static string CellText(AngleSharp.Dom.IElement cell)
    {
        AngleSharp.Dom.IElement copy = (AngleSharp.Dom.IElement) cell.Clone(true);

        foreach (AngleSharp.Dom.IElement note in copy.QuerySelectorAll(".ms-hint-popover"))
        {
            note.Remove();
        }

        return copy.TextContent;
    }

    private static string Regex(string text) => System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " ");

    [Fact]
    public async Task The_table_shows_each_store_with_its_kind_database_and_exact_counts_formatted_as_the_other_monitors_do()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.Find("h1").TextContent.Should().Be("Message stores");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal(
            "Kind", "Database / schema", "Incoming", "Scheduled", "Outgoing", "Oldest outgoing", "Dead letters", "Handled");
        Row(page, 0).Should().Equal("main", "app/wolverine", "1,234", "5 (2 due)", "6", "not reported", "14", "7,000");
        Row(page, 1).Should().Equal("ancillary", "billing/wolverine", "0", "0", "0", "none", "0", "3");
        page.FindAll(".ms-table-cell-mono .ms-muted").Should().BeEmpty("the words '(2 due)' are the UI font's: only the numbers and the identifiers are in the code font");
        page.Find("table.ms-table tbody tr td:nth-child(4) .ms-table-cell-mono").TextContent.Should().Be("5");
    }

    [Fact]
    public async Task The_oldest_outgoing_message_is_an_age()
    {
        (FakeStoreParts parts, IMessageStore main, _) = TwoStores();
        FakeMessageStore.Counts(main, Counts(0, 0, 3, 0, 0, oldest: DateTimeOffset.UtcNow.AddMinutes(-7)));
        using WolverineShellContext context = new(parts);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.Find("table.ms-table tbody tr td .ms-time-ago").TextContent.Should().Be("7m ago");
    }

    [Fact]
    public async Task An_outbox_with_messages_and_no_reported_time_says_not_reported_and_why_an_empty_one_says_none()
    {
        (FakeStoreParts parts, IMessageStore main, IMessageStore billing) = TwoStores();
        FakeMessageStore.Counts(main, Counts(0, 0, 3, 0, 0));
        FakeMessageStore.Counts(billing, Counts(0, 0, 0, 0, 0));
        using WolverineShellContext context = new(parts);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        IElement notReported = page.Find("table.ms-table tbody tr:nth-child(1) td:nth-child(6) span");
        notReported.TextContent.Should().Be("not reported");
        notReported.ClassList.Should().Contain("ms-muted");
        notReported.HasAttribute("title").Should().BeFalse("the reason is a note a keyboard reaches, not a title alone");
        IElement hint = page.Find("table.ms-table tbody tr:nth-child(1) td:nth-child(6) .ms-hint");
        hint.QuerySelector("button")!.GetAttribute("aria-label").Should().Be("Why the oldest outgoing message is not reported");
        hint.QuerySelector("[role=note]")!.TextContent.Should().Be("Wolverine did not report when the oldest outgoing message was stored: it measures that only where the message store supports it and Durability.OutboxStaleTime is set (Wolverine 7 sets it by default, unless the application removed it), the outbox emptied between Wolverine's count and its read of the oldest, or Wolverine could not read the time it stored.");
        IElement none = page.Find("table.ms-table tbody tr:nth-child(2) td:nth-child(6) span");
        none.TextContent.Should().Be("none");
        none.ClassList.Should().Contain("ms-muted");
        none.HasAttribute("title").Should().BeFalse();
        page.Markup.Should().NotContain(">n/a<", "a store whose counts were read says what it knows, never n/a");
    }

    [Fact]
    public async Task The_status_line_counts_the_dead_letters_and_links_nowhere_and_each_rows_own_number_opens_that_stores_queue()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        IElement status = page.Find(".ms-fact-line");
        Regex(status.TextContent).Should().Contain("2 stores").And.Contain("14 dead letters");
        status.QuerySelectorAll("a").Should().BeEmpty("the total spans stores: it links nowhere");
        string[] links = [.. page.FindAll("table.ms-table tbody tr td a").Where(static x => x.Closest(".ms-hint") is null).Select(static x => x.GetAttribute("href")!)];
        links.Should().HaveCount(3, "one link to each number that has a page that explains it, and a store with none of them has a number that opens nothing");
        links[0].Should().EndWith("wolverine/scheduled?mstore=" + Uri.EscapeDataString(Main), "the scheduled count opens the scheduled messages");
        links[1].Should().EndWith("wolverine/stuck?mstore=" + Uri.EscapeDataString(Main), "the due ones open the stuck messages that say so");
        links[2].Should().EndWith("wolverine/dead-letters?mstore=" + Uri.EscapeDataString(Main));
    }

    [Fact]
    public async Task The_outgoing_count_has_a_note_a_keyboard_reaches_that_says_what_it_is_and_what_is_not_shown_and_the_count_itself_links_nowhere()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        foreach (int row in new[] { 1, 2 })
        {
            IElement cell = page.Find($"table.ms-table tbody tr:nth-child({row}) td:nth-child(5)");
            IElement button = cell.QuerySelector(".ms-hint button")!;
            button.GetAttribute("aria-label").Should().Be("About the outgoing count");
            button.GetAttribute("popovertarget").Should().NotBeNullOrEmpty("a button a keyboard reaches, not a title alone");
            Regex(cell.QuerySelector(".ms-hint [role=note]")!.TextContent).Should().Be(
                "Wolverine's count of the messages waiting in this store's outbox. Its store API has no list of them by destination or by node, so which messages wait, and for which destination, is not shown here. Messages no node owns are on Stuck messages.");
            cell.QuerySelectorAll("a").Should().ContainSingle("the count is not a link: a page that shows only the unowned rows would read as the whole outbox").Which.Closest(".ms-hint").Should().NotBeNull();
        }

        page.Find("table.ms-table tbody tr:nth-child(1) td:nth-child(5) .ms-hint a").GetAttribute("href").Should().EndWith("wolverine/stuck?mstore=" + Uri.EscapeDataString(Main), "the link opens this store's Stuck messages");
        page.Find("table.ms-table tbody tr:nth-child(2) td:nth-child(5) .ms-hint a").GetAttribute("href").Should().EndWith("wolverine/stuck?mstore=" + Uri.EscapeDataString(Billing));
    }

    [Fact]
    public async Task A_visitor_who_may_read_only_a_tenants_store_gets_the_note_with_the_link_for_that_store()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts, static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource is { Store: Billing, TenantId: "red" });

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.Find("table.ms-table tbody tr td:nth-child(5) .ms-hint a").GetAttribute("href").Should().Contain("wolverine/stuck?mstore=" + Uri.EscapeDataString(Billing));
    }

    [Theory]
    [InlineData("t1")]
    [InlineData("t2")]
    public async Task A_row_whose_counts_are_not_read_has_no_outgoing_note_and_no_link_to_a_page_that_would_refuse_it(string tenant)
    {
        const string sharedStore = "wolverinedb://postgresql/localhost/two/wolverine";
        IMessageStore shared = FakeMessageStore.Make(sharedStore, MessageStoreRole.Tenant, "t1", "t2");
        FakeMessageStore.Counts(shared, Counts(9, 9, 9, 9, 9));
        using WolverineShellContext context = new(new FakeStoreParts { Ancillary = [shared] }, static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(resource => resource.Store == sharedStore && resource.TenantId == tenant);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context, "studio/wolverine?mstore=" + Uri.EscapeDataString(sharedStore) + "&mtenant=" + tenant);

        page.FindAll("table.ms-table tbody tr").Should().ContainSingle();
        page.FindAll("table.ms-table .ms-hint").Should().BeEmpty();
        page.FindAll("table.ms-table a").Should().BeEmpty();
    }

    [Fact]
    public async Task The_about_says_the_outbox_has_no_list_and_stuck_messages_lists_only_the_unowned()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        Regex(page.Find(".ms-about").TextContent).Should().Contain(
            "Outgoing counts the messages waiting in a store's outbox, and Wolverine's store API has no list of them by destination or by node, so this page shows no list of them: Stuck messages lists only those no node owns.");
    }

    [Fact]
    public async Task A_settled_page_has_exactly_one_main_the_loading_line_none_and_nothing_is_styled_inline()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("table.ms-table").Should().NotBeNull("the table is the page's main content");
        page.FindAll("[style]").Where(static x => x.Closest(".ms-hint") is null).Should().BeEmpty("no inline style of the page's own: the shell's hint places its popover by an anchor of its own");
        page.FindAll("table.ms-table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"), "D25: a table sits in its own scroll region");
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue("the About is closed until asked for");
        page.Find(".ms-about").TextContent.Should().Contain("IMessageStoreAdmin.FetchCountsAsync");
    }

    [Fact]
    public async Task A_page_that_has_not_read_yet_shows_the_loading_line_and_no_main()
    {
        (FakeStoreParts parts, IMessageStore main, IMessageStore billing) = TwoStores();
        TaskCompletionSource<PersistedCounts> never = new();
        FakeMessageStore.Counts(main, () => never.Task);
        FakeMessageStore.Counts(billing, () => never.Task);
        using WolverineShellContext context = new(parts);
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineHome> page = context.Render<WolverineHome>();

        // Not a WaitForAssertion: the read starts on the thread pool after the page's last render and never answers, so nothing renders again (see Polling).
        Polling.Until(() => FakeMessageStore.FetchCalls(main) == 1, "the page to ask the store for its counts");
        page.FindAll("[data-ms-main]").Should().BeEmpty("the loading line carries none");
        page.FindAll(".ms-spinner, [role=status]").Should().NotBeEmpty();

        never.SetResult(Counts(1, 1, 1, 1, 1));
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
    }

    [Theory]
    [InlineData("NoWolverine", "This application has no Wolverine, so there are no message stores to show.")]
    [InlineData("NotStarted", "Wolverine has not started yet, so its message stores are not known. Try again once the application is running.")]
    public async Task A_host_with_no_Wolverine_or_one_not_started_says_so_in_place_of_the_page_and_reads_nothing(string host, string sentence)
    {
        using WolverineShellContext context = new(new FakeStoreParts { State = Enum.Parse<WolverineHostState>(host) });

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.Find("[data-ms-main]").TextContent.Trim().Should().Be(sentence);
        page.FindAll("table").Should().BeEmpty();
    }

    [Fact]
    public async Task A_visitor_who_may_see_no_store_is_told_so_and_no_store_is_read()
    {
        (FakeStoreParts parts, IMessageStore main, IMessageStore billing) = TwoStores();
        using WolverineShellContext context = new(parts, static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static _ => false);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.Find("[data-ms-main]").TextContent.Trim().Should().Be("There is no message store you may see here.");
        FakeMessageStore.FetchCalls(main).Should().Be(0);
        FakeMessageStore.FetchCalls(billing).Should().Be(0);
    }

    [Fact]
    public async Task An_address_naming_a_store_that_is_missing_or_refused_says_it_was_not_found_and_names_nothing()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts, static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource.Store == Main);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context, "studio/wolverine?mstore=" + Uri.EscapeDataString(Billing));

        page.Find("[data-ms-main]").TextContent.Trim().Should().Be("That message store was not found.");
        page.Markup.Should().NotContain("billing");
    }

    [Fact]
    public async Task A_visitor_allowed_only_a_tenant_reads_the_store_that_is_exclusively_that_tenants_and_no_other_and_names_no_other()
    {
        (FakeStoreParts parts, IMessageStore main, IMessageStore billing) = TwoStores();
        using WolverineShellContext context = new(parts, static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource is { Store: Billing, TenantId: "red" });

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.FindAll("table.ms-table tbody tr").Should().ContainSingle();
        Row(page, 0).Should().Equal("ancillary", "billing/wolverine", "0", "0", "0", "none", "0", "3");
        page.Markup.Should().NotContain("app/wolverine", "a store the visitor may not see is not named");
        FakeMessageStore.FetchCalls(billing).Should().Be(1);
        FakeMessageStore.FetchCalls(main).Should().Be(0);
    }

    [Theory]
    [InlineData("t1")]
    [InlineData("t2")]
    public async Task A_visitor_allowed_one_tenant_of_a_store_two_tenants_share_gets_the_whole_store_line_and_the_store_is_not_read(string tenant)
    {
        const string sharedStore = "wolverinedb://postgresql/localhost/two/wolverine";
        IMessageStore shared = FakeMessageStore.Make(sharedStore, MessageStoreRole.Tenant, "t1", "t2");
        FakeMessageStore.Counts(shared, Counts(9, 9, 9, 9, 9));
        using WolverineShellContext context = new(new FakeStoreParts { Ancillary = [shared] }, static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(resource => resource.Store == sharedStore && resource.TenantId == tenant);

        // Not listed (Wolverine keeps no tenant filter inside one database), and let in by an address that names the tenant.
        IRenderedComponent<WolverineHome> page = await OpenAsync(context, "studio/wolverine?mstore=" + Uri.EscapeDataString(sharedStore) + "&mtenant=" + tenant);

        Row(page, 0).Should().Equal("ancillary", "two/wolverine", "These counts are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.");
        FakeMessageStore.FetchCalls(shared).Should().Be(0, "a row that shows no counts is not read");
        page.Markup.Should().NotContain(">9<", "no count of the shared store reaches the page");
    }

    [Fact]
    public async Task A_tenant_filter_shows_counts_only_of_a_store_exclusively_that_tenants_and_the_line_on_a_shared_one()
    {
        IMessageStore main = FakeMessageStore.Make(Main);
        IMessageStore red = FakeMessageStore.Make(Billing, MessageStoreRole.Tenant, "red");
        IMessageStore blue = FakeMessageStore.Make("wolverinedb://postgresql/localhost/blue/wolverine", MessageStoreRole.Tenant, "blue");
        IMessageStore both = FakeMessageStore.Make("wolverinedb://postgresql/localhost/two/wolverine", MessageStoreRole.Tenant, "blue", "red");
        foreach (IMessageStore store in new[] { main, red, blue, both })
        {
            FakeMessageStore.Counts(store, Counts(7, 0, 0, 0, 0));
        }

        using WolverineShellContext context = new(new FakeStoreParts { Main = main, Ancillary = [red, blue, both] });

        IRenderedComponent<WolverineHome> page = await OpenAsync(context, "studio/wolverine?mtenant=red");

        string whole = "These counts are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.";
        page.FindAll("table.ms-table tbody tr").Should().HaveCount(3, "the database that is exclusively blue's cannot hold red");
        Row(page, 0).Should().Equal("main", "app/wolverine", whole);
        Row(page, 1).Should().Equal("ancillary", "billing/wolverine", "7", "0", "0", "none", "0", "0");
        Row(page, 2).Should().Equal("ancillary", "two/wolverine", whole);
        FakeMessageStore.FetchCalls(red).Should().Be(1);
        new[] { main, blue, both }.Select(FakeMessageStore.FetchCalls).Should().OnlyContain(static x => x == 0, "a row that shows no counts is not read");
        page.Markup.Should().NotContain("blue/wolverine");
        context.Authorization.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_tenant_filter_asks_the_policy_about_the_tenant_of_a_store_that_is_exclusively_its_and_hides_one_the_policy_refuses()
    {
        IMessageStore red = FakeMessageStore.Make(Billing, MessageStoreRole.Tenant, "red");
        FakeMessageStore.Counts(red, Counts(1, 0, 0, 0, 0));
        using WolverineShellContext context = new(new FakeStoreParts { Ancillary = [red] }, static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource is { Store: Billing, TenantId: "red" });

        IRenderedComponent<WolverineHome> page = await OpenAsync(context, "studio/wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=red");

        Row(page, 0).Should().Equal("ancillary", "billing/wolverine", "1", "0", "0", "none", "0", "0");
        context.Authorization.Calls.Should().Contain(x => x.Resource == new WolverineStoreResource(Billing, "red", null));

        // The same page for a policy that refuses the tenant: not shown, and not named.
        using WolverineShellContext refused = new(new FakeStoreParts { Ancillary = [red] }, static o => o.StoreAuthorizationPolicy = "stores");
        refused.Authorization.Allow(static resource => resource.TenantId == null);

        IRenderedComponent<WolverineHome> hidden = await OpenAsync(refused, "studio/wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=red");

        hidden.Find("[data-ms-main]").TextContent.Trim().Should().Be("That message store was not found.");
        hidden.Markup.Should().NotContain("billing");
    }

    [Theory]
    [InlineData("42P01", "Wolverine's message tables are missing from this store.")]
    [InlineData("42501", "The read failed. The application's log has the reason.")]
    public async Task A_failed_read_shows_its_kind_in_the_row_and_the_page_still_has_its_one_main(string sqlState, string sentence)
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeMessageStore.Counts(store, () => Task.FromException<PersistedCounts>(new FakeDbException(sqlState)));
        using WolverineShellContext context = new(new FakeStoreParts { Main = store });

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        Row(page, 0).Should().Equal("main", "app/wolverine", sentence);
        context.Log.Entries.Where(static x => x.EventId.Id == 9721 && x.Level == Microsoft.Extensions.Logging.LogLevel.Warning).Should().ContainSingle("a failure is a warning once per window: the reads after the first are debug");
    }

    [Fact]
    public async Task A_timed_out_read_says_so_and_the_runner_is_not_waited_past_the_query_timeout()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeMessageStore.Counts(store, () => new TaskCompletionSource<PersistedCounts>().Task);
        using WolverineShellContext context = new(new FakeStoreParts { Main = store }, static o => o.QueryTimeout = TimeSpan.FromMilliseconds(100));

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        Row(page, 0).Should().Equal("main", "app/wolverine", "The read timed out.");
    }

    [Fact]
    public async Task Two_pages_open_at_once_share_one_read_per_store_and_a_refusal_is_asked_again_before_the_cached_value_is_served()
    {
        (FakeStoreParts parts, IMessageStore main, _) = TwoStores();
        using WolverineShellContext context = new(parts, static o => o.StoreAuthorizationPolicy = "stores");

        IRenderedComponent<WolverineHome> first = await OpenAsync(context);
        IRenderedComponent<WolverineHome> second = await OpenAsync(context);

        FakeMessageStore.FetchCalls(main).Should().Be(1, "one read per store per refresh interval, whatever the number of pages");
        first.Markup.Should().Contain("1,234");
        second.Markup.Should().Contain("1,234");

        // The policy now refuses the whole store: the snapshot is cached, and is not served.
        context.Authorization.Allow(static resource => resource.TenantId != null);
        IRenderedComponent<WolverineHome> third = context.Render<WolverineHome>();
        third.WaitForAssertion(() => third.Markup.Should().Contain("needs access to the whole store").And.NotContain("1,234"));
        FakeMessageStore.FetchCalls(main).Should().Be(1);
    }

    [Fact]
    public async Task The_page_reads_nothing_while_it_is_prerendered_and_asks_nothing_of_a_store_it_may_not_read()
    {
        (FakeStoreParts parts, IMessageStore main, IMessageStore billing) = TwoStores();
        using WolverineShellContext context = new(parts);

        // The frame creates the body only once the circuit is interactive; a render that is not delivered to a circuit reads no store. bUnit renders interactively, so the proof is the order: nothing is read before the frame's first render.
        FakeMessageStore.FetchCalls(main).Should().Be(0);
        FakeMessageStore.FetchCalls(billing).Should().Be(0);

        await OpenAsync(context);

        FakeMessageStore.FetchCalls(main).Should().Be(1);
        FakeMessageStore.FetchCalls(billing).Should().Be(1);
    }

    private static WolverineShellContext ContextWith(FakeStoreParts parts, WolverineAgentsSnapshot agents) =>
        new(parts, null, services => services.Replace(ServiceDescriptor.Singleton<IWolverineAgentParts>(new FakeAgentParts(agents))));

    private static IElement[] LatchedFacts(IRenderedComponent<WolverineHome> page) =>
        [.. page.FindAll(".ms-fact-line li.ms-fact").Where(static x => x.TextContent.Contains("latched sender", StringComparison.Ordinal))];

    [Fact]
    public async Task A_node_with_durable_latched_senders_says_so_as_a_linked_fact_of_the_status_line_whose_note_explains_the_outgoing_column()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        WolverineAgentsSnapshot agents = new(
            [new WolverineSendingAgentInfo("kafka://topic/orders", true, true), new WolverineSendingAgentInfo("kafka://topic/audit", true, true), new WolverineSendingAgentInfo("http://example.com/hook", true, false), new WolverineSendingAgentInfo("local://ok", false, true)],
            []);
        using WolverineShellContext context = ContextWith(parts, agents);

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        IElement fact = LatchedFacts(page).Should().ContainSingle("it is a fact of the monitor's status line (D55), above the table").Which;
        Regex(fact.QuerySelector("a.ms-fact-link")!.TextContent).Should().Be("2 latched senders", "the latched sender that is not durable waits in memory, not in the outbox, and is not counted");
        fact.QuerySelector("a.ms-fact-link")!.GetAttribute("href").Should().Contain("wolverine/handlers").And.EndWith("#ms-wm-endpoints");
        fact.TextContent.Should().Contain("these durable senders stopped sending, so what they would send waits in the outbox until they recover, and the Outgoing counts include it").And.Contain("this node's own view");
        fact.QuerySelector(".ms-hint, button")!.Should().NotBeNull();
        page.FindAll("p").Where(static x => x.TextContent.Contains("latched", StringComparison.Ordinal) && x.Closest(".ms-hint") is null).Should().BeEmpty("no standing paragraph says it");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
    }

    [Fact]
    public async Task One_latched_sender_is_singular()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = ContextWith(parts, new WolverineAgentsSnapshot([new WolverineSendingAgentInfo("kafka://topic/orders", true, true)], []));

        Regex(LatchedFacts(await OpenAsync(context)).Should().ContainSingle().Which.QuerySelector("a.ms-fact-link")!.TextContent).Should().Be("1 latched sender");
    }

    [Fact]
    public async Task A_latched_sender_that_is_not_durable_a_paused_local_queue_and_working_senders_draw_no_fact()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        WolverineAgentsSnapshot[] quiet =
        [
            new([new WolverineSendingAgentInfo("http://example.com/hook", true, false)], []),
            new([new WolverineSendingAgentInfo("kafka://topic/orders", false, true)], []),
            WolverineRuntimeAgentParts.Map([new FakeLocalQueue("local://syncinventory/", ListeningStatus.Paused, queue: 7)], []),
        ];

        foreach (WolverineAgentsSnapshot agents in quiet)
        {
            using WolverineShellContext context = ContextWith(parts, agents);

            LatchedFacts(await OpenAsync(context)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task A_read_of_the_agents_that_throws_costs_the_fact_and_not_the_table()
    {
        (FakeStoreParts parts, _, _) = TwoStores();
        using WolverineShellContext context = new(parts, null, services => services.Replace(ServiceDescriptor.Singleton<IWolverineAgentParts>(new ThrowingAgentParts())));

        IRenderedComponent<WolverineHome> page = await OpenAsync(context);

        page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);
        LatchedFacts(page).Should().BeEmpty();
    }

    [Fact]
    public async Task A_visitor_who_may_see_no_store_is_told_nothing_of_the_node_either()
    {
        using WolverineShellContext context = ContextWith(new FakeStoreParts(), new WolverineAgentsSnapshot([new WolverineSendingAgentInfo("kafka://topic/orders", true, true)], []));
        context.Navigate("studio/wolverine");
        IRenderedComponent<WolverineHome> page = context.Render<WolverineHome>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        LatchedFacts(page).Should().BeEmpty();
    }

    private sealed class ThrowingAgentParts : IWolverineAgentParts
    {
        public WolverineAgentsSnapshot Read() => throw new InvalidOperationException("secret");
    }
}
