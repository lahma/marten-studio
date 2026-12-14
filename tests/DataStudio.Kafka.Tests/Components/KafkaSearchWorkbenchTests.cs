using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Wire;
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

    /// <summary>Presses Stop by its text: a test that stops a run it believes is reading fails loudly when it is not (the first button of the bar would be a new search then).</summary>
    private static Task StopAsync(IRenderedComponent<KafkaSearchPage> page) =>
        page.FindAll(".ms-k-search-actions button").Single(static x => x.TextContent.Trim() == "Stop").ClickAsync(new MouseEventArgs());

    private static IElement Zone(IRenderedComponent<KafkaSearchPage> page, string zone) => page.Find(".ms-workbench-" + zone);

    /// <summary>The progress by partition's button and popover in the bar's tools zone (D55): the table is in the popover, closed until asked for.</summary>
    private static IReadOnlyList<IElement> ProgressInBar(IRenderedComponent<KafkaSearchPage> page) =>
        [.. Zone(page, "tools").QuerySelectorAll(".ms-k-progress-popover")];

    private static int Folds(KafkaSearchRig rig) => rig.Studio.Context.JSInterop.Invocations.Count(x => x.Identifier == Close);

    [Fact]
    public async Task Before_a_search_the_zones_hold_the_scope_the_predicate_and_the_allowance_and_nothing_else()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        IElement input = Zone(page, "input");
        input.QuerySelector("details.ms-k-scope")!.HasAttribute("open").Should().BeTrue("the scope is rendered open, always");
        input.QuerySelector("details.ms-k-scope > summary .ms-k-scope-label")!.TextContent.Should().Be("Scope");
        input.QuerySelector("details.ms-k-scope > summary .ms-k-scope-line")!.TextContent.Should().Be("orders · " + KafkaSearchText.WindowLine(new DateTimeOffset(2026, 11, 8, 11, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 8, 13, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc) + " · committed records only", "the window is said as the page words it");
        input.QuerySelectorAll("details.ms-k-scope fieldset").Should().HaveCount(2, "the topics and the window stay in the scope");
        input.QuerySelector("details.ms-k-scope > .ms-k-scope-body")!.ClassList.Should().Contain("ms-k-scope-grid", "UX3-POLISH-2: the window stands beside the topics");
        input.QuerySelector("details.ms-k-scope .ms-k-window")!.ClassList.Should().Contain("ms-k-window-box");
        input.QuerySelector("textarea.ms-k-predicate").Should().NotBeNull("the predicate is outside the scope: always visible");
        input.QuerySelector("details.ms-k-scope textarea").Should().BeNull();
        input.QuerySelector("details.ms-k-syntax")!.HasAttribute("open").Should().BeFalse();
        input.QuerySelector("details.ms-k-verdicts").Should().BeNull("no plan yet");

        Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal("Search");
        Zone(page, "status").TextContent.Replace(KafkaSearchText.PendingChange, string.Empty).Trim().Should().StartWith("Hourly allowance left", "the idle note's hidden place says nothing a visitor reads");
        Zone(page, "tools").Children.Should().BeEmpty();
        Zone(page, "result").Children.Should().BeEmpty();
        Zone(page, "result").HasAttribute("data-ms-main").Should().BeTrue("the result zone is the page's main content, marked by the Workbench and by hand nowhere");
        page.Markup.Split("data-ms-main").Length.Should().Be(2);
        page.FindAll(".ms-stat-card, .ms-stat-grid, .ms-k-result-banner, .ms-k-export-row").Should().BeEmpty();
        page.Find("h1").TextContent.Should().Be("Search");
        page.Find("label[for=ms-k-predicate]").ClassList.Should().Contain("ms-sr-only", "the label names the box for assistive technology and takes no line of its own");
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
            await StopAsync(page);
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

        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        Zone(page, "status").TextContent.Should().Contain("Read every offset in the window: 3 records,");
        System.Text.RegularExpressions.Regex.Count(page.Markup, "Read every offset in the window", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)).Should().Be(1, "said once");
        Zone(page, "status").QuerySelector(".ms-k-estimate").Should().BeNull("a finished run's bar says its outcome, not the plan's estimate");
        Zone(page, "status").QuerySelectorAll(".ms-k-facts > span").Select(static x => x.FirstChild!.TextContent.Trim()).Should().Equal(
            ["Elapsed", "MiB/s"], "the sentence already says the records, the bytes and the matches: the facts line adds the time and the rate only");
        Zone(page, "status").QuerySelector(".ms-k-allowance")!.TextContent.Should().StartWith("Hourly allowance left", "the allowance shows after a run too");
        Zone(page, "status").QuerySelector(".ms-k-facts")!.TextContent.Should().NotContain("Undecidable");
        Zone(page, "status").QuerySelector("[role=status] .ms-k-facts").Should().BeNull("the facts stand outside the announced sentence");
        Zone(page, "tools").QuerySelectorAll(".ms-k-sort > .ms-menu-button > button").Should().ContainSingle("the sort is one control").Which.TextContent.Trim().Should().Be("Sort: Arrival");
        Zone(page, "tools").QuerySelectorAll(".ms-k-sort button[role=menuitem] .ms-menu-item-label").Select(static x => x.TextContent).Should().Equal("Arrival", "Time", "Topic, partition, offset");
        Zone(page, "tools").QuerySelectorAll(".ms-k-sort [role=group], .ms-k-sort [aria-pressed]").Should().BeEmpty("no label and no row of three buttons");
        Zone(page, "tools").QuerySelector(".ms-k-export-menu").Should().NotBeNull();
        page.FindAll(".ms-k-status .ms-k-export-menu, [role=status] .ms-k-export-menu, [aria-live] .ms-k-export-menu").Should().BeEmpty("the export stands outside any status or live region");

        // The matches are the result zone's direct child, and the progress is a button in the bar (D55: under the matches it shortened their scroll region).
        IElement result = Zone(page, "result");
        IElement matches = result.Children.Single(static x => x.ClassList.Contains("ms-table-scroll"));
        matches.GetAttribute("aria-label").Should().Be("Matches");
        matches.PreviousElementSibling!.ClassList.Should().Contain("ms-k-caveats", "the caveats strip is the only thing above the matches");
        result.QuerySelector(".ms-k-progress, .ms-k-progress-popover").Should().BeNull("no progress stands in the result, under the matches");
        ProgressInBar(page).Should().NotBeEmpty("the progress by partition is in the bar, closed until asked for");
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
        string Summary() => page.Find("details.ms-k-scope > summary .ms-k-scope-line").TextContent;

        Summary().Should().Be("orders · last 1 h · committed records only");

        await page.FindAll("label.ms-k-isolation input")[0].ChangeAsync(new ChangeEventArgs { Value = true });
        await page.FindAll("label.ms-k-ignore-index input")[0].ChangeAsync(new ChangeEventArgs { Value = true });
        Summary().Should().Be("orders · last 1 h · including uncommitted records · record index ignored");

        await page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "24 h").ClickAsync(new MouseEventArgs());
        Summary().Should().StartWith("orders · last 24 h · ");

        await page.FindAll("label.ms-k-topic-option input")[0].ChangeAsync(new ChangeEventArgs { Value = false });
        Summary().Should().StartWith("No topic selected · last 24 h");
    }

    [Fact]
    public async Task A_match_limit_run_says_its_matches_in_the_sentence_and_the_records_and_bytes_in_the_facts()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.MaxMatches = 2);
        Seed(rig, 5);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key ^= 'k'" });

        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-facts").Should().HaveCount(1));
        Zone(page, "status").QuerySelector(".ms-k-status-stop")!.TextContent.Should().StartWith("Stopped at 2 matches");
        Zone(page, "status").QuerySelectorAll(".ms-k-facts > span").Select(static x => x.FirstChild!.TextContent.Trim()).Should().Equal(
            ["Records read", "Bytes read", "Elapsed", "MiB/s"], "a sentence that says the matches leaves them out of the facts, and says neither the records nor the bytes");
    }

    [Fact]
    public async Task The_plan_notes_stand_in_the_input_zone_while_a_plan_waits_and_never_beside_a_result_of_the_same_plan()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.ConfirmAboveRecords = 1);
        Compacted(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });

        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));

        // Before the run: every note of the plan is a line of one strip, in the input zone, under the disclosures.
        IElement strip = Zone(page, "input").QuerySelector(".ms-k-plan-notes")!;
        strip.TextContent.Should().Contain("Before you search").And.Contain("Compacted topic");
        strip.PreviousElementSibling!.ClassList.Should().Contain("ms-k-disclosures");
        strip.Closest("details").Should().BeNull("a note about the plan is visible, never folded away");
        Zone(page, "result").QuerySelector(".ms-k-plan-notes").Should().BeNull();
        Zone(page, "input").QuerySelector("details.ms-k-verdicts")!.TextContent.Should().NotContain("Compacted topic", "How this search runs keeps the verdicts only");

        // After the run of that same plan: the result's caveats say what it did, and the strip is gone.
        await page.Find("dialog .ms-confirm-actions button.ms-button-danger").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-caveats").Should().HaveCount(1));
        page.FindAll(".ms-k-plan-notes").Should().BeEmpty();
    }

    [Fact]
    public async Task A_new_plan_while_an_older_result_is_on_screen_shows_its_notes_in_the_input_zone_and_not_in_the_old_results()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.ConfirmAboveRecords = 1);
        Compacted(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));
        await page.Find("dialog .ms-confirm-actions button.ms-button-danger").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-caveats").Should().HaveCount(1));
        page.FindAll(".ms-k-plan-notes").Should().BeEmpty();

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k2'" });
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));

        Zone(page, "input").QuerySelector(".ms-k-plan-notes")!.TextContent.Should().Contain("Compacted topic");
        Zone(page, "result").QuerySelector(".ms-k-plan-notes").Should().BeNull("the notes of a plan never stand inside the result of the run before it");
        Zone(page, "result").QuerySelector(".ms-k-caveats").Should().NotBeNull("the older result keeps its own caveats");
    }

    [Fact]
    public async Task A_refused_plan_shows_its_notes_in_the_input_zone_and_its_refusal_in_the_result_zone()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.MaxConcurrentScansPerOwner = 1);
        Compacted(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });

        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        KafkaScanOwner owner = await rig.Studio.Context.Services.GetRequiredService<KafkaOwnerKey>().OwnerAsync();
        limiter.TryAcquire(owner.Key, out IDisposable? lease).Should().BeNull();

        using (lease)
        {
            await SearchAsync(page);

            page.WaitForAssertion(() => Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert"));
        }

        Zone(page, "input").QuerySelector(".ms-k-plan-notes")!.TextContent.Should().Contain("Compacted topic");
        Zone(page, "result").QuerySelector(".ms-k-plan-notes").Should().BeNull();
    }

    [Fact]
    public async Task While_a_search_runs_and_already_has_a_match_the_progress_is_last_and_closed()
    {
        ScriptedReader reader = new();
        using ManualResetEventSlim hold = new();
        int opened = 0;
        await using KafkaSearchRig rig = new(wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? wire.OpenReader(options) : reader));
        Seed(rig);
        reader.Enqueue(new WireReadOutcome.Record(ScanFixture.Rec("orders", 0, 0, 0)));
        // The reader then waits where it is, so that the run keeps reading however long the test takes (an idle reader ends the run by its stall timeout).
        reader.EnqueueAction(() => hold.Wait(TimeSpan.FromSeconds(60)));
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll("table.ms-k-matches tbody tr.ms-table-row").Should().HaveCount(1));
            IElement result = Zone(page, "result");
            result.Children[0].ClassList.Should().Contain("ms-table-scroll", "the matches lead once there is one");
            result.QuerySelector(".ms-k-progress").Should().BeNull("the progress is not a disclosure under the matches once a match is there to look at");
            ProgressInBar(page).Should().NotBeEmpty("it is a button in the bar that opens it in a popover");
            page.FindAll(".ms-k-live").Should().HaveCount(1, "the six numbers are still the bar's");
        }
        finally
        {
            try
            {
                await StopAsync(page);
            }
            finally
            {
                // The scan thread is held where it is: it is released even when pressing Stop throws, so that the run, the rig and the test end.
                hold.Set();
            }

            await click.Bounded();
        }
    }

    [Fact]
    public async Task A_run_that_ends_with_no_final_batch_says_the_search_failed_and_does_not_look_as_if_nothing_happened()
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
            Zone(page, "result").QuerySelector("[role=alert]").Should().BeNull();

            DeadBatcher.End(page.FindComponent<KafkaSearchBody>().Instance, "run", "handle");
        }
        finally
        {
            reader.Unblock();
            await click.Bounded();
        }

        page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]")!.TextContent.Should().Be(KafkaText.SearchFailed));
        Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert");
        Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal(["Search"], "a run that ended can be started again");
    }

    [Fact]
    public async Task The_summary_follows_the_window_a_topic_and_the_isolation_in_the_same_render_even_after_the_predicate_was_typed()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        rig.Topic("payments");
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "&topic=orders");
        string Summary() => page.Find("details.ms-k-scope > summary .ms-k-scope-line").TextContent;

        // The predicate's keystroke skips its own render; it must never swallow the next one.
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });
        Summary().Should().Be("orders · last 1 h · committed records only");

        await page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "6 h").ClickAsync(new MouseEventArgs());
        Summary().Should().Be("orders · last 6 h · committed records only", "a preset changes the line at once");
        page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "6 h").GetAttribute("aria-pressed").Should().Be("true");

        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = true });
        Summary().Should().Be("orders, payments · last 6 h · committed records only", "a ticked topic changes it at once, sorted by name");

        await page.Find("label.ms-k-isolation input").ChangeAsync(new ChangeEventArgs { Value = true });
        Summary().Should().Be("orders, payments · last 6 h · including uncommitted records");

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k2'" });
        await page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "24 h").ClickAsync(new MouseEventArgs());
        Summary().Should().Contain("last 24 h", "a typed keystroke followed by a click still renders the click");
    }

    [Fact]
    public async Task A_window_problem_is_drawn_under_the_scope_fold_and_outside_it()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "&topic=orders");

        await page.FindAll("input[name=ms-k-window-mode]")[1].ChangeAsync(new ChangeEventArgs());
        await page.FindAll(".ms-k-absolute input")[0].ChangeAsync(new ChangeEventArgs { Value = "2026-11-08T13:00" });
        await page.FindAll(".ms-k-absolute input")[1].ChangeAsync(new ChangeEventArgs { Value = "2026-11-08T11:00" });

        IElement alert = page.Find(".ms-workbench-input [role=alert].ms-k-note-warning");
        alert.Closest("details").Should().BeNull("a scope field's alert is read while the scope is folded");
        alert.PreviousElementSibling!.ClassList.Should().Contain("ms-k-scope", "directly under the fold");
    }

    [Fact]
    public async Task While_a_search_runs_every_note_of_its_plan_stays_visible_in_the_input_zone()
    {
        ScriptedReader reader = new();
        using ManualResetEventSlim hold = new();
        int opened = 0;
        await using KafkaSearchRig rig = new(wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? wire.OpenReader(options) : reader));
        Compacted(rig);
        reader.Enqueue(new WireReadOutcome.Record(ScanFixture.Rec("orders", 0, 0, 0, key: "k1")));
        // The reader then waits where it is, so that the run keeps reading however long the test takes (an idle reader ends the run by its stall timeout).
        reader.EnqueueAction(() => hold.Wait(TimeSpan.FromSeconds(60)));
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll("table.ms-k-matches tbody tr.ms-table-row").Should().HaveCount(1));
            page.FindAll(".ms-k-live").Should().HaveCount(1, "the search is still running");
            Zone(page, "input").QuerySelector(".ms-k-plan-notes")!.TextContent.Should().Contain("Compacted topic", "a streamed match from a compacted topic is read with the note beside it");
            Zone(page, "result").QuerySelector(".ms-k-plan-notes").Should().BeNull();
        }
        finally
        {
            try
            {
                await StopAsync(page);
            }
            finally
            {
                // The scan thread is held where it is: it is released even when pressing Stop throws, so that the run, the rig and the test end.
                hold.Set();
            }

            await click.Bounded();
        }
    }

    [Fact]
    public async Task After_a_run_the_strip_keeps_only_the_notes_no_caveat_says()
    {
        FakeRecordIndex index = new() { Answer = static (_, _) => throw new InvalidOperationException("EXC") };
        await using KafkaSearchRig rig = new(engine: o => o.UseRecordIndex(_ => index, nameof(FakeRecordIndex)));
        Compacted(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });

        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-caveats").Should().HaveCount(1));
        page.Find(".ms-k-caveats").TextContent.Should().Contain("Compacted topic");
        IElement strip = page.Find(".ms-workbench-input .ms-k-plan-notes");
        strip.TextContent.Should().Contain("The host's record index did not answer; the whole window is read.", "no caveat repeats it");
        strip.TextContent.Should().NotContain("Compacted topic", "the result's caveats say that one");
    }

    [Fact]
    public async Task A_failed_run_still_says_every_note_of_its_plan_exactly_once()
    {
        int opened = 0;
        await using KafkaSearchRig rig = new(wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? wire.OpenReader(options) : throw new InvalidOperationException("the reader cannot open")));
        Compacted(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });

        await SearchAsync(page);

        page.WaitForAssertion(() => Zone(page, "status").TextContent.Should().Contain("The search failed."));

        // The engine ends such a run with a result whose caveats carry the plan's notes; a run that ended with no result at all draws them in the strip (the state of
        // the running test above). Either way the note is on the page, once.
        string text = Zone(page, "input").TextContent + Zone(page, "result").TextContent;
        System.Text.RegularExpressions.Regex.Count(text, "Compacted topic", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)).Should().Be(1);
        Zone(page, "result").QuerySelector(".ms-k-plan-notes").Should().BeNull();
    }

    [Fact]
    public async Task The_before_you_search_strip_is_a_scroll_region_with_a_name()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.ConfirmAboveRecords = 1);
        Compacted(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));

        IElement strip = page.Find(".ms-k-plan-notes");
        strip.GetAttribute("tabindex").Should().Be("0");
        strip.GetAttribute("aria-label").Should().Be(strip.QuerySelector("h2")!.TextContent, "its own heading names it");
    }

    [Fact]
    public async Task A_keystroke_in_the_predicate_skips_its_own_render_and_never_the_next_one_that_is_not_an_event()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "&topic=orders");
        IRenderedComponent<KafkaSearchBody> body = page.FindComponent<KafkaSearchBody>();

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k9'" });
        page.Find("textarea.ms-k-predicate").GetAttribute("value").Should().NotBe("key = 'k9'", "the keystroke's own render is skipped: the browser already shows the text");

        body.Render();

        page.Find("textarea.ms-k-predicate").GetAttribute("value").Should().Be("key = 'k9'", "a render that is not an event is never swallowed");
    }

    private static void Compacted(KafkaSearchRig rig)
    {
        rig.Cluster.CreateTopic("orders", 1, new Dictionary<string, string> { ["cleanup.policy"] = "compact" });

        for (int i = 0; i < 3; i++)
        {
            rig.Produce("orders", 0, i, "k" + i, "v" + i, ("correlation-id", "c-" + i));
        }
    }

    private static IElement RunStatus(IRenderedComponent<KafkaSearchPage> page) => Zone(page, "status").QuerySelectorAll("[role=status]").Should().ContainSingle().Subject;

    [Fact]
    public async Task One_status_element_stands_in_the_bar_before_during_and_after_a_run_and_holds_only_the_sentence_of_the_state()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        await using KafkaSearchRig rig = new(wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? wire.OpenReader(options) : reader));
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        RunStatus(page).Id.Should().Be("ms-run-status");
        RunStatus(page).TextContent.Trim().Should().BeEmpty("it is in the page from the start, so that what it comes to say is announced");
        RunStatus(page).ClassList.Should().Contain("ms-k-status-quiet", "it draws nothing to see, so it takes no room");
        KafkaRunStatus statusBefore = page.FindComponent<KafkaRunStatus>().Instance;

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll(".ms-k-live").Should().HaveCount(1));
            RunStatus(page).Id.Should().Be("ms-run-status");
            RunStatus(page).TextContent.Trim().Should().Be(KafkaSearchText.StartedLine);
            RunStatus(page).QuerySelector(".ms-k-live").Should().BeNull("the numbers stand beside the status element, so that they are not announced four times a second");
            Zone(page, "status").QuerySelector(".ms-k-live")!.ParentElement!.ClassList.Should().Contain("ms-workbench-status");
            RunStatus(page).ClassList.Should().Contain("ms-k-status-quiet", "a line only a screen reader reads takes no room either");
            page.FindComponent<KafkaRunStatus>().Instance.Should().BeSameAs(statusBefore, "the status stays one component while the run reads");
        }
        finally
        {
            reader.Unblock();
            await StopAsync(page);
            await click.Bounded();
        }

        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        RunStatus(page).Id.Should().Be("ms-run-status");
        RunStatus(page).TextContent.Trim().Should().Be(RunStatus(page).QuerySelector(".ms-k-status-stop")!.TextContent.Trim(), "only the sentence of the state");
        RunStatus(page).QuerySelector(".ms-k-facts, .ms-k-allowance").Should().BeNull("the facts and the allowance stand outside it");
        Zone(page, "status").QuerySelector(".ms-k-allowance").Should().NotBeNull();
        RunStatus(page).ClassList.Should().NotContain("ms-k-status-quiet", "it draws a sentence to see");
        page.FindComponent<KafkaRunStatus>().Instance.Should().BeSameAs(statusBefore, "the same component object before the run, while it reads and after it ended");
    }

    [Fact]
    public async Task Whitespace_at_the_ends_of_the_search_text_is_no_change_and_the_rows_of_a_run_that_failed_get_the_line_too()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        await using KafkaSearchRig rig = new(wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? wire.OpenReader(options) : reader));
        Seed(rig);
        rig.Topic("payments");
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll(".ms-k-live").Should().HaveCount(1));
            DeadBatcher.End(page.FindComponent<KafkaSearchBody>().Instance, "run", "handle");
        }
        finally
        {
            reader.Unblock();
            await click.Bounded();
        }

        page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]")!.TextContent.Should().Be(KafkaText.SearchFailed));
        Pending(page).Should().BeNull("the form is what the failed run was started with");

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "  key = 'k1'\n " });
        Pending(page).Should().BeNull("whitespace at the ends alone is no change");

        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = true });
        Pending(page).Should().NotBeNull("the output of a run that failed is the earlier search's too, although it has no result");
    }

    private static IElement? Pending(IRenderedComponent<KafkaSearchPage> page) => Zone(page, "status").QuerySelector(".ms-k-pending[role=note]");

    /// <summary>The note's reserved place while the form is what the result was read with: drawn, hidden and not exposed to assistive technology.</summary>
    private static IElement? NotePlace(IRenderedComponent<KafkaSearchPage> page) => Zone(page, "status").QuerySelector(".ms-k-pending.ms-k-pending-idle");

    [Fact]
    public async Task A_result_whose_scope_or_search_text_was_changed_says_it_is_of_the_earlier_search_first_in_the_result_and_not_before_a_first_run()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        rig.Topic("payments");
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });
        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = true });
        Pending(page).Should().BeNull("nothing was searched yet, so nothing is earlier");

        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = false });
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        Pending(page).Should().BeNull("the form is what the run was read with");
        IElement place = NotePlace(page)!;
        place.GetAttribute("aria-hidden").Should().Be("true", "the reserved place is not exposed to assistive technology");
        place.HasAttribute("role").Should().BeFalse();
        IElement cell = place.ParentElement!;
        cell.ClassList.Should().Contain("ms-k-aside", "the note shares one cell with the allowance line, so it reserves nothing of its own");
        place.NextElementSibling!.ClassList.Should().Contain("ms-k-allowance").And.NotContain("ms-k-allowance-idle", "the allowance shows while the form is what the result was read with");
        place.NextElementSibling.HasAttribute("aria-hidden").Should().BeFalse();
        Zone(page, "status").Children.ToList().IndexOf(cell).Should().BeGreaterThan(Zone(page, "status").Children.ToList().IndexOf(RunStatus(page)), "the cell stands after the status element");

        // A topic ticked.
        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = true });
        IElement line = Pending(page)!;
        line.TextContent.Should().Be(KafkaSearchText.PendingChange);
        line.Closest("details").Should().BeNull("outside every disclosure");
        line.GetAttribute("role").Should().Be("note");
        line.Closest("[role=status]").Should().BeNull("the note is not in the status element, so it is not announced as a status");
        line.Closest("[aria-live]").Should().BeNull("it appears and goes with the visitor's own typing and is not a live region");
        IElement shownCell = line.ParentElement!;
        shownCell.ClassList.Should().Contain("ms-k-aside");
        line.NextElementSibling!.ClassList.Should().Contain("ms-k-allowance").And.Contain("ms-k-allowance-idle", "while the note shows the allowance is hidden, in the same cell");
        line.NextElementSibling.GetAttribute("aria-hidden").Should().Be("true", "and not exposed to assistive technology");
        Zone(page, "status").Children.ToList().IndexOf(shownCell).Should().BeGreaterThan(Zone(page, "status").Children.ToList().IndexOf(RunStatus(page)), "the cell stands after the status element, never inside it");
        Zone(page, "result").QuerySelector(".ms-k-pending").Should().BeNull("nothing of it is in the result zone, where it would move every row");

        // Put back, it goes.
        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = false });
        Pending(page).Should().BeNull();

        // The text edited.
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k2'" });
        Pending(page).Should().NotBeNull("an edited predicate is a change, drawn although a keystroke renders nothing else");
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k1'" });
        Pending(page).Should().BeNull("the text put back");

        // Another window: the address gave an absolute one, and the relative choice is another.
        await page.FindAll("input[name=ms-k-window-mode]")[0].ChangeAsync(new ChangeEventArgs { Value = true });
        Pending(page).Should().NotBeNull();
        await page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "6 h").ClickAsync(new MouseEventArgs());
        Pending(page).Should().NotBeNull();

        // A new run clears it.
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        Pending(page).Should().BeNull("the result on screen is the form's own again");
    }

    [Fact]
    public async Task A_refusal_stands_first_in_the_result_and_the_pending_note_stays_in_the_bar()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        rig.Topic("payments");
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = true });
        Pending(page).Should().NotBeNull();

        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        KafkaScanOwner owner = await rig.Studio.Context.Services.GetRequiredService<KafkaOwnerKey>().OwnerAsync();
        limiter.TryAcquire(owner.Key, out IDisposable? lease).Should().BeNull();

        using (lease)
        {
            await SearchAsync(page);
            page.WaitForAssertion(() => Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert"));
        }

        Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert", "the refusal of the visitor's own action is the newest outcome and stands first");
        Zone(page, "result").QuerySelector(".ms-k-pending").Should().BeNull();
        Pending(page).Should().NotBeNull("the form still differs from the result on screen");
    }

    [Fact]
    public async Task A_run_that_failed_before_its_first_batch_has_nothing_on_screen_for_the_pending_change_line_to_stand_over()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        await using KafkaSearchRig rig = new(wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? wire.OpenReader(options) : reader));
        Seed(rig);
        rig.Topic("payments");
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal("Stop"));
            DeadBatcher.End(page.FindComponent<KafkaSearchBody>().Instance, "run", "handle");
        }
        finally
        {
            reader.Unblock();
            await click.Bounded();
        }

        page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]")!.TextContent.Should().Be(KafkaText.SearchFailed));

        // Nothing of the run is on screen when it failed before a first batch: no rows, no result and no progress.
        page.FindAll("table.ms-k-matches, details.ms-k-progress").Should().BeEmpty();
        await page.FindAll("label.ms-k-topic-option").Single(static x => x.TextContent.Trim() == "payments").QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = true });
        Pending(page).Should().BeNull("the line would stand over only the refusal");
    }

    // ---- UX3-CHROME 5: nothing stands under the matches' scroll region

    [Fact]
    public async Task The_progress_by_partition_is_a_button_in_the_bar_whose_popover_holds_the_table_and_nothing_stands_under_the_matches()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        IElement tools = Zone(page, "tools");
        IElement button = tools.QuerySelector("button[popovertarget]")!;
        button.TextContent.Trim().Should().Be("Progress by partition");
        IElement popover = tools.QuerySelector(".ms-k-progress-popover")!;
        popover.GetAttribute("id").Should().Be(button.GetAttribute("popovertarget"));
        popover.HasAttribute("popover").Should().BeTrue("the platform's popover: light dismissal and Escape");
        popover.QuerySelector("[role=region][aria-label='Progress by partition'] tbody tr").Should().NotBeNull("the table is the same table");
        button.GetAttribute("style").Should().Contain("anchor-name: --" + button.GetAttribute("id"));
        popover.GetAttribute("style").Should().Contain("position-anchor: --" + button.GetAttribute("id"));

        IElement result = Zone(page, "result");
        result.Children[^1].ClassList.Should().NotContain("ms-k-progress", "nothing follows the matches' scroll region that could shorten it");
        result.QuerySelector("details.ms-k-progress").Should().BeNull();
    }

    [Fact]
    public async Task The_apache_disclaimer_is_the_pages_About_once_the_body_is_drawn_and_the_frame_does_not_say_it_again()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig);

        IElement toggle = page.Find("button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:kafka/search");
        IElement about = page.Find("#" + toggle.GetAttribute("aria-controls"));
        about.HasAttribute("hidden").Should().BeTrue();
        about.QuerySelectorAll("p").Select(static x => x.TextContent.Trim()).Should().Equal(
            [KafkaText.SearchLead, KafkaText.Trademark], "a one-sentence lead on what the page does, then the line the frame drew under the page, moved word for word");
        page.FindAll(".ms-k-trademark").Should().BeEmpty("it would stand under the result's scroll region and shorten it");
    }
}
