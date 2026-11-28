namespace DataStudio.Kafka;

/// <summary>The SASL mechanisms a <see cref="KafkaConnection" /> can carry: the ones that need nothing but a user name and a password.</summary>
public enum KafkaSaslMechanism
{
    /// <summary>No SASL.</summary>
    None,

    /// <summary>PLAIN.</summary>
    Plain,

    /// <summary>SCRAM-SHA-256.</summary>
    ScramSha256,

    /// <summary>SCRAM-SHA-512.</summary>
    ScramSha512,
}

/// <summary>
/// How to reach a cluster, in no client's words (AGENTS.md D36): bootstrap servers, a client id, TLS and a SASL mechanism with its credentials. It is what
/// <see cref="KafkaEngineOptions.AddCluster(string, KafkaConnection, System.Action{KafkaClusterBuilder})" /> takes, and every driver reads it: the Confluent driver maps it to
/// librdkafka's settings and the Dekaf driver to its builders' calls. It chooses no driver; the host calls <c>UseConfluent()</c> or <c>UseDekaf()</c> beside it.
/// A host whose client needs more (certificates, GSSAPI, OAuth) uses its driver's own <c>AddCluster</c>.
/// </summary>
/// <remarks>The engine takes a copy when the cluster is added, so a change to the instance afterwards is not seen. <see cref="ToString" /> never shows the password.</remarks>
public sealed class KafkaConnection
{
    /// <summary>The bootstrap servers, comma separated: <c>host1:9092,host2:9092</c>. Required.</summary>
    public required string BootstrapServers { get; init; }

    /// <summary>The client id the host's own clients use, or <see langword="null" />: the engine's clients derive their own from it, ending in <c>.data-studio</c>.</summary>
    public string? ClientId { get; init; }

    /// <summary>Whether the connection is TLS, with the system's trust. Default <see langword="false" />.</summary>
    public bool UseTls { get; init; }

    /// <summary>The SASL mechanism. Default <see cref="KafkaSaslMechanism.None" />.</summary>
    public KafkaSaslMechanism SaslMechanism { get; init; }

    /// <summary>The SASL user name, when there is a mechanism.</summary>
    public string? SaslUsername { get; init; }

    /// <summary>The SASL password, when there is a mechanism. Never printed.</summary>
    public string? SaslPassword { get; init; }

    /// <summary>The members, except the password, which shows as <c>set</c> or not at all.</summary>
    public override string ToString() =>
        $"KafkaConnection {{ BootstrapServers = {BootstrapServers}, ClientId = {ClientId}, UseTls = {UseTls}, SaslMechanism = {SaslMechanism}, SaslUsername = {SaslUsername}"
        + (SaslPassword is null ? string.Empty : ", SaslPassword = set")
        + " }";
}
