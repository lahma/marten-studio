using DataStudio.Fisher.Internal.Sql;

using Fisher;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>
/// Each builder's statement over a single-tenant store (soft delete, a duplicated field, metadata, a hierarchy, optimistic concurrency, an integer id, a binary event, an archived stream) on a real file made by
/// Fisher in the test, run through the SQLite module's guarded runner: the authorizer is what proves each statement is a read it allows.
/// </summary>
public class FisherPlainReadsTests : IAsyncLifetime
{
    private FisherStoreFile file = null!;
    private FisherSchema schema = null!;

    public async ValueTask InitializeAsync()
    {
        file = await FisherStoreFile.PlainAsync();
        schema = await file.SchemaAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await file.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    // ---- the tables ----

    [Fact]
    public void The_tables_are_the_declared_ones_the_file_has()
    {
        schema.Prefix.Should().Be("fi_");
        schema.ConjoinedEvents.Should().BeFalse();
        schema.Events.Created.Should().BeTrue();
        schema.Streams.Created.Should().BeTrue();
        schema.Progression.Created.Should().BeTrue();
        schema.DeadLetters.Created.Should().BeTrue();
        schema.Documents.Select(static x => x.Name).Should().Contain(["fi_doc_customer", "fi_doc_part", "fi_doc_animal", "fi_doc_counter"]);
        schema.Streams.IsTenantKeyed.Should().BeFalse();
    }

    [Fact]
    public void A_document_table_has_the_columns_its_options_add_and_the_duplicated_field_is_one_of_them()
    {
        FisherTableInfo customer = schema.Document("customer");

        customer.Has("is_deleted").Should().BeTrue();
        customer.Has("deleted_at").Should().BeTrue();
        customer.Has("created_at").Should().BeTrue();
        customer.Has("last_modified_by").Should().BeTrue();
        customer.Has("name").Should().BeTrue("a duplicated field is a generated column, which pragma_table_xinfo lists");
        customer.Has("tenant_id").Should().BeFalse();
        schema.Document("part").Has("guid_version").Should().BeTrue();
        schema.Document("animal").Has("doc_type").Should().BeTrue();
        schema.Document("counter").TypeOf("id").Should().Be("INTEGER");
    }

    // ---- documents ----

    [Fact]
    public async Task Documents_hide_the_soft_deleted_by_default_and_show_them_on_request()
    {
        FisherTableInfo customer = schema.Document("customer");

        List<FisherDocumentRow> live = await file.RowsAsync(FisherDocumentQueries.BuildPage(customer, null, FisherDeletedFilter.Hide, null, null, null, FisherStoreFile.Big, 50), FisherDocumentQueries.Read);
        List<FisherDocumentRow> all = await file.RowsAsync(FisherDocumentQueries.BuildPage(customer, null, FisherDeletedFilter.Include, null, null, null, FisherStoreFile.Big, 50), FisherDocumentQueries.Read);
        List<FisherDocumentRow> deleted = await file.RowsAsync(FisherDocumentQueries.BuildPage(customer, null, FisherDeletedFilter.Only, null, null, null, FisherStoreFile.Big, 50), FisherDocumentQueries.Read);

        live.Should().HaveCount(2).And.OnlyContain(static x => x.IsDeleted == false);
        all.Should().HaveCount(3);
        deleted.Should().ContainSingle().Which.Id.Should().Be(file.DeletedCustomerId.ToString("D"));
        deleted[0].IsDeleted.Should().BeTrue();
        deleted[0].DeletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task A_document_row_carries_its_json_its_metadata_and_its_duplicated_field()
    {
        FisherDocumentRow row = (await file.RowsAsync(FisherDocumentQueries.BuildOne(schema.Document("customer"), file.CustomerId, null), FisherDocumentQueries.Read)).Single();

        row.Id.Should().Be(file.CustomerId.ToString("D"), "a Guid id is lowercase canonical text");
        row.Json.Should().Contain("Ada");
        row.TenantId.Should().BeNull();
        row.LastModified.Should().NotBeNull();
        row.CreatedAt.Should().NotBeNull();
        row.DotnetType.Should().Contain("Customer");
        row.Columns.Should().Contain(static x => x.Key == "name" && Equals(x.Value, "Ada"));
    }

    [Fact]
    public async Task A_guid_id_binds_lowercase_so_an_uppercase_text_finds_nothing()
    {
        FisherTableInfo customer = schema.Document("customer");

        (await file.RowsAsync(FisherDocumentQueries.BuildOne(customer, file.CustomerId, null), FisherDocumentQueries.Read)).Should().HaveCount(1);
        (await file.RowsAsync(FisherDocumentQueries.BuildOne(customer, file.CustomerId.ToString("D").ToUpperInvariant(), null), FisherDocumentQueries.Read)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_page_keeps_to_the_keyset_of_the_id()
    {
        FisherTableInfo customer = schema.Document("customer");
        List<string> seen = [];
        object? after = null;

        for (int i = 0; i < 5; i++)
        {
            List<FisherDocumentRow> page = await file.RowsAsync(FisherDocumentQueries.BuildPage(customer, null, FisherDeletedFilter.Hide, null, after, null, FisherStoreFile.Big, 1), FisherDocumentQueries.Read);

            if (page.Count == 0)
            {
                break;
            }

            seen.Add(page[0].Id);
            after = Guid.Parse(page[0].Id);
        }

        seen.Should().HaveCount(2).And.BeInAscendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task An_integer_id_is_a_number_and_a_string_id_keeps_its_case()
    {
        List<FisherDocumentRow> after7 = await file.RowsAsync(FisherDocumentQueries.BuildPage(schema.Document("counter"), null, FisherDeletedFilter.Hide, null, 7, null, FisherStoreFile.Big, 10), FisherDocumentQueries.Read);
        List<FisherDocumentRow> upper = await file.RowsAsync(FisherDocumentQueries.BuildOne(schema.Document("part"), "P-2", null), FisherDocumentQueries.Read);
        List<FisherDocumentRow> lower = await file.RowsAsync(FisherDocumentQueries.BuildOne(schema.Document("part"), "p-2", null), FisherDocumentQueries.Read);

        after7.Should().ContainSingle().Which.Id.Should().Be("21");
        upper.Should().ContainSingle().Which.GuidVersion.Should().NotBeNullOrEmpty("optimistic concurrency keeps a version column");
        lower.Should().BeEmpty();
    }

    [Fact]
    public async Task A_hierarchy_is_filtered_by_its_type_alias()
    {
        FisherTableInfo animal = schema.Document("animal");
        List<FisherDocumentRow> everything = await file.RowsAsync(FisherDocumentQueries.BuildPage(animal, null, FisherDeletedFilter.Hide, null, null, null, FisherStoreFile.Big, 10), FisherDocumentQueries.Read);
        string alias = everything.Select(static x => x.DocType).Distinct().OrderBy(static x => x, StringComparer.Ordinal).First()!;

        List<FisherDocumentRow> one = await file.RowsAsync(FisherDocumentQueries.BuildPage(animal, null, FisherDeletedFilter.Hide, alias, null, null, FisherStoreFile.Big, 10), FisherDocumentQueries.Read);

        everything.Should().HaveCount(2).And.OnlyContain(static x => x.DocType != null);
        one.Should().ContainSingle().Which.DocType.Should().Be(alias);
    }

    [Fact]
    public async Task A_count_is_bounded_by_its_cap()
    {
        FisherTableInfo customer = schema.Document("customer");

        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherDocumentQueries.BuildCount(customer, null, FisherDeletedFilter.Include, null, 100)!))).Should().Be(3L);
        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherDocumentQueries.BuildCount(customer, null, FisherDeletedFilter.Include, null, 2)!))).Should().Be(2L);
    }

    // ---- streams ----

    [Fact]
    public async Task Streams_hide_the_archived_and_page_by_their_cursor()
    {
        List<FisherStreamRow> live = await file.RowsAsync(FisherStreamQueries.BuildPage(schema, null, includeArchived: false, null, null, 10), FisherStreamQueries.Read);
        List<FisherStreamRow> all = await file.RowsAsync(FisherStreamQueries.BuildPage(schema, null, includeArchived: true, null, null, 10), FisherStreamQueries.Read);

        live.Should().HaveCount(2).And.OnlyContain(static x => !x.IsArchived);
        all.Should().HaveCount(3);
        all.Should().ContainSingle(static x => x.IsArchived).Which.Id.Should().Be(file.ArchivedStreamId.ToString("D"));
        all.Select(static x => x.Type).Should().OnlyContain(static x => x == "Order");

        List<string> seen = [];
        FisherStreamCursor? cursor = null;

        while (true)
        {
            List<FisherStreamRow> page = await file.RowsAsync(FisherStreamQueries.BuildPage(schema, null, true, null, cursor, 1), FisherStreamQueries.Read);

            if (page.Count == 0)
            {
                break;
            }

            seen.Add(page[0].Id);
            cursor = page[0].Cursor;
        }

        seen.Should().BeEquivalentTo(all.Select(static x => x.Id)).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task One_stream_is_found_by_its_lowercase_id_and_counted_to_a_cap()
    {
        FisherStreamRow stream = (await file.RowsAsync(FisherStreamQueries.BuildOne(schema, file.StreamId, null), FisherStreamQueries.Read)).Single();

        stream.Version.Should().Be(4);
        stream.Created.Should().NotBeNull();
        (await file.RowsAsync(FisherStreamQueries.BuildOne(schema, file.StreamId.ToString("D").ToUpperInvariant(), null), FisherStreamQueries.Read)).Should().BeEmpty();
        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherStreamQueries.BuildCount(schema, null, false, null, 100)!))).Should().Be(2L);
    }

    // ---- events ----

    [Fact]
    public async Task A_streams_events_come_by_version_and_a_binary_one_is_a_length_not_its_placeholder()
    {
        List<FisherEventRow> events = await file.RowsAsync(FisherEventQueries.BuildStreamEvents(schema, file.StreamId, null, null, false, FisherStoreFile.Big, 50), FisherEventQueries.Read);

        events.Select(static x => x.Version).Should().Equal(1L, 2L, 3L, 4L);
        events.Take(3).Should().OnlyContain(static x => !x.IsBinary && x.Json != null);
        events[0].Json.Should().Contain("Ada");
        events[0].Type.Should().Be("order_placed");
        events[0].Timestamp.Should().NotBeNull();

        FisherEventRow binary = events[3];
        binary.IsBinary.Should().BeTrue();
        binary.Json.Should().BeNull("data holds only the placeholder braces for a binary event");
        binary.BinaryLength.Should().Be(new BlobSerializer().Serialize(typeof(Blob), new Blob("binary body")).Length);
    }

    [Fact]
    public async Task Archived_events_are_hidden_unless_the_read_asks()
    {
        (await file.RowsAsync(FisherEventQueries.BuildStreamEvents(schema, file.ArchivedStreamId, null, null, false, FisherStoreFile.Big, 50), FisherEventQueries.Read)).Should().BeEmpty();
        List<FisherEventRow> shown = await file.RowsAsync(FisherEventQueries.BuildStreamEvents(schema, file.ArchivedStreamId, null, null, true, FisherStoreFile.Big, 50), FisherEventQueries.Read);

        shown.Should().HaveCount(2).And.OnlyContain(static x => x.IsArchived);
    }

    [Fact]
    public async Task The_feed_pages_by_sequence_in_either_direction_and_joins_the_streams_type()
    {
        List<FisherEventRow> newest = await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, null, null, null, true, false, true, FisherStoreFile.Big, 100), FisherEventQueries.Read);
        List<FisherEventRow> oldest = await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, null, null, null, false, false, false, FisherStoreFile.Big, 100), FisherEventQueries.Read);

        newest.Select(static x => x.SeqId).Should().BeInDescendingOrder();
        oldest.Select(static x => x.SeqId).Should().BeInAscendingOrder();
        newest.Should().HaveCount(oldest.Count).And.HaveCount(5, "three streams hold six events and the blob is a seventh; the archived stream's two are hidden");
        newest.Should().OnlyContain(static x => x.StreamType == "Order");

        long cut = oldest[1].SeqId;
        (await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, null, cut, null, false, false, false, FisherStoreFile.Big, 100), FisherEventQueries.Read)).Should().HaveCount(oldest.Count - 2);
        (await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, null, null, cut, true, false, false, FisherStoreFile.Big, 100), FisherEventQueries.Read)).Should().ContainSingle();
        (await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, "item_added", null, null, true, false, false, FisherStoreFile.Big, 100), FisherEventQueries.Read)).Should().HaveCount(2);
    }

    [Fact]
    public async Task One_event_and_a_binary_body_are_read_by_sequence()
    {
        FisherEventRow one = (await file.RowsAsync(FisherEventQueries.BuildBySequence(schema, file.BinarySeqId, null, withStreamType: true), FisherEventQueries.Read)).Single();
        byte[] expected = new BlobSerializer().Serialize(typeof(Blob), new Blob("binary body"));

        one.IsBinary.Should().BeTrue();
        one.StreamType.Should().Be("Order");
        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherEventQueries.BuildBinaryBody(schema, file.BinarySeqId, null)!))).Should().BeEquivalentTo(expected);
        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherEventQueries.BuildLastSequence(schema, null)!))).Should().Be(7L, "seven events were written");
    }

    [Fact]
    public async Task Event_types_are_counted_with_the_archived_left_out_unless_asked()
    {
        List<FisherEventTypeRow> live = await file.RowsAsync(FisherEventTypeQueries.BuildTypes(schema, null, false, 50), FisherEventTypeQueries.Read);
        List<FisherEventTypeRow> all = await file.RowsAsync(FisherEventTypeQueries.BuildTypes(schema, null, true, 50), FisherEventTypeQueries.Read);

        live.Single(static x => x.Type == "order_placed").Count.Should().Be(2);
        all.Single(static x => x.Type == "order_placed").Count.Should().Be(3);
        all.Single(static x => x.Type == "item_added").Count.Should().Be(3);
        all.Single(static x => x.Type == "blob").Count.Should().Be(1);
        all[0].Count.Should().BeGreaterThanOrEqualTo(all[^1].Count);
        all.Should().OnlyContain(static x => x.FirstTimestamp != null && x.LastSeqId >= x.FirstSeqId);
    }

    // ---- progression and dead letters ----

    [Fact]
    public async Task Progression_and_dead_letters_are_read_from_their_own_tables()
    {
        await Insert(
            "insert into fi_event_progression (name, last_seq_id, last_updated, parked_count, mode, agent_status) values ('HighWaterMark', 5, '2026-12-05T10:00:00.000Z', null, 'none', null)",
            "insert into fi_event_progression (name, last_seq_id, last_updated, parked_count, mode, agent_status) values ('Orders:All', 3, '2026-12-05T10:00:01.000Z', 2, 'none', 'Running')",
            "insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('a1', 'Orders', 'All', " + file.BinarySeqId + ", '*DEFAULT*', 'X.Boom', '" + new string('m', 5000) + "', '2026-12-05T10:00:02.000Z')",
            "insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('a2', 'Orders', 'All', 99999, null, 'X.Boom', 'gone', '2026-12-05T10:00:03.000Z')",
            "insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('a3', 'Other', 'All', 1, null, 'Y.Bang', 'bang', '2026-12-05T10:00:04.000Z')");

        List<FisherProgressionRow> rows = await file.RowsAsync(FisherProgressionQueries.BuildRows(schema, 100), FisherProgressionQueries.Read);
        rows.Select(static x => x.Name).Should().Equal("HighWaterMark", "Orders:All");
        rows[1].ParkedCount.Should().Be(2);
        rows[1].AgentStatus.Should().Be("Running");
        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherProgressionQueries.BuildHighWaterMark(schema)!))).Should().Be(5L);
        (await file.RowsAsync(FisherProgressionQueries.BuildRow(schema, "Orders:All"), FisherProgressionQueries.Read)).Should().ContainSingle();

        List<FisherDeadLetterRow> letters = await file.RowsAsync(FisherDeadLetterQueries.BuildPage(schema, null, null, null, null, 10, 50), FisherDeadLetterQueries.Read);
        letters.Select(static x => x.Id).Should().Equal("a3", "a2", "a1");
        letters.Single(static x => x.Id == "a1").EventType.Should().Be("blob");
        letters.Single(static x => x.Id == "a1").ExceptionMessage.Should().HaveLength(10, "the read bounds the message");
        letters.Single(static x => x.Id == "a2").EventType.Should().BeNull("the event is not in the events table");

        (await file.RowsAsync(FisherDeadLetterQueries.BuildPage(schema, null, "Orders", null, null, 10, 50), FisherDeadLetterQueries.Read)).Should().HaveCount(2);
        (await file.RowsAsync(FisherDeadLetterQueries.BuildPage(schema, null, null, null, letters[0].Cursor, 10, 50), FisherDeadLetterQueries.Read)).Select(static x => x.Id).Should().Equal("a2", "a1");
        (await file.RowsAsync(FisherDeadLetterQueries.BuildOne(schema, "a2", null, 50), FisherDeadLetterQueries.Read)).Should().ContainSingle();
        (await file.RowsAsync(FisherDeadLetterQueries.BuildOne(schema, "a1", "*DEFAULT*", 50), FisherDeadLetterQueries.Read)).Should().ContainSingle();
        (await file.RowsAsync(FisherDeadLetterQueries.BuildOne(schema, "a1", "another", 50), FisherDeadLetterQueries.Read)).Should().BeEmpty("a letter of another tenant is not found");
        (await file.RowsAsync(FisherProgressionQueries.BuildRows(schema, 1), FisherProgressionQueries.Read)).Should().ContainSingle("the read is bounded");
        (await file.ReadAsync(c => FisherReads.Scalar(c, FisherDeadLetterQueries.BuildCount(schema, null, "Orders", "All", 100)!))).Should().Be(2L);
        (await file.RowsAsync(FisherDeadLetterQueries.BuildGroupRows(schema, null, 20, 100), FisherDeadLetterQueries.Read)).Should().HaveCount(3);
    }

    // ---- tenants, and the cap on a JSON value ----

    [Fact]
    public async Task Events_are_narrowed_by_the_scopes_tenant_even_when_the_store_is_not_conjoined()
    {
        schema.ConjoinedEvents.Should().BeFalse();

        (await file.RowsAsync(FisherEventQueries.BuildFeed(schema, "*DEFAULT*", null, null, null, true, false, false, FisherStoreFile.Big, 100), FisherEventQueries.Read)).Should().HaveCount(5);
        (await file.RowsAsync(FisherEventQueries.BuildFeed(schema, "another", null, null, null, true, false, false, FisherStoreFile.Big, 100), FisherEventQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherEventQueries.BuildStreamEvents(schema, file.StreamId, "another", null, false, FisherStoreFile.Big, 50), FisherEventQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherEventTypeQueries.BuildTypes(schema, "another", false, 50), FisherEventTypeQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherStreamQueries.BuildPage(schema, "another", false, null, null, 10), FisherStreamQueries.Read)).Should().BeEmpty();
        (await file.RowsAsync(FisherStreamQueries.BuildTenantsOfStream(schema, file.StreamId), r => r.Text("tenant_id"))).Should().Equal("*DEFAULT*");
    }

    [Fact]
    public async Task A_list_brings_a_json_value_back_only_up_to_the_cap_and_one_read_brings_the_whole()
    {
        string big = new('x', 6000);
        Guid bigCustomer = Guid.NewGuid();
        Guid bigStream = Guid.NewGuid();

        await using (IDocumentSession session = file.Store.LightweightSession())
        {
            session.Store(new Customer { Id = bigCustomer, Name = "Big", City = big });
            session.Events.StartStream<Order>(bigStream, new OrderPlaced(big));
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        schema = await file.SchemaAsync();
        FisherTableInfo customer = schema.Document("customer");

        List<FisherDocumentRow> page = await file.RowsAsync(FisherDocumentQueries.BuildPage(customer, null, FisherDeletedFilter.Hide, null, null, null, 1000, 50), FisherDocumentQueries.Read);
        FisherDocumentRow over = page.Single(x => x.Id == bigCustomer.ToString("D"));
        over.Json.Should().BeNull("the value is larger than the cap");
        over.JsonBytes.Should().BeGreaterThan(6000);
        page.Where(x => x.Id != over.Id).Should().OnlyContain(static x => x.Json != null && x.JsonBytes < 1000, "the others are under it, with their size beside them");

        (await file.RowsAsync(FisherDocumentQueries.BuildOne(customer, bigCustomer, null), FisherDocumentQueries.Read)).Single().Json.Should().Contain(big);

        FisherEventRow capped = (await file.RowsAsync(FisherEventQueries.BuildStreamEvents(schema, bigStream, null, null, false, 1000, 10), FisherEventQueries.Read)).Single();
        capped.Json.Should().BeNull();
        capped.IsOverCap.Should().BeTrue();
        capped.JsonBytes.Should().BeGreaterThan(6000);
        (await file.RowsAsync(FisherEventQueries.BuildFeed(schema, null, "order_placed", null, null, true, false, false, 1000, 10), FisherEventQueries.Read)).Should().Contain(x => x.IsOverCap);
        (await file.RowsAsync(FisherEventQueries.BuildBySequence(schema, capped.SeqId, null, false), FisherEventQueries.Read)).Single().Json.Should().Contain(big);

        FisherEventRow small = (await file.RowsAsync(FisherEventQueries.BuildStreamEvents(schema, file.StreamId, null, null, false, 1000, 10), FisherEventQueries.Read)).First();
        small.Json.Should().NotBeNull();
        small.IsOverCap.Should().BeFalse();
        small.JsonBytes.Should().BeLessThan(1000);
    }

    // ---- what the file lacks ----

    [Fact]
    public async Task A_table_the_file_lacks_is_not_created_and_no_statement_names_it()
    {
        await using DocumentStoreScope declaring = DocumentStoreScope.Declaring(file, withGhost: true);
        FisherSchema declared = await file.SchemaAsync(declaring.Store);

        FisherTableInfo ghost = declared.Document("ghost");

        ghost.Created.Should().BeFalse();
        FisherDocumentQueries.BuildPage(ghost, null, FisherDeletedFilter.Hide, null, null, null, FisherStoreFile.Big, 10).Should().BeNull();
        FisherDocumentQueries.BuildOne(ghost, Guid.NewGuid(), null).Should().BeNull();
        FisherDocumentQueries.BuildCount(ghost, null, FisherDeletedFilter.Hide, null, 10).Should().BeNull();
    }

    [Fact]
    public async Task A_column_the_file_lacks_is_never_named()
    {
        await using DocumentStoreScope declaring = DocumentStoreScope.Declaring(file, withExtraDuplicate: true);
        FisherSchema declared = await file.SchemaAsync(declaring.Store);
        FisherTableInfo customer = declared.Document("customer");

        customer.Has("city").Should().BeFalse("the options declare it, the file does not have it");
        FisherStatement statement = FisherDocumentQueries.BuildPage(customer, null, FisherDeletedFilter.Hide, null, null, null, FisherStoreFile.Big, 10)!;
        statement.Text.Should().NotContain("\"city\"");
        (await file.RowsAsync(statement, FisherDocumentQueries.Read)).Should().HaveCount(2);
    }

    [Fact]
    public void An_empty_file_is_every_table_not_created_and_every_builder_answers_nothing()
    {
        FisherSchema empty = FisherSchema.From(file.Store, new Dictionary<string, IReadOnlyList<string>>());

        empty.Events.Created.Should().BeFalse();
        FisherDocumentQueries.BuildPage(empty.Document("customer"), null, FisherDeletedFilter.Hide, null, null, null, FisherStoreFile.Big, 10).Should().BeNull();
        FisherStreamQueries.BuildPage(empty, null, false, null, null, 10).Should().BeNull();
        FisherStreamQueries.BuildOne(empty, Guid.NewGuid(), null).Should().BeNull();
        FisherStreamQueries.BuildCount(empty, null, false, null, 10).Should().BeNull();
        FisherEventQueries.BuildStreamEvents(empty, Guid.NewGuid(), null, null, false, FisherStoreFile.Big, 10).Should().BeNull();
        FisherEventQueries.BuildFeed(empty, null, null, null, null, true, false, true, FisherStoreFile.Big, 10).Should().BeNull();
        FisherStreamQueries.BuildTenantsOfStream(empty, Guid.NewGuid()).Should().BeNull();
        FisherEventQueries.BuildBySequence(empty, 1, null, false).Should().BeNull();
        FisherEventQueries.BuildBinaryBody(empty, 1, null).Should().BeNull();
        FisherEventQueries.BuildLastSequence(empty, null).Should().BeNull();
        FisherEventTypeQueries.BuildTypes(empty, null, false, 10).Should().BeNull();
        FisherDeadLetterQueries.BuildPage(empty, null, null, null, null, 10, 10).Should().BeNull();
        FisherDeadLetterQueries.BuildOne(empty, "x", null, 10).Should().BeNull();
        FisherDeadLetterQueries.BuildCount(empty, null, null, null, 10).Should().BeNull();
        FisherProgressionQueries.BuildRows(empty, 10).Should().BeNull();
        FisherProgressionQueries.BuildRow(empty, "x").Should().BeNull();
        FisherProgressionQueries.BuildHighWaterMark(empty).Should().BeNull();
    }

    [Fact]
    public async Task A_visitors_text_never_reaches_a_statements_text()
    {
        FisherStatement statement = FisherDocumentQueries.BuildOne(schema.Document("part"), "x'; drop table fi_events; --", null)!;

        statement.Text.Should().NotContain("drop");
        statement.Parameters.Should().ContainSingle().Which.Value.Should().Be("x'; drop table fi_events; --");
        (await file.RowsAsync(statement, FisherDocumentQueries.Read)).Should().BeEmpty();
    }

    private async Task Insert(params string[] statements)
    {
        await using SqliteConnectionScope scope = new(file.ConnectionString);

        foreach (string statement in statements)
        {
            scope.Execute(statement);
        }
    }
}
