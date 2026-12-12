using Bunit;

using DataStudio.Kafka.Components.Pages;
using DataStudio.Kafka.Tests.Support;

using Microsoft.AspNetCore.Components.Web;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>The caveats strip of Search and of Related records (UX3-KAFKA-ROWS 2/4): general notes about the window are a quiet panel, and a sentence that says something was not read keeps the warning tone.</summary>
public class KafkaCaveatTonePageTests
{
    private const string Window = "&topic=orders&from=2026-11-08T11%3A00%3A00Z&to=2026-11-08T13%3A00%3A00Z";

    private static async Task<IRenderedComponent<KafkaSearchPage>> SearchedAsync(KafkaSearchRig rig, int partitions = 1)
    {
        rig.Topic("orders", partitions);

        for (int partition = 0; partition < partitions; partition++)
        {
            for (int i = 0; i < 4; i++)
            {
                rig.Produce("orders", partition, i, "k" + i, "v" + i, ("correlation-id", "c-" + i));
            }
        }

        await rig.Studio.Context.ReadyAsync();
        rig.Studio.Navigation.Simulate("kafka/search?cluster=test" + Window, intercepted: false);
        IRenderedComponent<KafkaSearchPage> page = rig.Studio.Context.Render<KafkaSearchPage>();
        page.WaitForAssertion(() => page.FindAll("textarea.ms-k-predicate").Should().HaveCount(1));
        await page.Find(".ms-k-search-actions button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-k-caveats").Should().HaveCount(1));
        return page;
    }

    [Fact]
    public async Task A_search_that_read_everything_and_has_only_general_notes_draws_the_quiet_panel()
    {
        await using KafkaSearchRig rig = new();
        IRenderedComponent<KafkaSearchPage> page = await SearchedAsync(rig);

        page.Find(".ms-k-caveats").ClassList.Should().Contain("ms-k-caveats-quiet");
        page.Find(".ms-k-caveats h2").TextContent.Should().StartWith("What this result does not cover");
        page.FindAll(".ms-k-caveats li").Should().NotBeEmpty("the notes are still said");
    }

    [Fact]
    public async Task A_search_that_stopped_before_it_reached_every_partition_keeps_the_warning_tone()
    {
        await using KafkaSearchRig rig = new(engine: o => o.Limits.MaxMatches = 1);
        IRenderedComponent<KafkaSearchPage> page = await SearchedAsync(rig, partitions: 3);

        page.WaitForAssertion(() => page.Find(".ms-k-caveats").TextContent.Should().MatchRegex("stopped before its end|not reached"));
        page.Find(".ms-k-caveats").ClassList.Should().NotContain("ms-k-caveats-quiet", "a partition that was not read to its end is something the visitor must not miss");
    }
}
