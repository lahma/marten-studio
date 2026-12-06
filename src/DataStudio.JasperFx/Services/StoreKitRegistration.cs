using DataStudio.Database.Services.Find;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Sources;
using DataStudio.StoreKit.Services.Shapes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.StoreKit.Services;

/// <summary>
/// Registers what the store kit's pages and services render with, for whichever store module's <c>Add…()</c> calls it, after the module's own seams (its settings, its data services and its
/// slots): the kit's singletons and the Find hits' scoped services, over the interfaces the module implements.
/// </summary>
/// <remarks><b>Nothing here changes how the host behaves.</b> Every service is registered with <c>TryAdd</c>; nothing connects at registration.</remarks>
internal static class StoreKitRegistration
{
    /// <summary>Registers the kit's services. A module registers its <see cref="StoreSlots" /> first; a module with none gets <see cref="StoreSlots.None" />.</summary>
    /// <param name="services">The application's service collection.</param>
    public static void AddStoreKit(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(StoreSlots.None);

        // The bound on databases with state (API design section 3.5) is the core's, and the engine registers it too: this registration keeps the lag history bounded per database in a store module
        // that has no Postgres engine under it (TryAdd, so one instance wherever the engine is present).
        services.TryAddSingleton<HealthDatabaseBound>();

        // Process-wide on purpose: one tracker subscription per database however many pages are open, a rebuild that outlives the circuit that started it, and one record of which coordinators this
        // process has paused - a pause is a fact about the process, and the circuit that reads it back is rarely the one that issued it.
        services.TryAddSingleton<StudioOperationTracker>();
        services.TryAddSingleton<DaemonControlState>();

        // The projections screen's own samples, fed by its single-flight snapshot read and shared by every circuit - bounded per shard, per database and, through HealthDatabaseBound, per process.
        services.TryAddSingleton<ProjectionLagHistory>();

        // The grouped dead-letter view's read, the event types' listing and the shape check: one read per scope per refresh interval across circuits.
        services.TryAddSingleton<DeadLetterGroupCache>();
        services.TryAddSingleton<EventTypeListingCache>();
        services.TryAddSingleton<ShapeCheckCache>();

        // 1.2: the event flow's model, one per store object, rebuilt only when the configuration moved.
        services.TryAddSingleton<EventFlowCache>();

        // Scoped, because each is about one circuit: the documents list's state, and Find by id, whose scoped helper reads the event store's shape once per Find and asks the store policy about the
        // tenants a hit names. Each contributor asks the data service of the page its hit opens, so every probe runs under that page's gates.
        services.TryAddScoped<DocumentBrowserState>();
        services.TryAddScoped<IFindScopes, FindScopes>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IFindContributor, DocumentFindContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IFindContributor, StreamFindContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IFindContributor, EventSequenceFindContributor>());

        // The parked identities' read: a module that parks registers its own before this call; the kit's default is the answer of a store that does not, which draws nothing.
        services.TryAddScoped<IParkedIdentityDataService, UnsupportedParkedIdentityDataService>();

        // The sidebar's dead-letter count and projections dot, read through the same data services the pages read, so the policies apply to a badge as to its page.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<INavIndicatorContributor, StoreNavIndicatorContributor>());
    }
}
