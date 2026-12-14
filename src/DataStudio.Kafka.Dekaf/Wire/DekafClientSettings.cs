using System.Security.Cryptography.X509Certificates;
using System.Text;

using Dekaf.Admin;
using Dekaf.Consumer;
using Dekaf.Security;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;

using Microsoft.Extensions.Logging;

using DekafAutoOffsetReset = Dekaf.Consumer.AutoOffsetReset;
using DekafIsolationLevel = Dekaf.Protocol.Messages.IsolationLevel;
using DekafConsumerBuilder = Dekaf.ConsumerBuilder<string, byte[]>;
using DekafKafka = Dekaf.Kafka;
using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>One side of a cluster's connection as Dekaf's builders are given it: the neutral connection split into what a builder takes (D37: nothing else of a host's is carried).</summary>
/// <param name="BootstrapServers">The servers, one entry each, as Dekaf reads them (<see cref="DekafServers.Normalize" />): <c>host:port</c>, the scheme and trailing slash of a URI-form address dropped.</param>
/// <param name="ClientId">The client id: the host's, or <c>dekaf</c>, ending in <c>.data-studio</c>.</param>
/// <param name="UseTls">Whether the connection is TLS with the system's trust.</param>
/// <param name="Sasl">The SASL mechanism.</param>
/// <param name="Username">The SASL user name.</param>
/// <param name="Password">The SASL password; never printed.</param>
/// <param name="Callback">The host's builder callback for this client, carried by the cluster's source (<c>KafkaNeutralEndpoint.ClientCallback</c>) and run by the builders below between the connection and the driver's overrides; <see langword="null" /> for a cluster that has none.</param>
internal sealed record DekafEndpoint(IReadOnlyList<string> BootstrapServers, string ClientId, bool UseTls, KafkaSaslMechanism Sasl, string? Username, string? Password, Delegate? Callback = null)
{
    /// <summary>Prints the members the compiler would, except the password.</summary>
    /// <param name="builder">The text being built.</param>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("BootstrapServers = ").Append(string.Join(',', BootstrapServers))
            .Append(", ClientId = ").Append(ClientId)
            .Append(", UseTls = ").Append(UseTls)
            .Append(", Sasl = ").Append(Sasl)
            .Append(", Username = ").Append(Username);

        if (Password is not null)
        {
            builder.Append(", Password = set");
        }

        if (Callback is not null)
        {
            builder.Append(", Callback = set");
        }

        return true;
    }

    /// <summary>The SASL mechanism as Dekaf names it.</summary>
    internal DekafSaslMechanism DekafSasl => Sasl switch
    {
        KafkaSaslMechanism.Plain => DekafSaslMechanism.Plain,
        KafkaSaslMechanism.ScramSha256 => DekafSaslMechanism.ScramSha256,
        KafkaSaslMechanism.ScramSha512 => DekafSaslMechanism.ScramSha512,
        _ => DekafSaslMechanism.None,
    };
}

/// <summary>
/// What the Dekaf admin client is built from (D37, SPIKE-310 Q1, 370-D): the endpoint, the engine's own request timeout, <b>no topic auto-creation</b> (Dekaf's metadata layer creates a topic on a single-topic
/// metadata request by default), <b>no client telemetry</b> (<see cref="MetricsPush" />) and Dekaf's own metadata refresh interval, all said on Dekaf's builder, which since Dekaf 1.31.0 can say each of them.
/// Every cluster is built the same way, with a callback or without one (<see cref="DekafCallbackCheck.BuildAdmin" />).
/// </summary>
/// <param name="Endpoint">The connection.</param>
/// <param name="RequestTimeoutMs">The engine's request timeout, which Dekaf's own does not honour on a connection that never opens: every call runs under a deadline of its own as well.</param>
/// <param name="TrustedRoots">The roots a TLS connection trusts in addition to the system's: <see langword="null" /> except in the live suite (<see cref="DekafTrust" />).</param>
internal sealed record DekafAdminSettings(DekafEndpoint Endpoint, int RequestTimeoutMs, X509Certificate2Collection? TrustedRoots = null)
{
    /// <summary>Never push client metrics (KIP-714, D37): <c>AdminClientOptions.EnableMetricsPush</c> is false, so the client sends no <c>GetTelemetrySubscriptions</c> and no <c>PushTelemetry</c> request.</summary>
    public static bool MetricsPush => false;

    /// <summary>Never create a topic: Dekaf's <c>WithAllowAutoTopicCreation(false)</c>, set last so that a callback's <c>true</c> is replaced.</summary>
    public static bool AllowAutoTopicCreation => false;

    /// <summary>
    /// Dekaf 1.31.0's default of the metadata refresh interval (<c>_metadataMaxAge ?? TimeSpan.FromMinutes(15)</c> in its builder), set last: a callback's shorter one would make the background refresh poll the broker.
    /// </summary>
    public static TimeSpan MetadataMaxAge => TimeSpan.FromMinutes(15);

    /// <summary>How long a connection of this client may sit unused before it is closed here, below what a managed service closes at (<see cref="DekafConnectionSettings.IdleClose" />).</summary>
    public static TimeSpan ConnectionsMaxIdle => DekafConnectionSettings.IdleClose;

    /// <summary>The engine's request timeout as Dekaf's builder takes it.</summary>
    public TimeSpan RequestTimeout => TimeSpan.FromMilliseconds(RequestTimeoutMs);

    /// <summary>The first wait before this client reconnects to a broker, never longer than a call's deadline (<see cref="DekafConnectionSettings.ReconnectBackoffFor" />).</summary>
    public TimeSpan ReconnectBackoff => DekafConnectionSettings.ReconnectBackoffFor(RequestTimeout);

    /// <summary>The longest wait between two reconnects, never longer than a call's deadline (<see cref="DekafConnectionSettings.ReconnectBackoffMaxFor" />).</summary>
    public TimeSpan ReconnectBackoffMax => DekafConnectionSettings.ReconnectBackoffMaxFor(RequestTimeout);

    /// <summary>
    /// The admin builder, in the order that makes the driver's settings the last word: the neutral connection (servers, TLS, PLAIN or SCRAM), then the cluster's callback when it has one, then the overrides
    /// (client id, no metrics push, the engine's request timeout, no auto-creation, Dekaf's metadata refresh interval, the idle close, the reconnect backoffs and the engine's logger), and, for a cluster with a callback, the driver's own
    /// client-state listener (<see cref="DekafNoClientState" />), so that no listener of the host's runs on this client. The driver never applies its
    /// SASL after the callback, which would clobber a callback's OAuth or MSK IAM. A cluster with no callback takes the same path with no callback.
    /// </summary>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    /// <exception cref="DekafCallbackRefusedException">The callback is not an <c>Action</c> of <see cref="AdminClientBuilder" />.</exception>
    public AdminClientBuilder CreateBuilder(ILoggerFactory loggerFactory)
    {
        AdminClientBuilder builder = DekafKafka.CreateAdminClient().WithBootstrapServers([.. Endpoint.BootstrapServers]);

        if (DekafTrust.ConfigFor(Endpoint, TrustedRoots) is { } tls)
        {
            builder = builder.UseTls(tls);
        }
        else if (Endpoint.UseTls)
        {
            builder = builder.UseTls();
        }

        builder = Endpoint.Sasl switch
        {
            KafkaSaslMechanism.Plain => builder.WithSaslPlain(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            KafkaSaslMechanism.ScramSha256 => builder.WithSaslScramSha256(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            KafkaSaslMechanism.ScramSha512 => builder.WithSaslScramSha512(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            _ => builder,
        };

        if (Endpoint.Callback is { } callback)
        {
            (callback as Action<AdminClientBuilder> ?? throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.WrongType)))(builder);
        }

        AdminClientBuilder overridden = builder
            .WithClientId(Endpoint.ClientId)
            .WithMetricsPush(MetricsPush)
            .WithRequestTimeout(RequestTimeout)
            .WithAllowAutoTopicCreation(AllowAutoTopicCreation)
            .WithMetadataMaxAge(MetadataMaxAge)
            .WithLoggerFactory(loggerFactory)
            .WithConnectionsMaxIdle(ConnectionsMaxIdle)
            .WithReconnectBackoff(ReconnectBackoff)
            .WithReconnectBackoffMax(ReconnectBackoffMax);

        // A cluster with no callback has no listener to replace, so it is built with none. A callback's own is replaced last (D37).
        return Endpoint.Callback is null ? overridden : overridden.WithClientStateListener(DekafNoClientState.Instance);
    }
}

/// <summary>
/// What a scan consumer is built from (D37, SPIKE-310 Q2): <b>no group id at all</b> (nothing to commit, no coordinator asked), explicit offsets only (the reader never calls an assign
/// without them), <see cref="AutoOffsetReset" /> of <c>None</c> so that an offset deleted during a scan is reported and never skipped, no topic auto-creation, an explicit isolation
/// level, partition end, the engine's fetch and queue sizes always (Dekaf's defaults prefetch 143 MiB), <b>no client telemetry</b> (<see cref="MetricsPush" />), the engine's logger, and no interceptor and no builder
/// delegate of the host's.
/// </summary>
/// <param name="Endpoint">The connection.</param>
/// <param name="Isolation">The isolation level.</param>
/// <param name="FetchMaxBytes">The ceiling on one fetch.</param>
/// <param name="MaxPartitionFetchBytes">The ceiling on one partition's share of a fetch.</param>
/// <param name="QueuedMaxMessagesKbytes">The prefetch queue's size.</param>
/// <param name="ApiTimeout">How long the consumer's own operations (the first connection, a metadata lookup) may take: the engine's request timeout.</param>
/// <param name="BootstrapResolveTimeout">How long a name that does not resolve is tried: the engine's request timeout.</param>
/// <param name="TrustedRoots">The roots a TLS connection trusts in addition to the system's: <see langword="null" /> except in the live suite (<see cref="DekafTrust" />).</param>
internal sealed record DekafConsumerSettings(
    DekafEndpoint Endpoint,
    WireIsolation Isolation,
    int FetchMaxBytes,
    int MaxPartitionFetchBytes,
    int QueuedMaxMessagesKbytes,
    TimeSpan ApiTimeout,
    TimeSpan BootstrapResolveTimeout,
    X509Certificate2Collection? TrustedRoots = null)
{
    /// <summary>No group: the consumer never joins, subscribes or commits.</summary>
    public static string? GroupId => null;

    /// <summary>The only mode that reports a deleted offset; <c>Earliest</c> and <c>Latest</c> would reposition silently, which D38 forbids.</summary>
    public static DekafAutoOffsetReset AutoOffsetReset => DekafAutoOffsetReset.None;

    /// <summary>Never create a topic.</summary>
    public static bool AllowAutoCreateTopics => false;

    /// <summary>No group instance id either: set last on a cluster with a callback, so that one a callback set is cleared.</summary>
    public static string? GroupInstanceId => null;

    /// <summary>Never push client metrics (KIP-714, D37): Dekaf's <c>WithMetricsPush(false)</c> (1.30.0), which sends no <c>GetTelemetrySubscriptions</c> and no <c>PushTelemetry</c> request.</summary>
    public static bool MetricsPush => false;

    /// <summary>The engine must know a partition ran out.</summary>
    public static bool PartitionEof => true;

    /// <summary>How long a connection of this consumer may sit unused before it is closed here (<see cref="DekafConnectionSettings.IdleClose" />).</summary>
    public static TimeSpan ConnectionsMaxIdle => DekafConnectionSettings.IdleClose;

    /// <summary>The first wait before this consumer reconnects to a broker, never longer than a call's deadline.</summary>
    public TimeSpan ReconnectBackoff => DekafConnectionSettings.ReconnectBackoffFor(ApiTimeout);

    /// <summary>The longest wait between two reconnects, never longer than a call's deadline.</summary>
    public TimeSpan ReconnectBackoffMax => DekafConnectionSettings.ReconnectBackoffMaxFor(ApiTimeout);

    /// <summary>The isolation level as Dekaf names it.</summary>
    public DekafIsolationLevel DekafIsolation => Isolation == WireIsolation.ReadCommitted ? DekafIsolationLevel.ReadCommitted : DekafIsolationLevel.ReadUncommitted;

    /// <summary>Dekaf's <c>ConsumerOptions.PrefetchPipelineDepth</c> default, set last so that a callback's deeper pipeline is replaced.</summary>
    public static int PrefetchPipelineDepth => 3;

    /// <summary>Dekaf's <c>ConsumerOptions.ConnectionsPerBroker</c> default.</summary>
    public static int ConnectionsPerBroker => 2;

    /// <summary>Dekaf's <c>ConsumerOptions.MaxConnectionsPerBroker</c> default, which adaptive connection scaling stays under.</summary>
    public static int MaxConnectionsPerBroker => 4;

    /// <summary>Dekaf's <c>ConsumerOptions.FetchBufferMemoryBytes</c> default (100 MiB), which must cover one fetch.</summary>
    public static long DefaultFetchBufferMemoryBytes => 100L * 1024 * 1024;

    /// <summary>Dekaf's <c>ConsumerOptions.CheckCrcs</c> default: the CRC of every batch is checked, which a callback's <c>ForHighThroughput()</c> turns off.</summary>
    public static bool CheckCrcs => true;

    /// <summary>
    /// Dekaf's <c>ConsumerOptions.MaxDecompressedBatchBytes</c> default (100 MiB, as librdkafka; Dekaf 1.34.0), set last so that a callback cannot raise what one record batch may decompress to in a scan's memory. Dekaf keeps the default
    /// in an internal constant, so this is the driver's own copy, and <c>DekafOverridesTests</c> reads Dekaf's from a built consumer and requires the two to be equal. A batch over it makes the driver stop reading that partition (<see cref="DekafErrors.BatchTooLargeCode" />),
    /// which the scan reports as could not be read: the batch is neither read nor skipped.
    /// </summary>
    public static int MaxDecompressedBatchBytes => 100 * 1024 * 1024;

    /// <summary>
    /// Dekaf's <c>ConsumerOptions.QueuedMinMessages</c> default (100,000), set last so that a callback cannot turn prefetch off under a scan (<c>1</c>, the old default, does that, and below Dekaf 1.35.0 can deliver offsets twice after a
    /// resume). Dekaf keeps the default in an internal constant, so this is the driver's own copy, and <c>DekafOverridesTests</c> reads Dekaf's from a built consumer and requires the two to be equal.
    /// </summary>
    public static int QueuedMinMessages => 100_000;

    /// <summary>
    /// Dekaf's default of the metadata refresh interval (<c>_metadataMaxAge ?? TimeSpan.FromMinutes(15)</c> in its builder), set last when a callback is present: the builder keeps it outside
    /// <c>ConsumerOptions</c>, so no view shows a callback's shorter one, which would only cost more metadata reads.
    /// </summary>
    public static TimeSpan MetadataMaxAge => TimeSpan.FromMinutes(15);

    /// <summary>
    /// The adaptive fetch sizing a cluster with a callback is built with: every bound is the engine's own size, so the sizer has nothing to grow or shrink into and D41's bound holds exactly as for a cluster with
    /// no callback, whatever the callback asked (<c>ForHighThroughput()</c> turns adaptive sizing on, and no builder call turns it off: Dekaf's sizer clamps every step to its bounds, and its validation accepts
    /// minimum = initial = maximum). A cluster with no callback is built with Dekaf's default, which is off.
    /// </summary>
    public AdaptiveFetchSizingOptions AdaptiveFetchSizing => new()
    {
        MinPartitionFetchBytes = MaxPartitionFetchBytes,
        InitialPartitionFetchBytes = MaxPartitionFetchBytes,
        MaxPartitionFetchBytes = MaxPartitionFetchBytes,
        MinFetchMaxBytes = FetchMaxBytes,
        InitialFetchMaxBytes = FetchMaxBytes,
        MaxFetchMaxBytes = FetchMaxBytes,
    };

    /// <summary>The aggregate raw fetch memory: Dekaf's default, or one fetch when the engine's is larger.</summary>
    public long FetchBufferMemoryBytes => Math.Max(DefaultFetchBufferMemoryBytes, FetchMaxBytes);

    /// <summary>
    /// The scan consumer's builder, in the order that makes the driver's settings the last word (Wolverine's own order is options, logger, callbacks): the <b>neutral connection</b> (servers, TLS, PLAIN or SCRAM), then
    /// the cluster's <b>callback</b> when it has one, then the <b>overrides</b>. The driver never applies its SASL after the callback, which would clobber a callback's OAuth or MSK IAM. The consumer is a
    /// <c>ConsumerBuilder&lt;string, byte[]&gt;</c>, the type a Wolverine callback is written for; the scan reads raw batches and never deserializes, so a callback's deserializers are never called.
    /// A cluster with no callback gets the neutral connection and the overrides and nothing else, as before.
    /// </summary>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    /// <exception cref="DekafCallbackRefusedException">The callback is not an <c>Action</c> of <c>ConsumerBuilder&lt;string, byte[]&gt;</c>.</exception>
    public DekafConsumerBuilder CreateBuilder(ILoggerFactory loggerFactory)
    {
        DekafConsumerBuilder builder = DekafKafka.CreateConsumer<string, byte[]>().WithBootstrapServers([.. Endpoint.BootstrapServers]);

        if (DekafTrust.ConfigFor(Endpoint, TrustedRoots) is { } tls)
        {
            builder = builder.UseTls(tls);
        }
        else if (Endpoint.UseTls)
        {
            builder = builder.UseTls();
        }

        builder = Endpoint.Sasl switch
        {
            KafkaSaslMechanism.Plain => builder.WithSaslPlain(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            KafkaSaslMechanism.ScramSha256 => builder.WithSaslScramSha256(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            KafkaSaslMechanism.ScramSha512 => builder.WithSaslScramSha512(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            _ => builder,
        };

        if (Endpoint.Callback is { } callback)
        {
            (callback as Action<DekafConsumerBuilder> ?? throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.WrongType)))(builder);
        }

        DekafConsumerBuilder overridden = builder
            .WithClientId(Endpoint.ClientId)
            .WithAutoOffsetReset(AutoOffsetReset)
            .WithAllowAutoCreateTopics(AllowAutoCreateTopics)
            .WithMetricsPush(MetricsPush)
            .WithIsolationLevel(DekafIsolation)
            .WithPartitionEof(PartitionEof)
            .WithFetchMaxBytes(FetchMaxBytes)
            .WithMaxPartitionFetchBytes(MaxPartitionFetchBytes)
            .WithQueuedMaxMessagesKbytes(QueuedMaxMessagesKbytes)
            .WithPrefetchPipelineDepth(PrefetchPipelineDepth)
            .WithConnectionsPerBroker(ConnectionsPerBroker)
            .WithAdaptiveConnections(MaxConnectionsPerBroker)
            .WithFetchBufferMemory(FetchBufferMemoryBytes)
            .WithCheckCrcs(CheckCrcs)
            .WithMaxDecompressedBatchBytes(MaxDecompressedBatchBytes)
            .WithQueuedMinMessages(QueuedMinMessages)
            .WithDefaultApiTimeout(ApiTimeout)
            .WithBootstrapResolveTimeout(BootstrapResolveTimeout)
            .WithConnectionsMaxIdle(ConnectionsMaxIdle)
            .WithReconnectBackoff(ReconnectBackoff)
            .WithReconnectBackoffMax(ReconnectBackoffMax)
            .WithLoggerFactory(loggerFactory);

        // A cluster with no callback has nothing to replace, so it is built exactly as before. A callback's last-word replacements follow.
        return Endpoint.Callback is null
            ? overridden
            : overridden
                .WithRebalanceListener(DekafNoRebalance.Instance)
                .WithClientStateListener(DekafNoClientState.Instance)
                .WithAdaptiveFetchSizing(AdaptiveFetchSizing)
                .WithMetadataMaxAge(MetadataMaxAge)

                // The one setting no public view shows: a group instance id is read only inside a group join, and the check refuses a group id, so it could do nothing; it is cleared anyway, since
                // WithGroupInstanceId of Dekaf 1.31.0 takes null (its body stores the value without a check), so that nothing a callback set about a group survives (370-D decision 4).
                .WithGroupInstanceId(GroupInstanceId!);
    }
}

/// <summary>
/// How long the driver's connections live and how patiently they come back (310-E, #109 7). Managed Kafka services count connections and some close an idle one after four minutes, so every client the driver builds
/// (the admin client and each scan consumer) closes its own idle connection after three, and reconnects after a failure with a backoff that starts at 500 ms and doubles to 10 s, never
/// longer than a call's deadline, so that a client whose broker is away neither hammers it nor waits past the call that is waiting on it.
/// </summary>
internal static class DekafConnectionSettings
{
    /// <summary>An idle connection is closed after this long: below the four minutes some managed services cut at.</summary>
    public static readonly TimeSpan IdleClose = TimeSpan.FromMinutes(3);

    /// <summary>The first reconnect backoff.</summary>
    public static readonly TimeSpan ReconnectBackoffStart = TimeSpan.FromMilliseconds(500);

    /// <summary>The longest reconnect backoff.</summary>
    public static readonly TimeSpan ReconnectBackoffCeiling = TimeSpan.FromSeconds(10);

    /// <summary>The first reconnect backoff for a call deadline: <see cref="ReconnectBackoffStart" />, or the deadline when that is shorter.</summary>
    /// <param name="deadline">The engine's request timeout.</param>
    public static TimeSpan ReconnectBackoffFor(TimeSpan deadline) => deadline < ReconnectBackoffStart ? deadline : ReconnectBackoffStart;

    /// <summary>The longest reconnect backoff for a call deadline: <see cref="ReconnectBackoffCeiling" />, or the deadline when that is shorter.</summary>
    /// <param name="deadline">The engine's request timeout.</param>
    public static TimeSpan ReconnectBackoffMaxFor(TimeSpan deadline) => deadline < ReconnectBackoffCeiling ? deadline : ReconnectBackoffCeiling;
}

/// <summary>
/// The one place a connection's TLS configuration is made from a trust (310-E, #109 10). With no trust (a host's, always) it is <see langword="null" />, so Dekaf uses its default, the system's roots, exactly as before; with
/// one (the live suite's own CA, by <c>KafkaDekafOptions.TrustedRoots</c>, which is internal) it is trusted for the connections that use TLS in addition to the system's roots (Dekaf builds its own chain only when the system's validation reports a chain error), and the chain and the host name are still validated.
/// </summary>
internal static class DekafTrust
{
    /// <summary>The TLS configuration of an endpoint's clients, or <see langword="null" /> when they use Dekaf's default.</summary>
    /// <param name="endpoint">The connection.</param>
    /// <param name="roots">The trusted roots, when the live suite gave any.</param>
    public static TlsConfig? ConfigFor(DekafEndpoint endpoint, X509Certificate2Collection? roots) =>
        endpoint.UseTls && roots is { Count: > 0 } ? new TlsConfig { CaCertificateCollection = roots } : null;
}

/// <summary>Builds the settings of the engine's own clients from a cluster's neutral connection (D37).</summary>
internal static class DekafClientSettings
{
    private const int MaxClientIdLength = 255;
    private const int PartitionFetchBytes = 1024 * 1024;

    /// <summary>The scan consumer's settings.</summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="readerOptions">The scan's isolation and limits.</param>
    /// <param name="requestTimeout">The engine's request timeout.</param>
    /// <param name="trustedRoots">The roots a TLS connection trusts in addition to the system's; <see langword="null" /> outside the live suite.</param>
    public static DekafConsumerSettings Consumer(KafkaClusterDefinition cluster, WireReaderOptions readerOptions, TimeSpan requestTimeout, X509Certificate2Collection? trustedRoots = null)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        ArgumentNullException.ThrowIfNull(readerOptions);

        return new DekafConsumerSettings(
            ConsumerEndpoint(cluster),
            readerOptions.Isolation,
            readerOptions.Limits.FetchBytes,
            Math.Min(PartitionFetchBytes, readerOptions.Limits.FetchBytes),
            readerOptions.Limits.QueueKilobytes,
            requestTimeout,
            requestTimeout,
            trustedRoots);
    }

    /// <summary>The admin client's settings.</summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="requestTimeout">The engine's request timeout.</param>
    /// <param name="trustedRoots">The roots a TLS connection trusts in addition to the system's; <see langword="null" /> outside the live suite.</param>
    public static DekafAdminSettings Admin(KafkaClusterDefinition cluster, TimeSpan requestTimeout, X509Certificate2Collection? trustedRoots = null)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        return new DekafAdminSettings(AdminEndpoint(cluster), (int) requestTimeout.TotalMilliseconds, trustedRoots);
    }

    /// <summary>The scan side of the cluster's connection.</summary>
    /// <param name="cluster">The cluster.</param>
    public static DekafEndpoint ConsumerEndpoint(KafkaClusterDefinition cluster) => Endpoint(NeutralOf(cluster).Consumer);

    /// <summary>The metadata side of the cluster's connection.</summary>
    /// <param name="cluster">The cluster.</param>
    public static DekafEndpoint AdminEndpoint(KafkaClusterDefinition cluster) => Endpoint(NeutralOf(cluster).Admin);

    /// <summary>
    /// <c>{host client.id, or "dekaf"}.data-studio</c>, each character outside <c>[A-Za-z0-9._-]</c> replaced by <c>-</c>, at most 255 characters, so that broker metrics and
    /// client-id quotas tell the studio apart.
    /// </summary>
    /// <param name="hostClientId">The host's client id, when it set one.</param>
    public static string ClientId(string? hostClientId)
    {
        string host = string.IsNullOrWhiteSpace(hostClientId) ? "dekaf" : hostClientId;
        StringBuilder id = new(host.Length + 13);

        foreach (char c in host + ".data-studio")
        {
            id.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        }

        return id.Length > MaxClientIdLength ? id.ToString(id.Length - MaxClientIdLength, MaxClientIdLength) : id.ToString();
    }

    /// <summary>The cluster's neutral connection: the only form this driver reads, which <c>Validate</c> enforces at startup.</summary>
    /// <param name="cluster">The cluster.</param>
    /// <exception cref="InvalidOperationException">The connection is another driver's native form.</exception>
    public static KafkaNeutralConnection NeutralOf(KafkaClusterDefinition cluster) =>
        cluster.Connection as KafkaNeutralConnection
        ?? throw new InvalidOperationException("The cluster's connection is another Kafka driver's: the Dekaf driver cannot use it.");

    private static DekafEndpoint Endpoint(KafkaNeutralEndpoint side) => new(
        DekafServers.NormalizeList(side.BootstrapServers),
        ClientId(side.ClientId),
        side.UseTls,
        side.SaslMechanism,
        side.SaslMechanism == KafkaSaslMechanism.None ? null : side.SaslUsername,
        side.SaslMechanism == KafkaSaslMechanism.None ? null : side.SaslPassword,
        side.ClientCallback);

    /// <summary>The scan consumer's settings of one side of a connection, with the limits and timeout the driver validates a callback under (a probe never connects).</summary>
    /// <param name="side">The scan side of the neutral connection.</param>
    /// <param name="trustedRoots">The roots a TLS connection trusts in addition to the system's; <see langword="null" /> outside the live suite.</param>
    public static DekafConsumerSettings ConsumerProbe(KafkaNeutralEndpoint side, X509Certificate2Collection? trustedRoots)
    {
        KafkaScanLimits limits = new();
        TimeSpan timeout = TimeSpan.FromSeconds(10);

        return new DekafConsumerSettings(Endpoint(side), WireIsolation.ReadCommitted, limits.FetchBytes, Math.Min(PartitionFetchBytes, limits.FetchBytes), limits.QueueKilobytes, timeout, timeout, trustedRoots);
    }

    /// <summary>The admin client's settings of one side of a connection, for validating a callback.</summary>
    /// <param name="side">The metadata side of the neutral connection.</param>
    /// <param name="trustedRoots">The roots a TLS connection trusts in addition to the system's; <see langword="null" /> outside the live suite.</param>
    public static DekafAdminSettings AdminProbe(KafkaNeutralEndpoint side, X509Certificate2Collection? trustedRoots) =>
        new(Endpoint(side), (int) TimeSpan.FromSeconds(10).TotalMilliseconds, trustedRoots);
}
