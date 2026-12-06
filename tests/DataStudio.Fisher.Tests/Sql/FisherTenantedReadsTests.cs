using DataStudio.Fisher.Internal.Sql;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>
/// The builders over a conjoined store with a schema name (<c>app</c>), string stream ids, numeric revisions, a tag type and a natural key, with two tenants writing the same ids: every predicate and join
/// must carry <c>tenant_id</c>, and every name must carry the schema prefix.
/// </summary>
public class FisherTenantedReadsTests : IAsyncLifetime
{
    private FisherStoreFile file = null!;
    private FisherSchema schema = null!;

    public async ValueTask InitializeAsync()
    {
        file = await FisherStoreFile.TenantedAsync();
        schema = await file.SchemaAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await file.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Every_name_carries_the_schema_prefix_and_the_tenant_is_part_of_the_keys()
    {
        schema.Prefix.Should().Be("app_fi_");
        schema.ConjoinedEvents.Should().BeTrue();
        schema.Events.Name.Should().Be("app_fi_events");
        schema.Streams.Name.Should().Be("app_fi_streams");
        schema.Streams.IsTenantKeyed.Should().BeTrue();
        schema.Document("invoice").Name.Should().Be("app_fi_doc_invoice");
        schema.Document("invoice").IsTenantKeyed.Should().BeTrue();
        schema.Document("invoice").Has("revision").Should().BeTrue();
        schema.Document("part").Has("tenant_id").Should().BeFalse("a type that is not multi-tenanted has no tenant column even in a conjoined store");
        schema.Documents.Concat(schema.TagTables).Concat(schema.NaturalKeyTables).Should().OnlyContain(static x => x.Name.StartsWith("app_fi_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_document_read_with_a_tenant_carries_it_and_without_one_pages_by_id_and_tenant()
    {
        FisherTableInfo invoice = schema.Document("invoice");

        List<FisherDocumentRow> acme = await file.RowsAsync(FisherDocumentQueries.BuildPage(invoice, FisherStoreFile.Acme, FisherDeletedFilter.Hide, null, null, null, FisherStoreFile.Big, 10), FisherDocumentQueries.Read);
        acme.Should().HaveCount(2).And.OnlyContain(static x => x.TenantId == FisherStoreFile.Acme);
        acme[0].Revision.Should().NotBeNull();

        List<(string Id, string? Tenant)> seen = [];
        FisherDocumentRow? last = null;

        while (true)
        {
            List<FisherDocumentRow> page = await file.RowsAsync(
                FisherDocumentQueries.BuildPage(invoice, null, FisherDeletedFilter.Hide, null, last?.Id, last?.TenantId, FisherStoreFile.Big, 1), FisherDocumentQueries.Read);

            if (page.Count == 0)
            {
                break;
            }

            last = page[0];
            seen.Add((last.Id, last.TenantId));
        }

        seen.Should().HaveCount(4).And.OnlyHaveUniqueItems("the keyset is (id, tenant), so inv-1 of each tenant is its own row");

        (await file.RowsAsync(FisherDocumentQueries.BuildOne(invoice, "inv-1", FisherStoreFile.Globex), FisherDocumentQueries.Read)).Should().ContainSingle().Which.TenantId.Should().Be(FisherStoreFile.Globex);
        (await file.RowsAsync(FisherDocumentQueries.BuildOne(invoice, "inv-1", "nobody"), FisherDocumentQueries.Read)).Should().BeEmpty();
    }

    [Fact]
    public async Task Streams_are_keyed_by_tenant_and_id()
    {
        List<FisherStreamRow> all = await file.RowsAsync(FisherStreamQueries.BuildPage(schema, null, false, null, null, 10), FisherStreamQueries.Read);
        List<FisherStreamRow> acme = await file.RowsAsync(FisherStreamQueries.BuildPage(schema, FisherStoreFile.Acme, false, null, null, 10), FisherStreamQueries.Read);

        all.Should().HaveCount(4);
        all.Count(static x => x.Id == "stream-1").Should().Be(2);
        acme.Should().HaveCount(2).And.OnlyContain(static x => x.TenantId == FisherStoreFile.Acme);

        FisherStreamRow one = (await file.RowsAsync(FisherStreamQueries.BuildOne(schema, "stream-1", FisherStoreFile.Globex), FisherStreamQueries.Read)).Single();
        one.TenantId.Should().Be(FisherStoreFile.Globex);

        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherStreamQueries.BuildCount(schema, FisherStoreFile.Globex, false, null, 100)!))).Should().Be(2L);
    }

    [Fact]
    public async Task A_stream_of_a_conjoined_store_is_read_for_one_tenant_and_two_tenants_streams_are_never_merged()
    {
        FluentActions.Invoking(() => FisherEventQueries.BuildStreamEvents(schema, "stream-1", null, null, false, FisherStoreFile.Big, 10)).Should().Throw<InvalidOperationException>("one id is two streams");
        FluentActions.Invoking(() => FisherStreamQueries.BuildOne(schema, "stream-1", null)).Should().Throw<InvalidOperationException>();

        (await file.RowsAsync(FisherStreamQueries.BuildTenantsOfStream(schema, "stream-1"), static x => x.Text("tenant_id"))).Should().Equal(FisherStoreFile.Acme, FisherStoreFile.Globex);
        (await file.RowsAsync(FisherStreamQueries.BuildTenantsOfStream(schema, "booking-acme"), static x => x.Text("tenant_id"))).Should().Equal(FisherStoreFile.Acme);
        (await file.RowsAsync(FisherStreamQueries.BuildTenantsOfStream(schema, "nobody"), static x => x.Text("tenant_id"))).Should().BeEmpty();

        foreach (string tenant in new[] { FisherStoreFile.Acme, FisherStoreFile.Globex })
        {
            List<FisherEventRow> events = await file.RowsAsync(FisherEventQueries.BuildStreamEvents(schema, "stream-1", tenant, null, false, FisherStoreFile.Big, 10), FisherEventQueries.Read);
            events.Should().ContainSingle().Which.TenantId.Should().Be(tenant);
        }
    }

    [Fact]
    public async Task Events_carry_the_tenant_in_every_predicate_and_in_the_join_to_their_stream()
    {
        List<FisherEventRow> feed = await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, null, null, null, true, false, true, FisherStoreFile.Big, 100), FisherEventQueries.Read);

        feed.Should().HaveCount(4, "a join that left out tenant_id would match both tenants' stream-1 and double its events");
        feed.Where(static x => x.StreamId.StartsWith("booking-", StringComparison.Ordinal)).Should().OnlyContain(static x => x.StreamType == "Booking");
        (await file.RowsAsync(FisherEventQueries.BuildFeed(schema, FisherStoreFile.Acme, null, null, null, true, false, true, FisherStoreFile.Big, 100), FisherEventQueries.Read)).Should().HaveCount(2);

        FisherEventRow one = (await file.RowsAsync(FisherEventQueries.BuildBySequence(schema, feed[0].SeqId, feed[0].TenantId, false), FisherEventQueries.Read)).Single();
        one.SeqId.Should().Be(feed[0].SeqId);
        (await file.RowsAsync(FisherEventQueries.BuildBySequence(schema, feed[0].SeqId, "nobody", false), FisherEventQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherEventTypeQueries.BuildTypes(schema, FisherStoreFile.Acme, false, 10), FisherEventTypeQueries.Read)).Sum(static x => x.Count).Should().Be(2);
    }

    [Fact]
    public async Task A_tag_reads_its_events_on_the_tenant_that_wrote_them()
    {
        FisherTableInfo basket = schema.TagTables.Should().ContainSingle().Subject;
        basket.Name.Should().Be("app_fi_event_tag_basket");

        List<FisherTagValueRow> values = await file.RowsAsync(FisherTagQueries.BuildValues(schema, basket, null, false, null, 10), FisherTagQueries.Read);
        values.Select(static x => x.Value).Should().Equal("basket-acme", "basket-globex");

        (await file.RowsAsync(FisherTagQueries.BuildValues(schema, basket, null, false, "basket-acme", 10), FisherTagQueries.Read)).Should().ContainSingle().Which.Value.Should().Be("basket-globex");

        foreach ((string tenant, string value) in new[] { (FisherStoreFile.Acme, "basket-acme"), (FisherStoreFile.Globex, "basket-globex") })
        {
            FisherTagValueRow only = (await file.RowsAsync(FisherTagQueries.BuildValues(schema, basket, tenant, false, null, 10), FisherTagQueries.Read)).Should().ContainSingle("a tenant sees its own tag values and no other's").Subject;
            only.Value.Should().Be(value);
            only.Events.Should().Be(1);
        }

        (await file.RowsAsync(FisherTagQueries.BuildValues(schema, basket, "nobody", false, null, 10), FisherTagQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherTagQueries.BuildEvents(schema, basket, "basket-acme", FisherStoreFile.Acme, null, false, FisherStoreFile.Big, 10), FisherEventQueries.Read)).Should().ContainSingle();
        (await file.RowsAsync(FisherTagQueries.BuildEvents(schema, basket, "basket-acme", FisherStoreFile.Globex, null, false, FisherStoreFile.Big, 10), FisherEventQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherTagQueries.BuildEvents(schema, basket, "basket-acme", null, null, false, FisherStoreFile.Big, 10), FisherEventQueries.Read)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_natural_key_is_read_per_tenant_and_a_text_that_is_not_a_number_matches_nothing()
    {
        FisherTableInfo booking = schema.NaturalKeyTables.Should().ContainSingle().Subject;
        booking.Name.Should().Be("app_fi_natural_key_booking");
        booking.IsTenantKeyed.Should().BeTrue();

        FisherNaturalKeyRow acme = (await file.RowsAsync(FisherNaturalKeyQueries.BuildByKey(schema, booking, "100", FisherStoreFile.Acme), FisherNaturalKeyQueries.Read)).Single();
        acme.StreamId.Should().Be("booking-acme");
        acme.TenantId.Should().Be(FisherStoreFile.Acme);

        (await file.RowsAsync(FisherNaturalKeyQueries.BuildByKey(schema, booking, "100", FisherStoreFile.Globex), FisherNaturalKeyQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherNaturalKeyQueries.BuildByKey(schema, booking, "abc", null), FisherNaturalKeyQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherNaturalKeyQueries.BuildForStream(schema, booking, "booking-globex", FisherStoreFile.Globex), FisherNaturalKeyQueries.Read)).Should().ContainSingle().Which.Value.Should().Be("200");
        (await file.RowsAsync(FisherNaturalKeyQueries.BuildPage(schema, booking, null, null, 10), FisherNaturalKeyQueries.Read)).Should().HaveCount(2);
        (await file.RowsAsync(FisherNaturalKeyQueries.BuildPage(schema, booking, null, "100", 10), FisherNaturalKeyQueries.Read)).Should().ContainSingle().Which.Value.Should().Be("200");
    }
}
