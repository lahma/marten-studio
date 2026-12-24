using DataStudio.Database.Services;
using DataStudio.Services;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>
/// The keyboard shortcuts of the components this module shows, listed by the database module (<c>DatabaseStudioModule</c>) after the shell's own, so that a host with no
/// Firebird module reads no shortcut it does not have. They are all the database kit's (<see cref="DatabaseShortcuts" />): the console's editor and the row grid.
/// </summary>
internal static class FirebirdShortcuts
{
    /// <summary>The groups, in the order the sheet lists them after the shell's own.</summary>
    public static IReadOnlyList<StudioShortcutGroup> Groups { get; } =
    [
        DatabaseShortcuts.SqlEditor,
        DatabaseShortcuts.TableRows,
    ];
}
