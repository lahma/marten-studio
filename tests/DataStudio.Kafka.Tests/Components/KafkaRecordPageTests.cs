using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>The record page (D-UI decision 14), rendered against the real engine over the fake broker.</summary>
public class KafkaRecordPageTests
{
    private static void Seed(KafkaSearchRig rig, string topic, int count)
    {
        rig.Topic(topic);

        for (int i = 0; i < count; i++)
        {
            rig.Produce(topic, 0, i, "k" + i, "v" + i, ("correlation-id", "c-" + i));
        }
    }

    private static async Task<IRenderedComponent<KafkaRecordPage>> OpenAsync(KafkaSearchRig rig, string query)
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/record?cluster=test&" + query, intercepted: false);
        return rig.Studio.Context.Render<KafkaRecordPage>();
    }

    /// <summary>UX3-POLISH-2 6: with the capability off the notice, with its gate paragraph wrapped in one div, is the page's one main content.</summary>
    [Fact]
    public async Task With_search_off_the_capability_notice_is_the_one_main_content()
    {
        await using KafkaSearchRig rig = new(searchOn: false);
        Seed(rig, "orders", 3);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=1");

        page.WaitForAssertion(() => page.FindAll(".ms-capability-disabled").Should().ContainSingle());
        IElement main = page.FindAll("[data-ms-main]").Should().ContainSingle().Which;
        main.LocalName.Should().Be("div");
        main.QuerySelector(".ms-capability-disabled").Should().NotBeNull();
    }

    [Fact]
    public async Task An_invalid_link_makes_no_broker_call()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 3);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=-1&offset=abc");

        page.WaitForAssertion(() => page.Find(".ms-empty-description").TextContent.Should().Be("This record link is not valid."));
        rig.BrokerCalls.Should().Be(0);
        page.FindAll("[data-ms-main]").Should().ContainSingle("UX3-POLISH-2 6: a state with no record still draws one main content").Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public async Task No_read_during_prerender()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 3);
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/record?cluster=test&topic=orders&partition=0&offset=1", intercepted: false);

        // The frame releases reads only after its first render has been delivered to a live circuit; before that the body does not exist.
        rig.BrokerCalls.Should().Be(0);

        IRenderedComponent<KafkaRecordPage> page = rig.Studio.Context.Render<KafkaRecordPage>();

        page.WaitForAssertion(() => page.Markup.Should().Contain("Neighbours"));
        rig.BrokerCalls.Should().BeGreaterThan(0, "the read happened after Ready");
    }

    [Fact]
    public async Task The_record_and_its_neighbours_are_drawn_and_the_current_offset_is_marked()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 20);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=10");

        page.WaitForAssertion(() => page.FindAll("table.ms-k-neighbours tbody tr").Should().HaveCount(11));
        AngleSharp.Dom.IElement[] marked = [.. page.FindAll("table.ms-k-neighbours tbody tr[aria-current='true']")];
        marked.Should().ContainSingle().Which.QuerySelector("a")!.TextContent.Should().Be("10");
        page.FindAll("table.ms-k-neighbours tbody tr").Select(static x => x.QuerySelector("a")!.TextContent).Should().Equal("5", "6", "7", "8", "9", "10", "11", "12", "13", "14", "15");
        page.Find("table.ms-k-neighbours tbody tr a").GetAttribute("href").Should().Contain("kafka/record").And.Contain("offset=5");
        page.Markup.Should().Contain("Search around this record");
        page.Find("a.ms-k-detail-around").GetAttribute("href").Should().Contain("kafka/search").And.Contain("topic=orders").And.Contain("from=2026-11-08T11%3A55%3A10Z");
    }

    [Theory]
    [InlineData("topic=orders&partition=0&offset=99", "Offset 99 has not been written yet: orders/0 ends at offset 3.")]
    [InlineData("topic=orders&partition=7&offset=1", "Partition 7 of topic orders was not found, or this application's credentials cannot describe it.")]
    public async Task Each_status_shows_its_text(string query, string text)
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 3);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, query);

        page.WaitForAssertion(() => page.FindVisible(".ms-k-note").TextContent.Trim().Should().Be(text));
        page.Markup.Should().NotContain("ms-k-record-detail");
        page.FindAll("[data-ms-main]").Should().ContainSingle("with no record the sentence that says why is the page's main content").Which.ClassList.Should().Contain("ms-k-note");
    }

    [Fact]
    public async Task A_log_start_above_the_offset_says_the_offset_is_gone()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 10);
        rig.Cluster.DeleteRecords("orders", 0, 5);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=2");

        page.WaitForAssertion(() => page.FindVisible(".ms-k-note").TextContent.Trim()
            .Should().Be("Offset 2 is gone: the earliest offset orders/0 still holds is 5 (retention or DeleteRecords removed the rest)."));
    }

    [Fact]
    public async Task A_refused_topic_reads_as_missing()
    {
        await using KafkaSearchRig rig = new();
        rig.Studio.Authorization.AllowKafka(static resource => resource.Topic != "secret");
        Seed(rig, "secret", 3);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=secret&partition=0&offset=1");

        page.WaitForAssertion(() => page.Find(".ms-empty-description").TextContent.Should().Be("Topic secret was not found, or is not available to you."));
        page.Markup.Should().NotContain("k1");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-empty");
    }

    [Fact]
    public async Task The_view_is_audited_once_per_circuit()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 3);

        IRenderedComponent<KafkaRecordPage> first = await OpenAsync(rig, "topic=orders&partition=0&offset=1");
        first.WaitForAssertion(() => first.Markup.Should().Contain("ms-k-record-detail"));
        first.Dispose();

        IRenderedComponent<KafkaRecordPage> second = await OpenAsync(rig, "topic=orders&partition=0&offset=1");
        second.WaitForAssertion(() => second.Markup.Should().Contain("ms-k-record-detail"));

        rig.Ring.Where(static x => x.Action == "ViewRecord" && x.Outcome == StudioActionOutcome.Succeeded).Should().ContainSingle();
    }

    [Fact]
    public async Task Capability_off_shows_the_disabled_notice_naming_the_option_and_reads_nothing()
    {
        await using KafkaSearchRig rig = new(searchOn: false);
        Seed(rig, "orders", 3);
        int callsBefore = rig.BrokerCalls;

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=1");

        page.WaitForAssertion(() => page.Markup.Should().Contain("not available here").And.NotContain("KafkaOptions"));
        rig.BrokerCalls.Should().Be(callsBefore);
        page.Markup.Should().Contain("Opening a record is not available here.");
    }

    [Fact]
    public async Task A_gap_is_a_row_of_its_own()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 3);
        _ = KafkaRecordReadStatus.NoRecordAtOffset;

        // Offset 1 is beyond the end of a two-record topic that has a transaction marker there.
        long open = rig.Cluster.BeginTransaction();
        rig.Cluster.Produce("orders", 0, [1], [2], null, KafkaSearchRig.T0.ToUnixTimeMilliseconds() + 10_000, open);
        rig.Cluster.EndTransaction("orders", 0, open, commit: false);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=3");

        page.WaitForAssertion(() => page.Markup.Should().Contain(KafkaText.NoRecordAtThisOffset));
        page.FindVisible(".ms-k-note").TextContent.Should().Contain("No record at offset 3");

        // The offset has no record, and so none of the record's own actions, but its nearest neighbour's time still offers the search (offset 2, at T0 + 2 s).
        page.FindAll(".ms-page-head-actions a.ms-k-related-link").Should().BeEmpty();
        page.Find(".ms-page-head-actions a.ms-k-detail-around").GetAttribute("href").Should().Contain("kafka/search").And.Contain("topic=orders").And.Contain("from=2026-11-08T11%3A55%3A02Z");
    }

    [Fact]
    public async Task A_record_with_no_timestamp_says_so_and_never_shows_the_epoch_or_offers_a_search_around_it()
    {
        // A record of an old format (before Kafka 0.10) has no timestamp, and the page says so (a LogAppendTime record has the broker's, through either driver).
        await using KafkaSearchRig rig = new();
        rig.Topic("orders");

        for (int i = 0; i < 3; i++)
        {
            rig.Cluster.Produce("orders", 0, System.Text.Encoding.UTF8.GetBytes("k" + i), System.Text.Encoding.UTF8.GetBytes("v" + i), [], -1);
        }

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=1");

        page.WaitForAssertion(() => page.FindAll("table.ms-k-neighbours tbody tr").Should().HaveCount(3));
        page.Markup.Should().Contain(KafkaText.TimestampNotAvailable).And.NotContain("1970");
        page.Markup.Should().NotContain("Search around this record", "a window cannot be built around a time the record does not have");
    }

    // ---- UX3-DETAIL-KAFKA: the record page is a detail page (D55) ----

    [Fact]
    public async Task The_header_is_the_records_identity_with_its_time_and_key_in_one_line_and_a_copy_of_its_link()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 20);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=10");

        page.WaitForAssertion(() => page.FindAll(".ms-page-identity .ms-k-detail-fact").Should().HaveCount(2));
        page.Find("h1.ms-page-title").TextContent.Should().Be("orders · partition 0 · offset 10");
        page.Find(".ms-page-head-title button.ms-copy-button").GetAttribute("aria-label").Should().Be("Copy the link to this record");
        string[] labels = [.. page.FindAll(".ms-page-identity .ms-k-detail-fact-label").Select(static x => x.TextContent)];
        labels.Should().Equal("Timestamp", "Key");
        page.Find(".ms-page-identity").TextContent.Should().Contain("k10");

        // Nothing is shown twice: the facts list no longer draws the position, the time or the key the header says.
        string[] terms = [.. page.FindAll(".ms-k-record-meta dt").Select(static x => x.TextContent)];
        terms.Should().NotContain(["Topic", "Partition", "Offset", "Timestamp", "Key"]);
        page.FindAll("a.ms-k-permalink").Should().BeEmpty("the page is that address");
    }

    [Fact]
    public async Task The_actions_are_in_the_header_and_the_value_is_the_main_content()
    {
        await using KafkaSearchRig rig = new(studio: o => o.Capabilities.ExportRecords = true, payloads: true);
        Seed(rig, "orders", 20);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=10");

        page.WaitForAssertion(() => page.FindAll("[data-ms-main] .ms-k-value").Should().HaveCount(1));
        AngleSharp.Dom.IElement actions = page.Find(".ms-page-head-actions");
        actions.QuerySelector("a.ms-k-related-link")!.TextContent.Should().Be("Related records");
        actions.QuerySelector("a.ms-k-related-link")!.GetAttribute("href").Should().Contain("kafka/related").And.Contain("offset=10");
        actions.QuerySelector(".ms-k-copy-menu")!.TextContent.Should().Contain("Copy as");
        actions.QuerySelector(".ms-k-export")!.TextContent.Should().Contain("Export");
        actions.QuerySelector("a.ms-k-detail-around")!.TextContent.Should().Be("Search around this record");
        page.FindAll("[data-ms-main]").Should().ContainSingle();
        page.Find("[data-ms-main]").TextContent.Should().Contain("v10", "the record's value is what the page is for");
        page.Find(".ms-k-detail-side .ms-k-record-detail").Should().NotBeNull("the facts are at the side of the value");
        page.Find(".ms-k-detail-side").TextContent.Should().Contain("correlation-id").And.NotContain("v10");
        page.FindAll(".ms-k-record-actions").Should().BeEmpty("the header draws the actions, the facts do not draw them again");
    }

    [Fact]
    public async Task A_value_the_visitor_may_not_read_stays_a_visible_notice_in_the_main_content()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 3);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=1");

        page.WaitForAssertion(() => page.FindAllVisible("[data-ms-main] .ms-capability-disabled").Should().HaveCount(1));
        page.FindVisible("[data-ms-main] .ms-capability-disabled").TextContent.Should().Contain("Reading values is not available here.");
    }

    [Fact]
    public async Task A_status_that_is_not_a_record_keeps_its_note_and_draws_no_identity_line_or_actions()
    {
        await using KafkaSearchRig rig = new();
        Seed(rig, "orders", 3);

        IRenderedComponent<KafkaRecordPage> page = await OpenAsync(rig, "topic=orders&partition=0&offset=99");

        page.WaitForAssertion(() => page.FindVisible(".ms-k-note").TextContent.Should().Contain("Offset 99 has not been written yet"));
        page.Find("h1.ms-page-title").TextContent.Should().Be("orders · partition 0 · offset 99");
        page.FindAll(".ms-page-identity").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle("UX3-POLISH-2 6: with no record, the note that says why is the page's main content").Which.ClassList.Should().Contain("ms-k-note");
        page.FindAll(".ms-page-head-actions a.ms-k-related-link").Should().BeEmpty();
    }
}
