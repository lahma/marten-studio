using System.Security.Cryptography.X509Certificates;

using Confluent.Kafka;

using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Core.Windows;

using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Contract;

/// <summary>The Kafka driver a live suite runs the engine on: the contract is one, and it runs on each (D36).</summary>
public enum KafkaDriverKind
{
    /// <summary>Confluent.Kafka, on Kafka 3.9 and 4.4.</summary>
    Confluent,

    /// <summary>Dekaf, on Kafka 4.4 only: Dekaf documents Kafka 4.0 as its floor (the driver reads 3.8 and later).</summary>
    Dekaf,
}

/// <summary>What the engine takes from its shell, for a test.</summary>
internal sealed class TestEngineSettings(TimeSpan catalogTimeToLive) : IKafkaEngineSettings
{
    public TimeSpan CatalogTimeToLive { get; } = catalogTimeToLive;
}

/// <summary>Always hands out the one wire a test gave it, so the engine's real services run over a fake or a live wire.</summary>
internal sealed class SingleWireFactory(IKafkaWire wire) : IKafkaWireFactory
{
    public IKafkaWire Create(KafkaClusterDefinition cluster) => wire;
}

/// <summary>
/// The engine's real container (<c>KafkaEngineRegistration</c>) over one cluster named <c>test</c>, for the contract suites: the same
/// resolver and catalog run over the fake in the fast suite and over a real broker in the live suite. The catalog time-to-live is zero
/// unless a test says otherwise, so a read after a seed really reads.
/// </summary>
internal sealed class EngineHarness : IAsyncDisposable
{
    public const string ClusterKey = "test";

    private EngineHarness(ServiceProvider provider, CapturingLoggerProvider logs, TimeProvider clock)
    {
        Provider = provider;
        Logs = logs;
        Clock = clock;
    }

    public ServiceProvider Provider { get; }

    public CapturingLoggerProvider Logs { get; }

    public TimeProvider Clock { get; }

    public IKafkaWire Wire => Provider.GetRequiredService<KafkaWires>().For(ClusterKey);

    public IKafkaCatalog Catalog => Provider.GetRequiredService<IKafkaCatalog>();

    public IKafkaDiagnostics Diagnostics => Provider.GetRequiredService<IKafkaDiagnostics>();

    public WindowResolver Resolver => Provider.GetRequiredService<WindowResolver>();

    public KafkaEngineOptions Options => Provider.GetRequiredService<KafkaEngineOptions>();

    /// <summary>The engine over a wire a test supplies (the fake).</summary>
    public static EngineHarness ForWire(
        IKafkaWire wire,
        TimeProvider? clock = null,
        TimeSpan? catalogTimeToLive = null,
        Action<KafkaEngineOptions>? configure = null,
        Action<KafkaClusterBuilder>? cluster = null) =>
        Build(new SingleWireFactory(wire), clock, catalogTimeToLive, configure, new ClientConfig { BootstrapServers = "fake:9092" }, cluster);

    /// <summary>The engine over the real Confluent wire, for a live cluster.</summary>
    public static EngineHarness ForClient(
        ClientConfig client,
        TimeSpan? catalogTimeToLive = null,
        Action<KafkaEngineOptions>? configure = null) =>
        Build(null, null, catalogTimeToLive, configure, client, null);

    /// <summary>The engine over the real Dekaf wire, for a live cluster: the neutral connection and <c>UseDekaf()</c>, with the driver's own authentication (<c>AddCluster(key, connection, authentication)</c>) when one is given.</summary>
    public static EngineHarness ForDekaf(
        KafkaConnection connection,
        TimeSpan? catalogTimeToLive = null,
        Action<KafkaEngineOptions>? configure = null,
        X509Certificate2Collection? trustedRoots = null,
        KafkaDekafAuthentication? authentication = null) =>
        Build(null, null, catalogTimeToLive, configure, new ClientConfig(), null, connection, trustedRoots, authentication);

    /// <summary>Adds the cluster of a live suite to the options with the driver it runs on.</summary>
    /// <param name="options">The engine's options.</param>
    /// <param name="client">The broker as a Confluent client configuration.</param>
    /// <param name="connection">The same broker, client-neutral.</param>
    /// <param name="driver">The driver.</param>
    /// <param name="trustedRoots">The roots the Dekaf driver trusts in addition to the system's (its internal seam); <see langword="null" /> for a broker with no TLS.</param>
    /// <param name="authentication">The Dekaf driver's own authentication for the cluster; <see langword="null" /> for the neutral connection alone.</param>
    public static void AddLiveCluster(KafkaEngineOptions options, ClientConfig client, KafkaConnection connection, KafkaDriverKind driver, X509Certificate2Collection? trustedRoots = null, KafkaDekafAuthentication? authentication = null)
    {
        if (driver == KafkaDriverKind.Dekaf)
        {
            options.UseDekaf(o => o.TrustedRoots = trustedRoots);

            if (authentication is not null)
            {
                options.AddCluster(ClusterKey, connection, authentication);
            }
            else
            {
                options.AddCluster(ClusterKey, connection);
            }
        }
        else
        {
            options.AddCluster(ClusterKey, client);
        }
    }

    private static EngineHarness Build(
        IKafkaWireFactory? factory,
        TimeProvider? clock,
        TimeSpan? catalogTimeToLive,
        Action<KafkaEngineOptions>? configure,
        ClientConfig client,
        Action<KafkaClusterBuilder>? cluster,
        KafkaConnection? neutral = null,
        X509Certificate2Collection? trustedRoots = null,
        KafkaDekafAuthentication? authentication = null)
    {
        CapturingLoggerProvider logs = new();
        TimeProvider time = clock ?? TimeProvider.System;

        KafkaEngineOptions options = new();

        if (neutral is not null)
        {
            options.UseDekaf(o => o.TrustedRoots = trustedRoots);

            if (authentication is not null)
            {
                options.AddCluster(ClusterKey, neutral, authentication, cluster);
            }
            else
            {
                options.AddCluster(ClusterKey, neutral, cluster);
            }
        }
        else
        {
            options.AddCluster(ClusterKey, client, cluster);
        }

        configure?.Invoke(options);

        ServiceCollection services = new();
        services.AddSingleton(logs.CreateFactory());
        services.AddSingleton(time);

        if (factory is not null)
        {
            services.AddSingleton(factory);
        }

        KafkaEngineRegistration.Add(services, _ => options, _ => new TestEngineSettings(catalogTimeToLive ?? TimeSpan.Zero));

        return new EngineHarness(services.BuildServiceProvider(), logs, time);
    }

    public ValueTask DisposeAsync() => Provider.DisposeAsync();
}
