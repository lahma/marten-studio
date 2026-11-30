using System.Text;

using Dekaf.Admin;
using Dekaf.Metadata;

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
/// What the Dekaf admin client is built from (D37, SPIKE-310 Q1): the endpoint, the engine's own request timeout, and <b>no topic auto-creation</b>, which <c>AdminClientBuilder</c>
/// cannot say and the constructor's <see cref="MetadataOptions" /> can: Dekaf's metadata layer creates a topic on a single-topic metadata request by default.
/// </summary>
/// <param name="Endpoint">The connection.</param>
/// <param name="RequestTimeoutMs">The engine's request timeout, which Dekaf's own does not honour on a connection that never opens: every call runs under a deadline of its own as well.</param>
/// <param name="AllowAutoTopicCreation">Always <see langword="false" />; a field so that a test reads what the builder was given.</param>
internal sealed record DekafAdminSettings(DekafEndpoint Endpoint, int RequestTimeoutMs, bool AllowAutoTopicCreation)
{
    /// <summary>The options the client is constructed with.</summary>
    public AdminClientOptions ToOptions() => new()
    {
        BootstrapServers = Endpoint.BootstrapServers,
        ClientId = Endpoint.ClientId,
        UseTls = Endpoint.UseTls,
        SaslMechanism = Endpoint.DekafSasl,
        SaslUsername = Endpoint.Sasl == KafkaSaslMechanism.None ? null : Endpoint.Username,
        SaslPassword = Endpoint.Sasl == KafkaSaslMechanism.None ? null : Endpoint.Password,
        RequestTimeoutMs = RequestTimeoutMs,
    };

    /// <summary>The metadata layer's options: the one place auto-creation is turned off for an admin client.</summary>
    public MetadataOptions ToMetadataOptions() => new() { AllowAutoTopicCreation = AllowAutoTopicCreation };

    /// <summary>The options of the driver's own metadata manager (D38): auto-creation off as above, and no background refresh, because every read forces its own.</summary>
    public MetadataOptions ToFreshMetadataOptions() => new() { AllowAutoTopicCreation = AllowAutoTopicCreation, EnableBackgroundRefresh = false };
}

/// <summary>
/// What a scan consumer is built from (D37, SPIKE-310 Q2): <b>no group id at all</b> (nothing to commit, no coordinator asked), explicit offsets only (the reader never calls an assign
/// without them), <see cref="AutoOffsetReset" /> of <c>None</c> so that an offset deleted during a scan is reported and never skipped, no topic auto-creation, an explicit isolation
/// level, partition end, the engine's fetch and queue sizes always (Dekaf's defaults prefetch 143 MiB), the engine's logger, and no interceptor and no builder delegate of the host's.
/// </summary>
/// <param name="Endpoint">The connection.</param>
/// <param name="Isolation">The isolation level.</param>
/// <param name="FetchMaxBytes">The ceiling on one fetch.</param>
/// <param name="MaxPartitionFetchBytes">The ceiling on one partition's share of a fetch.</param>
/// <param name="QueuedMaxMessagesKbytes">The prefetch queue's size.</param>
/// <param name="ApiTimeout">How long the consumer's own operations (the first connection, a metadata lookup) may take: the engine's request timeout.</param>
/// <param name="BootstrapResolveTimeout">How long a name that does not resolve is tried: the engine's request timeout.</param>
internal sealed record DekafConsumerSettings(
    DekafEndpoint Endpoint,
    WireIsolation Isolation,
    int FetchMaxBytes,
    int MaxPartitionFetchBytes,
    int QueuedMaxMessagesKbytes,
    TimeSpan ApiTimeout,
    TimeSpan BootstrapResolveTimeout)
{
    /// <summary>No group: the consumer never joins, subscribes or commits.</summary>
    public static string? GroupId => null;

    /// <summary>The only mode that reports a deleted offset; <c>Earliest</c> and <c>Latest</c> would reposition silently, which D38 forbids.</summary>
    public static DekafAutoOffsetReset AutoOffsetReset => DekafAutoOffsetReset.None;

    /// <summary>Never create a topic.</summary>
    public static bool AllowAutoCreateTopics => false;

    /// <summary>The engine must know a partition ran out.</summary>
    public static bool PartitionEof => true;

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
            .WithIsolationLevel(DekafIsolation)
            .WithPartitionEof(PartitionEof)
            .WithFetchMaxBytes(FetchMaxBytes)
            .WithMaxPartitionFetchBytes(MaxPartitionFetchBytes)
            .WithQueuedMaxMessagesKbytes(QueuedMaxMessagesKbytes)
            .WithDefaultApiTimeout(ApiTimeout)
            .WithBootstrapResolveTimeout(BootstrapResolveTimeout)
            .WithLoggerFactory(loggerFactory);

        if (Endpoint.UseTls)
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

/// <summary>Builds the settings of the engine's own clients from a cluster's neutral connection (D37).</summary>
internal static class DekafClientSettings
{
    private const int MaxClientIdLength = 255;
    private const int PartitionFetchBytes = 1024 * 1024;

    /// <summary>The scan consumer's settings.</summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="readerOptions">The scan's isolation and limits.</param>
    /// <param name="requestTimeout">The engine's request timeout.</param>
    public static DekafConsumerSettings Consumer(KafkaClusterDefinition cluster, WireReaderOptions readerOptions, TimeSpan requestTimeout)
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
            requestTimeout);
    }

    /// <summary>The admin client's settings.</summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="requestTimeout">The engine's request timeout.</param>
    public static DekafAdminSettings Admin(KafkaClusterDefinition cluster, TimeSpan requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        return new DekafAdminSettings(AdminEndpoint(cluster), (int) requestTimeout.TotalMilliseconds, AllowAutoTopicCreation: false);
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
