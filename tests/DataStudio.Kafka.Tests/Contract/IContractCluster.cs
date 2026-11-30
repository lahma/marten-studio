using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Tests.Contract;

/// <summary>A record a contract test seeds. A <c>null</c> value is a tombstone and a <c>null</c> key a null key.</summary>
/// <param name="Key">The key.</param>
/// <param name="Value">The value.</param>
/// <param name="TimestampMs">The producer's timestamp in Unix milliseconds (ignored by a <c>LogAppendTime</c> topic). Always in the past (F7).</param>
/// <param name="Headers">The headers.</param>
internal sealed record ContractRecord(string? Key, string? Value, long TimestampMs, IReadOnlyList<KeyValuePair<string, string>>? Headers = null);

/// <summary>A transaction a test left open; dispose aborts it if the test did not end it.</summary>
internal interface IContractTransaction : IAsyncDisposable
{
    Task CommitAsync();

    Task AbortAsync();
}

/// <summary>What <see cref="IContractCluster.ProduceAppendTimeAsync" /> produced.</summary>
/// <param name="FirstOffset">The offset of the first record whose broker timestamp is strictly after the asked-for time.</param>
/// <param name="EndOffset">One past the last record produced.</param>
/// <param name="MaxTimestampMs">The highest broker timestamp of the batch.</param>
internal sealed record AppendBatch(long FirstOffset, long EndOffset, long MaxTimestampMs);

/// <summary>
/// A cluster the contract suites run on: the fake in the fast suite, a real broker in the live suite. It seeds, and exposes the engine
/// over the cluster; the contract proves the fake behaves as Kafka does, so a fast test may rely on a behaviour only if the contract
/// proves it on both images.
/// </summary>
internal interface IContractCluster : IAsyncDisposable
{
    /// <summary>The engine over this cluster.</summary>
    EngineHarness Engine { get; }

    /// <summary>The wire of the cluster.</summary>
    IKafkaWire Wire { get; }

    /// <summary>A topic name no other test uses.</summary>
    string NewTopic(string label);

    Task CreateTopicAsync(string topic, int partitions, IReadOnlyDictionary<string, string>? config = null);

    /// <summary>Whether the topic exists, asked in a way that cannot create it (the live cluster asks as the seeding principal with auto-creation off).</summary>
    Task<bool> TopicExistsAsync(string topic);

    /// <summary>Raises the topic's partition count to <paramref name="totalPartitions" />, as a Kafka admin does; the cluster is wholly in the new state when this returns.</summary>
    Task AddPartitionsAsync(string topic, int totalPartitions);

    /// <summary>Appends records to one partition, in order.</summary>
    Task ProduceAsync(string topic, int partition, IReadOnlyList<ContractRecord> records);

    /// <summary>Appends records inside a transaction and leaves it open.</summary>
    Task<IContractTransaction> BeginTransactionAsync(string topic, int partition, IReadOnlyList<ContractRecord> records);

    /// <summary>Deletes every record before <paramref name="before" />.</summary>
    Task DeleteRecordsAsync(string topic, int partition, long before);

    /// <summary>
    /// On a <c>LogAppendTime</c> topic: produces <paramref name="count" /> records whose broker timestamps are all strictly after
    /// <paramref name="afterMs" />, waiting on a condition (the broker's clock reading later) rather than assuming the test's clock
    /// matches the broker's. Records produced while waiting precede <see cref="AppendBatch.FirstOffset" />.
    /// </summary>
    Task<AppendBatch> ProduceAppendTimeAsync(string topic, int partition, int count, long afterMs);

    /// <summary>
    /// Starts a consumer of <paramref name="topic" /> in <paramref name="group" /> with <paramref name="clientId" /> and returns once the group
    /// has assigned it every partition of the topic; disposing it leaves the group (D50's member list).
    /// </summary>
    Task<IAsyncDisposable> JoinGroupAsync(string group, string clientId, string topic);

    /// <summary>
    /// Starts one more member of <paramref name="group" /> under a protocol (310-E), which keeps polling until it is disposed or told to stop, so that a second member can be given its share. With
    /// <paramref name="awaitAssignment" /> it returns once the member owns a partition; without, as soon as the broker has it in the group (a member that has nothing yet).
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="clientId">The member's client id.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="protocol">The group protocol the member joins with.</param>
    /// <param name="awaitAssignment">Whether to wait until the member owns a partition.</param>
    Task<IContractMember> JoinGroupMemberAsync(string group, string clientId, string topic, ContractGroupProtocol protocol, bool awaitAssignment);
}

/// <summary>The group protocol a contract member joins with.</summary>
internal enum ContractGroupProtocol
{
    /// <summary>The classic protocol.</summary>
    Classic,

    /// <summary>Kafka 4's consumer protocol (KIP-848).</summary>
    Consumer,
}

/// <summary>A member of a group a contract test started: leaving the group when disposed.</summary>
internal interface IContractMember : IAsyncDisposable
{
    /// <summary>
    /// Stops the member polling, as a consumer stuck in its processing does: it stays in the group but never acknowledges a revocation, so a partition it owns is not given to anyone else while the
    /// broker still means to (the member that is to take it over has it as its target and not yet as its assignment).
    /// </summary>
    void StopPolling();
}
