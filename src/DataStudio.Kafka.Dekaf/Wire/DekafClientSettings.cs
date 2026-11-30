using System.Security.Cryptography.X509Certificates;
using System.Text;

using Dekaf.Admin;
using Dekaf.Metadata;
using Dekaf.Security;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;

using Microsoft.Extensions.Logging;

using DekafAutoOffsetReset = Dekaf.Consumer.AutoOffsetReset;
using DekafIsolationLevel = Dekaf.Protocol.Messages.IsolationLevel;
using DekafConsumerBuilder = Dekaf.ConsumerBuilder<byte[], byte[]>;
using DekafKafka = Dekaf.Kafka;
using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>One side of a cluster's connection as Dekaf's builders are given it: the neutral connection split into what a builder takes (D37: nothing else of a host's is carried).</summary>
/// <param name="BootstrapServers">The servers, one entry each.</param>
/// <param name="ClientId">The client id: the host's, or <c>dekaf</c>, ending in <c>.data-studio</c>.</param>
/// <param name="UseTls">Whether the connection is TLS with the system's trust.</param>
/// <param name="Sasl">The SASL mechanism.</param>
/// <param name="Username">The SASL user name.</param>
/// <param name="Password">The SASL password; never printed.</param>
internal sealed record DekafEndpoint(IReadOnlyList<string> BootstrapServers, string ClientId, bool UseTls, KafkaSaslMechanism Sasl, string? Username, string? Password)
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
/// What the Dekaf admin client is built from (D37, SPIKE-310 Q1): the endpoint, the engine's own request timeout, <b>no topic auto-creation</b>, which <c>AdminClientBuilder</c>
/// cannot say and the constructor's <see cref="MetadataOptions" /> can (Dekaf's metadata layer creates a topic on a single-topic metadata request by default), and <b>no client telemetry</b>
/// (<see cref="MetricsPush" />). The fresh-metadata pool (<see cref="DekafFreshMetadata" />) is a connection pool and a metadata manager, which start no telemetry: only a Dekaf client does.
/// </summary>
/// <param name="Endpoint">The connection.</param>
/// <param name="RequestTimeoutMs">The engine's request timeout, which Dekaf's own does not honour on a connection that never opens: every call runs under a deadline of its own as well.</param>
/// <param name="AllowAutoTopicCreation">Always <see langword="false" />; a field so that a test reads what the builder was given.</param>
/// <param name="TrustedRoots">The roots a TLS connection trusts in addition to the system's: <see langword="null" /> except in the live suite (<see cref="DekafTrust" />).</param>
internal sealed record DekafAdminSettings(DekafEndpoint Endpoint, int RequestTimeoutMs, bool AllowAutoTopicCreation, X509Certificate2Collection? TrustedRoots = null)
{
    /// <summary>Never push client metrics (KIP-714, D37): <c>AdminClientOptions.EnableMetricsPush</c> is false, so the client sends no <c>GetTelemetrySubscriptions</c> and no <c>PushTelemetry</c> request.</summary>
    public static bool MetricsPush => false;

    /// <summary>How long a connection of this client may sit unused before it is closed here, below what a managed service closes at (<see cref="DekafConnectionSettings.IdleClose" />).</summary>
    public static TimeSpan ConnectionsMaxIdle => DekafConnectionSettings.IdleClose;

    /// <summary>The first wait before this client reconnects to a broker, never longer than a call's deadline (<see cref="DekafConnectionSettings.ReconnectBackoffFor" />).</summary>
    public TimeSpan ReconnectBackoff => DekafConnectionSettings.ReconnectBackoffFor(TimeSpan.FromMilliseconds(RequestTimeoutMs));

    /// <summary>The longest wait between two reconnects, never longer than a call's deadline (<see cref="DekafConnectionSettings.ReconnectBackoffMaxFor" />).</summary>
    public TimeSpan ReconnectBackoffMax => DekafConnectionSettings.ReconnectBackoffMaxFor(TimeSpan.FromMilliseconds(RequestTimeoutMs));

    /// <summary>The options the client is constructed with; the fresh-metadata pool is built from the same ones (<c>DekafFreshMetadata.ConnectionOptionsOf</c>).</summary>
    public AdminClientOptions ToOptions() => new()
    {
        TlsConfig = DekafTrust.ConfigFor(Endpoint, TrustedRoots),
        ConnectionsMaxIdleMs = (int) ConnectionsMaxIdle.TotalMilliseconds,
        ReconnectBackoffMs = (int) ReconnectBackoff.TotalMilliseconds,
        ReconnectBackoffMaxMs = (int) ReconnectBackoffMax.TotalMilliseconds,
        BootstrapServers = Endpoint.BootstrapServers,
        ClientId = Endpoint.ClientId,
        UseTls = Endpoint.UseTls,
        SaslMechanism = Endpoint.DekafSasl,
        SaslUsername = Endpoint.Sasl == KafkaSaslMechanism.None ? null : Endpoint.Username,
        SaslPassword = Endpoint.Sasl == KafkaSaslMechanism.None ? null : Endpoint.Password,
        RequestTimeoutMs = RequestTimeoutMs,
        EnableMetricsPush = MetricsPush,
    };

    /// <summary>The metadata layer's options: the one place auto-creation is turned off for an admin client.</summary>
    public MetadataOptions ToMetadataOptions() => new() { AllowAutoTopicCreation = AllowAutoTopicCreation };

    /// <summary>The options of the driver's own metadata manager (D38): auto-creation off as above, and no background refresh, because every read forces its own.</summary>
    public MetadataOptions ToFreshMetadataOptions() => new() { AllowAutoTopicCreation = AllowAutoTopicCreation, EnableBackgroundRefresh = false };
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

    /// <summary>Never push client metrics (KIP-714, D37): Dekaf 1.30.0's <c>WithMetricsPush(false)</c>, which sends no <c>GetTelemetrySubscriptions</c> and no <c>PushTelemetry</c> request.</summary>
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

    /// <summary>Applies the settings to a builder: nothing else is ever set on it.</summary>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    public DekafConsumerBuilder CreateBuilder(ILoggerFactory loggerFactory)
    {
        DekafConsumerBuilder builder = DekafKafka.CreateConsumer<byte[], byte[]>()
            .WithBootstrapServers([.. Endpoint.BootstrapServers])
            .WithClientId(Endpoint.ClientId)
            .WithAutoOffsetReset(AutoOffsetReset)
            .WithAllowAutoCreateTopics(AllowAutoCreateTopics)
            .WithMetricsPush(MetricsPush)
            .WithIsolationLevel(DekafIsolation)
            .WithPartitionEof(PartitionEof)
            .WithFetchMaxBytes(FetchMaxBytes)
            .WithMaxPartitionFetchBytes(MaxPartitionFetchBytes)
            .WithQueuedMaxMessagesKbytes(QueuedMaxMessagesKbytes)
            .WithDefaultApiTimeout(ApiTimeout)
            .WithBootstrapResolveTimeout(BootstrapResolveTimeout)
            .WithConnectionsMaxIdle(ConnectionsMaxIdle)
            .WithReconnectBackoff(ReconnectBackoff)
            .WithReconnectBackoffMax(ReconnectBackoffMax)
            .WithLoggerFactory(loggerFactory);

        if (DekafTrust.ConfigFor(Endpoint, TrustedRoots) is { } tls)
        {
            builder = builder.UseTls(tls);
        }
        else if (Endpoint.UseTls)
        {
            builder = builder.UseTls();
        }

        return Endpoint.Sasl switch
        {
            KafkaSaslMechanism.Plain => builder.WithSaslPlain(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            KafkaSaslMechanism.ScramSha256 => builder.WithSaslScramSha256(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            KafkaSaslMechanism.ScramSha512 => builder.WithSaslScramSha512(Endpoint.Username ?? string.Empty, Endpoint.Password ?? string.Empty),
            _ => builder,
        };
    }
}

/// <summary>
/// How long the driver's connections live and how patiently they come back (310-E, #109 7). Managed Kafka services count connections and some close an idle one after four minutes, so every client the driver builds
/// (the admin client, the fresh-metadata pool and each scan consumer) closes its own idle connection after three, and reconnects after a failure with a backoff that starts at 500 ms and doubles to 10 s, never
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
        return new DekafAdminSettings(AdminEndpoint(cluster), (int) requestTimeout.TotalMilliseconds, AllowAutoTopicCreation: false, trustedRoots);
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
        [.. (side.BootstrapServers ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
        ClientId(side.ClientId),
        side.UseTls,
        side.SaslMechanism,
        side.SaslMechanism == KafkaSaslMechanism.None ? null : side.SaslUsername,
        side.SaslMechanism == KafkaSaslMechanism.None ? null : side.SaslPassword);
}
