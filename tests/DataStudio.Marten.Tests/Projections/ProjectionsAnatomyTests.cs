using AngleSharp.Dom;

using Bunit;

using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;

using Microsoft.Extensions.DependencyInjection;

using ParkedPage = DataStudio.StoreKit.Components.Pages.Projections.ParkedIdentities;
using Page = DataStudio.StoreKit.Components.Pages.Projections.Projections;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// UX3-PROJECTIONS (D55): the Projections and the parked identities pages. Each page has a header with its explanations in an About (the words it said on the
/// page, moved); the daemon is one status line whose controls and explanations fold into a panel the browser remembers, while what changes how to read the
/// page stays visible; a rebuild is an item of its row's menu; and the table is the page's one main content.
/// </summary>
public class ProjectionsAnatomyTests
{
    // ---- The header ----

    [Fact]
    public async Task The_header_has_the_title_the_freshness_and_Refresh_and_an_About_that_holds_the_legend_word_for_word()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        page.Find(".ms-page-head h1").TextContent.Should().Be("Projections");
        page.Find(".ms-page-head .ms-projections-freshness").TextContent.Should().Be("live + polling");
        page.Find(".ms-page-head .ms-projections-refresh").TextContent.Trim().Should().Be("Refresh");

        IElement toggle = page.Find(".ms-page-head button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:store/projections");

        IElement about = page.Find("#" + toggle.GetAttribute("aria-controls"));
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until it is asked for");

        // The footnote moved, so it is in the About and nowhere else on the page.
        page.FindAll(".ms-projections-footnote").Should().ContainSingle().Which.Closest(".ms-about").Should().NotBeNull();
        about.QuerySelectorAll(".ms-projections-footnote").Should().ContainSingle();
        System.Text.RegularExpressions.Regex.Replace(about.QuerySelector(".ms-projections-footnote")!.TextContent, @"\s+", " ").Trim().Should()
            .StartWith("Lag is the high water mark minus the shard's own sequence. Amber above")
            .And.Contain("The chart, the arrow and the time to catch up come from this page's own samples");
    }

    [Fact]
    public async Task A_page_with_nothing_to_explain_has_no_About()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll(".ms-about-toggle").Should().BeEmpty("no projection and no orphaned row: the About would be an empty panel");
        page.Find(".ms-page-head h1").TextContent.Should().Be("Projections");
    }

    [Fact]
    public async Task What_the_orphaned_section_says_about_its_rows_is_in_the_About_under_the_sections_own_heading()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithOrphan("RetiredProjection:All", sequence: 17);
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement about = page.Find(".ms-about");
        about.QuerySelector(".ms-about-heading")!.TextContent.Should().Be("Orphaned progression rows");
        about.QuerySelector(".ms-orphaned-progression-note")!.TextContent.Should().Be(MartenStoreText.Instance.OrphanHandOver);
        about.QuerySelector(".ms-orphaned-progression-sql-note")!.TextContent.Should().Be(MartenStoreText.Instance.OrphanSqlNote);
        page.Find(".ms-orphaned-progression").QuerySelectorAll(".ms-orphaned-progression-note, .ms-orphaned-progression-sql-note").Should().BeEmpty();
        page.Find(".ms-orphaned-progression-count").TextContent.Should().Be("1 orphaned progression row", "the count is a notice and stays");
    }

    // ---- The status line and the folded panel ----

    [Fact]
    public async Task The_daemon_is_one_status_line_with_its_state_its_mode_and_its_facts()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement status = page.Find(".ms-daemon-status");
        status.QuerySelector(".ms-daemon-headline")!.TextContent.Trim().Should().Be("Hosted and running");
        status.QuerySelector(".ms-daemon-mode")!.TextContent.Should().Contain("Mode:");

        IElement facts = status.QuerySelector("ul.ms-fact-line")!;
        facts.GetAttribute("aria-label").Should().Be("Async daemon facts");
        string[] said = [.. facts.QuerySelectorAll("li.ms-fact").Select(static x => x.TextContent.Trim())];
        said.Should().HaveCount(5);
        said[0].Should().Be("Hosting This process");
        said[1].Should().Be("Agents 0");
        said[2].Should().Be("Paused or failed shards none");
        said[3].Should().StartWith("High water polled ", "its age is the clock's");
        said[4].Should().Be("High water mark 1,000");
    }

    [Fact]
    public async Task The_controls_and_the_explanations_are_in_a_panel_that_starts_closed_and_is_remembered_under_its_key()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement panel = page.Find("details.ms-collapsible");
        panel.GetAttribute("data-ms-remember").Should().Be("projections/daemon");
        panel.HasAttribute("open").Should().BeFalse();
        panel.QuerySelector("summary .ms-collapsible-title")!.TextContent.Should().Be("Daemon details");

        foreach (string control in new[] { ".ms-daemon-pause", ".ms-daemon-resume", ".ms-daemon-restart-high-water", ".ms-daemon-advance-high-water", ".ms-daemon-correct-progression" })
        {
            panel.QuerySelector(control).Should().NotBeNull($"'{control}' is folded into the panel");
        }

        panel.QuerySelector(".ms-daemon-explanation")!.TextContent.Should().Contain("AddAsyncDaemon", "the explanation of the state is folded with the controls");
    }

    [Fact]
    public async Task The_notices_that_change_how_to_read_the_page_stay_visible_outside_the_panel()
    {
        await using StudioComponentContext context = new StudioComponentContext(); // no capability on: every control says which option to set
        context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement panel = page.Find("details.ms-collapsible");

        foreach (string notice in new[] { ".ms-daemon-unavailable", ".ms-capability-disabled" })
        {
            IReadOnlyList<IElement> found = [.. page.FindAll(notice)];
            found.Should().NotBeEmpty($"'{notice}' is drawn");
            found.Should().OnlyContain(x => !panel.Contains(x), $"'{notice}' stays visible, outside the folded panel");
        }

        page.Find(".ms-daemon-unavailable").TextContent.Should().Contain("Start, stop and rebuild are unavailable because no async daemon is hosted");
        page.FindAll(".ms-capability-disabled").Select(static x => x.TextContent).Should().Contain(x => x.Contains("ControlDaemon", StringComparison.Ordinal));
    }

    /// <summary>A notice that changes how to read the page is not inside the folded panel, a hidden element or the About, whatever the visitor folded.</summary>
    private static void AssertStaysVisible(IRenderedComponent<Page> page, string selector)
    {
        IReadOnlyList<IElement> found = [.. page.FindAll(selector)];

        found.Should().NotBeEmpty($"'{selector}' is drawn");
        found.Should().OnlyContain(static x => x.Closest("details, [hidden], .ms-about") == null, $"'{selector}' stays visible, outside what the visitor can fold");
    }

    [Fact]
    public async Task The_write_policys_refusal_stays_visible()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.Options.WriteAuthorizationPolicy = "MartenWriter";
        context.AuthorizationService.Allow(static resource => resource.Capability is null);
        context.ProjectionData.WithProjection("DailySales").WithStudioPause();
        await context.ReadyAsync();

        AssertStaysVisible(context.Render<Page>(), ".ms-write-refusal");
    }

    [Fact]
    public async Task The_hint_on_why_the_shard_controls_are_disabled_stays_visible()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales"); // the coordinator is running: Start and Stop say to pause the daemon first
        await context.ReadyAsync();

        AssertStaysVisible(context.Render<Page>(), ".ms-shard-control-hint");
    }

    [Fact]
    public async Task A_pause_that_was_lifted_outside_the_studio_stays_visible()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithStudioPauseThatWasLifted().WithProjection("DailySales");
        await context.ReadyAsync();

        AssertStaysVisible(context.Render<Page>(), ".ms-daemon-pause-lifted");
    }

    [Fact]
    public async Task The_outcome_of_an_agent_control_the_service_refused_stays_visible()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithStudioPause().AgentControl = DaemonControlResult.Refused("pause the daemon first");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();
        page.Find(".ms-shard-start").Click();

        page.WaitForAssertion(() => page.FindAll(".ms-agent-refusal").Should().ContainSingle());
        AssertStaysVisible(page, ".ms-agent-refusal");
    }

    [Theory]
    [InlineData("no daemon here")]
    [InlineData("externally managed")]
    public async Task Where_the_studio_cannot_know_it_does_not_say_none_of_the_shards_are_paused_or_failed(string scenario)
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        _ = scenario == "no daemon here"
            ? context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales")
            : context.ProjectionData.WithExternallyManagedDaemon().WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll(".ms-daemon-status li.ms-fact").Select(static x => x.TextContent).Should().NotContain(x => x.Contains("Paused or failed shards", StringComparison.Ordinal), scenario);
        page.Find(".ms-daemon-status li.ms-fact").TextContent.Should().Contain("Hosting", "the rest of the line is there");
    }

    [Fact]
    public async Task A_cancel_the_policy_hides_leaves_one_notice_by_the_running_operation()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.Options.WriteAuthorizationPolicy = "MartenWriter";
        context.AuthorizationService.Allow(static resource => resource.Capability != nameof(StudioCapability.RebuildProjections));
        context.ProjectionData.WithProjection("DailySales").WithRunningOperation("abc123", "DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll(".ms-operation-cancel").Should().BeEmpty("a refused Cancel is not drawn");
        page.FindAll(".ms-write-refusal").Should().ContainSingle().Which.TextContent.Should().Contain("rebuild");
        AssertStaysVisible(page, ".ms-write-refusal");
        page.Find(".ms-operations .ms-write-refusal").Should().NotBeNull("the notice is in the operations section, beside what it refuses");
    }

    [Fact]
    public async Task With_no_running_operation_there_is_no_notice_about_Cancel()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.Options.WriteAuthorizationPolicy = "MartenWriter";
        context.AuthorizationService.Allow(static resource => resource.Capability != nameof(StudioCapability.RebuildProjections));
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        context.Render<Page>().FindAll(".ms-write-refusal").Should().BeEmpty();
    }

    // ---- The status line's count of paused or failed shards ----

    [Fact]
    public async Task Paused_or_failed_shards_are_counted_and_linked_to_the_first_one_in_the_table()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData
            .WithProjection("Healthy")
            .WithProjection("Stuck", sequence: 900, pauseReason: "manual")
            .WithProjection("Broken", sequence: 950, failure: "boom");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement link = page.Find(".ms-daemon-status a.ms-daemon-attention");
        link.TextContent.Trim().Should().Be("Paused or failed shards 2");

        // Worst lag first: Stuck (100 behind) is the first such row the table draws.
        string href = link.GetAttribute("href")!;
        href.Should().EndWith("#shard-Stuck-All", "the page's own address and the row's anchor, never a bare fragment (the document's base address would send that to the front page)");
        href.Should().NotStartWith("#");
        page.Find("[data-shard='Stuck:All']").GetAttribute("id").Should().Be("shard-Stuck-All");
    }

    [Fact]
    public async Task Without_a_paused_or_failed_shard_the_fact_is_text_and_not_a_link()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("Healthy");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll(".ms-daemon-attention").Should().BeEmpty();
        page.FindAll(".ms-daemon-status li.ms-fact").Select(static x => x.TextContent.Trim()).Should().Contain("Paused or failed shards none");
    }

    [Fact]
    public async Task Following_the_count_brings_the_row_into_view_itself_because_the_circuit_is_not_told_of_a_fragment()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("Stuck", sequence: 900, pauseReason: "manual");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        await page.Find("a.ms-daemon-attention").ClickAsync(new());

        page.WaitForAssertion(() => context.JSInterop.Invocations["martenStudio.scroll.intoView"]
            .Should().Contain(x => (string?) x.Arguments[0] == "shard-Stuck-All"));
    }

    [Fact]
    public async Task A_pause_the_studio_made_is_said_on_the_status_line_and_what_it_reaches_is_folded()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithStudioPause("admin").WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement panel = page.Find("details.ms-collapsible");
        IElement pausedBy = page.Find(".ms-daemon-paused-by");
        pausedBy.TextContent.Should().Contain("Paused by Data Studio");
        panel.Contains(pausedBy).Should().BeFalse("who paused it is a state, and stays visible");
        panel.Contains(page.Find(".ms-daemon-pause-effect")).Should().BeTrue("what the pause reaches is an explanation of the controls");
    }

    // ---- The rows' menu ----

    [Fact]
    public async Task Rebuild_is_an_item_of_the_rows_More_actions_menu_which_opens_the_confirmation_it_always_did()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ShellOptions.RefreshInterval = TimeSpan.FromHours(1);
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement row = page.Find("[data-projection='DailySales']");
        row.QuerySelector(".ms-projection-rebuild").Should().BeNull("the danger button is gone from the row");

        IElement button = row.QuerySelector(".ms-menu-button > button")!;
        button.TextContent.Trim().Should().Be("More actions");
        button.ClassList.Should().NotContain("ms-button-danger", "the control that opens the dialog is neutral");

        IReadOnlyList<IElement> items = [.. row.QuerySelectorAll("[role='menuitem']")];
        items.Select(static x => x.QuerySelector(".ms-menu-item-label")!.TextContent).Should().Equal("Rebuild");
        row.QuerySelector(".ms-menu-item-detail").Should().BeNull("a usable item has nothing to excuse");

        // Awaited: the sync Click() returns when the menu's handler has started, not when the page's work behind it is done.
        await page.Find("[data-projection='DailySales'] [role='menuitem']").ClickAsync(new());

        // The refresh interval is an hour, so a page that waits for its next poll to draw the dialog never does within the wait: only a page that renders for the click passes.
        page.WaitForAssertion(() => page.Find(".ms-rebuild-scope").TextContent.Should().Contain("DailySales:All"));
        context.ProjectionData.Calls.Should().Contain("Describe:DailySales", "the call the refused item's test looks for under this name");
    }

    [Fact]
    public async Task A_subscription_has_no_menu_because_it_has_nothing_to_rebuild_and_a_read_only_studio_has_none_at_all()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithSubscription("Feed");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll("[data-projection='DailySales'] .ms-menu-button").Should().ContainSingle();
        page.FindAll("[data-projection='Feed'] .ms-menu-button").Should().BeEmpty();

        await using StudioComponentContext readOnly = new StudioComponentContext().WithReadOnly();
        readOnly.ProjectionData.WithProjection("DailySales");
        await readOnly.ReadyAsync();

        readOnly.Render<Page>().FindAll(".ms-menu-button").Should().BeEmpty();
    }

    [Theory]
    [InlineData("capability", "Capabilities.RebuildProjections")]
    [InlineData("policy", "may not rebuild projections here")]
    [InlineData("no daemon", "No async daemon is hosted")]
    [InlineData("already running", "already running")]
    public async Task An_item_that_cannot_be_used_is_disabled_with_its_reason_as_its_second_line_and_chosen_it_opens_nothing(string scenario, string reason)
    {
        await using StudioComponentContext context = new();

        switch (scenario)
        {
            case "capability":
                break;

            case "policy":
                context.WithAllCapabilities();
                context.Options.WriteAuthorizationPolicy = "MartenWriter";
                context.AuthorizationService.Allow(static resource => resource.Capability != nameof(StudioCapability.RebuildProjections));
                break;

            case "no daemon":
                context.WithAllCapabilities();
                context.ProjectionData.WithNoDaemonHere();
                break;

            default:
                context.WithAllCapabilities();
                context.ProjectionData.WithRunningOperation("abc123", "DailySales");
                break;
        }

        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement item = page.Find("[data-projection='DailySales'] [role='menuitem']");
        item.GetAttribute("aria-disabled").Should().Be("true", scenario);
        item.QuerySelector(".ms-menu-item-detail")!.TextContent.Should().Contain(reason, scenario);

        item.Click();

        page.FindAll(".ms-rebuild-scope").Should().BeEmpty("a disabled item opens no dialog");
        context.ProjectionData.Calls.Should().NotContain("Describe:DailySales", "a disabled item asks the service nothing");
    }

    [Fact]
    public async Task A_usable_item_is_not_aria_disabled_and_the_menu_says_no_refusal_beside_it()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.Options.WriteAuthorizationPolicy = "MartenWriter";
        context.AuthorizationService.Allow(static _ => true);
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement item = page.Find("[data-projection='DailySales'] [role='menuitem']");
        item.HasAttribute("aria-disabled").Should().BeFalse();
        item.QuerySelector(".ms-menu-item-detail").Should().BeNull();
    }

    [Fact]
    public async Task A_refused_rebuild_is_said_once_in_the_menu_and_not_again_as_a_line_of_the_page()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.Options.WriteAuthorizationPolicy = "MartenWriter";
        context.AuthorizationService.Allow(static resource => resource.Capability != nameof(StudioCapability.RebuildProjections));
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll(".ms-write-refusal").Should().BeEmpty("the item's second line is the refusal's notice (D55), so a standing copy would show it twice");
        page.Find(".ms-menu-item-detail").TextContent.Should().Contain("may not rebuild projections here");
    }

    // ---- The main content ----

    [Fact]
    public async Task The_shard_table_is_the_one_main_content()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithOrphan("Retired:All");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement main = page.FindAll("[data-ms-main]").Should().ContainSingle().Which;
        main.TagName.Should().Be("TABLE");
        main.ClassList.Should().Contain("ms-projections-table");
        main.ParentElement!.ClassList.Should().Contain("ms-table-scroll");
    }

    // ---- Parked identities ----

    private static void Open(StudioComponentContext context, string query) =>
        context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("marten/projections/parked" + query);

    [Fact]
    public async Task The_parked_identities_header_holds_the_intro_in_its_About_and_the_narrowing_as_its_identity_line()
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-1"));
        Open(context, "?projection=DailySales&shard=All");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();

        page.WaitForAssertion(() => page.FindAll(".ms-parked-row").Should().ContainSingle(), TimeSpan.FromSeconds(5));

        page.Find(".ms-page-head h1").TextContent.Should().Be("Parked identities");
        IElement toggle = page.Find("button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:store/projections/parked");
        IElement about = page.Find("#" + toggle.GetAttribute("aria-controls"));
        about.QuerySelector(".ms-parked-intro")!.TextContent.Trim().Should().Be(MartenStoreText.Instance.ParkedIdentitiesIntro);
        page.FindAll(".ms-parked-intro").Should().ContainSingle();

        IElement identity = page.Find(".ms-page-identity");
        identity.QuerySelector(".ms-parked-subject")!.TextContent.Should().Contain("DailySales").And.Contain("shard").And.Contain("All");
        identity.QuerySelector("a")!.TextContent.Should().Be(MartenStoreText.Instance.ParkedBackToProjections);
    }

    [Fact]
    public async Task The_parked_identities_table_is_the_one_main_content_and_a_page_without_a_list_has_no_header_prose()
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.ParkedData.Rows.Add(FakeParkedIdentityDataService.Row("id-1"));
        Open(context, "?projection=DailySales");

        IRenderedComponent<ParkedPage> page = context.Render<ParkedPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-parked-row").Should().ContainSingle(), TimeSpan.FromSeconds(5));

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-parked-table");

        using StudioComponentContext unsupported = new();
        await unsupported.ReadyAsync();
        unsupported.ParkedData.Lists = false;
        Open(unsupported, "?projection=DailySales");

        IRenderedComponent<ParkedPage> bare = unsupported.Render<ParkedPage>();

        bare.FindAll(".ms-about-toggle").Should().BeEmpty("a store that lists nothing has no intro of a list that is not there");
        bare.FindAll(".ms-page-identity").Should().BeEmpty();
        bare.Find(".ms-empty-title").TextContent.Should().Be(MartenStoreText.Instance.ParkedIdentitiesUnsupported);
    }
}
