using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Services;
using DataStudio.Kafka.Services;
using DataStudio.Components.Shared;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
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
        input.QuerySelector("details.ms-k-scope > .ms-k-scope-body")!.ClassList.Should().NotContain("ms-k-scope-grid", "a tail has no window to stand beside the topics");
        input.QuerySelector("details.ms-k-scope .ms-k-isolation").Should().NotBeNull("so does the isolation");
        input.QuerySelector("textarea.ms-k-predicate").Should().NotBeNull();
        input.QuerySelector("details.ms-k-scope textarea").Should().BeNull("the predicate is outside the scope: always visible");
        input.QuerySelector(".ms-k-disclosures > details.ms-k-syntax")!.HasAttribute("open").Should().BeFalse();
        input.QuerySelector("details.ms-k-verdicts").Should().BeNull("no plan yet");
        input.QuerySelector(".ms-k-plan-notes").Should().BeNull();

        Buttons(page).Should().Equal("Start");
        Primary(page).Should().Equal("Start");
        Zone(page, "status").TextContent.Replace(KafkaTailText.PendingChange, string.Empty).Trim().Should().StartWith("Hourly allowance left", "the idle note's hidden place says nothing a visitor reads");
        Zone(page, "status").QuerySelectorAll("[role=status]").Should().ContainSingle("the status element is in the bar from the start, so that what it comes to say is announced").Which.TextContent.Trim().Should().BeEmpty("nothing to say yet");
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
            status.QuerySelector(".ms-sr-only")!.TextContent.Should().Be(KafkaTailText.StartedLine, "said once, to a screen reader");
            status.QuerySelector(".ms-k-tail-line, .ms-k-tail-chips").Should().BeNull("the live line and its chips stand beside the status element, outside it");
            IElement line = Zone(page, "status").QuerySelector(".ms-k-tail-line")!;
            line.TextContent.Should().StartWith("Live: reading orders from the end");
            line.GetAttribute("aria-live").Should().Be("off", "the tick is not announced every second");
            Zone(page, "status").QuerySelector(".ms-k-tail-chips")!.GetAttribute("aria-live").Should().Be("off", "nor is a chip");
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

        IElement paused = Zone(page, "status").QuerySelector("[role=status] .ms-k-tail-paused")!;
        paused.TextContent.Trim().Should().Be("Paused: you paused it. 1 record shown.");
        paused.ClassList.Should().Contain("ms-k-status-stop");
        Zone(page, "status").QuerySelector(".ms-k-allowance").Should().NotBeNull();
        Buttons(page).Should().Equal("Resume", "Jump to now", "Stop", "Start");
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
        Zone(page, "status").QuerySelector("[role=status]")!.TextContent.Trim().Should().Be(KafkaTailText.JumpedToNowLine, "a screen reader is told that records were skipped, not only that the tail resumed");
        page.Find(".ms-k-caveats li").TextContent.Should().StartWith("4 offsets produced while the tail was paused", "what the tail skipped leads the strip: the decisive sentences come before the counts");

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

    private static IElement Bar(IRenderedComponent<KafkaTailPage> page) => Zone(page, "status").QuerySelector(".ms-k-tail-bar")!;

    /// <summary>The allowance line stands beside the one-line row in the status zone, which wraps, and never inside the row; asserted in every state.</summary>
    private static void AllowanceBesideTheRow(IRenderedComponent<KafkaTailPage> page)
    {
        IElement zone = Zone(page, "status");

        zone.Children.Select(static x => x.ClassList.Contains("ms-k-tail-bar") ? "row" : x.ClassList.Contains("ms-k-aside") ? "aside" : x.TagName).Should().Equal(["row", "aside"], "the zone holds the row and then the cell of the allowance line and the pending note");
        Bar(page).QuerySelector(".ms-k-allowance, .ms-k-pending").Should().BeNull("neither the allowance nor the note is in the one-line row");
        zone.QuerySelector(":scope > .ms-k-aside > .ms-k-allowance:not(.ms-k-allowance-idle)")!.TextContent.Should().StartWith("Hourly allowance left");
    }

    private static IElement RunStatus(IRenderedComponent<KafkaTailPage> page) => Zone(page, "status").QuerySelectorAll("[role=status]").Should().ContainSingle().Subject;

    [Fact]
    public async Task One_status_element_stands_in_the_bar_before_through_and_after_a_tail_and_holds_only_the_sentence_of_the_state()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        RunStatus(page).Id.Should().Be("ms-run-status");
        RunStatus(page).TextContent.Trim().Should().BeEmpty("it is in the page from the start, so that what it comes to say is announced");
        RunStatus(page).ClassList.Should().Contain("ms-k-status-quiet", "it draws nothing to see, so it takes no room");
        Workbench workbench = page.FindComponent<Workbench>().Instance;
        AllowanceBesideTheRow(page);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        RunStatus(page).Id.Should().Be("ms-run-status");
        RunStatus(page).TextContent.Trim().Should().Be(KafkaTailText.StartedLine, "a new tail says it started");
        RunStatus(page).ClassList.Should().Contain("ms-k-status-quiet", "a line only a screen reader reads takes no room either");
        page.FindComponent<Workbench>().Instance.Should().BeSameAs(workbench);
        RunStatus(page).QuerySelector(".ms-k-tail-line, .ms-k-tail-chips, .ms-k-allowance").Should().BeNull("the live line, its chips and the allowance stand beside it");
        AllowanceBesideTheRow(page);

        await PauseAsync(page, start);
        AllowanceBesideTheRow(page);
        Bar(page).QuerySelector(".ms-k-status-stop")!.TextContent.Should().StartWith("Paused:", "the sentence that says why is alone in the row with the status element");
        Bar(page).QuerySelector(".ms-k-tail-live").Should().BeNull("a stopped tail has no live line to share the row");
        RunStatus(page).Id.Should().Be("ms-run-status");
        RunStatus(page).TextContent.Trim().Should().StartWith("Paused: you paused it.");
        RunStatus(page).ClassList.Should().NotContain("ms-k-status-quiet", "it draws a sentence to see");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty("a paused tail has no live line");
        page.FindComponent<Workbench>().Instance.Should().BeSameAs(workbench);

        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);
        RunStatus(page).TextContent.Trim().Should().Be(KafkaTailText.ResumedLine, "a tail that reads again after a pause says it resumed, not that it started");
        AllowanceBesideTheRow(page);
        page.FindComponent<Workbench>().Instance.Should().BeSameAs(workbench);

        await ClickAsync(page, "Stop");
        await resume.Bounded();
        RunStatus(page).Id.Should().Be("ms-run-status");
        RunStatus(page).TextContent.Trim().Should().Be("Stopped by you.");
        AllowanceBesideTheRow(page);
        Bar(page).QuerySelector(".ms-k-tail-live").Should().BeNull();
        page.FindComponent<Workbench>().Instance.Should().BeSameAs(workbench, "the same workbench across a start, a pause, a resume and an end");
    }

    private static IElement? Pending(IRenderedComponent<KafkaTailPage> page) => Zone(page, "status").QuerySelector(".ms-k-pending[role=note]");

    /// <summary>The note's reserved place while the form is what the result was read with: drawn, hidden and not exposed to assistive technology.</summary>
    private static IElement? NotePlace(IRenderedComponent<KafkaTailPage> page) => Zone(page, "status").QuerySelector(".ms-k-pending.ms-k-pending-idle");

    private static IElement Box(IRenderedComponent<KafkaTailPage> page, string topic) =>
        page.FindAll("label.ms-k-topic-option").Single(x => x.TextContent.Trim() == topic).QuerySelector("input")!;

    [Fact]
    public async Task Rows_whose_topics_or_search_text_were_changed_after_the_tail_say_they_are_of_the_earlier_tail_until_the_input_is_put_back_or_a_new_tail_starts()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        rig.Topic("payments");
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        await Box(page, "payments").ChangeAsync(new ChangeEventArgs { Value = true });
        await Box(page, "payments").ChangeAsync(new ChangeEventArgs { Value = false });
        Pending(page).Should().BeNull("no tail yet");

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 10, "n1", "x");
        page.WaitForAssertion(() => page.FindAll("table.ms-k-tail-matches > tbody > tr.ms-table-row").Should().HaveCount(1), Wait);
        Pending(page).Should().BeNull("a running tail holds its form");
        await ClickAsync(page, "Stop");
        await start.Bounded();
        Pending(page).Should().BeNull("the form is what the tail was started with");
        IElement place = NotePlace(page)!;
        place.GetAttribute("aria-hidden").Should().Be("true", "the reserved place is not exposed to assistive technology");
        place.HasAttribute("role").Should().BeFalse();
        IElement cell = place.ParentElement!;
        cell.ClassList.Should().Contain("ms-k-aside", "the note shares one cell with the allowance line, so it reserves nothing of its own");
        place.NextElementSibling!.ClassList.Should().Contain("ms-k-allowance").And.NotContain("ms-k-allowance-idle", "the allowance shows while the form is what the result was read with");
        place.NextElementSibling.HasAttribute("aria-hidden").Should().BeFalse();
        cell.PreviousElementSibling!.ClassList.Should().Contain("ms-k-tail-bar", "the cell stands beside the one-line row, outside it: a paused sentence cannot gain a line on a keystroke");

        await Box(page, "payments").ChangeAsync(new ChangeEventArgs { Value = true });
        IElement line = Pending(page)!;
        line.TextContent.Should().Be(KafkaTailText.PendingChange);
        line.Closest("details").Should().BeNull("outside every disclosure");
        line.GetAttribute("role").Should().Be("note");
        line.Closest("[role=status]").Should().BeNull("the note is not in the status element, so it is not announced as a status");
        line.Closest("[aria-live]").Should().BeNull("it appears and goes with the visitor's own typing and is not a live region");
        IElement shownCell = line.ParentElement!;
        shownCell.ClassList.Should().Contain("ms-k-aside");
        line.NextElementSibling!.ClassList.Should().Contain("ms-k-allowance").And.Contain("ms-k-allowance-idle", "while the note shows the allowance is hidden, in the same cell");
        line.NextElementSibling.GetAttribute("aria-hidden").Should().Be("true", "and not exposed to assistive technology");
        shownCell.PreviousElementSibling!.ClassList.Should().Contain("ms-k-tail-bar", "the cell stands beside the one-line row, outside it");
        line.Closest("[role=status]").Should().BeNull();
        Zone(page, "result").QuerySelector(".ms-k-pending").Should().BeNull("nothing of it is in the result zone, where it would move every row");

        await Box(page, "payments").ChangeAsync(new ChangeEventArgs { Value = false });
        Pending(page).Should().BeNull("the topics put back");

        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key = 'k2'" });
        Pending(page).Should().NotBeNull("an edited predicate is a change, drawn although a keystroke renders nothing else");

        Task second = ClickAsync(page, "Start");
        WaitUntilLive(page);
        Pending(page).Should().BeNull("a new tail is started with the form as it is");
        await ClickAsync(page, "Stop");
        await second.Bounded();
        Pending(page).Should().BeNull();
    }

    [Fact]
    public async Task The_bars_status_is_one_row_whose_running_live_sentence_is_one_line_with_its_whole_text_as_its_title_and_the_chips_after_it()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        AllowanceBesideTheRow(page);

        Task start = ClickAsync(page, "Start");

        try
        {
            WaitUntilLive(page);
            AllowanceBesideTheRow(page);
            IElement bar = Bar(page);
            IElement live = bar.QuerySelector(".ms-k-tail-live")!;
            IElement line = live.QuerySelector(":scope > .ms-k-tail-line")!;
            line.GetAttribute("title").Should().Be(line.TextContent, "the whole sentence is the title and the element's own content");
            line.TextContent.Should().StartWith("Live: reading orders from the end");
            line.NextElementSibling!.ClassList.Should().Contain("ms-k-tail-chips", "the chips stand after the sentence, in the same row");
            live.Closest("[role=status]").Should().BeNull("the live line is outside the announced element");
        }
        finally
        {
            await ClickAsync(page, "Stop");
            await start.Bounded();
        }

        AllowanceBesideTheRow(page);
        page.FindAll(".ms-k-tail-live").Should().BeEmpty();
        Zone(page, "status").QuerySelector(".ms-k-status-stop")!.HasAttribute("title").Should().BeFalse("the sentence of an end is visible whole: a title would only repeat it");
    }

    [Fact]
    public void The_partitions_that_are_behind_come_before_the_live_chip()
    {
        using BunitContext context = new();
        IRenderedComponent<DataStudio.Kafka.Components.Shared.KafkaTailStatus> status = context.Render<DataStudio.Kafka.Components.Shared.KafkaTailStatus>(parameters => parameters
            .Add(static p => p.Describe, static () => "Live: reading orders")
            .Add(static p => p.Chips, static () => (2, (IReadOnlyList<string>) ["orders/1 behind", "orders/3 behind"])));

        status.FindAll(".ms-k-tail-chip").Select(static x => x.TextContent).Should().Equal("orders/1 behind", "orders/3 behind", "2 live");
    }

    [Fact]
    public async Task A_refused_start_stands_first_in_the_result_and_the_pending_note_stays_in_the_bar()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        rig.Topic("payments");
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        await ClickAsync(page, "Stop");
        await start.Bounded();
        await Box(page, "payments").ChangeAsync(new ChangeEventArgs { Value = true });
        Pending(page).Should().NotBeNull();

        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        KafkaScanOwner owner = await rig.Studio.Context.Services.GetRequiredService<KafkaOwnerKey>().OwnerAsync();
        limiter.TryAcquire(owner.Key, out IDisposable? lease).Should().BeNull();

        using (lease)
        {
            await ClickAsync(page, "Start");
            page.WaitForAssertion(() => Zone(page, "result").QuerySelector("[role=alert]").Should().NotBeNull(), Wait);
        }

        IElement result = Zone(page, "result");
        result.Children[0].GetAttribute("role").Should().Be("alert", "the refusal is the newest outcome of the visitor's own action");
        result.QuerySelector(".ms-k-pending").Should().BeNull();
        Pending(page).Should().NotBeNull("the form still differs from the rows on screen");
    }

    [Fact]
    public async Task The_apache_disclaimer_is_the_pages_About_once_the_body_is_drawn_and_the_frame_does_not_say_it_again()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        IElement toggle = page.Find("button.ms-about-toggle");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:kafka/tail");
        page.Find("#" + toggle.GetAttribute("aria-controls")).QuerySelectorAll("p").Select(static x => x.TextContent.Trim()).Should().Equal(
            [KafkaText.TailLead, KafkaText.Trademark], "a one-sentence lead on what the page does, then the disclaimer");
        page.FindAll(".ms-k-trademark").Should().BeEmpty();
    }
}
