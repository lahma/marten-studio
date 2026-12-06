using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Fisher.Services;

/// <summary>
/// What makes two connection strings one physical file: the module's one answer, used wherever the reader compares files (hard-won: Fisher's own tenancies group by the connection string's text, so
/// <c>Data Source=a.db</c> and <c>Data Source=./a.db;Pooling=False</c> are two files to them and one to SQLite).
/// </summary>
/// <remarks>
/// <para>
/// <b>A file</b> is keyed by its full path: the <c>Data Source</c> (a <c>file:</c> URI's scheme and query stripped, as <see cref="SqliteDatabase.FilePath" /> has it) resolved against the process's current
/// directory, as SQLite resolves a relative path. The paths are compared without regard to case on Windows and macOS and ordinally elsewhere. <b>A memory database, or a string that does not parse,</b> is keyed
/// by the connection string itself, compared ordinally: two memory databases of different names are two databases.
/// </para>
/// <para>Nothing here touches the file system beyond resolving a path: a file is never opened, or looked for.</para>
/// </remarks>
internal static class FisherFileKey
{
    /// <summary>How keys are compared: without regard to case where the file system is not case-sensitive (Windows and macOS), ordinally elsewhere.</summary>
    public static StringComparer Comparer { get; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The key of the file <paramref name="connectionString" /> names.</summary>
    /// <param name="connectionString">A SQLite connection string, as Fisher holds it.</param>
    public static string Of(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        SqliteDatabase probe = new("key", connectionString, null);

        if (probe.IsInMemory || probe.FilePath.Length == 0)
        {
            return connectionString;
        }

        try
        {
            return Path.GetFullPath(probe.FilePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // A path that cannot be resolved is its connection string, which is never merged with another's.
            return connectionString;
        }
    }
}
