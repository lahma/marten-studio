using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>
/// A directory of the test's own, where the SQLite files of a Fisher store are named but, unless the test makes one, not created - so that <see cref="Entries" /> before and after a call is
/// the proof that the call made no file, no directory entry, and no <c>-wal</c> or <c>-shm</c> beside one.
/// </summary>
internal sealed class TempFiles : IDisposable
{
    public TempFiles()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "datastudio-fisher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    /// <summary>The directory.</summary>
    public string Path { get; }

    /// <summary>A file's path in the directory.</summary>
    /// <param name="name">The file's name.</param>
    public string FileNamed(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>The connection string for a file in the directory, as a host writes one.</summary>
    /// <param name="name">The file's name.</param>
    public string ConnectionStringFor(string name) => new SqliteConnectionStringBuilder { DataSource = FileNamed(name) }.ToString();

    /// <summary>Everything below the directory, files and directories, relative and in order.</summary>
    public string[] Entries() =>
    [
        .. Directory.EnumerateFileSystemEntries(Path, "*", SearchOption.AllDirectories)
            .Select(x => System.IO.Path.GetRelativePath(Path, x))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Makes an empty file, which is all a listing asks of a file: that it is there.</summary>
    /// <param name="name">The file's name.</param>
    public void Touch(string name) => File.WriteAllBytes(FileNamed(name), []);

    public void Dispose()
    {
        // Fisher pools its connections: release the files before they are deleted.
        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A temp directory a scanner still holds is left to the system's own cleaning.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>A document type the tests give a Fisher store.</summary>
public sealed class Sighting
{
    /// <summary>The document's id.</summary>
    public Guid Id { get; set; }

    /// <summary>A label.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>An event the tests append to a store.</summary>
/// <param name="Name">A label.</param>
public sealed record SightingRecorded(string Name);

/// <summary>The marker interface of a second Fisher store.</summary>
public interface IArchiveStore : global::Fisher.IDocumentStore;
