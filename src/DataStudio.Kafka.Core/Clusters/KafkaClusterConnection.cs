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
    /// What a cluster source keeps beyond the neutral connection for the driver that can run it (D36): the host's own builder callback for this side's client, which the engine carries untouched and only a driver
    /// reads (the Dekaf driver casts it to the <c>Action</c> of its builder's type; any other driver ignores it). The consumer endpoint carries the consumer callback and the admin endpoint the admin callback.
    /// <see langword="null" /> when the host set none.
    /// </summary>
    internal Delegate? ClientCallback { get; init; }

    /// <summary>
    /// The name of a SASL mechanism the neutral connection cannot carry (GSSAPI, OAuth bearer, AWS MSK IAM) and a source has seen the host configure, or <see langword="null" />. Only a callback
    /// completes such a mechanism, so a driver that runs this side's <see cref="ClientCallback" /> accepts the cluster, and every other driver refuses it in <c>Validate</c>.
    /// </summary>
    internal string? MechanismInCallbacks { get; init; }

    /// <summary>The neutral side a host's <see cref="KafkaConnection" /> describes: servers, client id, TLS and the mechanism, with the user name and password only when there is a mechanism.</summary>
    /// <param name="connection">The host's connection.</param>
    internal static KafkaNeutralEndpoint From(KafkaConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return new KafkaNeutralEndpoint(
            connection.BootstrapServers,
            connection.ClientId,
            connection.UseTls,
            connection.SaslMechanism,
            connection.SaslMechanism == KafkaSaslMechanism.None ? null : connection.SaslUsername,
            connection.SaslMechanism == KafkaSaslMechanism.None ? null : connection.SaslPassword);
    }

    /// <summary>
    /// Prints the members the compiler would, except the password, which shows as <c>set</c> or not at all: the raw configuration never leaves the reader
    /// (spec B.6.2), and a log line or an exception that stringifies the record must not carry a secret. The callback shows as <c>set</c>, never as a value.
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

        if (ClientCallback is not null)
        {
            builder.Append(", ClientCallback = set");
        }

        if (MechanismInCallbacks is not null)
        {
            builder.Append(", MechanismInCallbacks = ").Append(MechanismInCallbacks);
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
