namespace DataStudio.Kafka.Core.Clusters;

/// <summary>
/// How the engine reaches one cluster (AGENTS.md D36): one of two forms, and the engine reads nothing of it but the members here. The <b>neutral</b> form
/// (<see cref="KafkaNeutralConnection" />) is what every driver must accept; a <b>native</b> form is defined by one driver, holds that driver's own
/// configuration, and is refused by every other driver in <c>Validate</c>.
/// </summary>
internal abstract class KafkaClusterConnection
{
    /// <summary>
    /// The bootstrap servers the engine compares clusters by: the scan side's, or the metadata side's when the scan side names none. <see langword="null" /> when the
    /// connection names none. Read for the servers key only; nothing connects for it.
    /// </summary>
    public abstract string? BootstrapServers { get; }

    /// <summary>Whether both the scan side and the metadata side name bootstrap servers. A cluster that does not is a startup problem.</summary>
    public abstract bool NamesBootstrapServers { get; }
}

/// <summary>The SASL mechanisms a neutral connection can carry: the ones that need nothing but a user name and a password.</summary>
internal enum KafkaSaslMechanism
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

/// <summary>One side of a neutral connection: what a client needs to reach a cluster, in no client's words.</summary>
/// <param name="BootstrapServers">The bootstrap servers, comma separated.</param>
/// <param name="ClientId">The client id the host's own client uses, or <see langword="null" />: the driver derives the engine's own from it.</param>
/// <param name="UseTls">Whether the connection is TLS.</param>
/// <param name="SaslMechanism">The SASL mechanism, or <see cref="KafkaSaslMechanism.None" />.</param>
/// <param name="SaslUsername">The SASL user name, when there is a mechanism.</param>
/// <param name="SaslPassword">The SASL password, when there is a mechanism.</param>
internal sealed record KafkaNeutralEndpoint(
    string? BootstrapServers,
    string? ClientId = null,
    bool UseTls = false,
    KafkaSaslMechanism SaslMechanism = KafkaSaslMechanism.None,
    string? SaslUsername = null,
    string? SaslPassword = null)
{
    /// <summary>
    /// Prints the members the compiler would, except the password, which shows as <c>set</c> or not at all: the raw configuration never leaves the reader
    /// (spec B.6.2), and a log line or an exception that stringifies the record must not carry a secret.
    /// </summary>
    /// <param name="builder">The text being built.</param>
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("BootstrapServers = ").Append(BootstrapServers)
            .Append(", ClientId = ").Append(ClientId)
            .Append(", UseTls = ").Append(UseTls)
            .Append(", SaslMechanism = ").Append(SaslMechanism)
            .Append(", SaslUsername = ").Append(SaslUsername);

        if (SaslPassword is not null)
        {
            builder.Append(", SaslPassword = set");
        }

        return true;
    }
}

/// <summary>
/// The neutral connection (decision 6): bootstrap servers, client id, TLS and a SASL mechanism with its credentials, for the scan side (the consumers) and the
/// metadata side (the admin client), which are one and the same unless a source read two configurations (Wolverine keeps a consumer's and an admin client's).
/// A cluster source contributes this form, and every driver accepts it.
/// </summary>
internal sealed class KafkaNeutralConnection : KafkaClusterConnection
{
    /// <summary>One configuration for both sides.</summary>
    /// <param name="both">The connection.</param>
    public KafkaNeutralConnection(KafkaNeutralEndpoint both)
        : this(both, both)
    {
    }

    /// <summary>A configuration for each side.</summary>
    /// <param name="consumer">The scan side's.</param>
    /// <param name="admin">The metadata side's.</param>
    public KafkaNeutralConnection(KafkaNeutralEndpoint consumer, KafkaNeutralEndpoint admin)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        ArgumentNullException.ThrowIfNull(admin);

        Consumer = consumer;
        Admin = admin;
    }

    /// <summary>The scan consumers' connection.</summary>
    public KafkaNeutralEndpoint Consumer { get; }

    /// <summary>The admin client's connection.</summary>
    public KafkaNeutralEndpoint Admin { get; }

    /// <inheritdoc />
    public override string? BootstrapServers =>
        !string.IsNullOrWhiteSpace(Consumer.BootstrapServers) ? Consumer.BootstrapServers : Admin.BootstrapServers;

    /// <inheritdoc />
    public override bool NamesBootstrapServers =>
        !string.IsNullOrWhiteSpace(Consumer.BootstrapServers) && !string.IsNullOrWhiteSpace(Admin.BootstrapServers);
}
