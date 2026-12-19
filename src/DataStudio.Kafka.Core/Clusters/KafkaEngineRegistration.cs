using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Core.Windows;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.Kafka.Core.Clusters;

/// <summary>
/// The engine's registrations (decision 2.5): singletons only. No hosted service, no startup filter, nothing resolved here and nothing
/// connected: a client is created by the first call that needs it. The Kafka module calls <see cref="Add" />; tests call it directly, putting a
/// fake <see cref="IKafkaWireFactory" /> first.
/// </summary>
internal static class KafkaEngineRegistration
{
    /// <summary>Adds the engine to <paramref name="services" />.</summary>
    /// <param name="services">The container.</param>
    /// <param name="options">The engine options, as the shell builds them.</param>
    /// <param name="settings">What the engine takes from its shell.</param>
    public static IServiceCollection Add(
        IServiceCollection services,
        Func<IServiceProvider, KafkaEngineOptions> options,
        Func<IServiceProvider, IKafkaEngineSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);

        services.TryAddSingleton(static provider => KafkaEngineClock.Resolve(provider));
        services.TryAddSingleton(options);
        services.TryAddSingleton(settings);
        services.TryAddSingleton<KafkaEngineLoggers>();

        // Built on first use, and given the container so that a cluster source (D43) is run then, after the host has started, and not at the
        // options delegate. Everything it needs that is registered here is resolved lazily by the sources themselves.
        services.TryAddSingleton(static provider =>
            new KafkaClusterRegistry(provider.GetRequiredService<KafkaEngineOptions>(), provider));

        // The client is the driver's (D36), chosen by the host with UseConfluent() or the driver package's AddCluster. Each is made by the driver from the
        // options on first use, so a factory a test registered first (the fake broker's) wins, and the container owns - and disposes - what the driver made.
        services.TryAddSingleton(static provider => DriverOf(provider).CreateWireFactory(provider));
        services.TryAddSingleton(static provider => DriverOf(provider).CreateSettingsReader(provider));

        // The options are validated once, by the registry, and read from this snapshot only (REVIEW-ENG-A 8).
        services.TryAddSingleton(static provider => provider.GetRequiredService<KafkaClusterRegistry>().Settings);

        services.TryAddSingleton(static provider => new KafkaLogOnce(provider.GetRequiredService<KafkaEngineClock>().Time));

        services.TryAddSingleton<KafkaWires>();
        services.TryAddSingleton(static provider => new KafkaSnapshotCache(provider.GetRequiredService<KafkaEngineClock>().Time));
        services.TryAddSingleton(static provider => new KafkaThroughputSamples(provider.GetRequiredService<KafkaEngineClock>().Time));
        services.TryAddSingleton<KafkaWireReads>();
        services.TryAddSingleton<IKafkaCatalog, KafkaCatalog>();

        // The host's own read of what the pages read (D50): public, resolved by host code, never by a page.
        services.TryAddSingleton<IKafkaDiagnostics>(static provider => KafkaEngineClock.Create<DataStudio.Kafka.Core.Diagnostics.KafkaDiagnostics>(provider));
        services.TryAddSingleton(static provider => KafkaEngineClock.Create<WindowResolver>(provider));

        DataStudio.Kafka.Core.Scanning.ScanningRegistration.Add(services);
        return services;
    }

    /// <summary>
    /// The driver the options chose. A host with no cluster and no source needs none, so what is made without one refuses at its first use, with the
    /// sentence the options' validation says at startup.
    /// </summary>
    private static IKafkaDriver DriverOf(IServiceProvider provider) =>
        provider.GetRequiredService<KafkaEngineOptions>().Driver ?? NoDriver.Instance;

    /// <summary>The stand-in when no driver was chosen: it never reaches a cluster and says why.</summary>
    private sealed class NoDriver : IKafkaDriver, IKafkaWireFactory, IKafkaClusterSettingsReader
    {
        public static readonly NoDriver Instance = new();

        public string Name => "none";

        public IKafkaWireFactory CreateWireFactory(IServiceProvider services) => this;

        public IKafkaClusterSettingsReader CreateSettingsReader(IServiceProvider services) => this;

        public void ValidateOptions(List<string> problems)
        {
        }

        public void Validate(string label, KafkaClusterConnection connection, List<string> problems)
        {
        }

        public IKafkaWire Create(KafkaClusterDefinition cluster) => throw new InvalidOperationException(KafkaEngineText.NoDriver);

        public KafkaClusterSettingsView Read(KafkaClusterDefinition definition) => throw new InvalidOperationException(KafkaEngineText.NoDriver);
    }
}
