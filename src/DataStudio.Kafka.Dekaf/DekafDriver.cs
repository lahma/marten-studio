using Dekaf.Compression;
using Dekaf.Compression.Lz4;
using Dekaf.Compression.Snappy;
using Dekaf.Compression.Zstd;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Dekaf;

/// <summary>
/// The Dekaf driver (AGENTS.md D36): the wire over Dekaf, its admin pool, the engine's client logger and the settings reader, made from the engine's options on first use and
/// owned, as one disposable object, by the container that holds the factory. It reads the neutral connection only.
/// </summary>
internal sealed class DekafDriver : IKafkaDriver
{
    /// <summary>The driver's name for messages.</summary>
    public const string DriverName = "Dekaf";

    private readonly KafkaDekafOptions options = new();

    /// <inheritdoc />
    public string Name => DriverName;

    /// <summary>The driver's options, as <c>UseDekaf</c> writes them.</summary>
    public KafkaDekafOptions Options => options;

    /// <inheritdoc />
    public void ValidateOptions(List<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
    }

    /// <inheritdoc />
    public void Validate(string label, KafkaClusterConnection connection, List<string> problems)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(problems);

        if (connection is not KafkaNeutralConnection)
        {
            problems.Add(label + ": the connection was made for another Kafka driver, and the Dekaf driver cannot use it.");
        }
    }

    /// <inheritdoc />
    public IKafkaWireFactory CreateWireFactory(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Dekaf's three codec packages register themselves through a module initializer when their assembly loads, which the docs tell a host not to rely on and the spike showed an
        // accidental JIT load can trigger early or never: register them here, explicitly and idempotently, before any client reads a batch (SPIKE-310 Q5). Gzip is built in.
        CompressionCodecRegistry.Default.AddLz4().AddZstd().AddSnappy();

        KafkaEngineSnapshot snapshot = services.GetRequiredService<KafkaEngineSnapshot>();
        TimeProvider time = services.GetRequiredService<TimeProvider>();
        KafkaEngineLoggers loggers = services.GetRequiredService<KafkaEngineLoggers>();
        DekafClientLoggers clientLoggers = new(loggers);
        TimeSpan retiredWait = snapshot.RequestTimeout + TimeSpan.FromSeconds(1);

        DekafAdminPool admin = new(
            cluster => DekafWireFactory.BuildAdmin(cluster, snapshot.RequestTimeout, clientLoggers),
            time,
            snapshot.AdminIdleTimeout,
            loggers.Clients,
            retiredWait);

        return new DekafWireFactory(admin, snapshot, clientLoggers, loggers);
    }

    /// <inheritdoc />
    public IKafkaClusterSettingsReader CreateSettingsReader(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new DekafSettingsReader(services.GetRequiredService<KafkaEngineSnapshot>());
    }
}
