using System.Security.Cryptography;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>
/// D54, on real files: every read the module's builders make leaves the file's bytes, its <c>-wal</c> size and <c>PRAGMA data_version</c> as they were, and creates no file that was missing. The
/// reads are every builder over every table of a store with the option variety of <see cref="FisherStoreFile" />, run on the SQLite module's guarded runner.
/// </summary>
public class FisherReadsLeaveTheFileAloneTests
{
    private sealed record Snapshot(string[] Files, Dictionary<string, string> Hashes, Dictionary<string, long> WalSizes, long DataVersion);

    private static Snapshot Take(string folder, SqliteConnectionScope keeper)
    {
        string[] files = [.. Directory.EnumerateFiles(folder).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal)];
        Dictionary<string, string> hashes = [];
        Dictionary<string, long> wal = [];

        foreach (string path in Directory.EnumerateFiles(folder, "*.db"))
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            hashes[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(stream));

            if (File.Exists(path + "-wal"))
            {
                wal[Path.GetFileName(path) + "-wal"] = new FileInfo(path + "-wal").Length;
            }
        }

        return new Snapshot(files, hashes, wal, keeper.Scalar("PRAGMA data_version"));
    }

    private static IEnumerable<FisherStatement> EveryRead(FisherSchema schema)
    {
        List<FisherStatement?> all =
        [
            FisherStreamQueries.BuildPage(schema, null, true, null, null, 100),
            FisherStreamQueries.BuildCount(schema, null, true, null, 1000),
            FisherEventQueries.BuildFeed(schema, null, null, null, null, true, true, true, 100),
            FisherEventQueries.BuildFeed(schema, null, null, null, null, false, false, false, 100),
            FisherEventQueries.BuildBySequence(schema, 1, null, true),
            FisherEventQueries.BuildBinaryBody(schema, 1, null),
            FisherEventQueries.BuildLastSequence(schema, null),
            FisherEventTypeQueries.BuildTypes(schema, null, true, 100),
            FisherDeadLetterQueries.BuildPage(schema, null, null, null, null, 100, 100),
            FisherDeadLetterQueries.BuildCount(schema, null, null, null, 100),
            FisherProgressionQueries.BuildRows(schema),
            FisherProgressionQueries.BuildHighWaterMark(schema),
            FisherSchema.ActualColumnsStatement(),
        ];

        foreach (FisherTableInfo table in schema.Documents)
        {
            all.Add(FisherDocumentQueries.BuildPage(table, null, FisherDeletedFilter.Include, null, null, null, 100));
            all.Add(FisherDocumentQueries.BuildCount(table, null, FisherDeletedFilter.Include, null, 1000));
        }

        foreach (FisherTableInfo table in schema.TagTables)
        {
            all.Add(FisherTagQueries.BuildValues(table, null, 100));
        }

        foreach (FisherTableInfo table in schema.NaturalKeyTables)
        {
            all.Add(FisherNaturalKeyQueries.BuildPage(table, null, null, 100));
        }

        return all.OfType<FisherStatement>();
    }

    [Fact]
    public async Task Every_read_leaves_the_files_bytes_its_wal_and_its_data_version_alone()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        FisherSchema schema = await file.SchemaAsync();

        await using SqliteConnectionScope keeper = new(file.ConnectionString + ";Mode=ReadWrite;Pooling=False");
        Snapshot before = Take(file.Folder, keeper);

        FisherStatement[] reads = [.. EveryRead(schema)];
        reads.Length.Should().BeGreaterThan(15, "the scan reads every table the options declare");

        foreach (FisherStatement read in reads)
        {
            (await file.ReadAsync(c => FisherReads.Rows(c, read, static x => x.Names.Count()))).Should().NotBeNull();
        }

        Snapshot after = Take(file.Folder, keeper);

        after.Files.Should().Equal(before.Files, "a read creates no file");
        after.Hashes.Should().Equal(before.Hashes, "a read changes no byte of the database");
        after.WalSizes.Should().Equal(before.WalSizes);
        after.DataVersion.Should().Be(before.DataVersion, "no connection of the test saw a write");

        // The witness is not blind: a write by another connection moves it.
        await using (SqliteConnectionScope writer = new(file.ConnectionString + ";Mode=ReadWrite;Pooling=False"))
        {
            writer.Execute("insert into fi_event_progression (name, last_seq_id, last_updated) values ('Witness', 1, '2026-12-05T10:00:00.000Z')");
        }

        Take(file.Folder, keeper).DataVersion.Should().NotBe(before.DataVersion);
    }

    [Fact]
    public async Task Every_read_of_a_conjoined_store_leaves_the_file_alone_too()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();

        await using SqliteConnectionScope keeper = new(file.ConnectionString + ";Mode=ReadWrite;Pooling=False");
        Snapshot before = Take(file.Folder, keeper);

        foreach (FisherStatement read in EveryRead(schema))
        {
            await file.ReadAsync(c => FisherReads.Rows(c, read, static x => x.Names.Count()));
        }

        Snapshot after = Take(file.Folder, keeper);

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
            EveryReadCount(schema).Should().Be(0, "nothing is declared and present, so no builder answers");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    private static int EveryReadCount(FisherSchema schema) => EveryRead(schema).Count(static x => !x.Text.Contains("sqlite_master", StringComparison.Ordinal));
}
