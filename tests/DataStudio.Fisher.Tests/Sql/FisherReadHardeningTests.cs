using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>
/// The smaller rules of the reads that REVIEW-4CE asked for: a natural key is narrowed by its stream's tenant even where the key table has none (N2), a one-document read of a conjoined table never picks
/// a tenant's row for the visitor (N7), and a capped value's size alias cannot be a column the table has (N5).
/// </summary>
public class FisherReadHardeningTests
{
    [Fact]
    public async Task Natural_keys_are_narrowed_by_the_streams_tenant_when_the_events_are_not_conjoined()
    {
        await using FisherStoreFile file = await FisherStoreFile.SingleTenantedEventsAsync();
        FisherSchema schema = await file.SchemaAsync();

        schema.ConjoinedEvents.Should().BeFalse();
        schema.Streams.Has("tenant_id").Should().BeTrue("Fisher writes the session's tenant into the streams' rows whether or not the events are conjoined");
        schema.Streams.IsTenantKeyed.Should().BeFalse();

        FisherTableInfo booking = schema.NaturalKeyTables.Should().ContainSingle().Subject;

        // Every scope sees both: the two tenants' streams carry two keys.
        List<FisherNaturalKeyRow> everyone = await file.RowsAsync(FisherNaturalKeyQueries.BuildPage(schema, booking, null, null, 10), FisherNaturalKeyQueries.Read);
        everyone.Select(static x => x.Value).Should().BeEquivalentTo("100", "200");

        // A visitor of one tenant sees its own key and its own stream, and none of the other's, by any of the three reads.
        foreach ((string tenant, string other, string key, string otherKey) in new[]
            {
                (FisherStoreFile.Acme, FisherStoreFile.Globex, "100", "200"),
                (FisherStoreFile.Globex, FisherStoreFile.Acme, "200", "100"),
            })
        {
            List<FisherNaturalKeyRow> page = await file.RowsAsync(FisherNaturalKeyQueries.BuildPage(schema, booking, tenant, null, 10), FisherNaturalKeyQueries.Read);
            FisherNaturalKeyRow own = page.Should().ContainSingle("a tenant lists its own streams' keys and no other's").Subject;
            own.Value.Should().Be(key);
            own.StreamId.Should().Be("booking-" + tenant);
            own.TenantId.Should().Be(tenant, "the row says whose stream it is even where the key table has no tenant column");

            (await file.RowsAsync(FisherNaturalKeyQueries.BuildByKey(schema, booking, key, tenant), FisherNaturalKeyQueries.Read)).Should().ContainSingle();
            (await file.RowsAsync(FisherNaturalKeyQueries.BuildByKey(schema, booking, otherKey, tenant), FisherNaturalKeyQueries.Read)).Should().BeEmpty("another tenant's key names no stream of this one");
            (await file.RowsAsync(FisherNaturalKeyQueries.BuildForStream(schema, booking, "booking-" + tenant, tenant), FisherNaturalKeyQueries.Read)).Should().ContainSingle();
            (await file.RowsAsync(FisherNaturalKeyQueries.BuildForStream(schema, booking, "booking-" + other, tenant), FisherNaturalKeyQueries.Read)).Should().BeEmpty("another tenant's stream is not this one's");
        }

        (await file.RowsAsync(FisherNaturalKeyQueries.BuildPage(schema, booking, "nobody", null, 10), FisherNaturalKeyQueries.Read)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_one_document_read_of_a_conjoined_table_is_refused_without_a_tenant_and_a_plain_table_is_not()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        FisherSchema schema = await file.SchemaAsync();

        FisherTableInfo invoice = schema.Document("invoice");
        invoice.IsTenantKeyed.Should().BeTrue();

        FluentActions.Invoking(() => FisherDocumentQueries.BuildOne(invoice, "inv-1", null)).Should().Throw<InvalidOperationException>("inv-1 is one document of each tenant, and none of them is the first");
        (await file.RowsAsync(FisherDocumentQueries.BuildOne(invoice, "inv-1", FisherStoreFile.Acme), FisherDocumentQueries.Read)).Should().ContainSingle().Which.TenantId.Should().Be(FisherStoreFile.Acme);

        FisherTableInfo part = schema.Document("part");
        part.IsTenantKeyed.Should().BeFalse();
        FisherDocumentQueries.BuildOne(part, "part-acme", null).Should().NotBeNull("a table with no tenant column has one document of an id");
    }

    [Fact]
    public async Task A_capped_values_size_never_clashes_with_a_duplicated_field_named_the_same()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "store.db");

        try
        {
            await using (SqliteConnection setup = new("Data Source=" + path + ";Pooling=False"))
            {
                await setup.OpenAsync(TestContext.Current.CancellationToken);
                await using SqliteCommand create = setup.CreateCommand();
                create.CommandText =
                    "create table fi_doc_cargo (id text primary key, data text not null, data_bytes integer);"
                    + "insert into fi_doc_cargo values ('small', '{\"a\":1}', 99), ('large', '{\"a\":\"" + new string('x', 3000) + "\"}', 42);";
                await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }

            FisherTableInfo cargo = new(
                "fi_doc_cargo",
                [new FisherDeclaredColumn("id", "TEXT"), new FisherDeclaredColumn("data", "TEXT"), new FisherDeclaredColumn("data_bytes", "INTEGER")],
                ["id"],
                ["id", "data", "data_bytes"]);

            FisherStatement statement = FisherDocumentQueries.BuildPage(cargo, null, FisherDeletedFilter.Hide, null, null, null, 100, 10)!;
            statement.Text.Should().Contain("\"data_bytes\"", "the duplicated field is selected once, as the column it is");
            statement.Text.Split("\"data_bytes\"").Length.Should().Be(2, "once, not twice");

            List<FisherDocumentRow> rows = await new SqliteStatementRunner(TimeSpan.FromSeconds(30)).RunAsync(
                "Data Source=" + path, connection => FisherReads.Rows(connection, statement, FisherDocumentQueries.Read), TestContext.Current.CancellationToken);

            FisherDocumentRow small = rows.Single(static x => x.Id == "small");
            FisherDocumentRow large = rows.Single(static x => x.Id == "large");
            small.Json.Should().NotBeNull();
            small.JsonBytes.Should().Be(7, "the document's own byte length, never the duplicated field's 99");
            large.Json.Should().BeNull("larger than the cap");
            large.JsonBytes.Should().BeGreaterThan(3000, "the size beside a capped value is the value's, never the duplicated field's 42");
            small.Columns.Should().Contain(static x => x.Key == "data_bytes" && Equals(x.Value, 99L), "the duplicated field stays among the extras");
            large.Columns.Should().Contain(static x => x.Key == "data_bytes" && Equals(x.Value, 42L));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }
}
