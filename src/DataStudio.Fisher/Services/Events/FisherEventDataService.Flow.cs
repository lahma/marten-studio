using Fisher;

using DataStudio.Database.Services;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

// Events > Event flow. In a file of its own; the class's documentation is FisherEventDataService.cs's.
internal sealed partial class FisherEventDataService
{
    /// <inheritdoc />
    public async Task<EventFlowResult> GetEventFlowAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            // The scope first, which applies the store policy (D5), and before the cache: the cache is the same for every visitor, so what a visitor may reach is decided in front of it and never inside it.
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            IDocumentStore store = resolved.Store;

            // A passive read of the configuration, like the Event types page without counts: no connection, no file, and so no audit entry.
            return new EventFlowResult(flows.Get(store, FisherEventFlow.StampOf(store), settings.IsDocumentTypeVisible, () => FisherEventFlow.Build(store, settings.IsDocumentTypeVisible)), null);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventFlowResult.Failed(Describe(exception, scope, "read the event flow").Display);
        }
    }
}
