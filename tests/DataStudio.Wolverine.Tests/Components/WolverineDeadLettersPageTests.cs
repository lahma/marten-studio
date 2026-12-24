using AngleSharp.Dom;

using Bunit;
using Bunit.TestDoubles;

using DataStudio.Services.Settings;
using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// The Dead letter queue (D55, the list shape; D57) rendered in the real shell over a fake of what Wolverine holds: every settled state has exactly one <c>data-ms-main</c>, the table and its columns, the filters a
/// store's capabilities show or hide, the grouping, the paging, the line a shared store carries and the whole-store sentence a tenant-only visitor gets in place of every row, count and group key.
/// </summary>
public class WolverineDeadLettersPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Shared = "wolverinedb://postgresql/localhost/two/wolverine";

    private static readonly DateTimeOffset Noon = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static (WolverineShellContext Context, FakeDeadLetters Letters) Rig(string uri = Main, MessageStoreRole role = MessageStoreRole.Main, string[]? tenants = null, bool policy = false)
    {
        IMessageStore store = FakeMessageStore.Make(uri, role, tenants ?? []);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);

        return (new WolverineShellContext(new FakeStoreParts { Main = store }, policy ? static o => o.StoreAuthorizationPolicy = "stores" : null), letters);
    }

    /// <summary>Renders the list and waits for it. The keys read lands after the list and draws the page again, so the page is returned once it has (<see cref="DeadLetterListPage" />), unless <paramref name="keys" /> is false: a page whose keys are not read, or are held on purpose.</summary>
    private static IRenderedComponent<WolverineDeadLetters> Open(WolverineShellContext context, string query = "", bool keys = true)
    {
        context.Navigate("studio/wolverine/dead-letters" + query);
        IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        if (keys)
        {
            DeadLetterListPage.WaitForKeys(context, page);
        }

        return page;
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    private static string[] Row(IRenderedComponent<WolverineDeadLetters> page, int index) =>
        [.. page.FindAll("table.ms-table tbody tr")[index].QuerySelectorAll("td").Select(static x => Text(x))];

    [Fact]
    public void The_table_lists_the_dead_letters_with_the_columns_the_packet_names_and_a_message_type_that_links_to_the_dead_letter()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(messageType: "Orders.PlaceOrder", exceptionType: "System.InvalidOperationException", exceptionMessage: "boom\nsecond line", replayable: true);
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        page.Find("h1").TextContent.Should().Be("Dead letter queue");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Failed at", "Message type", "Exception", "Endpoint", "Replays");
        Row(page, 0)[1..].Should().Equal("PlaceOrder", "InvalidOperationException boom", "local://orders/", "0 marked for replay");
        page.Find("table.ms-table tbody td:nth-child(2)").GetAttribute("title").Should().Be("Orders.PlaceOrder", "the full name is in the title");
        page.Find("table.ms-table tbody td:nth-child(2) a").GetAttribute("href").Should().Contain("wolverine/dead-letters/message?").And.Contain("id=" + letter.Id.ToString("D"));
        page.Find("table.ms-table tbody td:nth-child(3)").GetAttribute("title").Should().Be("System.InvalidOperationException: boom\nsecond line", "the whole text is the cell's title");
        page.Find("table.ms-table tbody td:nth-child(3) .ms-wm-clip").Should().NotBeNull("the exception is one line, cut by an ellipsis");
        page.Find("table.ms-table tbody td:nth-child(4)").ClassList.Should().Contain("ms-table-cell-mono");
        page.Find("table.ms-table tbody td:nth-child(4)").GetAttribute("title").Should().Be("local://orders/", "the whole cleaned address is the cell's title");
        page.Find("table.ms-table tbody td:nth-child(1) span[title]").GetAttribute("title").Should().Be("2026-12-01 10:00:00", "the exact time is on hover, in the circuit's zone");
        Text(page.Find(".ms-fact-line")).Should().Contain("1 dead letter").And.Contain("1 marked for replay");
    }

    [Fact]
    public void A_dead_letter_with_no_recorded_time_says_so_in_its_failed_at_cell_and_is_never_the_first_year()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(unrecordedTime: true));

        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        Row(page, 0)[0].Should().Be("Not recorded");
        page.Find("table.ms-table tbody td:nth-child(1) span").ClassList.Should().Contain("ms-muted");
        page.Markup.Should().NotContain("0001-01-01");
    }

    [Fact]
    public void Two_versioned_message_types_keep_their_names_apart_in_the_list_and_a_typed_short_name_finds_them()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "com.example.session.reserved.v1"));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "com.example.session.completed.v1"));

        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        page.FindAll("table.ms-table tbody tr").Select(static x => x.QuerySelectorAll("td")[1].TextContent.Trim()).Should().BeEquivalentTo("reserved.v1", "completed.v1");

        IRenderedComponent<WolverineDeadLetters> typed = Open(context, "?type=reserved.v1");

        typed.WaitForAssertion(() => context.CurrentUri.Should().Contain("type=com.example.session.reserved.v1"));
    }

    [Fact]
    public void A_dead_letter_that_predates_failure_times_shows_its_sent_time_with_a_muted_marker_and_a_title_that_says_why()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Old", predatesFailureTimes: true));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.New"));

        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        IElement old = page.FindAll("table.ms-table tbody tr").Single(static x => x.TextContent.Contains("Old", StringComparison.Ordinal)).QuerySelector("td")!;
        Text(old).Should().EndWith("(sent)");
        old.QuerySelector(".ms-muted")!.TextContent.Should().Be("(sent)");
        old.QuerySelector("span[title]")!.GetAttribute("title").Should().Be("2026-12-01 10:00:00. The time it was sent: this dead letter was recorded before Wolverine kept failure times.");

        IElement recorded = page.FindAll("table.ms-table tbody tr").Single(static x => x.TextContent.Contains("New", StringComparison.Ordinal)).QuerySelector("td")!;
        Text(recorded).Should().NotContain("(sent)", "a recorded failure time is not marked");
        recorded.QuerySelector("span[title]")!.GetAttribute("title").Should().Be("2026-12-01 10:00:00");
    }

    [Fact]
    public void A_group_with_no_recorded_time_says_not_recorded_in_both_time_cells_and_never_says_never()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Lost", unrecordedTime: true));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Fine", failedAt: Noon));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?group=type");

        string[] lost = [.. page.FindAll("table.ms-table tbody tr").Single(static x => x.QuerySelector("td")!.TextContent.Contains("Lost", StringComparison.Ordinal)).QuerySelectorAll("td").Select(static x => Text(x))];
        lost[2..].Should().Equal("Not recorded", "Not recorded");
        page.Markup.Should().NotContain("never").And.NotContain("0001-01-01");
    }

    [Theory]
    [InlineData("type")]
    [InlineData("exception")]
    [InlineData("endpoint")]
    [InlineData("failure")]
    public void Every_grouped_view_says_once_in_both_failure_headers_that_a_dead_letter_before_failure_times_counts_with_its_sent_time(string grouping)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Lost", unrecordedTime: true));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.Fine", failedAt: Noon));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?group=" + grouping);

        AngleSharp.Dom.IElement[] headers = [.. page.FindAll("table.ms-table thead th")];
        headers.Should().HaveCount(4);
        string[] labels = ["About the first failure of a group", "About the last failure of a group"];

        for (int column = 2; column < 4; column++)
        {
            AngleSharp.Dom.IElement button = headers[column].QuerySelector(".ms-hint button")!;
            button.GetAttribute("aria-label").Should().Be(labels[column - 2], "a note a keyboard reaches: a button with a name, not a title alone");
            button.GetAttribute("popovertarget").Should().NotBeNullOrEmpty();
            headers[column].QuerySelector(".ms-hint [role=note]")!.TextContent.Should().Be("A dead letter recorded before Wolverine kept failure times counts here with its sent time.");
        }

        headers[0].QuerySelector(".ms-hint").Should().BeNull();
        headers[1].QuerySelector(".ms-hint").Should().BeNull();
        page.FindAll("table.ms-table tbody .ms-hint").Should().BeEmpty("the values stay unmarked: the note is in the headers, once");
    }

    [Fact]
    public void The_last_column_is_headed_replays_when_the_store_counts_replays_and_status_when_it_only_carries_the_chips()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(replayable: true));

        Open(context).FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().EndWith("Replays");

        letters.Capabilities = DeadLetterCapabilities.All & ~DeadLetterCapabilities.ReplayHistory;
        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().EndWith("Status");
        Row(page, 0)[^1].Should().Be("marked for replay");
    }

    [Fact]
    public void A_dead_letter_that_is_not_marked_for_replay_wears_no_chip_and_the_status_line_says_nothing_of_the_replay_until_one_is()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(replayable: false));

        IRenderedComponent<WolverineDeadLetters> unmarked = Open(context);

        unmarked.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().NotContain("Replayable");
        Row(unmarked, 0)[^1].Should().Be("0", "the count of replays, and no chip for a dead letter that is not marked: \"not replayable\" read as \"this cannot be replayed\"");
        unmarked.FindAll("table.ms-table tbody .ms-chip").Should().BeEmpty();
        Text(unmarked.Find(".ms-fact-line")).Should().Be("1 dead letter");
        unmarked.Markup.Should().NotContain("not replayable");

        letters.Items.Add(FakeDeadLetters.Letter(replayable: true));
        IRenderedComponent<WolverineDeadLetters> marked = Open(context);

        marked.FindAll("table.ms-table tbody .ms-chip").Select(static x => x.TextContent).Should().Equal("marked for replay");
        Text(marked.Find(".ms-fact-line")).Should().Contain("1 marked for replay");
    }

    [Fact]
    public void A_settled_page_has_exactly_one_main_inline_styles_none_and_the_table_in_its_own_scroll_region()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter());

        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("table.ms-table").Should().NotBeNull();
        page.FindAll("[style]").Where(static x => x.Closest(".ms-menu-button, .ms-hint") is null).Should().BeEmpty("no inline style of the page's own: the shell's menu and hint place their popovers by an anchor of their own");
        page.FindAll("table.ms-table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"));
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue();
        page.Find(".ms-about").TextContent.Should().Contain("IDeadLetters.QueryAsync").And.Contain("50 to a page");
        page.FindAll("button.ms-btn-primary").Should().BeEmpty("there is no primary button here: Refresh and Clear are plain");
    }

    [Fact]
    public void A_page_that_has_not_read_yet_shows_the_loading_line_and_no_main()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        TaskCompletionSource never = new();
        letters.Before = () => never.Task;
        context.Navigate("studio/wolverine/dead-letters");

        IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();

        Polling.Until(() => letters.Queries.Count == 1, "the page to query the dead letters");
        page.FindAll("[data-ms-main]").Should().BeEmpty("the loading line carries none");

        never.SetResult();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
    }

    [Theory]
    [InlineData("", "This message store has no dead letters.")]
    [InlineData("?type=Nope", "No dead letter matches these filters.")]
    public void A_store_or_a_filter_with_no_dead_letters_is_one_empty_state_that_is_the_main(string query, string sentence)
    {
        (WolverineShellContext context, FakeDeadLetters unused) = Rig();
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineDeadLetters> page = Open(context, query);

        IElement main = page.Find("[data-ms-main]");
        Text(main).Should().Contain("No dead letters match").And.Contain(sentence);
        page.FindAll("table").Should().BeEmpty();
    }

    [Fact]
    public void A_tenant_only_visitor_of_a_shared_store_gets_the_whole_store_sentence_in_place_of_every_row_and_count()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(tenant: "t2", messageType: "Secret.Message"));
        context.Authorization.Allow(static resource => resource.TenantId == "t1");

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1", keys: false);

        Text(page.Find("[data-ms-main]")).Should().Be("These dead letters are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.");
        page.FindAll("table, .ms-fact-line, form").Should().BeEmpty("no row, no count, no group key and no filter");
        page.Markup.Should().NotContain("Secret").And.NotContain("t2");
        letters.Queries.Should().BeEmpty();
    }

    [Fact]
    public void A_shared_store_says_in_one_line_that_the_list_is_every_tenants_and_each_row_names_its_tenant()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"]);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(tenant: "t1"));
        letters.Items.Add(FakeDeadLetters.Letter(tenant: "t2"));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?mtenant=t1");

        Text(page.Find(".ms-wdl-shared")).Should().Be("Wolverine keeps no tenant filter inside one database: this store's dead letters are every tenant's, each with its tenant, and the tenant chosen does not filter them.");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Contain("Tenant");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Failed at", "Message type", "Exception", "Tenant", "Endpoint", "Replays");
        // The tenant stands before the endpoint, which is cut.
        page.FindAll("table.ms-table tbody tr").Select(static x => x.QuerySelectorAll("td")[3].TextContent).Should().BeEquivalentTo("t1", "t2");
    }

    [Fact]
    public void The_every_tenants_line_stands_only_while_a_tenant_is_chosen_and_the_rows_name_their_tenant_either_way()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"]);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(tenant: "t1"));

        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        page.FindAll(".ms-wdl-shared").Should().BeEmpty("with no tenant chosen, \"every tenant's\" is what a list is: the line changes nothing");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Contain("Tenant");
    }

    [Fact]
    public void A_store_that_is_exclusively_one_tenants_has_neither_the_line_nor_the_tenant_column_unless_a_row_has_one()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig("wolverinedb://postgresql/localhost/red/wolverine", MessageStoreRole.Tenant, ["red"]);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(tenant: null));

        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        page.FindAll(".ms-wdl-shared").Should().BeEmpty();
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().NotContain("Tenant");
    }

    [Fact]
    public void The_filters_a_store_cannot_apply_are_not_drawn_and_the_ones_it_can_are()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter());
        letters.Capabilities = DeadLetterCapabilities.None;

        IRenderedComponent<WolverineDeadLetters> none = Open(context);

        none.FindAll("form label").Select(static x => x.TextContent).Should().Equal("Message type", "Exception type", "Endpoint", "Group by", "Failed from (UTC)", "Failed until (UTC)", "Marked for replay");
        none.FindAll("#ms-wdl-group option").Select(static x => x.TextContent).Should().Equal("none", "message type", "exception type", "endpoint");
        none.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().NotContain("Replays");

        letters.Capabilities = DeadLetterCapabilities.All;
        context.Navigate("studio/wolverine/dead-letters?page=1");
        IRenderedComponent<WolverineDeadLetters> all = Open(context);

        all.FindAll("form label").Select(static x => x.TextContent).Should().Contain(["Exception message contains", "Archived"]);
        all.FindAll("#ms-wdl-group option").Select(static x => x.TextContent).Should().Contain("failure group");
        all.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Contain("Replays");
    }

    [Fact]
    public void The_less_used_filters_fold_and_the_fold_opens_by_itself_while_one_of_them_is_in_force()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(replayable: true));

        IRenderedComponent<WolverineDeadLetters> quiet = Open(context);

        quiet.Find("details.ms-filter-fold summary").TextContent.Should().Be("More filters");
        quiet.Find("details.ms-filter-fold").HasAttribute("open").Should().BeFalse("no folded filter is in force");
        quiet.Find("details.ms-filter-fold").GetAttribute("data-ms-remember").Should().Be("wolverine.dead-letters.filters", "the browser remembers the fold");
        quiet.Find("details.ms-filter-fold").QuerySelectorAll("label").Select(static x => x.TextContent).Should().Contain(["Failed from (UTC)", "Failed until (UTC)", "Marked for replay"]);
        quiet.Find("form > .ms-event-filter:first-child label").TextContent.Should().Be("Message type", "the filters a visitor starts from stand in the bar");

        IRenderedComponent<WolverineDeadLetters> filtered = Open(context, "?replayable=yes");

        filtered.Find("details.ms-filter-fold").HasAttribute("open").Should().BeTrue("a filter in force is never hidden");
        filtered.Find("details.ms-filter-fold").HasAttribute("data-ms-current").Should().BeTrue("and the script opens it whatever the browser remembered");
    }

    [Fact]
    public async Task A_filter_writes_the_address_and_the_view_is_read_back_from_it_and_clear_goes_to_the_bare_queue()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "A"));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "B"));
        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);

        await page.Find("#ms-wdl-type").ChangeAsync("A");

        context.CurrentUri.Should().Contain("type=A");
        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().ContainSingle());
        page.Find("#ms-wdl-type").GetAttribute("value").Should().Be("A");
        page.Find("a.ms-btn").GetAttribute("href").Should().NotContain("type=").And.Contain("wolverine/dead-letters");
    }

    [Fact]
    public void A_view_named_by_a_link_is_the_view_drawn()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "A", replayable: true));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "B"));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?type=B&replayable=no");

        page.FindAll("table.ms-table tbody tr").Should().ContainSingle();
        page.Find("#ms-wdl-type").GetAttribute("value").Should().Be("B");
        page.Find("#ms-wdl-replayable option[selected]").GetAttribute("value").Should().Be("no");
    }

    [Fact]
    public void A_grouping_draws_the_groups_in_place_of_the_dead_letters_each_key_a_link_that_sets_its_filter_and_clears_the_grouping()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.A", failedAt: Noon));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.A", failedAt: Noon.AddHours(1)));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Orders.B", failedAt: Noon.AddHours(2)));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?group=type");

        // The two failure headers carry a note beside their name (#289): the name is the header's first text.
        page.FindAll("table.ms-table thead th").Select(static x => x.FirstChild!.TextContent.Trim()).Should().Equal("Group", "Dead letters", "First failure", "Last failure");
        page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);
        Row(page, 0)[..2].Should().Equal("A", "2");
        string href = page.Find("table.ms-table tbody tr a").GetAttribute("href")!;
        href.Should().Contain("type=Orders.A").And.NotContain("group=");
        Text(page.Find(".ms-fact-line")).Should().Contain("2 message type").And.Contain("3 dead letters");
        letters.Queries.Should().BeEmpty();
    }

    [Fact]
    public void A_page_of_a_long_list_has_its_pager_and_asks_for_the_page_the_address_names()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        for (int i = 0; i < 120; i++)
        {
            letters.Items.Add(FakeDeadLetters.Letter(failedAt: Noon.AddMinutes(i)));
        }

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?page=2");

        page.FindAll("table.ms-table tbody tr").Should().HaveCount(50);
        Text(page.Find(".ms-fact-line")).Should().Contain("120 dead letters");
        page.FindAll("nav.ms-pagination").Should().ContainSingle();
        letters.Queries[0].PageNumber.Should().Be(2);
    }

    [Fact]
    public void A_failed_read_is_one_main_with_the_failure_and_the_filters_stay()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Before = () => Task.FromException(new FakeDbException("42P01"));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, keys: false);

        Text(page.Find("[data-ms-main]")).Should().Contain("Could not read the dead letters of this store.").And.Contain("Wolverine's message tables are missing from this store.");
        page.FindAll("form").Should().ContainSingle();
    }

    [Fact]
    public async Task Refresh_reads_again_and_the_page_does_not_poll()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter());
        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        int before = letters.Queries.Count;

        await page.Find(".ms-page-head-actions button.ms-btn").ClickAsync();

        page.WaitForAssertion(() => letters.Queries.Count.Should().BeGreaterThan(before));
    }

    [Fact]
    public void The_page_reads_nothing_before_the_frame_releases_reads()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;

        letters.Queries.Should().BeEmpty();
        Open(context);
        letters.Queries.Should().NotBeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- a short name finds its dead letters (#258)

    private static void FillTypes(FakeDeadLetters letters)
    {
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Some.Namespace.LabelQueueItemsAdded", exceptionType: "Npgsql.PostgresException", endpoint: "local://label.queue/", failedAt: Noon));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Some.Namespace.LabelQueueItemsAdded", exceptionType: "Npgsql.PostgresException", endpoint: "local://label.queue/", failedAt: Noon.AddHours(1)));
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Some.Namespace.OrderPlaced", exceptionType: "System.InvalidOperationException", endpoint: "rabbitmq://queue/orders", failedAt: Noon.AddHours(2)));
    }

    [Fact]
    public void A_short_name_that_ends_one_key_is_replaced_by_the_key_in_the_address_and_the_box_and_the_list_is_read_with_it()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?type=LabelQueueItemsAdded");

        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().HaveCount(2));
        context.CurrentUri.Should().Contain("type=Some.Namespace.LabelQueueItemsAdded").And.NotContain("type=LabelQueueItemsAdded");
        page.Find("#ms-wdl-type").GetAttribute("value").Should().Be("Some.Namespace.LabelQueueItemsAdded");
        letters.Queries.Select(static x => x.MessageType).Should().Contain("Some.Namespace.LabelQueueItemsAdded");

        // The replacement takes the typed address's place in the history: the back button does not return to the short name.
        BunitNavigationManager navigation = (BunitNavigationManager) context.Services.GetRequiredService<NavigationManager>();
        navigation.History.First().Uri.Should().Contain("type=Some.Namespace.LabelQueueItemsAdded");
        navigation.History.First().Options.ReplaceHistoryEntry.Should().BeTrue();
    }

    [Fact]
    public void A_view_the_visitor_left_while_the_keys_were_read_is_not_replaced_by_the_old_one()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        FillTypes(letters);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The list's read goes through; the keys' read (a summary) is held.
        letters.Before = () => letters.Summaries.Count > 0 ? release.Task : Task.CompletedTask;

        context.Navigate("studio/wolverine/dead-letters?type=LabelQueueItemsAdded");
        IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();
        Polling.Until(() => letters.Summaries.Count == 1, "the keys read to start");

        // The visitor goes on to another view while the lookup is pending (the back button, a link).
        context.Navigate("studio/wolverine/dead-letters?type=Some.Namespace.OrderPlaced");
        release.SetResult();

        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().ContainSingle());
        context.CurrentUri.Should().Contain("type=Some.Namespace.OrderPlaced").And.NotContain("LabelQueueItemsAdded");
        page.Find("#ms-wdl-type").GetAttribute("value").Should().Be("Some.Namespace.OrderPlaced");
        ((BunitNavigationManager) context.Services.GetRequiredService<NavigationManager>()).History.Should().NotContain(static x => x.Options.ReplaceHistoryEntry, "the stale lookup navigated nowhere");
    }

    [Fact]
    public void A_group_links_view_left_empty_by_another_filter_looks_nothing_up_because_its_text_is_a_key_the_page_holds()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?group=type");
        Polling.Until(() => letters.Summaries.Count == 4, "the grouping and the three dimensions' keys");

        // The link of a group sets its key; a time window nothing falls in leaves the view empty, which is no short name's doing.
        context.Navigate("studio/wolverine/dead-letters?type=Some.Namespace.OrderPlaced&from=2099-01-01T00%3A00Z");

        page.WaitForAssertion(() => Text(page.Find("[data-ms-main]")).Should().Contain("No dead letter matches these filters."));
        letters.Summaries.Should().HaveCount(4, "the keys were held, so no grouping was read to look the text up");
    }

    [Fact]
    public void The_exception_type_and_the_endpoint_are_looked_up_the_same_way_the_second_under_the_first_once_it_is_a_key()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> exception = Open(context, "?exception=PostgresException");

        exception.WaitForAssertion(() => exception.FindAll("table.ms-table tbody tr").Should().HaveCount(2));
        context.CurrentUri.Should().Contain("exception=Npgsql.PostgresException");
        exception.Find("#ms-wdl-exception").GetAttribute("value").Should().Be("Npgsql.PostgresException");

        // An address typed by a part of it: the exception type is a key now, so the endpoint is read under it.
        IRenderedComponent<WolverineDeadLetters> endpoint = Open(context, "?exception=Npgsql.PostgresException&endpoint=label.queue");

        endpoint.WaitForAssertion(() => endpoint.FindAll("table.ms-table tbody tr").Should().HaveCount(2));
        context.CurrentUri.Should().Contain("endpoint=local%3A%2F%2Flabel.queue%2F");
        endpoint.Find("#ms-wdl-endpoint").GetAttribute("value").Should().Be("local://label.queue/");
    }

    [Fact]
    public void A_short_name_that_ends_several_keys_lists_them_as_links_to_the_view_with_each_and_changes_nothing()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        FillTypes(letters);
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Other.Namespace.LabelQueueItemsAdded", failedAt: Noon.AddHours(3)));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?type=LabelQueueItemsAdded");

        page.FindAll("table").Should().BeEmpty();
        Text(page.Find("[data-ms-main]")).Should().Contain("No dead letter has the message type LabelQueueItemsAdded exactly. Did you mean:");
        page.Find("[data-ms-main] p code").TextContent.Should().Be("LabelQueueItemsAdded");
        IElement[] links = [.. page.FindAll("[data-ms-main] ul.ms-wm-suggestions a")];
        links.Select(static x => x.GetAttribute("title")).Should().BeEquivalentTo("Some.Namespace.LabelQueueItemsAdded", "Other.Namespace.LabelQueueItemsAdded");
        links.Select(static x => x.GetAttribute("href")).Should().OnlyContain(static x => x!.Contains("type=", StringComparison.Ordinal) && !x.Contains("group=", StringComparison.Ordinal));
        links.First(static x => x.GetAttribute("title")!.StartsWith("Other", StringComparison.Ordinal)).GetAttribute("href").Should().Contain("type=Other.Namespace.LabelQueueItemsAdded");
        context.CurrentUri.Should().Contain("type=LabelQueueItemsAdded", "several keys are the visitor's to choose from");
        page.Find("#ms-wdl-type").GetAttribute("value").Should().Be("LabelQueueItemsAdded");
    }

    [Fact]
    public void At_most_twenty_keys_are_listed()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;

        for (int i = 0; i < 25; i++)
        {
            letters.Items.Add(FakeDeadLetters.Letter(messageType: $"Ns{i:D2}.Shared", failedAt: Noon.AddMinutes(i)));
        }

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?type=Shared");

        page.FindAll("[data-ms-main] ul.ms-wm-suggestions a").Should().HaveCount(20);
    }

    [Theory]
    [InlineData("?type=Nope")]
    [InlineData("?type=Namespace")]
    [InlineData("?exception=Nothing&endpoint=nowhere")]
    public void A_text_no_key_ends_with_leaves_the_empty_state_as_it_was(string query)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context, query);

        Text(page.Find("[data-ms-main]")).Should().Contain("No dead letter matches these filters.").And.NotContain("Did you mean");
        page.FindAll("ul.ms-wm-suggestions").Should().BeEmpty();
        context.CurrentUri.Should().EndWith(query);
    }

    [Fact]
    public void A_text_that_is_a_key_already_is_never_replaced_even_when_another_filter_leaves_no_dead_letter()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        FillTypes(letters);
        const string query = "?type=Some.Namespace.OrderPlaced&exception=Npgsql.PostgresException";

        IRenderedComponent<WolverineDeadLetters> page = Open(context, query);

        Text(page.Find("[data-ms-main]")).Should().Contain("No dead letter matches these filters.").And.NotContain("Did you mean");
        context.CurrentUri.Should().EndWith(query);
    }

    [Fact]
    public void A_view_that_lists_a_dead_letter_reads_no_grouping_and_looks_nothing_up()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?type=Some.Namespace.OrderPlaced");

        page.FindAll("table.ms-table tbody tr").Should().ContainSingle();

        // Nothing is read to look the text up: the only groupings read are the three dimensions' keys, one each, for the boxes.
        Polling.Until(() => letters.Summaries.Count == 3, "the keys read to ask for the three groupings");
        letters.Summaries.Select(static x => x.Grouping).Should().BeEquivalentTo([DeadLetterGrouping.MessageType, DeadLetterGrouping.ExceptionType, DeadLetterGrouping.Endpoint]);
    }

    [Fact]
    public void The_three_boxes_suggest_the_keys_from_the_first_load_whatever_the_grouping_in_force()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context);

        page.WaitForAssertion(() =>
        {
            page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().BeEquivalentTo("Some.Namespace.LabelQueueItemsAdded", "Some.Namespace.OrderPlaced");
            page.FindAll("#ms-wdl-exception-keys option").Select(static x => x.GetAttribute("value")).Should().BeEquivalentTo("Npgsql.PostgresException", "System.InvalidOperationException");
            page.FindAll("#ms-wdl-endpoint-keys option").Select(static x => x.GetAttribute("value")).Should().BeEquivalentTo("local://label.queue/", "rabbitmq://queue/orders");
        });

        // Grouped by one dimension, the other two still suggest, and a filter in force does not narrow what a box suggests.
        IRenderedComponent<WolverineDeadLetters> grouped = Open(context, "?group=endpoint&type=Some.Namespace.OrderPlaced");

        grouped.WaitForAssertion(() =>
        {
            grouped.FindAll("#ms-wdl-type-keys option").Should().HaveCount(2);
            grouped.FindAll("#ms-wdl-exception-keys option").Should().HaveCount(2);
            grouped.FindAll("#ms-wdl-endpoint-keys option").Should().HaveCount(2);
        });
    }

    [Fact]
    public async Task The_keys_are_one_read_a_dimension_for_every_view_within_the_refresh_interval()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Should().HaveCount(2));

        await page.Find("#ms-wdl-type").ChangeAsync("Some.Namespace.OrderPlaced");
        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().ContainSingle());

        letters.Summaries.Should().HaveCount(3, "the circuit holds the keys of this store: a filter reads none again");
        letters.Summaries.Select(static x => x.Query.MessageType ?? x.Query.ExceptionType ?? x.Query.ReceivedAt).Should().OnlyContain(static x => x == null, "no filter is in force on a keys read");
    }

    [Fact]
    public void A_visitor_who_may_not_read_the_whole_store_gets_no_suggestion_and_no_grouping_is_read()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(tenant: "t2", messageType: "Secret.Message"));
        context.Authorization.Allow(static resource => resource.TenantId == "t1");

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1", keys: false);

        page.FindAll("[id^=ms-wdl-]").Should().BeEmpty("no box is drawn, so none suggests anything");
        letters.Summaries.Should().BeEmpty();
    }

    [Fact]
    public async Task The_list_is_drawn_and_a_filter_completes_while_the_keys_read_is_still_pending_and_the_keys_are_not_read_again()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        FillTypes(letters);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Only the groupings are held: the list's own query goes through.
        letters.BeforeSummary = () => release.Task;

        IRenderedComponent<WolverineDeadLetters> page = Open(context, keys: false);

        page.FindAll("table.ms-table tbody tr").Should().HaveCount(3, "the list is drawn before the suggestions are read");
        Polling.Until(() => letters.Summaries.Count == 1, "the keys read has started and is held");
        page.FindAll("#ms-wdl-type-keys option").Should().BeEmpty();

        // The page's lock is free: a filter change completes while the keys are pending, and it starts no other keys read.
        await page.Find("#ms-wdl-type").ChangeAsync("Some.Namespace.OrderPlaced");
        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().ContainSingle());
        letters.Summaries.Should().ContainSingle();

        release.SetResult();

        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Should().HaveCount(2));
        letters.Summaries.Select(static x => x.Grouping).Should().BeEquivalentTo([DeadLetterGrouping.MessageType, DeadLetterGrouping.ExceptionType, DeadLetterGrouping.Endpoint]);
    }

    private sealed class MovableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }

    [Fact]
    public async Task Refresh_reads_the_keys_again_once_the_snapshot_is_stale_and_a_filter_or_a_page_never_does()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        MovableClock clock = new(Noon);
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            replaceServices: services =>
            {
                services.RemoveAll<WolverineSnapshotCache>();
                services.AddSingleton(provider => new WolverineSnapshotCache(provider.GetRequiredService<IShellSettings>(), clock));
            });
        context.ShellOptions.RefreshInterval = TimeSpan.FromSeconds(5);
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        Polling.Until(() => letters.Summaries.Count == 3, "the keys read to ask for 3 groupings");

        // The snapshot is stale, and a filter still reads no keys: the circuit holds them.
        clock.Advance(TimeSpan.FromMinutes(1));
        await page.Find("#ms-wdl-type").ChangeAsync("Some.Namespace.OrderPlaced");
        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().ContainSingle());
        letters.Summaries.Should().HaveCount(3);

        // Refresh is the one reload that does, and it is served by the snapshot only while it is fresh.
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Some.Namespace.Added"));
        await page.FindAll("button").Single(static x => x.TextContent.Trim() == "Refresh").ClickAsync();

        Polling.Until(() => letters.Summaries.Count == 6, "the keys read to ask for 6 groupings");
        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().Contain("Some.Namespace.Added"));
    }

    [Fact]
    public async Task A_refresh_whose_list_is_overtaken_by_a_filter_still_reads_the_keys_again_once()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        MovableClock clock = new(Noon);
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            replaceServices: services =>
            {
                services.RemoveAll<WolverineSnapshotCache>();
                services.AddSingleton(provider => new WolverineSnapshotCache(provider.GetRequiredService<IShellSettings>(), clock));
            });
        context.ShellOptions.RefreshInterval = TimeSpan.FromSeconds(5);
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        Polling.Until(() => letters.Summaries.Count == 3, "the keys read to ask for 3 groupings");
        clock.Advance(TimeSpan.FromMinutes(1));

        // Refresh, whose list read is held; before it returns, the visitor changes the filter, which the refresh's load is then no longer for.
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int asked = letters.Queries.Count;
        letters.Before = () => hold.Task;
        Task refreshed = page.FindAll("button").Single(static x => x.TextContent.Trim() == "Refresh").ClickAsync();
        Polling.Until(() => letters.Queries.Count == asked + 1, "the refresh's list read has started and is held");
        context.Navigate("studio/wolverine/dead-letters?type=Some.Namespace.OrderPlaced");
        letters.Before = null;
        hold.SetResult();
        await refreshed;

        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().ContainSingle());
        Polling.Until(() => letters.Summaries.Count == 6, "the Refresh's wish was not lost to the load that was overtaken");
    }

    [Fact]
    public async Task Keys_that_are_the_ones_the_page_holds_draw_nothing_and_new_keys_draw_the_page_once()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        MovableClock clock = new(Noon);
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            replaceServices: services =>
            {
                services.RemoveAll<WolverineSnapshotCache>();
                services.AddSingleton(provider => new WolverineSnapshotCache(provider.GetRequiredService<IShellSettings>(), clock));
            });
        context.ShellOptions.RefreshInterval = TimeSpan.FromSeconds(5);
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Advance(TimeSpan.FromMinutes(1));
        letters.BeforeSummary = () => release.Task;

        // A Refresh whose keys read is held: the list is drawn, and the page is as it will stay if the keys are the same.
        await page.FindAll("button").Single(static x => x.TextContent.Trim() == "Refresh").ClickAsync();
        Polling.Until(() => letters.Summaries.Count == 4, "the keys read to ask for 4 groupings");
        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type").Should().ContainSingle());
        IElement type = page.Find("#ms-wdl-type");
        int rendered = page.RenderCount;

        release.SetResult();
        Polling.Until(() => letters.SummariesCompleted == 6, "the keys read to finish its three groupings");
        await page.InvokeAsync(static () => { });

        // The same keys: no render, so the box's event handler the page handed out is still the page's.
        page.RenderCount.Should().Be(rendered);
        await type.ChangeAsync("Some.Namespace.OrderPlaced");
        page.WaitForAssertion(() => page.FindAll("table.ms-table tbody tr").Should().ContainSingle());

        // New keys: the page is drawn with them.
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Some.Namespace.Added"));
        letters.BeforeSummary = null;
        clock.Advance(TimeSpan.FromMinutes(1));
        await page.FindAll("button").Single(static x => x.TextContent.Trim() == "Refresh").ClickAsync();

        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().Contain("Some.Namespace.Added"));
    }

    [Fact]
    public async Task A_keys_read_of_one_store_that_lands_after_a_switch_to_another_leaves_the_other_stores_keys()
    {
        const string Billing = "wolverinedb://postgresql/localhost/billing/wolverine";
        IMessageStore main = FakeMessageStore.Make(Main);
        IMessageStore billing = FakeMessageStore.Make(Billing, MessageStoreRole.Ancillary);
        FakeDeadLetters mainLetters = FakeMessageStore.DeadLettersOf(main);
        FakeDeadLetters billingLetters = FakeMessageStore.DeadLettersOf(billing);
        mainLetters.Items.Add(FakeDeadLetters.Letter(messageType: "Main.OrderPlaced"));
        billingLetters.Items.Add(FakeDeadLetters.Letter(messageType: "Billing.InvoicePaid"));
        using WolverineShellContext context = new(new FakeStoreParts { Main = main, Ancillary = [billing] });
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        mainLetters.BeforeSummary = () => release.Task;

        IRenderedComponent<WolverineDeadLetters> page = Open(context, keys: false);
        Polling.Until(() => mainLetters.Summaries.Count == 1, "the main store's keys read is held");

        await page.InvokeAsync(() => context.Services.GetRequiredService<WolverineState>().SetStoreAsync(Billing));
        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().Equal("Billing.InvoicePaid"));

        release.SetResult();
        Polling.Until(() => mainLetters.SummariesCompleted == 3, "the main store's read to finish its three groupings");

        // What the read does when it lands is queued on the page's dispatcher: flushed before the page is looked at.
        await page.InvokeAsync(static () => { });

        // A read of the store that was left is not drawn for the one in scope.
        page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().Equal("Billing.InvoicePaid");
    }

    [Fact]
    public void A_keys_read_that_throws_past_the_runner_is_logged_as_9722_and_takes_nothing_off_the_page()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        FillTypes(letters);

        // A read that fails outside the runner: the snapshot cache's own settings throw, which only the keys read goes through.
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            replaceServices: static services =>
            {
                services.RemoveAll<WolverineSnapshotCache>();
                services.AddSingleton(new WolverineSnapshotCache(new FakeShellSettings { ThrowOnRefreshInterval = true }));
            });

        IRenderedComponent<WolverineDeadLetters> page = Open(context, keys: false);

        Polling.Until(() => context.Log.Entries.Count(static x => x.EventId.Id == 9722 && x.Level == LogLevel.Warning) == 1, "the failure of the keys read to be logged");
        page.FindAll("table.ms-table tbody tr").Should().HaveCount(3, "the suggestions are a convenience: the page keeps its list");
        page.FindAll("#ms-wdl-type-keys option").Should().BeEmpty();
        letters.Summaries.Should().BeEmpty("the read threw before any grouping was asked");
    }

    [Fact]
    public void A_list_that_failed_reads_no_keys_and_a_keys_read_that_failed_leaves_the_list_as_it_was()
    {
        (WolverineShellContext failing, FakeDeadLetters failedLetters) = Rig();
        using WolverineShellContext owner = failing;
        failedLetters.Before = () => Task.FromException(new FakeDbException("42P01"));

        IRenderedComponent<WolverineDeadLetters> failed = Open(failing, keys: false);

        Text(failed.Find("[data-ms-main]")).Should().Contain("Could not read the dead letters of this store.");
        failedLetters.Summaries.Should().BeEmpty("a list that could not be read is not followed by three more reads of a store that is failing");

        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext second = context;
        FillTypes(letters);
        letters.BeforeSummary = () => Task.FromException(new FakeDbException("42P01"));

        IRenderedComponent<WolverineDeadLetters> page = Open(context, keys: false);

        Polling.Until(() => letters.Summaries.Count > 0, "the keys read to start");
        page.FindAll("table.ms-table tbody tr").Should().HaveCount(3, "the suggestions are a convenience: their failure takes nothing off the page");
        page.FindAll("#ms-wdl-type-keys option").Should().BeEmpty();
    }

    [Fact]
    public async Task A_store_change_clears_the_suggestions_and_reads_the_other_stores_keys()
    {
        const string Billing = "wolverinedb://postgresql/localhost/billing/wolverine";
        IMessageStore main = FakeMessageStore.Make(Main);
        IMessageStore billing = FakeMessageStore.Make(Billing, MessageStoreRole.Ancillary);
        FakeDeadLetters mainLetters = FakeMessageStore.DeadLettersOf(main);
        FakeDeadLetters billingLetters = FakeMessageStore.DeadLettersOf(billing);
        mainLetters.Items.Add(FakeDeadLetters.Letter(messageType: "Main.OrderPlaced"));
        billingLetters.Items.Add(FakeDeadLetters.Letter(messageType: "Billing.InvoicePaid"));
        using WolverineShellContext context = new(new FakeStoreParts { Main = main, Ancillary = [billing] });
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);

        IRenderedComponent<WolverineDeadLetters> page = Open(context);
        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().Equal("Main.OrderPlaced"));

        await page.InvokeAsync(() => context.Services.GetRequiredService<WolverineState>().SetStoreAsync(Billing));

        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().Equal("Billing.InvoicePaid"));
        billingLetters.Summaries.Should().HaveCount(3, "the other store's keys were read for it");
        mainLetters.Summaries.Should().HaveCount(3);
    }

    [Fact]
    public void A_visitor_with_tenant_access_to_a_store_that_is_exclusively_that_tenants_gets_the_keys()
    {
        const string Red = "wolverinedb://postgresql/localhost/red/wolverine";
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(Red, MessageStoreRole.Tenant, ["red"], policy: true);
        using WolverineShellContext owner = context;
        letters.Items.Add(FakeDeadLetters.Letter(messageType: "Red.OrderPlaced"));
        context.Authorization.Allow(static resource => resource.TenantId == "red");

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?mstore=" + Uri.EscapeDataString(Red) + "&mtenant=red");

        page.WaitForAssertion(() => page.FindAll("#ms-wdl-type-keys option").Select(static x => x.GetAttribute("value")).Should().Equal("Red.OrderPlaced"));
    }

    [Fact]
    public void The_three_fields_say_what_they_match_and_the_endpoint_box_suggests_the_endpoints_once_the_keys_have_arrived()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        FillTypes(letters);

        IRenderedComponent<WolverineDeadLetters> page = Open(context, "?group=endpoint");

        page.Find("#ms-wdl-endpoint").GetAttribute("list").Should().Be("ms-wdl-endpoint-keys");

        // The keys arrive after the first paint.
        page.WaitForAssertion(() => page.FindAll("#ms-wdl-endpoint-keys option").Select(static x => x.GetAttribute("value")).Should().BeEquivalentTo("local://label.queue/", "rabbitmq://queue/orders"));

        string[] notes = [.. page.FindAll("form .ms-event-filter .ms-hint-popover").Select(static x => Text(x))];
        notes.Should().Equal(
            "The full name; the short name the list shows is looked up.",
            "The full name; the short name the list shows is looked up.",
            "The whole address; part of one is looked up.");
        page.FindAll("form .ms-event-filter label .ms-hint").Should().BeEmpty("a note never stands inside a label");
    }
}
