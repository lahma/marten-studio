using System.Security.Cryptography.X509Certificates;

using Dekaf.Admin;
using Dekaf.Metadata;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;

using DekafErrorCode = Dekaf.Protocol.ErrorCode;
using DekafIsolationLevel = Dekaf.Protocol.Messages.IsolationLevel;
using DekafTopicPartition = Dekaf.TopicPartition;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// <see cref="IKafkaWire" /> over Dekaf (D36): the admin calls run on the cluster's pooled admin facade under a deadline of the engine's request timeout, and a caller's
/// cancellation abandons the wait and never the call. Every Dekaf exception is mapped to a value here (<see cref="DekafErrors" />), and a call that ran into its deadline is
/// <c>Unavailable</c>: Dekaf cannot tell a listener that does not speak TLS from an unreachable host, so neither can the engine, and on a TLS cluster the code says so (<c>TimedOutTls</c>).
/// </summary>
internal sealed class DekafWire(
    KafkaClusterDefinition cluster,
    DekafAdminPool pool,
    KafkaEngineSnapshot options,
    DekafClientLoggers clientLoggers,
    KafkaEngineLoggers loggers,
    X509Certificate2Collection? trustedRoots = null) : IKafkaWire
{
    /// <inheritdoc />
    public string ClusterKey => cluster.Key;

    private bool UseTls => DekafClientSettings.AdminEndpoint(cluster).UseTls;

    /// <inheritdoc />
    public Task<WireResult<WireMetadata>> GetMetadataAsync(CancellationToken cancellationToken) =>
        Admin(
            WireCall.Metadata,
            ClusterKey,
            async (admin, token) =>
            {
                // One all-topics Metadata request sent for this call (D38): never Dekaf's cache, which is up to 15 minutes old.
                DekafMetadataView view = await admin.ReadMetadataAsync(token).ConfigureAwait(false);
                List<WireTopicInfo> topics = [];

                foreach (TopicInfo info in view.Topics)
                {
                    topics.Add(new WireTopicInfo(
                        info.Name,
                        [.. info.Partitions.Select(ToPartitionInfo)],
                        info.ErrorCode != DekafErrorCode.None ? DekafErrors.Map(info.ErrorCode, WireCall.Metadata, info.Name) : null));
                }

                return WireResult<WireMetadata>.Ok(new WireMetadata(topics)
                {
                    Brokers = [.. view.Brokers.Select(static x => new WireNode(x.NodeId, x.Host, x.Port))],
                });
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<IReadOnlyList<WireTopicDescription>>> DescribeTopicsAsync(IReadOnlyList<KafkaTopicName> topics, CancellationToken cancellationToken) =>
        Admin<IReadOnlyList<WireTopicDescription>>(
            WireCall.DescribeTopics,
            topics.Count == 1 ? topics[0].Value : ClusterKey,
            async (admin, token) =>
            {
                // DescribeTopicPartitions (Kafka 3.8 and later) and never DescribeTopicsAsync, which sends a single-topic metadata request that creates the topic (SPIKE-310 Q1).
                IReadOnlyDictionary<string, TopicDescription> described = await admin.DescribeTopicPartitionsAsync(topics.Select(static x => x.Value), token).ConfigureAwait(false);

                // A topic the principal may not know is answered by name with an error code; one the broker left out is not found.
                return WireResult<IReadOnlyList<WireTopicDescription>>.Ok(
                [
                    .. topics.Select(topic => described.TryGetValue(topic.Value, out TopicDescription? description)
                        ? ToDescription(description)
                        : new WireTopicDescription(topic.Value, false, [], [], new WireError.NotFound(KafkaResourceType.Topic, topic.Value))),
                ]);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<WireClusterDescription>> DescribeClusterAsync(CancellationToken cancellationToken) =>
        Admin(
            WireCall.DescribeCluster,
            ClusterKey,
            async (admin, token) =>
            {
                // Dekaf answers a cluster description from its cached metadata too, so it is read from the fresh answer. It has no authorized operations of the cluster, and the pages read
                // none of them (SPIKE-310 Q1).
                DekafMetadataView view = await admin.ReadMetadataAsync(token).ConfigureAwait(false);

                return WireResult<WireClusterDescription>.Ok(new WireClusterDescription(
                    view.ClusterId,
                    view.ControllerId >= 0 ? view.ControllerId : null,
                    [.. view.Brokers.Select(static x => new WireNode(x.NodeId, x.Host, x.Port))],
                    []));
            },
            cancellationToken);

    /// <inheritdoc />
    public async Task<WireResult<IReadOnlyList<WireOffset>>> ListOffsetsAsync(
        IReadOnlyList<WirePartition> partitions,
        WireOffsetSpec spec,
        WireIsolation isolation,
        CancellationToken cancellationToken)
    {
        // One partition at most once per call (F6): Dekaf answers a duplicate with InvalidRequest, and the engine never sends one.
        if (partitions.Distinct().Count() != partitions.Count)
        {
            return WireResult<IReadOnlyList<WireOffset>>.Fail(new WireError.Failed("InvalidRequest", IsFatal: false));
        }

        if (partitions.Count == 0)
        {
            return WireResult<IReadOnlyList<WireOffset>>.Ok([]);
        }

        return await Admin<IReadOnlyList<WireOffset>>(
            WireCall.ListOffsets,
            ClusterKey,
            async (admin, token) =>
            {
                // Dekaf answers a partition it cannot lead-look-up with a whole-call LeaderNotAvailable after about 700 ms, never a per-partition value (SPIKE-310 Q1), so the partitions
                // are checked against the principal's metadata first, read afresh for this call, and the rest is asked.
                DekafMetadataView view = await admin.ReadMetadataAsync(token).ConfigureAwait(false);
                Dictionary<WirePartition, WireOffset> answers = [];
                List<WirePartition> askable = [];

                foreach (WirePartition partition in partitions)
                {
                    WireError? absent = AbsentPartition(view, partition);

                    if (absent is null)
                    {
                        askable.Add(partition);
                    }
                    else
                    {
                        answers[partition] = new WireOffset(partition, -1, null, null, absent);
                    }
                }

                if (askable.Count == 0)
                {
                    // Nothing can be asked, which a missing topic is only one cause of: with one topic the answer says which (not listed: not found; listed with no such partition or no leader:
                    // no leader yet), with several it names none, as the Confluent driver's does (the contract holds both).
                    WireError[] absent = [.. answers.Values.Select(static x => x.Error!)];
                    return WireResult<IReadOnlyList<WireOffset>>.Fail(partitions.Select(static x => x.Topic).Distinct().Count() == 1 ? absent[0] : new WireError.Unavailable("LeaderNotAvailable", Retriable: true));
                }

                if (askable.Count > 0)
                {
                    OffsetSpec offsetSpec = spec.Kind switch
                    {
                        WireOffsetSpecKind.Earliest => OffsetSpec.Earliest,
                        WireOffsetSpecKind.Latest => OffsetSpec.Latest,
                        WireOffsetSpecKind.MaxTimestamp => OffsetSpec.MaxTimestamp,
                        _ => OffsetSpec.Timestamp,
                    };

                    // Dekaf routes the request by its own cached leaders, so the client is first replaced by a fresh one when its cache differs from the answer above.
                    admin.AlignRouting(view, askable.Select(static x => new DekafTopicPartition(x.Topic, x.Partition)));

                    IReadOnlyDictionary<DekafTopicPartition, ListOffsetsResultInfo> result = await admin
                        .ListOffsetsAsync(
                            askable.Select(x => new TopicPartitionOffsetSpec
                            {
                                TopicPartition = new DekafTopicPartition(x.Topic, x.Partition),
                                Spec = offsetSpec,
                                Timestamp = spec.Kind == WireOffsetSpecKind.ForTimestamp ? spec.TimestampMs : null,
                            }),
                            isolation == WireIsolation.ReadCommitted ? DekafIsolationLevel.ReadCommitted : DekafIsolationLevel.ReadUncommitted,
                            token)
                        .ConfigureAwait(false);

                    foreach (WirePartition partition in askable)
                    {
                        answers[partition] = result.TryGetValue(new DekafTopicPartition(partition.Topic, partition.Partition), out ListOffsetsResultInfo? info)
                            ? new WireOffset(partition, info.Offset >= 0 ? info.Offset : -1, info.Timestamp >= 0 ? info.Timestamp : null, info.LeaderEpoch, null)
                            : new WireOffset(partition, -1, null, null, null);
                    }
                }

                return WireResult<IReadOnlyList<WireOffset>>.Ok([.. partitions.Select(x => answers[x])]);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<WireResult<WireTopicConfig>> DescribeTopicConfigAsync(KafkaTopicName topic, CancellationToken cancellationToken) =>
        Admin(
            WireCall.DescribeConfigs,
            topic.Value,
            async (admin, token) =>
            {
                IReadOnlyDictionary<ConfigResource, IReadOnlyList<ConfigEntry>> result = await admin.DescribeConfigsAsync(topic.Value, token).ConfigureAwait(false);
                IReadOnlyList<ConfigEntry> entries = result.Values.FirstOrDefault() ?? [];
                Dictionary<string, string?> values = new(StringComparer.Ordinal);

                foreach (string key in WireTopicConfig.KnownKeys)
                {
                    ConfigEntry? entry = entries.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.Ordinal));

                    if (entry is not null)
                    {
                        values[key] = entry.IsSensitive ? null : entry.Value;
                    }
                }

                return WireResult<WireTopicConfig>.Ok(new WireTopicConfig(topic.Value, values));
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<IReadOnlyList<WireGroupOffset>>> ListGroupOffsetsAsync(string groupId, IReadOnlyList<WirePartition> partitions, CancellationToken cancellationToken) =>
        Admin<IReadOnlyList<WireGroupOffset>>(
            WireCall.GroupOffsets,
            groupId,
            async (admin, token) =>
            {
                // No dependent client and no timeout-retire: managed code has neither librdkafka's NOT_COORDINATOR crash (#5040) nor its timeout-path use-after-free (#4605).
                // A request that names an unknown topic costs about 700 ms of Dekaf's retries, so the partitions go through the metadata first (SPIKE-310 Q1).
                DekafMetadataView view = await admin.ReadMetadataAsync(token).ConfigureAwait(false);
                HashSet<string> known = new(view.Topics.Select(static x => x.Name), StringComparer.Ordinal);
                List<WirePartition> askable = [.. partitions.Where(x => known.Contains(x.Topic))];
                Dictionary<WirePartition, WireGroupOffset> answers = [];

                foreach (WirePartition partition in partitions.Where(x => !known.Contains(x.Topic)))
                {
                    answers[partition] = new WireGroupOffset(partition, null, new WireError.NotFound(KafkaResourceType.Topic, partition.Topic));
                }

                if (askable.Count > 0)
                {
                    IReadOnlyDictionary<string, ConsumerGroupOffsetsResult> result = await admin
                        .ListConsumerGroupOffsetsAsync(groupId, [.. askable.Select(static x => new DekafTopicPartition(x.Topic, x.Partition))], token)
                        .ConfigureAwait(false);

                    if (!result.TryGetValue(groupId, out ConsumerGroupOffsetsResult? group))
                    {
                        return WireResult<IReadOnlyList<WireGroupOffset>>.Ok([.. askable.Select(static x => new WireGroupOffset(x, null, null)), .. answers.Values]);
                    }

                    if (group.ErrorCode != DekafErrorCode.None)
                    {
                        return WireResult<IReadOnlyList<WireGroupOffset>>.Fail(DekafErrors.Map(group.ErrorCode, WireCall.GroupOffsets, groupId));
                    }

                    foreach (WirePartition partition in askable)
                    {
                        answers[partition] = group.Offsets.TryGetValue(new DekafTopicPartition(partition.Topic, partition.Partition), out ConsumerGroupOffsetResult? offset)
                            ? new WireGroupOffset(
                                partition,
                                offset.ErrorCode == DekafErrorCode.None && offset.Offset is { Offset: >= 0 } committed ? committed.Offset : null,
                                offset.ErrorCode != DekafErrorCode.None ? DekafErrors.Map(offset.ErrorCode, WireCall.GroupOffsets, groupId) : null)
                            : new WireGroupOffset(partition, null, null);
                    }
                }

                return WireResult<IReadOnlyList<WireGroupOffset>>.Ok([.. partitions.Select(x => answers[x])]);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<WireGroupDescription>> DescribeGroupAsync(string groupId, CancellationToken cancellationToken) =>
        Admin(
            WireCall.DescribeGroup,
            groupId,
            async (admin, token) =>
            {
                IReadOnlyDictionary<string, GroupDescription> result = await admin.DescribeConsumerGroupsAsync(groupId, token).ConfigureAwait(false);

                if (!result.TryGetValue(groupId, out GroupDescription? description))
                {
                    return WireResult<WireGroupDescription>.Fail(new WireError.NotFound(KafkaResourceType.Group, groupId));
                }

                WireGroupType groupType = GroupTypeOf(description);

                return WireResult<WireGroupDescription>.Ok(new WireGroupDescription(
                    description.GroupId,
                    description.State,
                    description.Members.Count,
                    string.IsNullOrEmpty(description.AssignorName) ? description.ProtocolData : description.AssignorName)
                {
                    GroupType = groupType,
                    Members =
                    [
                        .. description.Members.Select(member => new WireGroupMember(
                            member.MemberId ?? string.Empty,
                            member.ClientId ?? string.Empty,
                            member.ClientHost ?? string.Empty,
                            [.. (member.Assignment ?? []).Select(static x => new WirePartition(x.Topic, x.Partition))],

                            // Dekaf leaves a consumer-protocol member's empty target as null; the wire says an empty list for such a member and null only for a classic one, as librdkafka does (310-E).
                            groupType == WireGroupType.Consumer ? [.. (member.TargetAssignment ?? []).Select(static x => new WirePartition(x.Topic, x.Partition))] : null)),
                    ],
                });
            },
            cancellationToken);

    /// <summary>
    /// The group's protocol. Dekaf has no <c>GroupType</c> on a description (1.25.0 and 1.30.0 alike: only <c>GroupListing</c> has one, and the driver lists no groups, D37), so it is read from what each of Dekaf's two describe calls fills (measured on Kafka 4.4.0): <c>ConsumerGroupDescribe</c> (a consumer-protocol
    /// group, including a classic group a consumer-protocol member has joined) sets <c>GroupEpoch</c>, and the classic <c>DescribeGroups</c> never does. A <c>Dead</c> group is <see cref="WireGroupType.Unknown" />.
    /// </summary>
    internal static WireGroupType GroupTypeOf(GroupDescription description) =>
        string.Equals(description.State, "Dead", StringComparison.OrdinalIgnoreCase)
            ? WireGroupType.Unknown
            : description.GroupEpoch is not null ? WireGroupType.Consumer : WireGroupType.Classic;

    /// <inheritdoc />
    public IWireScanReader OpenReader(WireReaderOptions readerOptions) =>
        new DekafScanReader(DekafClientSettings.Consumer(cluster, readerOptions, options.RequestTimeout, trustedRoots), cluster.Key, clientLoggers);

    /// <summary>Why a partition cannot be asked for its offsets, from the metadata read for this call: not listed, no such partition, or no leader. <see langword="null" /> when it can be asked.</summary>
    private static WireError? AbsentPartition(DekafMetadataView view, WirePartition partition)
    {
        TopicInfo? topic = view.Topic(partition.Topic);

        if (topic is null)
        {
            return new WireError.NotFound(KafkaResourceType.Topic, partition.Topic);
        }

        // A partition the topic does not have is a partition with no leader, as it is for the Confluent driver: the topic is listed, so the answer must not say it is not found.
        if (!topic.Partitions.Any(x => x.PartitionIndex == partition.Partition) || view.Leader(partition.Topic, partition.Partition) is null)
        {
            return new WireError.Unavailable("LeaderNotAvailable", Retriable: true);
        }

        return null;
    }

    private static WirePartitionInfo ToPartitionInfo(PartitionInfo x) => new(x.PartitionIndex, x.LeaderId, [.. x.ReplicaNodes], [.. x.IsrNodes]);

    private static WireTopicDescription ToDescription(TopicDescription description) => new(
        description.Name,
        description.IsInternal,
        [.. description.Partitions.Select(ToPartitionInfo)],
        DekafOperations.Names(description.TopicAuthorizedOperations),
        description.ErrorCode != DekafErrorCode.None ? DekafErrors.Map(description.ErrorCode, WireCall.DescribeTopics, description.Name) : null);

    /// <summary>Runs one admin call under the engine's deadline and returns its value, or the error that withheld it.</summary>
    private async Task<WireResult<T>> Admin<T>(
        WireCall call,
        string resource,
        Func<DekafAdminReads, CancellationToken, Task<WireResult<T>>> run,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DekafAdminPool.Lease lease;

        try
        {
            lease = pool.Rent(cluster);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return WireResult<T>.Fail(DekafErrors.ForCluster(DekafErrors.Map(exception, call, resource), UseTls));
        }

        // The call has its own deadline, independent of the caller's: a caller's token abandons the wait and the call finishes (or times out) under its lease.
        CancellationTokenSource deadline = new(options.RequestTimeout);
        Task<WireResult<T>> work = Guard(call, resource, run, lease.Client, deadline.Token);

        _ = work.ContinueWith(
            static (_, state) =>
            {
                (DekafAdminPool.Lease held, CancellationTokenSource source) = ((DekafAdminPool.Lease, CancellationTokenSource)) state!;
                held.Dispose();
                source.Dispose();
            },
            (lease, deadline),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        return await work.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<WireResult<T>> Guard<T>(
        WireCall call,
        string resource,
        Func<DekafAdminReads, CancellationToken, Task<WireResult<T>>> run,
        DekafAdminReads admin,
        CancellationToken deadline)
    {
        try
        {
            return await run(admin, deadline).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            WireError error = DekafErrors.ForCluster(DekafErrors.Map(exception, call, resource), UseTls);

            // Only a failure that is not an ordinary answer is worth a line: the code names it, the exception's own text may quote a host value and is dropped.
            if (error is WireError.Failed)
            {
                string callName = call.ToString();
                string kind = exception.GetType().Name;
                KafkaEngineLog.CatalogReadFailed(loggers.Catalog, callName, ClusterKey, kind);
            }

            return WireResult<T>.Fail(error);
        }
    }
}

/// <summary>Decodes Dekaf's authorized-operations bitfield: bit <i>n</i> is the <c>AclOperation</c> whose value is <i>n</i> (KIP-430).</summary>
internal static class DekafOperations
{
    /// <summary>The names of the operations a bitfield allows; none for the "not returned" sentinel.</summary>
    /// <param name="bitfield">The bitfield.</param>
    public static string[] Names(int bitfield)
    {
        if (bitfield == int.MinValue)
        {
            return [];
        }

        List<string> names = [];

        foreach (AclOperation operation in Enum.GetValues<AclOperation>())
        {
            int bit = (int) operation;

            // Any (1) and All (2) are filters of a query, never operations a principal holds.
            if (bit is > 2 and < 31 && (bitfield & (1 << bit)) != 0)
            {
                names.Add(operation.ToString());
            }
        }

        return [.. names];
    }
}
