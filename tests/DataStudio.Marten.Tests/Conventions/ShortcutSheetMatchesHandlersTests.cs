using System.Text.RegularExpressions;

using DataStudio.Services;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Services.Postgres;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// 1.2-A11Y: the shortcut sheet lists every key the studio's handlers answer to, and no key a handler does not answer to.
/// </summary>
/// <remarks>
/// <para>
/// The sheet is data (<see cref="StudioShortcuts" />, <see cref="MartenShortcuts" />) and the handlers are code, in five
/// components and one script, so the two drift unless something reads both. This reads each handler's source for the key names it
/// compares against - <c>case "ArrowDown":</c>, <c>"x"</c>, <c>" "</c> - maps them to the sheet's spelling, and requires the sheet's
/// group for that place to list exactly those, in both directions: a key added to a handler and not the sheet fails, and so does a
/// line on the sheet whose handler has gone. Modifier names (Ctrl, Shift) are the sheet's own words and are not compared.
/// </para>
/// <para>
/// The script half works the same way: every <c>enhance*</c> attach point in studio.js is listed (a new one fails until it is
/// accounted for), the <c>event.key</c> names inside each are read, and the sheet's group for it must list exactly those.
/// </para>
/// <para>
/// What it cannot read is intent: the order of a group and the sentence beside a key are the sheet's and a reviewer's.
/// </para>
/// </remarks>
public class ShortcutSheetMatchesHandlersTests
{
    private static readonly string[] Modifiers = ["Ctrl", "Shift", "Alt", "Cmd"];

    /// <summary>How a handler spells a key and how the sheet does.</summary>
    private static readonly Dictionary<string, string> Spelling = new(StringComparer.Ordinal)
    {
        ["ArrowUp"] = "↑",
        ["ArrowDown"] = "↓",
        ["ArrowLeft"] = "←",
        ["ArrowRight"] = "→",
        ["Escape"] = "Esc",
        [" "] = "Space",
        ["Spacebar"] = "Space",
    };

    private static readonly IReadOnlyList<StudioShortcutGroup> All = [.. StudioShortcuts.Shared, .. PostgresShortcuts.Groups, .. MartenShortcuts.Groups];

    private static string Source(string relativePath) =>
        File.ReadAllText(RepositoryRoot.Combine(relativePath.Split('/'))).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The method that starts at <paramref name="signature" />, up to the closing brace of a four-space-indented member.</summary>
    private static string Method(string relativePath, string signature)
    {
        string text = Source(relativePath);
        int start = text.IndexOf(signature, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, $"{relativePath} should still contain '{signature}'");
        int end = text.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return text[start..end];
    }

    /// <summary>The key names a handler's body compares against, spelled as the sheet spells them.</summary>
    private static HashSet<string> HandlerKeys(string body)
    {
        HashSet<string> keys = new(StringComparer.Ordinal);

        foreach (Match literal in Regex.Matches(body, "\"((?:[^\"\\\\]|\\\\.)*)\""))
        {
            string value = literal.Groups[1].Value;

            // A key name is one character, or one capitalised word; "show more" in a comment is neither.
            if (value.Length == 1 || Regex.IsMatch(value, "^[A-Z][A-Za-z]+$"))
            {
                keys.Add(Spelling.GetValueOrDefault(value, value));
            }
        }

        return keys;
    }

    private static HashSet<string> SheetKeys(string group) =>
        [.. All.Single(x => x.Title == group).Shortcuts
            .SelectMany(static x => x.Chords)
            .SelectMany(static x => x.Split('+'))
            .Where(static x => !Modifiers.Contains(x, StringComparer.Ordinal))];

    [Theory]
    [InlineData("src/DataStudio/Components/Json/JsonView.razor", "private async Task OnTreeKeyDownAsync", "JSON viewer (a row has focus)", "A letter", false)]
    [InlineData("src/DataStudio/Components/Json/JsonSearchBar.razor", "private async Task OnKeyDownAsync", "JSON viewer search box", null, false)]
    [InlineData("src/DataStudio.Postgres/Components/Pages/Query/PlanIcicle.razor", "private async Task KeyAsync", "Plan icicle (a frame has focus)", null, false)]
    [InlineData("src/DataStudio.Database/Components/Pages/Database/RowGrid.razor", "private async Task OnRowKeyAsync", "Table rows (a row has focus)", null, true)]
    [InlineData("src/DataStudio/Components/Shared/MenuButton.razor", "private async Task OnKeyDownAsync", "Menus", null, false)]
    [InlineData("src/DataStudio.JasperFx/Components/Pages/Documents/DocumentTable.razor", "private async Task OnRowKeyAsync", "Document lists (a row has focus)", null, true)]
    public void The_sheets_group_lists_the_keys_its_handler_answers_to(string file, string signature, string group, string? typedKey, bool rowGrid)
    {
        HashSet<string> handled = HandlerKeys(Method(file, signature));

        if (rowGrid)
        {
            // A row grid's keys are its Razor handler's (Space, Enter, x) and the shell's rowKeys listener's (the arrows, Home, End, Space; #205).
            handled.UnionWith(RowKeysScript.Keys());
        }

        HashSet<string> listed = SheetKeys(group);

        // A handler key may be one the group spells as a modifier chord (Shift+Enter) or as a typed key.
        listed.Remove(typedKey ?? string.Empty);

        handled.Should().BeEquivalentTo(listed, $"'{group}' on the sheet and {file}'s handler are one list");
    }

    [Fact]
    public void The_row_keys_listener_answers_to_the_arrows_Home_End_and_Space_and_the_razor_handlers_to_no_arrow()
    {
        RowKeysScript.Keys().Should().BeEquivalentTo("↑", "↓", "Home", "End", "Space");

        // The movement is the script's alone: a Razor handler that also moved would move the focus twice.
        foreach ((string file, string signature) in new[]
        {
            ("src/DataStudio.Database/Components/Pages/Database/RowGrid.razor", "private async Task OnRowKeyAsync"),
            ("src/DataStudio.JasperFx/Components/Pages/Documents/DocumentTable.razor", "private async Task OnRowKeyAsync"),
        })
        {
            HandlerKeys(Method(file, signature)).Should().NotContain(["↑", "↓", "Home", "End"], $"{file}'s handler leaves moving between rows to studio.js");
        }
    }

    [Fact]
    public void The_copy_menu_answers_to_a_subset_of_the_menus_keys()
    {
        HashSet<string> handled = HandlerKeys(Method("src/DataStudio/Components/Json/JsonCopyMenu.razor", "private async Task OnKeyDownAsync"));

        handled.Should().BeSubsetOf(SheetKeys("Menus"));
    }

    /// <summary>
    /// The keys one <c>enhance*</c> attach point in studio.js compares <c>event.key</c> against, spelled as the sheet spells them.
    /// </summary>
    private static HashSet<string> ScriptKeys(string script, string attachPoint)
    {
        Match function = Regex.Match(script, $@"\n        {attachPoint}: function .*?\n        \}}[,\n]", RegexOptions.Singleline);
        function.Success.Should().BeTrue($"studio.js should still define {attachPoint}");

        return [.. Regex.Matches(function.Value, "event\\.key\\s*[!=]==\\s*\"([^\"]*)\"")
            .Select(static x => x.Groups[1].Value)
            .Select(static x => string.Equals(x, "s", StringComparison.OrdinalIgnoreCase) ? "S" : Spelling.GetValueOrDefault(x, x))];
    }

    [Fact]
    public void Every_attach_point_in_the_script_is_one_this_test_knows()
    {
        string script = Source("src/DataStudio/wwwroot/js/studio.js");

        // A new `enhance*` function binds keys somewhere; it fails here until the test (and the sheet) account for it.
        Regex.Matches(script, @"\n        (enhance[A-Za-z]*): function ")
            .Select(static x => x.Groups[1].Value)
            .Should().BeEquivalentTo("enhanceTextarea", "enhanceEditor", "enhanceRunField", "enhancePasteBox");
    }

    [Fact]
    public void The_scripts_chords_are_the_ones_the_sheet_lists_and_the_sheet_lists_no_other()
    {
        string script = Source("src/DataStudio/wwwroot/js/studio.js");

        // The query editor (the SQL console's, and the LINQ predicate box): Ctrl/Cmd+Enter runs, Esc cancels, Ctrl/Cmd+S saves.
        HashSet<string> editor = ScriptKeys(script, "enhanceEditor");
        editor.Should().BeEquivalentTo("Enter", "Esc", "S");
        SheetKeys("SQL editor").Should().BeEquivalentTo(editor);

        // The one-line box beside an editor (LINQ's Order by) answers to Ctrl/Cmd+Enter only.
        HashSet<string> field = ScriptKeys(script, "enhanceRunField");
        field.Should().BeEquivalentTo("Enter");

        // The Plan page's paste box answers to Ctrl/Cmd+Enter only (and carries no text on the wire).
        HashSet<string> paste = ScriptKeys(script, "enhancePasteBox");
        paste.Should().BeEquivalentTo("Enter");
        SheetKeys("Plan paste box").Should().BeEquivalentTo(paste);

        // The LINQ group is the predicate box (an editor) and the Order by box (a run field), nothing else.
        SheetKeys("LINQ query (a box has focus)").Should().BeEquivalentTo(editor.Union(field));

        // The JSON editor: Ctrl/Cmd+Enter saves, Esc cancels, Tab inserts two spaces and Shift+Tab leaves.
        HashSet<string> json = ScriptKeys(script, "enhanceTextarea");
        json.Should().BeEquivalentTo("Enter", "Esc", "Tab");
        SheetKeys("Document editor").Should().BeEquivalentTo(json);

        // The sheet itself, and the dialogs' own Tab loop.
        script.Should().Contain("event.key !== \"?\"");

        // Find by id (1.2): `/`, and Ctrl/Cmd+K, on the document; ignored while typing and while a dialog is open.
        script.Should().Contain("const slash = event.key === \"/\" && !event.ctrlKey && !event.metaKey;");
        script.Should().Contain("(event.key === \"k\" || event.key === \"K\" || event.code === \"KeyK\") && (event.ctrlKey || event.metaKey)");
        script.Should().Contain("window.martenStudio.isTypingTarget(event.target) || document.querySelector(\"dialog[open]\")");
        SheetKeys("Anywhere").Should().BeEquivalentTo("?", "/", "K", "Esc");
        SheetKeys("In a dialog").Should().BeEquivalentTo("Tab", "Esc");
    }
}
