using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The detector of the browser suite's read-never-writes proof, tried on its own (no browser): it holds when nothing happens and fires on each thing a write by another connection changes,
/// so that "nothing changed" in the walk means something. Without this, a comparison that could never fail would pass the suite.
/// </summary>
public sealed class DatabaseFilesTests
{
    private static string CreateDatabase(TempFolder folder)
    {
        string path = folder.File("proof.db");

        using SqliteConnection connection = new("Data Source=" + path + ";Pooling=False");
        connection.Open();
        TestDatabase.Execute(connection, "PRAGMA journal_mode = WAL");
        TestDatabase.Execute(connection, "CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)");
        TestDatabase.Execute(connection, "INSERT INTO t (v) VALUES ('one')");

        return path;
    }

    [Fact]
    public void Reading_twice_with_nothing_between_finds_nothing_changed()
    {
        using TempFolder folder = new();
        _ = CreateDatabase(folder);
        using DatabaseFiles.Keeper keeper = new(folder.Path);
        _ = keeper.DataVersions();

        DatabaseFiles before = DatabaseFiles.Read(folder.Path, keeper);

        before.DataVersions.Should().ContainKey("proof.db");
        before.Hashes.Should().ContainKey("proof.db");

        Action same = () => ReadOnlyProof.AssertUnchanged(before, DatabaseFiles.Read(folder.Path, keeper), "nothing");

        same.Should().NotThrow();
    }

    [Fact]
    public void A_write_by_another_connection_is_seen_in_the_data_version_the_bytes_or_the_wal()
    {
        using TempFolder folder = new();
        string path = CreateDatabase(folder);
        using DatabaseFiles.Keeper keeper = new(folder.Path);
        _ = keeper.DataVersions();

        DatabaseFiles before = DatabaseFiles.Read(folder.Path, keeper);

        using (SqliteConnection writer = new("Data Source=" + path + ";Pooling=False"))
        {
            writer.Open();
            TestDatabase.Execute(writer, "INSERT INTO t (v) VALUES ('two')");
        }

        DatabaseFiles after = DatabaseFiles.Read(folder.Path, keeper);

        after.DataVersions["proof.db"].Should().NotBe(before.DataVersions["proof.db"], "data_version is what a connection that stayed open sees of another's commit");

        Action changed = () => ReadOnlyProof.AssertUnchanged(before, after, "a write");

        changed.Should().Throw<Exception>();
    }

    [Fact]
    public void A_file_that_appears_in_the_folder_is_seen()
    {
        using TempFolder folder = new();
        _ = CreateDatabase(folder);
        using DatabaseFiles.Keeper keeper = new(folder.Path);
        _ = keeper.DataVersions();

        DatabaseFiles before = DatabaseFiles.Read(folder.Path, keeper);
        File.WriteAllText(folder.File("appeared.txt"), "a file the sample names but has not created");

        Action appeared = () => ReadOnlyProof.AssertUnchanged(before, DatabaseFiles.Read(folder.Path, keeper), "a new file");

        appeared.Should().Throw<Exception>().WithMessage("*appeared.txt*");
    }
}
