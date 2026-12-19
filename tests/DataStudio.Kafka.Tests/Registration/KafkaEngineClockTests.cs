using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Windows;
using DataStudio.Kafka.Services;
using DataStudio.Postgres.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.Kafka.Tests.Registration;

/// <summary>
/// Registering Data Studio never changes host behaviour: the Kafka engine registers no <see cref="TimeProvider" /> of its own, and runs on the host's
/// clock whether the host registered it before or after <c>AddKafka()</c>, or on the system clock when it registered none.
/// </summary>
public class KafkaEngineClockTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static void AddStudio(IServiceCollection services)
    {
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddDataStudio().AddKafka(static options => options.AddCluster("primary", new global::Confluent.Kafka.ClientConfig { BootstrapServers = "127.0.0.1:1" }));
    }

    private static async Task<int> ReadsAcrossAnExpiry(IServiceProvider provider, ManualTimeProvider clock)
    {
        KafkaSnapshotCache cache = provider.GetRequiredService<KafkaSnapshotCache>();
        int calls = 0;

        await cache.GetAsync("k", TimeSpan.FromSeconds(1), _ => Task.FromResult(++calls), Ct);
        await cache.GetAsync("k", TimeSpan.FromSeconds(1), _ => Task.FromResult(++calls), Ct);
        clock.Advance(TimeSpan.FromSeconds(2));
        await cache.GetAsync("k", TimeSpan.FromSeconds(1), _ => Task.FromResult(++calls), Ct);

        return calls;
    }

    [Fact]
    public async Task A_host_clock_registered_after_AddKafka_is_the_one_the_container_resolves_and_the_engine_uses()
    {
        ManualTimeProvider clock = new();
        ServiceCollection services = new();
        AddStudio(services);
        services.TryAddSingleton<TimeProvider>(clock);

        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(clock);
        provider.GetRequiredService<KafkaEngineClock>().Time.Should().BeSameAs(clock);
        (await ReadsAcrossAnExpiry(provider, clock)).Should().Be(2, "the snapshot cache expires on the host's clock, not the system's");
    }

    [Fact]
    public async Task A_host_clock_registered_before_AddKafka_is_the_one_the_engine_uses()
    {
        ManualTimeProvider clock = new();
        ServiceCollection services = new();
        services.AddSingleton<TimeProvider>(clock);
        AddStudio(services);

        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(clock);
        provider.GetRequiredService<KafkaEngineClock>().Time.Should().BeSameAs(clock);
        (await ReadsAcrossAnExpiry(provider, clock)).Should().Be(2);
    }

    [Fact]
    public void A_service_the_container_builds_by_injection_is_given_the_host_clock()
    {
        ManualTimeProvider clock = new();
        ServiceCollection services = new();
        AddStudio(services);
        services.TryAddSingleton<TimeProvider>(clock);

        using ServiceProvider provider = services.BuildServiceProvider();

        // The scanner, the diagnostics, the window resolver and the planner are built with ActivatorUtilities and the clock; resolving them proves every other
        // constructor parameter still comes from the container.
        provider.GetRequiredService<IKafkaScanner>().Should().NotBeNull();
        provider.GetRequiredService<IKafkaDiagnostics>().Should().NotBeNull();
        provider.GetRequiredService<WindowResolver>().Should().NotBeNull();
        provider.GetRequiredService<KafkaScanCoordinator>().Should().NotBeNull();
        using IServiceScope scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<KafkaExportService>().Should().NotBeNull();
    }

    [Fact]
    public void With_no_host_clock_the_container_has_no_TimeProvider_and_the_engine_runs_on_the_system_clock()
    {
        ServiceCollection services = new();
        AddStudio(services);

        services.Any(static x => x.ServiceType == typeof(TimeProvider)).Should().BeFalse("registering Data Studio adds no TimeProvider to the host");

        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetService<TimeProvider>().Should().BeNull();
        provider.GetRequiredService<KafkaEngineClock>().Time.Should().BeSameAs(TimeProvider.System);
        provider.GetRequiredService<IKafkaScanner>().Should().NotBeNull();
    }
}
