using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Services;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>
/// The topic chooser is one line however many topics the cluster has (UX3-POLISH-2 2/5, D55's workbench rule): the chosen topics by name and the count in a native fold,
/// the checklist inside it, closed on a first visit, and the fold's state is the browser's, never the render's.
/// </summary>
public class KafkaTopicPickerTests
{
    private static string[] Topics(int count) => [.. Enumerable.Range(1, count).Select(static x => "topic-" + x.ToString("00", System.Globalization.CultureInfo.InvariantCulture))];

    private static IRenderedComponent<KafkaTopicPicker> Render(BunitContext context, string[] names, string[] selected, string verb = "search") =>
        context.Render<KafkaTopicPicker>(parameters => parameters
            .Add(static p => p.Names, names)
            .Add(static p => p.Selected, selected)
            .Add(static p => p.Verb, verb));

    [Theory]
    [InlineData(1, "topic-01")]
    [InlineData(3, "topic-01, topic-02, topic-03")]
    [InlineData(5, "topic-01, topic-02, topic-03 and 2 more")]
    public void The_summary_says_the_chosen_topics_by_name(int selected, string line)
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaTopicPicker> picker = Render(context, Topics(30), [.. Topics(30).Take(selected)]);

        picker.Find("details.ms-k-topics-fold > summary .ms-k-topics-line").TextContent.Should().Be(line);
        picker.Find("details.ms-k-topics-fold > summary .ms-k-topic-count").TextContent.Should().Be(KafkaText.TopicsSelected(selected));
    }

    /// <summary>With no topic ticked the count says so ("0 selected ..."), and the line that would say "No topic selected" is left out: nothing is said twice.</summary>
    [Fact]
    public void With_no_topic_ticked_the_count_is_the_summary_and_there_is_no_line_beside_it()
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaTopicPicker> picker = Render(context, Topics(30), []);

        picker.FindAll("summary .ms-k-topics-line").Should().BeEmpty();
        picker.Find("summary .ms-k-topic-count").TextContent.Should().Be(KafkaText.TopicsSelected(0));
    }

    /// <summary>The picker's own size does not follow the cluster's: 3 topics and 30 draw the same summary, and the checklist is inside the fold, not beside it.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(30)]
    [InlineData(250)]
    public void However_many_topics_there_are_the_chooser_is_one_summary_and_a_fold_with_the_checklist_in_it(int count)
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaTopicPicker> picker = Render(context, Topics(count), []);

        IElement fold = picker.Find("details.ms-k-topics-fold");
        fold.HasAttribute("open").Should().BeFalse("closed on a first visit, so a long list never stands above the result");
        fold.QuerySelectorAll(":scope > summary").Should().ContainSingle();
        picker.FindAll("fieldset.ms-k-topics > *").Select(static x => x.LocalName).Should().Equal("legend", "details");
        fold.QuerySelectorAll("label.ms-k-topic-option").Length.Should().Be(Math.Min(count, 200), "the checklist is in the fold, capped as it was");
        picker.FindAll("label.ms-k-topic-option").All(static x => x.Closest("details.ms-k-topics-fold") is not null).Should().BeTrue();
        picker.Find("summary").TextContent.Length.Should().BeLessThan(80, "one line of text whatever the number of topics");
    }

    [Theory]
    [InlineData("search")]
    [InlineData("follow")]
    public void The_browser_remembers_the_fold_under_a_key_of_its_own_a_page(string verb)
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaTopicPicker> picker = Render(context, Topics(4), [], verb);

        picker.Find("details.ms-k-topics-fold").GetAttribute("data-ms-remember").Should().Be("kafka.topics." + verb);
    }

    /// <summary>Blazor never writes the fold's open state: a tick leaves it as the visitor left it (the page re-draws the picker with its new selection).</summary>
    [Fact]
    public async Task A_tick_changes_the_summary_and_never_the_open_attribute()
    {
        using BunitContext context = new();
        List<string> selected = [];
        IRenderedComponent<KafkaTopicPicker> picker = context.Render<KafkaTopicPicker>(parameters => parameters
            .Add(static p => p.Names, Topics(6))
            .Add(static p => p.Selected, selected)
            .Add(static p => p.Verb, "search")
            .Add(static p => p.OnToggle, EventCallback.Factory.Create<(string Name, bool On)>(this, x => selected.Add(x.Name))));

        await picker.Find("label.ms-k-topic-option input").ChangeAsync(new ChangeEventArgs { Value = true });
        picker.Render();

        picker.Find("summary .ms-k-topics-line").TextContent.Should().Be("topic-01");
        picker.Find("details.ms-k-topics-fold").HasAttribute("open").Should().BeFalse();
    }

    [Fact]
    public void A_busy_page_disables_the_ticks_and_the_summary_still_says_the_topics()
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaTopicPicker> picker = context.Render<KafkaTopicPicker>(parameters => parameters
            .Add(static p => p.Names, Topics(4))
            .Add(static p => p.Selected, ["topic-02"])
            .Add(static p => p.Verb, "search")
            .Add(static p => p.Disabled, true));

        picker.Find("fieldset.ms-k-topics").HasAttribute("disabled").Should().BeTrue();
        picker.Find("summary .ms-k-topics-line").TextContent.Should().Be("topic-02");
    }
}
