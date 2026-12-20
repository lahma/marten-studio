using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine;
using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// Stuck messages (D55, the report shape; D57) rendered in the real shell over a fake of what Wolverine holds: every settled state has exactly one <c>data-ms-main</c>, a finding with rows opens in place to its table and one
/// with none is "none" in the status line and does not open, a store that answers neither question says so, the stale times and the missing agent are said, and a tenant-only visitor of a shared store gets the whole-store sentence.
/// </summary>
public class WolverineStuckPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Shared = "wolverinedb://postgresql/localhost/two/wolverine";

    private static (WolverineShellContext Context, FakeDurableStore Store) Rig(
        string uri = Main,
        MessageStoreRole role = MessageStoreRole.Main,
        string[]? tenants = null,
        bool policy = false,
        WolverineDurabilitySettings? settings = null)
    {
        IFakeDurableStore store = FakeDurableStore.Make(uri, role, tenants ?? []);

        return (
            new WolverineShellContext(
                new FakeStoreParts { Main = store },
                policy ? static o => o.StoreAuthorizationPolicy = "stores" : null,
                services => services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(settings ?? new WolverineDurabilitySettings(null, null, true))))),
            FakeDurableStore.Of(store));
    }

    private static IRenderedComponent<WolverineStuck> Open(WolverineShellContext context, string query = "")
    {
        context.Navigate("studio/wolverine/stuck" + query);
        IRenderedComponent<WolverineStuck> page = context.Render<WolverineStuck>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    [Fact]
    public void A_finding_with_rows_opens_in_place_to_its_table_and_one_with_none_is_none_in_the_status_line_and_does_not_open()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig();
        using WolverineShellContext owner = context;
        Envelope stuck = FakeDurableStore.Stuck("Orders.PlaceOrder", DateTimeOffset.UtcNow.AddMinutes(-7), owner: 0, attempts: 3);
        store.Incoming.Add(stuck);

        IRenderedComponent<WolverineStuck> page = Open(context);

        page.Find("h1").TextContent.Should().Be("Stuck messages");
        Text(page.Find(".ms-fact-line")).Should().Contain("1 incoming, no node handling").And.Contain("none outgoing, no node sending").And.Contain("none scheduled, past due");
        IElement main = page.Find("[data-ms-main]");
        IElement[] findings = [.. main.QuerySelectorAll("details.ms-finding-row")];
        findings.Should().ContainSingle("only the finding with rows is a row; a kind with none does not open").Which.Id.Should().Be("stuck-IncomingNotHandled");
        Text(findings[0].QuerySelector("summary")!).Should().Contain("Warning").And.Contain("Incoming messages no node is handling").And.Contain("1 message");
        findings[0].QuerySelector("summary h2").Should().NotBeNull("a heading wraps the finding, as the Health page's do");
        page.FindAll("table.ms-table thead th").Select(static x => x.TextContent).Should().Equal("Message type", "Address", "Sent", "Owner node", "Attempts", "Id");
        string[] row = [.. page.FindAll("table.ms-table tbody tr")[0].QuerySelectorAll("td").Select(static x => Text(x))];
        row.Should().Equal("PlaceOrder", "local://orders/", "7m ago", "none", "3", stuck.Id.ToString("D"));
        page.Find("table.ms-table tbody td").GetAttribute("title").Should().Be("Orders.PlaceOrder");
        page.FindAll("td:has(span[title])").Should().NotBeEmpty("the exact time is on hover, in the circuit's zone");
    }

    [Fact]
    public void An_envelope_stored_with_no_time_says_not_recorded_muted_in_its_time_cell_and_never_the_first_year()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig();
        using WolverineShellContext owner = context;
        store.Incoming.Add(FakeDurableStore.Stuck("Orders.PlaceOrder", DateTimeOffset.MinValue));

        IRenderedComponent<WolverineStuck> page = Open(context);

        IElement cell = page.Find("table.ms-table tbody tr td:nth-child(3)");
        Text(cell).Should().Be("Not recorded");
        cell.QuerySelector("span")!.ClassList.Should().Contain("ms-muted");
        page.Markup.Should().NotContain("0001-01-01");
    }

    [Fact]
    public void A_settled_page_has_exactly_one_main_no_inline_style_and_every_table_in_its_own_scroll_region()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig();
        using WolverineShellContext owner = context;
        store.Outgoing.Add(FakeDurableStore.Stuck());
        store.Due.Add(FakeDurableStore.Stuck(scheduled: DateTimeOffset.UtcNow.AddHours(-1)));

        IRenderedComponent<WolverineStuck> page = Open(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.FindAll("details.ms-finding-row").Should().HaveCount(2);
        page.FindAll("[style]").Where(static x => x.Closest(".ms-menu-button, .ms-hint") is null).Should().BeEmpty();
        page.FindAll("table.ms-table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"));
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue();
        page.FindAll("button.ms-btn-primary, button.ms-button-primary").Should().BeEmpty("one plain Refresh and no primary");
        page.FindAll("th").Select(static x => x.TextContent).Should().Contain("Due since");
    }

    [Fact]
    public void A_store_with_nothing_stuck_is_one_empty_state_that_is_the_main()
    {
        (WolverineShellContext context, FakeDurableStore _) = Rig();
        using WolverineShellContext owner = context;

        IRenderedComponent<WolverineStuck> page = Open(context);

        Text(page.Find("[data-ms-main]")).Should().Be("Nothing is stuck No node-less message is waiting in this message store.");
        Text(page.Find(".ms-fact-line")).Should().Contain("none incoming, no node handling");
        page.FindAll("details.ms-finding-row").Should().BeEmpty();
    }

    [Fact]
    public void A_page_that_has_not_read_yet_shows_the_loading_line_and_no_main()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig();
        using WolverineShellContext owner = context;
        TaskCompletionSource never = new();
        store.Before = () => never.Task;
        context.Navigate("studio/wolverine/stuck");

        IRenderedComponent<WolverineStuck> page = context.Render<WolverineStuck>();

        page.WaitForAssertion(() => store.Calls.Should().NotBeEmpty());
        page.FindAll("[data-ms-main]").Should().BeEmpty("the loading line carries none");

        never.SetResult();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
    }

    [Fact]
    public void A_store_that_answers_neither_question_says_so_in_place_of_a_zero()
    {
        IMessageStore plain = FakeMessageStore.Make(Main);
        using WolverineShellContext context = new(new FakeStoreParts { Main = plain });

        IRenderedComponent<WolverineStuck> page = Open(context);

        Text(page.Find("[data-ms-main]")).Should().Contain("does not report stuck messages").And.Contain("no count is zero");
        page.FindAll(".ms-fact-line, table, details").Should().BeEmpty();
    }

    [Fact]
    public void The_stale_times_in_force_and_what_each_finding_means_are_in_the_about_and_a_mode_with_no_agent_is_one_line()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig(settings: new WolverineDurabilitySettings(TimeSpan.FromMinutes(5), null, false));
        using WolverineShellContext owner = context;
        store.Incoming.Add(FakeDurableStore.Stuck());

        IRenderedComponent<WolverineStuck> page = Open(context);

        Text(page.Find(".ms-about")).Should().Contain("inbox stale time: 5 minutes").And.Contain("outbox stale time: not set").And.Contain("owner none").And.Contain("never a message body");
        Text(page.Find(".ms-line-disclosure-text")).Should().Be("This application's durability mode runs no durability agent, so nothing moves these rows but an external durability pass.");

        (WolverineShellContext withAgent, FakeDurableStore other) = Rig();
        using WolverineShellContext second = withAgent;
        other.Incoming.Add(FakeDurableStore.Stuck());

        Open(withAgent).FindAll(".ms-line-disclosure-text").Should().BeEmpty("an agent runs, so there is nothing to say");
    }

    [Fact]
    public void A_tenant_only_visitor_of_a_shared_store_gets_the_whole_store_sentence_and_nothing_else_and_nothing_is_read()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        using WolverineShellContext owner = context;
        store.Incoming.Add(FakeDurableStore.Stuck("Secret.Message", tenant: "t2"));
        context.Authorization.Allow(static resource => resource.TenantId == "t1");

        IRenderedComponent<WolverineStuck> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1");

        Text(page.Find("[data-ms-main]")).Should().Be("These messages are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.");
        page.FindAll("table, .ms-fact-line, details").Should().BeEmpty("no row, no count");
        page.Markup.Should().NotContain("Secret").And.NotContain("t2");
        store.Calls.Should().BeEmpty();
    }

    [Fact]
    public void A_shared_store_says_in_one_line_that_the_rows_are_every_tenants_and_each_row_names_its_tenant()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"]);
        using WolverineShellContext owner = context;
        store.Incoming.AddRange([FakeDurableStore.Stuck(tenant: "t1"), FakeDurableStore.Stuck(tenant: "t2")]);

        IRenderedComponent<WolverineStuck> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1");

        Text(page.Find(".ms-line-disclosure-text")).Should().Contain("every tenant's");
        page.FindAll("table thead th").Select(static x => x.TextContent).Should().Contain("Tenant");
        page.FindAll("table thead th").Select(static x => x.TextContent).Should().Equal("Message type", "Tenant", "Address", "Sent", "Owner node", "Attempts", "Id");
        page.FindAll("table tbody tr").Select(static x => Text(x.QuerySelectorAll("td")[1])).Should().BeEquivalentTo("t1", "t2");
    }

    [Fact]
    public void The_every_tenants_line_stands_only_while_a_tenant_is_chosen()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"]);
        using WolverineShellContext owner = context;
        store.Incoming.Add(FakeDurableStore.Stuck(tenant: "t1"));

        IRenderedComponent<WolverineStuck> page = Open(context, "?mstore=" + Uri.EscapeDataString(Shared));

        page.FindAll(".ms-line-disclosure-notice").Should().BeEmpty();
    }

    [Fact]
    public void A_finding_is_titled_in_the_ui_font_with_its_count_beside_it_and_its_table_and_ids_are_one_box_and_one_line()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig();
        using WolverineShellContext owner = context;
        store.Incoming.Add(FakeDurableStore.Stuck());

        IRenderedComponent<WolverineStuck> page = Open(context);

        page.FindAll(".ms-finding-subject").Should().BeEmpty("a subject is an object's name and is drawn in the code font; a finding's title is a sentence");
        Text(page.Find(".ms-finding-summary")).Should().Be("Incoming messages no node is handling");
        Text(page.Find(".ms-finding-trailing")).Should().Be("1 message");
        page.Find(".ms-finding-body .ms-table-scroll").ClassList.Should().Contain("ms-wm-flat", "one box: the finding's, with no border of the table's own");
        page.Find("table tbody tr td:last-child").ClassList.Should().Contain("ms-id-cell");
        page.Find("table tbody tr td:last-child .ms-id-text").GetAttribute("title").Should().NotBeNullOrEmpty();
        page.Find("table tbody tr td:nth-child(2)").GetAttribute("title").Should().NotBeNullOrEmpty("an address is cut to its ending and the whole cleaned one is the cell's title");
        page.Find("table tbody tr td:nth-child(4)").ClassList.Should().NotContain("ms-table-cell-mono", "who holds the row is words, in the UI font");
    }

    [Fact]
    public void A_finding_that_cannot_be_read_opens_with_the_reason_and_the_page_still_has_one_main()
    {
        (WolverineShellContext context, FakeDurableStore store) = Rig();
        using WolverineShellContext owner = context;
        context.Options.QueryTimeout = TimeSpan.FromMilliseconds(200);
        store.Before = static () => new TaskCompletionSource().Task;

        IRenderedComponent<WolverineStuck> page = Open(context);

        page.WaitForAssertion(() => page.FindAll("details.ms-finding-row").Should().HaveCount(3), TimeSpan.FromSeconds(10));
        Text(page.Find("details.ms-finding-row summary")).Should().Contain("could not be read").And.Contain("The read timed out.");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
    }
}
