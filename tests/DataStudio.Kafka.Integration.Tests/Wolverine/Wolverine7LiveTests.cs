using System.Reflection;

using DataStudio.Kafka.Confluent;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Predicates;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Windows;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

using JasperFx.CodeGeneration;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using global::Dekaf.Producer;

using Wolverine;
using Wolverine.Kafka;

namespace DataStudio.Kafka.Integration.Tests.Wolverine;

/// <summary>
/// A Wolverine 7 application beside the studio's engine, on Kafka 4.4 (3.0, decision 11). Wolverine 7's transport is Dekaf, whose group consumers speak only
/// KIP-848, so its listener's group is a <c>consumer</c> protocol group: this test shows that the engine lists the application's cluster, reads that group (its member, its
/// assignment and its lag) through <see cref="IKafkaDiagnostics" />, and that a key search over a topic Wolverine's own Dekaf producer wrote prunes to the one partition the
/// key maps to on the claim the adapter reads from Wolverine's options (murmur2 by default, CRC32 after <c>RestoreV6Defaults()</c>), which the sampled window verifies against what Dekaf really wrote; a topic that sets only a partitioner
/// shares Wolverine's pooled producer, and a round-robin topic places nothing by its key: both make no claim and are read whole (360-P).
/// </summary>
public abstract class Wolverine7LiveTests(Kafka4Fixture broker, KafkaDriverKind driver)
{
    private const int Partitions = 6;
    private const int Records = 600;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Key(int number) => "k-" + number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);

    [KafkaFact]
    public Task A_wolverine_7_applications_cluster_group_and_murmur2_keys_are_read_by_the_engine() =>
        RunAsync("default", restoreV6Defaults: false, topicPartitioner: null, claim: DataStudio.Kafka.Internal.WolverineTopicReader.StickyMurmur2);

    /// <summary>
    /// 360-P: a host that called <c>RestoreV6Defaults()</c> has Wolverine start its producers on librdkafka's <c>consistent_random</c>, which is CRC32 of the key; the adapter reads
    /// <c>WolverineOptions.V6DefaultsRestored</c>, claims <c>Crc32</c>, the sampled window verifies it against what Wolverine's own Dekaf producer wrote, and the key search prunes to the CRC32 partition.
    /// </summary>
    [KafkaFact]
    public Task A_restored_v6_producers_keys_are_claimed_as_crc32_verified_and_pruned() =>
        RunAsync("v6", restoreV6Defaults: true, topicPartitioner: null, claim: KafkaPartitioner.Crc32);

    /// <summary>
    /// 360-P, REVIEW-360-P F1: a topic whose producer options differ from the transport's by the partitioner alone shares Wolverine's pooled producer with it, so the adapter claims nothing for it,
    /// nothing is pruned, and the record is found by a full read.
    /// </summary>
    [KafkaFact]
    public Task A_topic_that_sets_only_a_partitioner_shares_Wolverines_producer_so_no_claim_is_made_and_it_is_read_whole() =>
        RunAsync("topic-murmur2", restoreV6Defaults: true, topicPartitioner: PartitionerType.Murmur2, claim: null);

    /// <summary>360-P: a round-robin producer places a record by nothing about its key, so the adapter makes no claim, nothing is pruned, and the record is still found.</summary>
    [KafkaFact]
    public Task A_round_robin_topic_makes_no_claim_and_is_read_whole() =>
        RunAsync("round-robin", restoreV6Defaults: false, topicPartitioner: PartitionerType.RoundRobin, claim: null);

    /// <summary>
    /// 360-P re-check: the same topic with a distinct <c>Linger</c> has a producer of its own in Wolverine's pool (the pool keys by it), so nothing is shared, the topic's own
    /// <c>Murmur2</c> is what writes its keys, and the adapter claims it: murmur2, verified by the sample, pruned to its partition, and the record found.
    /// </summary>
    [KafkaFact]
    public Task A_topic_with_a_partitioner_and_a_linger_of_its_own_has_its_own_producer_and_claims_its_partitioner() =>
        RunAsync("topic-linger", restoreV6Defaults: true, topicPartitioner: PartitionerType.Murmur2, claim: KafkaPartitioner.Murmur2, topicLinger: TimeSpan.FromMilliseconds(7));

    private async Task RunAsync(string label, bool restoreV6Defaults, PartitionerType? topicPartitioner, KafkaPartitioner? claim, TimeSpan? topicLinger = null)
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        // 310-F decision 7: WolverineFx.Kafka 7.0.0-rc.3 pins Dekaf 1.25.0, and the driver brings 1.30.0, the higher of the two, which is what this process loads. Wolverine 7's producer, its
        // KIP-848 listener and the engine's own clients all run on that 1.30, so a Wolverine 7 rc.3 host on Dekaf 1.30 is proven by this test and not assumed.
        string? dekafVersion = typeof(global::Dekaf.Kafka).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        DekafClientGuard.ReleaseVersion(dekafVersion).Should().BeGreaterThanOrEqualTo(new Version(1, 30, 0), "the Dekaf this test runs on is the driver's floor or later, not the 1.25.0 Wolverine 7 rc.3 pins (loaded: " + dekafVersion + ")");

        string service = "wolv7-" + label + "-" + broker.RunId;

        await using LiveContractCluster admin = LiveContractCluster.Open(broker);
        string listen = admin.NewTopic("wolv7in");
        string send = admin.NewTopic("wolv7out");
        await admin.CreateTopicAsync(listen, 1);
        await admin.CreateTopicAsync(send, Partitions);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddWolverine(options =>
        {
            options.ServiceName = service;

            if (restoreV6Defaults)
            {
                options.RestoreV6Defaults();
            }

            options.UseKafka(broker.Bootstrap).ConfigureClient(client =>
            {
                client.BootstrapServers = broker.Bootstrap;
                client.SaslMechanism = global::Dekaf.Security.Sasl.SaslMechanism.Plain;
                client.SaslUsername = "admin";
                client.SaslPassword = KafkaFixture.Password("admin");
            });
            options.ListenToKafkaTopic(listen);
            KafkaSubscriberConfiguration sender = options.PublishMessage<WolverineLiveFact>().ToKafkaTopic(send);

            if (topicPartitioner is { } chosen)
            {
                // The realistic setup: the partitioner alone. Wolverine 7.0.0-rc.3's KafkaProducerPool keys a producer by every option that reaches the builder except the Partitioner (a Wolverine
                // defect, also on its main branch), so this topic shares the transport's producer and which partitioner writes its keys depends on who asked the pool first. The adapter knows that
                // and claims nothing for it (360-P, REVIEW-360-P F1); without the check this setup was claimed as the topic's own and D39's sampling had to find the mismatch.
                sender.ConfigureProducer(producer =>
                {
                    producer.Partitioner = chosen;
                    producer.Linger = topicLinger;
                });
            }

            options.Durability.Mode = DurabilityMode.Solo;
            options.Discovery.DisableConventionalDiscovery();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
        });
        // The adapter chooses no driver (#109: one explicit UseDekaf() or UseConfluent(), plan decision 4 as amended on 2026-11-30): the host says which client reads its clusters.
        builder.Services.AddDataStudio().AddKafka(kafka =>
        {
            _ = driver == KafkaDriverKind.Dekaf ? kafka.UseDekaf() : kafka.UseConfluent();
            kafka.UseWolverineKafka();
        });

        await using WebApplication app = builder.Build();
        await app.StartAsync(Token);

        try
        {
            // Keyed records, written by Wolverine's own producer (Dekaf's default partitioner): the key is the delivery's partition key.
            IMessageBus bus = app.MessageBus();

            for (int i = 0; i < Records; i++)
            {
                await bus.PublishAsync(new WolverineLiveFact("fact-" + i), new DeliveryOptions { PartitionKey = Key(i) });
            }

            // PublishAsync returns when Wolverine has the message, not when the broker has the record, and the plan below samples the window for the claim: wait, on the broker's own count, until
            // every record is in (a plan made while the sender was still flushing found too few records to verify murmur2 and fell back to a scan).
            await WaitForRecordsAsync(admin, send);

            // The engine lists the application's cluster, with the listener's group and the sender's topic.
            KafkaClusterRegistry registry = app.Services.GetRequiredService<KafkaClusterRegistry>();
            registry.Notes.Should().BeEmpty();
            KafkaClusterDefinition cluster = registry.Get("wolverine");

            if (driver == KafkaDriverKind.Dekaf)
            {
                // The neutral connection the adapter read from Wolverine's own options: the same broker, PLAIN, no TLS.
                KafkaNeutralConnection neutral = cluster.Connection.Should().BeOfType<KafkaNeutralConnection>().Subject;
                neutral.Consumer.BootstrapServers.Should().Be(broker.Bootstrap);
                neutral.Consumer.SaslMechanism.Should().Be(KafkaSaslMechanism.Plain);
                neutral.Consumer.UseTls.Should().BeFalse();
            }
            else
            {
                ConfluentCluster.ConsumerSettings(cluster)["bootstrap.servers"].Should().Be(broker.Bootstrap);
                ConfluentCluster.ConsumerSettings(cluster)["security.protocol"].Should().Be("sasl_plaintext");
                ConfluentCluster.ConsumerSettings(cluster)["sasl.mechanism"].Should().Be("PLAIN");
            }

            cluster.Descriptor(listen).Discovered!.ConsumerGroup.Should().Be(service);
            cluster.Descriptor(send).Discovered!.Role.Should().Be(KafkaTopicRole.Sender);
            cluster.Descriptor(send).Discovered!.Partitioner.Should().BeSameAs(claim, "the adapter claims what Wolverine's options chose, read after the host started");

            // The group reads: Dekaf's KIP-848 member, assigned the listener's partition. Waited on, because Wolverine's listener joins a moment after the host starts.
            IKafkaDiagnostics diagnostics = app.Services.GetRequiredService<IKafkaDiagnostics>();
            KafkaGroupStatus group = await WaitForMemberAsync(diagnostics, service, listen);

            group.Problem.Should().BeNull();
            group.Members.Should().ContainSingle("the one node of the application");
            group.Partitions.Select(static x => x.Topic).Should().Contain(listen);
            group.Partitions.Where(x => x.Topic == listen).Should().OnlyContain(static x => x.Lag == null || x.Lag >= 0);

            // A key search over the sender's topic reads the one partition the claimed partitioner maps the key to, after sampling the window verified the claim, and finds the record.
            // With no claim it reads every partition and still finds it.
            int key = 42;
            int? partition = claim?.Partition(System.Text.Encoding.UTF8.GetBytes(Key(key)), Partitions);

            IKafkaScanner scanner = app.Services.GetRequiredService<IKafkaScanner>();
            KafkaScanOwner owner = new("wolverine7-live");
            KafkaScanRequest request = new(
                "wolverine",
                [new KafkaTopicName(send)],
                new KafkaWindow(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1)),
                "key = '" + Key(key) + "'",
                KafkaReadGrant.Envelope);

            KafkaScanPlan plan = await scanner.PlanAsync(request, owner, Token);
            plan.Errors.Should().BeEmpty();

            if (partition is { } expected)
            {
                plan.Verdicts.Single().Kind.Should().Be(ClauseVerdictKind.PointLookup, "Wolverine's Dekaf producer wrote the keys by " + claim!.Name + ", which the sample verified (the plan said: " + plan.Verdicts.Single().Description + "; checks: " + string.Join(" | ", plan.Pruning.Select(static x => x.Check?.ToString() ?? "none")) + ")");
                plan.Ranges.Should().ContainSingle().Which.Partition.Should().Be(expected);
            }
            else
            {
                plan.Verdicts.Single().Kind.Should().NotBe(ClauseVerdictKind.PointLookup).And.NotBe(ClauseVerdictKind.PartitionPruned, "no partitioner was claimed");
                plan.Ranges.Should().HaveCount(Partitions, "nothing is pruned");
            }

            KafkaScanStart started = scanner.Start(plan, owner, confirmed: true);
            started.Refusal.Should().BeNull();

            await using KafkaScanHandle handle = started.Handle!;
            KafkaScanResult result = await handle.Result.WaitAsync(TimeSpan.FromMinutes(3), Token);

            result.StopReason.Should().Be(KafkaScanStopReason.Completed);
            handle.Matches.Should().ContainSingle().Which.Key.Text.Should().Be(Key(key));

            if (partition is { } found)
            {
                result.PruningSentences.Should().ContainSingle().Which.Should().Contain("partition " + found + " of " + Partitions).And.Contain(claim!.Name);
                handle.Matches.Single().Partition.Should().Be(found);
            }
            else
            {
                result.PruningSentences.Should().BeEmpty();
            }
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    private static async Task WaitForRecordsAsync(LiveContractCluster admin, string topic)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        using PeriodicTimer poll = new(TimeSpan.FromMilliseconds(250));
        WirePartition[] partitions = [.. Enumerable.Range(0, Partitions).Select(x => new WirePartition(topic, x))];

        do
        {
            WireResult<IReadOnlyList<WireOffset>> ends = await admin.Wire.ListOffsetsAsync(partitions, WireOffsetSpec.Latest, WireIsolation.ReadCommitted, deadline.Token);

            if (ends.IsOk && ends.Value.Sum(static x => x.Offset) >= Records)
            {
                return;
            }
        }
        while (await poll.WaitForNextTickAsync(deadline.Token));
    }

    private static async Task<KafkaGroupStatus> WaitForMemberAsync(IKafkaDiagnostics diagnostics, string group, string topic)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));

        using PeriodicTimer poll = new(TimeSpan.FromMilliseconds(500));

        do
        {
            KafkaGroupStatus status = await diagnostics.GetGroupAsync("wolverine", group, [topic], deadline.Token);

            if (status.Members.Count > 0)
            {
                return status;
            }
        }
        while (await poll.WaitForNextTickAsync(deadline.Token));

        throw new TimeoutException("Wolverine's group " + group + " has no member.");
    }
}

/// <summary>A Wolverine 7 application beside the studio's engine, read with the Confluent driver (3.0).</summary>
[Collection(KafkaCollections.V4)]
public sealed class Wolverine7ConfluentLiveTests(Kafka4Fixture broker) : Wolverine7LiveTests(broker, KafkaDriverKind.Confluent);

/// <summary>
/// The same application read with the Dekaf driver, the client Wolverine 7 itself uses (310-D decision 11): <c>UseWolverineKafka()</c> chooses no driver, and a Wolverine host that calls
/// <c>UseDekaf()</c> has its cluster, its KIP-848 group and its murmur2 keys read through the neutral connection the adapter contributes.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class Wolverine7DekafLiveTests(Kafka4Fixture broker) : Wolverine7LiveTests(broker, KafkaDriverKind.Dekaf);
