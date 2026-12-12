using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Shared;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-KIT: the header every page draws (D55): the title row, its actions, an identity line, and the About the browser opens.
/// </summary>
public class PageHeaderTests
{
    private static RenderFragment Text(string html) => builder => builder.AddMarkupContent(0, html);

    [Fact]
    public void The_title_is_the_h1_and_the_parts_are_drawn_where_they_belong()
    {
        using BunitContext context = new();

        IRenderedComponent<PageHeader> header = context.Render<PageHeader>(parameters => parameters
            .Add(x => x.Title, "Plan")
            .Add(x => x.TitleContent, Text("<span class=\"tabs\">tabs</span>"))
            .Add(x => x.Actions, Text("<button class=\"act\">Run</button>"))
            .Add(x => x.Identity, Text("<span class=\"who\">public.orders</span>")));

        header.Find("h1.ms-page-title").TextContent.Should().Be("Plan");
        header.Find(".ms-page-head-title .tabs").TextContent.Should().Be("tabs");
        header.Find(".ms-page-head-actions .act").TextContent.Should().Be("Run");
        header.Find(".ms-page-identity .who").TextContent.Should().Be("public.orders");
        header.Find(".ms-page-header").ClassList.Should().Contain("ms-page-head");

        // The identity is the second line: after the title row, not inside it.
        header.Find(".ms-page-header").NextElementSibling!.ClassList.Should().Contain("ms-page-identity");
    }

    [Fact]
    public void A_title_detail_is_drawn_inside_the_h1_after_the_title_with_a_space_and_nothing_is_drawn_when_it_is_unset()
    {
        using BunitContext context = new();

        IRenderedComponent<PageHeader> with = context.Render<PageHeader>(parameters => parameters
            .Add(x => x.Title, "orders")
            .Add(x => x.TitleDetail, Text("<span class=\"key\">(a, b)</span>")));

        with.Find("h1.ms-page-title").TextContent.Should().Be("orders (a, b)", "a heading says which one it is: the title, a space, the detail");
        with.Find("h1.ms-page-title > .ms-page-title-detail > .key").TextContent.Should().Be("(a, b)");

        IRenderedComponent<PageHeader> without = context.Render<PageHeader>(parameters => parameters.Add(x => x.Title, "orders"));

        without.FindAll(".ms-page-title-detail").Should().BeEmpty();
        without.Find("h1.ms-page-title").TextContent.Should().Be("orders");
    }

    [Fact]
    public void Without_an_About_there_is_no_toggle_and_no_panel_and_no_identity_line()
    {
        using BunitContext context = new();

        IRenderedComponent<PageHeader> header = context.Render<PageHeader>(parameters => parameters.Add(x => x.Title, "Tables"));

        header.FindAll(".ms-about-toggle").Should().BeEmpty();
        header.FindAll(".ms-about").Should().BeEmpty();
        header.FindAll(".ms-page-identity").Should().BeEmpty();
    }

    [Theory]
    [InlineData("postgres/plan", "ms-about-postgres-plan")]
    [InlineData("Kafka Search", "ms-about-kafka-search")]
    public void With_an_About_the_toggle_controls_a_hidden_region_whose_id_is_made_from_the_key(string key, string id)
    {
        using BunitContext context = new();

        IRenderedComponent<PageHeader> header = context.Render<PageHeader>(parameters => parameters
            .Add(x => x.Title, "Plan")
            .Add(x => x.About, Text("<p>What this page does.</p>"))
            .Add(x => x.AboutKey, key));

        IElement toggle = header.Find("button.ms-about-toggle");
        toggle.GetAttribute("aria-controls").Should().Be(id);
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:" + key, "the attribute is the whole storage key");
        toggle.TextContent.Should().Be("About this page");
        header.Find(".ms-page-head-actions").Contains(toggle).Should().BeTrue("the toggle sits with the actions");

        IElement panel = header.Find("#" + id);
        panel.HasAttribute("hidden").Should().BeTrue();
        panel.GetAttribute("role").Should().Be("region");
        panel.GetAttribute("aria-label").Should().Be("About this page");
        panel.TextContent.Should().Contain("What this page does.");
    }

    [Fact]
    public void The_About_label_names_the_toggle_and_the_region()
    {
        using BunitContext context = new();

        IRenderedComponent<PageHeader> header = context.Render<PageHeader>(parameters => parameters
            .Add(x => x.Title, "Plan")
            .Add(x => x.About, Text("x"))
            .Add(x => x.AboutKey, "a")
            .Add(x => x.AboutLabel, "About plans"));

        header.Find(".ms-about-toggle").TextContent.Should().Be("About plans");
        header.Find(".ms-about").GetAttribute("aria-label").Should().Be("About plans");
    }

    [Fact]
    public void A_re_render_with_another_AboutKey_gives_another_panel_and_the_new_keys_toggle()
    {
        using BunitContext context = new();

        IRenderedComponent<PageHeader> header = context.Render<PageHeader>(parameters => parameters
            .Add(x => x.Title, "Plan")
            .Add(x => x.About, Text("x"))
            .Add(x => x.AboutKey, "a/one"));
        header.Find("button.ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:a/one");
        header.Find(".ms-about").Id.Should().Be("ms-about-a-one");

        header.Render(parameters => parameters.Add(x => x.AboutKey, "a/two"));

        header.Find("button.ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:a/two");
        header.Find("button.ms-about-toggle").GetAttribute("aria-controls").Should().Be("ms-about-a-two");
        header.Find(".ms-about").Id.Should().Be("ms-about-a-two");
        header.Find(".ms-about").HasAttribute("hidden").Should().BeTrue();
    }

    [Fact]
    public void An_About_without_a_key_throws()
    {
        using BunitContext context = new();

        Action render = () => context.Render<PageHeader>(parameters => parameters
            .Add(x => x.Title, "Plan")
            .Add(x => x.About, Text("x")));

        render.Should().Throw<InvalidOperationException>().WithMessage("*AboutKey*");
    }
}
