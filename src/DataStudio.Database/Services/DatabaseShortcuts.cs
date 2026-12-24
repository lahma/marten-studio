using DataStudio.Services;

namespace DataStudio.Database.Services;

/// <summary>
/// The keyboard shortcuts of the database kit's own components, which every database module shows: the SQL editor of the console and the row grid. Written from the handlers -
/// the editor's chords in studio.js (<c>enhanceEditor</c>) and <c>RowGrid.OnRowKeyAsync</c> with the shell's <c>rowKeys</c> listener - never from memory
/// (<c>ShortcutSheetMatchesHandlersTests</c>). A module lists these groups beside those of its own components, in the order its sheet has them.
/// </summary>
internal static class DatabaseShortcuts
{
    /// <summary>The console's editor.</summary>
    public static StudioShortcutGroup SqlEditor { get; } = new(
        "SQL editor",
        [
            new StudioShortcut("Ctrl+Enter", "Run the statement (Cmd+Enter on a Mac)"),
            new StudioShortcut("Esc", "Cancel the statement that is running"),
            new StudioShortcut("Ctrl+S", "Save the statement as a saved query (Cmd+S on a Mac)"),
        ]);

    /// <summary>The row grid of the database browser.</summary>
    public static StudioShortcutGroup TableRows { get; } = new(
        "Table rows (a row has focus)",
        [
            new StudioShortcut("Space", "Open or close the row in place"),
            new StudioShortcut("Enter", "Open the row's detail page, for a row that has one"),
            new StudioShortcut(["↑", "↓"], "Previous or next row"),
            new StudioShortcut(["Home", "End"], "First or last row"),
        ]);
}
