using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Fisher.Services;

/// <summary>
/// What makes two connection strings spellings of one physical file, as far as the studio can tell without looking at the file system: the module's one answer, used wherever it compares files (Fisher's own
/// tenancies up to 2.0.0-rc.5 group by the connection string's text (a fixed tenancy groups by the file from rc.6, fisher#726), so <c>Data Source=a.db</c> and <c>Data Source=./a.db;Pooling=False</c> are two files to them and one to SQLite).
/// </summary>
/// <remarks>
/// <para>
/// <b>A file</b> is keyed by its full path, resolved as SQLite opens it: the <c>Data Source</c> of a <c>file:</c> URI parsed by SQLite's own rules (<see cref="SqliteDatabase.FilePath" />), a plain path through
/// Microsoft.Data.Sqlite's <c>DataDirectory</c> rule and <c>Path.GetFullPath</c>: <see cref="SqliteDatabase.ResolvedFilePath" />, the SQLite module's one home of the rule. <b>A memory database, a string that does not parse and a path that cannot be resolved</b> are keyed by the
/// connection string itself.
/// </para>
/// <para>
/// <b>Keys are compared by <see cref="Comparer" />, without regard to case on Windows and macOS and ordinally elsewhere</b> - for every key, a memory database's name included. That is the default file system's
/// rule; a case-sensitive volume on Windows or macOS makes two files of one key, and a case-insensitive one elsewhere makes one file of two keys. A link, a junction, an 8.3 name or a mapped drive is another
/// spelling of a path the key cannot see through. Nothing here opens a file or looks for one.
/// </para>
/// </remarks>
internal static class FisherFileKey
{
    /// <summary>How keys are compared: without regard to case where the file system is not case-sensitive (Windows and macOS), ordinally elsewhere.</summary>
    public static StringComparer Comparer { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The key of the file <paramref name="connectionString" /> names.</summary>
    /// <param name="connectionString">A SQLite connection string, as Fisher holds it.</param>
    public static string Of(string connectionString) => Resolve(connectionString).Key;

    /// <summary>Whether <paramref name="connectionString" /> names a file: a path that parses and resolves, and not a memory database.</summary>
    /// <param name="connectionString">A SQLite connection string.</param>
    public static bool NamesAFile(string connectionString) => Resolve(connectionString).IsFile;

    private static (string Key, bool IsFile) Resolve(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        // A memory database, a string that does not parse and a path that cannot be resolved have no resolved path, and are their connection string, which is never merged with another's.
        string resolved = new SqliteDatabase("key", connectionString, null).ResolvedFilePath;

        return resolved.Length == 0 ? (connectionString, false) : (resolved, true);
    }
}
