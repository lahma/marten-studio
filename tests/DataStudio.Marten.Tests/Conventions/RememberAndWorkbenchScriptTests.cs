namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-KIT: studio-head.js keeps what a visitor opens (and restores it before the first paint) and studio.js the workbench's measure, at the text level as the repository's other script
/// tests are: what a browser does with them is for the browser suite, and what must never be there - a cookie, a call to .NET -
/// is something text can prove.
/// </summary>
public class RememberAndWorkbenchScriptTests
{
    private static readonly string Script = Read("studio.js");

    /// <summary>The head script: the one that runs before the first paint, and holds the remember module alone.</summary>
    private static readonly string HeadScript = Read("studio-head.js");

    private static string Read(string name) =>
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "js", name)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The module that starts at <paramref name="declaration" />, up to its closing <c>})();</c>, in the script that defines it.</summary>
    private static string Module(string declaration)
    {
        string script = declaration.Contains("martenStudio.remember", StringComparison.Ordinal) ? HeadScript : Script;
        int start = script.IndexOf(declaration, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, $"the script should define {declaration}");
        int end = script.IndexOf("\n    })();", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return script[start..end];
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
    public void Remember_is_defined_in_the_head_script_alone_and_restores_from_the_document_before_the_first_paint()
    {
        Script.Should().NotContain("martenStudio.remember = ", "the module is in studio-head.js, in one place");
        Script.Should().NotContain("ms_open", "the storage item is the head script's");
        HeadScript.Should().StartWith("/*", "a comment says what the file is for").And.Contain("window.martenStudio = window.martenStudio || {};");
        HeadScript.IndexOf("window.martenStudio = window.martenStudio || {};", StringComparison.Ordinal)
            .Should().BeLessThan(HeadScript.IndexOf("window.martenStudio.remember = ", StringComparison.Ordinal));

        string remember = Module("window.martenStudio.remember = window.martenStudio.remember ||");
        remember.Should().Contain(".observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: [\"data-ms-current\"] })",
            "the parser's inserts are restored in the observer's microtask, which runs before a paint; the body does not exist yet in the head");
        remember.Should().NotContain("observe(document.body");
        remember.Should().Contain("DOMContentLoaded", "the safety net runs once the document is parsed");
        remember.Should().Contain("document.readyState === \"loading\"");
        remember.Should().Contain("node.firstElementChild", "a subtree is queried only when the inserted element has elements in it");
        remember.Should().Contain("document.addEventListener(\"click\"");
        remember.Should().NotContain("applyWithin(node.parentNode", "an inserted element is restored on its own, not by rescanning its parent");
        HeadScript.Should().NotContain("martenStudio.workbench =", "the workbench is studio.js's, defined later, and asked for behind a guard");
        remember.Should().Contain("typeof workbench.refresh === \"function\"");
    }

    [Fact]
    public void Remember_restores_only_the_top_most_inserted_elements_and_keeps_no_stale_panel_state()
    {
        string remember = Module("window.martenStudio.remember = window.martenStudio.remember ||");

        // One pass: the elements the records name are collected, and one whose parent is also among them is left to that parent's subtree, so a subtree is queried once.
        remember.Should().Contain("added.add(node)").And.Contain("!added.has(node.parentNode)").And.Contain("node.isConnected");
        remember.Should().NotContain("node.id && waiting.has", "the panels waited for are looked up once a pass, not asked of every inserted node");
        remember.Should().Contain("function flushWaiting()").And.Contain("document.getElementById(id)");
        remember.IndexOf("flushWaiting();", StringComparison.Ordinal).Should().BeGreaterThan(remember.IndexOf("restoreNode(node, state);", StringComparison.Ordinal),
            "the panels are looked up after the pass has restored the toggles that may wait for them");

        // An entry goes when its panel is found by anyone, and what is left goes when the document is parsed.
        remember.Should().Contain("showPanel(panel, open);\n                waiting.delete(id);", "a toggle that finds its panel drops the entry, so a stale value cannot restore a later panel");
        remember.Should().Contain("waiting.clear();");
        remember.Should().Contain("document.addEventListener(\"DOMContentLoaded\", settle, { once: true });");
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
