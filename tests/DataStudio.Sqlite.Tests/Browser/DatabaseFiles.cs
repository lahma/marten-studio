using System.Security.Cryptography;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// What a read could change in the sample's folder, taken at a moment: which files there are, the bytes of each database file (hashed), which databases are in WAL mode (the file's own
/// header says), the size of each <c>-wal</c> and <c>PRAGMA data_version</c> as a connection of the test's own sees it. The last is the one that sees a write another connection committed
/// while this one stayed open, which is why the connections are held for the whole run (<see cref="Keeper" />): a fresh connection would answer the same number before and after.
/// </summary>
/// <param name="Files">Every file name in the folder, ordered.</param>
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
    /// <param name="folder">The sample's throwaway folder.</param>
    /// <param name="keepers">The test's own open connections, or <see langword="null" /> before the test has opened any (nothing of the test's may touch a file before the first snapshot).</param>
    public static DatabaseFiles Read(string folder, Keeper? keepers)
    {
        string[] files = [.. Directory.EnumerateFiles(folder).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal)];
        Dictionary<string, string> hashes = new(StringComparer.Ordinal);
        HashSet<string> walMode = new(StringComparer.Ordinal);
        Dictionary<string, long> wal = new(StringComparer.Ordinal);

        foreach (string path in Directory.EnumerateFiles(folder, "*.db"))
        {
            string name = Path.GetFileName(path);

            // Shared for reading: the sample's connections hold the file open.
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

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

    /// <summary>The test's own connections to every database file of the folder, opened for the run and closed before the host stops (a file held open cannot be removed on Windows).</summary>
    internal sealed class Keeper : IDisposable
    {
        private readonly SortedDictionary<string, SqliteConnection> connections = new(StringComparer.Ordinal);

        /// <summary>Opens a connection to each <c>.db</c> file in <paramref name="folder" />, not pooled, never created and never given a transaction.</summary>
        /// <param name="folder">The sample's throwaway folder.</param>
        public Keeper(string folder)
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*.db"))
            {
                SqliteConnection connection = new("Data Source=" + path + ";Mode=ReadWrite;Pooling=False");
                connection.Open();
                connections[Path.GetFileName(path)] = connection;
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
