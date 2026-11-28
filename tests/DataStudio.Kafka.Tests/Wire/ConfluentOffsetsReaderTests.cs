using Confluent.Kafka;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Confluent.Wire;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Kafka.Tests.Support;

using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// The offsets reader (D36, librdkafka #5040): a consumer that is never subscribed, with a dependent admin client over its handle. Built against
/// no broker here; what needs one (the lag read itself, and that the reader joins no group) is proved by the live suite.
/// </summary>
public class ConfluentOffsetsReaderTests
{
    private static (KafkaClusterDefinition Cluster, ConfluentClientEvents Events, KafkaEngineSnapshot Snapshot) Setup()
    {
        KafkaEngineOptions options = new();
        options.AddCluster("main", new ClientConfig { BootstrapServers = "localhost:1" });
        KafkaClusterDefinition cluster = new KafkaClusterRegistry(options).Get("main");
        CapturingLoggerProvider logs = new();
        ConfluentClientEvents events = new(new KafkaEngineLoggers(logs.CreateFactory()), new KafkaLogOnce(TimeProvider.System), TimeProvider.System);

        return (cluster, events, KafkaEngineSnapshot.Take(options));
    }

    [Fact]
    public void A_reader_has_a_group_id_of_its_own_and_draining_and_disposing_it_are_safe_in_any_number()
    {
        (KafkaClusterDefinition cluster, ConfluentClientEvents events, KafkaEngineSnapshot snapshot) = Setup();
        using ConfluentOffsetsReader reader = new(cluster, "data-studio-", events);

        reader.GroupId.Should().StartWith("data-studio-").And.HaveLength("data-studio-".Length + 32);
        reader.Admin.Should().NotBeNull();

        // Nothing is queued on a consumer nobody reads from, or the queue is served at once: neither blocks and neither throws.
        for (int i = 0; i < 20; i++)
        {
            reader.Drain();
        }

        reader.Dispose();
        reader.Dispose();
        reader.Drain();
    }

    [Fact]
    public void Two_readers_never_share_a_group_id()
    {
        (KafkaClusterDefinition cluster, ConfluentClientEvents events, KafkaEngineSnapshot snapshot) = Setup();
        using ConfluentOffsetsReader first = new(cluster, "data-studio-", events);
        using ConfluentOffsetsReader second = new(cluster, "data-studio-", events);

        first.GroupId.Should().NotBe(second.GroupId);
    }

    [Fact]
    public async Task One_drain_straight_after_construction_runs_the_hosts_token_hook_which_nothing_else_serves()
    {
        // librdkafka queues the token-refresh op on the main queue inside rd_kafka_new; the consumer redirects that queue to its poll queue and
        // the dependent admin client polls only its own result queue. The lag read drains before it asks, so the first read on an OAUTHBEARER
        // cluster does not wait out its timeout (REVIEW-CRASH-FIX).
        TaskCompletionSource called = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ClientConfig oauth = new()
        {
            BootstrapServers = "localhost:1",
            SecurityProtocol = SecurityProtocol.SaslPlaintext,
            SaslMechanism = SaslMechanism.OAuthBearer,
        };

        KafkaEngineOptions options = new();
        options.AddCluster("prod", oauth, c => c.OAuthBearerTokenRefresh((_, _) =>
        {
            called.TrySetResult();
            throw new InvalidOperationException("the token service is down");
        }));
        KafkaClusterDefinition cluster = new KafkaClusterRegistry(options).Get("prod");
        CapturingLoggerProvider logs = new();
        ConfluentClientEvents events = new(new KafkaEngineLoggers(logs.CreateFactory()), new KafkaLogOnce(TimeProvider.System), TimeProvider.System);

        using ConfluentOffsetsReader reader = new(cluster, "data-studio-", events);
        called.Task.IsCompleted.Should().BeFalse("the hook runs when the queue is served, on no thread of its own");

        reader.Drain();

        await called.Task.Bounded();
        logs.Entries.Should().NotContain(static x => x.Message.Contains("token service", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_driver_makes_the_readers_pool_and_creates_no_client_until_a_read_needs_one()
    {
        ServiceCollection services = new();
        services.AddLogging();
        KafkaEngineOptions options = new();
        options.AddCluster("prod", new ClientConfig { BootstrapServers = "unreachable.invalid:9092" });
        KafkaEngineRegistration.Add(services, _ => options, _ => new TestEngineSettings(TimeSpan.FromSeconds(5)));

        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);

        ConfluentWireFactory factory = provider.GetRequiredService<IKafkaWireFactory>().Should().BeOfType<ConfluentWireFactory>().Which;

        factory.OffsetsPool.ClientCount.Should().Be(0, "no consumer is built until the lag is read");
        factory.AdminPool.ClientCount.Should().Be(0, "no admin client exists until a read needs one");
    }
}
