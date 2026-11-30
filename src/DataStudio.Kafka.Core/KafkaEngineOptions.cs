using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka;

/// <summary>
/// The engine's options (AGENTS.md D36): the clusters the Kafka module may read and what it declares about their topics, the limits of a
/// scan, and a few timings. The Kafka module's own options derive from this class.
/// </summary>
/// <remarks>
/// The host's client configuration is <b>cloned</b> when a cluster is added and never written; a later change to the host's
/// instance is not seen. A cluster is added with the driver package's <c>AddCluster</c>, which also chooses the driver (D36).
/// </remarks>
public class KafkaEngineOptions
{
    private readonly List<ClusterRegistration> clusters = [];
    private readonly List<KeyValuePair<string, KafkaTopicBuilder>> topics = [];
    private readonly List<Func<IServiceProvider, IKafkaClusterSource>> clusterSources = [];

    /// <summary>What a scan may cost (D41).</summary>
    public KafkaScanLimits Limits { get; } = new();

    /// <summary>How long the engine waits for one request to a cluster (1 second to 2 minutes). Default 10 seconds.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How long an admin client may sit unused before it is disposed (30 seconds to 1 hour). Default 5 minutes.</summary>
    public TimeSpan AdminIdleTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The clusters added, in the order added.</summary>
    internal IReadOnlyList<ClusterRegistration> Clusters => clusters;

    /// <summary>The topic descriptors declared for every cluster, in the order declared.</summary>
    internal IReadOnlyList<KeyValuePair<string, KafkaTopicBuilder>> Topics => topics;

    /// <summary>How the engine makes the host's record index (D48), or <see langword="null" /> when none was registered.</summary>
    internal Func<IServiceProvider, IKafkaRecordIndex>? RecordIndexSource { get; private set; }

    /// <summary>The registered index's type name, for the Settings page and the log; <see langword="null" /> when none was registered.</summary>
    internal string? RecordIndexName { get; private set; }

    /// <summary>
    /// Registers the host's record index (AGENTS.md D48): <typeparamref name="TIndex" /> is created once, on first use, from the container (a topic's
    /// <c>Value&lt;TDecoder&gt;()</c> is made the same way), and is asked once while a search for a key or a correlation value is planned. The Kafka module ships
    /// no implementation and keeps no index. There is one index per engine: a second call replaces the first.
    /// </summary>
    /// <typeparam name="TIndex">The host's index.</typeparam>
    /// <returns>These options.</returns>
    public KafkaEngineOptions RecordIndex<TIndex>()
        where TIndex : class, IKafkaRecordIndex =>
        UseRecordIndex(static provider => ActivatorUtilities.CreateInstance<TIndex>(provider), typeof(TIndex).Name);

    /// <summary>The registration behind <see cref="RecordIndex{TIndex}" />: a test hands over an index it built itself.</summary>
    /// <param name="source">How to make the index.</param>
    /// <param name="name">The name shown for it.</param>
    internal KafkaEngineOptions UseRecordIndex(Func<IServiceProvider, IKafkaRecordIndex> source, string name)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(name);

        RecordIndexSource = source;
        RecordIndexName = name;
        return this;
    }

    /// <summary>
    /// The sources of further clusters (D43), run once by the registry when it is built. Internal: the one source is DataStudio.Kafka.Wolverine's, granted
    /// by <c>InternalsVisibleTo</c> and an exact version pin.
    /// </summary>
    internal List<Func<IServiceProvider, IKafkaClusterSource>> ClusterSources => clusterSources;

    /// <summary>The Kafka driver the engine reads with, or <see langword="null" /> when the host chose none (D36).</summary>
    internal IKafkaDriver? Driver { get; private set; }

    /// <summary>
    /// Chooses the driver. There is one per application: a second, different one (another type, whatever its name, or another name) is refused at once, naming both; one of the same type and name again changes nothing.
    /// </summary>
    /// <param name="driver">The driver.</param>
    /// <returns>The driver in force: <paramref name="driver" />, or the one of the same type and name that was chosen before.</returns>
    /// <exception cref="InvalidOperationException">A different driver was chosen before.</exception>
    internal IKafkaDriver UseDriver(IKafkaDriver driver)
    {
        ArgumentNullException.ThrowIfNull(driver);

        if (Driver is null)
        {
            Driver = driver;
            return driver;
        }

        // The same driver is of the same type and name: a name is only a label, and a driver of another type that shares it is a different driver, never cast to the first.
        if (ReferenceEquals(Driver, driver) || (Driver.GetType() == driver.GetType() && string.Equals(Driver.Name, driver.Name, StringComparison.Ordinal)))
        {
            return Driver;
        }

        throw new InvalidOperationException(KafkaEngineText.TwoDrivers(Driver.Name, driver.Name));
    }

    /// <summary>Adds a cluster whose connection a driver package built: the registration behind that package's <c>AddCluster</c>.</summary>
    /// <param name="key">The cluster's key: lower-case letters, digits and hyphens, at most 63 characters. It travels in the address.</param>
    /// <param name="connection">How the cluster is reached.</param>
    /// <param name="configure">Describes the cluster and its topics.</param>
    /// <returns>These options.</returns>
    internal KafkaEngineOptions AddRegistration(string key, KafkaClusterConnection connection, Action<KafkaClusterBuilder>? configure)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(connection);

        KafkaClusterBuilder builder = new();
        configure?.Invoke(builder);
        clusters.Add(new ClusterRegistration(key, connection, builder));
        return this;
    }

    /// <summary>
    /// Adds a cluster from a client-neutral description (servers, TLS, PLAIN or SCRAM). It chooses no driver: the host calls <c>UseConfluent()</c> or <c>UseDekaf()</c>
    /// beside it, and a host with a cluster and no driver fails its options validation (D36). A connection that needs more than this (certificates, GSSAPI,
    /// OAuth) is added with the chosen driver's own <c>AddCluster</c>.
    /// </summary>
    /// <param name="key">The cluster's key: lower-case letters, digits and hyphens, at most 63 characters. It travels in the address.</param>
    /// <param name="connection">How to reach the cluster; copied now, so that a later change to the instance is not seen.</param>
    /// <param name="configure">Describes the cluster and its topics.</param>
    /// <returns>These options.</returns>
    public KafkaEngineOptions AddCluster(string key, KafkaConnection connection, Action<KafkaClusterBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(connection);

        KafkaNeutralEndpoint endpoint = new(
            connection.BootstrapServers,
            connection.ClientId,
            connection.UseTls,
            connection.SaslMechanism,
            connection.SaslMechanism == KafkaSaslMechanism.None ? null : connection.SaslUsername,
            connection.SaslMechanism == KafkaSaslMechanism.None ? null : connection.SaslPassword);

        return AddRegistration(key, new KafkaNeutralConnection(endpoint), configure);
    }

    /// <summary>Declares a descriptor for a topic name on every registered cluster.</summary>
    /// <param name="name">The topic's name.</param>
    /// <param name="configure">Describes the topic.</param>
    /// <returns>These options.</returns>
    public KafkaEngineOptions Topic(string name, Action<KafkaTopicBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(configure);

        KafkaTopicBuilder builder = new();
        configure(builder);
        topics.Add(new KeyValuePair<string, KafkaTopicBuilder>(name, builder));
        return this;
    }

    /// <summary>One <c>AddCluster</c> call, as the engine keeps it until the registry is built.</summary>
    /// <param name="Key">The key as the host wrote it, not yet validated.</param>
    /// <param name="Connection">How the cluster is reached: the driver's native form, cloned.</param>
    /// <param name="Builder">What the host said about the cluster.</param>
    internal sealed record ClusterRegistration(
        string Key,
        KafkaClusterConnection Connection,
        KafkaClusterBuilder Builder);
}
