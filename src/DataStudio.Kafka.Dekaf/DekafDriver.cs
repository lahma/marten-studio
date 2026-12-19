using System.Reflection;

using Dekaf.Compression;
using Dekaf.Protocol.Records;
using Dekaf.Compression.Lz4;
using Dekaf.Compression.Snappy;
using Dekaf.Compression.Zstd;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Kafka.Dekaf;

/// <summary>
/// The Dekaf driver (AGENTS.md D36): the wire over Dekaf, its admin pool, the engine's client logger and the settings reader, made from the engine's options on first use and
/// owned, as one disposable object, by the container that holds the factory. It reads the neutral connection and the authentication given to its <c>AddCluster</c>.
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

        if (connection is not KafkaNeutralConnection neutral)
        {
            problems.Add(KafkaDekafText.ConnectionForAnotherDriver(label));
            return;
        }

        ValidateSide(label, neutral.Consumer, problems, scan: true);
        ValidateSide(label, neutral.Admin, problems, scan: false);
    }

    /// <summary>
    /// One side of a cluster's connection. A mechanism only a callback completes (GSSAPI, OAuth bearer, MSK IAM) is accepted when the side carries a callback, and refused when it does not; a callback is run on a builder, and
    /// what it built is checked, through Dekaf's public views of the built client, before anything connects (<see cref="DekafCallbackCheck" />): a cluster whose callback would make a client write, or whose built client
    /// cannot be seen, is not listed, and the problem says why in kinds. A side with no callback is not probed at all.
    /// </summary>
    private void ValidateSide(string label, KafkaNeutralEndpoint side, List<string> problems, bool scan)
    {
        if (side.ClientCallback is null)
        {
            if (side.MechanismInCallbacks is { } mechanism)
            {
                problems.Add(KafkaDekafText.MechanismNeedsCallback(label, mechanism));
            }

            return;
        }

        DekafRefusal? refusal;

        try
        {
            if (scan)
            {
                refusal = DekafCallbackCheck.CheckConsumer(DekafClientSettings.ConsumerProbe(side, options.TrustedRoots), NullLoggerFactory.Instance);
            }
            else
            {
                // The probe is built and checked through the public view and never connected; it is disposed at once, quietly: nothing escapes Validate but a refusal.
                refusal = DekafCallbackCheck.CheckAdmin(DekafClientSettings.AdminProbe(side, options.TrustedRoots), NullLoggerFactory.Instance);
            }
        }
        catch (DekafCallbackRefusedException exception)
        {
            refusal = exception.Refusal;
        }

        if (refusal is { Kind: DekafRefusalKind.Threw or DekafRefusalKind.BuildRefused } && DekafAuthentication.Of(side.ClientCallback) is not null)
        {
            problems.Add(KafkaDekafText.AuthenticationRefused(label, scan ? KafkaDekafText.ConsumerClient : KafkaDekafText.AdminClient, refusal.Detail));
        }
        else if (refusal is not null)
        {
            problems.Add(KafkaDekafText.CallbackRefused(label, scan ? KafkaDekafText.ConsumerClient : KafkaDekafText.AdminClient, refusal.Kind, refusal.Detail, LoadedDekafVersion()));
        }
    }

    private static string LoadedDekafVersion() =>
        DekafClientGuard.ReleaseVersion(typeof(global::Dekaf.Kafka).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)?.ToString(3) ?? "unknown";

    /// <inheritdoc />
    public IKafkaWireFactory CreateWireFactory(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        RegisterCodecs(CompressionCodecRegistry.Default);

        KafkaEngineSnapshot snapshot = services.GetRequiredService<KafkaEngineSnapshot>();
        TimeProvider time = services.GetRequiredService<KafkaEngineClock>().Time;
        KafkaEngineLoggers loggers = services.GetRequiredService<KafkaEngineLoggers>();
        DekafClientLoggers clientLoggers = new(loggers);
        TimeSpan retiredWait = snapshot.RequestTimeout + TimeSpan.FromSeconds(1);

        DekafAdminPool admin = new(
            cluster => DekafWireFactory.BuildAdmin(cluster, snapshot.RequestTimeout, clientLoggers, options.TrustedRoots),
            time,
            snapshot.AdminIdleTimeout,
            loggers.Clients,
            retiredWait);

        return new DekafWireFactory(admin, snapshot, clientLoggers, loggers, options.TrustedRoots);
    }

    /// <summary>
    /// Dekaf's three codec packages register themselves through a module initializer when their assembly loads, which the docs tell a host not to rely on and the spike showed an
    /// accidental JIT load can trigger early or never: they are registered here, explicitly, before any client reads a batch (SPIKE-310 Q5). Gzip is built in. The registry is
    /// process-wide and is the host's too (a Wolverine 7 host registers its own Zstd level on it), and <c>Register</c> replaces what is there, so a codec is added only where the registry
    /// has none for its type: registering Data Studio never changes how the host's own producers compress.
    /// </summary>
    /// <param name="registry">The registry; Dekaf's default one in production.</param>
    internal static void RegisterCodecs(CompressionCodecRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        if (!registry.IsSupported(CompressionType.Lz4))
        {
            registry.AddLz4();
        }

        if (!registry.IsSupported(CompressionType.Zstd))
        {
            registry.AddZstd();
        }

        if (!registry.IsSupported(CompressionType.Snappy))
        {
            registry.AddSnappy();
        }
    }

    /// <inheritdoc />
    public IKafkaClusterSettingsReader CreateSettingsReader(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new DekafSettingsReader(services.GetRequiredService<KafkaEngineSnapshot>());
    }
}
