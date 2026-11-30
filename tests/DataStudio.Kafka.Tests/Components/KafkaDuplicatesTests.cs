using Bunit;

using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Core.Correlation;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Tests.Correlation;
using DataStudio.Kafka.Tests.Support;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// The possible-duplicates panel (D-CORR decision 4) for records that carry no timestamp (310-D2: a <c>LogAppendTime</c> record read through Dekaf has none): the group's span and each copy's time say
/// "timestamp not available", never 1970, and a group with a timestamp still shows its span.
/// </summary>
public class KafkaDuplicatesTests
{
    private const string NotAvailable = "timestamp not available";

    private static KafkaMatch Copy(long offset, string id, bool timed) =>
        CorrelationRig.Match(
            CorrelationRig.Declare(),
            KafkaReadGrant.Envelope,
            "k" + offset,
            null,
            [("id", id)],
            "orders",
            offset,
            0,
            timed ? 1_700_000_000_000 + (offset * 1000) : 0,
            timed ? WireTimestampType.CreateTime : WireTimestampType.NotAvailable);

    private static async Task<IRenderedComponent<KafkaDuplicates>> RenderAsync(KafkaCatalogRig rig, params KafkaMatch[] matches)
    {
        await rig.Studio.Context.ReadyAsync();

        return rig.Studio.Context.Render<KafkaDuplicates>(p => p
            .Add(x => x.Groups, KafkaDuplicateFinder.Find(matches))
            .Add(x => x.Compared, matches.Length)
            .Add(x => x.Cluster, "test"));
    }

    [Fact]
    public async Task A_group_of_copies_with_no_timestamp_says_so_for_its_span_and_for_every_copy()
    {
        await using KafkaCatalogRig rig = new();

        IRenderedComponent<KafkaDuplicates> panel = await RenderAsync(rig, Copy(1, "m-1", timed: false), Copy(2, "m-1", timed: false));

        panel.FindAll("section.ms-k-duplicate-group").Should().ContainSingle();
        panel.Find("section.ms-k-duplicate-group p.ms-muted").TextContent.Trim().Should().Be(NotAvailable);
        panel.FindAll("section.ms-k-duplicate-group tbody tr").Select(static x => x.QuerySelectorAll("td")[0].TextContent.Trim()).Should().Equal(NotAvailable, NotAvailable);
        panel.Markup.Should().NotContain("1970");
    }

    [Fact]
    public async Task A_group_with_timestamps_shows_its_span_and_a_copy_with_none_says_so_beside_them()
    {
        await using KafkaCatalogRig rig = new();

        IRenderedComponent<KafkaDuplicates> panel = await RenderAsync(rig, Copy(1, "m-1", timed: true), Copy(2, "m-1", timed: true), Copy(3, "m-1", timed: false));

        string span = panel.Find("section.ms-k-duplicate-group p.ms-muted").TextContent;
        span.Should().Contain(" to ").And.NotContain(NotAvailable, "two of the copies have a time, and the span is theirs");
        string[] times = [.. panel.FindAll("section.ms-k-duplicate-group tbody tr").Select(static x => x.QuerySelectorAll("td")[0].TextContent.Trim())];
        times.Should().HaveCount(3);
        times[2].Should().Be(NotAvailable, "the copy with no timestamp is listed last");
        times.Take(2).Should().NotContain(NotAvailable);
    }
}
