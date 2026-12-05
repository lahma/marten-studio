using DataStudio.Database.Services;

namespace DataStudio.Fisher.Services.Events;

// The two writes of IEventDataService no packet has implemented yet: archiving a stream and compacting one. Until then they go through the write gate, are audited as refused, and say
// "not available yet", so the class is whole and the kit's pages can be tested against it. DELETE THIS FILE when they are implemented in a file of their own.
internal sealed partial class FisherEventDataService
{
    /// <inheritdoc />
    public Task ArchiveStreamAsync(StudioScope scope, string streamId, CancellationToken cancellationToken = default) =>
        RefusePendingWriteAsync(scope, StudioCapability.ArchiveStreams, "Archive stream", streamId, cancellationToken);

    /// <inheritdoc />
    public async Task<string> CompactStreamAsync(StudioScope scope, string streamId, string confirmation, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await RefusePendingWriteAsync(scope, StudioCapability.CompactStreams, "Compact stream", streamId, cancellationToken).ConfigureAwait(false);

        return string.Empty;
    }

    private async Task RefusePendingWriteAsync(StudioScope scope, StudioCapability capability, string action, string streamId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        string target = StudioLogValue.Cap(streamId) ?? string.Empty;
        FisherResolvedScope resolved = await gate.AuthorizeAsync(capability, scope, action, target, cancellationToken: cancellationToken).ConfigureAwait(false);

        gate.Record(action, target, succeeded: false, FisherWords.NotAvailableYet, capability, resolved.Scope);

        throw new InvalidOperationException(FisherWords.NotAvailableYet);
    }
}
