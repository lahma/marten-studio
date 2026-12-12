using Bunit;

using DataStudio.Components.Shared;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-KIT: the workbench shape (D55): the editor (the <c>Editor</c> parameter, drawn in the <c>ms-workbench-input</c> zone), one bar, then the result, which is the page's main content.
/// </summary>
public class WorkbenchTests
{
    private static RenderFragment Text(string html) => builder => builder.AddMarkupContent(0, html);

    [Fact]
    public void The_zones_are_drawn_in_order_with_the_bar_between_the_editor_and_the_result()
    {
        using BunitContext context = new();

        IRenderedComponent<Workbench> bench = context.Render<Workbench>(parameters => parameters
            .Add(x => x.Editor, Text("<textarea></textarea>"))
            .Add(x => x.Actions, Text("<button>Run</button>"))
            .Add(x => x.Status, Text("<span>12 rows</span>"))
            .Add(x => x.Tools, Text("<button>Export</button>"))
            .Add(x => x.Result, Text("<table></table>"))
            .Add(x => x.Class, "ms-query-bench"));

        var root = bench.Find(".ms-workbench");
        root.HasAttribute("data-ms-workbench").Should().BeTrue();
        root.ClassList.Should().Contain("ms-query-bench");
        root.Children.Select(static x => x.ClassName).Should().Equal("ms-workbench-input", "ms-workbench-bar", "ms-workbench-result");
        bench.Find(".ms-workbench-bar").Children.Select(static x => x.ClassName).Should().Equal(
            "ms-workbench-actions", "ms-workbench-status", "ms-workbench-tools");

        bench.Find(".ms-workbench-input textarea").Should().NotBeNull();
        bench.Find(".ms-workbench-actions").TextContent.Should().Be("Run");
        bench.Find(".ms-workbench-status").TextContent.Should().Be("12 rows");
        bench.Find(".ms-workbench-tools").TextContent.Should().Be("Export");
        bench.Find(".ms-workbench-result table").Should().NotBeNull();
    }

    [Fact]
    public void Only_the_result_is_the_main_content()
    {
        using BunitContext context = new();

        IRenderedComponent<Workbench> bench = context.Render<Workbench>(parameters => parameters.Add(x => x.Result, Text("<p>r</p>")));

        bench.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-workbench-result");
    }

    [Fact]
    public void An_empty_zone_is_still_drawn()
    {
        using BunitContext context = new();

        IRenderedComponent<Workbench> bench = context.Render<Workbench>();

        foreach (string zone in new[] { "input", "bar", "actions", "status", "tools", "result" })
        {
            bench.FindAll(".ms-workbench-" + zone).Should().ContainSingle(zone + " keeps its place, so the layout does not jump");
        }

        bench.Find(".ms-workbench-status").InnerHtml.Should().BeEmpty();
    }
}
