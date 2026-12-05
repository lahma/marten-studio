using System.Security.Cryptography;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>
/// D54, on real files: every read the module's builders make leaves the file's bytes, its <c>-wal</c> size and <c>PRAGMA data_version</c> as they were, and creates no file that was missing - beside the
/// two sidecars SQLite's own read-only open of a closed WAL database adds. The reads are <see cref="EveryRead" />: each builder over each table of a store with the option variety of
/// <see cref="FisherStoreFile" />, with and without a tenant, run on the SQLite module's guarded runner.
/// </summary>
public class FisherReadsLeaveTheFileAloneTests
{
    /// <summary>The folder at a moment: its files, the bytes of each database, each <c>-wal</c>'s size, which databases' headers say WAL, and - with a connection held open - <c>PRAGMA data_version</c>.</summary>
    private sealed record Folder(string[] Files, Dictionary<string, string> Hashes, Dictionary<string, long> WalSizes, HashSet<string> WalModeDatabases, long? DataVersion);

    private static Folder Look(string folder, SqliteConnectionScope? keeper = null)
    {
        string[] files = [.. Directory.EnumerateFiles(folder).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal)];
        Dictionary<string, string> hashes = [];
        Dictionary<string, long> wal = [];
        HashSet<string> walMode = [];

        foreach (string path in Directory.EnumerateFiles(folder, "*.db"))
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] header = new byte[20];
            stream.ReadExactly(header);

            // The file header's read and write versions are 2 for a database in WAL mode.
            if (header[18] == 2 && header[19] == 2)
            {
                walMode.Add(Path.GetFileName(path));
            }

            stream.Position = 0;
            hashes[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(stream));
        }

        foreach (string path in Directory.EnumerateFiles(folder, "*-wal"))
        {
            wal[Path.GetFileName(path)] = new FileInfo(path).Length;
        }

        return new Folder(files, hashes, wal, walMode, keeper?.Scalar("PRAGMA data_version"));
    }

    /// <summary>
    /// What a read may add (D52): reading a database in WAL mode that nobody holds open makes SQLite's shared-memory index <c>-shm</c> and an empty <c>-wal</c> beside it, and nothing else. Any other new
    /// file, a file gone, a changed database byte or a non-empty or changed <c>-wal</c> is a write.
    /// </summary>
    private static void AssertOnlyReadSidecarsAdded(Folder before, Folder after)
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

    private static bool IsReadSidecar(string name, Folder before, Folder after) =>
        name.EndsWith(".db-wal", StringComparison.Ordinal)
            ? before.WalModeDatabases.Contains(name[..^4]) && after.WalSizes.TryGetValue(name, out long size) && size == 0
            : name.EndsWith(".db-shm", StringComparison.Ordinal) && before.WalModeDatabases.Contains(name[..^4]);

    /// <summary>
    /// Every builder, over every table the options declare, with and without the scope's tenant: the statements the witness runs. <paramref name="tenant" /> is the scope's tenant the tenanted variants name
    /// (a conjoined store's stream reads need one); <paramref name="streamId" /> is a stream id of the store.
    /// </summary>
    private static IEnumerable<FisherStatement> EveryRead(FisherSchema schema, object streamId, string tenant)
    {
        List<FisherStatement?> all =
        [
            FisherSchema.ActualColumnsStatement(),
            FisherStreamQueries.BuildPage(schema, null, true, null, null, 100),
            FisherStreamQueries.BuildPage(schema, tenant, false, "Order", new FisherStreamCursor("2999-01-01T00:00:00.000Z", tenant, "z"), 100),
            FisherStreamQueries.BuildOne(schema, streamId, tenant),
            FisherStreamQueries.BuildTenantsOfStream(schema, streamId),
            FisherStreamQueries.BuildCount(schema, null, true, null, 1000),
            FisherStreamQueries.BuildCount(schema, tenant, false, "Order", 1000),
            FisherEventQueries.BuildStreamEvents(schema, streamId, tenant, 1, true, FisherStoreFile.Big, 100),
            FisherEventQueries.BuildFeed(schema, null, null, null, null, true, true, true, FisherStoreFile.Big, 100),
            FisherEventQueries.BuildFeed(schema, tenant, "order_placed", 0, 99, false, false, false, 1000, 100),
            FisherEventQueries.BuildBySequence(schema, 1, null, true),
            FisherEventQueries.BuildBySequence(schema, 1, tenant, false),
            FisherEventQueries.BuildBinaryBody(schema, 1, tenant),
            FisherEventQueries.BuildLastSequence(schema, null),
            FisherEventQueries.BuildLastSequence(schema, tenant),
            FisherEventTypeQueries.BuildTypes(schema, null, true, 100),
            FisherEventTypeQueries.BuildTypes(schema, tenant, false, 100),
            FisherDeadLetterQueries.BuildPage(schema, null, null, null, null, 100, 100),
            FisherDeadLetterQueries.BuildPage(schema, tenant, "p", "s", new FisherDeadLetterCursor("2999-01-01T00:00:00.000Z", "z"), 100, 100),
            FisherDeadLetterQueries.BuildGroupRows(schema, tenant, 100, 100),
            FisherDeadLetterQueries.BuildOne(schema, "x", tenant, 100),
            FisherDeadLetterQueries.BuildCount(schema, null, null, null, 100),
            FisherDeadLetterQueries.BuildCount(schema, tenant, "p", "s", 100),
            FisherProgressionQueries.BuildRows(schema, 100),
            FisherProgressionQueries.BuildRow(schema, "x"),
            FisherProgressionQueries.BuildHighWaterMark(schema),
        ];

        foreach (FisherTableInfo table in schema.Documents)
        {
            all.Add(FisherDocumentQueries.BuildPage(table, null, FisherDeletedFilter.Include, null, null, null, FisherStoreFile.Big, 100));
            all.Add(FisherDocumentQueries.BuildPage(table, tenant, FisherDeletedFilter.Only, "dog", "a", tenant, 10, 100));
            all.Add(FisherDocumentQueries.BuildOne(table, "x", tenant));
            all.Add(FisherDocumentQueries.BuildCount(table, null, FisherDeletedFilter.Include, null, 1000));
            all.Add(FisherDocumentQueries.BuildCount(table, tenant, FisherDeletedFilter.Hide, "dog", 1000));
        }

        foreach (FisherTableInfo table in schema.TagTables)
        {
            all.Add(FisherTagQueries.BuildValues(schema, table, null, true, null, 100));
            all.Add(FisherTagQueries.BuildValues(schema, table, tenant, false, "a", 100));
            all.Add(FisherTagQueries.BuildEvents(schema, table, "x", tenant, 99, false, 1000, 100));
        }

        foreach (FisherTableInfo table in schema.NaturalKeyTables)
        {
            all.Add(FisherNaturalKeyQueries.BuildPage(schema, table, null, null, 100));
            all.Add(FisherNaturalKeyQueries.BuildPage(schema, table, tenant, "1", 100));
            all.Add(FisherNaturalKeyQueries.BuildByKey(schema, table, "1", tenant));
            all.Add(FisherNaturalKeyQueries.BuildForStream(schema, table, streamId, tenant));
        }

        return all.OfType<FisherStatement>();
    }

    [Fact]
    public async Task The_witness_runs_a_statement_of_every_builder_over_every_table()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();
        FisherStatement[] reads = [.. EveryRead(schema, "stream-1", FisherStoreFile.Acme)];

        reads.Length.Should().BeGreaterThan(40);

        foreach (FisherTableInfo table in schema.Documents.Concat(schema.TagTables).Concat(schema.NaturalKeyTables))
        {
            reads.Where(x => x.Text.Contains(table.Quoted, StringComparison.Ordinal)).Should().NotBeEmpty(table.Name + " is read by the witness");
        }

        foreach (FisherTableInfo table in new[] { schema.Events, schema.Streams, schema.Progression, schema.DeadLetters })
        {
            reads.Where(x => x.Text.Contains(table.Quoted, StringComparison.Ordinal)).Should().NotBeEmpty(table.Name + " is read by the witness");
        }

        reads.Select(static x => x.Text).Distinct().Count().Should().BeGreaterThan(40, "the statements differ: a tenant, a cap or a cursor changes the text");

        foreach (FisherStatement read in reads)
        {
            (await file.ReadAsync(c => FisherReads.Rows(c, read, static x => x.Names.Count()))).Should().NotBeNull("the guarded runner ran " + read.Text);
        }
    }

    [Fact]
    public void The_rule_accepts_only_the_sidecars_of_a_wal_database_and_nothing_else()
    {
        Folder before = new(["a.db", "a.db-wal"], new() { ["a.db"] = "H" }, new() { ["a.db-wal"] = 100 }, ["a.db"], null);

        AssertOnlyReadSidecarsAdded(before, before with { Files = ["a.db", "a.db-shm", "a.db-wal"] });

        FluentActions.Invoking(() => AssertOnlyReadSidecarsAdded(before, before with { WalSizes = new() { ["a.db-wal"] = 200 } })).Should().Throw<Exception>("a -wal that grew is a write");
        FluentActions.Invoking(() => AssertOnlyReadSidecarsAdded(before, before with { Files = ["a.db"], WalSizes = [] })).Should().Throw<Exception>("a file that went is a write");

        Folder bare = new(["a.db"], new() { ["a.db"] = "H" }, [], ["a.db"], null);

        AssertOnlyReadSidecarsAdded(bare, bare with { Files = ["a.db", "a.db-shm", "a.db-wal"], WalSizes = new() { ["a.db-wal"] = 0 } });

        FluentActions.Invoking(() => AssertOnlyReadSidecarsAdded(bare, bare with { Files = ["a.db", "a.db-wal"], WalSizes = new() { ["a.db-wal"] = 4096 } })).Should().Throw<Exception>("a non-empty -wal is a write");
        FluentActions.Invoking(() => AssertOnlyReadSidecarsAdded(bare, bare with { Files = ["a.db", "b.db"] })).Should().Throw<Exception>("another file is a write or a created file");
        FluentActions.Invoking(() => AssertOnlyReadSidecarsAdded(bare, bare with { Hashes = new() { ["a.db"] = "X" } })).Should().Throw<Exception>("a changed byte is a write");
        FluentActions.Invoking(() => AssertOnlyReadSidecarsAdded(bare with { WalModeDatabases = [] }, bare with { WalModeDatabases = [], Files = ["a.db", "a.db-shm"] })).Should().Throw<Exception>("a sidecar of a database not in WAL mode is not SQLite's read-only open");
    }

    [Fact]
    public async Task Reading_a_closed_database_adds_at_most_the_read_sidecars_and_changes_no_byte()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        FisherSchema schema = await file.SchemaAsync();
        string copy = await file.ClosedCopyAsync();
        string folder = Path.GetDirectoryName(copy)!;

        Folder before = Look(folder);
        before.WalModeDatabases.Should().Contain("store.db", "Fisher's files are in WAL mode");
        before.Files.Should().NotContain(["store.db-wal", "store.db-shm"], "nothing has opened the copy: this is the closed case");

        foreach (FisherStatement read in EveryRead(schema, file.StreamId, "*DEFAULT*"))
        {
            (await ReadCopyAsync(copy, c => FisherReads.Rows(c, read, static x => x.Names.Count()))).Should().NotBeNull();
        }

        AssertOnlyReadSidecarsAdded(before, Look(folder));
    }

    [Fact]
    public async Task Reading_a_closed_conjoined_database_adds_at_most_the_read_sidecars_and_changes_no_byte()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();
        string copy = await file.ClosedCopyAsync();
        string folder = Path.GetDirectoryName(copy)!;

        Folder before = Look(folder);
        before.Files.Should().NotContain(["store.db-wal", "store.db-shm"], "nothing has opened the copy: this is the closed case");

        foreach (FisherStatement read in EveryRead(schema, "stream-1", FisherStoreFile.Acme))
        {
            await ReadCopyAsync(copy, c => FisherReads.Rows(c, read, static x => x.Names.Count()));
        }

        AssertOnlyReadSidecarsAdded(before, Look(folder));
    }

    /// <summary>A read of the closed copy through the studio's own runner and guarded read connection, as the module reads a file.</summary>
    private static Task<T> ReadCopyAsync<T>(string copy, Func<SqliteConnection, T> work) =>
        new SqliteStatementRunner(TimeSpan.FromSeconds(30)).RunAsync("Data Source=" + copy, work, CancellationToken.None);

    [Fact]
    public async Task With_a_connection_held_open_every_read_leaves_the_bytes_the_wal_and_the_data_version_alone()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        FisherSchema schema = await file.SchemaAsync();

        await using SqliteConnectionScope keeper = new(file.ConnectionString + ";Mode=ReadWrite;Pooling=False");
        // The keeper reads once before the first look, so it is what holds the -wal and -shm: the store's pooled connections can be closed at any
        // moment by another test's SqliteConnection.ClearAllPools (process-wide), and a sidecar that comes and goes with them is not this test's subject.
        keeper.Scalar("select count(*) from sqlite_master");
        Folder before = Look(file.Folder, keeper);

        FisherStatement[] reads = [.. EveryRead(schema, file.StreamId, "*DEFAULT*")];

        foreach (FisherStatement read in reads)
        {
            (await file.ReadAsync(c => FisherReads.Rows(c, read, static x => x.Names.Count()))).Should().NotBeNull();
        }

        Folder after = Look(file.Folder, keeper);

        after.Files.Should().Equal(before.Files, "nothing creates a file while the test's own connection holds the sidecars (the closed-file tests say what a read adds when none does)");
        after.Hashes.Should().Equal(before.Hashes, "a read changes no byte of the database");
        after.WalSizes.Should().Equal(before.WalSizes);
        after.DataVersion.Should().Be(before.DataVersion, "no connection of the test saw a write");

        // The witness is not blind: a write by another connection moves it.
        await using (SqliteConnectionScope writer = new(file.ConnectionString + ";Mode=ReadWrite;Pooling=False"))
        {
            writer.Execute("insert into fi_event_progression (name, last_seq_id, last_updated) values ('Witness', 1, '2026-12-05T10:00:00.000Z')");
        }

        Look(file.Folder, keeper).DataVersion.Should().NotBe(before.DataVersion);
    }

    [Fact]
    public async Task With_a_connection_held_open_a_conjoined_stores_reads_leave_the_file_alone_too()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();

        await using SqliteConnectionScope keeper = new(file.ConnectionString + ";Mode=ReadWrite;Pooling=False");
        // The keeper reads once before the first look, so it is what holds the -wal and -shm: the store's pooled connections can be closed at any
        // moment by another test's SqliteConnection.ClearAllPools (process-wide), and a sidecar that comes and goes with them is not this test's subject.
        keeper.Scalar("select count(*) from sqlite_master");
        Folder before = Look(file.Folder, keeper);

        foreach (FisherStatement read in EveryRead(schema, "stream-1", FisherStoreFile.Acme))
        {
            await file.ReadAsync(c => FisherReads.Rows(c, read, static x => x.Names.Count()));
        }

        Folder after = Look(file.Folder, keeper);

        after.Files.Should().Equal(before.Files);
        after.Hashes.Should().Equal(before.Hashes);
        after.WalSizes.Should().Equal(before.WalSizes);
        after.DataVersion.Should().Be(before.DataVersion);
    }

    [Fact]
    public async Task A_missing_file_is_not_created_by_the_read_that_looks_for_its_tables()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            string path = Path.Combine(folder, "missing.db");
            SqliteStatementRunner runner = new(TimeSpan.FromSeconds(10));

            await FluentActions.Awaiting(() => runner.RunAsync("Data Source=" + path, FisherReads.ActualColumns, CancellationToken.None)).Should().ThrowAsync<Exception>();

            File.Exists(path).Should().BeFalse();
            Directory.EnumerateFileSystemEntries(folder).Should().BeEmpty();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_zero_byte_file_stays_zero_bytes_and_every_table_reads_as_not_created()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            string path = Path.Combine(folder, "empty.db");
            await File.WriteAllBytesAsync(path, [], TestContext.Current.CancellationToken);

            IReadOnlyDictionary<string, IReadOnlyList<string>> columns =
                await new SqliteStatementRunner(TimeSpan.FromSeconds(10)).RunAsync("Data Source=" + path, FisherReads.ActualColumns, CancellationToken.None);

            columns.Should().BeEmpty();
            new FileInfo(path).Length.Should().Be(0);
            Directory.EnumerateFileSystemEntries(folder).Should().ContainSingle();

            await using FisherStoreFile declaring = await FisherStoreFile.PlainAsync();
            FisherSchema schema = FisherSchema.From(declaring.Store, columns);
            EveryRead(schema, Guid.NewGuid(), "*DEFAULT*").Count(static x => !x.Text.Contains("sqlite_master", StringComparison.Ordinal)).Should().Be(0, "nothing is declared and present, so no builder answers");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }
}
