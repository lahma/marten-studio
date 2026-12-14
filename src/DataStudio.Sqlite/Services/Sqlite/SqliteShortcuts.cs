using DataStudio.Services;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// The keyboard shortcuts of the database kit's components that this module shows, listed by the database module (<c>DatabaseStudioModule</c>) after the shell's own, so that a host
/// with no SQLite module reads no shortcut it does not have. A line here is written from a handler, never from memory (<c>ShortcutSheetMatchesHandlersTests</c>,
/// <c>SqliteShortcutsTests</c>).
/// </summary>
/// <remarks>
/// The row grids answer to a key (<c>RowGrid.OnRowKeyAsync</c>). The SQL editor and the plan view are not here: the module has no console page yet and no plan.
/// </remarks>
internal static class SqliteShortcuts
{
    /// <summary>The groups, in the order the sheet lists them after the shell's own.</summary>
    public static IReadOnlyList<StudioShortcutGroup> Groups { get; } =
    [
        new(
            "Table rows (a row has focus)",
            [
                new StudioShortcut("Space", "Open or close the row in place"),
                new StudioShortcut("Enter", "Open the row's detail page, for a row that has one"),
                new StudioShortcut(["↑", "↓"], "Previous or next row"),
                new StudioShortcut(["Home", "End"], "First or last row"),
            ]),
    ];
}
