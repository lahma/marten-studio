using AngleSharp.Dom;

using Bunit;

using DataStudio.Kafka.Components.Shared;
using DataStudio.Kafka.Services;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Kafka.Tests.Components;

/// <summary>UX3-POLISH-2 2/5 (D55 rule 4): the isolation option's note is a hint beside the checkbox, word for word, and the checkbox names it.</summary>
public class KafkaIsolationOptionTests
{
    [Fact]
    public void The_note_is_a_hint_beside_the_checkbox_with_the_sentence_unchanged_and_the_checkbox_names_it()
    {
        using BunitContext context = new();
        IRenderedComponent<KafkaIsolationOption> option = context.Render<KafkaIsolationOption>(parameters => parameters.Add(static p => p.Value, false));

        IElement label = option.Find("label.ms-k-isolation");
        label.TextContent.Trim().Should().Be("Include uncommitted records", "the sentence is not inside the label any more");
        label.QuerySelector(".ms-hint").Should().BeNull("a hint never stands inside a label");

        IElement hint = option.Find(".ms-k-isolation-row > .ms-hint");
        hint.QuerySelector("button")!.GetAttribute("aria-label").Should().Be(KafkaSearchText.UncommittedHintLabel);
        hint.QuerySelector("[popover]")!.TextContent.Should().Be(KafkaText.UncommittedHelp, "word for word");

        string? note = hint.QuerySelector("[popover]")!.Id;
        note.Should().NotBeNullOrEmpty();
        label.QuerySelector("input")!.GetAttribute("aria-describedby").Should().Be(note, "the control names its note");
    }

    [Fact]
    public async Task A_change_is_reported_and_a_busy_page_disables_the_checkbox()
    {
        using BunitContext context = new();
        bool? reported = null;
        IRenderedComponent<KafkaIsolationOption> option = context.Render<KafkaIsolationOption>(parameters => parameters
            .Add(static p => p.Value, false)
            .Add(static p => p.ValueChanged, EventCallback.Factory.Create<bool>(this, v => reported = v)));

        await option.Find("input").ChangeAsync(new ChangeEventArgs { Value = true });
        reported.Should().BeTrue();

        IRenderedComponent<KafkaIsolationOption> busy = context.Render<KafkaIsolationOption>(parameters => parameters.Add(static p => p.Disabled, true));
        busy.Find("input").HasAttribute("disabled").Should().BeTrue();
    }
}
