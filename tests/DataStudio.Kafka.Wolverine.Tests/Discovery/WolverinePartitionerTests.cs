using Dekaf.Producer;

using DataStudio.Kafka.Internal;

using DataStudio.Kafka.Wolverine.Tests.Support;

using Wolverine;
using Wolverine.Kafka;
using Wolverine.Kafka.Internals;

namespace DataStudio.Kafka.Wolverine.Tests.Discovery;

/// <summary>
/// D43, the partitioner claim: the partitioner Wolverine 7's own options choose (<c>KafkaProducerOptions.Partitioner</c>, <c>WolverineOptions.V6DefaultsRestored</c>, read at
/// <c>V7.0.0-rc.3</c>), mapped to the engine's, and no claim where none places a keyed record as the engine would. The claim is only ever a claim: D39's sampling still proves it.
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
        // A Linger of its own gives the topic a producer of its own in Wolverine's pool (the pool does not key by the partitioner), so each keeps its choice.
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2, Linger = TimeSpan.FromMilliseconds(7) });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);
        ClaimOf(options, "plain.v1").Should().BeSameAs(KafkaPartitioner.Crc32, "a topic with no options of its own uses the transport's");
    }

    [Fact]
    public void Options_that_differ_by_the_partitioner_alone_share_Wolverines_producer_so_no_topic_of_the_group_is_claimed()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");
        WolverineRig.Listen(transport, "in.v1");

        // KafkaProducerPool.Key has no Partitioner: out.v1 (murmur2) and the transport (consistent_random, from RestoreV6Defaults) are one producer, and the first one asked for decides.
        ClaimOf(options).Should().BeNull();
        ClaimOf(options, "plain.v1").Should().BeNull();
        ClaimOf(options, "in.v1").Should().BeNull("a topic that is only listened to produces, on another node, with the same options");
    }

    [Fact]
    public void Options_that_differ_in_anything_the_pool_keys_on_keep_their_claims()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        options.RestoreV6Defaults();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2, BatchSize = 4096 });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);
        ClaimOf(options, "plain.v1").Should().BeSameAs(KafkaPartitioner.Crc32);
    }

    /// <summary>
    /// Wolverine fills <c>EnableIdempotence ??= !V6DefaultsRestored</c> into the transport's options and into each topic's own options when it starts, so a topic that leaves it unset
    /// shares the producer of a transport that set it to that value. A key that read the raw value would see them apart.
    /// </summary>
    [Fact]
    public void The_idempotence_Wolverine_fills_in_when_it_starts_is_part_of_the_pool_key()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        transport.ProducerConfig.EnableIdempotence = true;
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Fnv1A });

        ClaimOf(options).Should().BeNull("the topic's idempotence is filled in as true, the transport's own value, so they share one producer");

        options.RestoreV6Defaults();

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Fnv1a, "restored, the topic's is filled in as false and the transport's explicit true keeps it apart");
    }

    /// <summary>Wolverine sets the transport's producer client id to the service name when none is set (<c>tryBuildSystemEndpoints</c>), and a topic's own options inherit it.</summary>
    [Fact]
    public void The_client_id_the_transport_takes_from_the_service_name_is_part_of_the_pool_key_before_it_starts()
    {
        (WolverineOptions options, _, KafkaTopic topic) = Sender();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Fnv1A, ClientId = options.ServiceName });

        ClaimOf(options).Should().BeNull("the transport's client id will be the service name, which is this topic's own, so they share one producer");

        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Fnv1A, ClientId = "another" });

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Fnv1a);
    }

    [Fact]
    public void A_group_whose_members_choose_the_same_hash_keeps_that_claim_with_the_empty_key_caution_of_any_member()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        transport.ProducerConfig.Partitioner = PartitionerType.Murmur2Random;
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Murmur2 });

        ClaimOf(options).Should().BeSameAs(KafkaPartitioner.Murmur2);

        // Dekaf's default is in the group, and it parks an empty key: the whole group is claimed as it is.
        transport.ProducerConfig.Partitioner = null;

        ClaimOf(options).Should().BeSameAs(WolverineTopicReader.StickyMurmur2);
    }

    [Fact]
    public void A_group_with_a_member_that_makes_no_claim_or_another_hash_is_not_claimed()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.RoundRobin });
        WolverineRig.Send<OrderPlaced>(transport, "plain.v1");

        ClaimOf(options).Should().BeNull();
        ClaimOf(options, "plain.v1").Should().BeNull("it shares the producer, and the producer may be the round-robin one");
    }

    [Fact]
    public void A_topics_own_options_do_not_inherit_the_transports_partitioner_as_Wolverine_builds_the_producer()
    {
        (WolverineOptions options, KafkaTransport transport, KafkaTopic topic) = Sender();
        transport.ProducerConfig.Partitioner = PartitionerType.Fnv1A;
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { BootstrapServers = "broker:9092", Linger = TimeSpan.FromMilliseconds(7) });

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
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = type, Linger = TimeSpan.FromMilliseconds(7) });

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
        WolverineRig.OwnProducerConfig(topic, new KafkaProducerOptions { Partitioner = PartitionerType.Fnv1A, Linger = TimeSpan.FromMilliseconds(7) });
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
