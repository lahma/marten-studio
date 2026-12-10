using Npgsql;

using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Integration.Tests.Health;

/// <summary>
/// #183, the SQL half: <c>HealthTableRow.StorageMark</c> (the sum of the <c>relfilenode</c> of a table, its partitions and their
/// indexes, an invalid index counted twice) changes whenever an index is built or rebuilt or the table is rewritten, and
/// when nothing of the kind happened - an <c>ANALYZE</c>, a plain <c>VACUUM</c>, a query - it stays.
/// </summary>
public class TableStorageMarkLiveTests(PostgresFixture postgres)
{
    private const string Schema = "ps_storage_mark";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task The_mark_changes_with_every_build_rebuild_and_rewrite_and_with_nothing_else()
    {
        await postgres.CreateSchemaAsync(Schema, Token);
        await ExecuteAsync(
            "create table ps_storage_mark.orders (id int primary key, customer int not null, note text)",
            "insert into ps_storage_mark.orders select g, g % 1000, 'n' || g from generate_series(1, 20000) g");

        long mark = await MarkAsync("orders");
        mark.Should().BePositive();

        // What changes no storage.
        await ExecuteAsync("analyze ps_storage_mark.orders");
        (await MarkAsync("orders")).Should().Be(mark, "ANALYZE gives nothing new storage");

        await ExecuteAsync("vacuum ps_storage_mark.orders");
        (await MarkAsync("orders")).Should().Be(mark, "a plain VACUUM gives nothing new storage");

        await ExecuteAsync("select pg_catalog.count(*) from ps_storage_mark.orders where note = 'n1'");
        (await MarkAsync("orders")).Should().Be(mark, "a query gives nothing new storage");

        // What does.
        mark = await ChangesAsync(mark, "create index orders_by_customer on ps_storage_mark.orders (customer)", "CREATE INDEX");
        mark = await ChangesAsync(mark, "create index concurrently orders_by_note on ps_storage_mark.orders (note)", "CREATE INDEX CONCURRENTLY");
        mark = await ChangesAsync(mark, "reindex table ps_storage_mark.orders", "REINDEX TABLE");
        mark = await ChangesAsync(mark, "reindex index concurrently ps_storage_mark.orders_by_customer", "REINDEX INDEX CONCURRENTLY");
        await ChangesAsync(mark, "vacuum full ps_storage_mark.orders", "VACUUM FULL");
    }

    [PostgresFact]
    public async Task A_partitioned_tables_mark_moves_when_one_partitions_index_is_rebuilt()
    {
        await postgres.CreateSchemaAsync(Schema + "_part", Token);
        await ExecuteAsync(
            "create table ps_storage_mark_part.parted (id int not null, k int not null) partition by range (k)",
            "create table ps_storage_mark_part.p1 partition of ps_storage_mark_part.parted for values from (0) to (10)",
            "create table ps_storage_mark_part.p2 partition of ps_storage_mark_part.parted for values from (10) to (20)",
            "create index parted_by_id on ps_storage_mark_part.parted (id)",
            "insert into ps_storage_mark_part.parted select g, g % 20 from generate_series(1, 5000) g");

        long mark = await MarkAsync("parted", Schema + "_part");
        mark.Should().BePositive("the partitions' storage and their indexes' carry the root's mark");

        await ExecuteAsync("analyze ps_storage_mark_part.parted");
        (await MarkAsync("parted", Schema + "_part")).Should().Be(mark);

        await ExecuteAsync("reindex index ps_storage_mark_part.p1_id_idx");
        (await MarkAsync("parted", Schema + "_part")).Should().NotBe(mark, "REINDEX of one partition's index gives it new storage");
    }

    /// <summary>
    /// The term that says another role's <c>CREATE INDEX CONCURRENTLY</c> has finished: an invalid index counts twice, so the mark
    /// moves again when it turns valid. A unique build that meets a duplicate leaves an invalid index behind, deterministically.
    /// </summary>
    [PostgresFact]
    public async Task An_invalid_index_counts_twice_in_the_mark_and_dropping_it_restores_the_mark()
    {
        const string schema = Schema + "_invalid";
        await postgres.CreateSchemaAsync(schema, Token);
        await ExecuteAsync(
            "create table ps_storage_mark_invalid.orders (id int primary key, customer int not null)",
            "insert into ps_storage_mark_invalid.orders select g, g % 10 from generate_series(1, 1000) g");

        long before = await MarkAsync("orders", schema);

        Func<Task> build = () => ExecuteAsync("create unique index concurrently orders_by_customer on ps_storage_mark_invalid.orders (customer)");
        (await build.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("23505", "ten customers share a value");

        await using (NpgsqlConnection connection = await postgres.OpenAsync(Token))
        {
            await using NpgsqlCommand command = new(
                "select i.relfilenode::bigint, x.indisvalid from pg_catalog.pg_class i join pg_catalog.pg_index x on x.indexrelid = i.oid where i.oid = 'ps_storage_mark_invalid.orders_by_customer'::regclass",
                connection);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);
            (await reader.ReadAsync(Token)).Should().BeTrue("the failed build leaves its index behind");
            reader.GetBoolean(1).Should().BeFalse("it is invalid");

            (await MarkAsync("orders", schema)).Should().Be(before + 2 * reader.GetInt64(0), "an invalid index's relfilenode counts twice");
        }

        await ExecuteAsync("drop index ps_storage_mark_invalid.orders_by_customer");
        (await MarkAsync("orders", schema)).Should().Be(before, "dropping the index takes its terms away and rewrites nothing");
    }

    /// <summary>Runs <paramref name="statement" /> and asserts the table's mark is no longer <paramref name="before" />.</summary>
    private async Task<long> ChangesAsync(long before, string statement, string what)
    {
        await ExecuteAsync(statement);
        long after = await MarkAsync("orders");
        after.Should().NotBe(before, what + " changes the mark");

        return after;
    }

    private async Task ExecuteAsync(params string[] statements)
    {
        await using NpgsqlConnection connection = await postgres.OpenAsync(Token);

        foreach (string sql in statements)
        {
            await using NpgsqlCommand command = new(sql, connection) { CommandTimeout = 300 };
            await command.ExecuteNonQueryAsync(Token);
        }
    }

    private async Task<long> MarkAsync(string table, string schema = Schema)
    {
        HealthQuery query = HealthTableQueries.Tables([new HealthTableTarget(schema, table)], []);

        await using NpgsqlConnection connection = await postgres.OpenAsync(Token);
        await using NpgsqlCommand command = new(query.Sql, connection) { CommandTimeout = 120 };
        command.Parameters.AddRange(query.Parameters.Select(static p => p.Clone()).ToArray());
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        (await reader.ReadAsync(Token)).Should().BeTrue("the table is listed");

        return HealthTableQueries.ReadTable(reader).StorageMark;
    }
}
