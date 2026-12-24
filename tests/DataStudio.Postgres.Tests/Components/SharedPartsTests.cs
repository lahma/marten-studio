using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Shared;

using System.Runtime.ExceptionServices;

using Microsoft.AspNetCore.Components;
#pragma warning disable BL0006
using Microsoft.AspNetCore.Components.RenderTree;
#pragma warning restore BL0006
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-PARTS: the four shared parts of phases 2 and 3 (D55): FactLine and Fact, StatLinks and StatLink, FindingRow and Collapsible.
/// </summary>
public class SharedPartsTests
{
    private static RenderFragment Text(string html) => builder => builder.AddMarkupContent(0, html);

    private static RenderFragment Facts(params (string Value, string Label, string? Title, string? Href, bool LabelFirst)[] facts) => builder =>
    {
        foreach ((string value, string label, string? title, string? href, bool labelFirst) in facts)
        {
            builder.OpenComponent<Fact>(0);
            builder.AddComponentParameter(1, nameof(Fact.Value), value);
            builder.AddComponentParameter(2, nameof(Fact.Label), label);
            builder.AddComponentParameter(3, nameof(Fact.Title), title);
            builder.AddComponentParameter(4, nameof(Fact.Href), href);
            builder.AddComponentParameter(5, nameof(Fact.LabelFirst), labelFirst);
            builder.CloseComponent();
        }
    };

    [Fact]
    public async Task A_linked_facts_click_runs_its_callback_and_the_href_stays()
    {
        using BunitContext context = new();
        int clicks = 0;

        IRenderedComponent<Fact> fact = context.Render<Fact>(parameters => parameters
            .Add(x => x.Value, "1")
            .Add(x => x.Label, "critical")
            .Add(x => x.Href, "health#finding-d01")
            .Add(x => x.OnClick, EventCallback.Factory.Create(this, () => clicks++)));

        IElement link = fact.Find("a.ms-fact-link");
        link.GetAttribute("href").Should().Be("health#finding-d01", "a new tab and a copied link still work");

        await link.ClickAsync();

        clicks.Should().Be(1);
    }

    [Fact]
    public void A_note_is_a_hint_after_the_label_and_value_with_its_text_word_for_word_and_nothing_describes_by_it()
    {
        using BunitContext context = new();

        IRenderedComponent<Fact> fact = context.Render<Fact>(parameters => parameters
            .Add(x => x.Value, "self-hosted")
            .Add(x => x.Label, "platform")
            .Add(x => x.LabelFirst, true)
            .Add(x => x.Note, "self-hosted (no provider marker found)")
            .Add(x => x.NoteLabel, "About the platform"));

        IElement item = fact.Find("li.ms-fact");
        item.QuerySelector(".ms-hint-popover")!.TextContent.Should().Be("self-hosted (no provider marker found)");
        item.QuerySelector("button.ms-hint-button")!.GetAttribute("aria-label").Should().Be("About the platform");
        item.Children.Select(static x => x.ClassList.Contains("ms-hint") ? "hint" : x.ClassList.Contains("ms-fact-label") ? "label" : x.ClassList.Contains("ms-fact-value") ? "value" : "other")
            .Should().Equal("label", "value", "hint");
        fact.FindAll("[aria-describedby]").Should().BeEmpty("only a control that names the note is described by it");
        item.QuerySelector(".ms-hint-popover")!.Id.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void A_note_given_an_id_is_that_panel_so_a_control_can_name_it()
    {
        using BunitContext context = new();

        IRenderedComponent<Fact> fact = context.Render<Fact>(parameters => parameters
            .Add(x => x.Value, "off")
            .Add(x => x.Label, "data checksums")
            .Add(x => x.Note, "Pages are not checksummed.")
            .Add(x => x.NoteId, "ms-checksums-note"));

        fact.Find(".ms-hint-popover").Id.Should().Be("ms-checksums-note");
        fact.Find("button.ms-hint-button").GetAttribute("popovertarget").Should().Be("ms-checksums-note");
        fact.Find("button.ms-hint-button").GetAttribute("aria-label").Should().Be("About this value", "the default name");
    }

    [Fact]
    public void A_note_on_a_linked_fact_is_outside_its_link()
    {
        using BunitContext context = new();

        IRenderedComponent<Fact> fact = context.Render<Fact>(parameters => parameters
            .Add(x => x.Value, "3")
            .Add(x => x.Label, "chains")
            .Add(x => x.Href, "sessions?view=blocking")
            .Add(x => x.Note, "Counted at the last read."));

        fact.Find("a.ms-fact-link").QuerySelector(".ms-hint").Should().BeNull("a click on the note must not follow the link");
        fact.Find("li.ms-fact > .ms-hint .ms-hint-popover").TextContent.Should().Be("Counted at the last read.");
        fact.Find("a.ms-fact-link").TextContent.Should().Contain("3").And.Contain("chains");
    }

    [Fact]
    public void A_fact_without_a_note_draws_no_hint()
    {
        using BunitContext context = new();

        IRenderedComponent<Fact> fact = context.Render<Fact>(parameters => parameters
            .Add(x => x.Value, "1")
            .Add(x => x.Label, "stream")
            .Add(x => x.Note, string.Empty));

        fact.FindAll(".ms-hint").Should().BeEmpty();
    }

    [Fact]
    public void A_fact_with_no_href_is_not_a_link_whatever_its_callback()
    {
        using BunitContext context = new();

        IRenderedComponent<Fact> fact = context.Render<Fact>(parameters => parameters
            .Add(x => x.Value, "1")
            .Add(x => x.Label, "critical")
            .Add(x => x.OnClick, EventCallback.Factory.Create(this, () => { })));

        fact.FindAll("a").Should().BeEmpty();
        fact.Find("li.ms-fact").TextContent.Should().Contain("1").And.Contain("critical");
    }

    [Fact]
    public void A_linked_fact_with_no_callback_is_a_plain_link()
    {
        using BunitContext context = new();

        IRenderedComponent<Fact> fact = context.Render<Fact>(parameters => parameters
            .Add(x => x.Value, "1")
            .Add(x => x.Label, "critical")
            .Add(x => x.Href, "health#finding-d01"));

        fact.Find("a.ms-fact-link").GetAttribute("href").Should().Be("health#finding-d01");
        fact.Find("a.ms-fact-link").Attributes.Select(static x => x.Name).Should().NotContain(static x => x.Contains("onclick", StringComparison.Ordinal), "no handler is registered for a link that asked for none");
    }

    [Fact]
    public void A_fact_line_is_a_named_list_with_one_item_a_fact_value_first()
    {
        using BunitContext context = new();

        IRenderedComponent<FactLine> line = context.Render<FactLine>(parameters => parameters
            .Add(x => x.Label, "The store at a glance")
            .Add(x => x.ChildContent, Facts(("29", "streams", null, null, false), ("~71", "events", "An estimate", null, false))));

        IElement list = line.Find("ul.ms-fact-line");
        list.GetAttribute("role").Should().Be("list", "Safari drops the list semantics of a ul with no markers");
        list.GetAttribute("aria-label").Should().Be("The store at a glance");
        IReadOnlyList<IElement> items = line.FindAll("ul.ms-fact-line > li.ms-fact");
        items.Should().HaveCount(2);

        items[0].FirstElementChild!.ClassList.Should().Contain("ms-fact-value");
        items[0].FirstElementChild!.TextContent.Should().Be("29");
        items[0].TextContent.Should().Be("29 streams", "a space stands between the parts, so copied text is not \"29streams\"");
        items[0].LastElementChild!.ClassList.Should().Contain("ms-fact-label");
        items[0].LastElementChild!.TextContent.Should().Be("streams");
        items[0].HasAttribute("title").Should().BeFalse();
        items[1].GetAttribute("title").Should().Be("An estimate", "the title is on the item");
        items[0].QuerySelector("a").Should().BeNull("a fact without an Href links nowhere");
    }

    [Fact]
    public void A_fact_with_LabelFirst_draws_its_label_before_its_value()
    {
        using BunitContext context = new();

        IRenderedComponent<FactLine> line = context.Render<FactLine>(parameters => parameters
            .Add(x => x.Label, "Feed")
            .Add(x => x.ChildContent, Facts(("#71", "high water", null, null, true))));

        IElement item = line.Find("li.ms-fact");
        item.FirstElementChild!.ClassList.Should().Contain("ms-fact-label");
        item.LastElementChild!.ClassList.Should().Contain("ms-fact-value");
    }

    [Fact]
    public void A_fact_with_an_Href_holds_its_value_and_its_label_in_one_link()
    {
        using BunitContext context = new();

        IRenderedComponent<FactLine> line = context.Render<FactLine>(parameters => parameters
            .Add(x => x.Label, "Feed")
            .Add(x => x.ChildContent, Facts(("#71", "high water", null, "/marten/feed", true))));

        IElement link = line.Find("li.ms-fact > a");
        link.GetAttribute("href").Should().Be("/marten/feed");
        link.QuerySelector(".ms-fact-value")!.TextContent.Should().Be("#71");
        link.QuerySelector(".ms-fact-label")!.TextContent.Should().Be("high water");
        line.FindAll("li.ms-fact > a").Should().HaveCount(1);
    }

    private static RenderFragment StatLinkTiles((string Href, string Value, string Label, string? Tone)[] tiles) => builder =>
    {
        foreach ((string href, string value, string label, string? tone) in tiles)
        {
            builder.OpenComponent<StatLink>(0);
            builder.AddComponentParameter(1, nameof(StatLink.Href), href);
            builder.AddComponentParameter(2, nameof(StatLink.Value), value);
            builder.AddComponentParameter(3, nameof(StatLink.Label), label);
            if (tone is not null)
            {
                builder.AddComponentParameter(4, nameof(StatLink.Tone), tone);
            }

            builder.CloseComponent();
        }
    };

    [Fact]
    public void Stat_links_are_a_named_navigation_of_tiles_that_are_links()
    {
        using BunitContext context = new();

        IRenderedComponent<StatLinks> tiles = context.Render<StatLinks>(parameters => parameters
            .Add(x => x.Label, "Needs attention")
            .Add(x => x.ChildContent, StatLinkTiles([("/a", "3", "projections behind", "warning"), ("/b", "1", "dead letters", "danger"), ("/c", "29", "streams", null)])));

        tiles.Find("nav.ms-stat-tiles").GetAttribute("aria-label").Should().Be("Needs attention");
        IReadOnlyList<IElement> links = tiles.FindAll("nav.ms-stat-tiles > a.ms-stat-tile");
        links.Should().HaveCount(3);

        links[0].GetAttribute("href").Should().Be("/a");
        links[0].ClassList.Should().Contain("ms-stat-tile-warning");
        links[0].QuerySelector(".ms-stat-tile-value")!.TextContent.Should().Be("3");
        links[0].QuerySelector(".ms-stat-tile-label")!.TextContent.Should().Be("projections behind");
        links[1].ClassList.Should().Contain("ms-stat-tile-danger");

        links[2].ClassList.Should().BeEquivalentTo(["ms-stat-tile"], "a neutral tile carries no tone class");
    }

    [Fact]
    public void An_unknown_tone_throws()
    {
        using BunitContext context = new();

        Action render = () => context.Render<StatLink>(parameters => parameters
            .Add(x => x.Href, "/a")
            .Add(x => x.Value, "1")
            .Add(x => x.Label, "x")
            .Add(x => x.Tone, "purple"));

        render.Should().Throw<ArgumentException>().WithMessage("*purple*");
    }

    [Theory]
    [InlineData("critical")]
    [InlineData("warning")]
    [InlineData("info")]
    [InlineData("ok")]
    public void A_finding_row_is_a_closed_details_whose_summary_says_the_severity_in_words(string severity)
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Id, "finding-1")
            .Add(x => x.Severity, severity)
            .Add(x => x.SeverityLabel, "The word")
            .Add(x => x.Code, "T24")
            .Add(x => x.Subject, "studio_sample.demo_bloat")
            .Add(x => x.Summary, "Autovacuum is switched off")
            .Add(x => x.Trailing, Text("<span class=\"chip\">2 tables</span>"))
            .Add(x => x.ChildContent, Text("<p class=\"inside\">The body.</p>")));

        IElement details = row.Find("details.ms-finding-row");
        details.Id.Should().Be("finding-1");
        details.ClassList.Should().Contain("ms-finding-" + severity);
        details.HasAttribute("open").Should().BeFalse();

        IElement summary = details.Children[0];
        summary.TagName.Should().Be("SUMMARY");
        summary.QuerySelector(".ms-finding-severity")!.TextContent.Should().Be("The word", "colour is never alone");
        summary.QuerySelector("code.ms-finding-code")!.TextContent.Should().Be("T24");
        summary.QuerySelector(".ms-finding-subject")!.TextContent.Should().Be("studio_sample.demo_bloat");
        summary.QuerySelector(".ms-finding-summary")!.TextContent.Should().Be("Autovacuum is switched off");
        summary.QuerySelector(".chip")!.TextContent.Should().Be("2 tables");

        details.QuerySelector(":scope > .ms-finding-body > .inside")!.TextContent.Should().Be("The body.");
        summary.QuerySelector(".inside").Should().BeNull("the body is outside the summary line");
    }

    [Fact]
    public void A_finding_row_without_a_code_a_subject_or_a_trailing_part_draws_none_of_them()
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "ok")
            .Add(x => x.SeverityLabel, "OK")
            .Add(x => x.Summary, "Fine"));

        row.FindAll(".ms-finding-code").Should().BeEmpty();
        row.FindAll(".ms-finding-subject").Should().BeEmpty();
        row.FindAll(".ms-finding-trailing").Should().BeEmpty();
        row.Find("details").HasAttribute("id").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void A_heading_level_wraps_the_subject_and_the_summary_in_a_heading_inside_the_summary(int level)
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "warning")
            .Add(x => x.SeverityLabel, "Warning")
            .Add(x => x.Code, "T24")
            .Add(x => x.Subject, "studio_sample.demo_bloat")
            .Add(x => x.Summary, "Autovacuum is switched off")
            .Add(x => x.Trailing, Text("<span class=\"chip\">2 tables</span>"))
            .Add(x => x.HeadingLevel, level));

        IElement summary = row.Find("details > summary");
        IElement heading = summary.QuerySelector(":scope > h" + level)!;
        heading.ClassList.Should().Contain("ms-finding-heading");
        heading.QuerySelector(".ms-finding-subject")!.TextContent.Should().Be("studio_sample.demo_bloat");
        heading.QuerySelector(".ms-finding-summary")!.TextContent.Should().Be("Autovacuum is switched off");

        summary.QuerySelector(":scope > .ms-finding-severity").Should().NotBeNull("the severity and the code stay outside the heading, as chips of the line");
        summary.QuerySelector(":scope > code.ms-finding-code").Should().NotBeNull();
        heading.QuerySelector(".chip, .ms-finding-severity, .ms-finding-code").Should().BeNull();
        summary.QuerySelector(":scope > .ms-finding-trailing .chip").Should().NotBeNull();
    }

    [Fact]
    public void Without_a_heading_level_a_finding_row_draws_no_heading()
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "ok")
            .Add(x => x.SeverityLabel, "OK")
            .Add(x => x.Summary, "Fine"));

        row.FindAll(".ms-finding-heading").Should().BeEmpty();
        row.FindAll("h1, h2, h3, h4, h5, h6").Should().BeEmpty();
        row.Find("summary > .ms-finding-summary").TextContent.Should().Be("Fine");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(-1)]
    public void A_heading_level_outside_two_to_six_throws(int level)
    {
        using BunitContext context = new();

        Action render = () => context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "ok")
            .Add(x => x.SeverityLabel, "OK")
            .Add(x => x.Summary, "Fine")
            .Add(x => x.HeadingLevel, level));

        render.Should().Throw<ArgumentException>().Which.Message.Should().Contain("HeadingLevel");
    }

    [Fact]
    public void Open_sets_the_initial_state_of_a_finding_row()
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "warning")
            .Add(x => x.SeverityLabel, "Warning")
            .Add(x => x.Summary, "x")
            .Add(x => x.Open, true));

        row.Find("details.ms-finding-row").HasAttribute("open").Should().BeTrue();
    }

    [Fact]
    public void Open_is_the_initial_state_only_so_a_later_Open_false_keeps_the_row_open()
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "warning")
            .Add(x => x.SeverityLabel, "Warning")
            .Add(x => x.Summary, "x")
            .Add(x => x.Open, true));
        row.Find("details").HasAttribute("open").Should().BeTrue();

        row.Render(parameters => parameters
            .Add(x => x.Severity, "warning")
            .Add(x => x.SeverityLabel, "Warning")
            .Add(x => x.Summary, "changed")
            .Add(x => x.Open, false));

        row.Find(".ms-finding-summary").TextContent.Should().Be("changed", "the row did render again");
        row.Find("details").HasAttribute("open").Should().BeTrue("a page that clears what revealed the row must not close it under the visitor");
    }

    [Fact]
    public void A_closed_row_stays_closed_when_Open_becomes_true_later()
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "ok")
            .Add(x => x.SeverityLabel, "OK")
            .Add(x => x.Summary, "x"));

        row.Render(parameters => parameters
            .Add(x => x.Severity, "ok")
            .Add(x => x.SeverityLabel, "OK")
            .Add(x => x.Summary, "x")
            .Add(x => x.Open, true));

        row.Find("details").HasAttribute("open").Should().BeFalse();
    }

    [Fact]
    public void The_parts_of_a_summary_are_separated_by_spaces_so_copied_text_reads_in_words()
    {
        using BunitContext context = new();

        IRenderedComponent<FindingRow> row = context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "warning")
            .Add(x => x.SeverityLabel, "Warning")
            .Add(x => x.Code, "T24")
            .Add(x => x.Subject, "public.t")
            .Add(x => x.Summary, "Off")
            .Add(x => x.Trailing, Text("<span>2</span>")));

        System.Text.RegularExpressions.Regex.Replace(row.Find("summary").TextContent, @"\s+", " ").Trim().Should().Be("Warning T24 public.t Off 2");
    }

    [Fact]
    public void An_empty_SeverityLabel_throws_because_colour_would_be_the_only_severity()
    {
        using BunitContext context = new();

        Action render = () => context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "ok")
            .Add(x => x.SeverityLabel, " ")
            .Add(x => x.Summary, "x"));

        render.Should().Throw<ArgumentException>().WithMessage("*SeverityLabel*");
    }

    [Fact]
    public void An_unknown_severity_throws()
    {
        using BunitContext context = new();

        Action render = () => context.Render<FindingRow>(parameters => parameters
            .Add(x => x.Severity, "fatal")
            .Add(x => x.SeverityLabel, "Fatal")
            .Add(x => x.Summary, "x"));

        render.Should().Throw<ArgumentException>().WithMessage("*fatal*");
    }

    [Fact]
    public void A_collapsible_is_a_details_with_its_title_its_summary_and_the_key_the_browser_remembers_it_under()
    {
        using BunitContext context = new();

        IRenderedComponent<Collapsible> panel = context.Render<Collapsible>(parameters => parameters
            .Add(x => x.RememberKey, "projections.daemon")
            .Add(x => x.Title, "Daemon")
            .Add(x => x.Summary, Text("running, 3 shards"))
            .Add(x => x.ChildContent, Text("<p class=\"inside\">Details.</p>")));

        IElement details = panel.Find("details.ms-collapsible");
        details.GetAttribute("data-ms-remember").Should().Be("projections.daemon");
        details.HasAttribute("open").Should().BeFalse("the server renders it closed and the browser opens what its visitor opened");

        IElement summary = details.Children[0];
        summary.TagName.Should().Be("SUMMARY");
        summary.QuerySelector(".ms-collapsible-title")!.TextContent.Should().Be("Daemon");
        summary.QuerySelector(".ms-collapsible-summary")!.TextContent.Should().Be("running, 3 shards");
        details.QuerySelector(":scope > .ms-collapsible-body > .inside")!.TextContent.Should().Be("Details.");
    }

    [Fact]
    public void A_collapsible_that_holds_something_needing_attention_is_open_on_arrival_and_says_so_to_the_script_and_one_that_does_not_is_neither()
    {
        using BunitContext context = new();

        IElement calm = context.Render<Collapsible>(parameters => parameters.Add(x => x.RememberKey, "k.calm").Add(x => x.Title, "Endpoints")).Find("details.ms-collapsible");
        IElement urgent = context.Render<Collapsible>(parameters => parameters.Add(x => x.RememberKey, "k.urgent").Add(x => x.Title, "Endpoints").Add(x => x.Attention, true)).Find("details.ms-collapsible");

        calm.HasAttribute("open").Should().BeFalse();
        calm.HasAttribute("data-ms-current").Should().BeFalse();
        urgent.HasAttribute("open").Should().BeTrue();
        urgent.HasAttribute("data-ms-current").Should().BeTrue("the script opens a fold that holds what needs attention whatever was stored, and stores nothing of it");
        calm.HasAttribute("id").Should().BeFalse("no id was asked for");

        IElement named = context.Render<Collapsible>(parameters => parameters.Add(x => x.RememberKey, "k.named").Add(x => x.Title, "Endpoints").Add(x => x.Id, "ms-wm-endpoints")).Find("details.ms-collapsible");
        named.Id.Should().Be("ms-wm-endpoints", "a link to #ms-wm-endpoints lands on the panel");
    }

    [Fact]
    public void A_collapsible_without_a_summary_draws_no_summary_part()
    {
        using BunitContext context = new();

        IRenderedComponent<Collapsible> panel = context.Render<Collapsible>(parameters => parameters
            .Add(x => x.RememberKey, "k")
            .Add(x => x.Title, "Daemon"));

        panel.FindAll(".ms-collapsible-summary").Should().BeEmpty();
    }

    [Fact]
    public async Task A_collapsibles_details_element_is_keyed_by_its_remember_key_so_a_new_key_is_a_new_element()
    {
        // The key leaves no trace in the HTML bUnit parses, so the render tree is read: the frame of the details element holds the key.
        await using FrameRenderer renderer = new();

        object? first = await renderer.KeyOfDetailsAsync("projections.daemon.a");
        object? second = await renderer.KeyOfDetailsAsync("projections.daemon.b");

        first.Should().Be("projections.daemon.a", "the element's key is the key the browser remembers it under");
        second.Should().Be("projections.daemon.b");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void A_collapsible_without_a_key_throws(string? key)
    {
        using BunitContext context = new();

        Action render = () => context.Render<Collapsible>(parameters => parameters
            .Add(x => x.RememberKey, key)
            .Add(x => x.Title, "Daemon"));

        render.Should().Throw<InvalidOperationException>().WithMessage("*RememberKey*");
    }

    // BL0006 warns against the render tree types outside the framework; reading a frame's key is exactly what this test is for.
#pragma warning disable BL0006
    /// <summary>A bare renderer, to read the render tree frames of one component: the frames are the only place an element's <c>@key</c> is visible.</summary>
    private sealed class FrameRenderer : Renderer
    {
        public FrameRenderer()
            : base(new ServiceCollection().BuildServiceProvider(), NullLoggerFactory.Instance)
        {
        }

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;

        /// <summary>Renders a <see cref="Collapsible" /> with the key and returns the key of its first <c>details</c> element.</summary>
        public Task<object?> KeyOfDetailsAsync(string rememberKey) =>
            Dispatcher.InvokeAsync<object?>(async () =>
            {
                int id = AssignRootComponentId(new Collapsible());
                await RenderRootComponentAsync(
                    id,
                    ParameterView.FromDictionary(new Dictionary<string, object?>
                    {
                        [nameof(Collapsible.RememberKey)] = rememberKey,
                        [nameof(Collapsible.Title)] = "Daemon",
                    }));

                ArrayRange<RenderTreeFrame> frames = GetCurrentRenderTreeFrames(id);
                for (int i = 0; i < frames.Count; i++)
                {
                    RenderTreeFrame frame = frames.Array[i];
                    if (frame.FrameType == RenderTreeFrameType.Element && frame.ElementName == "details")
                    {
                        return frame.ElementKey;
                    }
                }

                throw new InvalidOperationException("The Collapsible drew no details element.");
            });
    }
#pragma warning restore BL0006
}
