namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-KIT: studio.js keeps what a visitor opens and the workbench's measure, at the text level as the repository's other script
/// tests are: what a browser does with them is for the browser suite, and what must never be there - a cookie, a call to .NET -
/// is something text can prove.
/// </summary>
public class RememberAndWorkbenchScriptTests
{
    private static readonly string Script =
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "js", "studio.js")).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The module that starts at <paramref name="declaration" />, up to its closing <c>})();</c>.</summary>
    private static string Module(string declaration)
    {
        int start = Script.IndexOf(declaration, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, $"studio.js should define {declaration}");
        int end = Script.IndexOf("\n    })();", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return Script[start..end];
    }

    [Fact]
    public void Remember_keeps_one_localStorage_item_and_never_the_cookie_or_the_circuit()
    {
        string remember = Module("window.martenStudio.remember = window.martenStudio.remember ||");

        remember.Should().Contain("\"ms_open\"");
        remember.Should().Contain("localStorage");
        remember.Should().NotContain("prefs.set", "the cookie prefs also writes is nothing the server needs on every request");
        remember.Should().NotContain("document.cookie");
        remember.Should().NotContain("DotNet").And.NotContain("invokeMethod");
        remember.Should().Contain("data-ms-toggle").And.NotContain("data-ms-about").And.Contain("details[data-ms-remember]");
        remember.Should().Contain("refresh:").And.Contain("show: function (key)").And.Contain("hide: function (key)");
        remember.Should().NotContain("\"about:\"", "the key is the attribute's value as it is: the script adds no prefix to a toggle's");
    }

    [Fact]
    public void Remember_stores_what_the_visitor_did_on_a_fold_and_not_what_the_server_drew()
    {
        string remember = Module("window.martenStudio.remember = window.martenStudio.remember ||");

        remember.Should().NotContain("addEventListener(\"toggle\"", "the browser fires toggle for a <details open> that is merely parsed or inserted");
        remember.Should().Contain("closest(\"summary\")").And.Contain("!fold.open");
        remember.Should().Contain("workbench.refresh()", "a region that appears moves a workbench's result");
    }

    [Fact]
    public void Remember_is_bounded()
    {
        Module("window.martenStudio.remember = window.martenStudio.remember ||").Should().Contain("const limit = 200;");
    }

    [Fact]
    public void Workbench_measures_in_the_browser_and_writes_only_a_changed_value()
    {
        string workbench = Module("window.martenStudio.workbench = window.martenStudio.workbench ||");

        workbench.Should().Contain("--ms-workbench-top").And.Contain("--ms-workbench-below");
        workbench.Should().Contain("write(region, topProperty,").And.Contain("write(region, belowProperty,").And.NotContain("result.style.setProperty", "the measure is taken on each scroll region, not on the zone above it");
        workbench.Should().Contain("region.style.getPropertyValue(name) !== text", "a property is written only when its value changed");
        workbench.Should().Contain("contentBottom - box.bottom", "what follows the region is the distance from its bottom edge to the content's bottom edge");
        workbench.Should().Contain("observe(region)", "the region resizes when its cap moves, which asks for a pass");
        workbench.Should().Contain("cancelAnimationFrame", "a pass run at once takes the place of the one waiting for the frame");
        workbench.Should().Contain("passedThisFrame", "a frame has one pass at most");
        workbench.Should().Contain("index = everyRegion.length - 1; index >= 0; index--", "the regions of the page are measured from the last to the first, so a region never depends on the ones after it");
        workbench.Should().Contain("checkVisibility()", "a region inside a closed disclosure takes no room");
        workbench.Should().Contain("contentBottom - box.bottom - later", "the heights of the regions after a region are taken out of the room below it");
        workbench.Should().Contain(".ms-workbench-scroll").And.Contain(":scope > .ms-table-scroll");
        workbench.Should().Contain("closest(\"[data-ms-workbench]\")", "a node drawn inside a workbench asks for a new measure");
        workbench.Should().Contain("data-ms-workbench");
        workbench.Should().Contain("ResizeObserver").And.Contain("requestAnimationFrame");
        workbench.Should().NotContain("DotNet").And.NotContain("invokeMethod");
        workbench.Should().Contain("refresh");
        workbench.Should().Contain("Math.ceil(").And.NotContain("Math.round(");
        workbench.Should().Contain("\".ms-main\"").And.Contain("\".ms-content\"");
    }
}
