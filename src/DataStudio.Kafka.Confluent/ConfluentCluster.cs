using System.Runtime.CompilerServices;

using Confluent.Kafka;

using DataStudio.Kafka.Confluent.Wire;
using DataStudio.Kafka.Core.Clusters;

namespace DataStudio.Kafka.Confluent;

/// <summary>
/// A cluster's connection in the Confluent driver's native form (decision 6): the host's two configurations, cloned and split by role, never the host's
/// instance. The scan consumer's keys are the clone minus producer-only keys, the admin client's the clone minus consumer-only and producer-only keys.
/// </summary>
internal sealed class ConfluentConnection : KafkaClusterConnection
{
    /// <summary>Clones and splits the host's configuration.</summary>
    /// <param name="consumer">The consumer-side configuration; copied.</param>
    /// <param name="admin">The admin-side configuration; copied.</param>
    public ConfluentConnection(IEnumerable<KeyValuePair<string, string>> consumer, IEnumerable<KeyValuePair<string, string>> admin)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        ArgumentNullException.ThrowIfNull(admin);

        Resolved = new ConfluentSettings(
            ConfluentPropertyScopes.ForConsumer(new Dictionary<string, string>(consumer, StringComparer.Ordinal)),
            ConfluentPropertyScopes.ForAdmin(new Dictionary<string, string>(admin, StringComparer.Ordinal)));
    }

    /// <summary>The two configurations as the engine's clients start from them.</summary>
    public ConfluentSettings Resolved { get; }

    /// <inheritdoc />
    public override string? BootstrapServers =>
        Resolved.ConsumerSettings.TryGetValue("bootstrap.servers", out string? own) && !string.IsNullOrWhiteSpace(own)
            ? own
            : Resolved.AdminSettings.TryGetValue("bootstrap.servers", out string? other) ? other : null;

    /// <inheritdoc />
    public override bool NamesBootstrapServers =>
        Resolved.ConsumerSettings.TryGetValue("bootstrap.servers", out string? consumerServers) && !string.IsNullOrWhiteSpace(consumerServers)
        && Resolved.AdminSettings.TryGetValue("bootstrap.servers", out string? adminServers) && !string.IsNullOrWhiteSpace(adminServers);
}

/// <summary>The configuration each of the engine's clients starts from, before the engine's overrides (D37).</summary>
/// <param name="ConsumerSettings">The scan consumer's keys.</param>
/// <param name="AdminSettings">The admin client's keys.</param>
internal sealed record ConfluentSettings(IReadOnlyDictionary<string, string> ConsumerSettings, IReadOnlyDictionary<string, string> AdminSettings);

/// <summary>What the driver holds on a cluster's builder: the OAuth token refresh hook of <c>OAuthBearerTokenRefresh</c>.</summary>
/// <param name="TokenRefresh">The hook.</param>
internal sealed record ConfluentClusterState(Action<IClient, string> TokenRefresh);

/// <summary>What the Confluent wire reads of a cluster definition: its configurations, from either form of its connection, and its OAuth hook.</summary>
internal static class ConfluentCluster
{
    private static readonly ConditionalWeakTable<KafkaNeutralConnection, ConfluentSettings> FromNeutral = new();

    /// <summary>The configurations of a cluster's connection.</summary>
    /// <param name="cluster">The cluster.</param>
    /// <exception cref="InvalidOperationException">The connection is another driver's native form, which <c>Validate</c> refuses at startup.</exception>
    public static ConfluentSettings Settings(KafkaClusterDefinition cluster)
    {
        ArgumentNullException.ThrowIfNull(cluster);

        return cluster.Connection switch
        {
            ConfluentConnection native => native.Resolved,
            KafkaNeutralConnection neutral => FromNeutral.GetValue(neutral, ConfluentNeutralMapping.Map),
            _ => throw new InvalidOperationException("The cluster's connection is another Kafka driver's: the Confluent driver cannot use it."),
        };
    }

    /// <summary>The scan consumer's keys, before the engine's overrides.</summary>
    /// <param name="cluster">The cluster.</param>
    public static IReadOnlyDictionary<string, string> ConsumerSettings(KafkaClusterDefinition cluster) => Settings(cluster).ConsumerSettings;

    /// <summary>The admin client's keys, before the engine's overrides.</summary>
    /// <param name="cluster">The cluster.</param>
    public static IReadOnlyDictionary<string, string> AdminSettings(KafkaClusterDefinition cluster) => Settings(cluster).AdminSettings;

    /// <summary>The host's OAuth token refresh hook, or <see langword="null" /> for none.</summary>
    /// <param name="cluster">The cluster.</param>
    public static Action<IClient, string>? TokenRefresh(KafkaClusterDefinition cluster)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        return (cluster.DriverState as ConfluentClusterState)?.TokenRefresh;
    }
}

/// <summary>
/// The neutral connection as the Confluent driver reads it (decision 6): <c>bootstrap.servers</c> and <c>client.id</c>, and <c>security.protocol</c> from TLS and SASL
/// - <c>SASL_SSL</c> for both, <c>SSL</c> for TLS alone, <c>SASL_PLAINTEXT</c> for SASL alone, <c>PLAINTEXT</c> for neither - with <c>sasl.mechanism</c>,
/// <c>sasl.username</c> and <c>sasl.password</c> for PLAIN, SCRAM-SHA-256 and SCRAM-SHA-512.
/// </summary>
internal static class ConfluentNeutralMapping
{
    /// <summary>Maps both sides.</summary>
    /// <param name="connection">The neutral connection.</param>
    public static ConfluentSettings Map(KafkaNeutralConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        ConsumerConfig consumer = new();
        AdminClientConfig admin = new();
        Apply(connection.Consumer, consumer);
        Apply(connection.Admin, admin);

        return new ConfluentSettings(
            ConfluentPropertyScopes.ForConsumer(new Dictionary<string, string>(consumer, StringComparer.Ordinal)),
            ConfluentPropertyScopes.ForAdmin(new Dictionary<string, string>(admin, StringComparer.Ordinal)));
    }

    /// <summary>Writes one side's keys into a Confluent configuration.</summary>
    /// <param name="endpoint">The neutral side.</param>
    /// <param name="target">The configuration.</param>
    internal static void Apply(KafkaNeutralEndpoint endpoint, ClientConfig target)
    {
        SaslMechanism? mechanism = endpoint.SaslMechanism switch
        {
            KafkaSaslMechanism.Plain => SaslMechanism.Plain,
            KafkaSaslMechanism.ScramSha256 => SaslMechanism.ScramSha256,
            KafkaSaslMechanism.ScramSha512 => SaslMechanism.ScramSha512,
            _ => null,
        };

        target.BootstrapServers = endpoint.BootstrapServers;

        if (!string.IsNullOrWhiteSpace(endpoint.ClientId))
        {
            target.ClientId = endpoint.ClientId;
        }

        target.SecurityProtocol = (endpoint.UseTls, mechanism is not null) switch
        {
            (true, true) => SecurityProtocol.SaslSsl,
            (true, false) => SecurityProtocol.Ssl,
            (false, true) => SecurityProtocol.SaslPlaintext,
            _ => SecurityProtocol.Plaintext,
        };

        if (mechanism is { } chosen)
        {
            target.SaslMechanism = chosen;
            target.SaslUsername = endpoint.SaslUsername;
            target.SaslPassword = endpoint.SaslPassword;
        }
    }
}
