using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// How the module's own pages (Connection and Storage) turn a scope into the database behind it: the scope policy decides, and what it refuses or does not find is a sentence the page
/// says, not an exception it renders. No capability is asked, so nothing is audited (AGENTS.md hard rule 5: neither page is a read authorized like a write), but for the one read
/// that is: measuring the tables, which passes its capability and audits itself in <c>SqliteStorageReader</c>.
/// </summary>
internal static class SqlitePageSource
{
    /// <summary>
    /// Resolves <paramref name="scope" /> (a database has no tenant, so one is dropped) to its SQLite database, or says why it cannot: a refusal of the scope policy as
    /// <paramref name="notAuthorized" />, a source that is not there as the resolver's own sentence. A source that will not build is thrown (<see cref="DatabasePageSource" />).
    /// </summary>
    /// <param name="resolver">The circuit's resolver.</param>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="notAuthorized">What the page says to a visitor the scope policy refused.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    /// <param name="capability">The capability the read is authorized with (the write policy is asked with it), or <see langword="null" /> for the source policy alone.</param>
    public static Task<(SqliteDatabase? Database, string? Refusal)> ResolveAsync(
        StudioSourceResolver resolver,
        StudioScope scope,
        string notAuthorized,
        CancellationToken cancellationToken,
        string? capability = null) =>
        DatabasePageSource.ResolveAsync<SqliteDatabase>(resolver, scope, notAuthorized, SqliteWords.ReadsOnlyItsOwnDatabases, cancellationToken, capability);

    /// <summary>
    /// The size of the file beside the database's - <paramref name="suffix" /> is <c>-wal</c> or <c>-shm</c>, or empty for the database file itself - or <see langword="null" /> when it is not
    /// there or there is no file (a memory database reports an empty path). The file system's answer; no byte is read.
    /// </summary>
    /// <param name="path">The database's path, as SQLite reports it.</param>
    /// <param name="inMemory">Whether the database is a memory database.</param>
    /// <param name="suffix">What follows the path.</param>
    public static long? FileSize(string path, bool inMemory, string suffix)
    {
        if (inMemory || path.Length == 0)
        {
            return null;
        }

        try
        {
            FileInfo info = new(path + suffix);
            return info.Exists ? info.Length : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
