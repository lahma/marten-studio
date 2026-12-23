using System.Data.Common;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Tests.Support;

namespace DataStudio.Postgres.Tests.Sources;

/// <summary>
/// The core's source registry and provider on their own, under a module that is nothing but a <see cref="DbDataSource" /> with
/// a flag saying whether it is this module's: what every database module's sources get from the base, whatever its driver.
/// </summary>
public class StudioSourceBaseTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Sources_are_listed_default_first_then_data_sources_then_database_sources_in_call_order()
    {
        ServiceCollection services = new();
        services.AddSingleton(new FakeDataSource());
        Settings settings = new Settings()
            .DatabaseSource("hosted", new FakeHost())
            .DataSource("second", new FakeDataSource())
            .DataSource("first", new FakeDataSource());

        using Harness harness = new(services, settings);

        harness.Provider.Registrations().Should().Equal(
            new StudioSourceRegistration("default", "Default", StudioSourceKind.DataSource),
            new StudioSourceRegistration("second", "second", StudioSourceKind.DataSource),
            new StudioSourceRegistration("first", "first", StudioSourceKind.DataSource),
            new StudioSourceRegistration("hosted", "hosted", StudioSourceKind.HostProvider));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_default_the_module_has_to_recognise_is_listed_only_when_it_is_the_modules_own(bool ours)
    {
        ServiceCollection services = new();
        services.AddSingleton(new FakeDataSource(ours));

        using Harness harness = new(services, new Settings(), recognise: true);

        harness.Provider.Registrations().Select(static x => x.Key).Should().Equal(ours ? ["default"] : Array.Empty<string>());
    }

    [Fact]
    public void A_factory_that_answers_another_modules_data_source_is_unavailable_with_the_modules_sentence()
    {
        using Harness harness = new(new ServiceCollection(), new Settings().DataSource("other", new FakeDataSource(ours: false)));

        StoreAvailability availability = harness.Provider.TryResolve(harness.Provider.Find("other")!, out _);

        availability.IsAvailable.Should().BeFalse();
        availability.Message.Should().Be(FakeRegistry.NotOurs);
    }

    [Fact]
    public void A_factory_that_answers_nothing_is_unavailable_with_the_studios_sentence()
    {
        using Harness harness = new(new ServiceCollection(), new Settings().DataSource("none", () => null!));

        harness.Provider.TryResolve(harness.Provider.Find("none")!, out _).Message.Should().Be(StudioSourceWords.FactoryReturnedNoDataSource);
    }

    /// <summary>What a host's code or its provider throws can hold a connection string (D33): the page is told the exception's type, and the server log, event 9210, its words.</summary>
    [Fact]
    public void What_a_factory_threw_is_in_the_server_log_and_never_on_the_page()
    {
        const string Secret = "cannot use User=APP;Password=hunter2";

        CategoryLog log = new();
        ServiceCollection services = new();
        services.AddSingleton<ILoggerFactory>(_ => LoggerFactory.Create(builder => builder.AddProvider(log)));
        using Harness harness = new(services, new Settings().DataSource("broken", () => throw new ArgumentException(Secret)));

        StoreAvailability availability = harness.Provider.TryResolve(harness.Provider.Find("broken")!, out _);

        availability.IsAvailable.Should().BeFalse();
        availability.Message.Should().Be("ArgumentException was thrown; event 9210 in the server log says why");
        log.Messages.Should().ContainSingle().Which.Should().EndWith(": " + Secret);
    }

    [Fact]
    public async Task A_name_belongs_to_the_first_source_that_answers_it_and_is_left_out_of_every_later_one()
    {
        ServiceCollection services = new();
        services.AddSingleton(new FakeDataSource());
        Settings settings = new Settings()
            .DataSource("orders", new FakeDataSource())
            .DatabaseSource("a", new FakeHost("ORDERS", "default", "shared", "Shared", "only-a", "bad name"))
            .DatabaseSource("b", new FakeHost("shared", "only-b"));

        using Harness harness = new(services, settings);

        (await harness.Names("a")).Should().Equal("shared", "only-a");
        (await harness.Names("b")).Should().Equal("only-b");

        harness.Registry.LeftOut.Should().Equal(
            ("a", 1, "they do not match ^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$"),
            ("a", 1, "they repeat another name of the source, ignoring case"),
            ("a", 2, "another source already names a database the same, ignoring case"),
            ("b", 1, "another source already names a database the same, ignoring case"));
    }

    [Fact]
    public void A_source_that_will_not_build_is_answered_from_memory_for_ten_seconds()
    {
        ManualTimeProvider time = new();
        int calls = 0;
        Settings settings = new Settings().DataSource("broken", () =>
        {
            calls++;
            throw new InvalidOperationException("no such thing");
        });

        using Harness harness = new(new ServiceCollection(), settings, time: time);
        StudioSourceRegistration registration = harness.Provider.Find("broken")!;

        harness.Provider.TryResolve(registration, out _).IsAvailable.Should().BeFalse();
        time.Advance(StudioSourceRegistry<FakeDataSource, IFakeHost>.FailureCacheWindow - TimeSpan.FromMilliseconds(1));
        harness.Provider.TryResolve(registration, out _).IsAvailable.Should().BeFalse();
        calls.Should().Be(1, "the failure is remembered");

        time.Advance(TimeSpan.FromMilliseconds(1));
        harness.Provider.TryResolve(registration, out _).IsAvailable.Should().BeFalse();
        calls.Should().Be(2, "and forgotten after its window");
    }

    [Fact]
    public async Task Callers_at_the_same_moment_share_one_listing_and_it_is_kept_for_a_minute()
    {
        ManualTimeProvider time = new();
        FakeHost host = new("one") { Release = new TaskCompletionSource() };
        using Harness harness = new(new ServiceCollection(), new Settings().DatabaseSource("tenants", host), time: time);

        Task<IReadOnlyList<string>> first = harness.Names("tenants");
        Task<IReadOnlyList<string>> second = harness.Names("tenants");
        host.Release.SetResult();

        (await first).Should().Equal("one");
        (await second).Should().Equal("one");
        (await harness.Names("tenants")).Should().Equal("one");
        host.Listings.Should().Be(1);

        time.Advance(StudioSourceRegistry<FakeDataSource, IFakeHost>.ListCacheWindow);
        await harness.Names("tenants");
        host.Listings.Should().Be(2);

        harness.Provider.Invalidate();
        await harness.Names("tenants");
        host.Listings.Should().Be(3, "the refresh asks the host again");
        harness.Provider.Generation.Should().Be(1);
    }

    [Fact]
    public async Task A_listing_that_runs_out_of_time_is_a_failure_of_the_source_and_is_not_remembered()
    {
        ManualTimeProvider time = new();
        FakeHost host = new("one") { Release = new TaskCompletionSource() };
        using Harness harness = new(new ServiceCollection(), new Settings().DatabaseSource("tenants", host), time: time);

        Task<IReadOnlyList<string>> listing = harness.Names("tenants");
        await host.Started.Task.WaitAsync(Token);
        time.Advance(Settings.QueryTimeout);

        StudioSourceTimeoutException timeout = await Assert.ThrowsAsync<StudioSourceTimeoutException>(() => listing);
        timeout.Message.Should().Be("The database source 'tenants' did not list its databases within 30 s.");

        host.Release.SetResult();
        (await harness.Names("tenants")).Should().Equal("one");
        host.Listings.Should().Be(2);
    }

    [Fact]
    public void A_scoped_unkeyed_data_source_is_not_listed_and_the_module_is_told_its_lifetime_once()
    {
        ServiceCollection services = new();
        services.AddScoped(_ => new FakeDataSource());

        using Harness harness = new(services, new Settings(), logger: true);

        harness.Provider.Registrations().Should().BeEmpty();
        harness.Provider.Registrations().Should().BeEmpty();

        harness.Registry.Skipped.Should().Equal("Scoped");
    }

    [Fact]
    public void A_factory_that_resolves_a_scoped_data_source_is_refused()
    {
        ServiceCollection services = new();
        services.AddKeyedScoped<DbDataSource>("k", (_, _) => new FakeDataSource());
        Settings settings = new Settings().DataSource("scoped", sp => (FakeDataSource) sp.GetRequiredKeyedService<DbDataSource>("k"));

        using Harness harness = new(services, settings);

        StoreAvailability availability = harness.Provider.TryResolve(harness.Provider.Find("scoped")!, out _);

        availability.IsAvailable.Should().BeFalse();
        availability.Message.Should().StartWith("DbDataSource under the key 'k' is registered as Scoped, and Data Studio keeps what a source's factory answers");
    }

    [Fact]
    public async Task A_scope_is_completed_through_the_host_and_its_refusals_name_the_module()
    {
        using Harness harness = new(new ServiceCollection(), new Settings().DatabaseSource("tenants", new FakeHost("one", "gone")));
        harness.Provider.TryResolve(harness.Provider.Find("tenants")!, out IStudioSource? source).IsAvailable.Should().BeTrue();
        IReadOnlyList<IStudioDatabase> all = await source!.DatabasesAsync(Token);

        ResolvedSource resolved = await source.CompleteAsync(new StudioScope("tenants", "one", null), all[0], all, Token);
        resolved.Target.Should().Be(new FakeDatabase("one", "handed over one"));

        KeyNotFoundException tenant = await Assert.ThrowsAsync<KeyNotFoundException>(
            async () => await source.CompleteAsync(new StudioScope("tenants", "one", "t"), all[0], all, Token));
        tenant.Message.Should().Be("'t' is not a tenant of data source 'tenants': the Fake module's sources have no tenants.");

        KeyNotFoundException gone = await Assert.ThrowsAsync<KeyNotFoundException>(
            async () => await source.CompleteAsync(new StudioScope("tenants", "gone", null), all[1], all, Token));
        gone.Message.Should().Be("data source 'tenants' no longer has a database named 'gone'.");
    }

    [Fact]
    public void A_modules_registry_logs_a_source_that_will_not_build_under_its_own_category()
    {
        CategoryLog log = new();
        ServiceCollection services = new();
        services.AddSingleton<ILoggerFactory>(_ => LoggerFactory.Create(builder => builder.AddProvider(log)));
        using ServiceProvider root = services.BuildServiceProvider();

        PostgresOptions options = new();
        options.AddDataSource("broken", _ => throw new InvalidOperationException("no such thing"));

        PostgresSourceProvider provider = new(
            Microsoft.Extensions.Options.Options.Create(options),
            new PostgresSourceRegistry(services, root),
            NullLogger<PostgresSourceProvider>.Instance);

        provider.TryResolve(provider.Find("broken")!, out _).IsAvailable.Should().BeFalse();

        log.Lines.Should().Equal(("DataStudio.Postgres.Services.Postgres.PostgresSourceRegistry", 9210));
    }

    // ---- The fake module ----------------------------------------------------------------------------------------

    /// <summary>A data source that connects nowhere: all the base needs of one is its type and whether the module recognises it.</summary>
    private sealed class FakeDataSource(bool ours = true) : DbDataSource
    {
        public bool Ours { get; } = ours;

        public override string ConnectionString => "fake";

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException("The base opens nothing.");
    }

    private interface IFakeHost
    {
        IAsyncEnumerable<string> ListAsync(CancellationToken cancellationToken);
    }

    /// <summary>A host's source: its names, and a gate a test holds the listing at.</summary>
    private sealed class FakeHost(params string[] names) : IFakeHost
    {
        public TaskCompletionSource? Release { get; init; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Listings { get; private set; }

        public async IAsyncEnumerable<string> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Listings++;
            Started.TrySetResult();

            if (Release is not null)
            {
                await Release.Task.WaitAsync(cancellationToken);
            }

            await Task.Yield();

            foreach (string name in names)
            {
                yield return name;
            }
        }
    }

    private sealed record FakeDatabase(string Identity, string HandedOver) : IStudioDatabase
    {
        public string Name => Identity;

        public string Server => string.Empty;

        public DbDataSource? DataSource => null;

        public DbConnection CreateConnection(StudioConnectionUsage usage) => throw new NotSupportedException("The base opens nothing.");
    }

    private sealed class Settings
    {
        public static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(30);

        private readonly List<StudioSourceDefinition<FakeDataSource, IFakeHost>> dataSources = [];
        private readonly List<StudioSourceDefinition<FakeDataSource, IFakeHost>> databaseSources = [];

        public StudioSourceOptions<FakeDataSource, IFakeHost> Options => new(true, dataSources, databaseSources, QueryTimeout);

        public Settings DataSource(string name, FakeDataSource source) => DataSource(name, _ => source);

        public Settings DataSource(string name, Func<FakeDataSource> create) => DataSource(name, _ => create());

        public Settings DataSource(string name, Func<IServiceProvider, FakeDataSource> resolve)
        {
            dataSources.Add(StudioSourceDefinition<FakeDataSource, IFakeHost>.ForDataSource(name, resolve));
            return this;
        }

        public Settings DatabaseSource(string name, IFakeHost host)
        {
            databaseSources.Add(StudioSourceDefinition<FakeDataSource, IFakeHost>.ForDatabaseSource(name, _ => host));
            return this;
        }
    }

    private sealed class FakeRegistry(IServiceCollection services, IServiceProvider root, TimeProvider? time, bool recognise)
        : StudioSourceRegistry<FakeDataSource, IFakeHost>(services, root, time)
    {
        public const string NotOurs = "Not one of the Fake module's.";

        public List<string> Skipped { get; } = [];

        public List<(string Source, int Count, string Reason)> LeftOut { get; } = [];

        protected override bool ResolvesDefaultToRecogniseIt => recognise;

        protected override string? Refusal(FakeDataSource dataSource) => dataSource.Ours ? null : NotOurs;

        protected override IAsyncEnumerable<string> ListDatabasesAsync(IFakeHost source, CancellationToken cancellationToken) =>
            source.ListAsync(cancellationToken);

        protected override void LogDefaultSkipped(ILogger logger, string lifetime) => Skipped.Add(lifetime);

        protected override void LogNamesLeftOut(ILogger logger, StudioLogThrottle? throttle, string sourceKey, int count, string reason) =>
            LeftOut.Add((sourceKey, count, reason));
    }

    private sealed class FakeProvider(Settings settings, FakeRegistry registry, ILogger logger)
        : StudioSourceProvider<FakeDataSource, IFakeHost, string>(registry, logger, null)
    {
        protected override StudioSourceOptions<FakeDataSource, IFakeHost> Options => settings.Options;

        protected override string ModuleName => "Fake";

        protected override IStudioDatabase CreateDatabase(string key, FakeDataSource dataSource) => new FakeDatabase(key, string.Empty);

        protected override ValueTask<string?> HandOverAsync(IFakeHost host, string name, CancellationToken cancellationToken) =>
            ValueTask.FromResult(name == "gone" ? null : "handed over " + name);

        protected override IStudioDatabase CreateHostDatabase(string identity, string handover) => new FakeDatabase(identity, handover);

        protected override string HostFailureWords(Exception exception) => exception.Message;

        protected override string NotBuiltReason(string sourceKey) => "not built";

        protected override string NotListedReason(string sourceKey) => "not listed";
    }

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider root;

        /// <param name="services">The application's registrations.</param>
        /// <param name="settings">What the module's options name.</param>
        /// <param name="recognise">Whether the module resolves the default to recognise it.</param>
        /// <param name="time">The registry's clock.</param>
        /// <param name="logger">Whether the provider's logger is enabled, so that the scan says what it skipped.</param>
        public Harness(IServiceCollection services, Settings settings, bool recognise = false, TimeProvider? time = null, bool logger = false)
        {
            root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            Registry = new FakeRegistry(services, root, time, recognise);
            Provider = new FakeProvider(settings, Registry, logger ? new EnabledLogger() : NullLogger.Instance);
        }

        public FakeRegistry Registry { get; }

        public FakeProvider Provider { get; }

        public async Task<IReadOnlyList<string>> Names(string key)
        {
            Provider.TryResolve(Provider.Find(key)!, out IStudioSource? source).IsAvailable.Should().BeTrue();
            IReadOnlyList<IStudioDatabase> databases = await source!.DatabasesAsync(Token);
            return [.. databases.Select(static x => x.Identity)];
        }

        public void Dispose() => root.Dispose();
    }

    private sealed class EnabledLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }
    }

    /// <summary>Each line's category and event id.</summary>
    private sealed class CategoryLog : ILoggerProvider
    {
        public List<(string Category, int EventId)> Lines { get; } = [];

        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Writer(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Writer(CategoryLog log, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                log.Lines.Add((category, eventId.Id));
                log.Messages.Add(formatter(state, exception));
            }
        }
    }
}
