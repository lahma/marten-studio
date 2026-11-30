using System.Text;

using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Tests.Support.FakeKafka;

using DataStudio.Postgres.Tests.Support;

namespace DataStudio.Kafka.Tests.Contract;

/// <summary>The contract cluster over the in-memory fake: seeding writes to the fake, and a <c>LogAppendTime</c> stamp is the manual clock.</summary>
internal sealed class FakeContractCluster : IContractCluster
{
    private static int topics;

    private readonly ContractPrincipal? principal;

    public FakeContractCluster(ContractPrincipal? principal = null)
    {
        this.principal = principal;
        Clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 8, 6, 0, 0, TimeSpan.Zero));
        Cluster = new FakeKafkaCluster(Clock) { RefuseGroupOnFetch = principal == ContractPrincipal.NoGroup };
        FakeWire = new FakeKafkaWire(Cluster, EngineHarness.ClusterKey);
        Engine = EngineHarness.ForWire(FakeWire, Clock);
    }

    public ManualTimeProvider Clock { get; }

    public FakeKafkaCluster Cluster { get; }

    public FakeKafkaWire FakeWire { get; }

    public EngineHarness Engine { get; }

    public IKafkaWire Wire => FakeWire;

    public string NewTopic(string label) => "ks." + label + "." + Interlocked.Increment(ref topics);

    public Task CreateTopicAsync(string topic, int partitions, IReadOnlyDictionary<string, string>? config = null)
    {
        Cluster.CreateTopic(topic, partitions, config);

        // The broker's describeonly principal has DESCRIBE on the topics and no READ.
        if (principal == ContractPrincipal.DescribeOnly)
        {
            Cluster.Deny(KafkaAclOperation.Read, KafkaResourceType.Topic, topic);
        }

        return Task.CompletedTask;
    }

    public Task AddPartitionsAsync(string topic, int totalPartitions)
    {
        Cluster.AddPartitions(topic, totalPartitions);
        return Task.CompletedTask;
    }

    public Task<bool> TopicExistsAsync(string topic) => Task.FromResult(Cluster.Topic(topic) is not null);

    public Task ProduceAsync(string topic, int partition, IReadOnlyList<ContractRecord> records)
    {
        foreach (ContractRecord record in records)
        {
            Append(topic, partition, record, null);
        }

        return Task.CompletedTask;
    }

    public Task<IContractTransaction> BeginTransactionAsync(string topic, int partition, IReadOnlyList<ContractRecord> records)
    {
        long id = Cluster.BeginTransaction();

        foreach (ContractRecord record in records)
        {
            Append(topic, partition, record, id);
        }

        return Task.FromResult<IContractTransaction>(new FakeTransaction(Cluster, topic, partition, id));
    }

    public Task DeleteRecordsAsync(string topic, int partition, long before)
    {
        Cluster.DeleteRecords(topic, partition, before);
        return Task.CompletedTask;
    }

    public Task<AppendBatch> ProduceAppendTimeAsync(string topic, int partition, int count, long afterMs)
    {
        long now = Clock.GetUtcNow().ToUnixTimeMilliseconds();
        Clock.Advance(TimeSpan.FromMilliseconds(Math.Max(1_000, afterMs - now + 1_000)));

        long first = Cluster.Topic(topic)!.Partitions[partition].End;
        long max = 0;

        for (int i = 0; i < count; i++)
        {
            max = Clock.GetUtcNow().ToUnixTimeMilliseconds();
            Cluster.Produce(topic, partition, Encoding.UTF8.GetBytes("k" + i), Encoding.UTF8.GetBytes("v" + i), null, 0);
            Clock.Advance(TimeSpan.FromSeconds(1));
        }

        return Task.FromResult(new AppendBatch(first, Cluster.Topic(topic)!.Partitions[partition].End, max));
    }

    public Task<IAsyncDisposable> JoinGroupAsync(string group, string clientId, string topic)
    {
        WirePartition[] partitions = [.. Enumerable.Range(0, Cluster.Topic(topic)!.Partitions.Count).Select(x => new WirePartition(topic, x))];
        Cluster.SetGroupMembers(group, "Stable", new WireGroupMember(clientId + "-" + Guid.NewGuid().ToString("N"), clientId, "/127.0.0.1", partitions));
        return Task.FromResult<IAsyncDisposable>(new FakeMembership(Cluster, group));
    }

    /// <summary>
    /// The members the fake's groups hold, in join order, each with the partitions it has taken over: a polling member takes what the broker means it to have as soon as nobody holds it, and a member
    /// that stopped polling keeps what it had and gives nothing up (the behaviour of Kafka 4's consumer protocol, measured on 4.4.0 by <see cref="WireContract" />).
    /// </summary>
    private readonly Dictionary<string, List<FakeMember>> groupMembers = new(StringComparer.Ordinal);

    public Task<IContractMember> JoinGroupMemberAsync(string group, string clientId, string topic, ContractGroupProtocol protocol, bool awaitAssignment)
    {
        FakeMember member = new(this, group, topic, clientId, clientId + "-" + Guid.NewGuid().ToString("N"), protocol);

        lock (groupMembers)
        {
            if (!groupMembers.TryGetValue(group, out List<FakeMember>? members))
            {
                groupMembers[group] = members = [];
            }

            members.Add(member);
            Publish(group);
        }

        return Task.FromResult<IContractMember>(member);
    }

    /// <summary>Works out every member's target and assignment, and what the fake answers a describe with. Held under the members' lock.</summary>
    private void Publish(string group)
    {
        List<FakeMember> members = groupMembers[group];

        if (members.Count == 0)
        {
            Cluster.SetGroup(group, "Empty", 0);
            return;
        }

        // The target is the broker's wish: the topic's partitions dealt round-robin, in join order.
        string topic = members[0].Topic;
        int partitions = Cluster.Topic(topic)!.Partitions.Count;

        foreach (FakeMember member in members)
        {
            member.Target = [];
        }

        for (int p = 0; p < partitions; p++)
        {
            members[p % members.Count].Target.Add(p);
        }

        // A polling member takes over a target partition nobody holds; one that is asked to give a partition up does so only if it polls.
        bool changed = true;

        while (changed)
        {
            changed = false;

            foreach (FakeMember member in members.Where(static x => !x.Stopped))
            {
                if (member.Assignment.RemoveAll(x => !member.Target.Contains(x)) > 0)
                {
                    changed = true;
                }

                foreach (int p in member.Target)
                {
                    if (!member.Assignment.Contains(p) && !members.Any(x => x.Assignment.Contains(p)))
                    {
                        member.Assignment.Add(p);
                        changed = true;
                    }
                }
            }
        }

        // The group is a consumer-protocol group as soon as one of its members joined with that protocol, and it keeps its classic members (a rolling upgrade).
        bool consumer = members.Any(static x => x.Protocol == ContractGroupProtocol.Consumer);

        Cluster.SetGroupMembers(
            group,
            "Stable",
            consumer ? WireGroupType.Consumer : WireGroupType.Classic,
            [
                .. members.Select(x => new WireGroupMember(
                    x.MemberId,
                    x.ClientId,
                    "/127.0.0.1",
                    [.. x.Assignment.Order().Select(p => new WirePartition(x.Topic, p))],
                    consumer ? [.. x.Target.Order().Select(p => new WirePartition(x.Topic, p))] : null)),
            ]);
    }

    private sealed class FakeMember(FakeContractCluster owner, string group, string topic, string clientId, string memberId, ContractGroupProtocol protocol) : IContractMember
    {
        public string Topic { get; } = topic;

        public string ClientId { get; } = clientId;

        public string MemberId { get; } = memberId;

        public ContractGroupProtocol Protocol { get; } = protocol;

        public List<int> Assignment { get; } = [];

        public List<int> Target { get; set; } = [];

        public bool Stopped { get; private set; }

        public void StopPolling()
        {
            lock (owner.groupMembers)
            {
                Stopped = true;
            }
        }

        public ValueTask DisposeAsync()
        {
            lock (owner.groupMembers)
            {
                owner.groupMembers[group].Remove(this);
                owner.Publish(group);
            }

            return ValueTask.CompletedTask;
        }
    }

    public async ValueTask DisposeAsync() => await Engine.DisposeAsync();

    private sealed class FakeMembership(FakeKafkaCluster cluster, string group) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            cluster.SetGroup(group, "Empty", 0);
            return ValueTask.CompletedTask;
        }
    }

    private void Append(string topic, int partition, ContractRecord record, long? transaction) =>
        Cluster.Produce(
            topic,
            partition,
            record.Key is null ? null : Encoding.UTF8.GetBytes(record.Key),
            record.Value is null ? null : Encoding.UTF8.GetBytes(record.Value),
            record.Headers is null ? null : [.. record.Headers.Select(static x => new WireHeader(x.Key, Encoding.UTF8.GetBytes(x.Value)))],
            record.TimestampMs,
            transaction);

    private sealed class FakeTransaction(FakeKafkaCluster cluster, string topic, int partition, long id) : IContractTransaction
    {
        private bool ended;

        public Task CommitAsync() => End(commit: true);

        public Task AbortAsync() => End(commit: false);

        public ValueTask DisposeAsync()
        {
            if (!ended)
            {
                End(commit: false);
            }

            return ValueTask.CompletedTask;
        }

        private Task End(bool commit)
        {
            if (!ended)
            {
                ended = true;
                cluster.EndTransaction(topic, partition, id, commit);
            }

            return Task.CompletedTask;
        }
    }
}

/// <summary><see cref="WireContract" /> on the fake.</summary>
public sealed class FakeWireContractTests : WireContract
{
    internal override Task<IContractCluster> OpenAsync() => Task.FromResult<IContractCluster>(new FakeContractCluster());
}

/// <summary><see cref="WindowContract" /> on the fake.</summary>
public sealed class FakeWindowContractTests : WindowContract
{
    internal override Task<IContractCluster> OpenAsync() => Task.FromResult<IContractCluster>(new FakeContractCluster());
}

/// <summary><see cref="ReaderAclContract" /> on the fake.</summary>
public sealed class FakeReaderAclContractTests : ReaderAclContract
{
    internal override Task<IContractCluster> OpenAsync(ContractPrincipal principal) =>
        Task.FromResult<IContractCluster>(new FakeContractCluster(principal));
}
