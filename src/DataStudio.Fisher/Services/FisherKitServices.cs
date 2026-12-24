using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using DataStudio.StoreKit.Components.Slots;
using DataStudio.StoreKit.Services.Settings;

namespace DataStudio.Fisher.Services;

/// <summary>
/// What the Fisher module registers for the store kit's pages (D53, D54): the settings seam, the slots, and one hook per area for the services the module implements, each in a file of its own.
/// </summary>
/// <remarks>
/// <para>
/// <b>Eight hooks, called in this order</b> by <see cref="Add" />: documents, document writes, events, projections, tenants, configuration, shapes and navigation. Each is a
/// <c>static partial void</c> that the area declares in a file of its own (<c>Services/Documents/FisherDocumentKit.cs</c> and the like), so that no
/// two areas edit one file. A hook that has no implementation is removed by the compiler: the call costs nothing.
/// </para>
/// <para>
/// <b>The kit's own registration follows</b> (<c>StoreKitRegistration.AddStoreKit</c>, called by <c>AddFisher</c> right after <see cref="Add" />): it adds the kit's singletons - the caches and the lag
/// history - and the Find contributors over the services registered here, which ask the container for those singletons in their constructors.
/// </para>
/// </remarks>
internal static partial class FisherKitServices
{
    /// <summary>Registers the module's seams for the store kit and calls each area's hook, in order. Nothing connects; every registration is <c>TryAdd</c>.</summary>
    /// <param name="services">The application's service collection.</param>
    public static void Add(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The kit reads the same settings object through its own seam (the module's words).
        services.TryAddSingleton<IStoreSettings>(static provider => (IStoreSettings) provider.GetRequiredService<DataStudio.Database.Services.Settings.IDatabaseSettings>());

        // Fisher fills one of the kit's slots, the Overview's health, with the database kit's glance over the Health page's checks; every other one is null and draws nothing.
        services.TryAddSingleton(new StoreSlots { OverviewHealth = typeof(Components.FisherOverviewHealth) });

        // The module's own front doors: the typed scope, the guarded read, the write gate. Scoped, because each is about one circuit.
        services.TryAddScoped<FisherScope>();
        services.TryAddScoped<FisherReadSession>();
        services.TryAddScoped<FisherWriteGate>();

        AddDocuments(services);
        AddDocumentWrites(services);
        AddEvents(services);
        AddProjections(services);
        AddTenants(services);
        AddConfiguration(services);
        AddShapes(services);
        AddNavigation(services);
    }

    /// <summary>The documents' reads: <c>IDocumentDataService</c> and <c>IDocumentColumnSource</c>.</summary>
    static partial void AddDocuments(IServiceCollection services);

    /// <summary>The documents' writes: <c>IDocumentWriteService</c> and the store's own preview.</summary>
    static partial void AddDocumentWrites(IServiceCollection services);

    /// <summary>The events' reads and writes, and the event shape check.</summary>
    static partial void AddEvents(IServiceCollection services);

    /// <summary>The projections and the async daemon.</summary>
    static partial void AddProjections(IServiceCollection services);

    /// <summary>The tenants and the store overview.</summary>
    static partial void AddTenants(IServiceCollection services);

    /// <summary>The configuration page's service and its describer.</summary>
    static partial void AddConfiguration(IServiceCollection services);

    /// <summary>The document shape check.</summary>
    static partial void AddShapes(IServiceCollection services);

    /// <summary>The navigation indicators.</summary>
    static partial void AddNavigation(IServiceCollection services);
}
