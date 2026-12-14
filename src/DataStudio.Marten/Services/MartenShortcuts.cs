using DataStudio.Services;

namespace DataStudio.Marten.Services;

/// <summary>
/// The keyboard shortcuts only the Marten pages answer to, for the shortcut sheet (<c>?</c>, 1.2-A11Y). Written from the
/// handlers: the JSON editor's chords in studio.js (<c>martenStudio.json.enhanceTextarea</c>) and the LINQ
/// panel's (its predicate box is the SQL editor's <c>enhanceEditor</c>; its Order by box is <c>enhanceRunField</c>). The documents list's own group is the store kit's
/// (<c>DocumentListShortcuts</c>), which <see cref="MartenDescriptor" /> lists ahead of these.
/// </summary>
internal static class MartenShortcuts
{
    /// <summary>The groups, in the order the sheet lists them after the store kit's document list group.</summary>
    public static IReadOnlyList<StudioShortcutGroup> Groups { get; } =
    [
        new(
            "LINQ query (a box has focus)",
            [
                new StudioShortcut("Ctrl+Enter", "Run the query, from the predicate or the Order by box (Cmd+Enter on a Mac)"),
                new StudioShortcut("Esc", "Cancel the query that is running (predicate box)"),
                new StudioShortcut("Ctrl+S", "Save the query (predicate box; Cmd+S on a Mac)"),
            ]),
        new(
            "Document editor",
            [
                new StudioShortcut("Ctrl+Enter", "Save, as the Save button does (Cmd+Enter on a Mac)"),
                new StudioShortcut("Esc", "Cancel the edit"),
                new StudioShortcut("Tab", "Insert two spaces"),
                new StudioShortcut("Shift+Tab", "Leave the editor"),
            ]),
    ];
}
