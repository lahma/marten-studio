using Fisher;

using JasperFx;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// <c>FisherSourceProvider</c> in a host that registered the module and two Fisher stores: it lists exactly the stores' files, resolves a scope on one that exists, refuses one that does not
/// without opening it, and leaves the disk as it found it.
/// </summary>
public class FisherSourceProviderTests
{
    [Fact]
    public void The_module_registers_the_Fisher_provider_in_place_of_the_SQLite_modules()
    {
        using TempFiles files = new();
        using ServiceProvider host = Host(files, out _);
        using IServiceScope scope = host.CreateScope();

        scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>().Should().BeOfType<FisherSourceProvider>();
        host.GetRequiredService<FisherStoreRegistry>().Should().BeSameAs(host.GetRequiredService<FisherStoreRegistry>());
        files.Entries().Should().BeEmpty("registering the module and resolving its services opens nothing");
    }

    /// <summary>
    /// Under the Fisher module the SQLite pages' sources are the stores' files and nothing else: a SQLite data source the application also registered is never one of them, and
    /// the SQLite module's own provider and registry are not in the container.
    /// </summary>
    [Fact]
    public async Task A_sqlite_data_source_of_the_application_is_never_a_source_under_the_Fisher_module()
    {
        using TempFiles files = new();
        using ServiceProvider host = FisherHost.Build(register: services =>
        {
            services.AddFisher(options => options.Connection(files.ConnectionStringFor("main.db")));
            services.AddSingleton<System.Data.Common.DbDataSource>(new Weasel.Sqlite.SqliteDataSource(files.ConnectionStringFor("other.db")));
            services.AddKeyedSingleton<System.Data.Common.DbDataSource>("reports", new Weasel.Sqlite.SqliteDataSource(files.ConnectionStringFor("reports.db")));
        });
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        provider.Should().BeOfType<FisherSourceProvider>();
        host.GetService<SqliteSourceRegistry>().Should().BeNull("the SQLite module's registry of the application's data sources is not registered under the Fisher module");

        StudioSourceRegistration registration = provider.Registrations().Should().ContainSingle().Subject;
        registration.Should().Be(new StudioSourceRegistration("default", "Default", StudioSourceKind.Store));
        provider.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
        (await source!.DatabasesAsync(ct)).Select(static x => x.Identity).Should().Equal("main.db");

        List<string> listed = [];
        await foreach (StudioListedDatabase database in provider.ListUnattendedAsync(ct))
        {
            listed.Add(database.Source.Key + ":" + database.DatabaseId);
        }

        listed.Should().Equal("default:main.db");
        (await provider.ResolveUnattendedAsync("reports", string.Empty, ct)).Outcome.Should().Be(StudioUnattendedOutcome.NotFound);
        files.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task It_lists_exactly_the_stores_and_their_files_and_creates_nothing()
    {
        using TempFiles files = new();
        using ServiceProvider host = Host(files, out _);
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        provider.Registrations().Select(static x => x.Key).Should().Equal("default", "IArchiveStore");
        provider.Registrations().Should().OnlyContain(static x => x.Kind == StudioSourceKind.Store);
        provider.Find("ARCHIVE").Should().BeNull();
        provider.Find("iarchivestore").Should().NotBeNull();

        List<string> identities = [];
        foreach (StudioSourceRegistration registration in provider.Registrations())
        {
            provider.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
            source!.Cardinality.Should().Be(StudioDatabaseCardinality.Single);
            source.ShowsTenantSelector.Should().BeFalse();
            source.DeclaresTenants.Should().BeFalse();

            IReadOnlyList<IStudioDatabase> databases = await source.DatabasesAsync(ct);
            databases.Should().ContainSingle().Which.Should().BeOfType<SqliteDatabase>("the SQLite pages read a SqliteDatabase");
            identities.Add(registration.Key + ":" + databases[0].Identity);
        }

        identities.Should().Equal("default:main.db", "IArchiveStore:archive.db");

        List<StudioListedDatabase> listed = [];
        await foreach (StudioListedDatabase database in provider.ListUnattendedAsync(ct))
        {
            listed.Add(database);
        }

        listed.Select(static x => (x.Source.Key, x.Outcome, x.DatabaseId)).Should().Equal(
            ("default", StudioSweepTargetOutcome.Database, "main.db"),
            ("IArchiveStore", StudioSweepTargetOutcome.Database, "archive.db"));
        listed.Should().OnlyContain(static x => x.SingleDatabaseSource);

        files.Entries().Should().BeEmpty("no file, directory entry, -wal or -shm may appear");
    }

    [Fact]
    public async Task A_file_that_does_not_exist_is_refused_in_the_studios_words_and_never_opened()
    {
        using TempFiles files = new();
        using ServiceProvider host = Host(files, out _);
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        provider.TryResolve(provider.Find("default")!, out IStudioSource? source).IsAvailable.Should().BeTrue();
        IReadOnlyList<IStudioDatabase> databases = await source!.DatabasesAsync(ct);

        KeyNotFoundException refusal = (await FluentActions.Awaiting(async () => await source.CompleteAsync(new StudioScope("default", "main.db", null), databases[0], databases, ct))
            .Should().ThrowAsync<KeyNotFoundException>()).Which;
        refusal.Message.Should().Be(FisherWords.DatabaseNotCreated("main.db", "main.db", "default")).And.NotContain(files.Path);

        StudioUnattendedResolution resolution = await provider.ResolveUnattendedAsync("default", string.Empty, ct);
        resolution.Outcome.Should().Be(StudioUnattendedOutcome.NotFound);
        resolution.Reason.Should().NotContain(files.Path);

        (await provider.ResolveUnattendedAsync("default", "nothing", ct)).Outcome.Should().Be(StudioUnattendedOutcome.NotFound);
        (await provider.ResolveUnattendedAsync("nothing", string.Empty, ct)).Outcome.Should().Be(StudioUnattendedOutcome.NotFound);

        files.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task A_file_that_exists_resolves_to_the_SQLite_modules_database_and_refuses_a_tenant_it_does_not_have()
    {
        using TempFiles files = new();
        using ServiceProvider host = Host(files, out IDocumentStore primary);
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Fisher itself makes the file, as the host's own first write would.
        await primary.ApplyAllConfiguredChangesToDatabaseAsync(ct);
        files.Entries().Should().Contain("main.db");

        StudioUnattendedResolution resolution = await provider.ResolveUnattendedAsync("default", string.Empty, ct);
        resolution.Outcome.Should().Be(StudioUnattendedOutcome.Resolved);
        resolution.Resolved!.Target.Should().BeOfType<SqliteDatabase>().Which.Identity.Should().Be("main.db");
        resolution.Resolved.Scope.Should().Be(new StudioScope("default", "main.db", null));

        provider.TryResolve(provider.Find("default")!, out IStudioSource? source).IsAvailable.Should().BeTrue();
        IReadOnlyList<IStudioDatabase> databases = await source!.DatabasesAsync(ct);
        ResolvedSource resolved = await source.CompleteAsync(new StudioScope("default", "main.db", null), databases[0], databases, ct);
        resolved.Target.Should().BeSameAs(databases[0]);

        await FluentActions.Awaiting(async () => await source.CompleteAsync(new StudioScope("default", "main.db", "nobody"), databases[0], databases, ct))
            .Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Named_tenants_are_placed_in_their_files_and_a_scope_names_only_a_tenant_of_its_file()
    {
        using TempFiles files = new();
        files.Touch("a.db");
        files.Touch("b.db");

        ServiceCollection services = new();
        services.AddFisher(options => options.MultiTenantedDatabases(tenants => tenants
            .AddTenant("a", files.ConnectionStringFor("a.db"))
            .AddTenant("b", files.ConnectionStringFor("b.db"))
            .AddTenant("ghost", files.ConnectionStringFor("ghost.db"))));

        using ServiceProvider host = Host(services);
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string[] before = files.Entries();

        provider.TryResolve(provider.Find("default")!, out IStudioSource? source).IsAvailable.Should().BeTrue();
        source!.Cardinality.Should().Be(StudioDatabaseCardinality.StaticMultiple);
        source.ShowsTenantSelector.Should().BeTrue();
        source.DeclaresTenants.Should().BeTrue();

        IReadOnlyList<IStudioDatabase> databases = await source.DatabasesAsync(ct);
        databases.Select(static x => x.Identity).Should().BeEquivalentTo("a", "b", "ghost");
        (await source.DatabasesDeclaringAsync("b", databases, ct)).Should().Equal("b");
        (await source.DatabasesDeclaringAsync("zzz", databases, ct)).Should().BeEmpty();

        IStudioDatabase a = databases.Single(static x => x.Identity == "a");
        (await source.DiscoverTenantsAsync(a, databases, ct)).Should().Match<TenantList>(static x => x.Ids.Count == 1 && x.Ids[0] == "a" && x.Source == TenantListSource.Descriptor);

        (await source.CompleteAsync(new StudioScope("default", "a", "a"), a, databases, ct)).Scope.TenantId.Should().Be("a");
        await FluentActions.Awaiting(async () => await source.CompleteAsync(new StudioScope("default", "a", "b"), a, databases, ct))
            .Should().ThrowAsync<KeyNotFoundException>("b is a tenant of another file");

        IStudioDatabase ghost = databases.Single(static x => x.Identity == "ghost");
        await FluentActions.Awaiting(async () => await source.CompleteAsync(new StudioScope("default", "ghost", null), ghost, databases, ct))
            .Should().ThrowAsync<KeyNotFoundException>("its file does not exist");

        files.Entries().Should().Equal(before);
    }

    [Fact]
    public async Task A_dynamic_directory_source_is_listed_without_registering_a_tenant_or_creating_a_file()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        ServiceCollection services = new();
        services.AddFisher(options => options.MultiTenantedDatabasesInDirectory(files.Path));

        using ServiceProvider host = Host(services);
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        provider.TryResolve(provider.Find("default")!, out IStudioSource? source).IsAvailable.Should().BeTrue();
        string[] before = files.Entries();

        source!.Cardinality.Should().Be(StudioDatabaseCardinality.DynamicMultiple);
        IReadOnlyList<IStudioDatabase> databases = await source.DatabasesAsync(ct);
        databases.Select(static x => x.Identity).Should().Equal(StorageConstants.DefaultTenantId, "acme");

        IDocumentStore store = host.GetRequiredService<IDocumentStore>();
        store.Tenancy.AllDatabases().Select(static x => x.Identifier).Should().Equal([StorageConstants.DefaultTenantId], "the listing registered nobody");
        files.Entries().Should().Equal(before);
    }

    [Fact]
    public async Task A_store_that_will_not_build_is_one_source_not_reached_and_the_others_still_list()
    {
        using TempFiles files = new();
        ServiceCollection services = new();
        services.AddFisher(_ => throw new InvalidOperationException("Data Source=secret.db"));
        services.AddFisherStore<IArchiveStore>(options => options.Connection(files.ConnectionStringFor("archive.db")));

        using ServiceProvider host = Host(services);
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();

        StoreAvailability availability = provider.TryResolve(provider.Find("default")!, out IStudioSource? source);
        availability.IsAvailable.Should().BeFalse();
        source.Should().BeNull();

        List<StudioListedDatabase> listed = [];
        await foreach (StudioListedDatabase database in provider.ListUnattendedAsync(TestContext.Current.CancellationToken))
        {
            listed.Add(database);
        }

        listed.Select(static x => (x.Source.Key, x.Outcome)).Should().Equal(
            ("default", StudioSweepTargetOutcome.SourceNotReached),
            ("IArchiveStore", StudioSweepTargetOutcome.Database));
    }

    [Fact]
    public void The_refresh_button_moves_the_generation()
    {
        using TempFiles files = new();
        using ServiceProvider host = Host(files, out _);
        using IServiceScope scope = host.CreateScope();
        IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();

        long before = provider.Generation;
        provider.Invalidate();

        provider.Generation.Should().Be(before + 1);
    }

    private static ServiceProvider Host(TempFiles files, out IDocumentStore primary)
    {
        ServiceCollection services = new();
        services.AddFisher(options => options.Connection(files.ConnectionStringFor("main.db")));
        services.AddFisherStore<IArchiveStore>(options => options.Connection(files.ConnectionStringFor("archive.db")));

        ServiceProvider host = Host(services);
        primary = host.GetRequiredService<IDocumentStore>();
        return host;
    }

    private static ServiceProvider Host(ServiceCollection fisher) =>
        FisherHost.Build(register: services =>
        {
            foreach (ServiceDescriptor descriptor in fisher)
            {
                services.Add(descriptor);
            }
        });
}
