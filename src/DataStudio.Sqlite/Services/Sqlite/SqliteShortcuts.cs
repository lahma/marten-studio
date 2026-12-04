using DataStudio.Services;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// The keyboard shortcuts of the components that live in the SQLite module, listed by the database module (<c>DatabaseStudioModule</c>) after the shell's own, so that a host with no
/// SQLite module reads no shortcut it does not have. A line here is written from a handler, never from memory (<c>ShortcutSheetMatchesHandlersTests</c>).
/// </summary>
/// <remarks>
/// <b>None yet.</b> The module's own pages - the overview, Connection and Storage - answer to no key of their own, and the components that do (the SQL editor, the row grids) are the
/// database kit's and arrive with the packets that bring their pages. A group is added here in the same change as the handler it lists.
/// </remarks>
internal static class SqliteShortcuts
{
    /// <summary>The groups, in the order the sheet lists them after the shell's own.</summary>
    public static IReadOnlyList<StudioShortcutGroup> Groups { get; } = [];
}
