using DataStudio.Kafka.Core.Clusters;

using Dekaf.Producer;

using Wolverine.Configuration;
using Wolverine.Kafka;
using Wolverine.Kafka.Internals;
using Wolverine.Runtime.Interop;
using Wolverine.Runtime.Routing;

namespace DataStudio.Kafka.Internal;

/// <summary>The topics and consumer groups one Kafka transport declares.</summary>
/// <param name="Topics">The topics, ordinal by name.</param>
/// <param name="ConsumerGroups">The distinct consumer groups of its listeners, ordinal.</param>
/// <param name="Notes">What was not listed and why.</param>
/// <param name="MapperMayPlaceTopics">The topics one of whose endpoints has an envelope mapper that may place a record in a partition, which make no partitioner claim on any cluster.</param>
/// <param name="RoutingMapperMayPlace">Whether the topic-routing endpoint (<c>wolverine.topics</c>) has such a mapper: it can reach every topic, so none makes a claim on any cluster.</param>
internal sealed record WolverineTopicRead(
    IReadOnlyList<KafkaDiscoveredTopic> Topics,
    IReadOnlyList<string> ConsumerGroups,
    IReadOnlyList<KafkaSourceNote> Notes,
    IReadOnlySet<string> MapperMayPlaceTopics,
    bool RoutingMapperMayPlace);

/// <summary>
/// Reads one Kafka transport's topics (D43, decision 5.5). It enumerates <c>Topics</c> and never indexes it - the indexer creates an endpoint - and
/// calls no method that completes, resolves or inherits configuration (<c>GetEffectiveConsumerConfig</c> writes the parent's values into a
/// topic's own): it reads plain getters only. <c>ForbiddenWolverineCallsTests</c> holds that on the IL.
/// </summary>
internal static class WolverineTopicReader
{
    /// <summary>The most topics one transport lists; the first by name.</summary>
    internal const int MaxTopics = 500;

    /// <summary>The most message types one topic lists.</summary>
    internal const int MaxMessageTypes = 20;

    private const string RetryInfix = ".retry.";

    private const string EnvelopeMapperTypeName = "Wolverine.Kafka.Internals.KafkaEnvelopeMapper";

    /// <summary>Wolverine's raw-JSON mapper (<c>PublishRawJson()</c>, <c>ReceiveRawJson&lt;T&gt;()</c>), internal to Wolverine: it sets a record's key, value and ping header, and never its partition.</summary>
    private const string JsonOnlyMapperTypeName = "Wolverine.Kafka.JsonOnlyMapper";

    /// <summary>Reads <paramref name="transport" />'s topics.</summary>
    /// <param name="transport">A Kafka transport of the application's Wolverine configuration.</param>
    /// <param name="serviceName">The application's Wolverine service name, the last resort for a listener's consumer group.</param>
    /// <param name="v6DefaultsRestored"><c>WolverineOptions.V6DefaultsRestored</c>: whether the host called <c>RestoreV6Defaults()</c>, which the transport turns into a partitioner when it starts.</param>
    /// <param name="cloudEventsSerializers">The serializer types the host declared to write structured CloudEvents (#71).</param>
    public static WolverineTopicRead Read(KafkaTransport transport, string? serviceName, bool v6DefaultsRestored, IReadOnlyList<Type>? cloudEventsSerializers = null)
    {
        ArgumentNullException.ThrowIfNull(transport);

        cloudEventsSerializers ??= [];

        Dictionary<string, Accumulator> byName = new(StringComparer.Ordinal);
        List<KafkaSourceNote> notes = [];
        List<KafkaTopic> endpoints = [];

        // Enumerated, never indexed (F5): the Cache's indexer creates a topic.
        foreach (KafkaTopic topic in transport.Topics)
        {
            endpoints.Add(topic);
        }

        foreach (Endpoint endpoint in transport.Endpoints())
        {
            if (endpoint is KafkaTopicGroup group)
            {
                endpoints.Add(group);
            }
        }

        Routing routing = Routing.Of(transport, endpoints, v6DefaultsRestored);

        foreach (KafkaTopic endpoint in endpoints)
        {
            if (endpoint is KafkaTopicGroup group)
            {
                foreach (string name in group.TopicNames)
                {
                    Add(byName, notes, transport, serviceName, v6DefaultsRestored, routing, cloudEventsSerializers, group, name);
                }
            }
            else if (!string.Equals(endpoint.TopicName, KafkaTopic.WolverineTopicsName, StringComparison.Ordinal))
            {
                Add(byName, notes, transport, serviceName, v6DefaultsRestored, routing, cloudEventsSerializers, endpoint, endpoint.TopicName);
            }
        }

        // Tenant clusters inherit the parent's dead-letter name (KafkaTenant.Compile); native dead letters are on when any endpoint has them on.
        if (endpoints.Any(static x => x.NativeDeadLetterQueueEnabled) && !string.IsNullOrWhiteSpace(transport.DeadLetterQueueTopicName))
        {
            Accumulator dead = Get(byName, transport.DeadLetterQueueTopicName);
            dead.DeadLetter = true;
        }

        List<KafkaDiscoveredTopic> topics = [];
        string[] sorted = [.. byName.Keys.Order(StringComparer.Ordinal)];

        foreach (string name in sorted)
        {
            if (!KafkaTopicName.IsValid(name))
            {
                notes.Add(KafkaWolverineText.TopicNameNotAddressable(name));
                continue;
            }

            if (topics.Count >= MaxTopics)
            {
                notes.Add(KafkaWolverineText.TooManyTopics(MaxTopics));
                break;
            }

            topics.Add(byName[name].ToTopic(byName));
        }

        string[] groups =
        [
            .. byName.Values
                .Where(static x => x.Listener && !x.DeadLetter && !string.IsNullOrWhiteSpace(x.ConsumerGroup))
                .Select(static x => x.ConsumerGroup!)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

        HashSet<string> mayPlace = new(byName.Values.Where(static x => x.MapperMayPlace).Select(static x => x.Name), StringComparer.Ordinal);

        return new WolverineTopicRead(topics, groups, notes, mayPlace, routing.MapperMayPlace);
    }

    private static void Add(
        Dictionary<string, Accumulator> byName,
        List<KafkaSourceNote> notes,
        KafkaTransport transport,
        string? serviceName,
        bool v6DefaultsRestored,
        Routing routing,
        IReadOnlyList<Type> cloudEventsSerializers,
        KafkaTopic endpoint,
        string name)
    {
        if (IsOnAnotherCluster(transport, endpoint))
        {
            notes.Add(KafkaWolverineText.TopicOnAnotherCluster(name));
            return;
        }

        bool listener = endpoint.IsListener;
        bool sender = endpoint.Subscriptions.Count > 0;

        if (!listener && !sender)
        {
            // An endpoint nothing listens to and nothing is sent to (one made by a lookup, say) is not a topic Wolverine uses.
            return;
        }

        Accumulator accumulator = Get(byName, name);
        accumulator.Listener |= listener;
        accumulator.Sender |= sender;

        if (listener && accumulator.ConsumerGroup is null)
        {
            accumulator.ConsumerGroup = FirstSet(endpoint.ConsumerConfig?.GroupId, transport.ConsumerConfig.GroupId, serviceName);
        }

        if (listener && endpoint.MessageType?.FullName is { } listened)
        {
            accumulator.AddMessageType(listened);
        }

        foreach (Subscription subscription in endpoint.Subscriptions)
        {
            accumulator.AddMessageType(Describe(subscription));
        }

        if (accumulator.Serializer is null && endpoint.DefaultSerializer is { } serializer)
        {
            accumulator.Serializer = serializer.GetType().Name;
        }

        accumulator.CloudEvents |= IsCloudEvents(endpoint.DefaultSerializer, cloudEventsSerializers);
        accumulator.CustomMapper |= IsCustomMapper(endpoint.EnvelopeMapper);
        accumulator.MapperMayPlace |= MapperMayPlaceRecords(endpoint.EnvelopeMapper);

        if (!accumulator.PartitionerRead)
        {
            // The first endpoint of a name decides, claim or none: a later endpoint of the same name must not claim what the first would not.
            // Whether a mapper that may place a record is on any endpoint of the name is decided in ToTopic, which drops the claim.
            accumulator.Partitioner = routing.Apply(ClaimOf(transport, endpoint, v6DefaultsRestored));
            accumulator.PartitionerRead = true;
        }
    }

    /// <summary>Whether a mapper is not Wolverine's default one: its header names may differ, which a topic's description says.</summary>
    private static bool IsCustomMapper(object? mapper) =>
        mapper is not null && !string.Equals(mapper.GetType().FullName, EnvelopeMapperTypeName, StringComparison.Ordinal);

    /// <summary>
    /// Whether a mapper may place a record in a partition, which no partitioner claim describes (Wolverine 7's <c>OutgoingKafkaRecord.Partition</c> is public). Wolverine's own two mappers place nothing,
    /// <c>KafkaEnvelopeMapper</c> and the raw-JSON <c>JsonOnlyMapper</c>, and are known by their exact type; every other type may, a subclass of either included, because a subclass can set the partition.
    /// A customisation of Wolverine's own mapper (<c>UseInterop</c> with an <c>Action</c>) keeps its type and cannot be seen without reading a private field: only D39's sampling checks such a claim.
    /// </summary>
    private static bool MapperMayPlaceRecords(object? mapper) =>
        mapper is not null
        && mapper.GetType().FullName is not (EnvelopeMapperTypeName or JsonOnlyMapperTypeName);

    /// <summary>
    /// Whether an endpoint's serializer writes structured CloudEvents: Wolverine's own mapper, or one of (or assignable to) the types the host declared (#71).
    /// Nothing is guessed from the serializer's behaviour or a value.
    /// </summary>
    private static bool IsCloudEvents(object? serializer, IReadOnlyList<Type> declared)
    {
        if (serializer is null)
        {
            return false;
        }

        if (serializer is CloudEventsMapper)
        {
            return true;
        }

        foreach (Type type in declared)
        {
            if (type.IsInstanceOfType(serializer))
            {
                return true;
            }
        }

        return false;
    }

    private static Accumulator Get(Dictionary<string, Accumulator> byName, string name)
    {
        if (!byName.TryGetValue(name, out Accumulator? found))
        {
            found = new Accumulator(name);
            byName[name] = found;
        }

        return found;
    }

    private static string Describe(Subscription subscription) =>
        subscription.Scope switch
        {
            RoutingScope.Type or RoutingScope.TypeName => subscription.Match,
            RoutingScope.Namespace => "namespace " + subscription.Match,
            RoutingScope.Assembly => "assembly " + subscription.Match,
            RoutingScope.Implements => "implements " + subscription.Match,
            RoutingScope.All => "all messages",
            _ => subscription.Scope.ToString() + " " + subscription.Match,
        };

    /// <summary>
    /// A topic with its own bootstrap servers that differ from the transport's is on another cluster: listing it here would read the wrong broker.
    /// Read from the topic's own configuration only - never through <c>GetEffectiveConsumerConfig</c>, which writes.
    /// </summary>
    private static bool IsOnAnotherCluster(KafkaTransport transport, KafkaTopic endpoint) =>
        Differs(endpoint.ConsumerConfig?.BootstrapServers, transport.ConsumerConfig.BootstrapServers)
        || Differs(endpoint.ProducerConfig?.BootstrapServers, transport.ProducerConfig.BootstrapServers);

    private static bool Differs(string? own, string? parent) =>
        !string.IsNullOrWhiteSpace(own) && !string.Equals(Normalize(own), Normalize(parent), StringComparison.Ordinal);

    private static string Normalize(string? servers) =>
        string.IsNullOrWhiteSpace(servers) ? string.Empty : string.Concat(servers.Where(static c => !char.IsWhiteSpace(c)));

    private static string? FirstSet(params string?[] values) => values.FirstOrDefault(static x => !string.IsNullOrWhiteSpace(x));

    /// <summary>
    /// The claim for a tenant's topics. A tenant's producer is built from its child transport's own options and from nothing a topic holds (<c>KafkaTransport.ProducerFor</c>
    /// at <c>V7.0.0-rc.4</c>: a transport other than the topic's parent uses its own <c>ProducerConfig</c>), and those options are the parent's, cloned when Wolverine connected
    /// the tenant (<c>KafkaTenant.Compile</c>) and then changed by the tenant's own <c>Configure</c>: so they are read, never assumed to be the parent's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A tenant's listeners run in the tenant's own consumer group when it sets one: <c>KafkaTopic.GetTenantConsumerConfig</c> at <c>V7.0.0-rc.5</c> (GH-6100) blanks a topic's group that equals the default
    /// cluster's, and the tenant's own consumer options then fill it in (<c>KafkaTenant.Compile</c> gives the tenant's transport the parent's, which the tenant's <c>Configure</c> may change). So a topic
    /// whose listed group is the parent's effective one takes the tenant's, and a retry tier's group, or a topic's own, stays.
    /// </para>
    /// <para>A topic one of whose endpoints has a mapper that may place a record makes no claim here either: the mapper is the endpoint's, and a tenant's topic is the same endpoint. The same holds for every topic where the topic-routing endpoint has one.</para>
    /// </remarks>
    /// <param name="read">What the parent's topology gave.</param>
    /// <param name="parentTransport">The parent's transport.</param>
    /// <param name="tenantTransport">The tenant's child transport.</param>
    /// <param name="serviceName">The application's Wolverine service name, the last resort for the parent's consumer group.</param>
    /// <param name="v6DefaultsRestored"><c>WolverineOptions.V6DefaultsRestored</c>.</param>
    public static WolverineTopicRead ForTenant(WolverineTopicRead read, KafkaTransport parentTransport, KafkaTransport tenantTransport, string? serviceName, bool v6DefaultsRestored)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(parentTransport);
        ArgumentNullException.ThrowIfNull(tenantTransport);

        KafkaPartitioner? claim = Claim(ChosenBy(tenantTransport.ProducerConfig, v6DefaultsRestored));
        string? parentGroup = FirstSet(parentTransport.ConsumerConfig.GroupId, serviceName);
        string? tenantGroup = FirstSet(tenantTransport.ConsumerConfig.GroupId);

        string? GroupOf(string? group) =>
            tenantGroup is not null && parentGroup is not null && string.Equals(group, parentGroup, StringComparison.Ordinal) ? tenantGroup : group;

        return read with
        {
            Topics =
            [
                .. read.Topics.Select(x => x with
                {
                    Partitioner = read.RoutingMapperMayPlace || read.MapperMayPlaceTopics.Contains(x.Name) ? null : claim,
                    ConsumerGroup = GroupOf(x.ConsumerGroup),
                }),
            ],
        };
    }

    /// <summary>
    /// The claim for a topic or topic group (D43, D39). Wolverine builds a topic's producer from the topic's own <c>ProducerConfig</c> when it has one and from the transport's when it
    /// has not, and never copies a partitioner from one to the other (<c>KafkaTopic.GetEffectiveProducerConfig</c> inherits connection settings only), so exactly one of the two is
    /// read. What that object leaves unset, the transport chooses when it starts (<c>KafkaTransport.ConnectAsync</c>): <c>ConsistentRandom</c> where the host called
    /// <c>RestoreV6Defaults()</c>, else Dekaf's default. A registry built before Wolverine starts has not seen that yet, so the adapter applies the rule itself.
    /// <c>WolverineOptions.V6DefaultsRestored</c> is public at <c>V7.0.0-rc.4</c>.
    /// </summary>
    /// <remarks>
    /// Wolverine's producer pool keys a producer by the partitioner too (<c>KafkaProducerPool.Key</c> at <c>V7.0.0-rc.4</c>, JasperFx/wolverine#6091), so options that differ by the partitioner
    /// alone have producers of their own, and each topic's claim follows its own effective options and nothing else.
    /// </remarks>
    /// <param name="transport">The topic's transport.</param>
    /// <param name="endpoint">A topic or topic group of the transport.</param>
    /// <param name="v6DefaultsRestored"><c>WolverineOptions.V6DefaultsRestored</c>.</param>
    private static KafkaPartitioner? ClaimOf(KafkaTransport transport, KafkaTopic endpoint, bool v6DefaultsRestored) =>
        Claim(ChosenBy(endpoint.ProducerConfig ?? transport.ProducerConfig, v6DefaultsRestored));

    /// <summary>
    /// The transport's topic-routing endpoint, <c>wolverine.topics</c>, which the adapter lists as no topic. <c>ToKafkaTopics()</c> and <c>BroadcastToTopicAsync</c> publish through it, and it writes each
    /// record, into whatever topic the envelope names, with the producer of its own options (<c>KafkaSenderProtocol.cs:58</c> and <c>InlineKafkaSender.cs:50</c> at <c>V7.0.0-rc.4</c>: the topic is
    /// <c>envelope.TopicName</c>, the producer the endpoint's; the endpoint exists on every Kafka transport, <c>KafkaTransport.cs:144-147</c>). So a listed topic that the routing endpoint can write to holds
    /// records placed by two partitioners wherever their claims differ, and a claim that holds for one would be false for the other: a topic whose claim is not the routing endpoint's gets none. With no
    /// subscription on the routing endpoint nothing is routed through it, and no claim changes. D39's sampling still checks every claim that is made.
    /// </summary>
    /// <param name="Active">Whether the routing endpoint has a subscription.</param>
    /// <param name="Claim">The routing endpoint's own claim, by the precedence of any endpoint.</param>
    /// <param name="MapperMayPlace">Whether the routing endpoint's envelope mapper may place a record (<c>ToKafkaTopics().UseInterop(...)</c>): then it can place a record of any topic it reaches, and no topic is claimed.</param>
    private readonly record struct Routing(bool Active, KafkaPartitioner? Claim, bool MapperMayPlace)
    {
        public static Routing Of(KafkaTransport transport, IEnumerable<KafkaTopic> endpoints, bool v6DefaultsRestored)
        {
            foreach (KafkaTopic endpoint in endpoints)
            {
                if (endpoint is not KafkaTopicGroup
                    && string.Equals(endpoint.TopicName, KafkaTopic.WolverineTopicsName, StringComparison.Ordinal)
                    && (endpoint.Subscriptions.Count > 0 || MapperMayPlaceRecords(endpoint.EnvelopeMapper)))
                {
                    // A mapper the host set on the endpoint is its intent to write through it, with or without a subscription (BroadcastToTopicAsync needs none).
                    return new Routing(endpoint.Subscriptions.Count > 0, ClaimOf(transport, endpoint, v6DefaultsRestored), MapperMayPlaceRecords(endpoint.EnvelopeMapper));
                }
            }

            return default;
        }

        /// <summary>
        /// The topic's claim, or none where the routing endpoint would place a record in it by another hash (the claims are the engine's singletons, so reference equality is equality). Two claims of
        /// one hash (<c>Murmur2</c> and <see cref="StickyMurmur2" />, which place every non-empty key by the same murmur2) are kept, as the empty-key-safe one if either is, which is exact for a topic both may write.
        /// </summary>
        public KafkaPartitioner? Apply(KafkaPartitioner? claim)
        {
            if (MapperMayPlace)
            {
                return null;
            }

            if (!Active || ReferenceEquals(claim, Claim))
            {
                return claim;
            }

            if (claim is null || Claim is null || !string.Equals(claim.Name, Claim.Name, StringComparison.Ordinal))
            {
                return null;
            }

            return ReferenceEquals(claim, StickyMurmur2) || ReferenceEquals(Claim, StickyMurmur2) ? StickyMurmur2 : claim;
        }
    }

    /// <summary>
    /// Dekaf's <c>Default</c> and <c>Sticky</c> partitioners (the same code): a non-empty key goes by murmur2, and a null or empty key to a sticky partition. The engine's
    /// <see cref="KafkaPartitioner.Murmur2" /> hashes an empty key as the Java client does, which would let a search for the empty key be pruned and miss the sticky ones (D38), so this
    /// claim says an empty key does not decide its partition, as the engine already says of <c>Crc32</c> for <c>consistent_random</c>.
    /// </summary>
    internal static KafkaPartitioner StickyMurmur2 { get; } = new StickyMurmur2Partitioner();

    private sealed class StickyMurmur2Partitioner() : KafkaPartitioner("murmur2")
    {
        public override int Partition(ReadOnlySpan<byte> key, int partitionCount) => KafkaPartitioner.Murmur2.Partition(key, partitionCount);

        public override bool IsDeterministic(ReadOnlySpan<byte> key) => !key.IsEmpty;
    }

    /// <summary>The partitioner an options object chooses once the transport has started: its own, else what <c>RestoreV6Defaults()</c> puts there, else Dekaf's default.</summary>
    internal static PartitionerType ChosenBy(KafkaProducerOptions options, bool v6DefaultsRestored) =>
        options.Partitioner ?? (v6DefaultsRestored ? PartitionerType.ConsistentRandom : PartitionerType.Default);

    /// <summary>
    /// The engine's partitioner that places a keyed record as <paramref name="type" /> does, or <see langword="null" /> where none does, which is no claim and leaves the topic unpruned.
    /// Each mapping was read at Dekaf <c>v1.25.0</c> (the Dekaf of Wolverine 7.0.0-rc.4), <c>v1.31.0</c> (the Dekaf driver's former floor, and rc.5's; the file is the same as at 1.30.0) and again at <c>v1.32.1</c> (the Dekaf of Wolverine 7.0.0-rc.6 and rc.7, and unchanged
    /// from 1.32.0 in this file), <c>Producer/Partitioner.cs</c>, and the fast suite compares each with Dekaf's own partitioner. A value Dekaf adds is not claimed until a test classifies it.
    /// The one change since 1.31.0 does not reach a Wolverine producer: <c>DefaultPartitioner</c> hashes an empty key with murmur2 (<c>Murmur2.PartitionEmptyKey</c>) for a topic its <c>HashEmptyKeysForTopic</c> marks, and that
    /// property is <c>internal</c> to Dekaf (on the producer's options and builder), granted by <c>InternalsVisibleTo</c> to Dekaf's own assemblies and not to Wolverine's, and only Dekaf.Streams sets it, for its repartition topics,
    /// so a Wolverine producer's empty key still goes to a sticky partition and the claim below stands.
    /// </summary>
    /// <param name="type">What the producer's options choose.</param>
    internal static KafkaPartitioner? Claim(PartitionerType type) =>
        type switch
        {
            // Murmur2.Hash, seed 0x9747b28c, sign mask 0x7fffffff, modulo the partition count: the Java client's. Murmur2 hashes an empty key too, and Murmur2Random randomises a null key only.
            PartitionerType.Murmur2 or PartitionerType.Murmur2Random => KafkaPartitioner.Murmur2,

            // Default and Sticky are one piece of code at Dekaf v1.25.0, v1.30.0, v1.31.0 and v1.32.1 (for a producer that does not set HashEmptyKeysForTopic, which is every Wolverine one): a non-empty key goes by that murmur2, a null or empty key to a sticky partition, so an empty key predicts nothing.
            PartitionerType.Default or PartitionerType.Sticky => StickyMurmur2,

            // System.IO.Hashing.Crc32 (CRC-32/ISO-HDLC, librdkafka's), no mask, modulo the partition count; an empty key is randomised or parked, which the engine does not prune on.
            PartitionerType.Consistent or PartitionerType.ConsistentRandom => KafkaPartitioner.Crc32,

            // 32-bit FNV-1a, made positive by negation as librdkafka's is, modulo the partition count.
            PartitionerType.Fnv1A or PartitionerType.Fnv1ARandom => KafkaPartitioner.Fnv1a,

            // RoundRobin and Random place a record by nothing about its key, and a value this build does not know is not guessed.
            _ => null,
        };

    private sealed class Accumulator(string name)
    {
        private readonly List<string> messageTypes = [];

        public string Name => name;

        public bool Listener { get; set; }

        public bool Sender { get; set; }

        public bool DeadLetter { get; set; }

        public string? ConsumerGroup { get; set; }

        public string? Serializer { get; set; }

        public bool CloudEvents { get; set; }

        public bool CustomMapper { get; set; }

        public bool MapperMayPlace { get; set; }

        public KafkaPartitioner? Partitioner { get; set; }

        public bool PartitionerRead { get; set; }

        public void AddMessageType(string text)
        {
            if (messageTypes.Count < MaxMessageTypes && !messageTypes.Contains(text, StringComparer.Ordinal))
            {
                messageTypes.Add(text);
            }
        }

        public KafkaDiscoveredTopic ToTopic(Dictionary<string, Accumulator> all)
        {
            KafkaTopicRole role = DeadLetter
                ? KafkaTopicRole.DeadLetter
                : Listener && Sender ? KafkaTopicRole.ListenerAndSender : Listener ? KafkaTopicRole.Listener : KafkaTopicRole.Sender;

            string description = DeadLetter
                ? "Wolverine dead letters"
                : RetryTierOf(all) is { } source
                    ? "Wolverine retry tier of " + source
                    : role switch
                    {
                        KafkaTopicRole.ListenerAndSender => "Wolverine listener and sender",
                        KafkaTopicRole.Listener => "Wolverine listener",
                        _ => "Wolverine sender",
                    };

            if (MapperMayPlace)
            {
                description += KafkaWolverineText.CustomEnvelopeMapper;
            }
            else if (CustomMapper)
            {
                description += KafkaWolverineText.CustomEnvelopeMapperHeaders;
            }

            // A dead letter is produced with the options of the listener that failed, whichever it is (KafkaListener.cs:724 at V7.0.0-rc.4), so no one partitioner places the records of this topic,
            // even where the host also listens to or sends to it and that endpoint has options of its own.
            return new KafkaDiscoveredTopic(
                name,
                role,
                [.. messageTypes],
                Serializer,
                Listener && !DeadLetter ? ConsumerGroup : null,
                CloudEvents,
                DeadLetter || MapperMayPlace ? null : Partitioner,
                WolverineClusterSource.SourceName,
                description);
        }

        /// <summary>The source topic of a retry tier (<c>{source}.retry.{delay}</c>) when that source is itself a topic found here.</summary>
        private string? RetryTierOf(Dictionary<string, Accumulator> all)
        {
            int infix = name.LastIndexOf(RetryInfix, StringComparison.Ordinal);

            if (infix <= 0)
            {
                return null;
            }

            string source = name[..infix];

            return all.ContainsKey(source) ? source : null;
        }
    }
}
