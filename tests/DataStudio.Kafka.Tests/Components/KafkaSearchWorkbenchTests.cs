using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Tests.Index;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Scanning;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// The Search page as a workbench (D55, UX3-KAFKA): the scope and the predicate, one bar, then the result. These tests hold what each of the Workbench's zones
/// says in each state, that the six tiles are gone, that the scope folds only when a search really starts, and that a caveat is never inside a closed disclosure.
/// </summary>
public class KafkaSearchWorkbenchTests
{
    private const string Window = "&topic=orders&from=2026-11-08T11%3A00%3A00Z&to=2026-11-08T13%3A00%3A00Z";

    private const string Close = "martenStudio.disclosure.close";

    private static async Task<IRenderedComponent<KafkaSearchPage>> OpenAsync(KafkaSearchRig rig, string query = Window)
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/search?cluster=test" + query, intercepted: false);
        IRenderedComponent<KafkaSearchPage> page = rig.Studio.Context.Render<KafkaSearchPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate").Should().HaveCount(1));
        return page;
    }

    private static void Seed(KafkaSearchRig rig, int count = 3)
    {
        rig.Topic("orders");

        for (int i = 0; i < count; i++)
        {
            rig.Produce("orders", 0, i, "k" + i, "v" + i, ("correlation-id", "c-" + i));
        }
    }

    private static Task SearchAsync(IRenderedComponent<KafkaSearchPage> page) =>
        page.Find(".ms-k-search-actions button").ClickAsync(new MouseEventArgs());

    private static IElement Zone(IRenderedComponent<KafkaSearchPage> page, string zone) => page.Find(".ms-workbench-" + zone);

    private static int Folds(KafkaSearchRig rig) => rig.Studio.Context.JSInterop.Invocations.Count(x => x.Identifier == Close);

    [Fact]
    public async Task Before_a_search_the_zones_hold_the_scope_the_predicate_and_the_allowance_and_nothing_else()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        IElement input = Zone(page, "input");
        input.QuerySelector("details.ms-k-scope")!.HasAttribute("open").Should().BeTrue("the scope is rendered open, always");
        input.QuerySelector("details.ms-k-scope > summary")!.TextContent.Should().Be("orders · " + KafkaSearchText.WindowLine(new DateTimeOffset(2026, 11, 8, 11, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 8, 13, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc) + " · committed records only", "the window is said as the page words it");
        input.QuerySelectorAll("details.ms-k-scope fieldset").Should().HaveCount(2, "the topics and the window stay in the scope");
        input.QuerySelector("textarea.ms-k-predicate").Should().NotBeNull("the predicate is outside the scope: always visible");
        input.QuerySelector("details.ms-k-scope textarea").Should().BeNull();
        input.QuerySelector("details.ms-k-syntax")!.HasAttribute("open").Should().BeFalse();
        input.QuerySelector("details.ms-k-verdicts").Should().BeNull("no plan yet");

        Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal("Search");
        Zone(page, "status").TextContent.Trim().Should().StartWith("Hourly allowance left");
        Zone(page, "tools").Children.Should().BeEmpty();
        Zone(page, "result").Children.Should().BeEmpty();
        Zone(page, "result").HasAttribute("data-ms-main").Should().BeTrue("the result zone is the page's main content, marked by the Workbench and by hand nowhere");
        page.Markup.Split("data-ms-main").Length.Should().Be(2);
        page.FindAll(".ms-stat-card, .ms-stat-grid, .ms-k-result-banner, .ms-k-export-row").Should().BeEmpty();
        page.Find("h1").TextContent.Should().Be("Search");
    }

    [Fact]
    public async Task A_valid_plan_that_waits_for_its_confirmation_says_its_estimate_in_the_bar_and_does_not_fold_the_scope()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.ConfirmAboveRecords = 1);
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "header.correlation-id = 'c-1'" });
        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));
        Zone(page, "status").QuerySelector(".ms-k-estimate")!.TextContent.Should().Contain("offsets");
        Zone(page, "status").QuerySelector(".ms-k-allowance").Should().NotBeNull();
        Zone(page, "input").QuerySelector("details.ms-k-verdicts")!.TextContent.Should().Contain("orders · header.correlation-id:");
        Zone(page, "result").QuerySelectorAll("table, .ms-table-scroll").Should().BeEmpty("nothing is read before the visitor confirms");
        Folds(rig).Should().Be(0, "a start that waits for its confirmation has not started");

        await page.Find("dialog .ms-confirm-actions button:not(.ms-button-danger)").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll("dialog").Should().BeEmpty());
        Folds(rig).Should().Be(0, "a cancelled confirmation does not fold the scope either");
    }

    [Fact]
    public async Task While_a_search_runs_the_bar_says_the_six_numbers_and_the_progress_stands_first_and_open()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        await using KafkaSearchRig rig = new(wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? wire.OpenReader(options) : reader));
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll(".ms-k-live").Should().HaveCount(1));
            Zone(page, "status").QuerySelectorAll(".ms-k-live > span").Select(static x => x.FirstChild!.TextContent.Trim())
                .Should().Equal("Records read", "Bytes read", "Matches", "Undecidable", "Elapsed", "MiB/s");
            page.FindAll(".ms-stat-card").Should().BeEmpty("no tile stands on this page");
            Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal("Stop");
            Zone(page, "actions").QuerySelector("button")!.ClassList.Should().NotContain("ms-button-danger", "the control that stops is neutral (D55 rule 5)");
            Zone(page, "tools").Children.Should().BeEmpty("nothing to sort or export yet");

            IElement first = Zone(page, "result").Children[0];
            first.TagName.Should().Be("DETAILS");
            first.ClassList.Should().Contain("ms-k-progress");
            first.HasAttribute("open").Should().BeTrue("a running search with no match yet shows its progress first and open");
            Folds(rig).Should().Be(1, "the scope folds when the search really starts");
        }
        finally
        {
            reader.Unblock();
            await page.Find(".ms-k-search-actions button").ClickAsync(new MouseEventArgs());
            await click.Bounded();
        }
    }

    [Fact]
    public async Task A_finished_search_says_its_sentence_once_and_puts_the_sort_and_the_export_in_the_tools()
    {
        await using KafkaSearchRig rig = new(studio: o => o.Capabilities.ExportRecords = true);
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-status").Should().HaveCount(1));
        Zone(page, "status").TextContent.Should().Contain("Read every offset in the window: 3 records,");
        System.Text.RegularExpressions.Regex.Count(page.Markup, "Read every offset in the window", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)).Should().Be(1, "said once");
        Zone(page, "status").QuerySelector(".ms-k-allowance, .ms-k-estimate, .ms-k-live").Should().BeNull("a finished run's bar says its outcome, not the plan's");
        Zone(page, "tools").QuerySelectorAll(".ms-k-sort button").Select(static x => x.TextContent).Should().Equal("Arrival", "Time", "Topic, partition, offset");
        Zone(page, "tools").QuerySelector(".ms-k-export-menu").Should().NotBeNull();
        page.FindAll(".ms-k-status .ms-k-export-menu, [role=status] .ms-k-export-menu, [aria-live] .ms-k-export-menu").Should().BeEmpty("the export stands outside any status or live region");

        // The matches are the result zone's direct child, and the progress closes and goes last.
        IElement result = Zone(page, "result");
        IElement matches = result.Children.Single(static x => x.ClassList.Contains("ms-table-scroll"));
        matches.GetAttribute("aria-label").Should().Be("Matches");
        matches.PreviousElementSibling!.ClassList.Should().Contain("ms-k-caveats", "the caveats strip is the only thing above the matches");
        IElement last = result.Children[^1];
        last.TagName.Should().Be("DETAILS");
        last.ClassList.Should().Contain("ms-k-progress");
        last.HasAttribute("open").Should().BeFalse("a finished search's progress is closed");
        page.FindAll(".ms-stat-card").Should().BeEmpty();
        Folds(rig).Should().Be(1);
    }

    [Fact]
    public async Task The_caveats_are_in_the_dom_directly_above_the_matches_and_never_inside_a_closed_disclosure()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.MaxMatches = 2);
        rig.Cluster.CreateTopic("orders", 1, new Dictionary<string, string> { ["cleanup.policy"] = "compact" });

        for (int i = 0; i < 5; i++)
        {
            rig.Produce("orders", 0, i, "k" + i, "v" + i, ("correlation-id", "c-" + i));
        }

        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key ^= 'k'" });
        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-caveats").Should().HaveCount(1));
        IElement caveats = page.Find(".ms-k-caveats");
        caveats.TextContent.Should().Contain("What this result does not cover").And.Contain("Compacted topic");
        caveats.Closest("details").Should().BeNull("a negative is said only of what was read (D38): the list is never folded away");
        caveats.ParentElement!.ClassList.Should().Contain("ms-workbench-result", "the strip stands in the result zone");
        caveats.NextElementSibling!.ClassList.Should().Contain("ms-table-scroll", "directly above the matches");
        caveats.QuerySelectorAll("li").Should().NotBeEmpty();
    }

    [Fact]
    public async Task A_no_match_still_has_its_caveats_visible_and_no_table()
    {
        await using KafkaSearchRig rig = new();
        rig.Cluster.CreateTopic("orders", 1, new Dictionary<string, string> { ["cleanup.policy"] = "compact" });
        rig.Produce("orders", 0, 1, "k1", "v1");
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'nope'" });
        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-caveats").Should().HaveCount(1));
        page.Find(".ms-k-caveats").Closest("details").Should().BeNull();
        page.FindAll("table.ms-k-matches").Should().BeEmpty();
        Zone(page, "status").TextContent.Should().Contain("No match in the 1 record read from 1 partition.");
    }

    [Fact]
    public async Task A_refused_start_is_the_first_thing_of_the_result_zone_and_does_not_fold_the_scope()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = " });
        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll("[role=alert].ms-k-note-warning").Should().NotBeEmpty());
        IElement first = Zone(page, "result").Children[0];
        first.GetAttribute("role").Should().Be("alert");
        first.ClassList.Should().Contain("ms-k-note-warning");
        first.TextContent.Should().Be("1 error in the search text");
        Zone(page, "input").QuerySelector("[role=alert]").Should().BeNull("the refusal is the action's outcome, in the result zone");
        Folds(rig).Should().Be(0, "an invalid start does not fold the scope");
    }

    [Fact]
    public async Task A_start_the_service_refuses_does_not_fold_the_scope()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.MaxConcurrentScansPerOwner = 1);
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        // The owner's one slot is taken, so the engine refuses the start with a value.
        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        KafkaScanOwner owner = await rig.Studio.Context.Services.GetRequiredService<KafkaOwnerKey>().OwnerAsync();
        limiter.TryAcquire(owner.Key, out IDisposable? lease).Should().BeNull();

        using (lease)
        {
            await SearchAsync(page);

            page.WaitForAssertion(() => Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert"));
            Zone(page, "result").Children[0].ClassList.Should().Contain("ms-k-note-warning");
        }

        Folds(rig).Should().Be(0);
    }

    [Fact]
    public async Task A_continue_folds_the_scope_again_and_a_reopened_scope_is_the_visitors_own()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.MaxMatches = 2);
        Seed(rig, 5);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key ^= 'k'" });

        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-result-actions button").Should().NotBeEmpty());
        Folds(rig).Should().Be(1);

        await page.Find(".ms-k-result-actions button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.Find(".ms-k-status").TextContent.Should().Contain("Continued after"));
        Folds(rig).Should().Be(2, "a continue is a start");
        page.Find("details.ms-k-scope").HasAttribute("open").Should().BeTrue("Blazor never writes the scope's open state: only the browser's script folds it");
    }

    [Fact]
    public async Task The_scope_summary_follows_the_topics_the_window_and_the_options_on_the_page()
    {
        await using KafkaSearchRig rig = new(engine: o => o.UseRecordIndex(_ => new FakeRecordIndex(), nameof(FakeRecordIndex)));
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "&topic=orders");
        string Summary() => page.Find("details.ms-k-scope > summary").TextContent;

        Summary().Should().Be("orders · last 1 h · committed records only");

        await page.FindAll("label.ms-k-isolation input")[0].ChangeAsync(new ChangeEventArgs { Value = true });
        await page.FindAll("label.ms-k-ignore-index input")[0].ChangeAsync(new ChangeEventArgs { Value = true });
        Summary().Should().Be("orders · last 1 h · including uncommitted records · record index ignored");

        await page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "24 h").ClickAsync(new MouseEventArgs());
        Summary().Should().StartWith("orders · last 24 h · ");

        await page.FindAll("label.ms-k-topic-option input")[0].ChangeAsync(new ChangeEventArgs { Value = false });
        Summary().Should().StartWith("No topic selected · last 24 h");
    }
}
