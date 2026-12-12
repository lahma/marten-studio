using System.Text.RegularExpressions;

using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Shared;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-KIT: the "i" button that opens a note about one control (D55 rule 4), placed by an anchor of its own like a menu.
/// </summary>
public class InfoHintTests
{
    private static RenderFragment Text(string html) => builder => builder.AddMarkupContent(0, html);

    private static IRenderedComponent<InfoHint> Render(BunitContext context) =>
        context.Render<InfoHint>(parameters => parameters
            .Add(x => x.Label, "About read-only")
            .Add(x => x.ChildContent, Text("The statement runs in a <code>READ ONLY</code> transaction.")));

    [Fact]
    public void The_button_is_named_and_opens_the_note()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = Render(context);

        IElement button = hint.Find("button.ms-hint-button");
        button.GetAttribute("aria-label").Should().Be("About read-only");
        button.GetAttribute("title").Should().Be("About read-only");
        button.GetAttribute("type").Should().Be("button");
        button.QuerySelector("svg")!.GetAttribute("aria-hidden").Should().Be("true");

        IElement popover = hint.Find(".ms-hint-popover");
        button.GetAttribute("popovertarget").Should().Be(popover.Id);
        popover.GetAttribute("popover").Should().Be("auto");
        popover.GetAttribute("role").Should().Be("note");
        popover.TextContent.Should().Contain("READ ONLY");
        popover.QuerySelector("code").Should().NotBeNull();
    }

    [Fact]
    public void With_a_text_the_button_shows_it_before_the_icon_as_one_text_button_and_the_label_stays_its_name()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = context.Render<InfoHint>(parameters => parameters
            .Add(x => x.Label, "About the read-only transaction")
            .Add(x => x.Text, "read-only")
            .Add(x => x.ChildContent, Text("note")));

        IElement button = hint.Find("button");
        button.ClassList.Should().Contain("ms-hint-button").And.Contain("ms-hint-button-text");
        button.GetAttribute("aria-label").Should().Be("About the read-only transaction");
        button.FirstElementChild!.ClassList.Should().Contain("ms-hint-text");
        button.FirstElementChild.TextContent.Should().Be("read-only");
        button.LastElementChild!.TagName.Should().Be("svg", "the icon follows the text");
        hint.FindAll("button").Should().ContainSingle("it is one control, not a label and a button");
    }

    /// <summary>WCAG 2.5.3: what the button shows is part of what it is called, so that "click read-only" finds it.</summary>
    [Fact]
    public void A_visible_text_must_be_part_of_the_label_and_a_hint_that_breaks_it_throws()
    {
        using BunitContext context = new();

        Action wrong = () => context.Render<InfoHint>(parameters => parameters
            .Add(x => x.Label, "How the clause is applied")
            .Add(x => x.Text, "read-only")
            .Add(x => x.ChildContent, Text("note")));

        wrong.Should().Throw<InvalidOperationException>().WithMessage("*must contain the visible Text*");

        IRenderedComponent<InfoHint> same = context.Render<InfoHint>(parameters => parameters
            .Add(x => x.Label, "About the Read-Only transaction")
            .Add(x => x.Text, "read-only")
            .Add(x => x.ChildContent, Text("note")));

        same.Find("button").GetAttribute("aria-label").Should().Contain("Read-Only", "the comparison ignores case");
    }

    [Fact]
    public void Without_a_text_the_button_is_the_icon_alone()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = Render(context);

        hint.Find("button").ClassList.Should().NotContain("ms-hint-button-text");
        hint.FindAll(".ms-hint-text").Should().BeEmpty();
        hint.Find("button").Children.Should().ContainSingle().Which.TagName.Should().Be("svg");
    }

    [Fact]
    public void Both_elements_are_spans_so_a_hint_may_stand_in_a_paragraph()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = Render(context);

        hint.Find(".ms-hint").TagName.Should().Be("SPAN");
        hint.Find(".ms-hint-popover").TagName.Should().Be("SPAN");
    }

    [Fact]
    public void The_button_is_the_anchor_of_its_own_popover()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = Render(context);

        string anchor = Regex.Match(hint.Find("button.ms-hint-button").GetAttribute("style")!, @"anchor-name:\s*(?<name>--[A-Za-z0-9_-]+)").Groups["name"].Value;
        string placed = Regex.Match(hint.Find(".ms-hint-popover").GetAttribute("style")!, @"position-anchor:\s*(?<name>--[A-Za-z0-9_-]+)").Groups["name"].Value;

        anchor.Should().NotBeEmpty();
        placed.Should().Be(anchor);
    }

    [Fact]
    public void Two_hints_share_neither_an_id_nor_an_anchor()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> first = Render(context);
        IRenderedComponent<InfoHint> second = Render(context);

        first.Find(".ms-hint-popover").Id.Should().NotBe(second.Find(".ms-hint-popover").Id);
        first.Find("button").Id.Should().NotBe(second.Find("button").Id);
        first.Find("button").GetAttribute("style").Should().NotBe(second.Find("button").GetAttribute("style"));
        Regex.IsMatch(first.Find(".ms-hint-popover").Id ?? string.Empty, "^ms-hint-[0-9a-f]{8}$").Should().BeTrue();
    }

    /// <summary>The note's id may be named by the caller, so the control the note is about can name it in <c>aria-describedby</c>.</summary>
    [Fact]
    public void With_a_NoteId_the_panel_carries_it_and_the_button_targets_it_and_the_anchor_stays_generated()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = context.Render<InfoHint>(parameters => parameters
            .Add(x => x.Label, "About the timeout")
            .Add(x => x.NoteId, "ms-plan-timeout-note")
            .Add(x => x.ChildContent, Text("note")));

        IElement button = hint.Find("button.ms-hint-button");
        IElement panel = hint.Find(".ms-hint-popover");
        panel.Id.Should().Be("ms-plan-timeout-note");
        button.GetAttribute("popovertarget").Should().Be("ms-plan-timeout-note");

        // The button's own id and the anchor are the generated ones, never the caller's; button and panel still agree on the anchor.
        Regex.IsMatch(button.Id!, "^ms-hint-[0-9a-f]{8}-button$").Should().BeTrue();
        string anchor = Regex.Match(button.GetAttribute("style")!, @"anchor-name:\s*(?<name>--[A-Za-z0-9_-]+)").Groups["name"].Value;
        string placed = Regex.Match(panel.GetAttribute("style")!, @"position-anchor:\s*(?<name>--[A-Za-z0-9_-]+)").Groups["name"].Value;
        anchor.Should().Be("--" + button.Id);
        placed.Should().Be(anchor);
    }

    /// <summary>A caller's id may hold what a CSS dashed identifier cannot: the anchor must not be made from it.</summary>
    [Fact]
    public void A_NoteId_that_is_not_a_valid_CSS_ident_still_gives_a_valid_anchor_and_the_panel_keeps_the_callers_id()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = context.Render<InfoHint>(parameters => parameters
            .Add(x => x.Label, "About it")
            .Add(x => x.NoteId, "a.b:c")
            .Add(x => x.ChildContent, Text("note")));

        hint.Find(".ms-hint-popover").Id.Should().Be("a.b:c");
        hint.Find("button.ms-hint-button").GetAttribute("popovertarget").Should().Be("a.b:c");

        string anchor = Regex.Match(hint.Find("button.ms-hint-button").GetAttribute("style")!, @"anchor-name:\s*(?<name>[^;]+)").Groups["name"].Value.Trim();
        string placed = Regex.Match(hint.Find(".ms-hint-popover").GetAttribute("style")!, @"position-anchor:\s*(?<name>[^;]+)").Groups["name"].Value.Trim();
        Regex.IsMatch(anchor, "^--ms-hint-[0-9a-f]{8}-button$").Should().BeTrue("a dashed identifier made of the generated id only");
        placed.Should().Be(anchor);
    }

    [Fact]
    public void Without_a_NoteId_the_generated_one_is_used_and_the_button_and_the_panel_agree()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> hint = Render(context);

        string id = hint.Find(".ms-hint-popover").Id!;
        Regex.IsMatch(id, "^ms-hint-[0-9a-f]{8}$").Should().BeTrue();
        hint.Find("button.ms-hint-button").GetAttribute("popovertarget").Should().Be(id);
    }

    [Fact]
    public void Two_hints_without_a_NoteId_still_get_different_ids_beside_one_that_names_its_own()
    {
        using BunitContext context = new();
        IRenderedComponent<InfoHint> first = Render(context);
        IRenderedComponent<InfoHint> second = Render(context);
        IRenderedComponent<InfoHint> named = context.Render<InfoHint>(parameters => parameters
            .Add(x => x.Label, "About it")
            .Add(x => x.NoteId, "my-note")
            .Add(x => x.ChildContent, Text("note")));

        string[] ids = [first.Find(".ms-hint-popover").Id!, second.Find(".ms-hint-popover").Id!, named.Find(".ms-hint-popover").Id!];
        ids.Should().OnlyHaveUniqueItems();
        ids[2].Should().Be("my-note");
    }
}
