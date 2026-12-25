using Fisher;
using Fisher.Storage;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Documents;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Documents;
using DataStudio.StoreKit.Services.Find;
using DataStudio.StoreKit.Services.Query;

namespace DataStudio.Fisher.Tests.Services.Documents;

/// <summary>
/// The documents' reads on real Fisher files (P402-1): the rail, the counts, the list with its keyset and offset paging, one document, what it points at, the probes by id and the recent documents -
/// over a plain store (soft delete, a duplicated field, a hierarchy, ids of four kinds) and a conjoined one (two tenants writing the same ids), with the file left as it was.
/// </summary>
public class FisherDocumentReadsTests
{
    private static readonly StudioScope Plain = new("default", "store.db", null);

    private static ServiceProvider Host(FisherStoreFile file, bool tenanted = false, Action<FisherOptions>? options = null, bool withGhost = false) =>
        FisherHost.Build(options, services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted, withGhost: withGhost)));

    private static async Task<(FisherStoreFile File, ServiceProvider Host, IServiceScope Scope, IDocumentDataService Service)> OpenAsync(bool tenanted = false, Action<FisherOptions>? options = null, bool withGhost = false, Func<DocumentStore, Task>? seed = null)
    {
        FisherStoreFile file = tenanted ? await FisherStoreFile.TenantedAsync() : await FisherStoreFile.PlainAsync();

        if (seed is not null)
        {
            await seed(file.Store);
        }

        await file.StopStoreAsync();
        ServiceProvider host = Host(file, tenanted, options, withGhost);
        IServiceScope scope = host.CreateScope();

        return (file, host, scope, scope.ServiceProvider.GetRequiredService<IDocumentDataService>());
    }

    private static async Task<List<DocumentRow>> AllRowsAsync(IDocumentDataService service, StudioScope scope, string alias, DocumentListRequest request)
    {
        List<DocumentRow> rows = [];
        DocumentKeysetCursor? cursor = null;

        for (int guard = 0; guard < 50; guard++)
        {
            DocumentPage page = await service.ListAsync(scope, alias, request with { Cursor = cursor }, TestContext.Current.CancellationToken);
            page.State.Should().Be(DocumentListState.Loaded, page.Error);
            rows.AddRange(page.Rows);

            if (!page.HasMore)
            {
                return rows;
            }

            cursor = page.NextCursor;
        }

        throw new InvalidOperationException("The paging did not end.");
    }

    [Fact]
    public async Task The_rail_lists_every_collection_with_its_flags_its_subclasses_and_the_recent_band_first()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            CollectionRail rail = await service.GetCollectionsAsync(Plain, TestContext.Current.CancellationToken);

            rail.Error.Should().BeNull();
            rail.Groups.Select(static x => x.Kind).Should().Equal(CollectionGroupKind.Recent, CollectionGroupKind.Documents);
            CollectionInfo customer = rail.Find("customer")!;
            customer.Flags.SoftDeleted.Should().BeTrue();
            customer.Flags.Conjoined.Should().BeFalse();
            customer.DuplicatedFieldCount.Should().Be(1);
            customer.IdColumnType.Should().Be(DocumentIdColumnType.Uuid);
            customer.Count.Value.Should().Be(3, "the deleted row is counted, and a table nobody analysed has no estimate to show");
            customer.Count.IsEstimate.Should().BeFalse();
            rail.Find("part")!.IdColumnType.Should().Be(DocumentIdColumnType.Text);
            rail.Find("part")!.Flags.OptimisticConcurrency.Should().BeTrue();
            rail.Find("counter")!.IdColumnType.Should().Be(DocumentIdColumnType.Int4);

            CollectionInfo animal = rail.Find("animal")!;
            animal.Flags.Hierarchy.Should().BeTrue();
            animal.SubCollections.Select(static x => x.Alias).Should().Equal("cat", "dog");
            animal.SubCollections.Should().OnlyContain(static x => x.IsSubclass && x.RootAlias == "animal");
        }
    }

    [Fact]
    public async Task A_table_nobody_has_created_is_listed_as_not_created_and_the_read_creates_nothing()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync(withGhost: true);
        await using (file)
        using (host)
        using (scope)
        {
            FisherFileProof before = FisherFileProof.Of(file.Folder);

            CollectionRail rail = await service.GetCollectionsAsync(Plain, TestContext.Current.CancellationToken);
            DocumentPage page = await service.ListAsync(Plain, "ghost", new DocumentListRequest(), TestContext.Current.CancellationToken);
            DocumentDetailResult detail = await service.GetDocumentAsync(Plain, "ghost", Guid.NewGuid().ToString(), TestContext.Current.CancellationToken);

            rail.Find("ghost")!.Count.IsUnavailable.Should().BeTrue();
            page.State.Should().Be(DocumentListState.NotCreated, "a table nobody created yet is an expected state, not a failure");
            page.Error.Should().Contain("no table in this database yet");
            detail.Found.Should().BeFalse();
            detail.NotFound!.CollectionNotCreated.Should().BeTrue();
            detail.NotFound.Message.Should().Contain("no table in this database yet");
            FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
        }
    }

    [Fact]
    public async Task A_table_of_the_collections_name_without_the_columns_Fisher_writes_is_a_failure_with_its_own_sentence_and_never_not_created()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync(withGhost: true);
        await using (file)
        using (host)
        using (scope)
        {
            // Hand-made: it exists, but it has no data column, so it is not the table Fisher writes.
            await using (SqliteConnection connection = new(file.ConnectionString))
            {
                await connection.OpenAsync(TestContext.Current.CancellationToken);
                await using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "create table fi_doc_ghost (id text primary key, body text)";
                _ = await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }

            DocumentPage page = await service.ListAsync(Plain, "ghost", new DocumentListRequest(), TestContext.Current.CancellationToken);
            DocumentDetailResult detail = await service.GetDocumentAsync(Plain, "ghost", Guid.NewGuid().ToString(), TestContext.Current.CancellationToken);
            string expected = FisherWords.CollectionTableNotFishers("ghost", "fi_doc_ghost");

            page.State.Should().Be(DocumentListState.Failed);
            page.Error.Should().Be(expected).And.Contain("has no id or data column");
            detail.Found.Should().BeFalse();
            detail.NotFound!.CollectionNotCreated.Should().BeFalse("the table exists: it is a fault, not a table nobody created yet");
            detail.NotFound.Message.Should().Be(expected);
        }
    }

    [Fact]
    public async Task The_list_hides_the_deleted_by_default_and_the_filter_shows_them_all_or_alone()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            DocumentPage live = await service.ListAsync(Plain, "customer", new DocumentListRequest(), TestContext.Current.CancellationToken);
            DocumentPage all = await service.ListAsync(Plain, "customer", new DocumentListRequest { Deleted = DeletedFilter.Include }, TestContext.Current.CancellationToken);
            DocumentPage deleted = await service.ListAsync(Plain, "customer", new DocumentListRequest { Deleted = DeletedFilter.Only }, TestContext.Current.CancellationToken);

            live.Rows.Should().HaveCount(2).And.OnlyContain(static x => !x.IsDeleted);
            all.Rows.Should().HaveCount(3);
            deleted.Rows.Should().ContainSingle().Which.Id.Should().Be(file.DeletedCustomerId.ToString("D"));
            deleted.Rows[0].IsDeleted.Should().BeTrue();
            live.Columns.Select(static x => x.Key).Should().Equal("id", "meta:LastModified", "dup:name");
            live.Rows[0].Cells.Should().HaveCount(2);
            live.Rows.Select(static x => x.Cells[1]).Should().BeEquivalentTo(["Ada", "Cy"]);
            live.Sql.Should().Contain("fi_doc_customer").And.Contain("limit");
            live.ParameterNames.Should().NotBeEmpty();
            live.Verdict.Should().BeSameAs(SearchVerdict.Empty);
            live.DocumentClrType.Should().Be<Customer>();
            live.Estimate.Value.Should().Be(2);
            live.AvailableColumns.Select(static x => x.Key).Should().Contain(["meta:CreatedAt", "meta:LastModifiedBy", "meta:IsSoftDeleted", "dup:name"]);
        }
    }

    [Fact]
    public async Task The_keyset_walks_every_row_once_by_id_by_a_duplicated_column_and_by_a_json_property_in_both_directions()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            DocumentListRequest request = new() { PageSize = 1, Deleted = DeletedFilter.Include };

            List<DocumentRow> byId = await AllRowsAsync(service, Plain, "customer", request);
            byId.Select(static x => x.Id).Should().BeInDescendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems().And.HaveCount(3);

            List<DocumentRow> byName = await AllRowsAsync(service, Plain, "customer", request with { SortKey = "dup:name", Direction = SortDirection.Ascending });
            byName.Select(static x => x.SortValue).Should().Equal("Ada", "Bob", "Cy");

            List<DocumentRow> byNameDown = await AllRowsAsync(service, Plain, "customer", request with { SortKey = "dup:name", Direction = SortDirection.Descending });
            byNameDown.Select(static x => x.SortValue).Should().Equal("Cy", "Bob", "Ada");

            List<DocumentRow> byCity = await AllRowsAsync(service, Plain, "customer", request with { SortKey = "json:city", Direction = SortDirection.Ascending, ColumnKeys = ["json:city"] });
            byCity.Select(static x => x.Cells[0]).Should().Equal("Espoo", "Oulu", "Turku");

            // A column the table has but the grid does not show still sorts, and a sort key from a stale bookmark falls back to the id.
            DocumentPage stale = await service.ListAsync(Plain, "customer", request with { SortKey = "meta:Version" }, TestContext.Current.CancellationToken);
            stale.SortKey.Should().Be("id");

            DocumentPage offset = await service.ListAsync(Plain, "customer", request with { UseOffsetPaging = true, Offset = 2, SortKey = "dup:name", Direction = SortDirection.Ascending }, TestContext.Current.CancellationToken);
            offset.Rows.Should().ContainSingle().Which.SortValue.Should().Be("Cy");
            offset.HasMore.Should().BeFalse();
        }
    }

    [Fact]
    public async Task A_search_is_answered_with_the_sentence_that_says_it_is_not_available_and_never_with_rows_that_ignore_it()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            DocumentPage page = await service.ListAsync(Plain, "customer", new DocumentListRequest { Search = "name = Ada" }, TestContext.Current.CancellationToken);

            page.State.Should().Be(DocumentListState.Failed);
            page.Error.Should().Be(FisherWords.SearchNotAvailable);
            page.Rows.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task A_cursor_of_another_kind_and_an_offset_past_the_bound_are_refused_in_words()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            DocumentPage cursor = await service.ListAsync(Plain, "counter", new DocumentListRequest { Cursor = new DocumentKeysetCursor(null, "not-a-number") }, TestContext.Current.CancellationToken);
            DocumentPage offset = await service.ListAsync(Plain, "counter", new DocumentListRequest { UseOffsetPaging = true, Offset = DocumentLimits.MaxOffset + 1 }, TestContext.Current.CancellationToken);
            DocumentPage unknown = await service.ListAsync(Plain, "nothing", new DocumentListRequest(), TestContext.Current.CancellationToken);

            cursor.Error.Should().Be(FisherWords.CursorInvalid);
            offset.Error.Should().Contain("will not skip more than");
            unknown.Error.Should().Be("This store has no collection called 'nothing'.");
        }
    }

    [Fact]
    public async Task A_subclass_is_the_roots_table_narrowed_by_its_type_and_a_row_of_another_subclass_is_not_in_it()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            DocumentPage dogs = await service.ListAsync(Plain, "dog", new DocumentListRequest(), TestContext.Current.CancellationToken);
            DocumentPage animals = await service.ListAsync(Plain, "animal", new DocumentListRequest(), TestContext.Current.CancellationToken);

            dogs.Rows.Should().ContainSingle().Which.DocumentTypeAlias.Should().Be("dog");
            animals.Rows.Select(static x => x.DocumentTypeAlias).Should().BeEquivalentTo(["dog", "cat"]);

            string cat = animals.Rows.Single(static x => x.DocumentTypeAlias == "cat").Id;
            (await service.GetDocumentAsync(Plain, "cat", cat, TestContext.Current.CancellationToken)).Found.Should().BeTrue();
            (await service.GetDocumentAsync(Plain, "dog", cat, TestContext.Current.CancellationToken)).Found.Should().BeFalse();
        }
    }

    [Fact]
    public async Task One_document_comes_with_its_json_its_physical_columns_and_its_facts_and_a_missing_one_says_why()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            DocumentDetailResult found = await service.GetDocumentAsync(Plain, "customer", file.CustomerId.ToString("D"), TestContext.Current.CancellationToken);
            DocumentDetail detail = found.Detail!;

            detail.Json.Should().Contain("\"Ada\"");
            detail.TextBytes.Should().Be(System.Text.Encoding.UTF8.GetByteCount(detail.Json));
            detail.TableName.Should().Be("fi_doc_customer");
            detail.ClrType.Should().Be<Customer>();
            detail.IsDeleted.Should().BeFalse();
            detail.Columns.Select(static x => x.Name).Should().Contain(["id", "data", "last_modified", "name"]);
            detail.Columns.Single(static x => x.Name == "name").Value.Should().Be("Ada");
            detail.Columns.Single(static x => x.Name == "name").Role.Should().Be(PhysicalColumnRole.Duplicated);
            detail.Columns.Single(static x => x.Name == "data").Value.Should().BeNull("the document is shown on the left, never repeated");
            detail.Duplicated.Should().BeEmpty("a generated column is computed from the document and cannot disagree with it");
            detail.DotNetTypeMismatch.Should().BeFalse();
            detail.WrittenByProjection.Should().BeFalse();

            (await service.GetDocumentAsync(Plain, "customer", file.DeletedCustomerId.ToString("D"), TestContext.Current.CancellationToken)).Detail!.IsDeleted.Should().BeTrue();

            DocumentDetailResult missing = await service.GetDocumentAsync(Plain, "customer", Guid.NewGuid().ToString(), TestContext.Current.CancellationToken);
            missing.NotFound!.Message.Should().StartWith("No document with id").And.Contain("is in 'customer'");
            missing.NotFound.IdWasMalformed.Should().BeFalse();

            DocumentDetailResult malformed = await service.GetDocumentAsync(Plain, "customer", "half-a-guid", TestContext.Current.CancellationToken);
            malformed.NotFound!.IdWasMalformed.Should().BeTrue();
            malformed.NotFound.Message.Should().Contain("a Guid");

            (await service.GetDocumentAsync(Plain, "counter", "7", TestContext.Current.CancellationToken)).Found.Should().BeTrue();
            (await service.GetDocumentAsync(Plain, "counter", "seven", TestContext.Current.CancellationToken)).NotFound!.IdWasMalformed.Should().BeTrue();
            (await service.GetDocumentAsync(Plain, "part", "p-1", TestContext.Current.CancellationToken)).Found.Should().BeTrue();
            (await service.GetDocumentAsync(Plain, "nothing", "1", TestContext.Current.CancellationToken)).NotFound!.Message.Should().Be("This store has no collection called 'nothing'.");
        }
    }

    [Fact]
    public async Task The_counts_are_estimates_where_the_file_was_analysed_and_exact_below_the_threshold_and_refused_above_it()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync(options: static o => o.ExactCountThreshold = 2);
        await using (file)
        using (host)
        using (scope)
        {
            DocumentCount refused = await service.CountExactAsync(Plain, "customer", TestContext.Current.CancellationToken);
            DocumentCount exact = await service.CountExactAsync(Plain, "part", TestContext.Current.CancellationToken);

            refused.IsExactRefused.Should().BeTrue();
            refused.ExactRefusedAbove.Should().Be(2);
            refused.Reason.Should().Contain("FisherOptions.ExactCountThreshold");
            exact.Should().Be(DocumentCount.Exact(2));
            (await service.CountExactAsync(Plain, "nothing", TestContext.Current.CancellationToken)).IsUnavailable.Should().BeTrue();

            await using (SqliteConnectionScope writer = new(file.ConnectionString))
            {
                writer.Execute("ANALYZE");
            }

            CollectionRail rail = await service.GetCollectionsAsync(Plain, TestContext.Current.CancellationToken);

            rail.Find("customer")!.Count.IsEstimate.Should().BeTrue();
            rail.Find("customer")!.Count.Value.Should().Be(3);
        }
    }

    [Fact]
    public async Task The_recent_documents_are_the_newest_live_ones_of_every_collection_that_keeps_the_moment()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            RecentDocuments recent = await service.ListRecentAsync(Plain, 50, TestContext.Current.CancellationToken);

            recent.TooLargeToScan.Should().BeFalse();
            recent.Rows.Select(static x => x.Alias).Distinct().Should().Contain(["customer", "part", "counter", "animal"]);
            recent.Rows.Where(static x => x.Alias == "customer").Should().HaveCount(2, "the soft-deleted document is not recent");
            recent.Rows.Select(static x => x.LastModified).Should().BeInDescendingOrder();
            (await service.ListRecentAsync(Plain, 1, TestContext.Current.CancellationToken)).Rows.Should().HaveCount(1);
        }
    }

    [Fact]
    public async Task The_probes_find_an_id_in_the_collections_it_could_belong_to()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            IReadOnlyList<DocumentIdProbe> probes = await service.ProbeIdAsync(Plain, file.CustomerId.ToString("D"), TestContext.Current.CancellationToken);

            probes.Single(static x => x.Alias == "customer").Found.Should().BeTrue();
            probes.Single(static x => x.Alias == "animal").Found.Should().BeFalse();
            probes.Select(static x => x.Alias).Should().NotContain("counter", "a Guid is not a whole number");

            DocumentFindResult find = await service.FindByIdAsync(Plain, file.CustomerId.ToString("D"), FindTenants.Unrestricted, TestContext.Current.CancellationToken);

            find.Hits.Should().ContainSingle().Which.Alias.Should().Be("customer");
            find.VisibleTypes.Should().Be(4);
            find.Scope.Should().Be(new StudioScope("default", "store.db", null));

            (await service.FindByIdAsync(Plain, "7", FindTenants.Unrestricted, TestContext.Current.CancellationToken)).Hits.Select(static x => x.Alias).Should().Equal("counter");
        }
    }

    [Fact]
    public async Task A_stream_exists_for_the_link_on_a_document_and_a_malformed_id_is_simply_not_one()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            (await service.StreamExistsAsync(Plain, file.StreamId.ToString("D"), TestContext.Current.CancellationToken)).Should().BeTrue();
            (await service.StreamExistsAsync(Plain, Guid.NewGuid().ToString("D"), TestContext.Current.CancellationToken)).Should().BeFalse();
            (await service.StreamExistsAsync(Plain, "not-a-guid", TestContext.Current.CancellationToken)).Should().BeFalse();
        }
    }

    [Fact]
    public async Task No_read_creates_a_file_a_table_a_row_or_changes_a_byte()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync();
        await using (file)
        using (host)
        using (scope)
        {
            FisherFileProof before = FisherFileProof.Of(file.Folder);
            string id = file.CustomerId.ToString("D");

            await service.GetCollectionsAsync(Plain, TestContext.Current.CancellationToken);
            await service.CountExactAsync(Plain, "customer", TestContext.Current.CancellationToken);
            await service.ListAsync(Plain, "customer", new DocumentListRequest(), TestContext.Current.CancellationToken);
            await service.GetDocumentAsync(Plain, "customer", id, TestContext.Current.CancellationToken);
            await service.GetRelatedAsync(Plain, "customer", id, TestContext.Current.CancellationToken);
            await service.ProbeIdAsync(Plain, id, TestContext.Current.CancellationToken);
            await service.FindByIdAsync(Plain, id, FindTenants.Unrestricted, TestContext.Current.CancellationToken);
            await service.ListRecentAsync(Plain, 20, TestContext.Current.CancellationToken);
            await service.StreamExistsAsync(Plain, file.StreamId.ToString("D"), TestContext.Current.CancellationToken);

            FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
        }
    }

    // Conjoined tenancy (N6) ----------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_conjoined_row_read_with_no_tenant_asks_which_tenant_and_never_surfaces_the_builders_exception()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync(
            tenanted: true,
            seed: async store =>
            {
                // An id only one tenant holds: the read finds its one tenant and reads it, with no tenant selected.
                await using IDocumentSession session = store.LightweightSession(FisherStoreFile.Acme);
                session.Store(new Invoice { Id = "only-acme", Total = 5 });
                await session.SaveChangesAsync();
            });
        await using (file)
        using (host)
        using (scope)
        {
            DocumentDetailResult both = await service.GetDocumentAsync(Plain, "invoice", "inv-1", TestContext.Current.CancellationToken);
            DocumentDetailResult acme = await service.GetDocumentAsync(Plain with { TenantId = FisherStoreFile.Acme }, "invoice", "inv-1", TestContext.Current.CancellationToken);
            DocumentDetailResult bothAgain = await service.GetDocumentAsync(Plain, "invoice", "inv-2", TestContext.Current.CancellationToken);
            DocumentDetailResult alone = await service.GetDocumentAsync(Plain, "invoice", "only-acme", TestContext.Current.CancellationToken);
            DocumentDetailResult none = await service.GetDocumentAsync(Plain, "invoice", "nobody", TestContext.Current.CancellationToken);

            both.Found.Should().BeFalse();
            both.NotFound!.Message.Should().Be(FisherWords.DocumentInSeveralTenants("invoice", "inv-1")).And.NotContain("conjoined");
            acme.Detail!.TenantId.Should().Be(FisherStoreFile.Acme);
            both.NotFound.IdWasMalformed.Should().BeFalse();
            bothAgain.Found.Should().BeFalse("inv-2 is in both tenants too");
            alone.Detail!.TenantId.Should().Be(FisherStoreFile.Acme, "an id one tenant holds names its tenant, and the read goes on");
            alone.Detail.Json.Should().Contain("only-acme");
            none.NotFound!.Message.Should().Contain("No document with id 'nobody'");

            // A type that is not multi-tenanted has one row of an id even in a conjoined store: no tenant needed.
            (await service.GetDocumentAsync(Plain, "part", "part-acme", TestContext.Current.CancellationToken)).Found.Should().BeTrue();
        }
    }

    /// <summary>The largest page the toolbar offers holds that many, and the row read to know there is a next page is that page's first.</summary>
    [Fact]
    public async Task A_page_of_the_largest_size_holds_that_many_documents()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync(seed: async static store =>
        {
            await using IDocumentSession session = store.LightweightSession();
            session.Store(Enumerable.Range(1, DocumentListQuery.MaxPageSize + 1).Select(static x => new Counter { Id = 1_000 + x, Value = x }).ToArray());
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        await using (file)
        using (host)
        using (scope)
        {
            DocumentListRequest request = new() { PageSize = 5_000 };
            DocumentPage first = await service.ListAsync(Plain, "counter", request, TestContext.Current.CancellationToken);
            DocumentPage second = await service.ListAsync(Plain, "counter", request with { Cursor = first.NextCursor }, TestContext.Current.CancellationToken);

            first.Rows.Should().HaveCount(DocumentListQuery.MaxPageSize);
            first.HasMore.Should().BeTrue();
            second.Rows.Select(static x => x.Id).Should().NotIntersectWith(first.Rows.Select(static x => x.Id)).And.NotBeEmpty();
            second.HasMore.Should().BeFalse();
        }
    }

    [Fact]
    public async Task A_conjoined_list_with_no_tenant_pages_by_id_and_tenant_and_a_tenant_scoped_list_reads_that_tenant_only()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            List<DocumentRow> all = await AllRowsAsync(service, Plain, "invoice", new DocumentListRequest { PageSize = 1 });
            List<DocumentRow> acme = await AllRowsAsync(service, Plain with { TenantId = FisherStoreFile.Acme }, "invoice", new DocumentListRequest { PageSize = 1 });

            all.Select(static x => x.Id + "/" + x.TenantId).Should().Equal("inv-2/globex", "inv-2/acme", "inv-1/globex", "inv-1/acme");
            acme.Select(static x => x.Id).Should().Equal("inv-2", "inv-1");
            acme.Should().OnlyContain(static x => x.TenantId == FisherStoreFile.Acme);

            CollectionRail rail = await service.GetCollectionsAsync(Plain with { TenantId = FisherStoreFile.Acme }, TestContext.Current.CancellationToken);
            CollectionInfo invoice = rail.Find("invoice")!;
            invoice.Flags.Conjoined.Should().BeTrue();
            invoice.Count.Should().Be(DocumentCount.Exact(2), "the whole table's estimate is every tenant's cardinality, which a tenant-scoped visitor is never shown");
        }
    }

    /// <summary>
    /// Task 5f37: the store policy is asked about each tenant a hit names by the registered store and the file's own identity, whatever the link spelled. A policy that names a tenant of that file refuses
    /// it under no other name, and asked under the link's it let the tenant through.
    /// </summary>
    [Fact]
    public async Task A_find_asks_about_a_hits_tenant_by_the_registered_names_whatever_the_link_spelled()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(
            static options => options.StoreAuthorizationPolicy = "not-globex-here",
            services =>
            {
                services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: true));
                services.AddAuthorizationBuilder().AddPolicy("not-globex-here", static policy => policy.RequireAssertion(
                    static context => context.Resource is not FisherStoreResource { Store: "default", Database: "store.db", TenantId: FisherStoreFile.Globex }));
            });
        using IServiceScope scope = host.CreateScope();

        DocumentFindResult found = await scope.ServiceProvider.GetRequiredService<IDocumentDataService>()
            .FindByIdAsync(new StudioScope("DEFAULT", string.Empty, null), "inv-1", FindTenants.Unrestricted, TestContext.Current.CancellationToken);

        found.Hits.Single(static x => x.Alias == "invoice").Rows.Select(static x => x.TenantId).Should().Equal(FisherStoreFile.Acme);
        found.Scope.Should().Be(Plain);
    }

    [Fact]
    public async Task A_find_under_a_policy_reads_the_visitors_tenants_only_and_a_stream_is_found_with_or_without_a_tenant()
    {
        (FisherStoreFile file, ServiceProvider host, IServiceScope scope, IDocumentDataService service) = await OpenAsync(tenanted: true);
        await using (file)
        using (host)
        using (scope)
        {
            DocumentFindResult everyone = await service.FindByIdAsync(Plain, "inv-1", FindTenants.Unrestricted, TestContext.Current.CancellationToken);
            DocumentFindResult onlyAcme = await service.FindByIdAsync(Plain, "inv-1", FindTenants.OnlyThese([FisherStoreFile.Acme]), TestContext.Current.CancellationToken);
            DocumentFindResult nobody = await service.FindByIdAsync(Plain, "inv-1", FindTenants.OnlyThese([]), TestContext.Current.CancellationToken);

            everyone.Hits.Single(static x => x.Alias == "invoice").Rows.Select(static x => x.TenantId).Should().Equal("acme", "globex");
            onlyAcme.Hits.Single(static x => x.Alias == "invoice").Rows.Select(static x => x.TenantId).Should().Equal("acme");
            onlyAcme.TenantRestricted.Should().BeTrue();
            everyone.TenantRestricted.Should().BeFalse();
            nobody.Hits.Select(static x => x.Alias).Should().NotContain("invoice");

            (await service.StreamExistsAsync(Plain, "stream-1", TestContext.Current.CancellationToken)).Should().BeTrue();
            (await service.StreamExistsAsync(Plain with { TenantId = FisherStoreFile.Globex }, "stream-1", TestContext.Current.CancellationToken)).Should().BeTrue();
            (await service.StreamExistsAsync(Plain, "stream-2", TestContext.Current.CancellationToken)).Should().BeFalse();
        }
    }

    public sealed class Ticket
    {
        public Guid Id { get; set; }

        public string Number { get; set; } = string.Empty;

        public int Weight { get; set; }
    }

    [Fact]
    public async Task A_json_sort_keeps_its_values_type_in_the_cursor_so_a_numeric_looking_string_pages_as_a_string()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "store.db");

        static void Configure(StoreOptions options, string file)
        {
            options.Connection(UnpooledSqlite.For(file));
            options.Schema.For<Ticket>();
        }

        await using (DocumentStore store = DocumentStore.For(o => Configure(o, path)))
        {
            await store.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
            await using IDocumentSession session = store.LightweightSession();

            // Strings that parse as numbers - order numbers, zip codes - beside the integers of another property.
            session.Store(
                new Ticket { Id = Guid.NewGuid(), Number = "00123", Weight = 123 },
                new Ticket { Id = Guid.NewGuid(), Number = "42", Weight = 42 },
                new Ticket { Id = Guid.NewGuid(), Number = "7", Weight = 7 });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o => Configure(o, path)));
        using IServiceScope scope = host.CreateScope();
        IDocumentDataService service = scope.ServiceProvider.GetRequiredService<IDocumentDataService>();
        DocumentListRequest request = new() { PageSize = 1, ColumnKeys = ["json:number", "json:weight"] };

        try
        {
            List<DocumentRow> up = await AllRowsAsync(service, Plain, "ticket", request with { SortKey = "json:number", Direction = SortDirection.Ascending });
            List<DocumentRow> down = await AllRowsAsync(service, Plain, "ticket", request with { SortKey = "json:number", Direction = SortDirection.Descending });
            List<DocumentRow> byWeight = await AllRowsAsync(service, Plain, "ticket", request with { SortKey = "json:weight", Direction = SortDirection.Ascending });

            // Text order: "00123" < "42" < "7". Each page starts after the last row's value as a string, so no row repeats and none is skipped.
            up.Select(static x => x.SortValue).Should().Equal("00123", "42", "7");
            down.Select(static x => x.SortValue).Should().Equal("7", "42", "00123");

            // The integers of the other property still page as integers: 7 < 42 < 123, not text order.
            byWeight.Select(static x => x.SortValue).Should().Equal("7", "42", "123");

            DocumentPage first = await service.ListAsync(Plain, "ticket", request with { SortKey = "json:number", Direction = SortDirection.Ascending }, TestContext.Current.CancellationToken);
            first.NextCursor!.SortValue.Should().Be("t:00123", "the cursor says the value was a string");
            (await service.ListAsync(Plain, "ticket", request with { SortKey = "json:number", Cursor = new DocumentKeysetCursor("00123", first.NextCursor.LastId) }, TestContext.Current.CancellationToken))
                .Error.Should().Be(FisherWords.CursorInvalid, "a cursor with no type is refused in words");
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A temp folder the machine still holds is left for the temp cleaner.
            }
        }
    }

    // What the options declare ---------------------------------------------------------------------------------------------------------------------------------------

    public sealed class Author
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }

    public sealed class Book
    {
        public Guid Id { get; set; }

        public Guid AuthorId { get; set; }

        public string Title { get; set; } = string.Empty;
    }

    [Fact]
    public async Task The_related_documents_are_the_declared_foreign_keys_with_whether_their_target_is_there()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ds-fisher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "store.db");

        static void Configure(StoreOptions options, string file)
        {
            options.Connection(UnpooledSqlite.For(file));
            options.Schema.For<Author>();
            options.Schema.For<Book>().ForeignKey<Author>(x => x.AuthorId);
        }

        Guid known = Guid.NewGuid();
        Guid bookWithKnown = Guid.NewGuid();

        await using (DocumentStore store = DocumentStore.For(o => Configure(o, path)))
        {
            await store.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
            await using IDocumentSession session = store.LightweightSession();
            session.Store(new Author { Id = known, Name = "Le Guin" });
            session.Store(new Book { Id = bookWithKnown, AuthorId = known, Title = "Earthsea" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using ServiceProvider host = FisherHost.Build(null, services => services.AddFisher(o => Configure(o, path)));
        using IServiceScope scope = host.CreateScope();
        IDocumentDataService service = scope.ServiceProvider.GetRequiredService<IDocumentDataService>();

        try
        {
            RelatedDocuments related = await service.GetRelatedAsync(Plain, "book", bookWithKnown.ToString("D"), TestContext.Current.CancellationToken);
            RelatedDocumentLink link = related.Links.Should().ContainSingle().Subject;

            link.TargetAlias.Should().Be("author");
            link.TargetId.Should().Be(known.ToString("D"));
            link.Exists.Should().BeTrue();
            link.TargetTypeName.Should().Be("Author");
            (await service.GetRelatedAsync(Plain, "author", known.ToString("D"), TestContext.Current.CancellationToken)).Links.Should().BeEmpty();
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A temp folder the machine still holds is left for the temp cleaner; it is not what this test is about.
            }
        }
    }

    [Fact]
    public async Task A_document_a_single_stream_projection_writes_with_numeric_revisions_is_marked_as_written_by_its_projection()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();

        // The fixture's Booking is a snapshot: a projection writes it with or without numeric revisions (UI-4 D3), and the options say which it is.
        DocumentStore plain = file.Store;
        DocumentMapping booking = plain.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Booking));

        booking.UseNumericRevisions.Should().BeFalse();
        FisherCollections.IsProjectionOwned(plain, booking).Should().BeTrue();

        await using DocumentStore revised = DocumentStore.For(o =>
        {
            FisherStoreFile.Configure(o, file.FilePath, tenanted: true);
            o.Schema.For<Booking>().UseNumericRevisions();
        });

        FisherCollections.IsProjectionOwned(revised, revised.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Booking))).Should().BeTrue();
        FisherCollections.IsProjectionOwned(revised, revised.Options.Schema.AllMappings().Single(static x => x.DocumentType == typeof(Invoice))).Should().BeFalse();
    }
}
