namespace DataStudio.Sqlite.Tests.Support;

/// <summary>A folder of this test's own, in the temporary folder, deleted with it; every SQLite file the test makes is in it.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ds-sqlite-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    /// <summary>The path of <paramref name="name" /> in the folder; nothing is created.</summary>
    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>The path with forward slashes, as a SQL string literal wants it.</summary>
    public string Slashed => Path.Replace('\\', '/');

    public void Dispose()
    {
        // No pool is cleared here: clearing every pool of the process would close the pooled connections of other tests' files. A test that opens a pooled connection on a file of this
        // folder (to prove a pool is not shared) releases its own pool with SqliteConnection.ClearPool; every other connection string of the suite says Pooling=False.
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A test's own file that is still held is the OS's to release; the temporary folder is cleaned by the machine.
        }
    }
}
