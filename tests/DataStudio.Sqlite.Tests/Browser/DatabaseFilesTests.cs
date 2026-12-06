using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The detectors of the browser suite's read-never-writes proof, tried on their own (no browser): they hold when nothing happens and fire on each thing a write changes, in WAL mode and in
/// rollback-journal mode alike, and the one exception (the <c>-shm</c> and the empty <c>-wal</c> a read-only open of a WAL database makes, D52) is allowed for exactly what it is. Without this, a
/// comparison that could never fail would pass the suite.
/// </summary>
public sealed class DatabaseFilesTests
{
    private static string CreateDatabase(TempFolder folder, bool wal, string name = "proof.db")
    {
        string path = folder.File(name);

        using SqliteConnection connection = new("Data Source=" + path + ";Pooling=False");
        connection.Open();

        if (wal)
        {
            TestDatabase.Execute(connection, "PRAGMA journal_mode = WAL");
        }

        TestDatabase.Execute(connection, "CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)");
        TestDatabase.Execute(connection, "INSERT INTO t (v) VALUES ('one')");

        return path;
    }

    private static DatabaseFiles.Keeper Hold(TempFolder folder)
    {
        DatabaseFiles.Keeper keeper = new(folder.Path);
        _ = keeper.DataVersions();

        return keeper;
    }

    /// <summary>The studio's own read connection reading the file: <c>Mode=ReadOnly</c>, a private cache, no pooling, never closing before it has read.</summary>
    private static void ReadAsTheStudioDoes(string path)
    {
        using DataStudio.Sqlite.Internal.Sql.SqliteReadConnection connection = DataStudio.Sqlite.Internal.Sql.SqliteReadConnection.Create(TestDatabase.HostString(path));
        connection.Open();

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select count(*) from t";
        _ = command.ExecuteScalar();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reading_twice_with_nothing_between_finds_nothing_changed(bool wal)
    {
        using TempFolder folder = new();
        _ = CreateDatabase(folder, wal);
        using DatabaseFiles.Keeper keeper = Hold(folder);

        DatabaseFiles before = DatabaseFiles.Read(folder.Path, keeper);

        before.DataVersions.Should().ContainKey("proof.db");
        before.Hashes.Should().ContainKey("proof.db");
        before.WalModeDatabases.Contains("proof.db").Should().Be(wal, "the header says which journal mode the file is in");

        Action same = () => ReadOnlyProof.AssertUnchanged(before, DatabaseFiles.Read(folder.Path, keeper), "nothing");

        same.Should().NotThrow();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_write_by_another_connection_is_seen_in_the_data_version_the_bytes_or_the_wal(bool wal)
    {
        using TempFolder folder = new();
        string path = CreateDatabase(folder, wal);
        using DatabaseFiles.Keeper keeper = Hold(folder);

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
        _ = CreateDatabase(folder, wal: true);
        using DatabaseFiles.Keeper keeper = Hold(folder);

        DatabaseFiles before = DatabaseFiles.Read(folder.Path, keeper);
        File.WriteAllText(folder.File("appeared.txt"), "a file the sample names but has not created");

        Action appeared = () => ReadOnlyProof.AssertUnchanged(before, DatabaseFiles.Read(folder.Path, keeper), "a new file");

        appeared.Should().Throw<Exception>().WithMessage("*appeared.txt*");
    }

    [Fact]
    public void A_read_only_open_of_a_WAL_database_may_add_its_shm_and_an_empty_wal_and_nothing_else()
    {
        using TempFolder folder = new();
        string path = CreateDatabase(folder, wal: true);

        // The last connection closed, so there is no -wal and no -shm: the sample's own state after it wrote its demo file.
        DatabaseFiles initial = DatabaseFiles.Read(folder.Path, null);
        initial.Files.Should().Equal("proof.db");

        ReadAsTheStudioDoes(path);

        DatabaseFiles after = DatabaseFiles.Read(folder.Path, null);

        Action allowed = () => ReadOnlyProof.AssertOnlyReadSidecarsAdded(initial, after, "the studio's read");

        allowed.Should().NotThrow("the -shm and the empty -wal of a read-only open are the one thing a read may add");
        after.Files.Except(initial.Files).Should().Contain("proof.db-shm", "the read-only open did make the exception's files, so that the assertion above allowed something").And.OnlyContain(x => x == "proof.db-shm" || x == "proof.db-wal");
        after.Hashes.Should().BeEquivalentTo(initial.Hashes, "and the database's bytes are the same");
    }

    [Fact]
    public void Any_other_new_file_a_non_empty_wal_and_a_sidecar_of_a_rollback_journal_database_are_not_the_exception()
    {
        using TempFolder folder = new();
        _ = CreateDatabase(folder, wal: true);
        _ = CreateDatabase(folder, wal: false, "journal.db");
        DatabaseFiles initial = DatabaseFiles.Read(folder.Path, null);

        // A file that is neither.
        File.WriteAllText(folder.File("stray.txt"), "x");
        Action stray = () => ReadOnlyProof.AssertOnlyReadSidecarsAdded(initial, DatabaseFiles.Read(folder.Path, null), "a stray file");
        stray.Should().Throw<Exception>().WithMessage("*stray.txt*");
        File.Delete(folder.File("stray.txt"));

        // A -shm beside a rollback-journal database is not a read-only open's: only a WAL database makes one.
        File.WriteAllText(folder.File("journal.db-shm"), "x");
        Action shm = () => ReadOnlyProof.AssertOnlyReadSidecarsAdded(initial, DatabaseFiles.Read(folder.Path, null), "a -shm beside a journal database");
        shm.Should().Throw<Exception>().WithMessage("*journal.db-shm*");
        File.Delete(folder.File("journal.db-shm"));

        // A -wal with something in it is a write that was left in the log.
        File.WriteAllText(folder.File("proof.db-wal"), "not empty");
        Action wal = () => ReadOnlyProof.AssertOnlyReadSidecarsAdded(initial, DatabaseFiles.Read(folder.Path, null), "a -wal with content");
        wal.Should().Throw<Exception>().WithMessage("*proof.db-wal*");
        File.Delete(folder.File("proof.db-wal"));

        // A byte of a database changed, and a file that went.
        File.AppendAllText(folder.File("journal.db"), "x");
        Action bytes = () => ReadOnlyProof.AssertOnlyReadSidecarsAdded(initial, DatabaseFiles.Read(folder.Path, null), "a changed byte");
        bytes.Should().Throw<Exception>();
    }
}
