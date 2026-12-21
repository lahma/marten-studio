using Bunit;

using DataStudio.Services;
using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Scanning;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// The live tail page (D-M5 decisions 3.6 and 3.7, AGENTS.md D46), rendered against the real engine over the fake broker: only a click starts a tail, rows arrive
/// newest first, a pause frees the engine and a resume goes on from the exact cursor, a hidden tab pauses and a shown one resumes what it paused, a tail is one
/// audit entry however many segments it read in, and the disabled states name the setting a host would change.
/// </summary>
public class KafkaTailPageTests
{
    private const string Sentinel = "S3NT1NEL-0d77c2";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static KafkaSearchRig Rig(KafkaProfile? profile = null, bool tailOn = true, bool exportOn = false, bool searchOn = true, Action<KafkaEngineOptions>? engine = null, bool payloads = false, KafkaClusterEntry? other = null) =>
        new(
            engine: engine,
            studio: o =>
            {
                o.Capabilities.LiveTail = tailOn;
                o.Capabilities.ExportRecords = exportOn;
            },
            searchOn: searchOn,
            payloads: payloads,
            traceCircuit: true,
            profile: profile,
            other: other);

    private static void Seed(KafkaSearchRig rig, string topic = "orders", int count = 3)
    {
        rig.Topic(topic);

        for (int i = 0; i < count; i++)
        {
            rig.Produce(topic, 0, i, "k" + i, "v" + i, ("correlation-id", "c-" + i));
        }
    }

    private static async Task<IRenderedComponent<KafkaTailPage>> OpenAsync(KafkaSearchRig rig, string query = "&topics=orders")
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/tail?cluster=test" + query, intercepted: false);
        IRenderedComponent<KafkaTailPage> page = rig.Studio.Context.Render<KafkaTailPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate, .ms-capability-disabled, .ms-k-tail-forbidden").Should().HaveCount(1), Wait);
        return page;
    }

    /// <summary>Clicks the button with this text. The handler of Start and Resume lasts as long as the tail reads: do not await it until the tail has ended.</summary>
    private static Task ClickAsync(IRenderedComponent<KafkaTailPage> page, string text) =>
        page.FindAll("button").Single(x => x.TextContent.Trim() == text).ClickAsync(new MouseEventArgs());

    private static AngleSharp.Dom.IElement Zone(IRenderedComponent<KafkaTailPage> page, string zone) => page.Find(".ms-workbench-" + zone);

    /// <summary>The text of the bar's actions: the buttons that start, pause, resume, jump and stop the tail.</summary>
    private static string Actions(IRenderedComponent<KafkaTailPage> page) => Zone(page, "actions").TextContent;

    private static string[] Rows(IRenderedComponent<KafkaTailPage> page) =>
        [.. page.FindAll("table.ms-k-tail-matches > tbody > tr.ms-table-row").Select(static x => x.QuerySelectorAll("td")[2].TextContent.Trim())];

    private static void WaitUntilLive(IRenderedComponent<KafkaTailPage> page) =>
        page.WaitForAssertion(() => page.Find(".ms-k-tail-chip-live").TextContent.Should().Be("1 live"), Wait);

    private static DotNetObjectReference<StudioLiveUpdates> TabWatch(KafkaSearchRig rig) =>
        (DotNetObjectReference<StudioLiveUpdates>) rig.Studio.Context.JSInterop.Invocations["martenStudio.visibility.watch"].Single().Arguments[1]!;

    /// <summary>
    /// Waits until the page has finished what it does when a connection returns: asked the browser whether the tab is hidden, taken the answer, and decided whether to resume.
    /// Only for a test in which the tail stays paused: the page's resume after a reconnect lasts as long as the tail it resumed reads, so a test whose reconnect resumes
    /// the tail must not use this.
    /// </summary>
    private static async Task AfterHiddenReadAsync(IRenderedComponent<KafkaTailPage> page, KafkaSearchRig rig, DotNetObjectReference<StudioLiveUpdates> watch)
    {
        // The task is awaited, not blocked on: the page's resume yields onto the renderer's dispatcher, and the test's own context must stay free for it.
        await page.FindComponent<KafkaTailBody>().Instance.ResumeAfterReconnect.WaitAsync(Wait);
        rig.Studio.Context.JSInterop.Invocations["martenStudio.visibility.isHidden"].Count.Should().BeGreaterThan(0, "the page asks the browser once the connection is back");

        // Every handler has heard of the change the answer made, and the renderer has done what they queued.
        await SettleAsync(rig, watch);
    }

    /// <summary>Lets every handler of the tab's last change hear of it, and the renderer do what they queued.</summary>
    private static async Task SettleAsync(KafkaSearchRig rig, DotNetObjectReference<StudioLiveUpdates> watch)
    {
        await watch.Value.VisibilityChangesRaised.Bounded();
        await rig.Studio.Context.Renderer.Dispatcher.InvokeAsync(static () => { });
    }

    // ---- the disabled states

    [Fact]
    public async Task Without_the_capability_the_page_says_one_neutral_sentence_and_reads_nothing()
    {
        await using KafkaSearchRig rig = Rig(tailOn: false);
        Seed(rig);

        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        page.Find(".ms-capability-disabled").TextContent.Should().Be("Live tail is not available here.");
        page.FindAll("textarea").Should().BeEmpty();
        rig.BrokerCalls.Should().Be(0);
    }

    [Fact]
    public async Task Without_SearchRecords_the_page_says_so_without_an_option_name()
    {
        await using KafkaSearchRig rig = Rig(searchOn: false);
        Seed(rig);

        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        page.Find(".ms-capability-disabled").TextContent.Should().Be("Searching records is not available here.");
        page.FindAll("textarea").Should().BeEmpty();
    }

    [Fact]
    public async Task On_a_Production_cluster_the_page_says_the_profile_forbids_it_and_names_the_setting()
    {
        await using KafkaSearchRig rig = Rig(profile: KafkaProfile.Production);
        Seed(rig);

        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        page.Find(".ms-k-tail-forbidden").TextContent.Should().Be(KafkaText.ProfileForbids(KafkaText.LiveTailAction, rig.Entry));
        page.Find(".ms-k-tail-forbidden").TextContent.Should().Be("This cluster's profile does not allow live tail.").And.NotContain("KafkaClusterBuilder");
        page.FindAll("textarea").Should().BeEmpty("there is no form: granting the capability is not enough");
    }

    // ---- the address

    [Fact]
    public async Task A_pasted_link_fills_the_form_and_never_starts_a_tail()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        string link = "&topics=orders&iso=uncommitted#q=" + Uri.EscapeDataString("header.correlation-id = 'c-1'");

        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig, link);

        page.WaitForAssertion(() => page.FindAll("label.ms-k-topic-option input:checked, label.ms-k-topic-option input[checked]").Should().HaveCount(1), Wait);
        page.Find("textarea.ms-k-predicate").GetAttribute("value").Should().Be("header.correlation-id = 'c-1'");
        page.Find(".ms-k-isolation input").HasAttribute("checked").Should().BeTrue();
        page.FindAll(".ms-k-tail-line").Should().BeEmpty();
        page.FindAll("table").Should().BeEmpty();
        page.Find(".ms-k-tail-actions button").TextContent.Should().Be("Start");
        rig.Ring.Should().BeEmpty("a pasted link spends nothing and holds no place");
        rig.CircuitLogs.Entries.Where(static x => x.EventId.Id is >= 9600 and <= 9609).Should().BeEmpty();
        rig.ListOffsetCalls.Should().Be(0, "a link makes no plan: planning reads the offsets");
    }

    // ---- running, pausing, resuming

    [Fact]
    public async Task A_record_with_no_timestamp_shows_that_and_never_the_epoch_in_the_tail()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig, count: 1);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);

        // A tail judges a record that has no timestamp (a scan counts it undecidable), as a record of an old format (before Kafka 0.10) is reported.
        rig.Cluster.Produce("orders", 0, System.Text.Encoding.UTF8.GetBytes("n1"), System.Text.Encoding.UTF8.GetBytes("x"), null, -1);
        rig.Produce("orders", 0, 10, "n2", "x");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 2", "0 / 1"), Wait);

        AngleSharp.Dom.IElement[] cells = [.. page.FindAll("table.ms-k-tail-matches > tbody > tr.ms-table-row").Select(static x => x.QuerySelectorAll("td")[0])];
        cells[0].TextContent.Should().Contain("2026-11-08", "the record that has a time shows it");
        cells[1].TextContent.Trim().Should().Be(KafkaText.TimestampNotAvailable);
        cells[1].GetAttribute("title").Should().Be(KafkaText.TimestampNotAvailable);
        page.Markup.Should().NotContain("1970");

        await ClickAsync(page, "Stop");
        await start.Bounded();
    }

    [Fact]
    public async Task A_tail_shows_what_arrives_newest_first_and_a_pause_and_a_resume_lose_nothing_and_it_is_one_entry()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig, count: 3);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().StartWith("Live: reading orders from the end"), Wait);
        WaitUntilLive(page);
        Rows(page).Should().BeEmpty("a tail starts at the end: the three records already there are not read");
        page.Find(".ms-k-tail-line").TextContent.Should().Contain("pauses itself after 5 minutes");
        page.Find(".ms-k-tail-actions").TextContent.Should().Contain("Pause").And.Contain("Stop");

        rig.Produce("orders", 0, 10, "n1", "x");
        rig.Produce("orders", 0, 11, "n2", "x");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 4", "0 / 3"), Wait);

        await ClickAsync(page, "Pause");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: you paused it. 2 records shown."), Wait);
        await start.Bounded();
        Actions(page).Should().Contain("Resume").And.Contain("Jump to now", "Resume and Jump to now are the bar's actions, beside the paused line");
        rig.Ring.Should().BeEmpty("a pause writes nothing");

        // Produced while paused: the resume goes on from the exact cursor, so it is not missed.
        rig.Produce("orders", 0, 12, "n3", "x");
        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 5", "0 / 4", "0 / 3"), Wait);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);

        await ClickAsync(page, "Stop");
        await resume.Bounded();

        page.Find(".ms-workbench-status [role=status]").TextContent.Should().Contain("Stopped by you.");
        StudioActionLogEntry entry = rig.Ring.Should().ContainSingle("a tail is one entry however many segments it read in").Subject;
        entry.Action.Should().Be("LiveTail");
        entry.Message.Should().Contain("2 segments").And.Contain("3 records").And.Contain("ended by Cancelled");
        rig.CircuitLogs.Entries.Select(static x => x.EventId.Id).Where(static x => x is 9607 or 9608).Should().Equal(9607, 9608);
    }

    [Fact]
    public async Task A_tail_the_cluster_stopped_answering_for_offers_Resume_from_its_exact_cursor()
    {
        // The first reader never sees a record or a partition end: the partition stays behind, makes no progress, and the tail stops Unavailable after the stall timeout.
        int opened = 0;
        await using KafkaSearchRig rig = new(
            engine: o => o.Limits.PartitionStallTimeout = TimeSpan.FromSeconds(1),
            studio: o => o.Capabilities.LiveTail = true,
            wrap: wire => new ScriptedWire(wire, options => Interlocked.Increment(ref opened) == 1 ? new ScriptedReader() : wire.OpenReader(options)));
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: the cluster stopped answering."), Wait);
        await start.Bounded();
        Actions(page).Should().Contain("Resume").And.Contain("Jump to now", "Resume and Jump to now are the bar's actions, beside the paused line");
        rig.Ring.Should().BeEmpty("the tail is paused, not over: its one entry is written when it ends");

        rig.Produce("orders", 0, 10, "after", "x");
        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);

        await ClickAsync(page, "Stop");
        await resume.Bounded();
        rig.Ring.Should().ContainSingle(static x => x.Action == "LiveTail").Which.Message.Should().Contain("2 segments").And.Contain("1 segment paused because the cluster stopped answering");
    }

    [Fact]
    public async Task Jump_to_now_starts_again_from_the_end_and_says_how_many_offsets_it_skipped()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        await ClickAsync(page, "Pause");
        page.WaitForAssertion(() => page.FindAll(".ms-k-tail-paused").Should().HaveCount(1), Wait);
        await start.Bounded();

        for (int i = 0; i < 4; i++)
        {
            rig.Produce("orders", 0, 20 + i, "p" + i, "x");
        }

        Task jump = ClickAsync(page, "Jump to now");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("from the end"), Wait);
        WaitUntilLive(page);
        page.Find(".ms-k-note[role=note]").TextContent.Should().Be("Skipped 4 offsets produced while paused.");
        page.Find(".ms-k-caveats").TextContent.Should().Contain("4 offsets produced while the tail was paused were skipped by jumping to now.");
        Rows(page).Should().BeEmpty("the four records produced while paused are not shown");

        rig.Produce("orders", 0, 30, "after", "x");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 7"), Wait);

        await ClickAsync(page, "Stop");
        await jump.Bounded();
        rig.Ring.Should().ContainSingle().Which.Message.Should().Contain("jumped to now 1 time, skipping 4 offsets");
    }

    [Fact]
    public async Task A_hidden_tab_pauses_and_a_shown_tab_resumes_what_it_paused_and_a_visitors_pause_waits_for_the_visitor()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        DotNetObjectReference<StudioLiveUpdates> watch = TabWatch(rig);

        watch.Value.OnVisibilityChanged(true);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: the tab was hidden; it resumes when you come back."), Wait);
        await start.Bounded();

        rig.Produce("orders", 0, 10, "while-hidden", "x");
        watch.Value.OnVisibilityChanged(false);

        // Shown again: it goes on by itself from the cursor, and the record produced while it was hidden is there.
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);
        WaitUntilLive(page);

        // A visitor's pause stays a pause: hiding and showing the tab changes nothing.
        await ClickAsync(page, "Pause");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: you paused it."), Wait);
        watch.Value.OnVisibilityChanged(true);
        watch.Value.OnVisibilityChanged(false);
        await SettleAsync(rig, watch);
        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: you paused it.");
        Actions(page).Should().Contain("Resume");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty("it did not read on");

        await ClickAsync(page, "Stop");
        page.WaitForAssertion(() => page.Find(".ms-workbench-status [role=status]").TextContent.Should().Contain("Stopped by you."), Wait);
        rig.Ring.Should().ContainSingle().Which.Message.Should().Contain("2 segments");
    }

    private static Task DropAsync(KafkaSearchRig rig) => rig.Studio.Context.Services.GetRequiredService<KafkaTailCircuitRegistry>().ConnectionChangedAsync(up: false);

    private static Task ReturnAsync(KafkaSearchRig rig) => rig.Studio.Context.Services.GetRequiredService<KafkaTailCircuitRegistry>().ConnectionChangedAsync(up: true);

    [Fact]
    public async Task A_dropped_connection_pauses_the_tail_and_frees_its_place_and_a_returned_one_resumes_it_from_the_cursor_with_no_gap()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);
        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        limiter.Running.Should().Be(1);
        rig.Produce("orders", 0, 10, "n1", "x");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);

        await DropAsync(rig);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: the connection to this page was lost. 1 record shown."), Wait);
        await start.Bounded();
        limiter.Running.Should().Be(0, "a pause frees the slot the vanished browser held");
        rig.Ring.Should().BeEmpty("a pause writes nothing: the session's one entry is unchanged");

        // Produced while the connection was down: the resume goes on from the exact cursor.
        rig.Produce("orders", 0, 11, "n2", "x");
        await ReturnAsync(rig);
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 4", "0 / 3"), Wait);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);
        limiter.Running.Should().Be(1);

        await ClickAsync(page, "Stop");
        page.WaitForAssertion(() => page.Find(".ms-workbench-status [role=status]").TextContent.Should().Contain("Stopped by you."), Wait);
        rig.Ring.Should().ContainSingle().Which.Message.Should().Contain("2 segments");
    }

    [Fact]
    public async Task A_returned_connection_asks_the_gate_again_and_a_refused_resume_stays_paused_with_the_refusal()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        await DropAsync(rig);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost"), Wait);
        await start.Bounded();

        rig.Studio.Authorization.AllowKafka(static resource => resource.Capability != "LiveTail");
        await ReturnAsync(rig);
        page.WaitForAssertion(() => page.Find(".ms-workbench-result [role=alert]").TextContent.Should().Be(KafkaText.RequestRefused), Wait);
        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost");
        Actions(page).Should().Contain("Resume");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty("it did not read on");

        // The visitor's own Resume asks again, and goes on.
        rig.Studio.Authorization.AllowKafka(static _ => true);
        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);

        await ClickAsync(page, "Stop");
        await resume.Bounded();
    }

    [Fact]
    public async Task A_returned_connection_never_resumes_a_tail_the_visitor_paused_and_waits_for_a_hidden_tab_to_be_shown()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        await ClickAsync(page, "Pause");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: you paused it."), Wait);
        await start.Bounded();

        await DropAsync(rig);
        await ReturnAsync(rig);
        await rig.Studio.Context.Renderer.Dispatcher.InvokeAsync(static () => { });
        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: you paused it.", "a visitor's pause stays the visitor's");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty("it did not read on");

        // Dropped while running and back while the tab is hidden: it waits for the tab, and goes on when the tab is shown.
        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);
        DotNetObjectReference<StudioLiveUpdates> watch = TabWatch(rig);
        await DropAsync(rig);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost"), Wait);
        await resume.Bounded();
        watch.Value.OnVisibilityChanged(true);
        await SettleAsync(rig, watch);
        rig.Studio.Context.JSInterop.Setup<bool>("martenStudio.visibility.isHidden").SetResult(true);
        await ReturnAsync(rig);
        await AfterHiddenReadAsync(page, rig, watch);
        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost");
        Actions(page).Should().Contain("Resume");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty("a hidden tab does not read");

        watch.Value.OnVisibilityChanged(false);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);

        await ClickAsync(page, "Stop");
    }

    [Fact]
    public async Task A_returned_connection_asks_the_browser_whether_the_tab_is_hidden_and_not_the_flag_it_remembers()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        DotNetObjectReference<StudioLiveUpdates> watch = TabWatch(rig);
        await DropAsync(rig);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost"), Wait);
        await start.Bounded();

        // The tab was hidden while the circuit was down: the page never heard of it, and the browser says so when the connection returns.
        watch.Value.IsHidden.Should().BeFalse("the page still remembers a shown tab");
        rig.Studio.Context.JSInterop.Setup<bool>("martenStudio.visibility.isHidden").SetResult(true);
        await ReturnAsync(rig);
        await AfterHiddenReadAsync(page, rig, watch);
        rig.Studio.Context.JSInterop.Invocations["martenStudio.visibility.isHidden"].Should().ContainSingle("asked once");
        watch.Value.IsHidden.Should().BeTrue();
        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost");
        Actions(page).Should().Contain("Resume");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty();

        // Shown again: it goes on.
        watch.Value.OnVisibilityChanged(false);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);

        await ClickAsync(page, "Stop");
    }

    /// <summary>
    /// Starts a tail, drops the connection, and returns it to a browser that cannot be asked whether the tab is hidden: the tail is left paused for the drop, with the watch
    /// counting the tab as hidden.
    /// </summary>
    private static async Task<(IRenderedComponent<KafkaTailPage> Page, DotNetObjectReference<StudioLiveUpdates> Watch)> PausedAfterAFailedAskAsync(KafkaSearchRig rig)
    {
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        DotNetObjectReference<StudioLiveUpdates> watch = TabWatch(rig);
        await DropAsync(rig);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost"), Wait);
        await start.Bounded();

        rig.Studio.Context.JSInterop.Setup<bool>("martenStudio.visibility.isHidden").SetException(new JSException("gone"));
        await ReturnAsync(rig);
        await AfterHiddenReadAsync(page, rig, watch);
        watch.Value.IsHidden.Should().BeTrue("a browser that cannot be asked counts as hidden");
        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost");
        Actions(page).Should().Contain("Resume");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty("it stays paused: the automatic resume needs the browser's word");

        return (page, watch);
    }

    /// <summary>The tail reads on: the record produced now is in the rows, nothing says it is paused, and the watch counts the tab as shown. Then a real hide still pauses it.</summary>
    private static async Task AssertReadsOnAndAHideStillPausesAsync(KafkaSearchRig rig, IRenderedComponent<KafkaTailPage> page, DotNetObjectReference<StudioLiveUpdates> watch, Task handler, string offset)
    {
        rig.Produce("orders", 0, 10, "after", "x");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / " + offset), Wait);
        page.FindAll(".ms-k-tail-paused").Should().BeEmpty("it reads on and says nothing about a pause");
        watch.Value.IsHidden.Should().BeFalse("the click took the tab as shown");

        // Heard again: a real hide pauses it for the tab.
        watch.Value.OnVisibilityChanged(true);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: the tab was hidden"), Wait);
        await handler.Bounded();

        await ClickAsync(page, "Stop");
    }

    [Fact]
    public async Task A_browser_that_cannot_be_asked_counts_as_hidden_and_the_visitors_Resume_still_goes_on()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        (IRenderedComponent<KafkaTailPage> page, DotNetObjectReference<StudioLiveUpdates> watch) = await PausedAfterAFailedAskAsync(rig);

        Task resume = ClickAsync(page, "Resume");
        await AssertReadsOnAndAHideStillPausesAsync(rig, page, watch, resume, "3");
    }

    [Fact]
    public async Task A_browser_that_cannot_be_asked_does_not_stop_the_visitors_Jump_to_now_from_reading()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        (IRenderedComponent<KafkaTailPage> page, DotNetObjectReference<StudioLiveUpdates> watch) = await PausedAfterAFailedAskAsync(rig);

        Task jump = ClickAsync(page, "Jump to now");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("from the end"), Wait);
        WaitUntilLive(page);
        await AssertReadsOnAndAHideStillPausesAsync(rig, page, watch, jump, "3");
    }

    [Fact]
    public async Task A_browser_that_cannot_be_asked_does_not_stop_a_new_Start_from_reading()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        (IRenderedComponent<KafkaTailPage> page, DotNetObjectReference<StudioLiveUpdates> watch) = await PausedAfterAFailedAskAsync(rig);

        // The paused tail is stopped, and a new one started with the stale hidden flag still on the watch.
        await ClickAsync(page, "Stop");
        page.WaitForAssertion(() => page.Find(".ms-workbench-status [role=status]").TextContent.Should().Contain("Stopped by you."), Wait);
        watch.Value.IsHidden.Should().BeTrue();

        Task start = ClickAsync(page, "Start");
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("from the end"), Wait);
        WaitUntilLive(page);
        await AssertReadsOnAndAHideStillPausesAsync(rig, page, watch, start, "3");
    }

    [Fact]
    public async Task A_visitors_Resume_that_the_gate_refuses_is_asked_once_and_not_tried_again_by_itself()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        (IRenderedComponent<KafkaTailPage> page, DotNetObjectReference<StudioLiveUpdates> watch) = await PausedAfterAFailedAskAsync(rig);

        rig.Studio.Authorization.AllowKafka(static resource => resource.Capability != "LiveTail");
        int LiveTailAsks() => rig.Studio.Authorization.KafkaCalls.Count(static x => x.Resource.Capability == "LiveTail");
        int before = LiveTailAsks();

        await ClickAsync(page, "Resume");
        page.WaitForAssertion(() => page.Find(".ms-workbench-result [role=alert]").TextContent.Should().Be(KafkaText.RequestRefused), Wait);
        await SettleAsync(rig, watch);
        int once = LiveTailAsks();

        // One refused resume asks the LiveTail policy once for the one topic: the plan's own ask, which is refused, so the start never asks.
        (once - before).Should().Be(1, "the visitor's Resume asked the gate exactly once, and nothing retried it before this was read");
        watch.Value.IsHidden.Should().BeFalse("the click took the tab as shown");
        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the connection to this page was lost");
        page.FindAll(".ms-k-tail-line").Should().BeEmpty("it did not read on");
        Actions(page).Should().Contain("Resume");

        // Nothing is queued to try again: a further turn of the renderer asks nothing.
        await SettleAsync(rig, watch);
        await SettleAsync(rig, watch);
        LiveTailAsks().Should().Be(once, "a refused resume stays paused with the refusal on screen and is not tried again by itself");
    }

    [Fact]
    public async Task The_automatic_resume_still_waits_for_the_browser_after_a_failed_ask_and_no_click()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        (IRenderedComponent<KafkaTailPage> page, DotNetObjectReference<StudioLiveUpdates> watch) = await PausedAfterAFailedAskAsync(rig);

        // The browser says the tab is shown (a change from the hidden the failed ask counted): the tail goes on by itself.
        rig.Produce("orders", 0, 10, "after", "x");
        watch.Value.OnVisibilityChanged(false);
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);
        page.FindAll(".ms-k-tail-paused").Should().BeEmpty();

        await ClickAsync(page, "Stop");
    }

    [Fact]
    public async Task A_connection_dropped_while_a_segment_is_starting_pauses_it_as_soon_as_it_has_started()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        // The second time the LiveTail policy is asked (the plan asked the first) is the start's own: hold it.
        int asked = 0;
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> gate = rig.Studio.Authorization.HoldKafka(resource =>
        {
            if (resource.Capability != "LiveTail" || Interlocked.Increment(ref asked) != 2)
            {
                return false;
            }

            reached.TrySetResult();
            return true;
        });

        Task start = ClickAsync(page, "Start");
        await reached.Task.Bounded();

        await DropAsync(rig);
        gate.SetResult(true);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: the connection to this page was lost."), Wait);
        await start.Bounded();
        rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>().Running.Should().Be(0, "it paused as soon as it had started, and holds no place");

        // Back: it goes on from the cursor.
        rig.Produce("orders", 0, 10, "after", "x");
        await ReturnAsync(rig);
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);

        await ClickAsync(page, "Stop");
        page.WaitForAssertion(() => page.Find(".ms-workbench-status [role=status]").TextContent.Should().Contain("Stopped by you."), Wait);
        rig.Ring.Should().ContainSingle();
    }

    [Fact]
    public async Task A_drop_and_a_return_back_to_back_while_the_segment_is_still_finishing_leave_the_tail_running_with_no_gap()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 10, "n1", "x");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);

        // No wait between them: whichever side of the segment's end the return lands on, the tail goes on.
        rig.Produce("orders", 0, 11, "n2", "x");
        Task drop = DropAsync(rig);
        Task back = ReturnAsync(rig);
        await drop.Bounded();
        await back.Bounded();

        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 4", "0 / 3"), Wait);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-line").TextContent.Should().Contain("on from where it paused"), Wait);
        page.FindAll(".ms-k-tail-paused").Should().BeEmpty("the connection is up");
        rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>().Running.Should().Be(1);

        await ClickAsync(page, "Stop");
        page.WaitForAssertion(() => page.Find(".ms-workbench-status [role=status]").TextContent.Should().Contain("Stopped by you."), Wait);
        rig.Ring.Should().ContainSingle().Which.Message.Should().Contain("2 segments");
    }

    [Fact]
    public async Task A_circuit_with_no_tail_running_ignores_a_dropped_and_a_returned_connection()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);
        string before = page.Markup;

        await DropAsync(rig);
        await ReturnAsync(rig);
        await rig.Studio.Context.Renderer.Dispatcher.InvokeAsync(static () => { });

        page.Markup.Should().Be(before);
        rig.Ring.Should().BeEmpty();
        rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>().Running.Should().Be(0);
    }

    [Fact]
    public async Task A_batch_and_the_one_second_tick_redraw_the_rows_and_the_line_and_never_the_page()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        IRenderedComponent<KafkaTailBody> body = page.FindComponent<KafkaTailBody>();
        IRenderedComponent<KafkaTailRows> rows = body.FindComponent<KafkaTailRows>();
        DotNetObjectReference<StudioLiveUpdates> watch = TabWatch(rig);
        int bodyRenders = body.Instance.Renders;
        int rowsRenders = rows.RenderCount;

        // Three batches, each with a record: the rows show them, and the page (the form, its topic list, the details the visitor has open) is not drawn for any.
        for (int i = 0; i < 3; i++)
        {
            rig.Produce("orders", 0, 10 + i, "n" + i, "x");
            int expected = i + 1;
            page.WaitForAssertion(() => Rows(page).Should().HaveCount(expected), Wait);
        }

        rows.RenderCount.Should().BeGreaterThan(rowsRenders, "the rows are drawn for a batch");
        body.Instance.Renders.Should().Be(bodyRenders, "a batch does not draw the page");

        // The tick, as the page's own loop runs it: the live line is redrawn and the page is not.
        for (int i = 0; i < 5; i++)
        {
            await watch.Value.TickNowAsync(Xunit.TestContext.Current.CancellationToken);
        }

        body.Instance.Renders.Should().Be(bodyRenders, "and neither does the tick");

        await ClickAsync(page, "Stop");
        await start.Bounded();
    }

    // ---- the session

    [Fact]
    public async Task A_new_Start_ends_the_tail_on_screen_and_each_session_is_one_entry()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task first = ClickAsync(page, "Start");
        WaitUntilLive(page);
        await ClickAsync(page, "Pause");
        page.WaitForAssertion(() => page.FindAll(".ms-k-tail-paused").Should().HaveCount(1), Wait);
        await first.Bounded();
        rig.Ring.Should().BeEmpty("the paused tail is still the session on screen");

        Task second = ClickAsync(page, "Start");
        page.WaitForAssertion(() => rig.Ring.Should().ContainSingle(static x => x.Action == "LiveTail", "the new Start ended the paused session"), Wait);
        WaitUntilLive(page);

        await ClickAsync(page, "Stop");
        await second.Bounded();
        rig.Ring.Count(static x => x.Action == "LiveTail").Should().Be(2);
        rig.CircuitLogs.Entries.Count(static x => x.EventId.Id == 9607).Should().Be(2);
        rig.CircuitLogs.Entries.Count(static x => x.EventId.Id == 9608).Should().Be(2);
    }

    [Fact]
    public async Task A_Start_that_is_refused_leaves_the_paused_tail_on_screen_and_resumable()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task first = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 10, "n1", "x");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);
        await ClickAsync(page, "Pause");
        page.WaitForAssertion(() => page.FindAll(".ms-k-tail-paused").Should().HaveCount(1), Wait);
        await first.Bounded();

        // The text no longer parses: the new Start is refused before it reads anything, and the tail on screen is as it was.
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key ^^ 'n'" });
        await ClickAsync(page, "Start");
        page.WaitForAssertion(() => page.Find(".ms-workbench-result [role=alert]").TextContent.Should().MatchRegex(@"^\d+ errors? in the search text$"), Wait);

        page.Find(".ms-k-tail-paused").TextContent.Should().Contain("Paused: you paused it. 1 record shown.");
        Actions(page).Should().Contain("Resume");
        Rows(page).Should().Equal("0 / 3");
        rig.Ring.Count(static x => x.Action == "LiveTail" && x.Outcome == StudioActionOutcome.Succeeded).Should().Be(0, "the tail on screen did not end");

        rig.Produce("orders", 0, 11, "n2", "x");
        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 4", "0 / 3"), Wait);
        await ClickAsync(page, "Stop");
        await resume.Bounded();
    }

    [Fact]
    public async Task Leaving_the_page_mid_tail_frees_the_place_and_writes_the_entry_once()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        limiter.Running.Should().Be(1, "a tail holds a place while it reads");
        rig.Ring.Should().BeEmpty();

        await rig.Studio.Context.DisposeComponentsAsync();
        await start.Bounded();

        rig.Ring.Should().ContainSingle(static x => x.Action == "LiveTail").Which.Message.Should().Contain("ended by CallerGone");
        limiter.Running.Should().Be(0);
    }

    [Fact]
    public async Task A_tail_without_ReadPayloads_shows_envelopes_and_opening_a_record_never_shows_a_value()
    {
        await using KafkaSearchRig rig = Rig();
        rig.Topic("orders");
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 1, "k", "the value " + Sentinel);
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(1), Wait);
        page.Markup.Should().NotContain(Sentinel);

        await ClickAsync(page, "Stop");
        await start.Bounded();

        // Opening the record is where a value could appear: it says it is not available, and the value is in no byte of the page.
        await page.Find("table.ms-k-tail-matches button[aria-expanded]").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-record-detail").Should().HaveCount(1), Wait);
        page.Find(".ms-k-record-detail").TextContent.Should().NotContain(Sentinel);
        page.Markup.Should().NotContain(Sentinel);
        rig.CircuitLogs.Entries.Should().NotContain(static x => x.EventId.Id == 9605, "no value was shown, so no view is recorded");
    }

    [Fact]
    public async Task A_page_left_while_its_tail_was_being_started_starts_nothing_and_holds_no_place()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        // The second time the LiveTail policy is asked (the plan asked the first) is the start's own: hold it.
        int asked = 0;
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> gate = rig.Studio.Authorization.HoldKafka(resource =>
        {
            if (resource.Capability != "LiveTail" || Interlocked.Increment(ref asked) != 2)
            {
                return false;
            }

            reached.TrySetResult();
            return true;
        });

        Task start = ClickAsync(page, "Start");
        await reached.Task.Bounded();

        await rig.Studio.Context.DisposeComponentsAsync();
        gate.SetResult(true);
        await start.Bounded();

        KafkaScanLimiter limiter = rig.Engine.Provider.GetRequiredService<KafkaScanLimiter>();
        limiter.Running.Should().Be(0, "no segment holds a place for a page that is gone");
        rig.Ring.Should().BeEmpty("nothing started, so there is no tail to record");
        rig.CircuitLogs.Entries.Should().NotContain(static x => x.EventId.Id == 9607);
    }

    [Fact]
    public async Task The_rows_belong_to_the_tails_own_cluster_when_the_selector_moves_to_another()
    {
        KafkaClusterEntry other = new("other", null, "Other cluster", null);
        await using KafkaSearchRig rig = Rig(payloads: true, other: other);
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 10, "k", "v");
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(1), Wait);

        await rig.Studio.State.SetClusterAsync("other");
        rig.Studio.State.ActiveCluster!.Key.Should().Be("other");

        // The tail goes on reading the cluster it was started on, so its rows link to that one and a value is viewed against it.
        page.Find("table.ms-k-tail-matches a[href*='kafka/record']").GetAttribute("href").Should().Contain("cluster=test").And.NotContain("cluster=other");
        page.Find("table.ms-k-tail-matches a[href*='kafka/related']").GetAttribute("href").Should().Contain("cluster=test").And.NotContain("cluster=other");

        await page.Find("table.ms-k-tail-matches button[aria-expanded]").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-record-detail").Should().HaveCount(1), Wait);
        rig.CircuitLogs.Entries.Single(static x => x.EventId.Id == 9605).Message.Should().Contain("cluster test");

        await ClickAsync(page, "Stop");
        await start.Bounded();
    }

    [Fact]
    public async Task A_resume_the_page_made_by_itself_and_was_refused_is_not_tried_again_until_the_visitor_resumes()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        DotNetObjectReference<StudioLiveUpdates> watch = TabWatch(rig);
        watch.Value.OnVisibilityChanged(true);
        page.WaitForAssertion(() => page.Find(".ms-k-tail-paused").TextContent.Should().Contain("the tab was hidden"), Wait);
        await start.Bounded();

        // The policy changed while the tab was hidden: the tab shown again tries once, is refused, and says so.
        rig.Studio.Authorization.AllowKafka(static resource => resource.Capability != "LiveTail");
        watch.Value.OnVisibilityChanged(false);
        page.WaitForAssertion(() => page.Find(".ms-workbench-result [role=alert]").TextContent.Should().Be(KafkaText.RequestRefused), Wait);
        int asked = rig.Studio.Authorization.KafkaCalls.Count();

        watch.Value.OnVisibilityChanged(true);
        watch.Value.OnVisibilityChanged(false);
        await SettleAsync(rig, watch);
        rig.Studio.Authorization.KafkaCalls.Count().Should().Be(asked, "the page does not try again by itself");

        // The visitor's own Resume asks again, and goes on.
        rig.Studio.Authorization.AllowKafka(static _ => true);
        rig.Produce("orders", 0, 10, "after", "x");
        Task resume = ClickAsync(page, "Resume");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 3"), Wait);

        await ClickAsync(page, "Stop");
        await resume.Bounded();
    }

    [Fact]
    public async Task A_failed_live_update_is_logged_and_not_discarded()
    {
        await using KafkaSearchRig rig = Rig();
        Seed(rig);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);
        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        KafkaTailBody body = page.FindComponent<KafkaTailBody>().Instance;

        // What StudioLiveUpdates hands the page when a tick or the tab's handler threw.
        System.Reflection.MethodInfo failed = typeof(KafkaTailBody).GetMethod("OnLiveFailedAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await (Task) failed.Invoke(body, [new InvalidOperationException("the tick failed")])!;

        rig.CircuitLogs.Entries.Should().Contain(static x => x.Level >= Microsoft.Extensions.Logging.LogLevel.Warning && x.Message.Contains("live update failed", StringComparison.Ordinal));

        await ClickAsync(page, "Stop");
        await start.Bounded();
    }

    // ---- export

    [Fact]
    public async Task The_export_menu_is_bound_to_the_session_on_screen_and_not_to_the_newest_plan()
    {
        await using KafkaSearchRig rig = Rig(exportOn: true);
        Seed(rig);
        rig.Studio.Context.JSInterop.Setup<bool>("martenStudio.download.stream", static _ => true).SetResult(true);
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig, "&topics=orders#q=" + Uri.EscapeDataString("key ^= 'n'"));

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 10, "n1", "x");
        rig.Produce("orders", 0, 11, "n2", "x");
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(2), Wait);
        page.FindAll(".ms-k-export-menu").Should().BeEmpty("a running tail has no Export: the records change under it");
        await ClickAsync(page, "Pause");
        await start.Bounded();

        // A refused Start (a text that does not parse) replaces the latest plan and leaves the tail on screen as it was.
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = "key ^^ 'n'" });
        await ClickAsync(page, "Start");
        page.WaitForAssertion(() => page.FindAll(".ms-k-predicate-errors li").Should().NotBeEmpty(), Wait);
        Rows(page).Should().Equal("0 / 4", "0 / 3");

        page.WaitForAssertion(() => page.FindAll(".ms-k-export-popover .ms-menu-item").Should().HaveCount(2), Wait);
        await page.FindAll(".ms-k-export-popover .ms-menu-item")[0].ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => rig.Ring.Should().Contain(static x => x.Action == "ExportRecords"), Wait);
        StudioActionLogEntry export = rig.Ring.Single(static x => x.Action == "ExportRecords");
        export.Target.Should().Be("export of orders (live tail)");
        export.Message.Should().Contain("2 records").And.Contain("from a live tail").And.Contain("predicate: key ^= 'n'", "the session's own predicate, not the one that did not parse");
    }

    [Fact]
    public async Task Details_show_a_record_and_a_redacted_header_stays_masked()
    {
        await using KafkaSearchRig rig = Rig(engine: o => o.Topic("orders", t => t.Redact(r => r.Header("customer-email"))));
        rig.Topic("orders");
        IRenderedComponent<KafkaTailPage> page = await OpenAsync(rig);

        Task start = ClickAsync(page, "Start");
        WaitUntilLive(page);
        rig.Produce("orders", 0, 1, "k", "v", ("customer-email", Sentinel));
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(1), Wait);

        await page.Find("table.ms-k-tail-matches button[aria-expanded]").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll(".ms-k-record-detail").Should().HaveCount(1), Wait);
        page.Markup.Should().Contain("redacted by header customer-email").And.NotContain(Sentinel);

        await ClickAsync(page, "Stop");
        await start.Bounded();
    }
}
