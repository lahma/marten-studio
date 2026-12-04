using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Sources;

/// <summary>
/// What the SQLite module's sources log (REVIEW-1B, finding 5): each event has its id (9213, shared, or 9751-9752, the module's own; a source that will not build is 9210) and the level the throttle chose - Warning the first
/// time a source and a kind of failure are seen, Debug after that - exactly as the Postgres module's source registry does it.
/// </summary>
public class SqliteSourceLogTests
{
    private sealed record Harness(SqliteSourceProvider Provider, ServiceProvider Services, CapturingLoggerProvider Logs) : IDisposable
    {
        public void Dispose() => Services.Dispose();
    }

    private static Harness Build(Action<IServiceCollection>? register, Action<SqliteOptions>? configure = null)
    {
        CapturingLoggerProvider logs = new();
        ILoggerFactory factory = logs.CreateFactory();

        ServiceCollection collection = new();
        collection.AddSingleton(factory);
        collection.AddSingleton(new StudioLogThrottle());
        register?.Invoke(collection);
        ServiceProvider services = collection.BuildServiceProvider();

        SqliteOptions options = new();
        configure?.Invoke(options);

        SqliteSourceRegistry registry = new(collection, services);
        SqliteSourceProvider provider = new(
            Options.Create(options),
            registry,
            factory.CreateLogger<SqliteSourceProvider>(),
            services.GetRequiredService<StudioLogThrottle>());

        return new Harness(provider, services, logs);
    }

    [Fact]
    public void A_source_that_will_not_build_is_9210_at_warning()
    {
        using Harness harness = Build(null, o => o.AddDataSource("broken", _ => throw new InvalidOperationException("no such thing")));

        StudioSourceRegistration registration = harness.Provider.Registrations()[0];
        harness.Provider.TryResolve(registration, out _).IsAvailable.Should().BeFalse();

        CapturedLine first = harness.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9210).Subject;
        first.Level.Should().Be(LogLevel.Warning);
        first.Message.Should().StartWith("Data Studio could not resolve source broken (").And.EndWith("): no such thing");
    }

    [Fact]
    public void The_throttle_makes_the_second_failure_of_one_source_debug()
    {
        ServiceCollection collection = new();
        CapturingLoggerProvider logs = new();
        ILoggerFactory factory = logs.CreateFactory();
        StudioLogThrottle throttle = new();
        collection.AddSingleton(factory);
        collection.AddSingleton(throttle);
        ServiceProvider services = collection.BuildServiceProvider();
        using ServiceProvider lifetime = services;

        SqliteOptions options = new();
        options.AddDataSource("broken", _ => throw new InvalidOperationException("no such thing"));

        // Two registries over one throttle: the second sees the failure of the same source and kind as already told.
        foreach (int round in new[] { 1, 2 })
        {
            SqliteSourceRegistry registry = new(collection, services);
            SqliteSourceProvider provider = new(Options.Create(options), registry, factory.CreateLogger<SqliteSourceProvider>(), throttle);
            provider.TryResolve(provider.Registrations()[0], out _).IsAvailable.Should().BeFalse("round " + round);
        }

        logs.Lines.Where(static x => x.EventId == 9210).Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug);
    }

    [Fact]
    public void A_default_data_source_that_is_not_a_singleton_is_9751_at_information_once()
    {
        using TempFolder folder = new();
        string cs = TestDatabase.HostString(TestDatabase.Create(folder));

        using Harness harness = Build(c => c.AddScoped<System.Data.Common.DbDataSource>(_ => new SqliteTestDataSource(cs)));

        harness.Provider.Registrations().Should().BeEmpty();
        harness.Provider.Registrations().Should().BeEmpty();

        CapturedLine line = harness.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9751).Subject;
        line.Level.Should().Be(LogLevel.Information);
        line.Message.Should().Contain("registered as Scoped");
    }

    [Fact]
    public async Task Names_a_host_list_left_out_are_9752_counted_a_warning_once_and_debug_after()
    {
        TestDatabaseSource host = new(new Dictionary<string, string> { ["ok"] = "Data Source=a.db", ["bad name"] = "Data Source=a.db", ["also bad"] = "Data Source=a.db" });
        using Harness harness = Build(null, o => o.AddDatabaseSource("tenants", _ => host));

        harness.Provider.TryResolve(harness.Provider.Find("tenants")!, out IStudioSource? source).IsAvailable.Should().BeTrue();
        await source!.DatabasesAsync(CancellationToken.None);

        CapturedLine line = harness.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9752).Subject;
        line.Level.Should().Be(LogLevel.Warning);
        line.Message.Should().Be("Data Studio left 2 of the databases source tenants listed out: they do not match ^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$");

        // The host's list is read again after a minute, and says the same: the same source and reason, so the throttle makes it Debug.
        harness.Provider.Invalidate();
        await source.DatabasesAsync(CancellationToken.None);

        harness.Logs.Lines.Where(static x => x.EventId == 9752).Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug);
    }

    [Fact]
    public void A_host_list_that_cannot_be_read_is_the_shared_9213_a_warning_once_and_debug_after()
    {
        using Harness harness = Build(null, o => o.AddDatabaseSource("tenants", _ => new TestDatabaseSource(new Dictionary<string, string>())));

        harness.Provider.ListFailed("tenants", new InvalidOperationException("the host's list threw"));
        harness.Provider.ListFailed("tenants", new InvalidOperationException("the host's list threw"));

        CapturedLine[] lines = [.. harness.Logs.Lines.Where(static x => x.EventId == 9213)];

        lines.Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug);
        lines[0].Message.Should().Be("Data Studio could not list the databases of source tenants");
    }
}
