using Fisher;
using Fisher.Storage;

using JasperFx.MultiTenancy;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;
using DataStudio.StoreKit.Services.Tenants;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The Tenants page's volume gate is asked on every call, per (store, database) and never kept longer than one call (REVIEW-4G F2), and the footer's scan is recorded under the same ledger key as the
/// volumes (nit 3). Each test names what the old behaviour would have shown.
/// </summary>
public class FisherTenantVolumesGateTests
{
    private const string Action = "Read tenant volumes";

    private static readonly FisherCapabilities Browse = new() { BrowseDatabase = true };

    private static ITenantOverviewService Service(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<ITenantOverviewService>();

    private static StudioActionLogEntry[] Entries(IServiceScope scope) =>
        [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(static x => x.Action == Action)];

    private static string Spelled(StudioActionLogEntry entry) => string.Join(" / ", entry.Scope.Label);

    [Fact]
    public async Task A_second_call_asks_the_policy_again_and_a_policy_that_changed_in_between_is_obeyed()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        bool allowed = true;
        using ServiceProvider host = FisherHost.Build(
            options =>
            {
                options.Capabilities = Browse;
                options.WriteAuthorizationPolicy = "moves";
            },
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("moves", policy => policy.RequireAssertion(_ => allowed));
                services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: true));
            });
        using IServiceScope scope = host.CreateScope();
        StudioScope store = new("default", "store.db", null);

        TenantOverview first = await Service(scope).GetAsync(store, new TenantOverviewRequest(), TestContext.Current.CancellationToken);
        allowed = false;
        TenantOverview second = await Service(scope).GetAsync(store, new TenantOverviewRequest(), TestContext.Current.CancellationToken);

        first.VolumesShown.Should().BeTrue();
        second.VolumesShown.Should().BeFalse("the write policy was asked again and now says no; a gate kept for the circuit would have shown the volumes");
        second.VolumesWithheldReason.Should().Contain("write policy");
        second.Rows.Should().OnlyContain(static x => x.Documents.Title == FisherWords.VolumesWithheldCell);
        Entries(scope).Count(static x => x.Outcome == StudioActionOutcome.Refused).Should().Be(1, "the gate audits the refusal it made");
    }

    [Fact]
    public async Task Two_stores_that_share_a_database_identity_are_each_asked_and_each_read_in_their_own_file()
    {
        await using FisherStoreFile defaultFile = await FisherStoreFile.TenantedAsync();
        await using FisherStoreFile archiveFile = await FisherStoreFile.TenantedAsync();

        // The archive's acme has one more invoice than the default store's, so the two files cannot be mistaken for each other.
        await using (IDocumentSession session = archiveFile.Store.LightweightSession(FisherStoreFile.Acme))
        {
            session.Store(new Invoice { Id = "inv-3", Total = 30 });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await defaultFile.StopStoreAsync();
        await archiveFile.StopStoreAsync();

        using ServiceProvider host = FisherHost.Build(
            options => options.Capabilities = Browse,
            services =>
            {
                services.AddFisher(o => FisherStoreFile.Configure(o, defaultFile.FilePath, tenanted: true));
                services.AddFisherStore<IArchiveStore>(o => FisherStoreFile.Configure(o, archiveFile.FilePath, tenanted: true));
            });
        using IServiceScope scope = host.CreateScope();

        // Both files are "store.db": the same database identity under two store keys.
        TenantOverview main = await Service(scope).GetAsync(new StudioScope("default", "store.db", null), new TenantOverviewRequest(), TestContext.Current.CancellationToken);
        TenantOverview archive = await Service(scope).GetAsync(new StudioScope("IArchiveStore", "store.db", null), new TenantOverviewRequest(), TestContext.Current.CancellationToken);

        main.Rows.Single(static x => x.TenantId == FisherStoreFile.Acme).Documents.Text.Should().Be("3");
        archive.Rows.Single(static x => x.TenantId == FisherStoreFile.Acme).Documents.Text.Should().Be("4", "the archive's own file was read; a gate cached by the database id alone would have read the default store's");
        Entries(scope).Where(static x => x.Outcome == StudioActionOutcome.Succeeded).Select(Spelled).Should().HaveCount(2, "one read recorded for each store");
    }

    [Fact]
    public async Task A_store_the_write_policy_refuses_is_asked_even_when_another_store_with_the_same_database_identity_was_allowed()
    {
        await using FisherStoreFile defaultFile = await FisherStoreFile.TenantedAsync();
        await using FisherStoreFile archiveFile = await FisherStoreFile.TenantedAsync();
        await defaultFile.StopStoreAsync();
        await archiveFile.StopStoreAsync();

        using ServiceProvider host = FisherHost.Build(
            options =>
            {
                options.Capabilities = Browse;
                options.WriteAuthorizationPolicy = "not-the-archive";
            },
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("not-the-archive", static policy => policy.RequireAssertion(static context => context.Resource is not FisherStoreResource { Store: "IArchiveStore" }));
                services.AddFisher(o => FisherStoreFile.Configure(o, defaultFile.FilePath, tenanted: true));
                services.AddFisherStore<IArchiveStore>(o => FisherStoreFile.Configure(o, archiveFile.FilePath, tenanted: true));
            });
        using IServiceScope scope = host.CreateScope();

        TenantOverview main = await Service(scope).GetAsync(new StudioScope("default", "store.db", null), new TenantOverviewRequest(), TestContext.Current.CancellationToken);
        TenantOverview archive = await Service(scope).GetAsync(new StudioScope("IArchiveStore", "store.db", null), new TenantOverviewRequest(), TestContext.Current.CancellationToken);

        main.VolumesShown.Should().BeTrue();
        archive.VolumesShown.Should().BeFalse("the archive's volumes were never authorized: the default store's answer is not its answer");
        archive.Rows.Should().OnlyContain(static x => x.Documents.Title == FisherWords.VolumesWithheldCell);
        StudioActionLogEntry refusal = Entries(scope).Single(static x => x.Outcome == StudioActionOutcome.Refused);
        Spelled(refusal).Should().Contain("IArchiveStore");
    }

    /// <summary>
    /// The footer of a file several tenants share (a single conjoined file here) is read under the file's own ledger key: the volumes of its tenants and its footer are recorded once, not twice.
    /// (Fisher refuses a collection with no tenant column in a file that tenants share, #257, so only a single-file store has collections to count in the footer.)
    /// </summary>
    [Fact]
    public async Task The_footer_of_a_shared_file_is_recorded_under_the_files_one_ledger_key()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = FisherHost.Build(options => options.Capabilities = Browse, services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: true)));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await Service(scope).GetAsync(new StudioScope("default", "store.db", null), new TenantOverviewRequest { Filter = "ac" }, TestContext.Current.CancellationToken);

        overview.Rows.Select(static x => x.TenantId).Should().Equal(FisherStoreFile.Acme);
        overview.Shared.Should().NotBeNull("one file holds every tenant, so what has no tenant column is shared by every one of them");
        Entries(scope).Should().ContainSingle("the file's volumes and its footer are one ledger key").Which.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        _ = await Service(scope).GetAsync(new StudioScope("default", "store.db", null), new TenantOverviewRequest { Filter = "gl" }, TestContext.Current.CancellationToken);
        Entries(scope).Should().ContainSingle("the second circuit call adds nothing");
    }

    /// <summary>
    /// UI-610 defect 2: a file that is exclusively one tenant's has no "shared by every tenant" footer, and so reads and records nothing for it: its tenant's row already counts every one of its collections.
    /// </summary>
    [Fact]
    public async Task The_footer_of_a_file_that_is_exclusively_one_tenants_is_not_read_or_recorded()
    {
        using TempFiles files = new();
        await using (DocumentStore seeding = DocumentStore.For(Configure(files)))
        {
            await seeding.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

            await using IDocumentSession session = seeding.LightweightSession("acme");
            session.Store(new Customer { Id = Guid.NewGuid(), Name = "Ada" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using ServiceProvider host = FisherHost.Build(options => options.Capabilities = Browse, services => services.AddFisher(Configure(files)));
        using IServiceScope scope = host.CreateScope();

        TenantOverview filtered = await Service(scope).GetAsync(new StudioScope("default", "acme", null), new TenantOverviewRequest { Filter = "glo" }, TestContext.Current.CancellationToken);

        filtered.Rows.Select(static x => x.TenantId).Should().Equal("globex");
        filtered.Shared.Should().BeNull("acme's file is acme's alone: its collections are not shared by every tenant");
        Entries(scope).Should().ContainSingle("only globex's volumes were read").Which.Message.Should().NotBe(FisherWords.VolumesFooterRead);
    }

    /// <summary>
    /// UI-610 follow-up (REVIEW-620-U F1): on a store of several files no one file is shared by every tenant, so there is no footer, no read and no audit entry for the scope's own file - not for a file
    /// several tenants share (Fisher refuses a collection with no tenant column there, fisher#257, so the footer could only ever find nothing), and not for a file whose tenant list is not whole (it cannot say
    /// who else is in it, so it must not call its collections shared).
    /// </summary>
    [Fact]
    public async Task A_file_several_tenants_share_has_no_footer_and_nothing_read_or_recorded_for_it()
    {
        using TempFiles files = new();
        Action<StoreOptions> configure = options =>
        {
            options.Schema.For<Customer>().MultiTenanted();
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.MultiTenantedDatabases(tenants =>
            {
                tenants.AddTenant("acme", files.ConnectionStringFor("shared.db"));
                tenants.AddTenant("globex", files.ConnectionStringFor("shared.db"));
                tenants.AddTenant("initech", files.ConnectionStringFor("initech.db"));
            });
        };

        string sharedIdentity;
        await using (DocumentStore seeding = DocumentStore.For(configure))
        {
            await seeding.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

            FisherTenancyListing listing = await new FisherTenancyReader(Microsoft.Extensions.Options.Options.Create(new FisherOptions()), Microsoft.Extensions.Logging.Abstractions.NullLogger<FisherTenancyReader>.Instance)
                .ListAsync("default", seeding, TestContext.Current.CancellationToken);
            sharedIdentity = listing.Files.Single(static x => x.TenantIds.Contains("acme")).Identity;
            listing.Files.Single(static x => x.TenantIds.Contains("acme")).TenantIds.Should().BeEquivalentTo("acme", "globex");
        }

        using ServiceProvider host = FisherHost.Build(options => options.Capabilities = Browse, services => services.AddFisher(configure));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await Service(scope).GetAsync(new StudioScope("default", sharedIdentity, null), new TenantOverviewRequest { Filter = "ini" }, TestContext.Current.CancellationToken);

        overview.Refusal.Should().Be(TenantOverviewRefusal.None, overview.Reason);
        overview.Rows.Select(static x => x.TenantId).Should().Equal("initech");
        overview.Shared.Should().BeNull("a file several tenants share holds no collection every tenant shares");
        Entries(scope).Should().ContainSingle("only initech's own file was read; the shared file the scope is on was neither opened nor audited").Which.Message.Should().NotBe(FisherWords.VolumesFooterRead);
    }

    [Fact]
    public async Task A_file_whose_tenant_list_is_not_whole_has_no_footer_and_nothing_read_or_recorded_for_it()
    {
        using TempFiles files = new();
        // A dynamic tenancy lists the files by the registered connection string, and Fisher 2.0.0 refuses non-conjoined events in a file two tenants share (fisher#257, #726, #733). So the
        // tenants are conjoined, and the listing is cut where it cannot say a file is whole: two spellings of one file are two listed files, neither of which lists who else is in it.
        Action<StoreOptions> configure = options =>
        {
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Schema.For<Customer>().MultiTenanted();
            options.MultiTenantedDatabasesFrom(new InMemoryTenantSource()
                .Add(JasperFx.StorageConstants.DefaultTenantId, files.ConnectionStringFor("default.db"))
                .Add("acme", files.ConnectionStringFor("one.db"))
                .Add("globex", "Data Source=" + Path.Combine(files.Path, ".", "one.db"))
                .Add("initech", files.ConnectionStringFor("initech.db")));
        };

        await using (DocumentStore seeding = DocumentStore.For(configure))
        {
            await seeding.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);
        }

        using ServiceProvider host = FisherHost.Build(options => options.Capabilities = Browse, services => services.AddFisher(configure));
        using IServiceScope scope = host.CreateScope();

        TenantOverview overview = await Service(scope).GetAsync(new StudioScope("default", "acme", null), new TenantOverviewRequest { Filter = "ini" }, TestContext.Current.CancellationToken);

        overview.Rows.Select(static x => x.TenantId).Should().Equal("initech");
        overview.Shared.Should().BeNull("its list is not whole, so its collections are not called shared by every tenant");
        Entries(scope).Should().ContainSingle("only initech's file was read").Which.Message.Should().NotBe(FisherWords.VolumesFooterRead);

        // The list that is not whole is what keeps acme's file from being called acme's own: it lists acme alone, as far as it goes.
        using IServiceScope second = host.CreateScope();
        TenantOverview acme = await Service(second).GetAsync(new StudioScope("default", "acme", null), new TenantOverviewRequest { Filter = "acme" }, TestContext.Current.CancellationToken);

        acme.Rows.Single(static x => x.TenantId == "acme").Placement.Should().Be(TenantPlacement.Shard, "a file whose tenant list is not whole is not said to be one tenant's own");
    }

    private static Action<StoreOptions> Configure(TempFiles files) =>
        options =>
        {
            options.Schema.For<Customer>();
            options.MultiTenantedDatabases(tenants =>
            {
                tenants.AddTenant("acme", files.ConnectionStringFor("acme.db"));
                tenants.AddTenant("globex", files.ConnectionStringFor("globex.db"));
            });
        };
}
