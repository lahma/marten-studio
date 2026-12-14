using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Shared;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-POLISH: the shell's one-sentence line (D55 rule 4), in its two kinds. A notice is the studio's own sentence that changes how to read the screen: drawn whole, never cut and never in a closed
/// fold, a plain line unless it has a body. A datum is text from the object: one line cut by the stylesheet, whole when it is opened.
/// </summary>
public class LineDisclosureTests
{
    private const string Sentence = "Over the last 12 minutes the statement checks watched: each statement's change between their first and latest samples.";

    private static RenderFragment Link => builder => builder.AddMarkupContent(0, "<a href=\"x\">the link</a>");

    [Fact]
    public void A_notice_with_no_body_is_a_plain_line_holding_the_whole_sentence()
    {
        using BunitContext context = new();

        IRenderedComponent<LineDisclosure> line = context.Render<LineDisclosure>(parameters => parameters
            .Add(x => x.Kind, LineDisclosure.Notice)
            .Add(x => x.Text, Sentence)
            .Add(x => x.Class, "ms-stmts-window"));

        line.FindAll("details").Should().BeEmpty("a notice with nothing to open is not a fold");
        IElement plain = line.Find("p");
        plain.ClassList.Should().Contain(["ms-line-disclosure", "ms-line-disclosure-notice", "ms-stmts-window"]);
        plain.TextContent.Should().Be(Sentence, "no word is added, and no space is left around it");
    }

    [Fact]
    public void A_notice_with_a_body_has_its_sentence_as_the_summary_and_only_the_body_opens()
    {
        using BunitContext context = new();

        IRenderedComponent<LineDisclosure> line = context.Render<LineDisclosure>(parameters => parameters
            .Add(x => x.Kind, LineDisclosure.Notice)
            .Add(x => x.Text, "The first part.")
            .Add(x => x.ChildContent, Link));

        IElement details = line.Find("details");
        details.ClassList.Should().Contain("ms-line-disclosure-notice").And.NotContain("ms-line-disclosure-datum");
        details.HasAttribute("open").Should().BeFalse();
        details.QuerySelector(":scope > summary > .ms-line-disclosure-text")!.TextContent.Should().Be("The first part.", "the sentence is on screen whatever the fold does");
        details.QuerySelector(":scope > a")!.TextContent.Should().Be("the link");
    }

    [Fact]
    public void A_datum_is_the_summary_of_a_details_drawn_closed_and_a_body_follows_it()
    {
        using BunitContext context = new();

        IRenderedComponent<LineDisclosure> line = context.Render<LineDisclosure>(parameters => parameters
            .Add(x => x.Kind, LineDisclosure.Datum)
            .Add(x => x.Text, "A table's comment.")
            .Add(x => x.Class, "ms-db-object-comment"));

        IElement details = line.Find("details");
        details.ClassList.Should().Contain(["ms-line-disclosure-datum", "ms-db-object-comment"]);
        details.HasAttribute("open").Should().BeFalse("it is one line until it is opened");
        details.QuerySelector(":scope > summary > .ms-line-disclosure-text")!.TextContent.Should().Be("A table's comment.");
        details.TextContent.Should().Be("A table's comment.");

        IRenderedComponent<LineDisclosure> open = context.Render<LineDisclosure>(parameters => parameters
            .Add(x => x.Text, "The first part.")
            .Add(x => x.Open, true)
            .Add(x => x.ChildContent, Link));
        open.Find("details").HasAttribute("open").Should().BeTrue();
        open.Find("details").ClassList.Should().Contain("ms-line-disclosure-datum", "datum is the default kind");
    }

    [Fact]
    public void A_kind_outside_the_fixed_set_is_refused()
    {
        using BunitContext context = new();

        Action render = () => context.Render<LineDisclosure>(parameters => parameters.Add(x => x.Kind, "banner").Add(x => x.Text, "x"));

        render.Should().Throw<ArgumentException>().WithMessage("*not a kind of line*");
    }
}
