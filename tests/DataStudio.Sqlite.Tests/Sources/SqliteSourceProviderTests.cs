using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Sources;

/// <summary>The SQLite module's source provider over DI descriptors and a host's own database sources, ported from the Postgres module's.</summary>
public class SqliteSourceProviderTests
{
    private static (SqliteSourceProvider Provider, ServiceProvider Services) Build(Action<IServiceCollection>? register, Action<SqliteOptions>? configure = null)
    {
        ServiceCollection collection = new();
        register?.Invoke(collection);
        ServiceProvider services = collection.BuildServiceProvider();

        SqliteOptions options = new();
        configure?.Invoke(options);

        SqliteSourceRegistry registry = new(collection, services);
        return (new SqliteSourceProvider(Options.Create(options), registry, NullLogger<SqliteSourceProvider>.Instance), services);
    }

    [Fact]
    public void An_unkeyed_sqlite_data_source_is_listed_as_default()
    {
        using TempFolder folder = new();
        SqliteTestDataSource host = new(TestDatabase.HostString(TestDatabase.Create(folder)));

        (SqliteSourceProvider provider, ServiceProvider services) = Build(c => c.AddSingleton<DbDataSource>(host));
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().ContainSingle().Which.Should().Be(new StudioSourceRegistration("default", "Default", StudioSourceKind.DataSource));
    }

    [Fact]
    public void A_default_data_source_that_is_not_sqlites_is_not_listed_and_is_not_an_error()
    {
        (SqliteSourceProvider provider, ServiceProvider services) = Build(c => c.AddSingleton<DbDataSource>(new OtherDataSource()));
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().BeEmpty();
        provider.Find("default").Should().BeNull();
    }

    [Fact]
    public void A_default_data_source_registered_as_scoped_is_not_listed()
    {
        using TempFolder folder = new();
        string cs = TestDatabase.HostString(TestDatabase.Create(folder));

        (SqliteSourceProvider provider, ServiceProvider services) = Build(c => c.AddScoped<DbDataSource>(_ => new SqliteTestDataSource(cs)));
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().BeEmpty();
    }

    [Fact]
    public void Include_default_data_source_off_lists_no_default()
    {
        using TempFolder folder = new();
        SqliteTestDataSource host = new(TestDatabase.HostString(TestDatabase.Create(folder)));

        (SqliteSourceProvider provider, ServiceProvider services) = Build(c => c.AddSingleton<DbDataSource>(host), o => o.IncludeDefaultDataSource = false);
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().BeEmpty();
    }

    [Fact]
    public async Task The_last_unkeyed_registration_decides_what_default_is()
    {
        using TempFolder folder = new();
        SqliteTestDataSource sqlite = new(TestDatabase.HostString(TestDatabase.Create(folder)));

        (SqliteSourceProvider provider, ServiceProvider services) = Build(c =>
        {
            c.AddSingleton<DbDataSource>(new OtherDataSource());
            c.AddSingleton<DbDataSource>(sqlite);
        });
        using ServiceProvider lifetime = services;

        StudioSourceRegistration registration = provider.Registrations().Should().ContainSingle().Subject;
        provider.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
        IReadOnlyList<IStudioDatabase> databases = await source!.DatabasesAsync(CancellationToken.None);
        databases.Should().ContainSingle().Which.DataSource.Should().BeSameAs(sqlite);
    }

    [Fact]
    public async Task Add_data_source_lists_its_database_by_the_sources_key()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteTestDataSource host = new(TestDatabase.HostString(path));

        (SqliteSourceProvider provider, ServiceProvider services) = Build(null, o => o.AddDataSource("orders", _ => host));
        using ServiceProvider lifetime = services;

        StudioSourceRegistration registration = provider.Registrations().Should().ContainSingle().Subject;
        registration.Should().Be(new StudioSourceRegistration("orders", "orders", StudioSourceKind.DataSource));

        provider.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
        source!.Cardinality.Should().Be(StudioDatabaseCardinality.Single);
        source.ShowsTenantSelector.Should().BeFalse();

        IStudioDatabase database = (await source.DatabasesAsync(CancellationToken.None)).Should().ContainSingle().Subject;
        database.Identity.Should().Be("orders");
        database.Name.Should().Be("orders");
        database.Server.Should().Be(Path.GetDirectoryName(path), "the file's directory, as the host wrote it");
        database.DataSource.Should().BeSameAs(host);
    }

    [Fact]
    public async Task A_database_reads_through_a_new_guarded_connection_and_never_one_of_the_hosts()
    {
        using TempFolder folder = new();
        SqliteTestDataSource host = new(TestDatabase.HostString(TestDatabase.Create(folder)));

        (SqliteSourceProvider provider, ServiceProvider services) = Build(null, o => o.AddDataSource("orders", _ => host));
        using ServiceProvider lifetime = services;

        provider.TryResolve(provider.Registrations()[0], out IStudioSource? source).IsAvailable.Should().BeTrue();
        IStudioDatabase database = (await source!.DatabasesAsync(CancellationToken.None))[0];

        int askedOfTheHostBefore = host.Created;

        using DbConnection read = database.CreateConnection(StudioConnectionUsage.Read);
        read.Should().BeOfType<SqliteReadConnection>();
        read.Should().NotBeSameAs(database.CreateConnection(StudioConnectionUsage.Read));
        host.Created.Should().Be(askedOfTheHostBefore, "the host's data source is never asked for the studio's connection");

        InvalidOperationException refused = Assert.ThrowsAny<InvalidOperationException>(() => database.CreateConnection(StudioConnectionUsage.ReadWrite));
        refused.Message.Should().Contain("never writes");
    }

    [Fact]
    public void A_data_source_that_is_not_sqlites_is_unavailable_and_says_why()
    {
        (SqliteSourceProvider provider, ServiceProvider services) = Build(null, o => o.AddDataSource("other", _ => new OtherDataSource()));
        using ServiceProvider lifetime = services;

        StoreAvailability availability = provider.TryResolve(provider.Registrations()[0], out IStudioSource? source);

        availability.IsAvailable.Should().BeFalse();
        availability.Message.Should().Contain("does not create SQLite connections");
        source.Should().BeNull();
    }

    [Fact]
    public async Task Add_database_source_lists_the_names_the_host_lists_and_opens_one_only_when_a_scope_reaches_it()
    {
        using TempFolder folder = new();
        string a = TestDatabase.Create(folder, "a.db");
        string b = TestDatabase.Create(folder, "b.db");
        TestDatabaseSource host = new(new Dictionary<string, string> { ["tenant_a"] = TestDatabase.HostString(a), ["tenant_b"] = TestDatabase.HostString(b) });

        (SqliteSourceProvider provider, ServiceProvider services) = Build(null, o => o.AddDatabaseSource("tenants", _ => host));
        using ServiceProvider lifetime = services;

        StudioSourceRegistration registration = provider.Registrations().Should().ContainSingle().Subject;
        registration.Kind.Should().Be(StudioSourceKind.HostProvider);
        provider.TryResolve(registration, out IStudioSource? source).IsAvailable.Should().BeTrue();
        source!.Cardinality.Should().Be(StudioDatabaseCardinality.DynamicMultiple);

        IReadOnlyList<IStudioDatabase> listed = await source.DatabasesAsync(CancellationToken.None);
        listed.Select(x => x.Identity).Should().Equal("tenant_a", "tenant_b");
        listed[0].Invoking(x => x.CreateConnection(StudioConnectionUsage.Read)).Should().Throw<InvalidOperationException>("a listed database is not opened");

        ResolvedSource resolved = await source.CompleteAsync(new StudioScope("tenants", "tenant_b", null), listed[1], listed, CancellationToken.None);
        resolved.Target.Identity.Should().Be("tenant_b");
        resolved.Target.Server.Should().Be(Path.GetDirectoryName(b));
        resolved.Target.DataSource.Should().BeNull();

        using DbConnection connection = resolved.Target.CreateConnection(StudioConnectionUsage.Read);
        connection.Should().BeOfType<SqliteReadConnection>();
    }

    [Fact]
    public async Task A_scope_that_names_a_tenant_or_a_database_the_host_no_longer_has_is_refused_as_an_unknown_one()
    {
        using TempFolder folder = new();
        TestDatabaseSource host = new(new Dictionary<string, string> { ["tenant_a"] = TestDatabase.HostString(TestDatabase.Create(folder, "a.db")) });

        (SqliteSourceProvider provider, ServiceProvider services) = Build(null, o => o.AddDatabaseSource("tenants", _ => host));
        using ServiceProvider lifetime = services;

        provider.TryResolve(provider.Registrations()[0], out IStudioSource? source).IsAvailable.Should().BeTrue();
        IReadOnlyList<IStudioDatabase> listed = await source!.DatabasesAsync(CancellationToken.None);

        await Assert.ThrowsAsync<KeyNotFoundException>(
            async () => await source.CompleteAsync(new StudioScope("tenants", "tenant_a", "someone"), listed[0], listed, CancellationToken.None));
        await Assert.ThrowsAsync<KeyNotFoundException>(
            async () => await source.CompleteAsync(new StudioScope("tenants", "gone", null), new HostListedDatabase("tenants", "gone"), listed, CancellationToken.None));
        await Assert.ThrowsAsync<KeyNotFoundException>(
            async () => await source.CompleteAsync(new StudioScope("tenants", string.Empty, null), listed[0], listed, CancellationToken.None));
    }

    [Fact]
    public async Task Names_that_are_not_valid_are_left_out_and_a_name_another_source_holds_is_not_listed_twice()
    {
        using TempFolder folder = new();
        string cs = TestDatabase.HostString(TestDatabase.Create(folder));
        TestDatabaseSource host = new(new Dictionary<string, string> { ["ok"] = cs, ["bad name"] = cs, ["orders"] = cs });

        (SqliteSourceProvider provider, ServiceProvider services) = Build(
            null,
            o => o.AddDataSource("orders", _ => new SqliteTestDataSource(cs)).AddDatabaseSource("tenants", _ => host));
        using ServiceProvider lifetime = services;

        provider.Registrations();
        provider.TryResolve(provider.Find("tenants")!, out IStudioSource? source).IsAvailable.Should().BeTrue();

        (await source!.DatabasesAsync(CancellationToken.None)).Select(x => x.Identity).Should().Equal("ok");
    }

    [Fact]
    public void Nothing_is_resolved_before_first_use_and_a_factory_is_called_once()
    {
        using TempFolder folder = new();
        string cs = TestDatabase.HostString(TestDatabase.Create(folder));
        int dataSourceCalls = 0;
        int databaseSourceCalls = 0;

        (SqliteSourceProvider provider, ServiceProvider services) = Build(
            null,
            o => o
                .AddDataSource("orders", _ =>
                {
                    dataSourceCalls++;
                    return new SqliteTestDataSource(cs);
                })
                .AddDatabaseSource("tenants", _ =>
                {
                    databaseSourceCalls++;
                    return new TestDatabaseSource(new Dictionary<string, string>());
                }));
        using ServiceProvider lifetime = services;

        // Registering and listing the registrations resolves nothing: the factories wait for a source to be built.
        provider.Registrations().Should().HaveCount(2);
        provider.Find("orders").Should().NotBeNull();
        (dataSourceCalls, databaseSourceCalls).Should().Be((0, 0));

        provider.TryResolve(provider.Find("orders")!, out _);
        provider.TryResolve(provider.Find("orders")!, out _);
        provider.TryResolve(provider.Find("tenants")!, out _);
        provider.TryResolve(provider.Find("tenants")!, out _);

        (dataSourceCalls, databaseSourceCalls).Should().Be((1, 1));
    }

    [Fact]
    public void A_source_that_will_not_build_is_unavailable_and_the_failure_is_remembered()
    {
        int calls = 0;

        (SqliteSourceProvider provider, ServiceProvider services) = Build(null, o => o.AddDataSource("broken", _ =>
        {
            calls++;
            throw new InvalidOperationException("no such thing");
        }));
        using ServiceProvider lifetime = services;

        StudioSourceRegistration registration = provider.Registrations()[0];
        provider.TryResolve(registration, out _).Message.Should().Be(StudioSourceWords.BuildThrew(nameof(InvalidOperationException)));
        provider.TryResolve(registration, out _).IsAvailable.Should().BeFalse();

        calls.Should().Be(1, "a failure is answered from memory for ten seconds");
    }

    [Fact]
    public void A_host_database_source_registered_as_scoped_is_refused_and_the_source_is_unavailable()
    {
        using TempFolder folder = new();
        string cs = TestDatabase.HostString(TestDatabase.Create(folder));

        (SqliteSourceProvider provider, ServiceProvider services) = Build(
            c => c.AddScoped<ISqliteDatabaseSource>(_ => new TestDatabaseSource(new Dictionary<string, string> { ["a"] = cs })),
            o => o.AddDatabaseSource("tenants", sp => sp.GetRequiredService<ISqliteDatabaseSource>()));
        using ServiceProvider lifetime = services;

        StoreAvailability availability = provider.TryResolve(provider.Registrations()[0], out _);

        availability.IsAvailable.Should().BeFalse();
        availability.Message.Should().Contain("registered as Scoped");
    }

    [Fact]
    public async Task The_unattended_listing_names_every_database_and_the_unattended_resolution_finds_it_again()
    {
        using TempFolder folder = new();
        string single = TestDatabase.Create(folder, "single.db");
        string a = TestDatabase.Create(folder, "a.db");
        TestDatabaseSource host = new(new Dictionary<string, string> { ["tenant_a"] = TestDatabase.HostString(a) });

        (SqliteSourceProvider provider, ServiceProvider services) = Build(
            null,
            o => o.AddDataSource("orders", _ => new SqliteTestDataSource(TestDatabase.HostString(single))).AddDatabaseSource("tenants", _ => host));
        using ServiceProvider lifetime = services;

        List<StudioListedDatabase> listed = [];
        await foreach (StudioListedDatabase step in provider.ListUnattendedAsync(CancellationToken.None))
        {
            listed.Add(step);
        }

        listed.Select(x => (x.Source.Key, x.Outcome, x.DatabaseId, x.SingleDatabaseSource)).Should().Equal(
            ("orders", StudioSweepTargetOutcome.Database, "orders", true),
            ("tenants", StudioSweepTargetOutcome.Database, "tenant_a", false));

        StudioUnattendedResolution one = await provider.ResolveUnattendedAsync("orders", string.Empty, CancellationToken.None);
        one.Outcome.Should().Be(StudioUnattendedOutcome.Resolved);
        one.Resolved!.Target.Identity.Should().Be("orders");

        StudioUnattendedResolution tenant = await provider.ResolveUnattendedAsync("tenants", "TENANT_A", CancellationToken.None);
        tenant.Outcome.Should().Be(StudioUnattendedOutcome.Resolved);
        tenant.Resolved!.Target.Identity.Should().Be("tenant_a");

        (await provider.ResolveUnattendedAsync("tenants", "nobody", CancellationToken.None)).Outcome.Should().Be(StudioUnattendedOutcome.NotFound);
        (await provider.ResolveUnattendedAsync("missing", string.Empty, CancellationToken.None)).Outcome.Should().Be(StudioUnattendedOutcome.NotFound);
    }

    [Fact]
    public async Task Held_data_sources_are_the_hosts_own_instances_and_a_host_database_source_is_never_asked()
    {
        using TempFolder folder = new();
        SqliteTestDataSource host = new(TestDatabase.HostString(TestDatabase.Create(folder)));
        TestDatabaseSource listing = new(new Dictionary<string, string>());

        (SqliteSourceProvider provider, ServiceProvider services) = Build(
            null,
            o => o.AddDataSource("orders", _ => host).AddDatabaseSource("tenants", _ => listing));
        using ServiceProvider lifetime = services;

        List<DbDataSource> held = [];
        await foreach (DbDataSource dataSource in provider.HeldDataSourcesAsync(CancellationToken.None))
        {
            held.Add(dataSource);
        }

        held.Should().ContainSingle().Which.Should().BeSameAs(host);
        listing.Lists.Should().Be(0);
    }

    [Fact]
    public void A_database_never_shows_the_connection_string_it_reads_through()
    {
        SqliteDatabase database = new("orders", "Data Source=C:/secret/orders.db;Password=hunter2", null);

        database.ToString().Should().NotContain("hunter2").And.NotContain("secret");
        database.Server.Should().Contain("secret", "a path is shown: the directory the host wrote, never the string");
        database.Identity.Should().Be("orders");
    }

    [Fact]
    public void Two_databases_of_one_identity_and_one_host_string_are_equal()
    {
        SqliteDatabase first = new("orders", "Data Source=a.db", null);
        SqliteDatabase second = new("ORDERS", "Data Source=a.db", null);
        SqliteDatabase other = new("orders", "Data Source=b.db", null);

        first.Should().Be(second);
        first.Should().NotBe(other);
    }

    [Fact]
    public async Task A_refusal_of_SQLites_in_a_hosts_list_is_said_by_its_result_code_and_never_by_its_words()
    {
        const string Words = "unable to open database file 'C:/secret/tenants.db'";
        using ServiceProvider host = SqliteHost.Build(
            options => options.AddDatabaseSource("tenants", _ => new FailingSource(() => new Microsoft.Data.Sqlite.SqliteException(Words, 14))));
        using IServiceScope circuit = host.CreateScope();

        StudioStoreUnavailableException wrapped = (await FluentActions
            .Awaiting(() => circuit.ServiceProvider.GetRequiredService<StudioSourceResolver>()
                .ResolveAsync(new StudioScope("tenants", "acme", null), null, TestContext.Current.CancellationToken).AsTask())
            .Should().ThrowAsync<StudioStoreUnavailableException>()).Which;

        wrapped.Reason.Should().Be("its databases could not be listed: " + SqliteText.Instance.HostRefusedReadCode("14")).And.NotContain("secret");
    }

    private sealed class FailingSource(Func<Exception> failure) : ISqliteDatabaseSource
    {
        public async IAsyncEnumerable<string> ListAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            throw failure();
#pragma warning disable CS0162 // An iterator needs a yield to be one.
            yield break;
#pragma warning restore CS0162
        }

        public ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("orders-1.v2_x", true)]
    [InlineData("1abc", true)]
    [InlineData("", false)]
    [InlineData("-abc", false)]
    [InlineData("a|b", false)]
    [InlineData("a/b", false)]
    [InlineData("a\n", false)]
    public void A_source_key_is_what_a_url_carries_without_escaping(string key, bool valid) =>
        StudioSourceNames.IsValidKey(key).Should().Be(valid);
}
