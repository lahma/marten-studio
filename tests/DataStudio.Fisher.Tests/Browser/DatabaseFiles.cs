using System.Security.Cryptography;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// What a read could change in a folder of Fisher's files, taken at a moment: which files there are (the tenant files of the secondary store are in a folder below), the bytes of each
/// database file (hashed), which databases are in WAL mode (the file's own header says), the size of each <c>-wal</c> and <c>PRAGMA data_version</c> as a connection of the test's own sees
/// it. The last is the one that sees a write another connection committed while this one stayed open, which is why the connections are held for the whole walk (<see cref="Keeper" />): a
/// fresh connection would answer the same number before and after.
/// </summary>
/// <param name="Files">Every file's path relative to the folder, with forward slashes, ordered.</param>
/// <param name="Hashes">The SHA-256 of each <c>.db</c> file's bytes.</param>
/// <param name="WalModeDatabases">The <c>.db</c> files whose header says they are in WAL mode.</param>
/// <param name="WalSizes">The length of each <c>-wal</c> file beside a database.</param>
/// <param name="DataVersions">What <c>PRAGMA data_version</c> answered on the test's own connection to each database; empty when no connection of the test's was open.</param>
internal sealed record DatabaseFiles(
    IReadOnlyList<string> Files,
    IReadOnlyDictionary<string, string> Hashes,
    IReadOnlySet<string> WalModeDatabases,
    IReadOnlyDictionary<string, long> WalSizes,
    IReadOnlyDictionary<string, long> DataVersions)
{
    /// <summary>Reads the folder now, asking each of <paramref name="keepers" /> its <c>data_version</c> when there are any.</summary>
    /// <param name="folder">The folder the stores' files are in.</param>
    /// <param name="keepers">The test's own open connections, or <see langword="null" /> before the test has opened any.</param>
    public static DatabaseFiles Read(string folder, Keeper? keepers)
    {
        string[] files = [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(x => Relative(folder, x)).Order(StringComparer.Ordinal)];
        Dictionary<string, string> hashes = new(StringComparer.Ordinal);
        HashSet<string> walMode = new(StringComparer.Ordinal);
        Dictionary<string, long> wal = new(StringComparer.Ordinal);

        foreach (string name in files.Where(static x => x.EndsWith(".db", StringComparison.Ordinal)))
        {
            // Shared for reading: the host's connections hold the file open.
            using FileStream stream = new(Path.Combine(folder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // Bytes 18 and 19 of the header are the file format's write and read versions: 2 means WAL.
            byte[] header = new byte[20];
            int read = stream.Read(header, 0, header.Length);

            if (read == header.Length && header[18] == 2 && header[19] == 2)
            {
                walMode.Add(name);
            }

            stream.Position = 0;
            hashes[name] = Convert.ToHexString(SHA256.HashData(stream));
        }

        foreach (string name in files.Where(static x => x.EndsWith(".db-wal", StringComparison.Ordinal)))
        {
            wal[name] = new FileInfo(Path.Combine(folder, name)).Length;
        }

        return new DatabaseFiles(files, hashes, walMode, wal, keepers?.DataVersions() ?? []);
    }

    private static string Relative(string folder, string path) => Path.GetRelativePath(folder, path).Replace('\\', '/');

    /// <summary>The test's own connections to every database file of the folder, opened for the walk and closed before the host stops (a file held open cannot be removed on Windows).</summary>
    internal sealed class Keeper : IDisposable
    {
        private readonly SortedDictionary<string, SqliteConnection> connections = new(StringComparer.Ordinal);

        /// <summary>Opens a connection to each <c>.db</c> file under <paramref name="folder" />, not pooled, never created and never given a transaction.</summary>
        /// <param name="folder">The folder the stores' files are in.</param>
        public Keeper(string folder)
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*.db", SearchOption.AllDirectories))
            {
                SqliteConnection connection = new("Data Source=" + path + ";Mode=ReadWrite;Pooling=False");
                connection.Open();
                connections[Relative(folder, path)] = connection;
            }
        }

        /// <summary>The number of databases held.</summary>
        public int Count => connections.Count;

        /// <summary>Each database's <c>PRAGMA data_version</c>.</summary>
        public Dictionary<string, long> DataVersions()
        {
            Dictionary<string, long> versions = new(StringComparer.Ordinal);

            foreach ((string name, SqliteConnection connection) in connections)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "PRAGMA data_version";
                versions[name] = Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            }

            return versions;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            foreach (SqliteConnection connection in connections.Values)
            {
                connection.Dispose();
            }

            connections.Clear();
        }
    }
}

/// <summary>The comparisons of two <see cref="DatabaseFiles" />: nothing a read could have changed has changed, and the only files a read adds are the ones D52 accepts.</summary>
internal static class ReadOnlyProof
{
    /// <summary>
    /// The one exception to "a read adds no file" (D52, REVIEW-2B and REVIEW-2F): a read-only open of a database in WAL mode that nobody holds open makes the <b>shared-memory index
    /// <c>-shm</c></b> and an <b>empty <c>-wal</c></b> beside it (SQLite's own, so that a reader can find the log), and leaves them. Nothing else is added, and nothing is removed.
    /// </summary>
    /// <param name="initial">The folder as it was settled, before any read.</param>
    /// <param name="after">The folder now.</param>
    /// <param name="walk">What was done between the two, for the failure message.</param>
    public static void AssertOnlyReadSidecarsAdded(DatabaseFiles initial, DatabaseFiles after, string walk)
    {
        after.Files.Where(x => !initial.Files.Contains(x, StringComparer.Ordinal)).Where(x => !IsReadOnlyOpenSidecar(x, initial, after)).Should().BeEmpty(
            "the only files a read may add are the -shm and the empty -wal a read-only open of a WAL database makes (D52), and every other new file is a write, during " + walk);
        initial.Files.Where(x => !after.Files.Contains(x, StringComparer.Ordinal)).Should().BeEmpty("no file of the folder may go during " + walk);
        after.Hashes.Should().BeEquivalentTo(initial.Hashes, "no .db file may change a byte and none may appear during " + walk);
    }

    private static bool IsReadOnlyOpenSidecar(string name, DatabaseFiles initial, DatabaseFiles after)
    {
        if (name.EndsWith(".db-wal", StringComparison.Ordinal))
        {
            return initial.WalModeDatabases.Contains(name[..^4]) && after.WalSizes.TryGetValue(name, out long length) && length == 0;
        }

        return name.EndsWith(".db-shm", StringComparison.Ordinal) && initial.WalModeDatabases.Contains(name[..^4]);
    }

    /// <summary>Fails when <paramref name="after" /> differs from <paramref name="before" /> in any of its four parts.</summary>
    /// <param name="before">The snapshot taken before the walk.</param>
    /// <param name="after">The snapshot taken after it.</param>
    /// <param name="walk">What was done between the two, for the failure message.</param>
    public static void AssertUnchanged(DatabaseFiles before, DatabaseFiles after, string walk)
    {
        after.Files.Should().Equal(before.Files, "no file may appear, and none may go, during " + walk);
        after.Hashes.Should().BeEquivalentTo(before.Hashes, "every database file has the same bytes after " + walk);
        after.WalSizes.Should().BeEquivalentTo(before.WalSizes, "every -wal is as big as it was after " + walk);
        after.DataVersions.Should().BeEquivalentTo(before.DataVersions, "no other connection committed a write (PRAGMA data_version) during " + walk);
    }
}
