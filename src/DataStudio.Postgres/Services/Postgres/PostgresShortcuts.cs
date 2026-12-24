using DataStudio.Database.Services;
using DataStudio.Services;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>
/// The keyboard shortcuts of the components this module shows: the database kit's (<see cref="DatabaseShortcuts" />: the console's editor and the row grid) and those of its
/// own components, the Plan page's paste box (<c>enhancePasteBox</c> in studio.js) and the plan icicle (<c>PlanIcicle.KeyAsync</c>). Listed by the database module
/// (<c>DatabaseStudioModule</c>), so that a host with no database module reads no shortcut it does not have.
/// </summary>
internal static class PostgresShortcuts
{
    /// <summary>The groups, in the order the sheet lists them after the shell's own.</summary>
    public static IReadOnlyList<StudioShortcutGroup> Groups { get; } =
    [
        DatabaseShortcuts.SqlEditor,
        new(
            "Plan paste box",
            [
                new StudioShortcut("Ctrl+Enter", "Draw the pasted plan (Cmd+Enter on a Mac)"),
            ]),
        DatabaseShortcuts.TableRows,
        new(
            "Plan icicle (a frame has focus)",
            [
                new StudioShortcut("↑", "The frame's parent"),
                new StudioShortcut("↓", "Its first child"),
                new StudioShortcut(["←", "→"], "Previous or next sibling"),
                new StudioShortcut(["Enter", "Space"], "Select the frame"),
            ]),
    ];
}
