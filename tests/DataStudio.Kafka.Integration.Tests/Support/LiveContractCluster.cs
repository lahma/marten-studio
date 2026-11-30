using Confluent.Kafka;
using Confluent.Kafka.Admin;

using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Tests.Contract;

namespace DataStudio.Kafka.Integration.Tests.Support;

/// <summary>
/// The contract cluster over a real broker (decision 12.3): seeding is test code, as <c>admin</c>, and every timestamp is in the past (F7,
/// Kafka 4.0 refuses one an hour ahead). Topics are named <c>ks.{label}.{runId}.{n}</c> and deleted when the cluster is disposed, so a reused
/// broker does not collect them. The engine under test reads as the principal asked for; the seeding is always <c>admin</c>.
/// </summary>
internal sealed class LiveContractCluster : IContractCluster
{
    private readonly KafkaFixture fixture;
    private readonly IAdminClient admin;
    private IProducer<byte[], byte[]> producer;
    private readonly List<string> topics = [];
    private int counter;

    private LiveContractCluster(KafkaFixture fixture, EngineHarness engine)
    {
        this.fixture = fixture;
        Engine = engine;
        admin = new AdminClientBuilder(fixture.Client("admin")).Build();
        producer = new ProducerBuilder<byte[], byte[]>(new ProducerConfig(fixture.Client("admin")) { LingerMs = 5, Acks = Acks.All }).Build();
    }

    public EngineHarness Engine { get; }

    public IKafkaWire Wire => Engine.Wire;

    /// <summary>The broker the cluster seeds, for a test that needs a client of its own.</summary>
    public KafkaFixture Fixture => fixture;

    /// <summary>Opens the cluster for a principal; skips the test when there is no Docker (and fails on CI).</summary>
    /// <param name="fixture">The broker.</param>
    /// <param name="user">The principal the engine reads as.</param>
    /// <param name="requestTimeout">The engine's request timeout; the default when <see langword="null" />.</param>
    /// <param name="catalogTimeToLive">How long the engine's cached reads are reused (the shell's <c>RefreshInterval</c>); zero when <see langword="null" />, so that a read after a seed really reads.</param>
    /// <param name="driver">The driver the engine reads with; Confluent unless a suite says Dekaf.</param>
    public static LiveContractCluster Open(KafkaFixture fixture, string user = "admin", TimeSpan? requestTimeout = null, TimeSpan? catalogTimeToLive = null, KafkaDriverKind driver = KafkaDriverKind.Confluent)
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!fixture.Started)
        {
            throw new InvalidOperationException("The Kafka broker of " + fixture.Image + " is not running.");
        }

        return new LiveContractCluster(
            fixture,
            driver == KafkaDriverKind.Dekaf
                ? EngineHarness.ForDekaf(
                    fixture.Connection(user),
                    catalogTimeToLive,
                    configure: requestTimeout is { } dekafTimeout ? options => options.RequestTimeout = dekafTimeout : null,
                    trustedRoots: fixture.DekafTrust)
                : EngineHarness.ForClient(
                    fixture.Client(user),
                    catalogTimeToLive,
                    configure: requestTimeout is { } timeout ? options => options.RequestTimeout = timeout : null));
    }

    public string NewTopic(string label) =>
        $"ks.{label}.{fixture.RunId}.{Interlocked.Increment(ref counter)}";

    public async Task CreateTopicAsync(string topic, int partitions, IReadOnlyDictionary<string, string>? config = null)
    {
        await admin.CreateTopicsAsync(
        [
            new TopicSpecification
            {
                Name = topic,
                NumPartitions = partitions,
                ReplicationFactor = 1,
                Configs = config is null ? null : new Dictionary<string, string>(config),
            },
        ]);

        lock (topics)
        {
            topics.Add(topic);
        }

        // CreateTopics returns before every broker serves the topic's metadata: a DescribeConfigs straight after can answer "unknown topic"
        // (seen once on 3.9.2). Wait, bounded, until the topic is listed (a condition, not a delay).
        SpinWait.SpinUntil(() => TopicExists(fixture, topic), TimeSpan.FromSeconds(30)).Should().BeTrue("the broker lists the topic that was just created");
    }

    public async Task AddPartitionsAsync(string topic, int totalPartitions)
    {
        await admin.CreatePartitionsAsync([new PartitionsSpecification { Topic = topic, IncreaseTo = totalPartitions }]);

        // Like a created topic, the new partitions are served by every broker a moment later: wait, bounded, until the all-topics metadata shows them.
        SpinWait.SpinUntil(() => PartitionCount(fixture, topic) >= totalPartitions, TimeSpan.FromSeconds(30)).Should().BeTrue("the broker lists the partitions that were just added");

        // The seeding producer keeps the topic's partition count it first saw (librdkafka refreshes it only periodically): a new one sees the added partitions at once.
        producer.Flush(TimeSpan.FromSeconds(30));
        producer.Dispose();
        producer = new ProducerBuilder<byte[], byte[]>(new ProducerConfig(fixture.Client("admin")) { LingerMs = 5, Acks = Acks.All }).Build();
    }

    private static int PartitionCount(KafkaFixture fixture, string topic)
    {
        using IAdminClient check = new AdminClientBuilder(new AdminClientConfig(fixture.Client("admin")) { AllowAutoCreateTopics = false }).Build();
        return check.GetMetadata(TimeSpan.FromSeconds(10)).Topics.FirstOrDefault(x => x.Topic == topic && x.Error.Code == ErrorCode.NoError)?.Partitions.Count ?? 0;
    }

    public Task<bool> TopicExistsAsync(string topic) => Task.FromResult(TopicExists(fixture, topic));

    /// <summary>Whether the broker lists the topic, asked by an admin client that does not auto-create (all topics, never a single one).</summary>
    /// <param name="fixture">The broker.</param>
    /// <param name="topic">The topic.</param>
    public static bool TopicExists(KafkaFixture fixture, string topic)
    {
        using IAdminClient check = new AdminClientBuilder(new AdminClientConfig(fixture.Client("admin")) { AllowAutoCreateTopics = false }).Build();
        return check.GetMetadata(TimeSpan.FromSeconds(10)).Topics.Any(x => x.Topic == topic && x.Error.Code == ErrorCode.NoError);
    }

    public Task ProduceAsync(string topic, int partition, IReadOnlyList<ContractRecord> records)
    {
        foreach (ContractRecord record in records)
        {
            producer.Produce(new TopicPartition(topic, partition), ToMessage(record));
        }

        producer.Flush(TimeSpan.FromSeconds(30));
        return Task.CompletedTask;
    }

    public Task<IContractTransaction> BeginTransactionAsync(string topic, int partition, IReadOnlyList<ContractRecord> records)
    {
        ProducerConfig config = new(fixture.Client("admin"))
        {
            TransactionalId = $"ks-test-{fixture.RunId}-{Interlocked.Increment(ref counter)}",
            TransactionTimeoutMs = 300_000,
            EnableIdempotence = true,
        };

        IProducer<byte[], byte[]> transactional = new ProducerBuilder<byte[], byte[]>(config).Build();

        try
        {
            transactional.InitTransactions(TimeSpan.FromSeconds(30));
            transactional.BeginTransaction();

            foreach (ContractRecord record in records)
            {
                transactional.Produce(new TopicPartition(topic, partition), ToMessage(record));
            }

            transactional.Flush(TimeSpan.FromSeconds(30));
            return Task.FromResult<IContractTransaction>(new LiveTransaction(transactional, () => SettledAsync(topic, partition)));
        }
        catch
        {
            transactional.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Waits until the transaction's markers are written: committing or aborting returns once the coordinator has decided, and the markers reach
    /// the partitions a moment later, so until then the last stable offset still holds the transaction's records back. A wait on a condition (the
    /// last stable offset reaching the high watermark), bounded at 30 seconds.
    /// </summary>
    private async Task SettledAsync(string topic, int partition)
    {
        WirePartition target = new(topic, partition);
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);

        while (true)
        {
            long stable = (await Wire.ListOffsetsAsync([target], WireOffsetSpec.Latest, WireIsolation.ReadCommitted, CancellationToken.None)).Value[0].Offset;
            long high = (await Wire.ListOffsetsAsync([target], WireOffsetSpec.Latest, WireIsolation.ReadUncommitted, CancellationToken.None)).Value[0].Offset;

            if (stable == high)
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The transaction on {topic}[{partition}] did not settle: the last stable offset is {stable} and the high watermark {high}.");
            }

            await Task.Yield();
        }
    }

    public async Task DeleteRecordsAsync(string topic, int partition, long before) =>
        await admin.DeleteRecordsAsync([new TopicPartitionOffset(topic, partition, before)]);

    public async Task<AppendBatch> ProduceAppendTimeAsync(string topic, int partition, int count, long afterMs)
    {
        TopicPartition target = new(topic, partition);
        DeliveryResult<byte[], byte[]> result;
        long first;

        // Records go one at a time until the broker's own clock reads later than afterMs: a poll of a condition, not an assumption that the
        // test's clock matches the broker's.
        do
        {
            result = await producer.ProduceAsync(target, new Message<byte[], byte[]> { Key = [1], Value = [1] });
            first = result.Offset.Value;
        }
        while (result.Timestamp.UnixTimestampMs <= afterMs);

        long max = result.Timestamp.UnixTimestampMs;
        long end = result.Offset.Value + 1;

        for (int i = 1; i < count; i++)
        {
            result = await producer.ProduceAsync(target, new Message<byte[], byte[]> { Key = [1], Value = [1] });
            max = Math.Max(max, result.Timestamp.UnixTimestampMs);
            end = result.Offset.Value + 1;
        }

        return new AppendBatch(first, end, max);
    }

    /// <summary>Commits a group's offset for a partition, as the host's own consumer would have.</summary>
    /// <param name="group">The group.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="offset">The offset to commit.</param>
    public async Task CommitGroupOffsetAsync(string group, string topic, int partition, long offset)
    {
        // Through the admin client the cluster already has: a consumer that spun on Commit while the group's coordinator was not ready and was then
        // disposed with a lookup in flight is librdkafka #5347's path (CI run 43212361402). Each retry is one awaited round trip.
        List<ConsumerGroupTopicPartitionOffsets> request = [new(group, [new TopicPartitionOffset(topic, partition, offset)])];
        AlterConsumerGroupOffsetsOptions options = new() { RequestTimeout = TimeSpan.FromSeconds(10) };
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);

        while (true)
        {
            try
            {
                await admin.AlterConsumerGroupOffsetsAsync(request, options);
                return;
            }
            catch (AlterConsumerGroupOffsetsException e) when (
                e.Results.Any(static x => IsCoordinatorNotReady(x.Error.Code) || x.Partitions.Any(static p => IsCoordinatorNotReady(p.Error.Code)))
                && DateTime.UtcNow < deadline)
            {
                // A new group's coordinator is still being elected or loaded on a fresh broker (CI, marten-latest run 43208517391):
                // the call is retried until the coordinator answers, a poll of a condition, not a delay.
            }
            catch (KafkaException e) when (IsCoordinatorNotReady(e.Error.Code) && DateTime.UtcNow < deadline)
            {
                // The same, reported for the whole call.
            }
        }
    }

    public Task<IAsyncDisposable> JoinGroupAsync(string group, string clientId, string topic) => JoinGroupAsync(group, clientId, topic, protocol: null);

    /// <summary>
    /// Joins as <see cref="JoinGroupAsync(string, string, string)" /> does, under the group protocol given: <see cref="GroupProtocol.Consumer" />
    /// is Kafka 4's own (KIP-848), where the broker assigns the partitions and describes the group through another request.
    /// </summary>
    public Task<IAsyncDisposable> JoinGroupAsync(string group, string clientId, string topic, GroupProtocol? protocol)
    {
        // The partitions from the all-topics metadata: a single-topic request is the one that can create a topic (D37).
        int partitions;

        using (IAdminClient check = new AdminClientBuilder(new AdminClientConfig(fixture.Client("admin")) { AllowAutoCreateTopics = false }).Build())
        {
            partitions = check.GetMetadata(TimeSpan.FromSeconds(10)).Topics.Single(x => x.Topic == topic).Partitions.Count;
        }

        ConsumerConfig config = new(fixture.Client("admin"))
        {
            GroupId = group,
            ClientId = clientId,
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            AllowAutoCreateTopics = false,
        };

        if (protocol is { } chosen)
        {
            config.GroupProtocol = chosen;
        }

        IConsumer<byte[], byte[]> consumer = new ConsumerBuilder<byte[], byte[]>(config).Build();

        try
        {
            consumer.Subscribe(topic);
            DateTime deadline = DateTime.UtcNow.AddSeconds(60);

            // The rebalance completes inside Consume: poll, a wait on a condition (every partition assigned), bounded at 60 seconds.
            while (consumer.Assignment.Count < partitions)
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException($"Group {group} did not assign the {partitions} partitions of {topic} to {clientId}.");
                }

                consumer.Consume(TimeSpan.FromMilliseconds(100));
            }

            return Task.FromResult<IAsyncDisposable>(new LiveMembership(consumer));
        }
        catch
        {
            consumer.Dispose();
            throw;
        }
    }

    public Task<IContractMember> JoinGroupMemberAsync(string group, string clientId, string topic, ContractGroupProtocol protocol, bool awaitAssignment)
    {
        ConsumerConfig config = new(fixture.Client("admin"))
        {
            GroupId = group,
            ClientId = clientId,
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            AllowAutoCreateTopics = false,
            GroupProtocol = protocol == ContractGroupProtocol.Consumer ? GroupProtocol.Consumer : GroupProtocol.Classic,
        };

        LiveMember member = new(new ConsumerBuilder<byte[], byte[]>(config).Build(), topic);

        try
        {
            if (awaitAssignment && !SpinWait.SpinUntil(() => member.Assigned > 0, TimeSpan.FromSeconds(60)))
            {
                throw new TimeoutException($"Group {group} did not assign a partition of {topic} to {clientId}.");
            }

            return Task.FromResult<IContractMember>(member);
        }
        catch
        {
            member.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    /// <summary>A consumer that keeps polling on a thread of its own until it is told to stop or is disposed: a member the group can rebalance around.</summary>
    private sealed class LiveMember : IContractMember
    {
        private readonly IConsumer<byte[], byte[]> consumer;
        private readonly CancellationTokenSource stop = new();
        private readonly Task loop;
        private volatile bool stalled;

        public LiveMember(IConsumer<byte[], byte[]> consumer, string topic)
        {
            this.consumer = consumer;
            consumer.Subscribe(topic);
            loop = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    if (stalled)
                    {
                        // Not polling is the point: the thread waits on the condition of its own disposal, a hundred milliseconds at a time.
                        stop.Token.WaitHandle.WaitOne(100);
                        continue;
                    }

                    try
                    {
                        consumer.Consume(TimeSpan.FromMilliseconds(100));
                    }
                    catch (ConsumeException)
                    {
                        // A refused group or a topic that is not there yet shows in the describe the test makes.
                    }
                }
            });
        }

        public int Assigned => consumer.Assignment.Count;

        public void StopPolling() => stalled = true;

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            await loop;

            try
            {
                consumer.Close();
            }
            finally
            {
                consumer.Dispose();
                stop.Dispose();
            }
        }
    }

    private static bool IsCoordinatorNotReady(ErrorCode code) =>
        code is ErrorCode.NotCoordinatorForGroup or ErrorCode.GroupLoadInProgress or ErrorCode.GroupCoordinatorNotAvailable;

    public async ValueTask DisposeAsync()
    {
        try
        {
            producer.Dispose();

            string[] created;

            lock (topics)
            {
                created = [.. topics];
            }

            if (created.Length > 0)
            {
                try
                {
                    await admin.DeleteTopicsAsync(created);
                }
                catch (DeleteTopicsException)
                {
                    // A topic already gone is not a failure of the test that used it.
                }
            }
        }
        finally
        {
            // Whatever the delete did, the admin client and the engine are disposed.
            admin.Dispose();
            await Engine.DisposeAsync();
        }
    }

    private static Message<byte[], byte[]> ToMessage(ContractRecord record)
    {
        Headers headers = [];

        foreach (KeyValuePair<string, string> header in record.Headers ?? [])
        {
            headers.Add(header.Key, System.Text.Encoding.UTF8.GetBytes(header.Value));
        }

        return new Message<byte[], byte[]>
        {
            Key = record.Key is null ? null! : System.Text.Encoding.UTF8.GetBytes(record.Key),
            Value = record.Value is null ? null! : System.Text.Encoding.UTF8.GetBytes(record.Value),
            Headers = headers,
            Timestamp = new Timestamp(record.TimestampMs, TimestampType.CreateTime),
        };
    }

    private sealed class LiveMembership(IConsumer<byte[], byte[]> consumer) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            try
            {
                consumer.Close();
            }
            finally
            {
                consumer.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class LiveTransaction(IProducer<byte[], byte[]> producer, Func<Task> settled) : IContractTransaction
    {
        private bool ended;

        public async Task CommitAsync()
        {
            ended = true;
            producer.CommitTransaction();
            await settled();
        }

        public async Task AbortAsync()
        {
            ended = true;
            producer.AbortTransaction();
            await settled();
        }

        public ValueTask DisposeAsync()
        {
            try
            {
                if (!ended)
                {
                    producer.AbortTransaction();
                }
            }
            catch (KafkaException)
            {
                // The broker aborts it at the transaction timeout.
            }

            producer.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
