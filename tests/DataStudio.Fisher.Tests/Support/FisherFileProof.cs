using System.Security.Cryptography;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>
/// What a folder of database files looks like, to prove that a call left it as it was (D54): the files, the bytes of every database, the size of every <c>-wal</c>, and which databases are in WAL
/// mode. A read-only open of a WAL database nobody holds open adds SQLite's <c>-shm</c> and an empty <c>-wal</c> and nothing else (<see cref="AssertOnlyReadSidecarsAdded" />).
/// </summary>
internal sealed record FisherFileProof(string[] Files, Dictionary<string, string> Hashes, Dictionary<string, long> WalSizes, HashSet<string> WalModeDatabases)
{
    /// <summary>Looks at <paramref name="folder" /> with nobody holding its files open for writing.</summary>
    public static FisherFileProof Of(string folder)
    {
        string[] files = [.. Directory.EnumerateFiles(folder).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal)];
        Dictionary<string, string> hashes = [];
        Dictionary<string, long> wal = [];
        HashSet<string> walMode = [];

        foreach (string path in Directory.EnumerateFiles(folder, "*.db"))
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            if (stream.Length >= 20)
            {
                byte[] header = new byte[20];
                stream.ReadExactly(header);

                // The file header's read and write versions are 2 for a database in WAL mode.
                if (header[18] == 2 && header[19] == 2)
                {
                    walMode.Add(Path.GetFileName(path));
                }

                stream.Position = 0;
            }

            hashes[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(stream));
        }

        foreach (string path in Directory.EnumerateFiles(folder, "*-wal"))
        {
            wal[Path.GetFileName(path)] = new FileInfo(path).Length;
        }

        return new FisherFileProof(files, hashes, wal, walMode);
    }

    /// <summary>Fails unless <paramref name="after" /> is <paramref name="before" /> with at most the <c>-shm</c> and the empty <c>-wal</c> of a WAL database added.</summary>
    public static void AssertOnlyReadSidecarsAdded(FisherFileProof before, FisherFileProof after)
    {
        string[] added = [.. after.Files.Except(before.Files, StringComparer.Ordinal)];

        added.Where(x => !IsReadSidecar(x, before, after)).Should().BeEmpty("the only files a read may add are the -shm and the empty -wal of a database in WAL mode");
        before.Files.Except(after.Files, StringComparer.Ordinal).Should().BeEmpty("no file may go");
        after.Hashes.Should().Equal(before.Hashes, "no byte of any database may change");

        foreach ((string name, long size) in before.WalSizes)
        {
            after.WalSizes.Should().Contain(new KeyValuePair<string, long>(name, size), "a -wal that existed keeps its size");
        }
    }

    private static bool IsReadSidecar(string name, FisherFileProof before, FisherFileProof after) =>
        name.EndsWith(".db-wal", StringComparison.Ordinal)
            ? before.WalModeDatabases.Contains(name[..^4]) && after.WalSizes.TryGetValue(name, out long size) && size == 0
            : name.EndsWith(".db-shm", StringComparison.Ordinal) && before.WalModeDatabases.Contains(name[..^4]);
}
