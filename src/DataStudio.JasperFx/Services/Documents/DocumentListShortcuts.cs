using DataStudio.Services;

namespace DataStudio.StoreKit.Services.Documents;

/// <summary>
/// The keyboard shortcuts of the documents list's rows, for the shortcut sheet (<c>?</c>), which every module that brings the list lists after the shell's own. Written from the handlers
/// (<c>DocumentTable.OnRowKeyAsync</c> and the shell's <c>martenStudio.rowKeys</c> listener in studio.js), never from memory: <c>ShortcutSheetMatchesHandlersTests</c> holds them together.
/// </summary>
internal static class DocumentListShortcuts
{
    /// <summary>The one group, listed ahead of a module's own.</summary>
    public static IReadOnlyList<StudioShortcutGroup> Groups { get; } =
    [
        new(
            "Document lists (a row has focus)",
            [
                new StudioShortcut("Space", "Open or close the row's preview"),
                new StudioShortcut("x", "Select the row, where the list can select (for a bulk delete)"),
                new StudioShortcut(["↑", "↓"], "Previous or next row"),
                new StudioShortcut(["Home", "End"], "First or last row"),
            ]),
    ];
}
