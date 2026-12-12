using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// A match is two lines (UX3-KAFKA-ROWS 1/4): on Search, Related records and the live tail one record is one <c>tbody.ms-k-match</c> with a facts row and a fields row,
/// the Correlation column is gone and its chips stand on the fields row under a hidden label, a record with no chip has one row, and an open Details row is inside the
/// record's own tbody.
/// </summary>
public class KafkaMatchRowsTests
{
    private const string SearchWindow = "&topic=orders&from=2026-11-08T11%3A00%3A00Z&to=2026-11-08T13%3A00%3A00Z";

    private const string RelatedWindow = "&from=2026-11-08T11%3A00%3A00Z&to=2026-11-08T13%3A00%3A00Z";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static async Task<IRenderedComponent<KafkaSearchPage>> SearchedAsync(KafkaSearchRig rig)
    {
        rig.Topic("orders");
        rig.Produce("orders", 0, 0, "k0", "v0", ("correlation-id", "c-0"), ("id", "m-0"));
        rig.Produce("orders", 0, 1, "k1", "v1", ("correlation-id", "c-1"));
        rig.Produce("orders", 0, 2, null, "v2");

        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/search?cluster=test" + SearchWindow, intercepted: false);
        IRenderedComponent<KafkaSearchPage> page = rig.Studio.Context.Render<KafkaSearchPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate").Should().HaveCount(1));
        await page.Find(".ms-k-search-actions button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll("table.ms-k-matches tbody.ms-k-match").Should().HaveCount(3));
        return page;
    }

    [Fact]
    public async Task Search_draws_a_record_as_one_tbody_with_a_facts_row_and_a_fields_row_and_has_no_Correlation_column()
    {
        await using KafkaSearchRig rig = new();
        IRenderedComponent<KafkaSearchPage> page = await SearchedAsync(rig);

        page.FindAll("table.ms-k-matches > thead th").Select(static x => x.TextContent.Trim()).Should().Equal("Time", "Topic", "Partition / offset", "Key", "Type", "Size", "Details", "Compare");
        page.FindAll("table.ms-k-matches > tbody").Should().OnlyContain(static x => x.ClassList.Contains("ms-k-match"), "every record is a tbody of its own");

        IElement[] records = [.. page.FindAll("table.ms-k-matches > tbody.ms-k-match")];
        foreach (IElement record in records.Where(static x => x.QuerySelectorAll("tr.ms-k-match-fields").Length > 0))
        {
            record.Children.Select(static x => x.ClassList.Contains("ms-k-match-facts") ? "facts" : "fields").Should().Equal("facts", "fields");
            record.QuerySelector("tr.ms-k-match-facts")!.QuerySelectorAll("td").Should().HaveCount(8, "time, topic, position, key, type, size, the actions, compare");
            IElement cell = record.QuerySelector("tr.ms-k-match-fields > td")!;
            cell.GetAttribute("colspan").Should().Be("8", "the fields row spans every column");
            cell.QuerySelector(".ms-sr-only")!.TextContent.Should().Be("Correlation fields: ", "a screen reader that lands in a cell with no column header knows what it is");
            cell.QuerySelectorAll("button.ms-chip.ms-k-chip").Should().NotBeEmpty("a chip is still a button that fills the predicate");
        }

        records[0].QuerySelectorAll("button.ms-k-chip").Select(static x => x.GetAttribute("title")).Should().Contain("c-0");
    }

    [Fact]
    public async Task A_record_with_no_chip_draws_one_row_and_no_fields_row()
    {
        await using KafkaSearchRig rig = new();
        IRenderedComponent<KafkaSearchPage> page = await SearchedAsync(rig);

        IElement[] bare = [.. page.FindAll("table.ms-k-matches > tbody.ms-k-match").Where(static x => x.QuerySelector(".ms-k-chip") is null)];

        bare.Should().HaveCount(1);
        bare[0].Children.Should().ContainSingle().Which.ClassList.Should().Contain("ms-k-match-facts");
        bare[0].QuerySelector("tr.ms-k-match-fields").Should().BeNull();
    }

    [Fact]
    public async Task Details_opens_its_row_inside_the_same_tbody_and_closes_again()
    {
        await using KafkaSearchRig rig = new();
        IRenderedComponent<KafkaSearchPage> page = await SearchedAsync(rig);
        IElement first = page.FindAll("table.ms-k-matches > tbody.ms-k-match")[0];
        first.QuerySelector("tr.ms-k-match-detail").Should().BeNull();

        await first.QuerySelector("button[aria-expanded]")!.ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll("table.ms-k-matches tbody.ms-k-match")[0].Children.Should().HaveCount(3));
        IElement open = page.FindAll("table.ms-k-matches tbody.ms-k-match")[0];
        open.Children.Select(static x => x.ClassList.Contains("ms-k-match-detail") ? "detail" : x.ClassList.Contains("ms-k-match-fields") ? "fields" : "facts").Should().Equal("facts", "fields", "detail");
        open.QuerySelector("tr.ms-k-match-detail > td")!.GetAttribute("colspan").Should().Be("8");
        open.QuerySelector(".ms-k-record-detail").Should().NotBeNull();
        open.QuerySelector("button[aria-expanded]")!.GetAttribute("aria-expanded").Should().Be("true");
        page.FindAll("table.ms-k-matches > tbody").Should().HaveCount(3, "the details row did not make a tbody of its own");

        await open.QuerySelector("button[aria-expanded]")!.ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll("table.ms-k-matches tbody.ms-k-match")[0].QuerySelector("tr.ms-k-match-detail").Should().BeNull());
    }

    [Fact]
    public async Task Compare_still_chooses_two_records_from_the_facts_row()
    {
        await using KafkaSearchRig rig = new();
        IRenderedComponent<KafkaSearchPage> page = await SearchedAsync(rig);

        await page.FindAll("table.ms-k-matches tbody.ms-k-match")[0].QuerySelector("input[type=checkbox]")!.ChangeAsync(new ChangeEventArgs { Value = true });
        await page.FindAll("table.ms-k-matches tbody.ms-k-match")[1].QuerySelector("input[type=checkbox]")!.ChangeAsync(new ChangeEventArgs { Value = true });

        page.WaitForAssertion(() => page.Find(".ms-k-compare-bar button").HasAttribute("disabled").Should().BeFalse("two records are checked"));
        page.FindAll("table.ms-k-matches tbody.ms-k-match")[2].QuerySelector("input[type=checkbox]")!.HasAttribute("disabled").Should().BeTrue("a third is refused");
    }

    [Fact]
    public async Task Related_records_draws_the_same_two_lines_with_the_anchor_on_the_tbody_and_no_Correlation_column()
    {
        await using KafkaSearchRig rig = new(engine: o =>
        {
            o.Topic("orders.in", _ => { });
            o.Topic("orders.out", _ => { });
        });
        rig.Topic("orders.in");
        rig.Topic("orders.out");
        rig.Produce("orders.in", 0, 10, "k", "v", ("correlation-id", "c-1"), ("id", "m-1"));
        rig.Produce("orders.out", 0, 20, "k", "v", ("correlation-id", "c-1"), ("conversation-id", "m-1"));

        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/related?cluster=test&topic=orders.in&partition=0&offset=0" + RelatedWindow, intercepted: false);
        IRenderedComponent<KafkaRelatedPage> page = rig.Studio.Context.Render<KafkaRelatedPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-k-keys").Should().NotBeEmpty());
        await page.Find(".ms-k-search-actions button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll("table.ms-k-related-matches > tbody.ms-k-match").Should().HaveCount(2));

        page.FindAll("table.ms-k-related-matches > thead th").Select(static x => x.TextContent.Trim()).Should().Equal("Time", "Topic", "Partition / offset", "Type", "Matched by");
        IElement[] records = [.. page.FindAll("table.ms-k-related-matches > tbody.ms-k-match")];
        records[0].ClassList.Should().Contain("ms-k-anchor-row", "the highlight is on the record's tbody, so that it covers both rows");
        records[1].ClassList.Should().NotContain("ms-k-anchor-row");
        records[0].QuerySelector("tr.ms-k-match-facts")!.GetAttribute("aria-current").Should().Be("true");

        foreach (IElement record in records)
        {
            record.Children.Select(static x => x.ClassList.Contains("ms-k-match-facts") ? "facts" : "fields").Should().Equal("facts", "fields");
            record.QuerySelector("tr.ms-k-match-facts")!.QuerySelectorAll("td").Should().HaveCount(5);
            record.QuerySelector("tr.ms-k-match-fields > td")!.GetAttribute("colspan").Should().Be("5");
            record.QuerySelector("tr.ms-k-match-fields .ms-sr-only")!.TextContent.Should().Be("Correlation fields: ");
            record.QuerySelectorAll("button").Should().BeEmpty("the chips of Related records are text, as they were");
            record.QuerySelectorAll("span.ms-chip.ms-k-chip").Should().NotBeEmpty();
        }
    }

    [Fact]
    public async Task The_live_tail_draws_the_same_two_lines_without_a_compare_box()
    {
        await using KafkaSearchRig rig = new(studio: o => o.Capabilities.LiveTail = true, traceCircuit: true);
        rig.Topic("orders");
        rig.Produce("orders", 0, 0, "k0", "v0");

        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/tail?cluster=test&topics=orders", intercepted: false);
        IRenderedComponent<KafkaTailPage> page = rig.Studio.Context.Render<KafkaTailPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate").Should().HaveCount(1), Wait);

        Task start = page.FindAll("button").Single(static x => x.TextContent.Trim() == "Start").ClickAsync(new MouseEventArgs());

        try
        {
            page.WaitForAssertion(() => page.Find(".ms-k-tail-chip-live").TextContent.Should().Be("1 live"), Wait);
            rig.Produce("orders", 0, 10, "n1", "x", ("correlation-id", "c-9"));
            page.WaitForAssertion(() => page.FindAll("table.ms-k-tail-matches > tbody.ms-k-match").Should().HaveCount(1), Wait);

            page.FindAll("table.ms-k-tail-matches > thead th").Select(static x => x.TextContent.Trim()).Should().Equal("Time", "Topic", "Partition / offset", "Key", "Type", "Size", "Details");
            IElement record = page.Find("table.ms-k-tail-matches > tbody.ms-k-match");
            record.QuerySelector("tr.ms-k-match-facts")!.QuerySelectorAll("td").Should().HaveCount(7);
            record.QuerySelector("tr.ms-k-match-fields > td")!.GetAttribute("colspan").Should().Be("7");
            record.QuerySelectorAll("input[type=checkbox]").Should().BeEmpty();
            record.QuerySelector(".ms-k-chip")!.GetAttribute("title").Should().Be("c-9");
        }
        finally
        {
            await page.FindAll("button").Single(static x => x.TextContent.Trim() == "Stop").ClickAsync(new MouseEventArgs());
            await start.Bounded();
        }
    }

    [Fact]
    public async Task A_row_is_drawn_again_only_when_what_it_shows_changed()
    {
        await using KafkaSearchRig rig = new();
        IRenderedComponent<KafkaSearchPage> page = await SearchedAsync(rig);
        IReadOnlyList<IRenderedComponent<KafkaMatchRows>> rows = page.FindComponents<KafkaMatchRows>();
        rows.Should().HaveCount(3);

        int[] before = [.. rows.Select(static x => x.RenderCount)];

        // Details of the first record: only that row's state changed (the page itself is drawn, with new callbacks and a new Details fragment for every row).
        await page.FindAll("table.ms-k-matches tbody.ms-k-match")[0].QuerySelector("button[aria-expanded]")!.ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll("tr.ms-k-match-detail").Should().HaveCount(1));
        int[] afterDetails = [.. page.FindComponents<KafkaMatchRows>().Select(static x => x.RenderCount)];

        afterDetails[0].Should().BeGreaterThan(before[0], "the row that opened is drawn again");
        afterDetails[1..].Should().Equal(before[1..], "the others show what they showed");

        // One record checked for Compare: its row changes; the others do not (two are not yet chosen, so no box is disabled).
        await page.FindAll("table.ms-k-matches tbody.ms-k-match")[1].QuerySelector("input[type=checkbox]")!.ChangeAsync(new ChangeEventArgs { Value = true });
        int[] afterCompare = [.. page.FindComponents<KafkaMatchRows>().Select(static x => x.RenderCount)];

        afterCompare[1].Should().BeGreaterThan(afterDetails[1]);
        afterCompare[0].Should().BeGreaterThan(afterDetails[0], "an open record is always drawn: its detail holds what the row's key cannot, such as a value refused later");
        afterCompare[2].Should().Be(afterDetails[2], "a closed row that shows what it showed is not drawn");
    }

    [Fact]
    public async Task A_batch_that_adds_one_row_to_the_live_tail_draws_one_row()
    {
        await using KafkaSearchRig rig = new(studio: o => o.Capabilities.LiveTail = true, traceCircuit: true);
        rig.Topic("orders");
        rig.Produce("orders", 0, 0, "k0", "v0");

        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/tail?cluster=test&topics=orders", intercepted: false);
        IRenderedComponent<KafkaTailPage> page = rig.Studio.Context.Render<KafkaTailPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate").Should().HaveCount(1), Wait);

        Task start = page.FindAll("button").Single(static x => x.TextContent.Trim() == "Start").ClickAsync(new MouseEventArgs());

        try
        {
            page.WaitForAssertion(() => page.Find(".ms-k-tail-chip-live").TextContent.Should().Be("1 live"), Wait);
            rig.Produce("orders", 0, 10, "n1", "x", ("correlation-id", "c-1"));
            rig.Produce("orders", 0, 11, "n2", "x", ("correlation-id", "c-2"));
            page.WaitForAssertion(() => page.FindComponents<KafkaMatchRows>().Should().HaveCount(2), Wait);

            int[] before = [.. page.FindComponents<KafkaMatchRows>().Select(static x => x.RenderCount)];

            rig.Produce("orders", 0, 12, "n3", "x", ("correlation-id", "c-3"));
            page.WaitForAssertion(() => page.FindComponents<KafkaMatchRows>().Should().HaveCount(3), Wait);

            IReadOnlyList<IRenderedComponent<KafkaMatchRows>> after = page.FindComponents<KafkaMatchRows>();
            after.Should().HaveCount(3);

            // The ring is newest first: the new row is the first one, and the two older rows were not drawn again by the batch that brought it.
            after[0].RenderCount.Should().Be(1, "the new row is drawn once");
            after.Skip(1).Select(static x => x.RenderCount).Should().Equal(before, "a batch that adds one row draws one row");
        }
        finally
        {
            await page.FindAll("button").Single(static x => x.TextContent.Trim() == "Stop").ClickAsync(new MouseEventArgs());
            await start.Bounded();
        }
    }
}
