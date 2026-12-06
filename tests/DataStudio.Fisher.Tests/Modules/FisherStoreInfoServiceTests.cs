using Fisher;

using JasperFx.Events.Daemon;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>The store card of the Overview and Stores pages over real Fisher files: the files, the tenancy in words, the version, and nothing that provisions.</summary>
public class FisherStoreInfoServiceTests
{
    private static ServiceProvider Host(string file, bool tenanted, Action<FisherOptions>? options = null, Action<StoreOptions>? store = null, Action<IServiceCollection>? register = null) =>
        FisherHost.Build(options, services =>
        {
            register?.Invoke(services);
            services.AddFisher(o =>
            {
                FisherStoreFile.Configure(o, file, tenanted);
                store?.Invoke(o);
            });
        });

    private static async Task<StoreOverview> OverviewAsync(ServiceProvider host)
    {
        using IServiceScope scope = host.CreateScope();
        StudioOverview overview = await scope.ServiceProvider.GetRequiredService<IStoreInfoService>().GetOverviewAsync(cancellationToken: TestContext.Current.CancellationToken);

        return overview.Stores.Should().ContainSingle().Subject;
    }

    [Fact]
    public async Task A_plain_store_is_one_file_named_by_its_file_name_with_the_library_version_and_the_options_facts()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: false);
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        StoreOverview store = await OverviewAsync(host);

        store.Key.Should().Be("default");
        store.IsAvailable.Should().BeTrue();
        store.Cardinality.Should().Be(JasperFx.Descriptors.DatabaseCardinality.Single);
        store.DocumentTypeCount.Should().Be(4, "customers, parts, animals and counters");
        store.Tenancy.Should().Be(new StoreTenancy(StoreTenancyKind.Single, FisherWords.TenancySingle));
        store.ConjoinedDocumentTypes.Should().Be(0);
        store.Events.Should().NotBeNull();
        store.Events!.StreamIdentity.Should().Be("AsGuid");
        store.Events.AppendMode.Should().Be(FisherWords.AppendModeValue);
        store.Events.KnownEventTypeCount.Should().BeGreaterThan(0);
        store.ServerVersion.Should().MatchRegex(@"^\d+\.\d+\.\d+");
        store.Daemon.Kind.Should().Be(StoreDaemonHostingKind.NotHostedHere);

        DatabaseOverview database = store.Databases.Should().ContainSingle().Subject;
        database.Identity.Should().Be("store.db");
        database.Name.Should().Be("store.db");
        database.Error.Should().BeNull();
        database.Remark.Should().BeNull("a file that exists has nothing to say beside its name (UI-5 N3)");

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task No_value_of_the_card_carries_a_path_or_a_connection_string()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: false);

        StoreOverview store = await OverviewAsync(host);
        string rendered = System.Text.Json.JsonSerializer.Serialize(store);

        rendered.Should().NotContain(file.FilePath).And.NotContain(file.Folder).And.NotContain("Data Source", "a connection string is a secret");
        store.Databases.Single().Server.Should().BeNull("a file is on no server: its folder is not drawn as one");
    }

    [Fact]
    public async Task A_conjoined_store_is_tenants_in_shared_tables_and_counts_its_conjoined_collections()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: true);

        StoreOverview store = await OverviewAsync(host);

        store.Tenancy.Kind.Should().Be(StoreTenancyKind.Conjoined);
        store.Tenancy.Words.Should().Be(FisherWords.TenancyConjoined);
        store.ConjoinedDocumentTypes.Should().Be(2, "invoices and bookings");
        store.Events!.TenancyStyle.Should().Be("Conjoined");
        store.Events.SchemaName.Should().Be("app");
    }

    [Fact]
    public async Task A_store_with_a_file_that_does_not_exist_lists_it_without_a_version_and_creates_nothing()
    {
        using TempFiles files = new();
        using ServiceProvider host = FisherHost.Build(register: services => services.AddFisher(o => o.Connection(files.ConnectionStringFor("later.db"))));
        string[] before = files.Entries();

        StoreOverview store = await OverviewAsync(host);

        store.IsAvailable.Should().BeTrue();
        store.ServerVersion.Should().BeNull("a file that is not there is never opened to ask it");
        DatabaseOverview database = store.Databases.Should().ContainSingle().Subject;
        database.Name.Should().Be("later.db");
        database.Remark.Should().Be(FisherWords.NoFileYet, "UI-5 N3: a tenant whose file is absent says so beside its name");
        files.Entries().Should().Equal(before);
    }

    /// <summary>REVIEW-U3 F1: only a file that has a name and does not exist is "not there yet"; a file that exists, and a database with no file name at all, have no remark.</summary>
    [Fact]
    public void The_remark_is_for_a_named_file_that_does_not_exist_and_for_nothing_else()
    {
        using TempFiles files = new();
        File.WriteAllBytes(files.FileNamed("there.db"), []);

        FisherStoreInfoService.RemarkOf(new FisherFile("later.db", files.ConnectionStringFor("later.db"), [], isShared: false, isDisabled: false, tenantListComplete: true)).Should().Be(FisherWords.NoFileYet);
        FisherStoreInfoService.RemarkOf(new FisherFile("there.db", files.ConnectionStringFor("there.db"), [], isShared: false, isDisabled: false, tenantListComplete: true)).Should().BeNull();
        FisherStoreInfoService.RemarkOf(new FisherFile("none", "Data Source=", [], isShared: false, isDisabled: false, tenantListComplete: true)).Should().BeNull("a store with no file name never has a file to wait for");
    }

    [Fact]
    public async Task A_store_that_will_not_build_is_its_own_region_with_the_exceptions_type_and_never_its_words()
    {
        const string Secret = "Data Source=secret.db;Password=hunter2";
        using ServiceProvider host = FisherHost.Build(register: services => services.AddFisher(_ => throw new InvalidOperationException(Secret)));

        StoreOverview store = await OverviewAsync(host);

        store.IsAvailable.Should().BeFalse();
        store.UnavailableMessage.Should().Contain(nameof(InvalidOperationException)).And.NotContain("hunter2").And.NotContain("secret.db");
        store.Databases.Should().BeEmpty();
        store.Tenancy.Should().Be(StoreTenancy.Unknown);
    }

    [Fact]
    public async Task A_store_the_policy_refuses_is_absent_from_the_listing_and_so_is_a_file_it_refuses()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();

        using ServiceProvider refused = Host(
            file.FilePath,
            tenanted: false,
            options => options.StoreAuthorizationPolicy = "no",
            register: static services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        using IServiceScope scope = refused.CreateScope();

        StudioOverview overview = await scope.ServiceProvider.GetRequiredService<IStoreInfoService>().GetOverviewAsync(cancellationToken: TestContext.Current.CancellationToken);

        overview.Stores.Should().BeEmpty("the store policy says no about the store as a whole, so the listing does not name it");
    }

    [Fact]
    public async Task A_store_run_by_an_external_system_says_so_without_asking_a_coordinator()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: false, store: static o => o.DaemonSettings.AsyncMode = DaemonMode.ExternallyManaged);

        StoreOverview store = await OverviewAsync(host);

        store.Daemon.Kind.Should().Be(StoreDaemonHostingKind.ExternallyManaged);
    }

    [Fact]
    public async Task One_store_asked_for_by_key_builds_and_lists_only_that_store()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = Host(file.FilePath, tenanted: false);
        using IServiceScope scope = host.CreateScope();
        IStoreInfoService service = scope.ServiceProvider.GetRequiredService<IStoreInfoService>();

        (await service.GetOverviewAsync("DEFAULT", TestContext.Current.CancellationToken)).Stores.Should().ContainSingle();
        (await service.GetOverviewAsync("other", TestContext.Current.CancellationToken)).Stores.Should().BeEmpty();
    }
}
