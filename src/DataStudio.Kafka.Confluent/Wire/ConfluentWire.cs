using Confluent.Kafka;
using Confluent.Kafka.Admin;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Confluent.Wire;

/// <summary>
/// <see cref="IKafkaWire" /> over Confluent.Kafka (decisions 3 and 4.1): the admin calls run on the cluster's pooled admin client, a
/// caller's cancellation abandons the wait and never the call, and every Confluent exception is mapped to a value here.
/// </summary>
internal sealed class ConfluentWire(
    KafkaClusterDefinition cluster,
    KafkaAdminPool<IAdminClient> pool,
    KafkaAdminPool<ConfluentOffsetsReader> offsetsPool,
    KafkaEngineSnapshot options,
    string groupIdPrefix,
    ConfluentClientEvents events,
    KafkaEngineLoggers loggers) : IKafkaWire
{
    /// <inheritdoc />
    public string ClusterKey => cluster.Key;

    /// <inheritdoc />
    public Task<WireResult<WireMetadata>> GetMetadataAsync(CancellationToken cancellationToken) =>
        Admin(
            WireCall.Metadata,
            ClusterKey,
            async (client, _) =>
            {
                // GetMetadata is synchronous in Confluent: it runs on the thread pool, bounded by the request timeout.
                Metadata metadata = await Task.Run(() => client.GetMetadata(options.RequestTimeout), CancellationToken.None).ConfigureAwait(false);

                WireTopicInfo[] topics =
                [
                    .. metadata.Topics.Select(topic => new WireTopicInfo(
                        topic.Topic,
                        [.. topic.Partitions.Select(static x => new WirePartitionInfo(x.PartitionId, x.Leader, x.Replicas, x.InSyncReplicas))],
                        topic.Error.IsError ? ConfluentErrors.Map(topic.Error, WireCall.Metadata, topic.Topic) : null)),
                ];

                return WireResult<WireMetadata>.Ok(new WireMetadata(topics)
                {
                    Brokers = [.. (metadata.Brokers ?? []).Select(static x => new WireNode(x.BrokerId, x.Host, x.Port))],
                });
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<IReadOnlyList<WireTopicDescription>>> DescribeTopicsAsync(
        IReadOnlyList<KafkaTopicName> topics, CancellationToken cancellationToken) =>
        Admin<IReadOnlyList<WireTopicDescription>>(
            WireCall.DescribeTopics,
            topics.Count == 1 ? topics[0].Value : ClusterKey,
            async (client, resource) =>
            {
                DescribeTopicsOptions describeOptions = new() { IncludeAuthorizedOperations = true, RequestTimeout = options.RequestTimeout };
                IEnumerable<TopicDescription> descriptions;

                try
                {
                    DescribeTopicsResult result = await client
                        .DescribeTopicsAsync(TopicCollection.OfTopicNames(topics.Select(static x => x.Value)), describeOptions)
                        .ConfigureAwait(false);
                    descriptions = result.TopicDescriptions;
                }
                catch (DescribeTopicsException exception) when (exception.Results?.TopicDescriptions is not null)
                {
                    descriptions = exception.Results.TopicDescriptions;
                }

                return WireResult<IReadOnlyList<WireTopicDescription>>.Ok([.. descriptions.Select(Describe)]);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<WireClusterDescription>> DescribeClusterAsync(CancellationToken cancellationToken) =>
        Admin(
            WireCall.DescribeCluster,
            ClusterKey,
            async (client, _) =>
            {
                DescribeClusterResult result = await client
                    .DescribeClusterAsync(new DescribeClusterOptions { IncludeAuthorizedOperations = true, RequestTimeout = options.RequestTimeout })
                    .ConfigureAwait(false);

                return WireResult<WireClusterDescription>.Ok(new WireClusterDescription(
                    result.ClusterId,
                    result.Controller?.Id,
                    [.. (result.Nodes ?? []).Select(static x => new WireNode(x.Id, x.Host, x.Port))],
                    OperationNames(result.AuthorizedOperations)));
            },
            cancellationToken);

    /// <inheritdoc />
    public async Task<WireResult<IReadOnlyList<WireOffset>>> ListOffsetsAsync(
        IReadOnlyList<WirePartition> partitions,
        WireOffsetSpec spec,
        WireIsolation isolation,
        CancellationToken cancellationToken)
    {
        // One partition at most once per call (F6): librdkafka refuses duplicates, and the engine never sends one.
        if (partitions.Distinct().Count() != partitions.Count)
        {
            return WireResult<IReadOnlyList<WireOffset>>.Fail(new WireError.Failed("Local_InvalidArg", IsFatal: false));
        }

        if (partitions.Count == 0)
        {
            return WireResult<IReadOnlyList<WireOffset>>.Ok([]);
        }

        return await Admin<IReadOnlyList<WireOffset>>(
            WireCall.ListOffsets,
            ClusterKey,
            async (client, _) =>
            {
                OffsetSpec offsetSpec = spec.Kind switch
                {
                    WireOffsetSpecKind.Earliest => OffsetSpec.Earliest(),
                    WireOffsetSpecKind.Latest => OffsetSpec.Latest(),
                    WireOffsetSpecKind.MaxTimestamp => OffsetSpec.MaxTimestamp(),
                    _ => OffsetSpec.ForTimestamp(spec.TimestampMs),
                };

                List<TopicPartitionOffsetSpec> requests =
                [
                    .. partitions.Select(x => new TopicPartitionOffsetSpec
                    {
                        TopicPartition = new TopicPartition(x.Topic, x.Partition),
                        OffsetSpec = offsetSpec,
                    }),
                ];

                ListOffsetsOptions listOptions = new()
                {
                    IsolationLevel = isolation == WireIsolation.ReadCommitted ? IsolationLevel.ReadCommitted : IsolationLevel.ReadUncommitted,
                    RequestTimeout = options.RequestTimeout,
                };

                IEnumerable<ListOffsetsResultInfo> infos;

                try
                {
                    ListOffsetsResult result = await client.ListOffsetsAsync(requests, listOptions).ConfigureAwait(false);
                    infos = result.ResultInfos;
                }
                catch (ListOffsetsException exception) when (exception.Result?.ResultInfos is not null)
                {
                    // Per-partition failures arrive with the infos; each becomes that partition's error.
                    infos = exception.Result.ResultInfos;
                }
                catch (KafkaException exception) when (exception.Error.Code == ErrorCode.Local_NoEnt && partitions.Select(static x => x.Topic).Distinct().Count() == 1)
                {
                    // Measured on 3.9.2 and 4.4.0 (REVIEW-ENG-A 2): a topic the broker does not know fails the whole call with
                    // Local_NoEnt. librdkafka raises the same code whenever no requested partition has a leader ("No leaders found"),
                    // so a topic whose partitions are all offline, a partition the topic does not have and a topic the principal may
                    // not describe give it too (REVIEW-ENG-A-FIX 1). It is "not found" only when the all-topics metadata does not list
                    // the topic; otherwise it is a leader that is not there yet. With several topics the call names none, so it stays a failure.
                    string topic = partitions[0].Topic;
                    Metadata metadata = await Task.Run(() => client.GetMetadata(options.RequestTimeout), CancellationToken.None).ConfigureAwait(false);

                    return metadata.Topics.Any(x => string.Equals(x.Topic, topic, StringComparison.Ordinal))
                        ? WireResult<IReadOnlyList<WireOffset>>.Fail(new WireError.Unavailable("LeaderNotAvailable", Retriable: true))
                        : WireResult<IReadOnlyList<WireOffset>>.Fail(new WireError.NotFound(KafkaResourceType.Topic, topic));
                }

                return WireResult<IReadOnlyList<WireOffset>>.Ok([.. infos.Select(ToOffset)]);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<WireResult<WireTopicConfig>> DescribeTopicConfigAsync(KafkaTopicName topic, CancellationToken cancellationToken) =>
        Admin(
            WireCall.DescribeConfigs,
            topic.Value,
            async (client, resource) =>
            {
                try
                {
                    List<DescribeConfigsResult> results = await client
                        .DescribeConfigsAsync(
                            [new ConfigResource { Type = ResourceType.Topic, Name = topic.Value }],
                            new DescribeConfigsOptions { RequestTimeout = options.RequestTimeout })
                        .ConfigureAwait(false);

                    Dictionary<string, string?> entries = new(StringComparer.Ordinal);

                    foreach (string key in WireTopicConfig.KnownKeys)
                    {
                        if (results[0].Entries.TryGetValue(key, out ConfigEntryResult? entry))
                        {
                            entries[key] = entry.IsSensitive ? null : entry.Value;
                        }
                    }

                    return WireResult<WireTopicConfig>.Ok(new WireTopicConfig(topic.Value, entries));
                }
                catch (DescribeConfigsException exception) when (exception.Results is { Count: > 0 })
                {
                    Error error = exception.Results.Select(static x => x.Error).FirstOrDefault(static x => x is { IsError: true }) ?? exception.Error;
                    return WireResult<WireTopicConfig>.Fail(ConfluentErrors.Map(error, WireCall.DescribeConfigs, resource));
                }
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<IReadOnlyList<WireGroupOffset>>> ListGroupOffsetsAsync(
        string groupId, IReadOnlyList<WirePartition> partitions, CancellationToken cancellationToken) =>
        Leased(
            offsetsPool,
            WireCall.GroupOffsets,
            groupId,
            async (reader, resource) =>
            {
                try
                {
                    // librdkafka queues the host's OAuth token-refresh op on the main queue inside rd_kafka_new; a consumer redirects that
                    // queue to its poll queue, and the dependent admin client polls only its own result queue. Until the consumer is polled
                    // the hook never runs, and the first read on an OAUTHBEARER cluster would wait out its timeout. One poll first (off the
                    // caller's thread, and not cancelled with the caller: the lease is held until the call ends).
                    await Task.Run(reader.Drain, CancellationToken.None).ConfigureAwait(false);

                    // On the dependent admin client of a consumer handle, never on the plain admin client (librdkafka #5040, D36).
                    List<ListConsumerGroupOffsetsResult> results = await reader.Admin
                        .ListConsumerGroupOffsetsAsync(
                            [new ConsumerGroupTopicPartitions(groupId, [.. partitions.Select(static x => new TopicPartition(x.Topic, x.Partition))])],
                            new ListConsumerGroupOffsetsOptions { RequestTimeout = options.RequestTimeout })
                        .ConfigureAwait(false);

                    return WireResult<IReadOnlyList<WireGroupOffset>>.Ok(
                    [
                        .. results.SelectMany(static x => x.Partitions).Select(item => new WireGroupOffset(
                            new WirePartition(item.Topic, item.Partition.Value),
                            item.Offset.Value >= 0 ? item.Offset.Value : null,
                            item.Error.IsError ? ConfluentErrors.Map(item.Error, WireCall.GroupOffsets, resource) : null)),
                    ]);
                }
                catch (ListConsumerGroupOffsetsException exception) when (exception.Results is { Count: > 0 })
                {
                    Error error = exception.Results.Select(static x => x.Error).FirstOrDefault(static x => x is { IsError: true }) ?? exception.Error;
                    return WireResult<IReadOnlyList<WireGroupOffset>>.Fail(ConfluentErrors.Map(error, WireCall.GroupOffsets, resource));
                }
                finally
                {
                    reader.Drain();
                }
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<WireResult<WireGroupDescription>> DescribeGroupAsync(string groupId, CancellationToken cancellationToken) =>
        Admin(
            WireCall.DescribeGroup,
            groupId,
            async (client, resource) =>
            {
                IEnumerable<ConsumerGroupDescription> descriptions;

                try
                {
                    DescribeConsumerGroupsResult result = await client
                        .DescribeConsumerGroupsAsync([groupId], new DescribeConsumerGroupsOptions { RequestTimeout = options.RequestTimeout })
                        .ConfigureAwait(false);
                    descriptions = result.ConsumerGroupDescriptions;
                }
                catch (DescribeConsumerGroupsException exception) when (exception.Results?.ConsumerGroupDescriptions is not null)
                {
                    descriptions = exception.Results.ConsumerGroupDescriptions;
                }

                ConsumerGroupDescription? description = descriptions.FirstOrDefault();

                if (description is null)
                {
                    return WireResult<WireGroupDescription>.Fail(new WireError.NotFound(KafkaResourceType.Group, groupId));
                }

                if (description.Error is { IsError: true } error)
                {
                    return WireResult<WireGroupDescription>.Fail(ConfluentErrors.Map(error, WireCall.DescribeGroup, resource));
                }

                return WireResult<WireGroupDescription>.Ok(new WireGroupDescription(
                    description.GroupId,
                    description.State.ToString(),
                    description.Members?.Count ?? 0,
                    description.PartitionAssignor)
                {
                    GroupType = GroupTypeOf(description),
                    Members =
                    [
                        .. (description.Members ?? []).Select(static member => new WireGroupMember(
                            member.ConsumerId ?? string.Empty,
                            member.ClientId ?? string.Empty,
                            member.Host ?? string.Empty,
                            [.. (member.Assignment?.TopicPartitions ?? []).Select(static x => new WirePartition(x.Topic, x.Partition.Value))],

                            // librdkafka answers a target assignment for a consumer-protocol member (an empty list for one that has none) and none for a classic member (310-E).
                            member.TargetAssignment is { } target ? [.. (target.TopicPartitions ?? []).Select(static x => new WirePartition(x.Topic, x.Partition.Value))] : null)),
                    ],
                });
            },
            cancellationToken);

    /// <inheritdoc />
    public IWireScanReader OpenReader(WireReaderOptions readerOptions) =>
        new ConfluentScanReader(cluster, groupIdPrefix, readerOptions, events);

    /// <summary>
    /// The group's protocol as librdkafka reports it. A group the broker does not know is <c>Dead</c> and still reports <c>Classic</c> (measured on Kafka 4.4.0, Confluent.Kafka 2.14.0), so it is
    /// <see cref="WireGroupType.Unknown" />, as the Dekaf driver reports it.
    /// </summary>
    private static WireGroupType GroupTypeOf(ConsumerGroupDescription description) =>
        description.State == ConsumerGroupState.Dead
            ? WireGroupType.Unknown
            : description.GroupType switch
            {
                ConsumerGroupType.Classic => WireGroupType.Classic,
                ConsumerGroupType.Consumer => WireGroupType.Consumer,
                _ => WireGroupType.Unknown,
            };

    private static WireTopicDescription Describe(TopicDescription description) => new(
        description.Name,
        description.IsInternal,
        [.. (description.Partitions ?? []).Select(static x => new WirePartitionInfo(
            x.Partition,
            x.Leader?.Id ?? -1,
            [.. (x.Replicas ?? []).Select(static n => n.Id)],
            [.. (x.ISR ?? []).Select(static n => n.Id)]))],
        OperationNames(description.AuthorizedOperations),
        description.Error is { IsError: true } error ? ConfluentErrors.Map(error, WireCall.DescribeTopics, description.Name) : null);

    private static string[] OperationNames(IEnumerable<AclOperation>? operations) =>
        [.. (operations ?? []).Select(static x => x.ToString())];

    private static WireOffset ToOffset(ListOffsetsResultInfo info)
    {
        TopicPartitionOffsetError item = info.TopicPartitionOffsetError;
        WirePartition partition = new(item.Topic, item.Partition.Value);

        if (item.Error.IsError)
        {
            return new WireOffset(partition, -1, null, null, ConfluentErrors.Map(item.Error, WireCall.ListOffsets, item.Topic));
        }

        return new WireOffset(
            partition,
            item.Offset.Value >= 0 ? item.Offset.Value : -1,
            info.Timestamp >= 0 ? info.Timestamp : null,
            item.LeaderEpoch,
            null);
    }

    /// <summary>
    /// Runs one admin call: leases the cluster's client, returns the call's value or the error that withheld it, and lets the caller's
    /// token end the wait without ending the call. The lease is held until the call itself completes.
    /// </summary>
    private Task<WireResult<T>> Admin<T>(
        WireCall call,
        string resource,
        Func<IAdminClient, string, Task<WireResult<T>>> run,
        CancellationToken cancellationToken) =>
        Leased(pool, call, resource, run, cancellationToken);

    /// <summary>
    /// Gives a call's lease back when the call has ended, and decides here, for the two group calls (<see cref="WireCall.DescribeGroup" /> and
    /// <see cref="WireCall.GroupOffsets" />) and no other, whether the client the call ran on is replaced (D50), so that the next call builds one
    /// that looks the coordinator up afresh. A method of its own so that a test holds the retire to this place. A group call answered a stale
    /// coordinator (<see cref="StaleCoordinator" />) replaces its client at most once per <see cref="KafkaAdminPool{TClient}.RetireCooldown" />; a
    /// group call that ended without an answer (<see cref="GroupCallTimedOut" />) replaces it every time. It reads the call's own error, before
    /// <see cref="Classify" /> renames a timeout after an authentication failure: that client holds the same waiting request.
    /// </summary>
    /// <param name="done">The call, completed.</param>
    /// <param name="held">The lease the call ran on.</param>
    /// <param name="call">Which call it was: a call that is not a group call never replaces its client.</param>
    internal static void Release<TClient, T>(Task<WireResult<T>> done, KafkaAdminPool<TClient>.Lease held, WireCall call)
        where TClient : class, IDisposable
    {
        if (call is WireCall.DescribeGroup or WireCall.GroupOffsets && done.IsCompletedSuccessfully)
        {
            WireError? error = done.Result.Error;

            if (StaleCoordinator(error) is { } stale)
            {
                held.RetireStaleCoordinator(stale);
            }
            else if (GroupCallTimedOut(error) is { } timedOut)
            {
                held.RetireAfterTimeout(timedOut);
            }
        }

        held.Dispose();
    }

    /// <summary>The same, over any pool: the lag read leases the offsets reader, every other call the admin client.</summary>
    private async Task<WireResult<T>> Leased<TClient, T>(
        KafkaAdminPool<TClient> clients,
        WireCall call,
        string resource,
        Func<TClient, string, Task<WireResult<T>>> run,
        CancellationToken cancellationToken)
        where TClient : class, IDisposable
    {
        cancellationToken.ThrowIfCancellationRequested();

        Task<WireResult<T>> work;
        KafkaAdminPool<TClient>.Lease lease;

        try
        {
            lease = clients.Rent(cluster);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return WireResult<T>.Fail(Classify(ConfluentErrors.Map(exception)));
        }

        try
        {
            work = Guard(call, resource, run, lease.Client);
        }
        catch
        {
            lease.Dispose();
            throw;
        }

        _ = work.ContinueWith(
            (done, state) => Release(done, (KafkaAdminPool<TClient>.Lease) state!, call),
            lease,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        WireResult<T> result = await work.WaitAsync(cancellationToken).ConfigureAwait(false);
        return result.Error is { } error && Classify(error) is var classified && !ReferenceEquals(classified, error)
            ? WireResult<T>.Fail(classified)
            : result;
    }

    private async Task<WireResult<T>> Guard<TClient, T>(
        WireCall call,
        string resource,
        Func<TClient, string, Task<WireResult<T>>> run,
        TClient client)
    {
        try
        {
            return await run(client, resource).ConfigureAwait(false);
        }
        catch (KafkaException exception)
        {
            return WireResult<T>.Fail(ConfluentErrors.Map(exception.Error, call, resource));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            string callName = call.ToString();
            string kind = exception.GetType().Name;
            KafkaEngineLog.CatalogReadFailed(loggers.Catalog, callName, ClusterKey, kind);
            return WireResult<T>.Fail(new WireError.Failed(kind, IsFatal: false));
        }
    }

    /// <summary>
    /// The code of an error that says the coordinator a client looked up for a group is no longer the group's (<c>NotCoordinatorForGroup</c>)
    /// or no longer there (<c>GroupCoordinatorNotAvailable</c>), else <see langword="null" />. <c>GroupLoadInProgress</c> is the right
    /// coordinator still loading, so it keeps the client.
    /// </summary>
    /// <param name="error">A call's error, or <see langword="null" />.</param>
    internal static string? StaleCoordinator(WireError? error) =>
        error is WireError.Unavailable { UnavailableCode: "NotCoordinatorForGroup" or "GroupCoordinatorNotAvailable" } unavailable
            ? unavailable.Code
            : null;

    /// <summary>
    /// The code of an error that says a call ended without an answer (<c>Local_TimedOut</c>, the client's own request timeout), else
    /// <see langword="null" />. On a group call it means the client may be in the state that crashes the process when the broker returns
    /// (D36, D50), so <see cref="Release{TClient, T}" /> replaces it at once. Only that method applies it, and only to the two group calls: a
    /// timed-out metadata, offsets or configuration read keeps its client. <c>RequestTimedOut</c> is not one: it is the broker's own reply, so
    /// the request was answered and nothing of it waits in the client, and with no cooldown a broker that keeps sending it would cost a client
    /// per read.
    /// </summary>
    /// <param name="error">A call's error, or <see langword="null" />.</param>
    internal static string? GroupCallTimedOut(WireError? error) =>
        error is WireError.Unavailable { UnavailableCode: "Local_TimedOut" } unavailable
            ? unavailable.Code
            : null;

    /// <summary>A timeout after a recorded authentication failure is that failure, not an unreachable cluster.</summary>
    private WireError Classify(WireError error) =>
        error is WireError.Unavailable && events.RecentAuthenticationFailure(ClusterKey) is { } authentication
            ? authentication
            : error;
}
