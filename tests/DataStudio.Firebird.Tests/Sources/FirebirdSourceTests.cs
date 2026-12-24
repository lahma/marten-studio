using System.Data.Common;
using System.Runtime.CompilerServices;

using FirebirdSql.Data.FirebirdClient;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Sources;

/// <summary>The Firebird module's source provider over DI descriptors and a host's own database sources. Nothing here connects: recognising a data source creates a connection object and opens nothing.</summary>
public class FirebirdSourceTests
{
    private const string Host = "Data Source=db1;Port=3051;Database=/data/orders.fdb;User=app;Password=apppw";

    private static (FirebirdSourceProvider Provider, ServiceProvider Services) Build(Action<IServiceCollection>? register, Action<FirebirdOptions>? configure = null)
    {
        ServiceCollection collection = new();
        register?.Invoke(collection);
        ServiceProvider services = collection.BuildServiceProvider();

        FirebirdOptions options = new();
        configure?.Invoke(options);

        FirebirdSourceRegistry registry = new(collection, services);
        return (new FirebirdSourceProvider(Options.Create(options), registry, NullLogger<FirebirdSourceProvider>.Instance), services);
    }

    private static async Task<IStudioDatabase> OnlyDatabase(FirebirdSourceProvider provider)
    {
        provider.TryResolve(provider.Registrations()[0], out IStudioSource? source).IsAvailable.Should().BeTrue();
        return (await source!.DatabasesAsync(CancellationToken.None)).Should().ContainSingle().Subject;
    }

    [Fact]
    public async Task An_unkeyed_Firebird_data_source_is_listed_as_default_and_its_database_is_named_without_the_login()
    {
        CountingFirebirdDataSource host = new(Host);
        (FirebirdSourceProvider provider, ServiceProvider services) = Build(c => c.AddSingleton<DbDataSource>(host));
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().ContainSingle().Which.Should().Be(new StudioSourceRegistration("default", "Default", StudioSourceKind.DataSource));

        FirebirdDatabase database = (await OnlyDatabase(provider)).Should().BeOfType<FirebirdDatabase>().Subject;
        database.Identity.Should().Be("default");
        database.Server.Should().Be("db1:3051");
        database.Target.Should().Be("db1/3051:/data/orders.fdb");
        database.DataSource.Should().BeSameAs(host);
        database.ToString().Should().Be("FirebirdDatabase default");

        foreach (string shown in new[] { database.Server, database.Target, database.ToString(), database.Name })
        {
            shown.Should().NotContain("apppw").And.NotContain("app;");
        }
    }

    [Fact]
    public void A_default_data_source_that_is_not_Firebirds_is_not_listed_and_is_not_an_error()
    {
        (FirebirdSourceProvider provider, ServiceProvider services) = Build(c => c.AddSingleton<DbDataSource>(new OtherDataSource()));
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().BeEmpty();
        provider.Find("default").Should().BeNull();
    }

    [Fact]
    public void A_default_data_source_registered_as_scoped_is_not_listed()
    {
        (FirebirdSourceProvider provider, ServiceProvider services) = Build(c => c.AddScoped<DbDataSource>(static _ => new CountingFirebirdDataSource(Host)));
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().BeEmpty();
    }

    [Fact]
    public void Include_default_data_source_off_lists_no_default()
    {
        (FirebirdSourceProvider provider, ServiceProvider services) = Build(
            c => c.AddSingleton<DbDataSource>(new CountingFirebirdDataSource(Host)),
            static o => o.IncludeDefaultDataSource = false);
        using ServiceProvider lifetime = services;

        provider.Registrations().Should().BeEmpty();
    }

    [Fact]
    public void A_data_source_a_factory_answers_that_is_not_Firebirds_is_refused_in_the_modules_words()
    {
        (FirebirdSourceProvider provider, ServiceProvider services) = Build(null, static o => o.AddDataSource("orders", static _ => new OtherDataSource()));
        using ServiceProvider lifetime = services;

        StoreAvailability availability = provider.TryResolve(provider.Registrations()[0], out _);

        availability.IsAvailable.Should().BeFalse();
        availability.Message.Should().Contain(FirebirdWords.NotAFirebirdDataSource);
    }

    /// <summary>
    /// A semicolon left out after a number or a yes-or-no: the provider converts it when a connection is made, and its words quote the value, password and all. The studio
    /// makes one to recognise the source, and event 9210 writes down why a source could not be built.
    /// </summary>
    [Theory]
    [InlineData("Port=1 Password=hunter2")]
    [InlineData("Pooling=true Password=hunter2")]
    [InlineData("Dialect=3 Password=hunter2")]
    public void A_connection_string_the_provider_cannot_read_reaches_neither_the_page_nor_the_log(string wrong)
    {
        string written = "Data Source=db1;Database=/data/orders.fdb;User=app;" + wrong;
        FluentActions.Invoking(() => new FbConnection(written)).Should().Throw<Exception>("else there is nothing to test");

        foreach (bool named in (bool[]) [true, false])
        {
            CapturedLog log = new();
            using ServiceProvider host = FirebirdHost.Build(
                named ? o => o.AddDataSource("orders", _ => new CountingFirebirdDataSource(written)) : null,
                services =>
                {
                    services.AddSingleton<ILoggerProvider>(log);

                    if (!named)
                    {
                        services.AddSingleton<DbDataSource>(new CountingFirebirdDataSource(written));
                    }
                });

            using IServiceScope scope = host.CreateScope();
            IStudioSourceProvider provider = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
            IReadOnlyList<StudioSourceRegistration> registrations = provider.Registrations();
            registrations.Should().HaveCount(named ? 1 : 0, "a default whose connections cannot be made is not known to be Firebird's");

            if (named)
            {
                provider.TryResolve(registrations[0], out _).Message
                    .Should().Contain("cannot read (").And.NotContain("hunter2");
            }

            log.Lines.Should().Contain(static x => x.Contains("cannot read (", StringComparison.Ordinal), "event 9210 says why");
            log.Lines.Should().NotContain(static x => x.Contains("hunter2", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task A_hosts_database_source_hands_over_a_connection_string_and_no_data_source()
    {
        (FirebirdSourceProvider provider, ServiceProvider services) = Build(null, static o => o.AddDatabaseSource("fleet", static _ => new Listed()));
        using ServiceProvider lifetime = services;

        provider.TryResolve(provider.Registrations()[0], out IStudioSource? source).IsAvailable.Should().BeTrue();
        IReadOnlyList<IStudioDatabase> databases = await source!.DatabasesAsync(CancellationToken.None);

        databases.Select(static x => x.Identity).Should().Equal("tenant_a");
    }

    [Fact]
    public async Task A_database_gives_no_connection_to_anybody()
    {
        (FirebirdSourceProvider provider, ServiceProvider services) = Build(c => c.AddSingleton<DbDataSource>(new CountingFirebirdDataSource(Host)));
        using ServiceProvider lifetime = services;

        IStudioDatabase database = await OnlyDatabase(provider);

        FluentActions.Invoking(() => database.CreateConnection(StudioConnectionUsage.ReadWrite))
            .Should().Throw<InvalidOperationException>().WithMessage(FirebirdWords.NeverWrites);
        FluentActions.Invoking(() => database.CreateConnection(StudioConnectionUsage.Read))
            .Should().Throw<InvalidOperationException>().WithMessage(FirebirdWords.ReadsThroughItsReader);
    }

    [Fact]
    public async Task A_failure_of_Firebirds_in_a_hosts_list_is_said_in_the_modules_words_and_never_in_its_own()
    {
        await using FbConnection away = new("Data Source=127.0.0.1;Port=1;Database=/data/secret.fdb;User=app;Password=apppw");
        FbException failure = (await FluentActions.Awaiting(() => away.OpenAsync(TestContext.Current.CancellationToken)).Should().ThrowAsync<FbException>()).Which;
        using ServiceProvider host = FirebirdHost.Build(options => options.AddDatabaseSource("tenants", _ => new Failing(failure)));
        using IServiceScope circuit = host.CreateScope();

        StudioStoreUnavailableException wrapped = (await FluentActions
            .Awaiting(() => circuit.ServiceProvider.GetRequiredService<StudioSourceResolver>()
                .ResolveAsync(new StudioScope("tenants", "acme", null), null, TestContext.Current.CancellationToken).AsTask())
            .Should().ThrowAsync<StudioStoreUnavailableException>()).Which;

        wrapped.Reason.Should().Be("its databases could not be listed: " + FirebirdEngine.UnreachableWords(failure.ErrorCode))
            .And.NotContain("secret");
    }

    private sealed class Failing(Exception failure) : IFirebirdDatabaseSource
    {
        public async IAsyncEnumerable<string> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            throw failure;
#pragma warning disable CS0162 // An iterator needs a yield to be one.
            yield break;
#pragma warning restore CS0162
        }

        public ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
    }

    private sealed class Listed : IFirebirdDatabaseSource
    {
        public async IAsyncEnumerable<string> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            yield return "tenant_a";
        }

        public ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(Host);
    }
}
