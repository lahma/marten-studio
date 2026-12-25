using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Events;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Shapes;

namespace DataStudio.Fisher.Tests.Services.Events;

/// <summary>
/// The Fisher module's event reads (P402-3), on real Fisher files: the shape, the streams, the feed, the event types, the tags, the natural keys and the event flow, over a store with GUID streams and a
/// conjoined store with string streams. Every read is the studio's own statement on the guarded connection, and none of them changes the file.
/// </summary>
public class FisherEventReadsTests
{
    private static readonly StudioScope Plain = new("default", "store.db", null);

    private static StudioScope Tenant(string? tenant) => new("default", "store.db", tenant);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ServiceProvider Host(FisherStoreFile file, bool tenanted = false, Action<FisherOptions>? options = null) =>
        FisherHost.Build(options, services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted)));

    private static FisherEventDataService Service(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<FisherEventDataService>();

    private static async Task<(FisherStoreFile File, ServiceProvider Host, IServiceScope Scope, FisherEventDataService Events)> OpenAsync(bool tenanted = false)
    {
        FisherStoreFile file = tenanted ? await FisherStoreFile.TenantedAsync() : await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        ServiceProvider host = Host(file, tenanted);
        IServiceScope scope = host.CreateScope();

        return (file, host, scope, Service(scope));
    }

    // ---- a read that fails ----

    /// <summary>SQLite's words can name a table no gate has been read to show, and any other exception's can hold a connection string: a failed read says the code or the type, never the message.</summary>
    [Fact]
    public async Task A_read_that_fails_says_sqlites_code_and_none_of_its_words()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await File.WriteAllTextAsync(file.FilePath, new string('x', 8192), Token);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();

        StreamPage page = await Service(scope).ListStreamsAsync(Plain, new StreamListRequest(), Token);

        page.Error!.Message.Should().Contain("26", "SQLITE_NOTADB").And.NotContain("file is not a database");
    }

    // ---- registration and the shape ----

    [Fact]
    public async Task The_events_data_service_is_registered_for_the_kit_and_resolves_to_the_modules()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            scope.ServiceProvider.GetRequiredService<IEventDataService>().Should().BeSameAs(events);
            scope.ServiceProvider.GetRequiredService<IEventShapeCheck>().Should().BeOfType<DataStudio.Fisher.Services.Shapes.FisherEventShapeCheck>();
        }
    }

    [Fact]
    public async Task The_shape_of_a_plain_store_says_what_the_file_has_and_that_fisher_records_no_skips()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            EventStoreShape shape = await events.DescribeAsync(Plain, Token);

            shape.Available.Should().BeTrue();
            shape.StreamIdentity.Should().Be(JasperFx.Events.StreamIdentity.AsGuid);
            shape.EventTablesExist.Should().BeTrue();
            shape.EventsConjoined.Should().BeFalse();
            shape.PerTenantSequences.Should().BeFalse();
            shape.HasIsArchived.Should().BeTrue();
            shape.HasBinaryData.Should().BeTrue();
            shape.HasIsSkipped.Should().BeFalse();
            shape.CanSkip.Should().BeFalse("Fisher records no skipped events");
            shape.TagStorage.Should().Be(EventTagStorage.None);
            shape.Scope!.StoreKey.Should().Be("default");
            shape.Scope.TenantId.Should().BeNull();
        }
    }

    /// <summary>REVIEW-P404 finding 1: Fisher's default error policy parks a failing identity, so the shape says so and the Dead letters page can explain its empty list.</summary>
    [Fact]
    public async Task The_shape_says_failures_are_parked_on_fishers_default_policy()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            (await events.DescribeAsync(Plain, Token)).ParksFailures.Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task The_shape_parks_failures_only_where_the_store_parks_apply_or_serialization_errors(bool parkApply, bool parkSerialization, bool expected)
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o =>
        {
            FisherStoreFile.Configure(o, file.FilePath, tenanted: false);
            o.Projections.Errors.ApplyErrors = parkApply ? JasperFx.Events.Daemon.ProjectionErrorAction.Park : JasperFx.Events.Daemon.ProjectionErrorAction.Skip;
            o.Projections.Errors.SerializationErrors = parkSerialization ? JasperFx.Events.Daemon.ProjectionErrorAction.Park : JasperFx.Events.Daemon.ProjectionErrorAction.Skip;
        }));
        using IServiceScope scope = host.CreateScope();

        (await Service(scope).DescribeAsync(Plain, Token)).ParksFailures.Should().Be(expected);
    }

    /// <summary>UI-610 defect 4: the shape carries what each kind of failure does, from the store's own options, so the notice is written for this store.</summary>
    [Theory]
    [InlineData(JasperFx.Events.Daemon.ProjectionErrorAction.Skip, JasperFx.Events.Daemon.ProjectionErrorAction.Park, "Skip", "Park")]
    [InlineData(JasperFx.Events.Daemon.ProjectionErrorAction.Park, JasperFx.Events.Daemon.ProjectionErrorAction.Pause, "Park", "Pause")]
    public async Task The_shape_says_what_each_kind_of_failure_does_on_this_store(
        JasperFx.Events.Daemon.ProjectionErrorAction apply,
        JasperFx.Events.Daemon.ProjectionErrorAction serialization,
        string expectedApplyName,
        string expectedSerializationName)
    {
        FailureHandling expectedApply = Enum.Parse<FailureHandling>(expectedApplyName);
        FailureHandling expectedSerialization = Enum.Parse<FailureHandling>(expectedSerializationName);
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o =>
        {
            FisherStoreFile.Configure(o, file.FilePath, tenanted: false);
            o.Projections.Errors.ApplyErrors = apply;
            o.Projections.Errors.SerializationErrors = serialization;
        }));
        using IServiceScope scope = host.CreateScope();

        EventStoreShape shape = await Service(scope).DescribeAsync(Plain, Token);

        shape.ApplyFailures.Should().Be(expectedApply);
        shape.SerializationFailures.Should().Be(expectedSerialization);
        shape.ParksFailures.Should().BeTrue();
    }

    [Fact]
    public async Task The_shape_of_a_conjoined_store_is_conjoined_with_tags_and_a_natural_key()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            EventStoreShape shape = await events.DescribeAsync(Tenant(FisherStoreFile.Acme), Token);

            shape.StreamIdentity.Should().Be(JasperFx.Events.StreamIdentity.AsString);
            shape.EventsConjoined.Should().BeTrue();
            shape.HasTenantId.Should().BeTrue();
            shape.TagStorage.Should().Be(EventTagStorage.TagTables);
            shape.NaturalKeys.Should().Contain("booking");
            shape.TenantId.Should().Be(FisherStoreFile.Acme);
        }
    }

    [Fact]
    public async Task A_scope_the_store_does_not_hold_is_a_value_and_never_an_exception()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            StudioScope nowhere = new("default", "gone.db", null);

            (await events.DescribeAsync(nowhere, Token)).Error.Should().NotBeNull();
            (await events.ListStreamsAsync(nowhere, new StreamListRequest(), Token)).Error.Should().NotBeNull();
            (await events.GetFeedAsync(nowhere, new EventFeedRequest(), Token)).Error.Should().NotBeNull();
            (await events.GetHighestSequenceAsync(nowhere, Token)).Should().BeNull();
            (await events.GetEventBySequenceAsync(nowhere, 1, Token)).Should().BeNull();
        }
    }

    // ---- streams ----

    [Fact]
    public async Task The_stream_list_hides_archived_streams_unless_asked_and_pages_by_keyset()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            StreamPage live = await events.ListStreamsAsync(Plain, new StreamListRequest(), Token);
            live.Error.Should().BeNull();
            live.Rows.Should().HaveCount(2).And.OnlyContain(x => !x.IsArchived);
            live.Rows.Select(static x => x.AggregateType).Should().OnlyContain(static x => x == "Order");

            StreamPage all = await events.ListStreamsAsync(Plain, new StreamListRequest { IncludeArchived = true }, Token);
            all.Rows.Should().HaveCount(3);
            all.Rows.Should().ContainSingle(static x => x.IsArchived);

            StreamPage first = await events.ListStreamsAsync(Plain, new StreamListRequest { IncludeArchived = true, PageSize = 2 }, Token);
            first.HasMore.Should().BeTrue();
            first.NextCursor.Should().NotBeNull();

            StreamPage second = await events.ListStreamsAsync(Plain, new StreamListRequest { IncludeArchived = true, PageSize = 2, Cursor = first.NextCursor }, Token);
            second.Rows.Should().HaveCount(1);
            second.HasMore.Should().BeFalse();
            first.Rows.Concat(second.Rows).Select(static x => x.Id).Distinct().Should().HaveCount(3);

            (await events.ListStreamsAsync(Plain, new StreamListRequest { TypePrefix = "ord" }, Token)).Rows.Should().HaveCount(2);
            (await events.ListStreamsAsync(Plain, new StreamListRequest { TypePrefix = "zzz" }, Token)).Rows.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task One_stream_by_id_is_found_and_text_that_cannot_be_an_id_names_no_stream()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            (await events.ListStreamsAsync(Plain, new StreamListRequest { StreamId = file.StreamId.ToString() }, Token)).Rows.Should().ContainSingle();
            (await events.ListStreamsAsync(Plain, new StreamListRequest { StreamId = "not-a-guid" }, Token)).Rows.Should().BeEmpty();

            StreamState state = await events.GetStreamAsync(Plain, file.StreamId.ToString(), Token);
            state.Exists.Should().BeTrue();
            state.Version.Should().Be(4);
            state.AggregateType.Should().Be("Order");
            state.IsArchived.Should().BeFalse();
            state.TenantId.Should().BeNull("a store that is not conjoined shows no tenant");

            (await events.GetStreamAsync(Plain, file.ArchivedStreamId.ToString(), Token)).IsArchived.Should().BeTrue();
            (await events.GetStreamAsync(Plain, Guid.NewGuid().ToString(), Token)).Exists.Should().BeFalse();
            (await events.GetStreamAsync(Plain, "not-a-guid", Token)).Exists.Should().BeFalse();
            (await events.GetStreamAsync(Plain, " ", Token)).Exists.Should().BeFalse();
        }
    }

    [Fact]
    public async Task A_streams_events_come_oldest_first_with_binary_bodies_as_lengths_and_resume_after_a_version()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            EventPage page = await events.GetStreamEventsAsync(Plain, file.StreamId.ToString(), 0, 50, Token);

            page.Error.Should().BeNull();
            page.Rows.Select(static x => x.Version).Should().Equal(1, 2, 3, 4);
            page.Rows[0].EventType.Should().Be("order_placed");
            page.Rows[0].Json.Should().Contain("Ada");
            page.Rows[0].HasBinary.Should().BeFalse();
            page.Rows[0].Metadata.Keys.Should().Contain("dotnet_type");
            page.Rows[3].HasBinary.Should().BeTrue();
            page.Rows[3].Json.Should().BeNull("a binary event's body is never read");
            page.Rows[3].BinaryLength.Should().BeGreaterThan(0);
            page.HasMore.Should().BeFalse();

            EventPage rest = await events.GetStreamEventsAsync(Plain, file.StreamId.ToString(), 2, 1, Token);
            rest.Rows.Select(static x => x.Version).Should().Equal(3);
            rest.HasMore.Should().BeTrue();

            (await events.GetStreamEventsAsync(Plain, "not-a-guid", 0, 10, Token)).Error.Should().NotBeNull();
            (await events.GetStreamEventsAsync(Plain, file.ArchivedStreamId.ToString(), 0, 10, Token)).Rows.Should().HaveCount(2);
        }
    }

    // ---- N6 and N8 ----

    [Fact]
    public async Task N6_a_stream_two_tenants_share_asks_which_tenant_and_never_throws_the_builders_exception()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            StreamState both = await events.GetStreamAsync(Plain, "stream-1", Token);
            both.Exists.Should().BeFalse();
            both.Error.Should().NotBeNull();
            both.Error!.NeedsTenant.Should().BeTrue();
            both.Error.Message.Should().NotContain(FisherWords.StreamNeedsOneTenant);

            EventPage shared = await events.GetStreamEventsAsync(Plain, "stream-1", 0, 10, Token);
            shared.Error.Should().NotBeNull();
            shared.Error!.NeedsTenant.Should().BeTrue();

            StreamState acme = await events.GetStreamAsync(Tenant(FisherStoreFile.Acme), "stream-1", Token);
            acme.Exists.Should().BeTrue();
            acme.TenantId.Should().Be(FisherStoreFile.Acme);

            EventPage acmeEvents = await events.GetStreamEventsAsync(Tenant(FisherStoreFile.Acme), "stream-1", 0, 10, Token);
            acmeEvents.Rows.Should().ContainSingle().Which.TenantId.Should().Be(FisherStoreFile.Acme);

            // A stream only one tenant has reads with no tenant selected.
            (await events.GetStreamAsync(Plain, "booking-" + FisherStoreFile.Acme, Token)).TenantId.Should().Be(FisherStoreFile.Acme);
            (await events.GetStreamEventsAsync(Plain, "booking-" + FisherStoreFile.Globex, 0, 10, Token)).Rows.Should().ContainSingle();
        }
    }

    [Fact]
    public async Task N8_a_tenant_scoped_visitor_never_reaches_the_query_that_lists_the_tenants_of_a_stream()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            int calls = 0;
            events.TenantsOfStream = (schema, id) =>
            {
                calls++;
                return FisherStreamQueries.BuildTenantsOfStream(schema, id);
            };

            StudioScope acme = Tenant(FisherStoreFile.Acme);
            await events.GetStreamAsync(acme, "stream-1", Token);
            await events.GetStreamEventsAsync(acme, "stream-1", 0, 10, Token);
            await events.FindStreamsByNaturalKeyAsync(acme, "100", includeArchived: true, tenants: null, cancellationToken: Token);
            await events.FindStreamsByNaturalKeyAsync(acme, "100", includeArchived: true, [FisherStoreFile.Acme], Token);

            calls.Should().Be(0, "the visitor's own tenant is the tenant: nobody asks the file which tenants have the stream");

            await events.GetStreamAsync(Plain, "stream-1", Token);
            calls.Should().Be(1, "a visitor with no tenant is asked which");
        }
    }

    [Fact]
    public async Task The_stream_list_of_a_conjoined_store_lists_each_tenants_stream_and_narrows_by_tenant()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            StreamPage all = await events.ListStreamsAsync(Plain, new StreamListRequest { StreamId = "stream-1" }, Token);
            all.Rows.Select(static x => x.TenantId).Should().BeEquivalentTo(FisherStoreFile.Acme, FisherStoreFile.Globex);

            (await events.ListStreamsAsync(Tenant(FisherStoreFile.Globex), new StreamListRequest(), Token)).Rows.Should().OnlyContain(static x => x.TenantId == FisherStoreFile.Globex);
            (await events.ListStreamsAsync(Plain, new StreamListRequest { Tenants = [FisherStoreFile.Acme] }, Token)).Rows.Should().OnlyContain(static x => x.TenantId == FisherStoreFile.Acme);
        }
    }

    [Fact]
    public async Task The_stream_list_pages_two_tenants_streams_of_one_id_stamped_in_one_millisecond_without_losing_either()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            // The two tenants' stream-1 are the newest rows and share a timestamp to the millisecond, so the keyset has nothing but the id and the tenant to tell them apart.
            await using (SqliteConnectionScope writer = new(file.ConnectionString))
            {
                writer.Execute("update app_fi_streams set timestamp = '2999-01-01T00:00:00.000Z' where id = 'stream-1'");
            }

            List<StreamRow> seen = [];
            StreamCursor? cursor = null;

            for (int page = 0; page < 10; page++)
            {
                StreamPage read = await events.ListStreamsAsync(Plain, new StreamListRequest { PageSize = 1, Cursor = cursor }, Token);
                read.Error.Should().BeNull();
                seen.AddRange(read.Rows);

                if (!read.HasMore)
                {
                    break;
                }

                // The cursor is the link's token, as the page carries it.
                cursor = StreamCursor.FromToken(read.NextCursor!.ToToken());
                cursor.Should().NotBeNull();
            }

            seen.Select(static x => (x.TenantId, x.Id)).Should().BeEquivalentTo(
                [
                    (FisherStoreFile.Acme, "stream-1"),
                    (FisherStoreFile.Globex, "stream-1"),
                    (FisherStoreFile.Acme, "booking-" + FisherStoreFile.Acme),
                    (FisherStoreFile.Globex, "booking-" + FisherStoreFile.Globex),
                ],
                "each stream is listed once, and none is lost across a page boundary");
            seen.Take(2).Select(static x => x.Id).Should().Equal("stream-1", "stream-1");
        }
    }

    [Theory]
    [InlineData("acme", "stream-1")]
    [InlineData("a:b|c", "7:id")]
    [InlineData("", "id")]
    [InlineData("12", "345")]
    public void A_cursors_id_half_carries_the_tenant_and_reads_back_whatever_either_holds(string tenant, string id)
    {
        StreamCursorId.TryDecode(StreamCursorId.Encode(tenant, id), out string readTenant, out string readId).Should().BeTrue();

        (readTenant, readId).Should().Be((tenant, id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-length")]
    [InlineData(":x")]
    [InlineData("99:short")]
    public void A_cursor_that_is_not_one_starts_the_list_from_the_top(string text) =>
        StreamCursorId.TryDecode(text, out _, out _).Should().BeFalse();

    // ---- the feed, the types, one event ----

    [Fact]
    public async Task The_feed_is_newest_first_and_filters_by_type_stream_and_archive()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            EventPage page = await events.GetFeedAsync(Plain, new EventFeedRequest(), Token);
            page.Error.Should().BeNull();
            page.Rows.Select(static x => x.Sequence).Should().BeInDescendingOrder();
            page.Rows.Should().NotContain(static x => x.IsArchived);

            (await events.GetFeedAsync(Plain, new EventFeedRequest { IncludeArchived = true }, Token)).Rows.Count.Should().BeGreaterThan(page.Rows.Count);
            (await events.GetFeedAsync(Plain, new EventFeedRequest { EventTypes = ["item_added"] }, Token)).Rows.Should().OnlyContain(static x => x.EventType == "item_added").And.HaveCountGreaterThan(0);
            (await events.GetFeedAsync(Plain, new EventFeedRequest { StreamId = file.StreamId.ToString() }, Token)).Rows.Should().HaveCount(4);
            (await events.GetFeedAsync(Plain, new EventFeedRequest { StreamId = "nope" }, Token)).Error.Should().NotBeNull();

            EventPage small = await events.GetFeedAsync(Plain, new EventFeedRequest { PageSize = 2 }, Token);
            small.HasMore.Should().BeTrue();
            small.NextSequence.Should().Be(small.Rows[^1].Sequence);
            (await events.GetFeedAsync(Plain, new EventFeedRequest { PageSize = 2, AfterSequence = small.NextSequence }, Token)).Rows.Should().OnlyContain(x => x.Sequence < small.NextSequence);

            long top = page.Rows[0].Sequence;
            (await events.GetFeedAsync(Plain, new EventFeedRequest { SinceSequence = top - 1 }, Token)).Rows.Should().ContainSingle().Which.Sequence.Should().Be(top);
            (await events.GetFeedAsync(Plain, new EventFeedRequest { From = DateTimeOffset.UtcNow.AddDays(1) }, Token)).Rows.Should().BeEmpty();
            (await events.GetFeedAsync(Plain, new EventFeedRequest { To = DateTimeOffset.UtcNow.AddDays(1) }, Token)).Rows.Should().NotBeEmpty();
        }
    }

    [Fact]
    public async Task The_feed_of_one_tenant_is_that_tenants_and_tags_are_read_with_the_page()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            EventPage acme = await events.GetFeedAsync(Tenant(FisherStoreFile.Acme), new EventFeedRequest(), Token);
            acme.Rows.Should().OnlyContain(static x => x.TenantId == FisherStoreFile.Acme);
            acme.TagLoad.State.Should().Be(EventTagLoadState.Loaded);

            EventRow tagged = acme.Rows.Single(static x => x.EventType == "order_placed");
            tagged.Tags.Should().ContainSingle().Which.Value.Should().Be("basket-acme");

            (await events.GetFeedAsync(Plain, new EventFeedRequest(), Token)).Rows.Select(static x => x.TenantId).Distinct().Should().BeEquivalentTo(FisherStoreFile.Acme, FisherStoreFile.Globex);

            // The tag filter: a value, another tenant's value, a type the store does not have.
            (await events.GetFeedAsync(Plain, new EventFeedRequest { Tag = EventTagFilter.Parse("tag:basket=basket-acme") }, Token)).Rows.Should().ContainSingle().Which.TenantId.Should().Be(FisherStoreFile.Acme);
            (await events.GetFeedAsync(Tenant(FisherStoreFile.Globex), new EventFeedRequest { Tag = EventTagFilter.Parse("basket=basket-acme") }, Token)).Rows.Should().BeEmpty("the tag's event is another tenant's");
            EventPage unknown = await events.GetFeedAsync(Plain, new EventFeedRequest { Tag = EventTagFilter.Parse("nosuch=1") }, Token);
            unknown.Error!.Message.Should().Contain("nosuch");

            // The tags of given events, narrowed by the visitor's tenant.
            long acmeSequence = tagged.Sequence;
            (await events.GetEventTagsAsync(Tenant(FisherStoreFile.Acme), [acmeSequence], Token)).Rows.Should().ContainSingle();
            (await events.GetEventTagsAsync(Tenant(FisherStoreFile.Globex), [acmeSequence], Token)).Rows.Should().BeEmpty();
            (await events.GetEventTagsAsync(Plain, [], Token)).Rows.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task The_tags_of_a_page_are_read_with_it_whatever_the_size_of_the_tag_table()
    {
        FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await using (file)
        {
            await file.StopStoreAsync();

            // A threshold of one row would defer the tags of any page on a store that scans a tag table; Fisher indexes every tag table's seq_id, so nothing is deferred.
            using ServiceProvider host = Host(file, tenanted: true, options => options.ExactCountThreshold = 1);
            using IServiceScope scope = host.CreateScope();

            EventPage page = await Service(scope).GetFeedAsync(Tenant(FisherStoreFile.Acme), new EventFeedRequest(), Token);

            page.TagLoad.State.Should().Be(EventTagLoadState.Loaded);
            page.Rows.Single(static x => x.EventType == "order_placed").Tags.Should().ContainSingle();
        }
    }

    [Fact]
    public async Task The_highest_sequence_and_the_counts_are_estimates_after_analyze_and_small_exact_counts_before()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            long? highest = await events.GetHighestSequenceAsync(Plain, Token);
            highest.Should().BeGreaterThan(0);

            EventStoreCounts before = await events.GetEventStoreCountsAsync(Plain, Token);
            before.TablesExist.Should().BeTrue();
            before.Events.IsEstimate.Should().BeFalse("ANALYZE never ran, and the table is small enough to count");
            before.Events.Value.Should().Be(highest);
            before.Streams.Value.Should().Be(3);

            await using (SqliteConnectionScope writer = new(file.ConnectionString))
            {
                writer.Execute("ANALYZE");
            }

            EventStoreCounts after = await events.GetEventStoreCountsAsync(Plain, Token);
            after.Events.IsEstimate.Should().BeTrue();
            after.Events.Value.Should().Be(highest);
            after.Events.Display.Should().StartWith("~");
        }
    }

    [Fact]
    public async Task A_table_too_large_to_count_and_never_analysed_is_more_than_the_threshold_and_never_zero()
    {
        FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using (file)
        {
            await file.StopStoreAsync();
            using ServiceProvider host = Host(file, options: options => options.ExactCountThreshold = 1);
            using IServiceScope scope = host.CreateScope();

            EventStoreCounts counts = await Service(scope).GetEventStoreCountsAsync(Plain, Token);

            counts.Events.Value.Should().BeNull();
            counts.Events.MoreThan.Should().Be(1, "the bounded count read one row more than the threshold");
            counts.Events.Display.Should().Be("more than 1");
        }
    }

    [Fact]
    public async Task The_newest_streams_read_as_recently_active_because_fisher_stamps_every_append()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            RecentStreams recent = await events.GetRecentStreamsAsync(Plain, 10, Token);

            recent.Error.Should().BeNull();
            recent.Rows.Should().HaveCount(2, "archived streams are not recent");
            recent.TimestampTracksAppends.Should().BeTrue();
            (await events.GetRecentStreamsAsync(Plain, 1, Token)).Rows.Should().ContainSingle();
        }
    }

    [Fact]
    public async Task The_event_types_are_the_registered_ones_and_then_their_counts()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            EventTypeList plain = await events.ListEventTypesAsync(Plain, withCounts: false, Token);
            plain.CountsLoaded.Should().BeFalse();
            plain.Types.Select(static x => x.Name).Should().Equal("blob");
            plain.Types.Should().OnlyContain(static x => x.IsRegistered);

            (await events.SharedCountedListingAsync(Plain, Token)).Should().BeNull("nothing has counted yet");

            EventTypeList counted = await events.ListEventTypesAsync(Plain, withCounts: true, Token);
            counted.CountsLoaded.Should().BeTrue();
            counted.Types.Single(static x => x.Name == "item_added").Count.Should().Be(3);
            counted.ListedAt.Should().NotBeNull();

            (await events.SharedCountedListingAsync(Plain, Token)).Should().NotBeNull("the counted listing is shared for a while");
        }
    }

    [Fact]
    public async Task One_event_by_sequence_is_read_whole_and_another_tenants_is_not_found()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            EventRow? binary = await events.GetEventBySequenceAsync(Plain, file.BinarySeqId, Token);
            binary.Should().NotBeNull();
            binary!.HasBinary.Should().BeTrue();

            (await events.GetEventBySequenceAsync(Plain, 987_654, Token)).Should().BeNull();
        }

        (FisherStoreFile tenanted, ServiceProvider host2, IServiceScope scope2, FisherEventDataService conjoined) = await OpenAsync(tenanted: true);
        await using (tenanted)
        using (host2)
        using (scope2)
        {
            EventPage acme = await conjoined.GetFeedAsync(Tenant(FisherStoreFile.Acme), new EventFeedRequest(), Token);
            long sequence = acme.Rows[0].Sequence;

            (await conjoined.GetEventBySequenceAsync(Tenant(FisherStoreFile.Acme), sequence, Token)).Should().NotBeNull();
            (await conjoined.GetEventBySequenceAsync(Tenant(FisherStoreFile.Globex), sequence, Token)).Should().BeNull();
        }
    }

    // ---- tag types and natural keys ----

    [Fact]
    public async Task The_tag_types_say_the_table_its_rows_and_whether_the_filter_is_index_backed()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            await using (SqliteConnectionScope writer = new(file.ConnectionString))
            {
                writer.Execute("ANALYZE");
            }

            EventTagTypeList all = await events.ListTagTypesAsync(Plain, Token);

            all.Error.Should().BeNull();
            all.Storage.Should().Be(EventTagStorage.TagTables);
            EventTagTypeInfo basket = all.Types.Should().ContainSingle().Subject;
            basket.Suffix.Should().Be("basket");
            basket.TableExists.Should().BeTrue();
            basket.Rows.Value.Should().Be(2);
            basket.FilterLevel.Should().Be(DataStudio.Database.Services.Query.IndexVerdictLevel.Green, "the primary key leads with value");

            EventTagTypeList one = await events.ListTagTypesAsync(Tenant(FisherStoreFile.Acme), Token);
            one.Types.Single().Rows.Value.Should().BeNull("sqlite_stat1 counts every tenant's tags");
        }

        (FisherStoreFile plainFile, ServiceProvider host2, IServiceScope scope2, FisherEventDataService plain) = await OpenAsync();
        await using (plainFile)
        using (host2)
        using (scope2)
        {
            (await plain.ListTagTypesAsync(Plain, Token)).Should().BeSameAs(EventTagTypeList.None);
        }
    }

    [Fact]
    public async Task A_natural_key_finds_the_stream_of_its_tenant_and_a_word_is_not_asked_of_a_number()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            NaturalKeyLookup anyone = await events.FindStreamsByNaturalKeyAsync(Plain, "100", includeArchived: false, tenants: null, cancellationToken: Token);
            anyone.Error.Should().BeNull();
            anyone.Searched.Should().Equal("booking");
            anyone.Matches.Should().ContainSingle().Which.Stream.Id.Should().Be("booking-" + FisherStoreFile.Acme);

            (await events.FindStreamsByNaturalKeyAsync(Tenant(FisherStoreFile.Globex), "100", includeArchived: false, tenants: null, cancellationToken: Token)).Matches.Should().BeEmpty();
            (await events.FindStreamsByNaturalKeyAsync(Tenant(FisherStoreFile.Globex), "200", includeArchived: false, tenants: null, cancellationToken: Token)).Matches.Should().ContainSingle();
            (await events.FindStreamsByNaturalKeyAsync(Plain, "100", includeArchived: false, [FisherStoreFile.Globex], Token)).Matches.Should().BeEmpty("the visitor's policy admits only globex");
            (await events.FindStreamsByNaturalKeyAsync(Plain, "abc", includeArchived: false, tenants: null, cancellationToken: Token)).Searched.Should().BeEmpty();
            (await events.FindStreamsByNaturalKeyAsync(Plain, " ", includeArchived: false, tenants: null, cancellationToken: Token)).Should().BeSameAs(NaturalKeyLookup.None);
        }
    }

    // ---- dead letters ----

    private static async Task InsertLettersAsync(FisherStoreFile file)
    {
        await using SqliteConnectionScope writer = new(file.ConnectionString);
        writer.Execute("insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('0b0d1f6e-0000-4000-8000-000000000001', 'Orders', 'All', 99998, '*DEFAULT*', 'X.Boom', 'Failed order 17', '2026-12-05T10:00:02.000Z')");
        writer.Execute("insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('0b0d1f6e-0000-4000-8000-000000000002', 'Orders', 'All', 99999, null, 'X.Boom', 'Failed order 18', '2026-12-05T10:00:03.000Z')");
        writer.Execute("insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('0b0d1f6e-0000-4000-8000-000000000003', 'Other', 'All', 1, 'someone', 'Y.Bang', 'bang', '2026-12-05T10:00:04.000Z')");
    }

    [Fact]
    public async Task Dead_letters_are_listed_filtered_counted_and_grouped_by_cause()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            await InsertLettersAsync(file);

            DeadLetterPage page = await events.ListDeadLettersAsync(Plain, new DeadLetterQuery(), Token);
            page.Error.Should().BeNull();
            page.Rows.Select(static x => x.ProjectionName).Should().Equal("Other", "Orders", "Orders");
            page.Rows[1].EventSequence.Should().Be(99999);

            (await events.ListDeadLettersAsync(Plain, new DeadLetterQuery { ProjectionName = "Orders" }, Token)).Rows.Should().HaveCount(2);
            (await events.ListDeadLettersAsync(Plain, new DeadLetterQuery { ExceptionType = "bang" }, Token)).Rows.Should().ContainSingle();
            (await events.ListDeadLettersAsync(Plain, new DeadLetterQuery { EventSequence = 99999 }, Token)).Rows.Should().ContainSingle();
            DeadLetterPage cut = await events.ListDeadLettersAsync(Plain, new DeadLetterQuery { PageSize = 2 }, Token);
            cut.HasMore.Should().BeTrue();
            (await events.ListDeadLettersAsync(Plain, new DeadLetterQuery { PageSize = 2, Offset = 2 }, Token)).Rows.Should().ContainSingle();

            (await events.CountDeadLettersAsync(Plain, Token)).Should().Be(3);

            DeadLetterGroupList groups = await events.ListDeadLetterGroupsAsync(Plain, Token);
            groups.Error.Should().BeNull();
            groups.RecordsSkips.Should().BeFalse();
            groups.SkippingEnabled.Should().BeFalse();
            groups.Groups.Should().HaveCount(2);
            DeadLetterGroup orders = groups.Groups.Single(static x => x.Key.ProjectionName == "Orders");
            orders.Letters.Should().Be(2);
            orders.Key.Fingerprint.Should().Be("Failed order {n}");

            DeadLetterPage opened = await events.ListDeadLettersAsync(Plain, new DeadLetterQuery { Group = orders.Key }, Token);
            opened.Rows.Should().HaveCount(2).And.OnlyContain(static x => x.ProjectionName == "Orders");
            opened.LettersCut.Should().BeFalse();
        }
    }

    [Fact]
    public async Task A_tenants_dead_letter_badge_counts_that_tenants_letters_because_fishers_table_has_a_tenant_column()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            await using (SqliteConnectionScope writer = new(file.ConnectionString))
            {
                writer.Execute("insert into app_fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('0b0d1f6e-0000-4000-8000-0000000000a1', 'Bookings', 'All', 1, 'acme', 'X.Boom', 'one', '2026-12-05T10:00:02.000Z')");
                writer.Execute("insert into app_fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('0b0d1f6e-0000-4000-8000-0000000000a2', 'Bookings', 'All', 2, 'globex', 'X.Boom', 'two', '2026-12-05T10:00:03.000Z')");
                writer.Execute("insert into app_fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('0b0d1f6e-0000-4000-8000-0000000000a3', 'Bookings', 'All', 3, 'acme', 'X.Boom', 'three', '2026-12-05T10:00:04.000Z')");
            }

            (await events.CountDeadLettersAsync(Plain, Token)).Should().Be(3);
            (await events.CountDeadLettersAsync(Tenant(FisherStoreFile.Acme), Token)).Should().Be(2);
            (await events.CountDeadLettersAsync(Tenant(FisherStoreFile.Globex), Token)).Should().Be(1);
            (await events.ListDeadLettersAsync(Tenant(FisherStoreFile.Acme), new DeadLetterQuery(), Token)).Rows.Should().HaveCount(2).And.OnlyContain(static x => x.TenantId == FisherStoreFile.Acme);
        }
    }

    [Fact]
    public async Task Every_dead_letter_write_is_refused_through_the_capability_guard_and_audited()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            DeadLetterGroupKey key = new("Orders", "All", null, null, null);

            await FluentActions.Awaiting(() => events.DiscardDeadLetterAsync(Plain, Guid.NewGuid(), Token)).Should().ThrowAsync<StudioCapabilityDeniedException>();
            await FluentActions.Awaiting(() => events.SkipEventAsync(Plain, 1, Token)).Should().ThrowAsync<StudioCapabilityDeniedException>();
            await FluentActions.Awaiting(() => events.SkipDeadLetterGroupAsync(Plain, key, "1", Token)).Should().ThrowAsync<StudioCapabilityDeniedException>();
            await FluentActions.Awaiting(() => events.RewindSubscriptionAsync(Plain, "Orders", 1, Token)).Should().ThrowAsync<StudioCapabilityDeniedException>();

            StudioActionLogEntry[] refused = [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(static x => x.Outcome == StudioActionOutcome.Refused)];

            foreach (string action in new[] { FisherEventDataService.DiscardAction, FisherEventDataService.SkipEventAction, FisherEventDataService.SkipGroupAction, FisherEventDataService.RewindAction })
            {
                refused.Where(x => x.Action == action).Should().ContainSingle("each refusal is audited once: the gate's capability denial, then the exception");
            }

            DeadLetterGroupSkipPlan plan = await events.DescribeDeadLetterGroupSkipAsync(Plain, key, Token);
            plan.Refusal.Should().NotBeNullOrEmpty();
            plan.ToSkip.Should().Be(0);
        }
    }

    // ---- the flow, the shape check, the file ----

    [Fact]
    public async Task The_event_flow_lists_the_event_types_and_the_projections_from_the_options_alone()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            EventFlowResult flow = await events.GetEventFlowAsync(Plain, Token);

            flow.Error.Should().BeNull();
            flow.Model.EventTypes.Select(static x => x.Alias).Should().Contain("booking__made");
            flow.Model.Sources.Should().ContainSingle(static x => x.Name.Contains("Booking", StringComparison.Ordinal));
            flow.Model.Reads.Should().Contain(static x => x.EventAlias == "booking__made");
            flow.Model.Outputs.Should().Contain(static x => x.Alias == "booking");
            flow.Model.TagTypes.Should().ContainSingle().Which.Suffix.Should().Be("basket");

            (await events.GetEventFlowAsync(Plain, Token)).Model.Should().BeSameAs(flow.Model, "the model is cached per store");
        }
    }

    [Fact]
    public async Task The_event_shape_check_is_a_first_cut_that_says_so_and_answers_the_index_question()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService _) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            IEventShapeCheck check = scope.ServiceProvider.GetRequiredService<IEventShapeCheck>();

            ShapeCheckResult result = await check.CheckAsync(Plain, "order_placed", force: false, Token);
            result.Coverage.Should().Be(ShapeCoverage.NotChecked);
            result.CoverageReason.Should().Be(FisherWords.EventShapeNotChecked);

            _ = await check.HasTypeIndexAsync(Plain, Token);
            (await check.ListUnregisteredAsync(Plain, Token)).Source.Should().Be(UnregisteredAliasSource.NotRead);
            (await check.ListUnregisteredAsync(Tenant(FisherStoreFile.Acme), Token)).Source.Should().Be(UnregisteredAliasSource.NotForATenant);
        }
    }

    [Fact]
    public async Task No_event_read_changes_the_file_or_creates_one()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, FisherEventDataService events) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            FisherFileProof before = FisherFileProof.Of(file.Folder);

            await events.DescribeAsync(Plain, Token);
            await events.ListStreamsAsync(Plain, new StreamListRequest { IncludeArchived = true }, Token);
            await events.GetStreamAsync(Tenant(FisherStoreFile.Acme), "stream-1", Token);
            await events.GetStreamEventsAsync(Tenant(FisherStoreFile.Acme), "stream-1", 0, 10, Token);
            await events.GetFeedAsync(Plain, new EventFeedRequest { Tag = EventTagFilter.Parse("basket=basket-acme") }, Token);
            await events.GetHighestSequenceAsync(Plain, Token);
            await events.GetEventStoreCountsAsync(Plain, Token);
            await events.GetRecentStreamsAsync(Plain, 5, Token);
            await events.ListEventTypesAsync(Plain, withCounts: true, Token);
            await events.ListTagTypesAsync(Plain, Token);
            await events.FindStreamsByNaturalKeyAsync(Plain, "100", includeArchived: true, tenants: null, cancellationToken: Token);
            await events.ListDeadLettersAsync(Plain, new DeadLetterQuery(), Token);
            await events.ListDeadLetterGroupsAsync(Plain, Token);
            await events.CountDeadLettersAsync(Plain, Token);
            await events.GetEventFlowAsync(Plain, Token);

            FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
        }
    }

    // ---- the policies ----

    [Fact]
    public async Task A_visitor_the_store_policy_refuses_reads_nothing_and_is_told_nothing_about_why()
    {
        FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using (file)
        {
            await file.StopStoreAsync();
            using ServiceProvider host = FisherHost.Build(
                options => options.StoreAuthorizationPolicy = "no",
                services =>
                {
                    services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false));
                    services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false));
                });
            using IServiceScope scope = host.CreateScope();
            FisherEventDataService events = Service(scope);

            (await events.ListStreamsAsync(Plain, new StreamListRequest(), Token)).Error!.Message.Should().Be(FisherWords.EventsNotAuthorized);
            (await events.GetFeedAsync(Plain, new EventFeedRequest(), Token)).Error!.Message.Should().Be(FisherWords.EventsNotAuthorized);
            (await events.CountDeadLettersAsync(Plain, Token)).Should().BeNull();
        }
    }
}
