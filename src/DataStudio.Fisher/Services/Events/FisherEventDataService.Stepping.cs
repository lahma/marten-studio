using DataStudio.Database.Services;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// The six members of the event data service that fold a stream - time travel, the stepper and the compaction dialog's reads - answered by <see cref="FisherAggregateService" />, which holds
/// the logic, the reads and the tests (P402-4). The service is the class's one dependency here: the class's constructor takes it.
/// </summary>
internal sealed partial class FisherEventDataService
{
    /// <summary>The service these members forward to.</summary>
    private FisherAggregateService Aggregates { get; init; } = null!;

    /// <inheritdoc cref="FisherAggregateService.ListAggregateCandidatesAsync" />
    public Task<IReadOnlyList<AggregateTypeCandidate>> ListAggregateCandidatesAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Aggregates.ListAggregateCandidatesAsync(scope, cancellationToken);

    /// <inheritdoc cref="FisherAggregateService.AggregateAtVersionAsync" />
    public Task<AggregateSnapshot> AggregateAtVersionAsync(StudioScope scope, string streamId, string aggregateTypeFullName, long version, CancellationToken cancellationToken = default) =>
        Aggregates.AggregateAtVersionAsync(scope, streamId, aggregateTypeFullName, version, cancellationToken);

    /// <inheritdoc cref="FisherAggregateService.StepAsync" />
    public Task<StreamStepWindow> StepAsync(StudioScope scope, string streamId, string aggregateTypeFullName, long version, CancellationToken cancellationToken = default) =>
        Aggregates.StepAsync(scope, streamId, aggregateTypeFullName, version, cancellationToken);

    /// <inheritdoc cref="FisherAggregateService.FindNextChangeAsync" />
    public Task<StepSearch> FindNextChangeAsync(StudioScope scope, string streamId, string aggregateTypeFullName, long afterVersion, string path, CancellationToken cancellationToken = default) =>
        Aggregates.FindNextChangeAsync(scope, streamId, aggregateTypeFullName, afterVersion, path, cancellationToken);

    /// <inheritdoc cref="FisherAggregateService.DescribeCompactionAsync" />
    public Task<CompactionPlan> DescribeCompactionAsync(StudioScope scope, StreamState stream, CancellationToken cancellationToken = default) =>
        Aggregates.DescribeCompactionAsync(scope, stream, cancellationToken);

    /// <inheritdoc cref="FisherAggregateService.CheckCompactionFoldAsync" />
    public Task<CompactionFold> CheckCompactionFoldAsync(StudioScope scope, StreamState stream, long version, CancellationToken cancellationToken = default) =>
        Aggregates.CheckCompactionFoldAsync(scope, stream, version, cancellationToken);
}
