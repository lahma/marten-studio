using System.Text;

using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Core.Predicates;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using DataStudio.Services;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>The search page with values (D-PAYLOAD decisions 1, 4, 5 and 7.6): the help, the gates, the detail, compare and the pruned search.</summary>
public class KafkaSearchPagePayloadTests
{
    private static string Window(string topic) => $"&topic={topic}&from=2026-11-08T11%3A00%3A00Z&to=2026-11-08T13%3A00%3A00Z";

    public static TheoryData<string> ValueExamples => new(KafkaSyntaxHelp.ValueSyntaxExamples);

    [Theory]
    [MemberData(nameof(ValueExamples))]
    public void Every_value_example_parses(string example)
    {
        PredicateParseResult parsed = PredicateParser.Parse(example);

        parsed.IsValid.Should().BeTrue(string.Join("; ", parsed.Errors.Select(static x => x.Message)));
        PredicateTree.ReadsValues(parsed.Tree).Should().BeTrue("the help's value examples are value searches");
    }

    private static async Task<IRenderedComponent<KafkaSearchPage>> OpenAsync(KafkaSearchRig rig, string topic)
    {
        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/search?cluster=test" + Window(topic), intercepted: false);
        IRenderedComponent<KafkaSearchPage> page = rig.Studio.Context.Render<KafkaSearchPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate").Should().HaveCount(1));
        await page.FindAll("label.ms-k-topic-option").Single(x => x.TextContent.Trim() == topic).QuerySelector("input")!.ChangeAsync(new ChangeEventArgs { Value = true });
        return page;
    }

    private static async Task SearchForAsync(IRenderedComponent<KafkaSearchPage> page, string predicate)
    {
        await page.Find("textarea.ms-k-predicate").InputAsync(new ChangeEventArgs { Value = predicate });
        await page.Find(".ms-k-search-actions button").ClickAsync(new MouseEventArgs());
    }

    private static string[] Rows(IRenderedComponent<KafkaSearchPage> page) =>
        [.. page.FindAll("table.ms-k-matches > tbody > tr.ms-table-row").Select(static x => x.QuerySelectorAll("td")[2].TextContent.Trim())];

    private static void SeedJson(KafkaSearchRig rig, int count = 3)
    {
        rig.Topic("orders");

        for (int i = 0; i < count; i++)
        {
            rig.Produce("orders", 0, i, "k" + i, "{\"status\":\"" + (i == 2 ? "shipped" : "placed") + "\",\"customer\":{\"id\":\"customer-" + i + "\"}}");
        }
    }

    [Fact]
    public async Task The_value_syntax_is_help_only_with_ReadPayloads()
    {
        await using KafkaSearchRig on = new(payloads: true);
        SeedJson(on);
        await using KafkaSearchRig off = new(payloads: false);
        SeedJson(off);

        IRenderedComponent<KafkaSearchPage> withValues = await OpenAsync(on, "orders");
        IRenderedComponent<KafkaSearchPage> without = await OpenAsync(off, "orders");

        withValues.Find("details.ms-k-syntax").TextContent.Should().Contain("$.customer.id = 'customer-042'").And.Contain("$.total >= 100");
        without.Find("details.ms-k-syntax").TextContent.Should().Contain("value and $.json.paths are not available here.").And.NotContain("$.total >= 100");
    }

    [Fact]
    public async Task A_value_search_finds_the_record_and_its_detail_shows_the_value()
    {
        await using KafkaSearchRig rig = new(payloads: true);
        SeedJson(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "orders");

        await SearchForAsync(page, "$.status = 'shipped'");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 2"));
        await page.Find("table.ms-k-matches button.ms-btn-sm").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.Find(".ms-k-match-detail [role=tree]").GetAttribute("aria-label").Should().Be("Record value"));
        page.Find(".ms-k-match-detail").TextContent.Should().Contain("customer-2");
        rig.Ring.Should().Contain(static x => x.Action == "ViewRecord" && x.Capability == "ReadPayloads" && x.Target == "orders/0/2");
        rig.Ring.Should().Contain(static x => x.Action == "SearchRecords" && x.Capability == "ReadPayloads" && x.Message!.EndsWith("; values read", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_value_search_without_ReadPayloads_is_refused_with_the_option()
    {
        await using KafkaSearchRig rig = new(payloads: false);
        SeedJson(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "orders");

        await SearchForAsync(page, "$.status = 'shipped'");

        page.WaitForAssertion(() => page.Find(".ms-k-note-warning").TextContent.Should().Contain("Reading values is not available here.").And.NotContain("KafkaOptions"));
        page.FindAll("table.ms-k-matches").Should().BeEmpty();
    }

    [Fact]
    public async Task A_key_search_whose_topic_refuses_values_shows_the_detail_without_one()
    {
        await using KafkaSearchRig rig = new(payloads: true);
        rig.Studio.Authorization.AllowKafka(static r => r.Capability != "ReadPayloads");
        SeedJson(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "orders");

        await SearchForAsync(page, "key = 'k2'");
        page.WaitForAssertion(() => Rows(page).Should().Equal("0 / 2"));
        await page.Find("table.ms-k-matches button.ms-btn-sm").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.Find(".ms-k-match-detail .ms-k-value").TextContent.Trim().Should().Be("The value of this record is not available to you."));
        page.Markup.Should().NotContain("customer-2");
        rig.Ring.Should().NotContain(static x => x.Capability == "ReadPayloads", "nothing was read of a value, so nothing is recorded as read");
    }

    [Fact]
    public async Task At_most_two_records_can_be_compared_and_each_value_view_is_recorded_once()
    {
        await using KafkaSearchRig rig = new(payloads: true);
        SeedJson(rig);
        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "orders");

        await SearchForAsync(page, "key ^= 'k'");
        page.WaitForAssertion(() => page.FindAll("table.ms-k-matches > tbody > tr.ms-table-row").Should().HaveCount(3));

        IElement[] boxes = [.. page.FindAll("table.ms-k-matches input[type=checkbox]")];
        await boxes[0].ChangeAsync(new ChangeEventArgs { Value = true });
        await page.FindAll("table.ms-k-matches input[type=checkbox]")[1].ChangeAsync(new ChangeEventArgs { Value = true });

        page.FindAll("table.ms-k-matches input[type=checkbox]").Count(static x => x.HasAttribute("disabled")).Should().Be(1, "the third is disabled once two are checked");

        page.Find(".ms-k-compare-bar button").TextContent.Should().Be("Compare 2 records");
        await page.Find(".ms-k-compare-bar button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-compare").Should().HaveCount(1));
        await page.Find(".ms-k-compare-header button").ClickAsync(new MouseEventArgs());
        await page.Find(".ms-k-compare-bar button").ClickAsync(new MouseEventArgs());

        rig.Ring.Count(static x => x.Action == "ViewRecord" && x.Capability == "ReadPayloads").Should().Be(2, "one value view per record in this circuit, however often it is compared");
    }

    [Fact]
    public async Task A_pruned_no_match_offers_Search_all_partitions_which_reads_every_partition()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Topic("pruned", t => t.Partitioner(KafkaPartitioner.Murmur2)));
        rig.Topic("pruned", 6);

        for (int i = 0; i < 4_000; i++)
        {
            string key = "k-" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            rig.Produce("pruned", KafkaPartitioner.Murmur2.Partition(Encoding.UTF8.GetBytes(key), 6), i / 6, key, new string('x', 100));
        }

        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "pruned");

        await SearchForAsync(page, "key = 'k-9999'");
        page.WaitForAssertion(() => page.FindAll(".ms-k-status").Should().HaveCount(1));

        page.Find("details.ms-k-verdicts li.ms-k-pruned").TextContent.Should().Contain("one partition: murmur2 maps the key to partition ").And.Contain(" of 6 (verified on ");
        page.Find(".ms-k-caveats").TextContent.Should().Contain("This search read only partition ").And.Contain(" of 6 of pruned (murmur2, verified on ");
        page.FindAll(".ms-k-progress-popover tbody tr").Should().HaveCount(1);
        rig.Ring.Single(static x => x.Action == "SearchRecords").Message.Should().Contain("; pruned to partition ");

        await page.FindAll(".ms-k-result-actions button").Single(static x => x.TextContent == "Search all partitions").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll(".ms-k-progress-popover tbody tr").Should().HaveCount(6));
        page.WaitForAssertion(() => page.FindAll(".ms-k-result-actions button").Should().NotContain(static x => x.TextContent == "Search all partitions"));
        rig.Ring.Count(static x => x.Action == "SearchRecords").Should().Be(2, "a new scan and a new audit entry");
    }

    [Fact]
    public async Task A_value_is_not_in_the_markup_until_its_check_has_answered_and_a_refusal_shows_the_sentence()
    {
        await using KafkaSearchRig rig = new(payloads: true);
        rig.Topic("orders");
        for (int n = 0; n < 3; n++)
        {
            rig.Produce("orders", 0, n, "k" + n, "{\"secret\":\"VALUE-SENTINEL-" + n + "\"}");
        }

        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "orders");
        await SearchForAsync(page, "key ^= 'k'");
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(3));

        // The view check's ReadPayloads question waits; the visitor clicks Details meanwhile.
        TaskCompletionSource<bool> gate = rig.Studio.Authorization.HoldKafka(static r => r.Capability == "ReadPayloads");
        Task click = page.Find("table.ms-k-matches button.ms-btn-sm").ClickAsync(new MouseEventArgs());

        page.FindAll(".ms-k-match-detail").Should().BeEmpty("the detail is drawn after the check, not before");
        page.Markup.Should().NotContain("VALUE-SENTINEL-0").And.NotContain("Record value");
        rig.Ring.Should().NotContain(static x => x.Action == "ViewRecord", "nothing is recorded as viewed until the check has answered");

        gate.SetResult(false);
        await click;

        page.WaitForAssertion(() => page.Find(".ms-k-match-detail .ms-k-value").TextContent.Trim().Should().Be("The value of this record is not available to you."));
        page.Markup.Should().NotContain("VALUE-SENTINEL-0").And.NotContain("Record value");
        rig.Ring.Should().NotContain(static x => x.Action == "ViewRecord" && x.Outcome == StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task An_open_records_detail_is_drawn_again_as_refused_when_a_compare_asks_the_gate_again_and_is_refused()
    {
        await using KafkaSearchRig rig = new(payloads: true);
        rig.Topic("orders");
        for (int n = 0; n < 3; n++)
        {
            rig.Produce("orders", 0, n, "k" + n, "{\"secret\":\"VALUE-SENTINEL-" + n + "\"}");
        }

        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "orders");
        await SearchForAsync(page, "key ^= 'k'");
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(3));

        // Open the first record while the value-view gate allows: its value is on screen.
        await page.FindAll("table.ms-k-matches tbody.ms-k-match")[0].QuerySelector("button[aria-expanded]")!.ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.Find(".ms-k-match-detail .ms-k-value").TextContent.Should().Contain("VALUE-SENTINEL-0"));

        // The host's policy now refuses values; comparing the first and the second record asks the gate again for both.
        rig.Studio.Authorization.AllowKafka(static r => r.Capability != "ReadPayloads");
        await page.FindAll("table.ms-k-matches tbody.ms-k-match")[0].QuerySelector("input[type=checkbox]")!.ChangeAsync(new ChangeEventArgs { Value = true });
        await page.FindAll("table.ms-k-matches tbody.ms-k-match")[1].QuerySelector("input[type=checkbox]")!.ChangeAsync(new ChangeEventArgs { Value = true });
        await page.Find(".ms-k-compare-bar button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-compare").Should().HaveCount(1));

        // The record that is still open says it is refused: the row is drawn again although nothing the row shows by itself has changed.
        page.WaitForAssertion(() => page.Find(".ms-k-match-detail .ms-k-value").TextContent.Trim().Should().Be("The value of this record is not available to you."));
        page.Markup.Should().NotContain("VALUE-SENTINEL-0");
    }

    [Fact]
    public async Task A_value_check_that_is_cancelled_while_the_page_lives_shows_no_value()
    {
        await using KafkaSearchRig rig = new(payloads: true);
        rig.Topic("orders");
        rig.Produce("orders", 0, 0, "k0", "{\"secret\":\"VALUE-SENTINEL-0\"}");

        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "orders");
        await SearchForAsync(page, "key ^= 'k'");
        page.WaitForAssertion(() => Rows(page).Should().HaveCount(1));

        // A host's policy that gives up (a timeout surfacing as a cancellation) while the visitor is still on the page.
        TaskCompletionSource<bool> gate = rig.Studio.Authorization.HoldKafka(static r => r.Capability == "ReadPayloads");
        Task click = page.Find("table.ms-k-matches button.ms-btn-sm").ClickAsync(new MouseEventArgs());

        gate.SetException(new OperationCanceledException("the host policy timed out"));
        await click;

        page.WaitForAssertion(() => page.Find(".ms-k-match-detail .ms-k-value").TextContent.Trim().Should().Be("The value of this record is not available to you."));
        page.Markup.Should().NotContain("VALUE-SENTINEL-0");
        rig.Ring.Should().NotContain(static x => x.Action == "ViewRecord" && x.Outcome == StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task Continue_after_Search_all_partitions_keeps_every_partition()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            o.Limits.MaxRecordsPerScan = 1_000;
            o.Limits.ConfirmAboveRecords = 1_000;
            o.Topic("pruned", t => t.Partitioner(KafkaPartitioner.Murmur2));
        });
        rig.Topic("pruned", 6);

        for (int i = 0; i < 12_000; i++)
        {
            string key = "k-" + i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture);
            rig.Produce("pruned", KafkaPartitioner.Murmur2.Partition(Encoding.UTF8.GetBytes(key), 6), i / 6, key, new string('x', 50));
        }

        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "pruned");

        async Task ConfirmAsync()
        {
            page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));
            await page.Find("dialog .ms-confirm-actions button.ms-btn-danger").ClickAsync(new MouseEventArgs());
        }

        await SearchForAsync(page, "key = 'k-99999'");
        await ConfirmAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-k-result-actions button").Should().Contain(static x => x.TextContent == "Search all partitions"));

        await page.FindAll(".ms-k-result-actions button").Single(static x => x.TextContent == "Search all partitions").ClickAsync(new MouseEventArgs());
        await ConfirmAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-k-result-actions button").Should().Contain(static x => x.TextContent == "Continue"));
        page.FindAll(".ms-k-progress-popover tbody tr").Should().HaveCount(6, "the search of every partition reads all six");

        await page.FindAll(".ms-k-result-actions button").Single(static x => x.TextContent == "Continue").ClickAsync(new MouseEventArgs());
        await ConfirmAsync();
        page.WaitForAssertion(() => page.Find(".ms-k-status").TextContent.Should().Contain("Continued after offsets read by the previous search"));

        page.Find("details.ms-k-verdicts").TextContent.Should().Contain("not pruned: you asked to search every partition", "Continue keeps the flag of the scan it continues");
        page.FindAll(".ms-k-progress-popover tbody tr").Should().HaveCount(6);
        page.Markup.Should().NotContain("This search read only partition");
    }

    [Fact]
    public async Task Continue_on_a_pruned_search_stays_pruned_and_still_offers_Search_all_partitions()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            o.Limits.MaxRecordsPerScan = 1_000;
            o.Limits.ConfirmAboveRecords = 1_000;
            o.Topic("pruned", t => t.Partitioner(KafkaPartitioner.Murmur2));
        });
        rig.Topic("pruned", 6);

        for (int i = 0; i < 12_000; i++)
        {
            string key = "k-" + i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture);
            rig.Produce("pruned", KafkaPartitioner.Murmur2.Partition(Encoding.UTF8.GetBytes(key), 6), i / 6, key, new string('x', 50));
        }

        IRenderedComponent<KafkaSearchPage> page = await OpenAsync(rig, "pruned");

        await SearchForAsync(page, "key = 'k-99999'");
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));
        await page.Find("dialog .ms-confirm-actions button.ms-btn-danger").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-result-actions button").Should().Contain(static x => x.TextContent == "Continue"));
        page.Find(".ms-k-caveats").TextContent.Should().Contain("This search read only partition ");

        // The page passes the in-memory cursor of the first scan, which carries its pruning: the continued scan reads the same one partition.
        await page.FindAll(".ms-k-result-actions button").Single(static x => x.TextContent == "Continue").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll("dialog").Should().HaveCount(1));
        await page.Find("dialog .ms-confirm-actions button.ms-btn-danger").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.Find(".ms-k-status").TextContent.Should().Contain("Continued after offsets read by the previous search"));
        page.Find(".ms-k-caveats").TextContent.Should().Contain("This search read only partition ").And.Contain(" of 6 of pruned (murmur2, verified on ");
        page.FindAll(".ms-k-progress-popover tbody tr").Should().HaveCount(1, "the continued scan reads only the pruned partition");
        page.FindAll(".ms-k-result-actions button").Should().Contain(static x => x.TextContent == "Search all partitions");
    }
}
