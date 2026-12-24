using AngleSharp.Dom;

using Bunit;

using DataStudio.Marten.Tests.Components;
using DataStudio.Postgres.Components.Pages.Health;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// UX3-HEALTH (D55): the Health page is a report. A header that says what was found and when, one folded row per finding as the main
/// content, the page's explanations in its About and the notes of its buttons in hints, and the notices that change how the page reads
/// still on screen.
/// </summary>
public class HealthPageAnatomyTests
{
    private static async Task<StudioComponentContext> ReadyAsync(params HealthFinding[] findings)
    {
        StudioComponentContext context = new();
        await context.ReadyAsync();
        context.Health.WithFindings(findings);
        return context;
    }

    private static IRenderedComponent<HealthPage> Render(StudioComponentContext context)
    {
        var page = context.Render<HealthPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-health-checks").Should().ContainSingle(), TimeSpan.FromSeconds(5));
        return page;
    }

    private static HealthFinding Critical => FakeHealthService.Finding("D01", HealthSeverity.Critical, "The high-water mark is pinned", HealthArea.Daemon);

    private static HealthFinding Warning(string code) => FakeHealthService.Finding(code, HealthSeverity.Warning, "Warning " + code);

    private static HealthFinding Info => FakeHealthService.Finding("K02", HealthSeverity.Info, "Extended tracking is off");

    [Fact]
    public async Task The_header_says_the_counts_by_severity_and_when_the_checks_ran_and_each_count_links_to_its_first_finding()
    {
        await using StudioComponentContext context = await ReadyAsync(Critical, Warning("K01"), Warning("K03"), Info);

        var page = Render(context);

        IElement header = page.Find(".ms-page-head");
        header.QuerySelector("h1")!.TextContent.Trim().Should().Be("Health");

        List<IElement> facts = [.. header.QuerySelectorAll(".ms-fact-line .ms-fact")];
        facts.Select(static x => x.QuerySelector(".ms-fact-value")!.TextContent + " " + x.QuerySelector(".ms-fact-label")!.TextContent)
            .Should().Equal("1 critical", "2 warnings", "1 info", "09:00 checked");

        facts[0].QuerySelector("a")!.GetAttribute("href").Should().EndWith("#finding-d01");
        facts[1].QuerySelector("a")!.GetAttribute("href").Should().EndWith("#finding-k01", "the first warning in the page's own order");
        facts[2].QuerySelector("a")!.GetAttribute("href").Should().EndWith("#finding-k02");
        facts[3].QuerySelector("a").Should().BeNull("when it was checked leads nowhere");
        facts[3].GetAttribute("title").Should().Contain("2026-10-15 09:00:00");
        facts[3].QuerySelector(".ms-time-ago").Should().NotBeNull();
    }

    [Fact]
    public async Task A_muted_finding_is_not_counted_and_with_nothing_to_report_the_header_says_none()
    {
        await using StudioComponentContext context = await ReadyAsync(Warning("K01"));

        var page = Render(context);
        await page.Find(".ms-health-mute").ClickAsync();

        page.WaitForAssertion(() => page.Find(".ms-page-head .ms-fact-line .ms-fact").TextContent.Should().Contain("0 findings"));
        page.FindAll(".ms-page-head .ms-fact-link").Should().BeEmpty("a severity with no finding links to nothing");
    }

    [Fact]
    public async Task Every_finding_is_a_folded_row_with_a_heading_and_the_list_is_the_main_content()
    {
        await using StudioComponentContext context = await ReadyAsync(Critical, Warning("K01"), Info);

        var page = Render(context);

        IElement main = page.Find("[data-ms-main]");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        main.QuerySelectorAll("details.ms-finding-row").Should().HaveCount(3);
        main.QuerySelectorAll("details.ms-finding-row[open]").Should().BeEmpty("no address named a finding, so every row is folded");

        IElement row = main.QuerySelector("#finding-k01")!;
        row.QuerySelector(":scope > summary .ms-finding-code")!.TextContent.Should().Be("K01");
        row.QuerySelector(":scope > summary h3.ms-finding-heading")!.TextContent.Should().Contain("Warning K01");
        row.QuerySelector(":scope > .ms-finding-body .ms-health-why")!.TextContent.Should().Be("Because the test says so.");
        row.QuerySelector(":scope > .ms-finding-body .ms-health-mute").Should().NotBeNull("what the card carried is in the opened row");

        page.Find(".ms-health-checks").Closest("[data-ms-main]").Should().BeNull("the status table is not the page's job");
    }

    [Fact]
    public async Task The_intro_the_cost_and_the_time_of_the_check_are_the_Abouts_word_for_word_and_nothing_else_stands()
    {
        await using StudioComponentContext context = await ReadyAsync(Warning("K01"));

        var page = Render(context);

        IElement toggle = page.Find("button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:postgres/health");

        IElement about = page.Find("#" + toggle.GetAttribute("aria-controls"));
        about.HasAttribute("hidden").Should().BeTrue("closed until asked for");
        about.QuerySelector(".ms-health-lead")!.TextContent.Should().Contain("What the advisor sees in this database").And.Contain("HealthInterval");
        about.QuerySelector(".ms-health-summary-line")!.TextContent.Should().Contain("Checked 2026-10-15 09:00:00").And.Contain("Watching for under a minute");
        about.QuerySelector(".ms-health-cost")!.TextContent.Should().Contain("Studio cost: ");

        page.FindAll(".ms-health-lead").Should().ContainSingle();
        page.FindAll(".ms-health-cost").Should().ContainSingle();
        page.FindAll(".ms-health-summary-line").Where(static x => x.Closest(".ms-about") is null)
            .Should().BeEmpty("a page-level explanation stands in the About, not above the findings");
    }

    [Fact]
    public async Task A_note_about_a_button_is_a_hint_beside_it_and_the_button_names_it()
    {
        await using StudioComponentContext context = await ReadyAsync();
        context.Health.Report = context.Health.Report with { DeeperChecksExist = true, DeeperChecksAllowed = true, DeeperMeasuredAt = context.Health.Report.MeasuredAt };

        var page = Render(context);

        IElement deeper = page.Find(".ms-health-deeper");
        deeper.GetAttribute("aria-describedby").Should().Be("ms-health-deeper-note");
        IElement control = deeper.ParentElement!;
        control.QuerySelector(".ms-hint-button")!.GetAttribute("aria-label").Should().Be("About run deeper checks");
        page.Find("#ms-health-deeper-note").TextContent.Should().Contain("Deeper checks last ran 2026-10-15 09:00:00");
        page.FindAll(".ms-health-deeper-note").Should().BeEmpty("a note that is not a notice no longer stands on the page");
    }

    [Fact]
    public async Task A_refusal_that_changes_how_the_findings_read_stays_on_the_page_as_a_line()
    {
        await using StudioComponentContext context = await ReadyAsync(Warning("K01"));
        context.Health.Report = context.Health.Report with
        {
            DeeperChecksExist = true,
            DeeperChecksAllowed = false,
            DeeperChecksRefused = "needs the store policy to allow this database as a whole",
            DeeperMeasuredAt = context.Health.Report.MeasuredAt,
            StatementChecksExist = true,
            StatementChecksAllowed = false,
            StatementChecksRefused = "needs ViewDatabaseActivity",
            WithheldCount = 2,
            WithheldReason = "needs the activity gate",
            CostWithheld = "needs the store policy",
            Cost = null,
        };

        var page = Render(context);

        IElement deeper = page.Find(".ms-health-deeper-note");
        deeper.Closest(".ms-about").Should().BeNull();
        deeper.TextContent.Should().Contain("off for you").And.Contain("Results of the last run, 2026-10-15 09:00:00");
        page.Find(".ms-health-statements-note").TextContent.Should().Contain("Its findings are not shown to you either.");
        page.Find(".ms-health-withheld").GetAttribute("role").Should().Be("status");
        page.FindAll("#ms-health-deeper-note").Should().BeEmpty("the refusal is not repeated in a hint");
    }

    [Fact]
    public async Task With_nothing_to_report_the_empty_state_is_the_main_content()
    {
        await using StudioComponentContext context = await ReadyAsync();

        var page = Render(context);

        page.Find("[data-ms-main] .ms-health-empty .ms-empty-title").TextContent.Trim().Should().Be("Nothing to report");
        page.Find(".ms-page-head .ms-fact-line").TextContent.Should().Contain("0 findings");
    }

    /// <summary>#87 in D55: one line at the top of the main content that names each critical finding and links its row, and counts nothing.</summary>
    [Fact]
    public async Task The_critical_line_is_the_first_thing_in_the_main_content_and_names_its_findings_without_counting()
    {
        await using StudioComponentContext context = await ReadyAsync(Warning("K01"), Critical, Info);

        var page = Render(context);

        IElement main = page.Find("[data-ms-main]");
        IElement line = main.Children[0];
        line.ClassList.Should().Contain("ms-health-critical-line", "it is the first element of the main content: no scrolling past the warnings");
        line.GetAttribute("aria-label").Should().Be("Critical findings");
        line.QuerySelector(".ms-health-critical-label")!.TextContent.Trim().Should().Be("Critical");
        line.QuerySelectorAll("a.ms-health-critical-link").Select(static x => x.QuerySelector("code")!.TextContent).Should().Equal("D01");
        line.QuerySelector("a")!.GetAttribute("href").Should().EndWith("#finding-d01");
        line.QuerySelectorAll("h1, h2, h3, h4").Should().BeEmpty("it is a line, not a section");
        line.TextContent.Should().NotMatchRegex(@"\d+ critical", "the header's counts say how many");
    }

    /// <summary>The status table is an optional panel (D55): closed, remembered under its key, and what it says that changes how the findings read stays a line.</summary>
    [Fact]
    public async Task The_status_table_is_a_closed_remembered_panel_and_a_check_that_could_not_run_stays_a_visible_line()
    {
        await using StudioComponentContext context = await ReadyAsync(Warning("K01"));
        context.Health.Report = context.Health.Report with
        {
            Checks =
            [
                new HealthCheckStatus("K01", "AutoCreate in Production", HealthArea.Configuration.AsInfo(), HealthCostTier.InProcess, HealthCheckOutcome.Checked, 1, null, null, null, "https://example.invalid/k01", []),
                new HealthCheckStatus("T07", "Dead rows", HealthArea.Tables.AsInfo(), HealthCostTier.Catalog, HealthCheckOutcome.Failed, 0, null, "It could not read pg_stat_user_tables.", null, "https://example.invalid/t07", []),
                new HealthCheckStatus("T08", "Bloat", HealthArea.Tables.AsInfo(), HealthCostTier.Catalog, HealthCheckOutcome.Unavailable, 0, null, "It ran out of time.", "57014", "https://example.invalid/t08", [])
                {
                    UnavailableReason = HealthUnavailableReason.TimedOut,
                },
            ],
        };

        var page = Render(context);

        IElement panel = page.Find(".ms-health-checks details.ms-collapsible");
        panel.HasAttribute("open").Should().BeFalse("closed by default");
        panel.GetAttribute("data-ms-remember").Should().Be("postgres/health/checked");
        panel.QuerySelector("summary .ms-collapsible-title")!.TextContent.Trim().Should().Be("What was checked");
        panel.QuerySelector("summary .ms-collapsible-summary")!.TextContent.Trim().Should().Be("3 checks");
        panel.QuerySelector(".ms-collapsible-body table.ms-health-check-table").Should().NotBeNull("the table is inside the folded panel");

        IElement notice = page.Find(".ms-health-checks-failed");
        notice.Closest(".ms-collapsible").Should().BeNull("the line is outside the folded panel, so it is read while the table is folded");
        notice.GetAttribute("role").Should().Be("status");
        notice.TextContent.Should().Contain("2 checks could not run: T07, T08");
    }

    [Fact]
    public async Task With_every_check_run_no_warning_line_is_drawn()
    {
        await using StudioComponentContext context = await ReadyAsync(Warning("K01"));

        var page = Render(context);

        page.FindAll(".ms-health-checks-failed").Should().BeEmpty();
    }
}
