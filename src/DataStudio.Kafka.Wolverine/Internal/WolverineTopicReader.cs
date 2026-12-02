using DataStudio.Kafka.Core.Clusters;

using Dekaf.Producer;
using Dekaf.Security.Sasl;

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
internal sealed record WolverineTopicRead(
    IReadOnlyList<KafkaDiscoveredTopic> Topics,
    IReadOnlyList<string> ConsumerGroups,
    IReadOnlyList<KafkaSourceNote> Notes);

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

        PooledClaims claims = PooledClaims.Of(transport, endpoints, v6DefaultsRestored, serviceName);

        foreach (KafkaTopic endpoint in endpoints)
        {
            if (endpoint is KafkaTopicGroup group)
            {
                foreach (string name in group.TopicNames)
                {
                    Add(byName, notes, transport, serviceName, claims, cloudEventsSerializers, group, name);
                }
            }
            else if (!string.Equals(endpoint.TopicName, KafkaTopic.WolverineTopicsName, StringComparison.Ordinal))
            {
                Add(byName, notes, transport, serviceName, claims, cloudEventsSerializers, endpoint, endpoint.TopicName);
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

        return new WolverineTopicRead(topics, groups, notes);
    }

    private static void Add(
        Dictionary<string, Accumulator> byName,
        List<KafkaSourceNote> notes,
        KafkaTransport transport,
        string? serviceName,
        PooledClaims claims,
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
        accumulator.CustomMapper |= endpoint.EnvelopeMapper is { } mapper
            && !string.Equals(mapper.GetType().FullName, EnvelopeMapperTypeName, StringComparison.Ordinal);

        if (!accumulator.PartitionerRead)
        {
            // The first endpoint of a name decides, claim or none: a later endpoint of the same name must not claim what the first would not.
            accumulator.Partitioner = claims.For(endpoint);
            accumulator.PartitionerRead = true;
        }
    }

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
    /// at <c>V7.0.0-rc.3</c>: a transport other than the topic's parent uses its own <c>ProducerConfig</c>), and those options are the parent's, cloned when Wolverine connected
    /// the tenant (<c>KafkaTenant.Compile</c>) and then changed by the tenant's own <c>Configure</c>: so they are read, never assumed to be the parent's.
    /// </summary>
    /// <param name="read">What the parent's topology gave.</param>
    /// <param name="tenantTransport">The tenant's child transport.</param>
    /// <param name="v6DefaultsRestored"><c>WolverineOptions.V6DefaultsRestored</c>.</param>
    public static WolverineTopicRead ForTenant(WolverineTopicRead read, KafkaTransport tenantTransport, bool v6DefaultsRestored)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(tenantTransport);

        KafkaPartitioner? claim = Claim(ChosenBy(tenantTransport.ProducerConfig, v6DefaultsRestored));

        return read with { Topics = [.. read.Topics.Select(x => x with { Partitioner = claim })] };
    }

    /// <summary>
    /// The claims of one transport's topics (D43, D39). Wolverine builds a topic's producer from the topic's own <c>ProducerConfig</c> when it has one and from the transport's when it
    /// has not, and never copies a partitioner from one to the other (<c>KafkaTopic.GetEffectiveProducerConfig</c> inherits connection settings only), so exactly one of the two is
    /// read. What that object leaves unset, the transport chooses when it starts (<c>KafkaTransport.ConnectAsync</c>): <c>ConsistentRandom</c> where the host called
    /// <c>RestoreV6Defaults()</c>, else Dekaf's default. A registry built before Wolverine starts has not seen that yet, so the adapter applies the rule itself.
    /// <c>WolverineOptions.V6DefaultsRestored</c> is public at <c>V7.0.0-rc.3</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Wolverine's producer pool shares producers across partitioners.</b> At <c>V7.0.0-rc.3</c> (and on its main branch of 2026-11-30) <c>KafkaProducerPool.Key</c> holds the
    /// bootstrap servers, client id, TLS, the three SASL fields, <c>EnableIdempotence</c>, <c>Acks</c>, <c>Linger</c> and <c>BatchSize</c> and not the <c>Partitioner</c>, so options that differ
    /// by the partitioner alone borrow one Dekaf producer, and the first requested decides its partitioner for all of them. Which that is depends on the order senders are built, so the adapter
    /// cannot know: every topic whose effective options share a pool key with options that choose another partitioner (or none we can claim) is left unclaimed, and pruning is off for it.
    /// Members that agree keep their claim. The transport's own options are a member, because dead letters and retry-tier moves produce with them.
    /// </para>
    /// <para>
    /// This goes away with a Wolverine release whose pool key includes the partitioner (JasperFx/wolverine#6091): the grouping can then be removed, and the claim is each options object's own again.
    /// </para>
    /// </remarks>
    internal sealed class PooledClaims
    {
        private readonly KafkaTransport transport;
        private readonly bool v6DefaultsRestored;
        private readonly Dictionary<PoolKey, KafkaPartitioner?> byKey = [];

        private readonly string? serviceName;

        private PooledClaims(KafkaTransport transport, bool v6DefaultsRestored, string? serviceName)
        {
            this.transport = transport;
            this.v6DefaultsRestored = v6DefaultsRestored;
            this.serviceName = serviceName;
        }

        /// <summary>Groups the producers of <paramref name="transport" /> and its senders by Wolverine's pool key, and resolves each group's claim.</summary>
        /// <param name="transport">The transport.</param>
        /// <param name="endpoints">Its topics and topic groups.</param>
        /// <param name="v6DefaultsRestored"><c>WolverineOptions.V6DefaultsRestored</c>.</param>
        /// <param name="serviceName">The application's Wolverine service name, which the transport takes as its producers' client id where none is set.</param>
        public static PooledClaims Of(KafkaTransport transport, IEnumerable<KafkaTopic> endpoints, bool v6DefaultsRestored, string? serviceName)
        {
            PooledClaims claims = new(transport, v6DefaultsRestored, serviceName);
            Dictionary<PoolKey, List<KafkaPartitioner?>> members = [];

            Add(members, claims.KeyOf(null), Claim(ChosenBy(transport.ProducerConfig, v6DefaultsRestored)));

            foreach (KafkaTopic endpoint in endpoints)
            {
                // Only a topic something is sent to asks the pool for a producer.
                if (endpoint.Subscriptions.Count > 0)
                {
                    claims.Join(members, endpoint);
                }
            }

            foreach ((PoolKey key, List<KafkaPartitioner?> group) in members)
            {
                claims.byKey[key] = Resolve(group);
            }

            return claims;
        }

        /// <summary>The claim for <paramref name="endpoint" />: its pool group's when it has one, else its own options'.</summary>
        /// <param name="endpoint">A topic or topic group of the transport.</param>
        public KafkaPartitioner? For(KafkaTopic endpoint) =>
            byKey.TryGetValue(KeyOf(endpoint.ProducerConfig), out KafkaPartitioner? resolved)
                ? resolved
                : Claim(ChosenBy(endpoint.ProducerConfig ?? transport.ProducerConfig, v6DefaultsRestored));

        private void Join(Dictionary<PoolKey, List<KafkaPartitioner?>> members, KafkaTopic endpoint) =>
            Add(members, KeyOf(endpoint.ProducerConfig), Claim(ChosenBy(endpoint.ProducerConfig ?? transport.ProducerConfig, v6DefaultsRestored)));

        private static void Add(Dictionary<PoolKey, List<KafkaPartitioner?>> members, PoolKey key, KafkaPartitioner? claim)
        {
            if (!members.TryGetValue(key, out List<KafkaPartitioner?>? group))
            {
                group = [];
                members[key] = group;
            }

            group.Add(claim);
        }

        /// <summary>One claim for a group that shares a producer: none when any member has none or the members place keys by different hashes; else the hash, as its empty-key-safe variant if any member needs it.</summary>
        private static KafkaPartitioner? Resolve(List<KafkaPartitioner?> group)
        {
            if (group.Exists(static x => x is null) || group.Select(static x => x!.Name).Distinct(StringComparer.Ordinal).Count() > 1)
            {
                return null;
            }

            return group.Find(static x => ReferenceEquals(x, StickyMurmur2)) ?? group[0];
        }

        /// <summary>
        /// The effective options of a producer as the pool keys them: the connection fields a topic's own options inherit, and what the transport fills in when it starts, which a registry
        /// built before then has not seen (<c>KafkaTransport.ConnectAsync</c>: <c>EnableIdempotence ??= !V6DefaultsRestored</c>; <c>tryBuildSystemEndpoints</c>: <c>ProducerConfig.ClientId ??= ServiceName</c>).
        /// </summary>
        private PoolKey KeyOf(KafkaProducerOptions? own)
        {
            KafkaProducerOptions parent = transport.ProducerConfig;
            KafkaProducerOptions options = own ?? parent;

            return new PoolKey(
                options.BootstrapServers ?? parent.BootstrapServers,
                options.ClientId ?? parent.ClientId ?? serviceName,
                options.UseTls ?? parent.UseTls,
                options.SaslMechanism ?? parent.SaslMechanism,
                options.SaslUsername ?? parent.SaslUsername,
                options.SaslPassword ?? parent.SaslPassword,
                options.EnableIdempotence ?? !v6DefaultsRestored,
                options.Acks,
                options.Linger,
                options.BatchSize);
        }

        private readonly record struct PoolKey(
            string? BootstrapServers,
            string? ClientId,
            bool? UseTls,
            SaslMechanism? SaslMechanism,
            string? SaslUsername,
            string? SaslPassword,
            bool EnableIdempotence,
            Acks? Acks,
            TimeSpan? Linger,
            int? BatchSize);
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
    /// Each mapping was read at Dekaf <c>v1.25.0</c> (Wolverine 7's pin) and <c>v1.31.0</c> (the Dekaf driver's floor; the file is the same as at 1.30.0), <c>Producer/Partitioner.cs</c>, and the fast suite compares each
    /// with Dekaf's own partitioner. A value Dekaf adds is not claimed until a test classifies it.
    /// </summary>
    /// <param name="type">What the producer's options choose.</param>
    internal static KafkaPartitioner? Claim(PartitionerType type) =>
        type switch
        {
            // Murmur2.Hash, seed 0x9747b28c, sign mask 0x7fffffff, modulo the partition count: the Java client's. Murmur2 hashes an empty key too, and Murmur2Random randomises a null key only.
            PartitionerType.Murmur2 or PartitionerType.Murmur2Random => KafkaPartitioner.Murmur2,

            // Default and Sticky are one piece of code at Dekaf v1.25.0, v1.30.0 and v1.31.0: a non-empty key goes by that murmur2, a null or empty key to a sticky partition, so an empty key predicts nothing.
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

        public bool Listener { get; set; }

        public bool Sender { get; set; }

        public bool DeadLetter { get; set; }

        public string? ConsumerGroup { get; set; }

        public string? Serializer { get; set; }

        public bool CloudEvents { get; set; }

        public bool CustomMapper { get; set; }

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

            if (CustomMapper)
            {
                description += " · custom envelope mapper: header names may differ";
            }

            return new KafkaDiscoveredTopic(
                name,
                role,
                [.. messageTypes],
                Serializer,
                Listener && !DeadLetter ? ConsumerGroup : null,
                CloudEvents,
                Partitioner,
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
