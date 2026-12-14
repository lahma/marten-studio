using System.Text.RegularExpressions;

using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Scanning;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// The Related records page as a workbench (D55, UX3-KAFKA 3/3): the keys and the scope, one bar, then the lanes and the matches. These tests hold what each zone says in
/// each state, that the five tiles are gone, that the scope folds only when a search really starts, that the lead is the header's About and the record the identity
/// line, and that a caveat and a missing topic are never inside a closed disclosure.
/// </summary>
public class KafkaRelatedWorkbenchTests
{
    private const string Window = "&from=2026-11-08T11%3A00%3A00Z&to=2026-11-08T13%3A00%3A00Z";

    private const string Close = "martenStudio.disclosure.close";

    private static Action<KafkaEngineOptions> Declare => o =>
    {
        o.Topic("orders.in", _ => { });
        o.Topic("orders.out", _ => { });
    };

    private static void Seed(KafkaSearchRig rig, bool compacted = false)
    {
        foreach (string topic in new[] { "orders.in", "orders.out" })
        {
            if (compacted)
            {
                rig.Cluster.CreateTopic(topic, 1, new Dictionary<string, string> { ["cleanup.policy"] = "compact" });
            }
            else
            {
                rig.Topic(topic);
            }
        }

        rig.Produce("orders.in", 0, 10, "k", "v", ("correlation-id", "c-1"), ("id", "m-1"));
        rig.Produce("orders.out", 0, 20, "k", "v", ("correlation-id", "c-1"), ("conversation-id", "m-1"));
        rig.Produce("orders.out", 0, 30, "k", "v", ("correlation-id", "c-2"));
    }

    private static async Task<IRenderedComponent<KafkaRelatedPage>> OpenAsync(KafkaSearchRig rig, string query = "&topic=orders.in&partition=0&offset=0" + Window, string fragment = "")
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/related?cluster=test" + query + fragment, intercepted: false);
        IRenderedComponent<KafkaRelatedPage> page = rig.Studio.Context.Render<KafkaRelatedPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-k-keys, .ms-empty, .ms-k-note").Should().NotBeEmpty());
        return page;
    }

    private static Task SearchAsync(IRenderedComponent<KafkaRelatedPage> page) =>
        page.Find(".ms-k-search-actions button").ClickAsync(new MouseEventArgs());

    /// <summary>Presses Stop by its text: a test that stops a run it believes is reading fails loudly when it is not (the first button of the bar would be a new search then).</summary>
    private static Task StopAsync(IRenderedComponent<KafkaRelatedPage> page) =>
        page.FindAll(".ms-k-search-actions button").Single(static x => x.TextContent.Trim() == "Stop").ClickAsync(new MouseEventArgs());

    private static IElement Zone(IRenderedComponent<KafkaRelatedPage> page, string zone) => page.Find(".ms-workbench-" + zone);

    /// <summary>The progress by partition's popover in the bar's tools zone (D55): the table is in it, closed until asked for.</summary>
    private static IReadOnlyList<IElement> ProgressInBar(IRenderedComponent<KafkaRelatedPage> page) =>
        [.. Zone(page, "tools").QuerySelectorAll(".ms-k-progress-popover")];

    private static int Folds(KafkaSearchRig rig) => rig.Studio.Context.JSInterop.Invocations.Count(x => x.Identifier == Close);

    [Fact]
    public async Task Before_a_search_the_zones_hold_the_keys_the_scope_the_lanes_and_the_allowance_and_nothing_else()
    {
        await using KafkaSearchRig rig = new(engine: Declare);
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0");
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));

        IElement input = Zone(page, "input");
        input.QuerySelector("section.ms-k-keys h2")!.TextContent.Should().Be("Keys");
        input.QuerySelector(".ms-k-keys")!.TextContent.Should().Contain("correlation").And.Contain("c-1");
        input.QuerySelector("section.ms-k-keys")!.PreviousElementSibling.Should().BeNull("the keys are the input's first line");
        input.QuerySelector("details.ms-k-scope")!.HasAttribute("open").Should().BeTrue("the scope is rendered open, always");
        input.QuerySelector("details.ms-k-scope > summary .ms-k-scope-label")!.TextContent.Should().Be("Scope");
        input.QuerySelector("details.ms-k-scope > summary .ms-k-scope-line")!.TextContent.Should().Be("orders.in, orders.out · ±30 min around the record · committed records only");
        input.QuerySelector("details.ms-k-scope .ms-k-presets").Should().NotBeNull("the window stays in the scope");
        input.QuerySelector("details.ms-k-scope .ms-k-keys").Should().BeNull("the keys stand outside the fold");
        input.QuerySelector(".ms-k-plan-notes").Should().BeNull("no plan, no missing topic: nothing to say");

        Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal("Search related records");
        Zone(page, "status").TextContent.Replace(KafkaSearchText.PendingChange, string.Empty).Trim().Should().StartWith("Hourly allowance left", "the idle note's hidden place says nothing a visitor reads");
        Zone(page, "tools").Children.Should().BeEmpty("the page has neither a sort nor an export");

        IElement result = Zone(page, "result");
        result.HasAttribute("data-ms-main").Should().BeTrue("the result zone is the page's main content, marked by the Workbench and by hand nowhere");
        page.Markup.Split("data-ms-main").Length.Should().Be(2);
        result.QuerySelector("details.ms-k-lanes-fold > .ms-k-lanes-section ul.ms-k-lanes")!.QuerySelectorAll("li.ms-k-lane").Should().HaveCount(2, "the lanes are folded below, closed");
        result.QuerySelector("details.ms-k-lanes-fold")!.HasAttribute("open").Should().BeFalse();
        result.QuerySelector("details.ms-k-lanes-fold > summary")!.TextContent.Should().Be("2 topics to search");
        result.QuerySelector(".ms-k-strip-lane").Should().BeNull("a topic with no record is no row of the timeline");
        result.QuerySelector(".ms-k-strip-summary")!.TextContent.Should().Be(KafkaRelatedView.NotSearchedYet, "the summary line stays when there is no row");
        result.QuerySelector("table").Should().BeNull("nothing is searched until the button");
        page.FindAll(".ms-stat-card, .ms-stat-grid, .ms-k-result-banner").Should().BeEmpty();
        page.Find("h1").TextContent.Should().Be("Related records");
    }

    [Fact]
    public async Task The_lead_is_the_headers_About_closed_and_the_record_is_the_identity_line()
    {
        await using KafkaSearchRig rig = new(engine: Declare);
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);

        IElement toggle = page.Find("button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:kafka/related");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        IElement about = page.Find("#" + toggle.GetAttribute("aria-controls"));
        about.HasAttribute("hidden").Should().BeTrue("the About is rendered closed");
        about.QuerySelector(".ms-k-related-lead")!.TextContent.Trim().Should().Be(KafkaText.RelatedLead, "the lead is moved word for word");
        about.TextContent.Trim().Should().EndWith(KafkaText.Trademark, "the Apache disclaimer is the About's last line: a line under the result's scroll region shortened it (D55)");
        page.FindAll(".ms-k-trademark").Should().BeEmpty("the frame leaves the line to the About once the body is drawn");
        page.FindAll(".ms-k-related-lead").Should().ContainSingle().Which.Closest(".ms-about").Should().NotBeNull();

        IElement identity = page.Find(".ms-page-identity");
        identity.TextContent.Should().Contain("Around orders.in · partition 0 · offset 0");
        identity.QuerySelector("a")!.GetAttribute("href").Should().Contain("kafka/record").And.Contain("topic=orders.in");
        identity.Closest(".ms-workbench").Should().BeNull();
        page.Find(".ms-page-header").NextElementSibling!.ClassList.Should().Contain("ms-page-identity", "the identity line is the header's second line");
        page.Find(".ms-page").ClassList.Should().Contain("ms-k-workbench-page");
    }

    [Fact]
    public async Task A_page_around_a_value_has_no_identity_line()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Topic("orders.in", t => t.Correlation(c => c.Key().Document("Order"))));
        rig.Topic("orders.in");
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "", "#link=document&type=Order&v=ORD-1");

        page.WaitForAssertion(() => page.Find(".ms-k-keys").TextContent.Should().Contain("ORD-1"));
        page.FindAll(".ms-page-identity").Should().BeEmpty("there is no record to be around");
        page.Find("button.ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:kafka/related");
    }

    [Fact]
    public async Task A_record_with_no_timestamp_says_so_in_a_line_under_the_identity()
    {
        await using KafkaSearchRig rig = new();
        rig.Topic("orders.in");
        rig.Cluster.Produce("orders.in", 0, System.Text.Encoding.UTF8.GetBytes("k"), System.Text.Encoding.UTF8.GetBytes("v"), [new DataStudio.Kafka.Core.Wire.WireHeader("correlation-id", System.Text.Encoding.UTF8.GetBytes("c-1"))], -1);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0");

        page.WaitForAssertion(() => page.FindAll(".ms-k-note").Should().NotBeEmpty());
        IElement note = page.FindAll(".ms-k-note").Single(static x => x.TextContent == KafkaText.RelatedAnchorNoTimestamp);
        note.Closest("details").Should().BeNull("it changes what the window means: always visible");
        note.Closest(".ms-workbench").Should().BeNull();
        page.Find(".ms-page-identity").TextContent.Should().Contain(KafkaText.TimestampNotAvailable);
    }

    [Fact]
    public async Task The_scope_summary_follows_the_topics_the_window_and_the_options_on_the_page()
    {
        await using KafkaSearchRig rig = new(engine: Declare);
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0");
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));
        string Summary() => page.Find("details.ms-k-scope > summary .ms-k-scope-line").TextContent;

        Summary().Should().Be("orders.in, orders.out · ±30 min around the record · committed records only");

        await page.Find("label.ms-k-isolation input").ChangeAsync(new ChangeEventArgs { Value = true });
        await page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "±2 h").ClickAsync(new MouseEventArgs());
        Summary().Should().Be("orders.in, orders.out · ±2 h around the record · including uncommitted records");

        await page.FindAll(".ms-k-related-topics input[type=checkbox]")[0].ChangeAsync(new ChangeEventArgs { Value = false });
        page.WaitForAssertion(() => Summary().Should().StartWith("orders.out · ±2 h"));

        await using KafkaSearchRig windowed = new(engine: Declare);
        Seed(windowed);
        IRenderedComponent<KafkaRelatedPage> custom = await OpenAsync(windowed);
        custom.Find("details.ms-k-scope > summary .ms-k-scope-line").TextContent.Should().Contain("11:00Z–13:00Z", "a window the address names is said as the page words a window");
    }

    [Fact]
    public async Task A_plan_that_waits_for_its_confirmation_says_its_estimate_and_its_notes_in_the_input_and_does_not_fold_the_scope()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            Declare(o);
            o.Topic("orders.gone", _ => { });
            o.Limits.ConfirmAboveRecords = 1;
        });
        Seed(rig, compacted: true);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);

        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));

        Zone(page, "status").QuerySelector(".ms-k-estimate")!.TextContent.Should().Contain("offsets");
        IElement strip = Zone(page, "input").QuerySelector(".ms-k-plan-notes")!;
        strip.TextContent.Should().Contain("Before you search").And.Contain("Compacted topic");
        strip.QuerySelector(".ms-k-not-found li")!.TextContent.Should().Be("Not found: topic orders.gone", "the missing topic is a line of the strip, never hidden");
        strip.Closest("details").Should().BeNull("a note about the plan is visible, never folded away");
        Zone(page, "result").QuerySelector(".ms-k-plan-notes").Should().BeNull();
        Zone(page, "result").QuerySelector("table").Should().BeNull("nothing is read before the visitor confirms");
        Folds(rig).Should().Be(0, "a start that waits for its confirmation has not started");

        await page.Find("dialog .ms-confirm-actions button:not(.ms-button-danger)").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll("dialog").Should().BeEmpty());
        Folds(rig).Should().Be(0, "a cancelled confirmation does not fold the scope either");
    }

    [Fact]
    public async Task While_a_search_runs_the_bar_says_the_five_numbers_and_the_progress_stands_first_and_open()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        bool armed = false;
        await using KafkaSearchRig rig = new(
            engine: o => o.Topic("orders.in", _ => { }),
            wrap: wire => new ScriptedWire(wire, options => armed && Interlocked.Increment(ref opened) > 1 ? reader : wire.OpenReader(options)));
        rig.Topic("orders.in");
        rig.Produce("orders.in", 0, 10, "k", "v", ("correlation-id", "c-1"));
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(1));
        armed = true;

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll(".ms-k-live").Should().HaveCount(1));
            Zone(page, "status").QuerySelectorAll(".ms-k-live > span").Select(static x => x.FirstChild!.TextContent.Trim())
                .Should().Equal("Records read", "Bytes read", "Matches", "Undecidable", "Elapsed");
            page.FindAll(".ms-stat-card, .ms-stat-grid").Should().BeEmpty("no tile stands on this page");
            Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal("Stop");
            Zone(page, "actions").QuerySelector("button")!.ClassList.Should().NotContain("ms-button-danger", "the control that stops is neutral (D55 rule 5)");
            Zone(page, "tools").Children.Should().BeEmpty();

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
    public async Task A_finished_search_says_its_sentence_once_and_puts_the_lanes_then_the_matches_in_the_result()
    {
        await using KafkaSearchRig rig = new(engine: Declare);
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);

        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        Zone(page, "status").TextContent.Should().Contain("Read every offset in the window: 3 records,");
        Regex.Count(page.Markup, "Read every offset in the window", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().Be(1, "said once");
        Zone(page, "status").QuerySelector(".ms-k-estimate").Should().BeNull("a finished run's bar says its outcome, not the plan's estimate");
        Zone(page, "status").QuerySelectorAll(".ms-k-facts > span").Select(static x => x.FirstChild!.TextContent.Trim()).Should().Equal(
            ["Elapsed"], "the sentence already says the records, the bytes and the matches: the facts line adds the time only");
        Zone(page, "status").QuerySelector("[role=status] .ms-k-facts").Should().BeNull("the facts stand outside the announced sentence");
        Zone(page, "status").QuerySelector(".ms-k-allowance")!.TextContent.Should().StartWith("Hourly allowance left", "the allowance shows after a run too");
        Zone(page, "actions").QuerySelector(".ms-k-result-actions").Should().BeNull("a completed search has nothing to continue");
        Zone(page, "tools").Children.Select(static x => x.TagName).Should().Equal(["BUTTON", "DIV"], "the progress by partition is a button and its popover in the bar (D55)");
        ProgressInBar(page).Should().ContainSingle().Which.QuerySelectorAll("tbody tr").Should().NotBeEmpty();
        page.FindAll(".ms-stat-card").Should().BeEmpty();

        IElement result = Zone(page, "result");
        IElement matches = result.Children.Single(static x => x.ClassList.Contains("ms-table-scroll") && x.GetAttribute("aria-label") == "Related records");
        result.Children.Select(static x => x.ClassList.Contains("ms-k-caveats") ? "caveats" : x.ClassList.Contains("ms-k-strip") ? "strip" : x.ClassList.Contains("ms-table-scroll") ? "matches" : x.ClassList.Contains("ms-k-lanes-fold") ? "topics" : x.ClassList.Contains("ms-k-duplicates") ? "duplicates" : x.TagName)
            .Should().Equal(["caveats", "strip", "matches", "topics"], "the caveats, the timeline with its summary, the matches, then the folded topics: the progress is in the bar");
        matches.PreviousElementSibling!.ClassList.Should().Contain("ms-k-strip", "the matches follow the timeline");
        IElement fold = matches.NextElementSibling!;
        fold.ClassList.Should().Contain("ms-k-lanes-fold");
        fold.HasAttribute("open").Should().BeFalse("the topics are folded");
        fold.QuerySelector(":scope > summary")!.TextContent.Should().Be("2 topics searched, 1 with related records", "the record the page is around is not one of its related records: orders.in holds only that record");
        fold.QuerySelector(":scope > .ms-k-lanes-section > h2")!.TextContent.Should().Be("Topics", "the heading goes into the fold with the lanes");
        fold.QuerySelectorAll("li.ms-k-lane").Should().HaveCount(2);
        result.QuerySelector(".ms-k-strip-lanes")!.QuerySelectorAll(".ms-k-strip-lane").Should().HaveCount(2, "a row for each topic that has a record");
        Folds(rig).Should().Be(1);
    }

    [Fact]
    public async Task A_match_limit_run_has_its_caveats_visible_above_the_lanes_and_its_continue_in_the_bar()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            Declare(o);
            o.Limits.MaxMatches = 1;
        });
        Seed(rig, compacted: true);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);

        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-result-actions button").Should().ContainSingle());
        IElement caveats = page.Find(".ms-k-caveats");
        caveats.TextContent.Should().Contain("What this result does not cover").And.Contain("Compacted topic");
        caveats.Closest("details").Should().BeNull("a negative is said only of what was read (D38): the list is never folded away");
        caveats.ParentElement!.ClassList.Should().Contain("ms-workbench-result", "the strip stands in the result zone");
        Zone(page, "result").Children[0].ClassList.Should().Contain("ms-k-caveats", "the caveats are the first thing of the result, above the lanes and the matches");
        Zone(page, "status").QuerySelector(".ms-k-status-stop")!.TextContent.Should().StartWith("Stopped at 1 match");
        Zone(page, "input").QuerySelector(".ms-k-plan-notes").Should().BeNull("what the caveats say is not said twice: the plan's own notes are the same sentence");

        // A partial read is never only inside the fold: the summary, which is outside it, says how many topics were not read to their end.
        IElement summary = Zone(page, "result").QuerySelector("details.ms-k-lanes-fold > summary")!;
        summary.TextContent.Should().MatchRegex(@"^2 topics searched, \d+ with related records, [12] not read to (its|their) end$");
        summary.ClassList.Should().Contain("ms-k-lanes-partial");
        summary.Closest("details")!.HasAttribute("open").Should().BeFalse("the fold is closed and the summary says so anyway");

        await page.Find(".ms-k-result-actions button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.Find(".ms-k-status").TextContent.Should().Contain("Continued after"));
        Folds(rig).Should().Be(2, "a continue is a start");
        page.Find("details.ms-k-scope").HasAttribute("open").Should().BeTrue("Blazor never writes the scope's open state: only the browser's script folds it");
    }

    [Fact]
    public async Task A_missing_topic_stays_a_line_of_the_strip_after_the_run_and_is_said_once()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            Declare(o);
            o.Topic("orders.gone", _ => { });
        });
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);

        await SearchAsync(page);

        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        IElement line = Zone(page, "input").QuerySelectorAll(".ms-k-plan-notes .ms-k-not-found li").Should().ContainSingle().Subject;
        line.TextContent.Should().Be("Not found: topic orders.gone");
        line.Closest("details").Should().BeNull();
        Zone(page, "result").TextContent.Should().NotContain("Not found: topic", "it is not said again in the result");
        Regex.Count(page.Markup, "Not found", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().Be(1);
    }

    [Fact]
    public async Task A_refusal_is_the_first_thing_of_the_result_zone_and_does_not_fold_the_scope()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            Declare(o);
            o.Limits.MaxConcurrentScansPerOwner = 1;
        });
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));

        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        KafkaScanOwner owner = await rig.Studio.Context.Services.GetRequiredService<KafkaOwnerKey>().OwnerAsync();
        limiter.TryAcquire(owner.Key, out IDisposable? lease).Should().BeNull();

        using (lease)
        {
            await SearchAsync(page);

            page.WaitForAssertion(() => Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert"));
            Zone(page, "result").Children[0].ClassList.Should().Contain("ms-k-note-warning");
            Zone(page, "input").QuerySelector("[role=alert]").Should().BeNull("the refusal is the action's outcome, in the result zone");
        }

        Folds(rig).Should().Be(0);
    }

    [Fact]
    public async Task With_no_key_there_is_no_workbench_only_the_keys_heading_and_its_empty_state()
    {
        await using KafkaSearchRig rig = new(engine: Declare);
        Seed(rig);
        rig.Produce("orders.in", 0, 40, "k", "v");
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=1" + Window);

        page.Find(".ms-k-keys h2").TextContent.Should().Be("Keys");
        page.Find(".ms-k-keys").TextContent.Should().Contain(KafkaText.RelatedNoKeys);
        page.FindAll(".ms-workbench, .ms-k-scope, .ms-k-search-actions").Should().BeEmpty("there is nothing to run");
    }

    private static IElement Box(IRenderedComponent<KafkaRelatedPage> page, string topic) =>
        page.FindAll("label.ms-k-topic-option").Single(x => x.QuerySelector("span")!.TextContent == topic).QuerySelector("input")!;

    private static string[] Lanes(IRenderedComponent<KafkaRelatedPage> page) =>
        [.. page.FindAll(".ms-k-lane-head strong").Select(static x => x.TextContent.Trim()).Order(StringComparer.Ordinal)];

    private static Action<KafkaEngineOptions> DeclareThree => o =>
    {
        Declare(o);
        o.Topic("orders.audit", _ => { });
    };

    private static void SeedThree(KafkaSearchRig rig)
    {
        Seed(rig);
        rig.Topic("orders.audit");
    }

    private static string? MoreTopicsLine(IRenderedComponent<KafkaRelatedPage> page) =>
        page.FindAll(".ms-k-note").FirstOrDefault(static x => x.TextContent.Contains("not searched; choose the topics to search.", StringComparison.Ordinal))?.TextContent;

    [Fact]
    public async Task After_a_run_a_topic_the_visitor_ticks_is_not_a_lane_and_is_never_said_to_have_been_read()
    {
        await using KafkaSearchRig rig = new(engine: DeclareThree);
        SeedThree(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0&topics=orders.in,orders.out" + Window);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));

        await Box(page, "orders.audit").ChangeAsync(new ChangeEventArgs { Value = true });

        page.WaitForAssertion(() => Box(page, "orders.audit").HasAttribute("checked").Should().BeTrue());
        Lanes(page).Should().Equal("orders.in", "orders.out");
        Zone(page, "result").TextContent.Should().NotContain("orders.audit", "the result zone is the run on screen's: a topic it never read has no lane, and no state");
        page.Find(".ms-k-strip-summary").TextContent.Should().Be("2 records on 2 topics from 12:00:10 to 12:00:20 UTC", "the strip is the run's too");
        Zone(page, "status").TextContent.Should().Contain("Read every offset in the window");
    }

    [Fact]
    public async Task After_a_run_a_topic_the_visitor_unticks_keeps_its_lane_and_its_rows()
    {
        await using KafkaSearchRig rig = new(engine: Declare);
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("table.ms-k-related-matches tbody tr.ms-table-row").Should().HaveCount(2));

        await Box(page, "orders.out").ChangeAsync(new ChangeEventArgs { Value = false });

        page.WaitForAssertion(() => Box(page, "orders.out").HasAttribute("checked").Should().BeFalse());
        Lanes(page).Should().Equal("orders.in", "orders.out");
        page.FindAll("table.ms-k-related-matches tbody tr.ms-table-row").Select(static x => x.QuerySelectorAll("td")[1].TextContent.Trim()).Should().Equal("orders.in", "orders.out");
        page.Find(".ms-k-lane:has(a[href*='orders.out']) .ms-k-lane-state").TextContent.Should().Be("read");
        Zone(page, "status").TextContent.Should().Contain("Read every offset in the window");
    }

    [Fact]
    public async Task Continue_after_unticking_a_topic_continues_the_run_on_screen_and_not_the_new_selection()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            Declare(o);
            o.Limits.MaxMatches = 1;
        });
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-result-actions button").Should().ContainSingle());
        await Box(page, "orders.out").ChangeAsync(new ChangeEventArgs { Value = false });
        page.WaitForAssertion(() => Box(page, "orders.out").HasAttribute("checked").Should().BeFalse());

        await page.Find(".ms-k-result-actions button").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => rig.Ring.Count(static x => x.Action == "SearchRecords").Should().BeGreaterThanOrEqualTo(2));
        rig.Ring.Where(static x => x.Action == "SearchRecords").Should().OnlyContain(
            static x => x.Message!.Contains("orders.in, orders.out: ", StringComparison.Ordinal),
            "the audit text names the topics of the request the service received: the run on screen's, both times");
        page.WaitForAssertion(() => page.Find(".ms-k-status").TextContent.Should().Contain("Continued after"));
        Lanes(page).Should().Equal("orders.in", "orders.out");
    }

    [Fact]
    public async Task With_more_than_twenty_readable_topics_the_left_out_line_is_visible_before_during_and_after_a_run_and_outside_every_disclosure()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        bool armed = false;
        await using KafkaSearchRig rig = new(
            engine: o =>
            {
                for (int i = 0; i < 21; i++)
                {
                    o.Topic("t" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), _ => { });
                }
            },
            wrap: wire => new ScriptedWire(wire, options => armed && Interlocked.Increment(ref opened) > 1 ? reader : wire.OpenReader(options)));

        for (int i = 0; i < 21; i++)
        {
            rig.Topic("t" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture));
        }

        rig.Produce("t00", 0, 10, "k", "v", ("correlation-id", "c-1"));
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=t00&partition=0&offset=0" + Window);
        page.WaitForAssertion(() => MoreTopicsLine(page).Should().Be("1 more declared topic was not searched; choose the topics to search."));

        void Visible()
        {
            IElement line = page.FindAll(".ms-k-note").Single(static x => x.TextContent.Contains("not searched; choose the topics", StringComparison.Ordinal));
            line.Closest("details").Should().BeNull("a topic left out without being asked is said where it is read, never inside a disclosure");
            line.Closest(".ms-workbench-input").Should().NotBeNull();
        }

        Visible();
        armed = true;
        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll(".ms-k-live").Should().HaveCount(1));
            Visible();
        }
        finally
        {
            reader.Unblock();
            await StopAsync(page);
            await click.Bounded();
        }

        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        Visible();
        Regex.Count(page.Markup, "not searched; choose the topics", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().Be(1, "said once, not again in the disclosure");
    }

    [Fact]
    public async Task A_link_that_names_two_of_five_topics_says_three_were_left_out_and_unticking_never_raises_the_count()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            for (int i = 0; i < 5; i++)
            {
                o.Topic("t" + i, _ => { });
            }
        });

        for (int i = 0; i < 5; i++)
        {
            rig.Topic("t" + i);
        }

        rig.Produce("t0", 0, 10, "k", "v", ("correlation-id", "c-1"));
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=t0&partition=0&offset=0&topics=t0,t1" + Window);
        page.WaitForAssertion(() => MoreTopicsLine(page).Should().Be("3 more declared topics were not searched; choose the topics to search."));

        await Box(page, "t1").ChangeAsync(new ChangeEventArgs { Value = false });
        page.WaitForAssertion(() => Box(page, "t1").HasAttribute("checked").Should().BeFalse());
        MoreTopicsLine(page).Should().Be("3 more declared topics were not searched; choose the topics to search.", "a topic the visitor unticks is their own choice and is not counted");

        await Box(page, "t2").ChangeAsync(new ChangeEventArgs { Value = true });
        page.WaitForAssertion(() => MoreTopicsLine(page).Should().Be("2 more declared topics were not searched; choose the topics to search.", "one they tick is no longer left out"));

        await Box(page, "t3").ChangeAsync(new ChangeEventArgs { Value = true });
        await Box(page, "t4").ChangeAsync(new ChangeEventArgs { Value = true });
        page.WaitForAssertion(() => MoreTopicsLine(page).Should().BeNull("nothing is left out any more"));
    }

    [Fact]
    public async Task The_not_found_lines_come_first_in_the_strip_before_the_plans_notes()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            Declare(o);
            o.Topic("orders.gone", _ => { });
            o.Limits.ConfirmAboveRecords = 1;
        });
        Seed(rig, compacted: true);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);

        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));

        IElement strip = Zone(page, "input").QuerySelector(".ms-k-plan-notes")!;
        strip.Children.Select(static x => x.TagName + (x.ClassList.Contains("ms-k-not-found") ? ".ms-k-not-found" : string.Empty)).Should().Equal("H2", "UL.ms-k-not-found", "UL");
        strip.Children[2].TextContent.Should().Contain("Compacted topic");
    }

    [Fact]
    public async Task A_run_that_ends_with_no_final_batch_says_the_search_failed_and_does_not_look_as_if_nothing_happened()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        bool armed = false;
        await using KafkaSearchRig rig = new(
            engine: o => o.Topic("orders.in", _ => { }),
            wrap: wire => new ScriptedWire(wire, options => armed && Interlocked.Increment(ref opened) > 1 ? reader : wire.OpenReader(options)));
        rig.Topic("orders.in");
        rig.Produce("orders.in", 0, 10, "k", "v", ("correlation-id", "c-1"));
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(1));
        armed = true;

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll(".ms-k-live").Should().HaveCount(1));
            Zone(page, "result").QuerySelector("[role=alert]").Should().BeNull();

            DeadBatcher.End(page.FindComponent<KafkaRelatedBody>().Instance, "run", "handle");
        }
        finally
        {
            reader.Unblock();
            await click.Bounded();
        }

        page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]")!.TextContent.Should().Be(KafkaText.SearchFailed));
        Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert");
        Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent).Should().Equal(["Search related records"], "a run that ended can be started again");
    }

    [Fact]
    public async Task A_lane_says_not_searched_yet_while_a_plan_waits_for_its_confirmation_and_after_a_refused_first_start()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            Declare(o);
            o.Limits.ConfirmAboveRecords = 1;
            o.Limits.MaxConcurrentScansPerOwner = 1;
        });
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));
        string[] States() => [.. page.FindAll(".ms-k-lane-state").Select(static x => x.TextContent.Trim())];
        States().Should().Equal("not searched yet", "not searched yet");

        // The plan waits for its confirmation: nothing ran, and no lane says it stopped.
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));
        States().Should().Equal(["not searched yet", "not searched yet"], "nothing ran");
        page.Find(".ms-k-strip-summary").TextContent.Should().Be(KafkaRelatedView.NotSearchedYet);

        await page.Find("dialog .ms-confirm-actions button:not(.ms-button-danger)").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll("dialog").Should().BeEmpty());
        States().Should().Equal(["not searched yet", "not searched yet"], "a cancelled confirmation ran nothing either");

        // The first start is refused after the plan was made: still nothing ran.
        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        KafkaScanOwner owner = await rig.Studio.Context.Services.GetRequiredService<KafkaOwnerKey>().OwnerAsync();
        limiter.TryAcquire(owner.Key, out IDisposable? lease).Should().BeNull();

        using (lease)
        {
            await SearchAsync(page);
            await page.Find("dialog .ms-confirm-actions button.ms-button-danger").ClickAsync(new MouseEventArgs());
            page.WaitForAssertion(() => Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert"));
            States().Should().Equal(["not searched yet", "not searched yet"], "a refused start ran nothing");
            page.Find(".ms-k-strip-summary").TextContent.Should().Be(KafkaRelatedView.NotSearchedYet);
        }
    }

    private static IElement RunStatus(IRenderedComponent<KafkaRelatedPage> page) => Zone(page, "status").QuerySelectorAll("[role=status]").Should().ContainSingle().Subject;

    [Fact]
    public async Task One_status_element_stands_in_the_bar_before_during_and_after_a_run_and_holds_only_the_sentence_of_the_state()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        bool armed = false;
        await using KafkaSearchRig rig = new(
            engine: o => o.Topic("orders.in", _ => { }),
            wrap: wire => new ScriptedWire(wire, options => armed && Interlocked.Increment(ref opened) > 1 ? reader : wire.OpenReader(options)));
        rig.Topic("orders.in");
        rig.Produce("orders.in", 0, 10, "k", "v", ("correlation-id", "c-1"));
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(1));
        armed = true;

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
        RunStatus(page).ClassList.Should().NotContain("ms-k-status-quiet", "it draws a sentence to see");
        page.FindComponent<KafkaRunStatus>().Instance.Should().BeSameAs(statusBefore, "the same component object before the run, while it reads and after it ended");
    }

    [Fact]
    public async Task The_rows_of_a_run_that_failed_get_the_pending_change_line_too_when_the_topics_changed()
    {
        ScriptedReader reader = new() { BlockForever = true };
        int opened = 0;
        bool armed = false;
        await using KafkaSearchRig rig = new(
            engine: Declare,
            wrap: wire => new ScriptedWire(wire, options => armed && Interlocked.Increment(ref opened) > 2 ? reader : wire.OpenReader(options)));
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0");
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));
        armed = true;

        Task click = SearchAsync(page);

        try
        {
            page.WaitForAssertion(() => page.FindAll(".ms-k-live").Should().HaveCount(1));
            DeadBatcher.End(page.FindComponent<KafkaRelatedBody>().Instance, "run", "handle");
        }
        finally
        {
            reader.Unblock();
            await click.Bounded();
        }

        page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]")!.TextContent.Should().Be(KafkaText.SearchFailed));
        Pending(page).Should().BeNull("the form is what the failed run was started with");

        await Box(page, "orders.out").ChangeAsync(new ChangeEventArgs { Value = false });
        page.WaitForAssertion(() => Pending(page).Should().NotBeNull("the output of a run that failed is the earlier search's too, although it has no result"));
    }

    private static IElement? Pending(IRenderedComponent<KafkaRelatedPage> page) => Zone(page, "status").QuerySelector(".ms-k-pending[role=note]");

    /// <summary>The note's reserved place while the form is what the result was read with: drawn, hidden and not exposed to assistive technology.</summary>
    private static IElement? NotePlace(IRenderedComponent<KafkaRelatedPage> page) => Zone(page, "status").QuerySelector(".ms-k-pending.ms-k-pending-idle");

    [Fact]
    public async Task A_result_whose_topics_or_window_were_changed_says_it_is_of_the_earlier_search_first_in_the_result_and_not_before_a_first_run()
    {
        await using KafkaSearchRig rig = new(engine: Declare);
        Seed(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0");
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));

        await Box(page, "orders.out").ChangeAsync(new ChangeEventArgs { Value = false });
        page.WaitForAssertion(() => Box(page, "orders.out").HasAttribute("checked").Should().BeFalse());
        Pending(page).Should().BeNull("nothing was searched yet, so nothing is earlier");
        await Box(page, "orders.out").ChangeAsync(new ChangeEventArgs { Value = true });
        page.WaitForAssertion(() => Box(page, "orders.out").HasAttribute("checked").Should().BeTrue());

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

        await Box(page, "orders.out").ChangeAsync(new ChangeEventArgs { Value = false });
        page.WaitForAssertion(() => Pending(page).Should().NotBeNull());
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

        await Box(page, "orders.out").ChangeAsync(new ChangeEventArgs { Value = true });
        page.WaitForAssertion(() => Pending(page).Should().BeNull("the topics put back"));

        await page.FindAll(".ms-k-presets button").Single(static x => x.TextContent == "±2 h").ClickAsync(new MouseEventArgs());
        Pending(page).Should().NotBeNull("another window");

        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        Pending(page).Should().BeNull("a new run clears it");
    }

    [Fact]
    public async Task The_timeline_has_a_row_only_for_a_topic_with_a_record_and_the_folded_topics_count_every_topic()
    {
        await using KafkaSearchRig rig = new(engine: DeclareThree);
        SeedThree(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0&topics=orders.in,orders.out,orders.audit" + Window);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(3));
        page.FindAll(".ms-k-strip-lane").Should().BeEmpty("nothing is read yet");

        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));

        page.FindAll(".ms-k-strip-label").Select(static x => x.TextContent.Trim()).Order(StringComparer.Ordinal).Should().Equal("orders.in", "orders.out");
        page.Find(".ms-k-strip-summary").TextContent.Should().Be("2 records on 2 topics from 12:00:10 to 12:00:20 UTC");
        page.Find("details.ms-k-lanes-fold > summary").TextContent.Should().Be("3 topics searched, 1 with related records");
        page.Find("details.ms-k-lanes-fold > summary").ClassList.Should().NotContain("ms-k-lanes-partial", "every topic was read to its end");
        page.FindAll("details.ms-k-lanes-fold li.ms-k-lane").Should().HaveCount(3, "the folded lanes still say the topic that was read and has no record");
    }

    [Fact]
    public async Task A_refusal_stands_before_the_caveats_and_the_timeline_and_the_pending_note_stays_in_the_bar()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            DeclareThree(o);
            o.Limits.MaxConcurrentScansPerOwner = 1;
        });
        SeedThree(rig);
        IRenderedComponent<KafkaRelatedPage> page = await OpenAsync(rig, "&topic=orders.in&partition=0&offset=0&topics=orders.in,orders.out" + Window);
        page.WaitForAssertion(() => page.FindAll(".ms-k-lane").Should().HaveCount(2));
        await SearchAsync(page);
        page.WaitForAssertion(() => page.FindAll(".ms-k-status-stop").Should().HaveCount(1));
        await Box(page, "orders.audit").ChangeAsync(new ChangeEventArgs { Value = true });
        page.WaitForAssertion(() => Pending(page).Should().NotBeNull());

        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        KafkaScanOwner owner = await rig.Studio.Context.Services.GetRequiredService<KafkaOwnerKey>().OwnerAsync();
        limiter.TryAcquire(owner.Key, out IDisposable? lease).Should().BeNull();

        using (lease)
        {
            await SearchAsync(page);
            page.WaitForAssertion(() => Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert"));
        }

        IElement result = Zone(page, "result");
        result.Children[0].ClassList.Should().Contain("ms-k-note-warning", "the refusal of the start first");
        result.Children[1].ClassList.Should().Contain("ms-k-caveats", "then the caveats");
        result.QuerySelector(".ms-k-pending").Should().BeNull();
        Pending(page).Should().NotBeNull("the form still differs from the result on screen");
    }
}
