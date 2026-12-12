using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Services;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// The live tail page as a workbench (D55, UX3-KAFKA): the scope and the predicate, one bar, then the rows. These tests hold what each of the Workbench's zones says
/// in each state of a tail (nothing started, running, paused, ended, refused), that there is one primary button a state, that the scope folds only when a tail really
/// starts, that what the tail skipped is said outside every disclosure, and the plan-notes rule: a note of the plan is never said twice.
/// </summary>
public class KafkaTailWorkbenchTests
{
    private const string Close = "martenStudio.disclosure.close";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static KafkaSearchRig Rig(bool exportOn = false) =>
        new(
            studio: o =>
            {
                o.Capabilities.LiveTail = true;
                o.Capabilities.ExportRecords = exportOn;
            },
            traceCircuit: true);

    private static void Seed(KafkaSearchRig rig, int count = 3)
    {
        rig.Topic("orders");

        for (int i = 0; i < count; i++)
        {
            rig.Produce("orders", 0, i, "k" + i, "v" + i, ("correlation-id", "c-" + i));
        }
    }

    private static async Task<IRenderedComponent<KafkaTailPage>> OpenAsync(KafkaSearchRig rig, string query = "&topics=orders")
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/tail?cluster=test" + query, intercepted: false);
        IRenderedComponent<KafkaTailPage> page = rig.Studio.Context.Render<KafkaTailPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate").Should().HaveCount(1), Wait);
        return page;
    }

    /// <summary>Clicks the button with this text. The handler of Start and Resume lasts as long as the tail reads: do not await it until the tail has ended.</summary>
    private static Task ClickAsync(IRenderedComponent<KafkaTailPage> page, string text) =>
        page.FindAll("button").Single(x => x.TextContent.Trim() == text).ClickAsync(new MouseEventArgs());

    private static IElement Zone(IRenderedComponent<KafkaTailPage> page, string zone) => page.Find(".ms-workbench-" + zone);

    private static string[] Buttons(IRenderedComponent<KafkaTailPage> page) => [.. Zone(page, "actions").QuerySelectorAll("button").Select(static x => x.TextContent.Trim())];

    private static string[] Primary(IRenderedComponent<KafkaTailPage> page) =>
        [.. Zone(page, "actions").QuerySelectorAll("button.ms-button-primary").Select(static x => x.TextContent.Trim())];

    private static int Folds(KafkaSearchRig rig) => rig.Studio.Context.JSInterop.Invocations.Count(x => x.Identifier == Close);

    private static void WaitUntilLive(IRenderedComponent<KafkaTailPage> page) =>
        page.WaitForAssertion(() => page.Find(".ms-k-tail-chip-live").TextContent.Should().Be("1 live"), Wait);

    private static async Task PauseAsync(IRenderedComponent<KafkaTailPage> page, Task start)
    {
        await ClickAsync(page, "Pause");
        page.WaitForAssertion(() => page.FindAll(".ms-workbench-status .ms-k-tail-paused").Should().HaveCount(1), Wait);
        await start.Bounded();
    }

    [Fact]
    public async Task Before_a_tail_the_zones_hold_the_scope_the_predicate_and_the_allowance_and_nothing_else()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        IElement input = Zone(page, "input");
        input.QuerySelector("details.ms-k-scope")!.HasAttribute("open").Should().BeTrue("the scope is rendered open, always");
        input.QuerySelector("details.ms-k-scope > summary .ms-k-scope-label")!.TextContent.Should().Be("Scope");
        input.QuerySelector("details.ms-k-scope > summary .ms-k-scope-line")!.TextContent.Should().Be("orders · committed records only", "a tail has no window");
        input.QuerySelectorAll("details.ms-k-scope fieldset").Should().HaveCount(1, "the topics stay in the scope");
        input.QuerySelector("details.ms-k-scope .ms-k-isolation").Should().NotBeNull("so does the isolation");
        input.QuerySelector("textarea.ms-k-predicate").Should().NotBeNull();
        input.QuerySelector("details.ms-k-scope textarea").Should().BeNull("the predicate is outside the scope: always visible");
        input.QuerySelector(".ms-k-disclosures > details.ms-k-syntax")!.HasAttribute("open").Should().BeFalse();
        input.QuerySelector("details.ms-k-verdicts").Should().BeNull("no plan yet");
        input.QuerySelector(".ms-k-plan-notes").Should().BeNull();

        Buttons(page).Should().Equal("Start");
        Primary(page).Should().Equal("Start");
        Zone(page, "status").TextContent.Trim().Should().StartWith("Hourly allowance left");
        Zone(page, "status").QuerySelector("[role=status]").Should().BeNull("nothing to say yet");
        Zone(page, "tools").Children.Should().BeEmpty();
        Zone(page, "result").Children.Should().BeEmpty();
        Zone(page, "result").HasAttribute("data-ms-main").Should().BeTrue();
        page.Markup.Split("data-ms-main").Length.Should().Be(2);
        page.FindAll(".ms-stat-card, .ms-stat-grid, .ms-k-result-banner, .ms-k-export-row, .ms-k-tail-status").Should().BeEmpty();
        page.Find("h1").TextContent.Should().Be("Live tail");
        page.Find("label[for=ms-k-predicate]").ClassList.Should().Contain("ms-sr-only", "the label names the box and takes no line of its own");
        page.Find("label[for=ms-k-predicate]").TextContent.Should().Be("Follow records that match");
        Folds(rig).Should().Be(0);
    }

    [Fact]
    public async Task A_running_tail_says_its_line_once_in_a_status_the_bar_offers_Pause_and_Stop_and_the_scope_folds_once()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");

        try
        {
            WaitUntilLive(page);

            IElement status = Zone(page, "status").QuerySelector("[role=status]")!;
            status.QuerySelector(".ms-k-tail-line")!.TextContent.Should().StartWith("Live: reading orders from the end");
            status.QuerySelector(".ms-k-tail-line")!.GetAttribute("aria-live").Should().Be("off", "the tick is not announced every second");
            status.QuerySelector(".ms-k-tail-chips")!.GetAttribute("aria-live").Should().Be("off", "nor is a chip");
            status.QuerySelector(".ms-sr-only")!.TextContent.Should().Be(KafkaTailText.StartedLine, "said once, to a screen reader");
            Zone(page, "status").QuerySelectorAll("[role=status]").Should().HaveCount(1);
            Zone(page, "status").QuerySelector(".ms-k-allowance")!.TextContent.Should().StartWith("Hourly allowance left");

            Buttons(page).Should().Equal("Pause", "Stop");
            Primary(page).Should().BeEmpty("the controls of a running tail are neutral (D55 rule 5)");
            Zone(page, "tools").Children.Should().BeEmpty("a running tail has no Export: the records change under it");
            Zone(page, "result").QuerySelector("table").Should().BeNull();
            Zone(page, "result").QuerySelector(".ms-k-tail-waiting")!.TextContent.Should().Be("Waiting for records. A tail shows what is produced from now on.");
            Folds(rig).Should().Be(1, "the scope folds when the tail really starts");
            page.FindAll(".ms-k-tail-status, .ms-k-result-banner").Should().BeEmpty();
        }
        finally
        {
            await ClickAsync(page, "Stop");
            await start.Bounded();
        }
    }

    [Fact]
    public async Task A_paused_tail_says_why_in_the_status_offers_one_primary_Resume_and_does_not_fold_the_scope_again()
    {
        await using KafkaSearchRig rig = Rig(exportOn: true);
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 10, "n1", "x");
        page.WaitForAssertion(() => page.FindAll("table.ms-k-tail-matches > tbody > tr.ms-table-row").Should().HaveCount(1), Wait);
        await PauseAsync(page, start);

        IElement paused = Zone(page, "status").QuerySelector(".ms-k-tail-paused[role=status]")!;
        paused.TextContent.Trim().Should().Be("Paused: you paused it. 1 record shown.");
        paused.QuerySelector(".ms-k-status-stop").Should().NotBeNull();
        Zone(page, "status").QuerySelector(".ms-k-allowance").Should().NotBeNull();
        Buttons(page).Should().Equal("Resume", "Jump to now", "Start", "Stop");
        Primary(page).Should().Equal(["Resume"], "Start replaces the tail on screen, so it is neutral while a tail waits to go on");
        Zone(page, "tools").QuerySelector(".ms-k-export-menu").Should().NotBeNull("the records kept can be saved while the tail is paused");
        Folds(rig).Should().Be(1, "a pause does not reopen the scope, and nothing folds it again");

        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);
        Folds(rig).Should().Be(1, "a resume is not a start");
        Buttons(page).Should().Equal("Pause", "Stop");
        Zone(page, "tools").Children.Should().BeEmpty();

        await ClickAsync(page, "Stop");
        await resume.Bounded();
    }

    [Fact]
    public async Task A_tail_the_visitor_stopped_says_so_in_the_status_and_Start_is_the_one_primary()
    {
        await using KafkaSearchRig rig = Rig(exportOn: true);
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 10, "n1", "x");
        page.WaitForAssertion(() => page.FindAll("table.ms-k-tail-matches > tbody > tr.ms-table-row").Should().HaveCount(1), Wait);
        await ClickAsync(page, "Stop");
        await start.Bounded();

        Zone(page, "status").QuerySelector("[role=status]")!.TextContent.Trim().Should().Be("Stopped by you.");
        Buttons(page).Should().Equal("Start");
        Primary(page).Should().Equal("Start");
        Zone(page, "tools").QuerySelector(".ms-k-export-menu").Should().NotBeNull();
        page.FindAll(".ms-k-result-banner").Should().BeEmpty();
    }

    [Fact]
    public async Task A_tail_paused_by_a_hidden_tab_says_the_reason_in_the_status_and_Resume_is_the_one_primary()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        DotNetObjectReference<StudioLiveUpdates> watch = (DotNetObjectReference<StudioLiveUpdates>) rig.Studio.Context.JSInterop.Invocations["martenStudio.visibility.watch"].Single().Arguments[1]!;

        watch.Value.OnVisibilityChanged(true);
        page.WaitForAssertion(() => Zone(page, "status").QuerySelector(".ms-k-tail-paused")!.TextContent.Should().Contain("Paused: the tab was hidden; it resumes when you come back."), Wait);
        await start.Bounded();
        Primary(page).Should().Equal("Resume");

        watch.Value.OnVisibilityChanged(false);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);

        await ClickAsync(page, "Stop");
        page.WaitForAssertion(() => Zone(page, "status").TextContent.Should().Contain("Stopped by you."), Wait);
    }

    [Fact]
    public async Task A_start_that_does_not_parse_says_so_first_in_the_result_and_does_not_fold_the_scope()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key ^^ 'n'" });
        await ClickAsync(page, "Start");

        page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]")!.TextContent.Should().MatchRegex(@"^\d+ errors? in the search text$"), Wait);
        Zone(page, "result").Children[0].GetAttribute("role").Should().Be("alert", "a refusal is the first thing of the result zone");
        Zone(page, "input").QuerySelector(".ms-k-predicate-errors li").Should().NotBeNull("the errors stand under the box they are about");
        Zone(page, "input").QuerySelector("details.ms-k-scope")!.HasAttribute("open").Should().BeTrue();
        Folds(rig).Should().Be(0, "an invalid start has not started");
        Buttons(page).Should().Equal("Start");
        Primary(page).Should().Equal("Start");

        // The refusal of a start is not folded, and a start that then works is: the scope folds on the real start only.
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key ^= 'n'" });
        Task start = ClickAsync(page, "Start");

        try
        {
            WaitUntilLive(page);
            Folds(rig).Should().Be(1);
            Zone(page, "result").QuerySelector("[role=alert]").Should().BeNull("a start that works clears the refusal");
        }
        finally
        {
            await ClickAsync(page, "Stop");
            await start.Bounded();
        }
    }

    [Fact]
    public async Task What_a_jump_to_now_skipped_is_said_in_the_result_above_the_rows_and_never_inside_a_disclosure()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        await PauseAsync(page, start);

        for (int i = 0; i < 4; i++)
        {
            rig.Produce("orders", 0, 20 + i, "p" + i, "x");
        }

        Task jump = ClickAsync(page, "Jump to now");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("from the end"), Wait);
        WaitUntilLive(page);
        rig.Produce("orders", 0, 30, "after", "x");
        page.WaitForAssertion(() => page.FindAll("table.ms-k-tail-matches > tbody > tr.ms-table-row").Should().HaveCount(1), Wait);

        IElement note = Zone(page, "result").QuerySelectorAll(".ms-k-note").Single(static x => x.TextContent.StartsWith("Skipped", StringComparison.Ordinal));
        note.TextContent.Should().Be("Skipped 4 offsets produced while paused.");
        note.Closest("details").Should().BeNull("what the tail skipped is never folded away (D46)");
        note.ClassList.Should().Contain("ms-k-note-warning");
        note.ParentElement!.ClassList.Should().Contain("ms-workbench-result");
        note.CompareDocumentPosition(Zone(page, "result").QuerySelector("table")!).Should().HaveFlag(DocumentPositions.Following, "it stands above the rows");
        Zone(page, "input").TextContent.Should().NotContain("Skipped 4 offsets");

        await ClickAsync(page, "Stop");
        await jump.Bounded();
    }

    [Fact]
    public async Task A_segment_that_ends_with_no_final_batch_ends_the_tail_with_the_failed_line_and_never_looks_as_if_nothing_happened()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);

        DeadBatcher.End(page.FindComponent<KafkaTailBody>().Instance, "segment", "handle");
        await start.Bounded();

        Zone(page, "status").QuerySelector("[role=status]")!.TextContent.Trim().Should().Be(KafkaText.TailFailed);
        Buttons(page).Should().Equal("Start");
        Primary(page).Should().Equal("Start");
        rig.Ring.Should().ContainSingle(static x => x.Action == "LiveTail", "the tail is over and wrote its one entry");
    }

    [Fact]
    public async Task A_note_of_the_plan_is_in_the_input_zone_until_the_tails_own_caveats_say_it_and_never_twice()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig, "&topics=orders&iso=uncommitted");
        const string Note = "Includes uncommitted records: a record may belong to a transaction that is later aborted";

        // A second tail of the same visitor holds the place: the first page's start is refused after its plan was made, so the plan's notes are still all to say.
        IRenderedComponent<KafkaTailPage> other = rig.Studio.Context.Render<KafkaTailPage>();
        other.WaitForAssertion(() => other.FindAll("textarea.ms-k-predicate").Should().HaveCount(1), Wait);
        Task holder = ClickAsync(other, "Start");
        WaitUntilLive(other);

        await ClickAsync(page, "Start");
        page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]")!.TextContent.Should().Contain("running"), Wait);

        IElement strip = Zone(page, "input").QuerySelector(".ms-k-plan-notes")!;
        strip.TextContent.Should().Contain("Before you start").And.Contain(Note);
        strip.PreviousElementSibling!.ClassList.Should().Contain("ms-k-disclosures");
        strip.Closest("details").Should().BeNull("a note about the plan is visible, never folded away");
        Zone(page, "result").QuerySelector(".ms-k-plan-notes").Should().BeNull();
        Folds(rig).Should().Be(1, "only the page that holds the place started: the refused start folded nothing");

        // The page that runs says the same note once, as a caveat of the tail, and its strip is gone.
        other.FindAll(".ms-k-plan-notes").Should().BeEmpty("the tail's own caveats say what the plan said");
        other.Find(".ms-k-caveats").TextContent.Should().Contain(Note);
        other.FindAll(".ms-k-caveats li").Count(static x => x.TextContent.Contains("later aborted", StringComparison.Ordinal)).Should().Be(1);

        await ClickAsync(other, "Stop");
        await holder.Bounded();
    }
}
