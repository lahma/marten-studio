using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Relationships;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Database;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The Fisher module's seams of the database kit in a host that registered it over a real Fisher file: the declarations source answers instead of the SQLite module's, the browser refuses the
/// store's own tables' rows (D27) and reads a flat table's and the application's, and Relationships draws the document types with the keys the configuration declares - all without a file being made,
/// migrated or written to.
/// </summary>
public sealed class FisherDatabaseSeamsTests
{
    private static readonly CancellationToken Token = TestContext.Current.CancellationToken;

    private static ServiceProvider Host(ClassifiedFisherFile file) =>
        FisherHost.Build(
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true },
            services => services.AddFisher(o => ClassifiedFisherFile.Configure(o, file.FilePath, file.SchemaName, withGhost: false)));

    private static StudioScope Scope => new("default", "store.db", null);

    private static ResolvedSource ResolvedOf(IServiceProvider provider)
    {
        IStudioSourceProvider sources = provider.GetRequiredService<IStudioSourceProvider>();
        sources.TryResolve(sources.Registrations().Single(), out IStudioSource? source).IsAvailable.Should().BeTrue();
        IStudioDatabase database = source!.DatabasesAsync(Token).AsTask().GetAwaiter().GetResult().Single();

        return new ResolvedSource(Scope, sources.Registrations().Single(), database);
    }

    [Fact]
    public async Task The_module_registers_its_own_seams_in_place_of_the_SQLite_modules()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();

        scope.ServiceProvider.GetRequiredService<IDatabaseDeclarationsSource>().Should().BeOfType<FisherDatabaseDeclarationsSource>();
        scope.ServiceProvider.GetRequiredService<IRelationshipNodeSource>().Should().BeOfType<FisherRelationshipNodeSource>();
        host.GetRequiredService<IRelationshipGraphRules>().Should().BeOfType<FisherRelationshipGraphRules>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("app")]
    public async Task The_declarations_source_classifies_from_the_stores_options_and_leaves_the_file_alone(string? schema)
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync(schema, leftOver: true);
        long size = new FileInfo(file.FilePath).Length;
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        IDatabaseDeclarationsSource source = scope.ServiceProvider.GetRequiredService<IDatabaseDeclarationsSource>();
        ResolvedSource resolved = ResolvedOf(scope.ServiceProvider);

        DatabaseDeclarations read = source.Read(resolved);

        read.Succeeded.Should().BeTrue(read.Failure);
        read.StoreSchemas.Should().Equal("main");
        IDatabaseObjectClassifier classifier = read.Classifier!;
        classifier.ClassifyRelation("main", file.Prefix + "doc_customer")!.Owner.Should().Be(DatabaseObjectOwner.StoreDocument);
        classifier.ClassifyRelation("main", file.FlatTable)!.Owner.Should().Be(DatabaseObjectOwner.StoreProjectionOrExtended);
        classifier.ClassifyRelation("main", file.Prefix + "doc_ghost")!.RecognisedAs.Should().Be(FisherWords.LeftOverByRemovedType);
        classifier.ClassifyRelation("main", ClassifiedFisherFile.ApplicationTable)!.Owner.Should().Be(DatabaseObjectOwner.Other);

        // Both reads, and the uncached one, answer the same.
        source.Read(resolved).Should().BeSameAs(read, "it is remembered while no store has learned a document type");
        source.ReadUncached(resolved).StoreSchemas.Should().Equal(read.StoreSchemas);

        IStudioSourceProvider sources = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        sources.TryResolve(sources.Registrations().Single(), out IStudioSource? studioSource);
        source.Read(studioSource!).StoreSchemas.Should().Equal(read.StoreSchemas);

        (await source.OtherSourcesAsync(resolved, read.Classifier!, capabilityEnabled: true, Token)).Should().BeEmpty("one store is the only store");

        new FileInfo(file.FilePath).Length.Should().Be(size);
        Directory.EnumerateFiles(file.Folder).Select(static x => Path.GetFileName(x)!).Should().OnlyContain(static x => x.StartsWith("store.db", StringComparison.Ordinal), "nothing but the file and its own sidecars");
    }

    [Fact]
    public async Task Another_stores_tables_in_the_same_file_are_its_own_and_never_shown_by_key_or_read()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        using ServiceProvider host = FisherHost.Build(
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true },
            services =>
            {
                services.AddFisher(o => ClassifiedFisherFile.Configure(o, file.FilePath, null, withGhost: false));
                services.AddFisherStore<IArchiveStore>(o =>
                {
                    o.Connection(file.ConnectionString);
                    o.DatabaseSchemaName = "reports";
                    o.Schema.For<DataStudio.Fisher.Tests.Sql.Part>();
                });
            });
        using IServiceScope scope = host.CreateScope();
        IDatabaseDeclarationsSource source = scope.ServiceProvider.GetRequiredService<IDatabaseDeclarationsSource>();
        IStudioSourceProvider sources = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        StudioSourceRegistration first = sources.Registrations()[0];
        sources.TryResolve(first, out IStudioSource? studioSource).IsAvailable.Should().BeTrue();
        IStudioDatabase database = (await studioSource!.DatabasesAsync(Token))[0];
        ResolvedSource resolved = new(new StudioScope(first.Key, database.Identity, null), first, database);

        DatabaseDeclarations read = source.Read(resolved);

        read.Succeeded.Should().BeTrue(read.Failure);
        IReadOnlyDictionary<string, DatabaseStoreAccess> others = await source.OtherSourcesAsync(resolved, read.Classifier!, capabilityEnabled: true, Token);
        others.Keys.Should().Equal("IArchiveStore");
        others["IArchiveStore"].IdentityVisible.Should().BeFalse("another store's key is not shown without a policy that says it may be");
        others["IArchiveStore"].Rows.Allowed.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("app")]
    public async Task The_rows_of_the_stores_own_tables_are_never_read_raw_and_those_of_a_flat_table_and_the_application_are(string? schema)
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync(schema, leftOver: true);
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        IDatabaseObjectService objects = scope.ServiceProvider.GetRequiredService<IDatabaseObjectService>();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        string p = file.Prefix;

        (string Name, DatabaseObjectOwner Owner)[] refused =
        [
            (p + "doc_customer", DatabaseObjectOwner.StoreDocument),
            (p + "events", DatabaseObjectOwner.StoreEventStore),
            (p + "streams", DatabaseObjectOwner.StoreEventStore),
            (p + "event_progression", DatabaseObjectOwner.StoreInfrastructure),
            (p + "hilo", DatabaseObjectOwner.StoreInfrastructure),
            (p + "fts_article_data", DatabaseObjectOwner.StoreInfrastructure),
            (p + "fts_article_src", DatabaseObjectOwner.StoreInfrastructure),
            (p + "doc_ghost", DatabaseObjectOwner.StoreInfrastructure),
        ];

        foreach ((string name, DatabaseObjectOwner owner) in refused)
        {
            DatabaseObjectDetail detail = await objects.GetObjectAsync(Scope, "main", name, Token);

            detail.Found.Should().BeTrue(name + ": " + detail.Reason);
            detail.Relation!.Ownership.Owner.Should().Be(owner, name);
            detail.Relation.Rows.Allowed.Should().BeFalse(name);
            detail.Relation.Rows.Refusal.Should().Be(DatabaseRefusal.StoreOwned, name);

            TableRowPage page = await rows.ListRowsAsync(Scope, "main", name, new TableRowRequest(), Token);
            page.State.Should().Be(TableRowPageState.Refused, name);
            page.Refusal.Should().Be(DatabaseRefusal.StoreOwned, name);
            page.Rows.Should().BeEmpty(name);
        }

        // The structure is shown all the same: the columns of the store's own table.
        (await objects.GetObjectAsync(Scope, "main", p + "doc_customer", Token)).Columns.Select(static x => x.Name).Should().Contain(["id", "data"]);

        foreach ((string name, DatabaseObjectOwner owner) in new[] { (file.FlatTable, DatabaseObjectOwner.StoreProjectionOrExtended), (ClassifiedFisherFile.ApplicationTable, DatabaseObjectOwner.Other) })
        {
            DatabaseObjectDetail detail = await objects.GetObjectAsync(Scope, "main", name, Token);

            detail.Found.Should().BeTrue(name + ": " + detail.Reason);
            detail.Relation!.Ownership.Owner.Should().Be(owner, name);
            detail.Relation.Rows.Allowed.Should().BeTrue(name + ": " + detail.Relation.Rows.Reason);

            TableRowPage page = await rows.ListRowsAsync(Scope, "main", name, new TableRowRequest(), Token);
            page.State.Should().Be(TableRowPageState.Loaded, name + ": " + page.Reason);
        }

        (await rows.ListRowsAsync(Scope, "main", ClassifiedFisherFile.ApplicationTable, new TableRowRequest(), Token)).Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task Without_the_capability_no_table_of_the_file_has_its_rows_read()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        using ServiceProvider host = FisherHost.Build(
            register: services => services.AddFisher(o => ClassifiedFisherFile.Configure(o, file.FilePath, null, withGhost: false)));
        using IServiceScope scope = host.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();

        (await rows.ListRowsAsync(Scope, "main", ClassifiedFisherFile.ApplicationTable, new TableRowRequest(), Token)).Refusal.Should().Be(DatabaseRefusal.CapabilityOff);

        TableRowPage store = await rows.ListRowsAsync(Scope, "main", "fi_doc_customer", new TableRowRequest(), Token);
        store.State.Should().Be(TableRowPageState.Refused);
        store.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task Relationships_draws_the_document_types_and_the_keys_the_configuration_declares()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        IRelationshipDataService relationships = scope.ServiceProvider.GetRequiredService<IRelationshipDataService>();

        RelationshipGraph graph = await relationships.GetGraphAsync(Scope, Token);

        graph.Error.Should().BeNull();
        graph.Nodes.Select(static x => x.Alias).Should().Equal("animal", "article", "booking", "counter", "customer", "shipment");
        graph.Nodes.Single(static x => x.Alias == "customer").DisplayName.Should().Be("Customer");
        graph.Nodes.Single(static x => x.Alias == "customer").Table.Should().Be("fi_doc_customer");
        graph.Nodes.Single(static x => x.Alias == "animal").IsHierarchyRoot.Should().BeTrue();
        graph.Nodes.Single(static x => x.Alias == "customer").IsHierarchyRoot.Should().BeFalse();

        RelationshipEdge edge = graph.Edges.Should().ContainSingle(static x => x.FromAlias == "shipment" && x.ToAlias == "customer").Subject;
        edge.Declared.Should().BeTrue();
        edge.Physical.Should().BeTrue("the configuration's key is in the file Fisher made");
        edge.Column.Should().Be("customer_id");

        // The flat table is a table of the application's picture, badged as the store's; the bookkeeping and the full-text objects are not drawn at all.
        graph.Tables.Select(static x => x.Name).Should().Contain(["quest_metrics", ClassifiedFisherFile.ApplicationTable]);
        graph.Tables.Single(static x => x.Name == "quest_metrics").Owner.Should().Be(DatabaseObjectOwner.StoreProjectionOrExtended);
        graph.Tables.Select(static x => x.Name).Should().NotContain(static x => x.StartsWith("fi_", StringComparison.Ordinal));
        graph.Edges.Should().OnlyContain(static x => x.FromAlias != "fi_event_tag_basket" && x.ToAlias != "fi_events");
        graph.Unmatched.Should().BeEmpty();
    }

    [Fact]
    public async Task The_nodes_carry_sqlite_stat1s_estimate_and_say_unknown_before_ANALYZE()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        using ServiceProvider host = Host(file);
        using IServiceScope scope = host.CreateScope();
        IRelationshipNodeSource nodes = scope.ServiceProvider.GetRequiredService<IRelationshipNodeSource>();
        ResolvedSource resolved = ResolvedOf(scope.ServiceProvider);

        RelationshipNodeSet before = await nodes.NodesAsync(resolved, Token);
        before.Nodes.Single(static x => x.Alias == "customer").Count.IsUnknown.Should().BeTrue("ANALYZE has never run: unknown, never zero");
        before.HiddenTables.Should().BeEmpty();
        before.OwnSchemas.Should().Equal("main");

        await using (DataStudio.Fisher.Tests.Sql.SqliteConnectionScope writer = new(file.ConnectionString))
        {
            writer.Execute("ANALYZE");
        }

        RelationshipNodeSet after = await nodes.NodesAsync(resolved, Token);
        DocumentCount customers = after.Nodes.Single(static x => x.Alias == "customer").Count;
        customers.IsUnavailable.Should().BeFalse();
        customers.IsEstimate.Should().BeTrue();
        customers.Value.Should().Be(1);

        (await nodes.GetReferencedByAsync(Scope, "customer", "x", Token)).Should().BeSameAs(ReferencedBy.None);
    }

    [Fact]
    public async Task The_declared_keys_name_the_target_node_and_the_tag_tables_key_to_the_events_table_is_in_the_shape_and_not_in_the_graph()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync("app");
        FisherStoreShape shape = FisherStoreShapeReader.Read(file.Store);

        RelationshipDeclaredKey key = FisherRelationshipNodeSource.DeclaredKeysOf(shape).Should().ContainSingle().Subject;
        key.FromAlias.Should().Be("shipment");
        key.ToAlias.Should().Be("customer");
        key.Columns.Should().Equal("customer_id");
        key.LinkedTable.Should().Be("app_fi_doc_customer");

        shape.Tables.Single(static x => x.Name == "app_fi_event_tag_basket").Table.ForeignKeys.Should().ContainSingle(static x => x.LinkedTable!.Name == "app_fi_events");
    }
}
