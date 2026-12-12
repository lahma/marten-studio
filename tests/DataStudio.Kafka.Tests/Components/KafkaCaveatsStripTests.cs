using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Shared;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// The caveats strip of the three workbench pages is three lines tall and scrolls inside, so a strip with more than three sentences says in its heading how many it
/// holds, and one with three or fewer says nothing of a count.
/// </summary>
public class KafkaCaveatsStripTests
{
    private static IRenderedComponent<KafkaCaveatsStrip> Render(BunitContext context, int count, string? title = null)
    {
        string[] caveats = [.. Enumerable.Range(1, count).Select(static x => "Sentence " + x)];

        return context.Render<KafkaCaveatsStrip>(parameters =>
        {
            parameters.Add(static p => p.Caveats, caveats);

            if (title is not null)
            {
                parameters.Add(static p => p.Title, title);
            }
        });
    }

    [Theory]
    [InlineData(1, "What this result does not cover")]
    [InlineData(3, "What this result does not cover")]
    [InlineData(4, "What this result does not cover (4)")]
    [InlineData(8, "What this result does not cover (8)")]
    public void The_heading_counts_the_sentences_only_when_there_are_more_than_three(int count, string heading)
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaCaveatsStrip> strip = Render(context, count);

        strip.Find("h2").TextContent.Should().Be(heading);
        IElement list = strip.Find("section > ul");
        list.GetAttribute("tabindex").Should().Be("0", "the list is what scrolls, so it is the tab stop (Safari does not make a scroller one)");
        list.GetAttribute("aria-labelledby").Should().Be(strip.Find("h2").Id, "the heading names the list");
        strip.Find("h2").Id.Should().NotBeNullOrEmpty();
        strip.Find("section").HasAttribute("tabindex").Should().BeFalse("the section scrolls nothing: one tab stop, not two");
        strip.Find("section").HasAttribute("aria-label").Should().BeFalse();
        strip.FindAll("li").Select(static x => x.TextContent).Should().Equal(Enumerable.Range(1, count).Select(static x => "Sentence " + x), "the order is the caller's");
    }

    [Fact]
    public void The_tails_own_title_is_counted_the_same_way()
    {
        using BunitContext context = new();

        Render(context, 5, "What this tail does not cover").Find("h2").TextContent.Should().Be("What this tail does not cover (5)");
    }

    [Fact]
    public void No_sentence_draws_nothing()
    {
        using BunitContext context = new();

        Render(context, 0).FindAll("section").Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(1, false)]
    [InlineData(5, false)]
    [InlineData(0, true)]
    public void The_strip_keeps_its_warning_tone_unless_it_is_told_none_of_its_sentences_is_one(int? warnings, bool quiet)
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaCaveatsStrip> strip = context.Render<KafkaCaveatsStrip>(parameters =>
        {
            parameters.Add(static p => p.Caveats, ["A note.", "Another note."]);

            if (warnings is { } count)
            {
                parameters.Add(static p => p.Warnings, count);
            }
        });

        strip.Find("section").ClassList.Contains("ms-k-caveats-quiet").Should().Be(quiet);
        strip.Find("section").ClassList.Should().Contain("ms-k-caveats");
        strip.Find("section > ul").GetAttribute("tabindex").Should().Be("0", "the heading, the focus and the name are the same in both tones");
        strip.Find("h2").TextContent.Should().Be("What this result does not cover");
        strip.FindAll("li").Should().HaveCount(2);
    }
}
