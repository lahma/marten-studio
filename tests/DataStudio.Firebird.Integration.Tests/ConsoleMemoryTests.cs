using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Query;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// A large blob costs what the grid shows of it. The memory allocated is counted for the whole process, so this runs with nothing beside it, on a server of its own
/// collection.
/// </summary>
[Collection(ConsoleMemoryFixtures.Name)]
public sealed class ConsoleMemoryTests(DefaultFirebird server)
{
    private const int Megabyte = 1024 * 1024;

    [FirebirdFact]
    public async Task A_row_of_large_blobs_is_read_no_further_than_its_cells_caps()
    {
        const int Length = 50 * Megabyte;

        TestDatabase database = await server.CreateDatabaseAsync("blobs");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table b (bytes blob, words blob sub_type 1)");
        await using (FbConnection connection = new(database.Owner))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using FbCommand insert = new("insert into b values (@bytes, @words)", connection);
            byte[] bytes = new byte[Length];
            Array.Fill(bytes, (byte) 'a');
            insert.Parameters.AddWithValue("@bytes", bytes);
            insert.Parameters.AddWithValue("@words", new string('w', Length));
            await insert.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await using ConsoleHost host = await ConsoleHost.CreateAsync(database.Owner);
        await host.RunAsync("select 1 from rdb$database", cancellationToken: TestContext.Current.CancellationToken);
        long before = GC.GetTotalAllocatedBytes(precise: true);

        SqlConsoleResult result = await host.RunAsync("select bytes, words from b", cancellationToken: TestContext.Current.CancellationToken);

        long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        result.Error.Should().BeNull();
        IReadOnlyList<SqlCell> row = result.Rows.Single();
        row[0].FullLength.Should().Be(Length);
        row[0].IsTruncated.Should().BeTrue();
        row[1].FullLength.Should().Be(Length);
        row[1].Text.Should().Be(new string('w', ConsoleCellCaps.Default.MaxCellLength) + "…");
        allocated.Should().BeLessThan(20 * Megabyte, "a blob read whole would be at least its own " + Length / Megabyte + " MB");
    }
}

/// <summary>A collection that runs alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleMemoryFixtures : ICollectionFixture<DefaultFirebird>
{
    public const string Name = "firebird-memory";
}
