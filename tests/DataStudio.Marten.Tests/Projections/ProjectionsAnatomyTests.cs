using AngleSharp.Dom;

using Bunit;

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
        said[2].Should().Be("Paused shards none");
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

        items[0].Click();

        page.WaitForAssertion(() => page.Find(".ms-rebuild-dialog, dialog").TextContent.Should().Contain("DailySales"));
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

    [Fact]
    public async Task An_item_that_cannot_be_used_is_drawn_with_its_reason_and_chosen_it_opens_nothing()
    {
        await using StudioComponentContext context = new StudioComponentContext(); // RebuildProjections is off
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement item = page.Find("[data-projection='DailySales'] [role='menuitem']");
        item.QuerySelector(".ms-menu-item-detail")!.TextContent.Should().Contain("Capabilities.RebuildProjections", "the option a host would set (D4)");

        item.Click();

        page.FindAll("dialog[open], .ms-modal-open").Should().BeEmpty();
        context.ProjectionData.Calls.Should().NotContain("DescribeRebuild", "a refused item asks the service nothing");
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
