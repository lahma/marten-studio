using Fisher;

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
        Entries(scope).Count(static x => !x.Succeeded).Should().Be(1, "the gate audits the refusal it made");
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
        Entries(scope).Where(static x => x.Succeeded).Select(Spelled).Should().HaveCount(2, "one read recorded for each store");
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
        StudioActionLogEntry refusal = Entries(scope).Single(static x => !x.Succeeded);
        Spelled(refusal).Should().Contain("IArchiveStore");
    }

    [Fact]
    public async Task The_footer_of_a_file_that_is_not_on_the_shown_page_is_recorded_once_and_one_that_is_is_not_recorded_twice()
    {
        using TempFiles files = new();
        await using (DocumentStore seeding = DocumentStore.For(Configure(files)))
        {
            await seeding.ApplyAllConfiguredChangesToDatabaseAsync(TestContext.Current.CancellationToken);

            await using IDocumentSession session = seeding.LightweightSession("acme");
            session.Store(new Customer { Id = Guid.NewGuid(), Name = "Ada" });
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using ServiceProvider host = FisherHost.Build(options => options.Capabilities = Browse, services => services.AddFisher(Configure(files)));
        using IServiceScope scope = host.CreateScope();

        // The scope is on acme's file, and the page shows only globex's tenant.
        TenantOverview filtered = await Service(scope).GetAsync(new StudioScope("default", "acme", null), new TenantOverviewRequest { Filter = "glo" }, TestContext.Current.CancellationToken);

        filtered.Rows.Select(static x => x.TenantId).Should().Equal("globex");
        filtered.Shared.Should().NotBeNull();
        filtered.Shared!.Documents.Text.Should().Be("1");
        StudioActionLogEntry[] entries = Entries(scope);
        entries.Should().HaveCount(2, "globex's volumes, and acme's footer, which has no tenant on the page and was read all the same");
        entries.Should().ContainSingle(static x => x.Message == FisherWords.VolumesFooterRead).Which.Succeeded.Should().BeTrue();

        // Now acme's tenant is on the page: its volumes and its footer are one ledger key, so the second circuit call and the footer add nothing.
        _ = await Service(scope).GetAsync(new StudioScope("default", "acme", null), new TenantOverviewRequest { Filter = "ac" }, TestContext.Current.CancellationToken);
        Entries(scope).Should().HaveCount(2, "acme's key was recorded by the footer already, whichever read came first");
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
