using Bunit;

using Fisher;
using Fisher.Projections.Flattened;

using JasperFx.Events;
using JasperFx.Events.Projections;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Database;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>The marker interface of a store whose options cannot be built.</summary>
public interface IBrokenStore : global::Fisher.IDocumentStore;

/// <summary>The marker interface of a second store in the repository's own sample shape: another file, the default prefix.</summary>
public interface IAuditLikeStore : global::Fisher.IDocumentStore;

/// <summary>A projection's flat table in a second store that shares a file: its name is the store's schema name and this.</summary>
public sealed class ArchiveTotalsProjection : FlatTableProjection
{
    public const string TableName = "archive_totals";

    public ArchiveTotalsProjection() : base(TableName)
    {
        Table.AddColumn("id", "TEXT").AsPrimaryKey();
        Table.AddColumn("customer", "TEXT");

        Project<OrderPlaced>(map => map.Map(x => x.Customer, "customer"));
    }
}

/// <summary>
/// Whose each table of a file is, judged by the store the browsed file belongs to (REVIEW-4CE's E1 to E3): two stores with one prefix in two files, one that shares a file under another prefix,
/// a store that will not build, and the rows tab over a store's table, a flat table and an application's.
/// </summary>
public sealed class FisherStoreOwnershipTests
{
    private static readonly CancellationToken Token = Xunit.TestContext.Current.CancellationToken;

    private const string Audit = nameof(IAuditLikeStore);

    private static ServiceProvider BuildHost(Action<IServiceCollection> register) =>
        FisherHost.Build(options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true }, register);

    /// <summary>A scope on the one database of the store registered <paramref name="index" />th.</summary>
    private static async Task<(StudioScope Scope, ResolvedSource Resolved)> ScopeOfAsync(IServiceProvider provider, int index)
    {
        IStudioSourceProvider sources = provider.GetRequiredService<IStudioSourceProvider>();
        StudioSourceRegistration registration = sources.Registrations()[index];
        sources.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
        IStudioDatabase database = (await source!.DatabasesAsync(Token))[0];
        StudioScope scope = new(registration.Key, database.Identity, null);

        return (scope, new ResolvedSource(scope, registration, database));
    }

    // ---- E1: two stores with one prefix, in two files (the repository's sample: primary and Audit) ----

    [Fact]
    public async Task Another_store_with_the_same_prefix_in_another_file_decides_nothing_about_this_file()
    {
        await using ClassifiedFisherFile primary = await ClassifiedFisherFile.CreateAsync();
        await using ClassifiedFisherFile audit = await ClassifiedFisherFile.CreateAsync(leftOver: true);

        // The primary store still has the type the Audit file's store has let go of: the case where a name that belongs to the Audit file would be somebody else's.
        using ServiceProvider host = BuildHost(services =>
        {
            services.AddFisher(o => ClassifiedFisherFile.Configure(o, primary.FilePath, null, withGhost: true));
            services.AddFisherStore<IAuditLikeStore>(o => ClassifiedFisherFile.Configure(o, audit.FilePath, null, withGhost: false));
        });
        using IServiceScope scope = host.CreateScope();
        IDatabaseObjectService objects = scope.ServiceProvider.GetRequiredService<IDatabaseObjectService>();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        IDatabaseDeclarationsSource declarations = scope.ServiceProvider.GetRequiredService<IDatabaseDeclarationsSource>();
        (StudioScope auditScope, ResolvedSource auditResolved) = await ScopeOfAsync(scope.ServiceProvider, 1);
        (StudioScope primaryScope, ResolvedSource primaryResolved) = await ScopeOfAsync(scope.ServiceProvider, 0);

        // Each file is classified by the store it belongs to and by that store alone.
        DatabaseDeclarations auditRead = declarations.Read(auditResolved);
        auditRead.Succeeded.Should().BeTrue(auditRead.Failure);
        auditRead.Classifier!.Stores.Select(static x => x.StoreKey).Should().Equal([Audit]);
        declarations.Read(primaryResolved).Classifier!.Stores.Select(static x => x.StoreKey).Should().Equal(["default"]);
        (await declarations.OtherSourcesAsync(auditResolved, auditRead.Classifier!, capabilityEnabled: true, Token)).Should().BeEmpty();

        // Its own event store is its own, owned and linked to its own pages - not another store's with the key blanked.
        foreach (string name in new[] { "fi_events", "fi_streams" })
        {
            DatabaseObjectDetail events = await objects.GetObjectAsync(auditScope, "main", name, Token);

            events.Found.Should().BeTrue(name + ": " + events.Reason);
            events.Relation!.Ownership.Owner.Should().Be(DatabaseObjectOwner.StoreEventStore, name);
            events.Relation.Ownership.StoreKey.Should().Be(Audit, name);
            events.Relation.Rows.Refusal.Should().Be(DatabaseRefusal.StoreOwned, name);
        }

        DatabaseObjectDetail documents = await objects.GetObjectAsync(auditScope, "main", "fi_doc_customer", Token);
        documents.Relation!.Ownership.Owner.Should().Be(DatabaseObjectOwner.StoreDocument);
        documents.Relation.Ownership.StoreKey.Should().Be(Audit);

        // A table that no store of this file declares any more is left over, though the other store's configuration still has it.
        DatabaseObjectDetail ghost = await objects.GetObjectAsync(auditScope, "main", "fi_doc_ghost", Token);
        ghost.Found.Should().BeTrue(ghost.Reason);
        ghost.Relation!.Ownership.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure);
        ghost.Relation.Ownership.RecognisedAs.Should().Be(FisherWords.LeftOverByRemovedType);

        // Its flat table is its own and browsable, and an application table is the application's: no refusal that names a policy nobody asked.
        foreach (string name in new[] { "quest_metrics", ClassifiedFisherFile.ApplicationTable })
        {
            DatabaseObjectDetail table = await objects.GetObjectAsync(auditScope, "main", name, Token);

            table.Found.Should().BeTrue(name + ": " + table.Reason);
            table.Relation!.Rows.Allowed.Should().BeTrue(name + ": " + table.Relation.Rows.Reason);
            (await rows.ListRowsAsync(auditScope, "main", name, new TableRowRequest(), Token)).State.Should().Be(TableRowPageState.Loaded, name);
        }

        // And the primary's own file is the primary's: the Audit store never reaches it.
        (await objects.GetObjectAsync(primaryScope, "main", "fi_events", Token)).Relation!.Ownership.StoreKey.Should().Be("default");
    }

    // ---- E1 and E2: another store, another prefix, one file ----

    [Fact]
    public async Task A_store_that_shares_the_file_under_another_prefix_owns_its_tables_and_the_refusal_says_whose_they_are()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();

        // The second store makes its own tables in the same file, under its own schema name.
        await using (DocumentStore archive = DocumentStore.For(ConfigureArchive(file.FilePath)))
        {
            await archive.ApplyAllConfiguredChangesToDatabaseAsync(Token);
        }

        using ServiceProvider host = BuildHost(services =>
        {
            services.AddFisher(o => ClassifiedFisherFile.Configure(o, file.FilePath, null, withGhost: false));
            services.AddFisherStore<IArchiveStore>(ConfigureArchive(file.FilePath));
        });
        using IServiceScope scope = host.CreateScope();
        IDatabaseObjectService objects = scope.ServiceProvider.GetRequiredService<IDatabaseObjectService>();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        (StudioScope defaultScope, _) = await ScopeOfAsync(scope.ServiceProvider, 0);

        file.Objects().Select(static x => x.Name).Should().Contain(["reports_fi_doc_part", "reports_archive_totals", "reports_fi_events"], "the second store really made its tables here");

        (string Name, DatabaseObjectOwner Owner)[] others =
        [
            ("reports_fi_doc_part", DatabaseObjectOwner.StoreDocument),
            ("reports_fi_events", DatabaseObjectOwner.StoreEventStore),
            ("reports_archive_totals", DatabaseObjectOwner.StoreProjectionOrExtended),
        ];

        foreach ((string name, DatabaseObjectOwner owner) in others)
        {
            DatabaseObjectDetail detail = await objects.GetObjectAsync(defaultScope, "main", name, Token);

            detail.Found.Should().BeTrue(name + ": " + detail.Reason);
            detail.Relation!.Ownership.Owner.Should().Be(owner, name);
            detail.Relation.Ownership.StoreKey.Should().BeNull(name + ": another store's key is not shown");
            detail.Relation.Rows.Allowed.Should().BeFalse(name);

            TableRowPage page = await rows.ListRowsAsync(defaultScope, "main", name, new TableRowRequest(), Token);
            page.State.Should().Be(TableRowPageState.Refused, name);
            page.Rows.Should().BeEmpty(name);
        }

        // The flat table says whose it is, in a sentence of its own: the application never asked a policy.
        DatabaseObjectDetail flat = await objects.GetObjectAsync(defaultScope, "main", "reports_archive_totals", Token);
        flat.Relation!.Rows.Reason.Should().Be(FisherWords.OtherStoreTable);
        flat.Relation.Rows.Reason.Should().NotContain("policy").And.NotContain("account");
        (await rows.ListRowsAsync(defaultScope, "main", "reports_archive_totals", new TableRowRequest(), Token)).Reason.Should().Be(FisherWords.OtherStoreTable);

        // Its own tables are not touched by any of this.
        (await objects.GetObjectAsync(defaultScope, "main", "fi_doc_customer", Token)).Relation!.Ownership.StoreKey.Should().Be("default");
        (await rows.ListRowsAsync(defaultScope, "main", file.FlatTable, new TableRowRequest(), Token)).State.Should().Be(TableRowPageState.Loaded);
    }

    internal static Action<StoreOptions> ConfigureArchive(string path) =>
        options =>
        {
            options.Connection(UnpooledSqlite.For(path));
            options.DatabaseSchemaName = "reports";
            options.Schema.For<Part>();
            options.Events.StreamIdentity = StreamIdentity.AsString;
            options.Projections.Add(new ArchiveTotalsProjection(), ProjectionLifecycle.Async);
        };

    // ---- E3: a store that will not build ----

    [Fact]
    public async Task A_store_that_will_not_build_closes_its_own_files_and_no_other_stores()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        using ServiceProvider host = BuildHost(services =>
        {
            services.AddFisher(o => ClassifiedFisherFile.Configure(o, file.FilePath, null, withGhost: false));
            services.AddFisherStore<IBrokenStore>(_ => throw new InvalidOperationException("Data Source=secret.db;Password=hunter2"));
        });
        using IServiceScope scope = host.CreateScope();
        IDatabaseDeclarationsSource declarations = scope.ServiceProvider.GetRequiredService<IDatabaseDeclarationsSource>();
        IDatabaseObjectService objects = scope.ServiceProvider.GetRequiredService<IDatabaseObjectService>();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        IStudioSourceProvider sources = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        (StudioScope defaultScope, ResolvedSource defaultResolved) = await ScopeOfAsync(scope.ServiceProvider, 0);

        // The healthy store's browser still works: it is classified, and its application's table is read.
        DatabaseDeclarations healthy = declarations.Read(defaultResolved);
        healthy.Succeeded.Should().BeTrue(healthy.Failure);
        healthy.Classifier!.Stores.Select(static x => x.StoreKey).Should().Equal(["default"], "a store that will not build is not consulted for a file it may not even have");
        (await objects.GetObjectAsync(defaultScope, "main", "fi_doc_customer", Token)).Relation!.Rows.Refusal.Should().Be(DatabaseRefusal.StoreOwned);
        (await rows.ListRowsAsync(defaultScope, "main", ClassifiedFisherFile.ApplicationTable, new TableRowRequest(), Token)).State.Should().Be(TableRowPageState.Loaded);

        // The broken store's own files say why, with the exception's type and never its words, and classify nothing.
        StudioSourceRegistration broken = sources.Registrations().Single(static x => x.Key == nameof(IBrokenStore));
        DatabaseDeclarations failed = declarations.Read(new ResolvedSource(new StudioScope(broken.Key, defaultResolved.Target.Identity, null), broken, defaultResolved.Target));

        failed.Succeeded.Should().BeFalse();
        failed.Classifier.Should().BeNull("nothing is classified rather than guessed");
        failed.Failure.Should().Contain(nameof(IBrokenStore)).And.Contain(nameof(InvalidOperationException));
        failed.Failure.Should().NotContain("secret").And.NotContain("hunter2");
    }

    // ---- E3: the Rows tab ----

    [Fact]
    public async Task The_rows_tab_refuses_a_store_table_and_reads_a_flat_table_and_an_application_table()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        await using FisherComponentContext context = await new FisherComponentContext(
            options => ClassifiedFisherFile.Configure(options, file.FilePath, null, withGhost: false),
            fisher => fisher.Capabilities = new FisherCapabilities { BrowseDatabase = true }).ReadyAsync();

        IRenderedComponent<TableRowsTab> store = RenderRows(context, "fi_doc_customer");
        store.WaitForAssertion(() => store.Find(".ms-row-tab").GetAttribute("data-state").Should().Be("refused"), TimeSpan.FromSeconds(15));
        store.Find(".ms-row-state-refused").TextContent.Should().Contain("rows are read where");
        store.FindAll("table tbody tr").Should().BeEmpty("a store's own table is never read raw");

        foreach (string name in new[] { "quest_metrics", ClassifiedFisherFile.ApplicationTable })
        {
            IRenderedComponent<TableRowsTab> table = RenderRows(context, name);
            table.WaitForAssertion(() => table.Find(".ms-row-tab").GetAttribute("data-state").Should().Be("loaded"), TimeSpan.FromSeconds(15));
            table.FindAll(".ms-row-state-refused").Should().BeEmpty(name);
        }

        IRenderedComponent<TableRowsTab> application = RenderRows(context, ClassifiedFisherFile.ApplicationTable);
        application.WaitForAssertion(() => application.Markup.Should().Contain("hello"), TimeSpan.FromSeconds(15));
    }

    private static IRenderedComponent<TableRowsTab> RenderRows(FisherComponentContext context, string table)
    {
        context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .NavigateTo("fisher/database/object?schema=main&name=" + table + "&tab=rows");

        return context.Render<TableRowsTab>(parameters => parameters.Add(static x => x.Schema, "main").Add(x => x.Name, table));
    }

    // ---- E5 and E6: a leftover of any kind, and a registry kept under a schema name of its own ----

    [Fact]
    public async Task Any_undeclared_table_with_a_stores_prefix_is_left_over_and_the_tenant_registry_is_not()
    {
        await using ClassifiedFisherFile file = await ClassifiedFisherFile.CreateAsync();
        FisherStoreShape shape = FisherStoreShapeReader.Read(file.Store);
        FisherObjectClassifier classifier = new([new StoreDeclarations("default", shape.Declarations)], [shape.Prefix]);

        foreach (string name in new[] { "fi_doc_ghost", "fi_event_tag_removed", "fi_natural_key_gone", "fi_somewhere_new" })
        {
            DatabaseObjectOwnership owner = classifier.ClassifyRelation("main", name)!;

            owner.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure, name);
            owner.RecognisedAs.Should().Be(FisherWords.LeftOverByRemovedType, name);
        }

        // What the store declares is not left over, and a registry's table carries the prefix without being a remainder of anything.
        classifier.ClassifyRelation("main", "fi_events")!.RecognisedAs.Should().BeNull();
        classifier.ClassifyRelation("main", "fi_tenants")!.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure);
        classifier.ClassifyRelation("main", "fi_tenants")!.RecognisedAs.Should().BeNull();
    }

    [Fact]
    public async Task A_tenant_registry_under_a_schema_name_of_its_own_is_the_stores_bookkeeping_and_never_read_raw()
    {
        using TempFiles files = new();
        await using DocumentStore store = DocumentStore.For(options => options.MultiTenantedDatabasesInRegistry(x =>
        {
            x.ConnectionString = files.ConnectionStringFor("registry.db");
            x.SeedDatabases.RegisterDefault(files.ConnectionStringFor("default.db"));
            x.SchemaName = "tenantsx";
        }));

        FisherStoreShape shape = FisherStoreShapeReader.Read(store);
        FisherObjectClassifier classifier = new([new StoreDeclarations("default", shape.Declarations)], [shape.Prefix]);

        shape.Declarations.Objects.Values.Select(static x => x.Name).Should().Contain("tenantsx_fi_tenants");
        DatabaseObjectOwnership registry = classifier.ClassifyRelation("main", "tenantsx_fi_tenants")!;
        registry.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure, "it holds connection strings and carries no store's prefix");
        registry.RecognisedAs.Should().BeNull();
        classifier.ClassifyRelation("main", "an_application_table")!.Owner.Should().Be(DatabaseObjectOwner.Other);
    }
}
