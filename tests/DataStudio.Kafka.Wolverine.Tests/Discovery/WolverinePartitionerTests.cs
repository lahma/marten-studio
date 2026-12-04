using Dekaf.Producer;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Internal;

using DataStudio.Kafka.Wolverine.Tests.Support;

using Wolverine;
using Wolverine.Kafka;
using Wolverine.Kafka.Internals;

namespace DataStudio.Kafka.Wolverine.Tests.Discovery;

/// <summary>
/// D43, the partitioner claim: the partitioner Wolverine 7's own options choose (<c>KafkaProducerOptions.Partitioner</c>, <c>WolverineOptions.V6DefaultsRestored</c>, read at
/// <c>V7.0.0-rc.4</c>), mapped to the engine's, and no claim where none places a keyed record as the engine would. The claim is only ever a claim: D39's sampling still proves it.
/// </summary>
public class WolverinePartitionerTests
{
    private static KafkaPartitioner? ClaimOf(WolverineOptions options, string topic = "out.v1", string cluster = "wolverine", string? tenant = null) =>
        WolverineRig.Contribute(options).Clusters.Single(x => x.Key == cluster && x.TenantId == tenant).Topics.Single(x => x.Name == topic).Partitioner;

    private static (WolverineOptions Options, KafkaTransport Transport, KafkaTopic Topic) Sender()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        KafkaTopic topic = WolverineRig.Send<OrderPlaced>(transport, "out.v1");

        return (options, transport, topic);
    }

    [Fact]
    public void Nothing_chosen_is_Dekafs_default_which_is_murmur2_with_an_empty_key_that_decides_nothing()
    {
        (WolverineOptions options, _, _) = Sender();

        KafkaPartitioner claim = ClaimOf(options)!;
        claim.Should().BeSameAs(WolverineTopicReader.StickyMurmur2);
        claim.Name.Should().Be("murmur2");
        claim.IsDeterministic([]).Should().BeFalse("Dekaf's default puts an empty key on a sticky partition (D38)");
        claim.IsDeterministic([1]).Should().BeTrue();
        claim.Partition([1, 2, 3], 6).Should().Be(KafkaPartitioner.Murmur2.Partition([1, 2, 3], 6));
    }

    [Fact]
    public void RestoreV6Defaults_is_librdkafkas_consistent_random_which_is_crc32_for_a_topic_with_and_without_options_of_its_own()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        KafkaTopic own = WolverineRig.Send<OrderPlaced>(transport, "own.v1");
        WolverineRig.OwnProducerConfig(own, new KafkaProducerOptions { BootstrapServers = "broker:9092" });
        options.RestoreV6Defaults();

        topic.ProducerConfig.Should().BeNull();
        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Crc32);
        ClaimOf(options, "own.v1").Should().BeSameAs(KafkaPartitioner.Crc32);
    }

    [Fact]
    public void A_partitioner_set_on_the_transport_wins_over_RestoreV6Defaults()
    {
        (WolverineOptions options, KafkaTransport transport, _) = Sender();
        options.RestoreV6Defaults();
        transport.ProducerConfig.Partitioner = PartitionerType.Murmur2;

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);
    }

    [Fact]
    public void A_partitioner_set_on_a_topics_own_options_wins_over_the_transports_and_over_RestoreV6Defaults()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        transport.ProducerConfig.Partitioner = PartitionerType.ConsistentRandom;
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);
        ClaimOf(options, "plain.v1").Should().BeSameAs(KafkaPartitioner.Crc32, "a topic with no options of its own uses the transport's");
    }

    [Fact]
    public void Options_that_differ_by_the_partitioner_alone_have_producers_of_their_own_so_each_topic_is_claimed_by_its_own()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        WolverineRig.Listen(transport, "in.v1");

        // KafkaProducerPool.Key has the Partitioner (V7.0.0-rc.4, JasperFx/wolverine#6091): out.v1 (murmur2) and the transport (consistent_random, from RestoreV6Defaults) are two producers.
        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);
        ClaimOf(options, "plain.v1").Should().BeSameAs(KafkaPartitioner.Crc32);
        ClaimOf(options, "in.v1").Should().BeSameAs(KafkaPartitioner.Crc32, "a topic that is only listened to produces, on another node, with the transport's options");
    }

    [Fact]
    public void A_topic_whose_own_partitioner_makes_no_claim_leaves_the_topics_of_the_transport_claimed()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.RoundRobin });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");

        ClaimOf(options).Should().BeNull();
        ClaimOf(options, "plain.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "it has its own producer, and it is the transport's");
    }

    /// <summary>
    /// <c>ToKafkaTopics()</c> and <c>BroadcastToTopicAsync</c> write into any topic through the transport's <c>wolverine.topics</c> endpoint, with the producer of that endpoint's own options
    /// (<c>KafkaSenderProtocol.cs:58</c>, <c>V7.0.0-rc.4</c>), so a topic claimed by another partitioner than the endpoint's holds records of both.
    /// </summary>
    [Fact]
    public void A_topic_whose_claim_differs_from_the_topic_routing_endpoints_is_not_claimed()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        KafkaTopic routing = WolverineRig.Send<string>(transport, KafkaTopic.WolverineTopicsName);
        WolverineRig.OwnProducerConfig(routing, new KafkaProducerOptions { Partitioner = PartitionerType.Fnv1A });

        ClaimOf(options).Should().BeNull("out.v1 is claimed as murmur2 and the routing endpoint writes it by fnv1a");
        ClaimOf(options, "plain.v1").Should().BeNull("plain.v1 is claimed as crc32 and the routing endpoint writes it by fnv1a");
    }

    [Fact]
    public void A_topic_whose_claim_is_the_topic_routing_endpoints_keeps_it_and_the_others_lose_it()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        WolverineRig.Send<OrderPlaced>(transport, "mur.v1");
        WolverineRig.OwnProducerConfig(transport.Topics["mur.v1"], new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2Random });
        KafkaTopic routing = WolverineRig.Send<string>(transport, KafkaTopic.WolverineTopicsName);
        WolverineRig.OwnProducerConfig(routing, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);
        ClaimOf(options, "mur.v1").Should().BeSameAs(KafkaPartitioner.Murmur2, "murmur2_random places a keyed record as murmur2 does");
        ClaimOf(options, "plain.v1").Should().BeNull("the transport's crc32 is not the routing endpoint's murmur2");
    }

    [Fact]
    public void A_topic_routing_endpoint_with_no_options_of_its_own_writes_by_the_transports()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        WolverineRig.Send<string>(transport, KafkaTopic.WolverineTopicsName);

        ClaimOf(options).Should().BeNull("BroadcastToTopicAsync writes with the transport's consistent_random, which is not murmur2");
        ClaimOf(options, "plain.v1").Should().BeSameAs(KafkaPartitioner.Crc32);
    }

    /// <summary>Dekaf's default and <c>Murmur2</c> place every non-empty key by the same murmur2, so a topic both may write keeps a claim, as the one that is safe for an empty key.</summary>
    [Fact]
    public void A_topic_whose_claim_is_the_same_hash_as_the_topic_routing_endpoints_keeps_it_as_the_empty_key_safe_one()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        WolverineRig.Send<string>(transport, KafkaTopic.WolverineTopicsName);

        ClaimOf(options).Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "the routing endpoint writes with the transport's default, which parks an empty key");
        ClaimOf(options, "plain.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2);

        KafkaTopic routing = transport.Topics[KafkaTopic.WolverineTopicsName];
        WolverineRig.OwnProducerConfig(routing, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2, "both are Murmur2");
        ClaimOf(options, "plain.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "the transport's default is the one that parks an empty key");
    }

    [Fact]
    public void With_no_subscription_on_the_topic_routing_endpoint_no_claim_changes()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        KafkaTopic routing = transport.Topics[KafkaTopic.WolverineTopicsName];
        WolverineRig.OwnProducerConfig(routing, new KafkaProducerOptions { Partitioner = PartitionerType.Fnv1A });

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);
        ClaimOf(options, "plain.v1").Should().BeSameAs(KafkaPartitioner.Crc32);
    }

    /// <summary>A dead letter is produced with the options of whichever listener failed (<c>KafkaListener.cs:724</c>, <c>V7.0.0-rc.4</c>), so the topic is never claimed, whatever endpoint the host gives it.</summary>
    [Fact]
    public void A_dead_letter_topic_is_never_claimed_even_when_the_host_also_listens_to_it()
    {
        (WolverineOptions options, KafkaTransport transport, _) = Sender();
        transport.DeadLetterQueueTopicName = "orders.dlq";
        WolverineRig.Listen(transport, "in.v1").NativeDeadLetterQueueEnabled = true;
        WolverineRig.OwnProducerConfig(WolverineRig.Listen(transport, "orders.dlq"), new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });

        WolverineRig.Contribute(options).Clusters.Single(x => x.Key == "wolverine").Topics.Single(x => x.Name == "orders.dlq").Role.Should().Be(KafkaTopicRole.DeadLetter);
        ClaimOf(options, "orders.dlq").Should().BeNull();
        ClaimOf(options).Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "a topic that is not a dead letter keeps its claim");
    }

    [Fact]
    public void A_topics_own_options_do_not_inherit_the_transports_partitioner_as_Wolverine_builds_the_producer()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        transport.ProducerConfig.Partitioner = PartitionerType.Fnv1A;
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { BootstrapServers = "broker:9092" });

        // KafkaTopic.GetEffectiveProducerConfig inherits the connection settings only, so this producer partitions with Dekaf's default.
        ClaimOf(options).Should().BeSameAs(WolverineTopicReader.StickyMurmur2);

        options.RestoreV6Defaults();

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Crc32, "RestoreV6Defaults fills the topic's own options where unset");
    }

    [Theory]
    [InlineData(PartitionerType.RoundRobin)]
    [InlineData(PartitionerType.Random)]
    public void A_partitioner_that_does_not_place_by_key_makes_no_claim(PartitionerType type)
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        WolverineRig.Send<OrderPlaced>(transport, "other.v1");
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = type });

        ClaimOf(options).Should().BeNull();
        ClaimOf(options, "other.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "the claim is per producer, and this topic has the transport's");
    }

    [Fact]
    public void A_topic_that_is_only_listened_to_is_claimed_from_the_same_options()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Listen(WolverineRig.Default(options), "in.v1");
        options.RestoreV6Defaults();

        ClaimOf(options, "in.v1").Should().BeSameAs(KafkaPartitioner.Crc32);
    }

    [Fact]
    public void A_tenant_is_claimed_from_its_own_transports_options_and_never_from_a_topics()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport named = WolverineRig.Named(options, "besteffort", "broker:9092");
        KafkaTopic topic = WolverineRig.Send<OrderPlaced>(named, "out.v1");
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Fnv1A });
        options.AddNamedKafkaBroker(new BrokerName("besteffort"), "broker:9092")
            .AddTenant("acme", "tenant:9092")
            .AddTenant("globex", x => x.ConfigureClient(static c => c.BootstrapServers = "globex:9092").ConfigureProducers(static p => p.Partitioner = PartitionerType.RoundRobin))
            .AddTenant("initech", x => x.ConfigureClient(static c => c.BootstrapServers = "initech:9092").ConfigureProducers(static p => p.Partitioner = PartitionerType.Consistent));
        WolverineRig.ConnectTenants(options, named);

        ClaimOf(options, cluster: "wolverine-besteffort").Should().BeSameAs(KafkaPartitioner.Fnv1a, "the parent's topic has its own options");
        ClaimOf(options, cluster: "wolverine-besteffort", tenant: "acme").Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "the tenant's producer is built from the tenant transport's options alone");
        ClaimOf(options, cluster: "wolverine-besteffort", tenant: "globex").Should().BeNull();
        ClaimOf(options, cluster: "wolverine-besteffort", tenant: "initech").Should().BeSameAs(KafkaPartitioner.Crc32);

        options.RestoreV6Defaults();

        ClaimOf(options, cluster: "wolverine-besteffort", tenant: "acme").Should().BeSameAs(KafkaPartitioner.Crc32, "what the transport would fill in when it starts");
        ClaimOf(options, cluster: "wolverine-besteffort", tenant: "globex").Should().BeNull("a partitioner set by the tenant wins");
    }

    /// <summary>Every producer into a tenant's cluster uses the tenant transport's options (<c>KafkaTenant.cs:19-20</c>, <c>KafkaTopic.cs:280-288</c>, <c>KafkaListener.cs:713-724</c> at <c>V7.0.0-rc.4</c>), so its dead-letter topic is claimed, with the tenant's claim.</summary>
    [Fact]
    public void A_tenants_dead_letter_topic_is_claimed_with_the_tenants_claim_while_the_parents_is_not()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport named = WolverineRig.Named(options, "besteffort", "broker:9092");
        named.DeadLetterQueueTopicName = "orders.dlq";
        WolverineRig.Listen(named, "in.v1").NativeDeadLetterQueueEnabled = true;
        options.AddNamedKafkaBroker(new BrokerName("besteffort"), "broker:9092")
            .AddTenant("initech", x => x.ConfigureClient(static c => c.BootstrapServers = "initech:9092").ConfigureProducers(static p => p.Partitioner = PartitionerType.Consistent));
        WolverineRig.ConnectTenants(options, named);

        ClaimOf(options, "orders.dlq", cluster: "wolverine-besteffort").Should().BeNull("the parent's dead letter is written with the options of whichever listener failed");
        ClaimOf(options, "orders.dlq", cluster: "wolverine-besteffort", tenant: "initech").Should().BeSameAs(KafkaPartitioner.Crc32, "every producer into a tenant's cluster uses the tenant's options");
    }

    /// <summary>Wolverine 7's <c>OutgoingKafkaRecord.Partition</c> is public, so a custom mapper can place records by something no claim describes (round three's U2).</summary>
    [Fact]
    public void A_topic_with_a_custom_envelope_mapper_makes_no_claim_and_a_default_mapper_keeps_its_claim_on_the_parent_and_on_a_tenant()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        WolverineRig.Send<OrderPlaced>(transport, "custom.v1").EnvelopeMapper = new PinningMapper();
        options.UseKafka("broker:9092").AddTenant("acme", "tenant:9092");
        WolverineRig.ConnectTenants(options, transport);

        ClaimOf(options, "plain.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2);
        ClaimOf(options, "custom.v1").Should().BeNull("a mapper may place records by something no claim describes");
        ClaimOf(options, "plain.v1", tenant: "acme").Should().BeSameAs(WolverineTopicReader.StickyMurmur2);
        ClaimOf(options, "custom.v1", tenant: "acme").Should().BeNull("the tenant's topic is the same endpoint, with the same mapper");
        WolverineRig.Contribute(options).Clusters.Single(static x => x.TenantId is null).Topics.Single(static x => x.Name == "custom.v1").Description
            .Should().Be("Wolverine sender" + KafkaWolverineText.CustomEnvelopeMapper);
    }

    /// <summary>Wolverine's raw-JSON mapper (<c>PublishRawJson()</c>) is its own and sets no partition, so its topics keep their claim and say only that headers may differ (F1).</summary>
    [Fact]
    public void A_topic_with_Wolverines_raw_JSON_mapper_keeps_its_claim_and_says_only_that_header_names_may_differ()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        KafkaTopic raw = WolverineRig.Send<OrderPlaced>(transport, "raw.v1");
        raw.EnvelopeMapper = (IKafkaEnvelopeMapper) Activator.CreateInstance(typeof(KafkaTopic).Assembly.GetType("Wolverine.Kafka.JsonOnlyMapper", throwOnError: true)!, raw)!;
        options.UseKafka("broker:9092").AddTenant("acme", "tenant:9092");
        WolverineRig.ConnectTenants(options, transport);

        ClaimOf(options, "raw.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2);
        ClaimOf(options, "raw.v1", tenant: "acme").Should().BeSameAs(WolverineTopicReader.StickyMurmur2);
        WolverineRig.Contribute(options).Clusters.Single(static x => x.TenantId is null).Topics.Single().Description
            .Should().Be("Wolverine sender" + KafkaWolverineText.CustomEnvelopeMapperHeaders);
    }

    /// <summary>A mapper on the topic-routing endpoint (<c>ToKafkaTopics().UseInterop(...)</c>) maps every record it routes into any topic, so no topic is claimed, on the parent and on a tenant (F2).</summary>
    [Fact]
    public void A_mapper_that_may_place_records_on_the_topic_routing_endpoint_takes_every_claim_away()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        WolverineRig.Send<string>(transport, KafkaTopic.WolverineTopicsName);
        options.UseKafka("broker:9092").AddTenant("acme", "tenant:9092");
        WolverineRig.ConnectTenants(options, transport);

        ClaimOf(options, "plain.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "control: the routing endpoint has the default mapper");
        ClaimOf(options, "plain.v1", tenant: "acme").Should().BeSameAs(WolverineTopicReader.StickyMurmur2);

        transport.Topics[KafkaTopic.WolverineTopicsName].EnvelopeMapper = new PinningMapper();

        ClaimOf(options, "plain.v1").Should().BeNull();
        ClaimOf(options, "plain.v1", tenant: "acme").Should().BeNull("the tenant's routing endpoint is the same endpoint, with the same mapper");
    }

    /// <summary>The routing endpoint's mapper counts with or without a subscription (<c>BroadcastToTopicAsync</c> needs none): Wolverine's raw-JSON one keeps every claim, a pinning one takes them all away (R1).</summary>
    [Fact]
    public void A_mapper_on_the_topic_routing_endpoint_counts_without_a_subscription_too()
    {
        WolverineOptions options = WolverineRig.Options();
        KafkaTransport transport = WolverineRig.Default(options);
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        KafkaTopic routing = transport.Topics[KafkaTopic.WolverineTopicsName];
        routing.Subscriptions.Should().BeEmpty("nothing is sent through the routing endpoint but a Broadcast");
        options.UseKafka("broker:9092").AddTenant("acme", "tenant:9092");
        WolverineRig.ConnectTenants(options, transport);

        routing.EnvelopeMapper = (IKafkaEnvelopeMapper) Activator.CreateInstance(typeof(KafkaTopic).Assembly.GetType("Wolverine.Kafka.JsonOnlyMapper", throwOnError: true)!, routing)!;

        ClaimOf(options, "plain.v1").Should().BeSameAs(WolverineTopicReader.StickyMurmur2, "Wolverine's raw-JSON mapper places nothing");
        ClaimOf(options, "plain.v1", tenant: "acme").Should().BeSameAs(WolverineTopicReader.StickyMurmur2);

        routing.EnvelopeMapper = new PinningMapper();

        ClaimOf(options, "plain.v1").Should().BeNull();
        ClaimOf(options, "plain.v1", tenant: "acme").Should().BeNull();
    }

    private sealed class PinningMapper : IKafkaEnvelopeMapper
    {
        public void MapIncomingToEnvelope(global::Wolverine.Envelope envelope, global::Dekaf.Consumer.ConsumeResult<string, byte[]> incoming)
        {
        }

        public void MapEnvelopeToOutgoing(global::Wolverine.Envelope envelope, OutgoingKafkaRecord outgoing) => outgoing.Partition = 1;
    }

    /// <summary>The mapping, spelled out, and every value Dekaf has: a value Dekaf adds fails here until someone classifies it (D43).</summary>
    [Fact]
    public void Every_Dekaf_partitioner_type_is_classified_and_a_new_one_fails_until_it_is()
    {
        Dictionary<PartitionerType, KafkaPartitioner?> expected = new()
        {
            [PartitionerType.Default] = WolverineTopicReader.StickyMurmur2,
            [PartitionerType.Sticky] = WolverineTopicReader.StickyMurmur2,
            [PartitionerType.Murmur2] = KafkaPartitioner.Murmur2,
            [PartitionerType.Murmur2Random] = KafkaPartitioner.Murmur2,
            [PartitionerType.Consistent] = KafkaPartitioner.Crc32,
            [PartitionerType.ConsistentRandom] = KafkaPartitioner.Crc32,
            [PartitionerType.Fnv1A] = KafkaPartitioner.Fnv1a,
            [PartitionerType.Fnv1ARandom] = KafkaPartitioner.Fnv1a,
            [PartitionerType.RoundRobin] = null,
            [PartitionerType.Random] = null,
        };

        Enum.GetValues<PartitionerType>().Should().BeEquivalentTo(expected.Keys, "a new PartitionerType must be read in Dekaf's Producer/Partitioner.cs and classified here");

        foreach ((PartitionerType type, KafkaPartitioner? claim) in expected)
        {
            WolverineTopicReader.Claim(type).Should().BeSameAs(claim, type.ToString());
        }

        WolverineTopicReader.Claim((PartitionerType) 999).Should().BeNull("a value this build does not know is never claimed");
    }
}

/// <summary>
/// The claimed partitioners against Dekaf's own, key by key (D43): the engine's <see cref="KafkaPartitioner" /> places a record where the Dekaf partitioner its claim stands for does,
/// for every non-empty key and partition count tried, and for an empty key wherever the engine says the key alone decides.
/// </summary>
public class WolverinePartitionerParityTests
{
    private static readonly int[] PartitionCounts = [1, 2, 3, 5, 6, 7, 12, 16, 31, 50, 100, 257];

    public static TheoryData<PartitionerType> Claimed() =>
    [
        PartitionerType.Default, PartitionerType.Sticky, PartitionerType.Murmur2, PartitionerType.Murmur2Random,
        PartitionerType.Consistent, PartitionerType.ConsistentRandom,
        PartitionerType.Fnv1A, PartitionerType.Fnv1ARandom,
    ];

    private static IPartitioner DekafOf(PartitionerType type) =>
        type switch
        {
            PartitionerType.Default => new DefaultPartitioner(),
            PartitionerType.Sticky => new StickyPartitioner(),
            PartitionerType.Murmur2 => new Murmur2Partitioner(),
            PartitionerType.Murmur2Random => new Murmur2RandomPartitioner(),
            PartitionerType.Consistent => new ConsistentPartitioner(),
            PartitionerType.ConsistentRandom => new ConsistentRandomPartitioner(),
            PartitionerType.Fnv1A => new Fnv1APartitioner(),
            PartitionerType.Fnv1ARandom => new Fnv1ARandomPartitioner(),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

    private static IEnumerable<byte[]> Keys()
    {
        // Every length around the 4-byte blocks of murmur2, then random bytes (high bits set, so the sign handling is reached), then text and a few fixed keys.
        Random random = new(20261201);

        for (int length = 1; length <= 40; length++)
        {
            for (int repeat = 0; repeat < 30; repeat++)
            {
                byte[] key = new byte[length];
                random.NextBytes(key);
                yield return key;
            }
        }

        for (int i = 0; i < 2000; i++)
        {
            yield return System.Text.Encoding.UTF8.GetBytes("order-" + i);
            yield return System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString());
        }

        yield return [0];
        yield return [0xFF];
        yield return [0xFF, 0xFF, 0xFF, 0xFF];
        yield return [0x80, 0x00, 0x00, 0x00];
    }

    [Theory]
    [MemberData(nameof(Claimed))]
    public void The_claimed_engine_partitioner_places_every_key_where_Dekafs_does(PartitionerType type)
    {
        KafkaPartitioner claimed = WolverineTopicReader.Claim(type)!;
        IPartitioner dekaf = DekafOf(type);
        int compared = 0;

        foreach (byte[] key in Keys())
        {
            claimed.IsDeterministic(key).Should().BeTrue("a non-empty key is placed by its bytes");

            foreach (int count in PartitionCounts)
            {
                claimed.Partition(key, count).Should().Be(dekaf.Partition("t", key, keyIsNull: false, count), "{0}, key {1}, {2} partitions", type, Convert.ToHexString(key), count);
                compared++;
            }
        }

        compared.Should().BeGreaterThan(50_000);
    }

    [Theory]
    [MemberData(nameof(Claimed))]
    public void The_claim_for_an_empty_key_is_made_only_where_Dekaf_places_it_the_same_way(PartitionerType type)
    {
        KafkaPartitioner claimed = WolverineTopicReader.Claim(type)!;
        IPartitioner dekaf = DekafOf(type);

        // Dekaf's Default and Sticky park an empty key on a sticky partition, and ConsistentRandom randomises it: the claim says an empty key decides no partition, so a search for
        // the empty key is never pruned and cannot miss records (D38). The engine's Crc32 says the same for Consistent, which does place it (CRC32 of nothing), a caution that only costs pruning.
        if (type is PartitionerType.Default or PartitionerType.Sticky or PartitionerType.ConsistentRandom or PartitionerType.Consistent)
        {
            claimed.IsDeterministic([]).Should().BeFalse(type + " places an empty key by nothing the key says");
            return;
        }

        claimed.IsDeterministic([]).Should().BeTrue(type + " hashes an empty key, and the engine's claim does the same");

        foreach (int count in PartitionCounts)
        {
            claimed.Partition([], count).Should().Be(dekaf.Partition("t", [], keyIsNull: false, count), "{0}, {1} partitions", type, count);
        }
    }
}

internal sealed record OrderPlaced;
