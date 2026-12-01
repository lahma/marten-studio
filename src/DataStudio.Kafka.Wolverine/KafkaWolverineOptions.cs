using Wolverine.Runtime.Serialization;

namespace DataStudio.Kafka;

/// <summary>What <see cref="KafkaWolverineExtensions.UseWolverineKafka" /> may be told about how a Wolverine application's clusters are listed (D43).</summary>
public sealed class KafkaWolverineOptions
{
    private readonly List<Action<string?, KafkaClusterBuilder>> hooks = [];
    private readonly List<Type> cloudEventsSerializers = [];
    private readonly List<string> excludedBrokers = [];

    /// <summary>
    /// The key of the default Kafka transport's cluster (default <c>wolverine</c>): lower-case letters, digits and hyphens, at most 63 characters. A named
    /// broker's cluster is <c>{ClusterKey}-{broker}</c>, and one tenant's of either is <c>{key}/{tenant}</c>.
    /// </summary>
    public string ClusterKey { get; set; } = "wolverine";

    /// <summary>Whether broker-per-tenant registrations are listed, one cluster entry per tenant (default <see langword="true" />).</summary>
    public bool IncludeTenants { get; set; } = true;

    /// <summary>The callbacks of <see cref="Cluster" />, in the order added.</summary>
    internal IReadOnlyList<Action<string?, KafkaClusterBuilder>> Hooks => hooks;

    /// <summary>The serializer types of <see cref="CloudEventsSerializer(Type)" />, in the order added.</summary>
    internal IReadOnlyList<Type> CloudEventsSerializers => cloudEventsSerializers;

    /// <summary>The broker names of <see cref="ExcludeBroker" />, in the order added.</summary>
    internal IReadOnlyList<string> ExcludedBrokers => excludedBrokers;

    /// <summary>
    /// Declares that endpoints whose serializer is a <typeparamref name="TSerializer" /> (or a type assignable to it) write structured CloudEvents, so
    /// The Kafka module decodes their topics' values as CloudEvents, as it does for Wolverine's own <c>CloudEventsMapper</c> (<c>ce.*</c> predicates and
    /// chips). Nothing is guessed from a value: a custom serializer that sets the content type to <c>application/json</c> is only a CloudEvents
    /// writer because the host says so here.
    /// </summary>
    /// <typeparam name="TSerializer">The serializer type: a class assignable to Wolverine's <c>IMessageSerializer</c>, or an interface.</typeparam>
    /// <returns>These options.</returns>
    /// <example>
    /// <code>
    /// services.AddKafka().UseWolverineKafka(w => w.CloudEventsSerializer&lt;StructuredCloudEventsSerializer&gt;());
    /// </code>
    /// </example>
    public KafkaWolverineOptions CloudEventsSerializer<TSerializer>()
        where TSerializer : class =>
        CloudEventsSerializer(typeof(TSerializer));

    /// <summary>
    /// Declares that endpoints whose serializer is an instance of <paramref name="serializerType" /> (or of a type assignable to it) write structured
    /// CloudEvents. See <see cref="CloudEventsSerializer{TSerializer}" />.
    /// </summary>
    /// <param name="serializerType">The serializer type: a class assignable to Wolverine's <c>IMessageSerializer</c>, or an interface.</param>
    /// <returns>These options.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="serializerType" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="serializerType" /> is an open generic type, or is neither an interface nor assignable to <c>IMessageSerializer</c>: a type such as
    /// <see cref="object" /> would mark every endpoint with a serializer as CloudEvents.
    /// </exception>
    public KafkaWolverineOptions CloudEventsSerializer(Type serializerType)
    {
        ArgumentNullException.ThrowIfNull(serializerType);

        if (serializerType.ContainsGenericParameters)
        {
            throw new ArgumentException("The serializer type must be a closed type.", nameof(serializerType));
        }

        if (!serializerType.IsInterface && !typeof(IMessageSerializer).IsAssignableFrom(serializerType))
        {
            throw new ArgumentException("The serializer type must be an interface or implement Wolverine's IMessageSerializer.", nameof(serializerType));
        }

        cloudEventsSerializers.Add(serializerType);
        return this;
    }

    /// <summary>
    /// Leaves a named broker out of discovery: no cluster, no topics and no consumer groups of it are listed, nor the tenants of a broker-per-tenant
    /// registration of it. For brokers registered with <c>AddNamedKafkaBroker</c> against the same physical cluster as another (a durable broker and its
    /// buffered twin, say): the cluster selector marks such clusters, and this leaves one out. Not discovering a broker changes no host cluster or
    /// topic declaration.
    /// </summary>
    /// <remarks>
    /// The name is the broker's own, as given to <c>AddNamedKafkaBroker</c> and as the <see cref="Cluster" /> callback receives it, compared ordinally.
    /// A broker's cluster is listed as <c>{ClusterKey}-{slug}</c>, where the slug is the name lower-cased, each character outside letters, digits and hyphens
    /// replaced by a hyphen, runs of hyphens collapsed to one and the ends trimmed; it is shown as <c>Wolverine · {name}</c>. The default transport has no name and cannot be left out.
    /// </remarks>
    /// <param name="brokerName">The broker's name.</param>
    /// <returns>These options.</returns>
    /// <exception cref="ArgumentException"><paramref name="brokerName" /> is <see langword="null" />, empty or white space.</exception>
    public KafkaWolverineOptions ExcludeBroker(string brokerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brokerName);

        excludedBrokers.Add(brokerName);
        return this;
    }

    /// <summary>
    /// Applies <paramref name="configure" /> to each discovered cluster's builder, after the Kafka module gave it its default name:
    /// a display name or environment, <c>OAuthBearerTokenRefresh</c> (the Confluent driver runs none of Wolverine's builder callbacks, so a host that refreshes tokens there
    /// and reads Kafka through it must say so here), <c>ConsumerGroup</c> and <c>Topic</c>. A listener's consumer group is not added to the builder: it is shown on the topics that
    /// listener reads, and a <c>ConsumerGroup</c> declared here is the host's, for the whole cluster, shown on every topic (or named on one muted line
    /// where it has no committed offset). A topic declared here is the host's descriptor and so wins over what was discovered
    /// about it, field by field (D43).
    /// </summary>
    /// <param name="configure">Receives the broker's name - <see langword="null" /> for the default transport - and the cluster's builder.</param>
    /// <returns>These options.</returns>
    public KafkaWolverineOptions Cluster(Action<string?, KafkaClusterBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        hooks.Add(configure);
        return this;
    }
}
