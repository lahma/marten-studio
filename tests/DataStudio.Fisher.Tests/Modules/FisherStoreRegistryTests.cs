using Fisher;

using JasperFx.Events;
using JasperFx.Events.Daemon;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// <c>FisherStoreRegistry</c>: the application's stores found in the service collection, built only when somebody asks, matched to the tooling Fisher registers for each, and - above all - never
/// the cause of a file, a directory entry or a <c>-wal</c> on disk.
/// </summary>
public class FisherStoreRegistryTests
{
    [Fact]
    public async Task A_primary_and_a_secondary_store_are_found_resolved_and_matched_with_no_file_on_disk()
    {
        using TempFiles files = new();
        string[] before = files.Entries();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddFisher(options =>
        {
            options.Connection(files.ConnectionStringFor("main.db"));
        });
        services.AddFisherStore<IArchiveStore>(options => options.Connection(files.ConnectionStringFor("archive.db")));

        await using ServiceProvider provider = services.BuildServiceProvider();
        FisherStoreRegistry registry = new(services);

        // Scanned lazily, the default first, and the concrete DocumentStore Fisher also registers is not a store of its own.
        IReadOnlyList<FisherStoreRegistration> registrations = registry.Registrations();
        registrations.Select(static x => x.Key).Should().Equal("default", "IArchiveStore");
        registrations.Select(static x => x.DisplayName).Should().Equal("Default", "Archive Store");
        registry.Find("IARCHIVEstore")!.Key.Should().Be("IArchiveStore", "a key is compared ignoring case");
        registry.Find("nothing").Should().BeNull();
        registry.Find(null).Should().BeNull();

        // Nothing was built by finding them.
        files.Entries().Should().Equal(before);

        List<Uri> subjects = [];

        foreach (FisherStoreRegistration registration in registrations)
        {
            registry.TryResolve(registration, provider, out IDocumentStore? store).IsAvailable.Should().BeTrue();
            store.Should().NotBeNull();

            // Each store is matched to its own tooling by subject, which is what tells two stores of one process apart.
            IEventStore? events = FisherStoreRegistry.FindEventStore(store!, provider);
            events.Should().NotBeNull();
            events!.Subject.Should().Be(FisherStoreRegistry.SubjectOf(store!));
            subjects.Add(events.Subject);
            FisherStoreRegistry.FindDiagnosticsWriter(store!, provider)!.Subject.Should().Be(events.Subject);

            // No daemon is registered in this host, so there is no coordinator to find, and none is built.
            FisherStoreRegistry.FindCoordinator(registration, provider).Should().BeNull();
        }

        subjects.Distinct().Should().HaveCount(2, "two stores of one process are two subjects");

        // Building a store and finding its tooling opened nothing.
        files.Entries().Should().Equal(before, "no file, directory entry, -wal or -shm may appear");
    }

    [Fact]
    public async Task Each_stores_coordinator_is_the_one_the_application_registered_for_it()
    {
        using TempFiles files = new();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddFisher(options => options.Connection(files.ConnectionStringFor("main.db"))).AddAsyncDaemon(DaemonMode.Solo);
        services.AddFisherStore<IArchiveStore>(options => options.Connection(files.ConnectionStringFor("archive.db"))).AddAsyncDaemon(DaemonMode.Solo);

        await using ServiceProvider provider = services.BuildServiceProvider();
        FisherStoreRegistry registry = new(services);

        IProjectionCoordinator? primary = FisherStoreRegistry.FindCoordinator(registry.Find("default")!, provider);
        IProjectionCoordinator? secondary = FisherStoreRegistry.FindCoordinator(registry.Find("IArchiveStore")!, provider);

        primary.Should().NotBeNull();
        secondary.Should().NotBeNull().And.BeAssignableTo<IProjectionCoordinator<IArchiveStore>>();
        secondary.Should().NotBeSameAs(primary, "the secondary store's coordinator is the generic one, registered for its marker");
        files.Entries().Should().BeEmpty("finding a coordinator starts nothing and opens nothing");
    }

    [Theory]
    [InlineData("Main", "main")]
    [InlineData("IArchiveStore", "iarchivestore")]
    [InlineData("My Store!", "my-store")]
    [InlineData("  ", "main")]
    [InlineData("---", "main")]
    public void The_subject_is_the_one_Fisher_gives_its_store(string name, string expected)
    {
        FisherStoreRegistry.Sanitize(name).Should().Be(expected);

        using TempFiles files = new();
        using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(files.ConnectionStringFor("main.db"));
            options.StoreName = name;
        });

        ((IEventStore) store).Subject.Should().Be(FisherStoreRegistry.SubjectOf(store), "the studio's fold of a name is Fisher's own");
    }

    [Fact]
    public void A_store_registered_after_the_registry_was_made_is_found_when_it_is_first_asked_for()
    {
        ServiceCollection services = new();
        FisherStoreRegistry registry = new(services);

        // The studio is registered before the host's own stores: nothing is scanned until a page asks.
        services.AddFisher("Data Source=late.db");

        registry.Registrations().Should().ContainSingle().Which.Key.Should().Be("default");
    }

    [Fact]
    public void A_store_that_will_not_build_is_unavailable_in_the_studios_own_words_and_says_nothing_of_its_connection_string()
    {
        const string Secret = "Data Source=secret-location.db;Password=hunter2";

        ServiceCollection services = new();
        services.AddLogging();
        services.AddFisher(_ => throw new InvalidOperationException(Secret));

        using ServiceProvider provider = services.BuildServiceProvider();
        FisherStoreRegistry registry = new(services);

        StoreAvailability availability = registry.TryResolve(registry.Find("default")!, provider, out IDocumentStore? store);

        store.Should().BeNull();
        availability.IsAvailable.Should().BeFalse();
        availability.Message.Should().Be(FisherWords.StoreCouldNotBeBuilt("InvalidOperationException")).And.NotContain("hunter2").And.NotContain("secret-location");

        // Cached for ten seconds: the second ask does not build again.
        registry.TryResolve(registry.Find("default")!, provider, out _).Should().BeSameAs(availability);
    }

    [Fact]
    public void A_failure_is_logged_with_the_exceptions_type_and_never_its_words()
    {
        const string Secret = "Data Source=secret-location.db;Password=hunter2";

        CapturingLoggerProvider logs = new();
        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
        services.AddFisher(_ => throw new InvalidOperationException(Secret));

        using ServiceProvider provider = services.BuildServiceProvider();
        FisherStoreRegistry registry = new(services);

        _ = registry.TryResolve(registry.Find("default")!, provider, out _);

        string[] lines = logs.Lines;
        lines.Should().ContainSingle().Which.Should().Contain("InvalidOperationException").And.NotContain("hunter2").And.NotContain("secret-location");
    }

    [Fact]
    public void A_disposed_callers_scope_passes_through_and_poisons_nothing()
    {
        using TempFiles files = new();
        CapturingLoggerProvider logs = new();
        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
        services.AddFisher(options => options.Connection(files.ConnectionStringFor("main.db")));

        using ServiceProvider provider = services.BuildServiceProvider();
        FisherStoreRegistry registry = new(services);
        FisherStoreRegistration registration = registry.Find("default")!;

        IServiceScope scope = provider.CreateScope();
        IServiceProvider scoped = scope.ServiceProvider;
        scope.Dispose();

        Action act = () => registry.TryResolve(registration, scoped, out _);

        act.Should().Throw<ObjectDisposedException>().Which.ObjectName.Should().Be(nameof(IServiceProvider));
        logs.Lines.Should().BeEmpty("a disposed caller is not a store failure and is not logged as one");

        using IServiceScope live = provider.CreateScope();
        registry.TryResolve(registration, live.ServiceProvider, out IDocumentStore? store).IsAvailable.Should().BeTrue("the disposed scope cached nothing");
        store.Should().NotBeNull();
    }

    [Fact]
    public void A_disposal_of_another_object_while_building_a_store_is_still_cached_as_a_failure()
    {
        int attempts = 0;
        ServiceCollection services = new();
        services.AddLogging();
        services.AddFisher(_ =>
        {
            attempts++;
            throw new ObjectDisposedException("SomeOtherObject");
        });

        using ServiceProvider provider = services.BuildServiceProvider();
        FisherStoreRegistry registry = new(services);
        FisherStoreRegistration registration = registry.Find("default")!;

        registry.TryResolve(registration, provider, out _).IsAvailable.Should().BeFalse();
        registry.TryResolve(registration, provider, out _).IsAvailable.Should().BeFalse();

        attempts.Should().Be(1, "the failure was cached");
    }

    [Fact]
    public void A_service_that_is_no_store_is_never_listed()
    {
        ServiceCollection services = new();
        // The concrete DocumentStore Fisher registers beside IDocumentStore is the same singleton, not a second store; only a descriptor is made here, nothing is built.
        services.AddSingleton<DocumentStore>(_ => null!);
        services.AddSingleton<object>(new object());
        FisherStoreRegistry registry = new(services);

        registry.Registrations().Should().BeEmpty();
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly List<string> lines = [];

        public string[] Lines
        {
            get
            {
                lock (lines)
                {
                    return [.. lines];
                }
            }
        }

        public ILogger CreateLogger(string categoryName) => new Capture(lines);

        public void Dispose()
        {
        }

        private sealed class Capture(List<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (lines)
                {
                    lines.Add(logLevel + " " + eventId.Id + " " + formatter(state, exception) + (exception is null ? string.Empty : " | " + exception));
                }
            }
        }
    }
}
