using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Find;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Live;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Relationships;
using DataStudio.Database.Services.Sources;
using DataStudio.Services;
using DataStudio.Services.Settings;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.Database.Services.Settings;

/// <summary>
/// Registers what the database kit's pages render with - the scope, authorization, capability and audit services, the database browser's per-circuit memory,
/// the module itself and Find - for whichever database module's <c>Add…()</c> calls it, and the console, browser and health services for a module that has
/// them. What a module reads its own database with (its catalog, its row and console engines, its health checks) is the module's own registration.
/// </summary>
/// <remarks>
/// <b>Nothing here changes how the host behaves.</b> Every service is registered with <c>TryAdd</c> so an application that registered its own first is the one that
/// answers; nothing connects at registration.
/// </remarks>
internal static class DatabaseKitRegistration
{
    /// <summary>
    /// What every database module registers first, the same way: its claims on the source seam and on the one database module of the container, its descriptor, its settings, the log
    /// throttle, and the kit's services (<see cref="AddDatabaseKit" />). What a module chooses - its sources, links, rail, engine, catalog, rows, console and readers - is its own.
    /// </summary>
    /// <remarks>
    /// <b>The claims come first, and are both or neither</b>, so that an engine registered alone (which registers the same source seam) and a second database module in this container are
    /// refused before anything of this one is registered, and a refusal leaves the collection as it found it.
    /// </remarks>
    /// <param name="services">The application's service collection.</param>
    /// <param name="marker">The module being registered.</param>
    /// <param name="descriptor">The module's descriptor, registered as itself: the static instance, never composed.</param>
    /// <param name="settings">How the module's settings are built from the container: one instance, live over its options and the shell's settings.</param>
    /// <param name="engineBesideModule">The module's words for refusing an engine beside it (<see cref="StudioSourceSeamClaim" />).</param>
    /// <exception cref="InvalidOperationException">Another database module, or an engine alone, is already registered in this container.</exception>
    public static void AddDatabaseModule(
        IServiceCollection services,
        StudioRegistrationMarker marker,
        StudioDescriptor descriptor,
        Func<IServiceProvider, IDatabaseSettings> settings,
        Func<string, string, bool, string> engineBesideModule)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(marker);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(engineBesideModule);

        ClaimModule(services, marker, engineBesideModule);

        services.TryAddSingleton(descriptor);
        services.TryAddSingleton(settings);

        // One process-wide memory of which anomalies have already been reported, so a failure on a path every open page polls is a Warning once per source, database and
        // exception type per ten minutes and Debug in between. The host's TimeProvider when it registered one, the system clock when not.
        services.TryAddSingleton(static provider => new StudioLogThrottle(provider.GetService<TimeProvider>() ?? TimeProvider.System));

        AddDatabaseKit(services);
    }

    /// <summary>
    /// The claim on the source seam, which is the core's, and the module's marker, which is the shell's: both, or neither - a refusal of the second takes the first back.
    /// </summary>
    private static void ClaimModule(IServiceCollection services, StudioRegistrationMarker marker, Func<string, string, bool, string> engineBesideModule)
    {
        int registered = services.Count;

        try
        {
            StudioSourceSeamClaim.Claim(services, marker.RegisteredBy, byModule: true, engineBesideModule);
            StudioRegistrationMarker.Claim(services, marker);
        }
        catch (InvalidOperationException)
        {
            while (services.Count > registered)
            {
                services.RemoveAt(services.Count - 1);
            }

            throw;
        }
    }

    /// <summary>Registers the kit's services. The module's descriptor, settings and marker are the module's own to register first (<see cref="AddDatabaseModule" /> does it for most).</summary>
    /// <param name="services">The application's service collection.</param>
    public static void AddDatabaseKit(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The database as a module of the shell: the root, always there (D34).
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStudioModule, DatabaseStudioModule>());

        // The shell's IShellSettings is the shell's own object, never this module's: the module's settings answer the shell's members from it.

        services.TryAddSingleton<StudioCapabilityGuard>();
        services.TryAddSingleton<StudioActionLogService>();
        services.TryAddSingleton<PageFailures>();

        // Scoped, because all of these are about one circuit: what it is pointed at and who is driving it.
        services.TryAddScoped<StudioState>();

        // What the database's scope gate answered for this circuit: written by the module's circuit host, read by its frame.
        services.TryAddScoped<DatabaseScopeAccess>();
        services.TryAddScoped<IStudioScopeCatalog, StudioScopeCatalog>();
        services.TryAddScoped<StudioAuthorization>();
        services.TryAddScoped<StudioSourceResolver>();
        services.TryAddScoped<StudioActionLog>();

        // The database's half of what a visitor may read of the ring: its entries are judged here, as every module's are by its own gate.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStudioAuditScopeGate, DatabaseAuditGate>());

        // The live-update loop's log is this module's: its own log methods, in place of the shell's default (the same sentences, with the
        // container's throttle for event 9220) - Replace, so that the answer does not depend on which of the two registered first. The shell's loop names no throttle:
        // the database side closes over the container's, so event 9220 takes its level where it is logged.
        services.Replace(ServiceDescriptor.Singleton(static provider => DatabaseLiveLogs.For(provider.GetService<StudioLogThrottle>())));

        // DB-5: the Rows tab's per-circuit memory - "Run anyway" answers, keyset history and the page a row
        // was opened from. Scoped, so it is one browser tab's and nobody else's.
        services.TryAddScoped<DatabaseBrowserState>();

        // 1.2-SCOPE-3: Find by id, the header's box. The service is the circuit's (one Find at a time, a newer one cancelling the one
        // in flight); each kind is a contributor that asks the service of the page its hit opens, under that page's gates. A module adds its kinds with
        // TryAddEnumerable, and a module with none draws no box. The relation kind is the kit's own class but needs the object service, so AddDatabaseBrowser
        // registers it beside that service.
        services.TryAddScoped<FindService>();
    }

    /// <summary>
    /// Registers the SQL console's gate, audit and log (<see cref="DatabaseConsoleService" />, D51), which runs a statement through the module's
    /// <see cref="IDatabaseConsoleEngine" />. <b>Only a module that registers an engine calls it</b>, after registering it, so a host with the kit
    /// and no console still builds. A module that answers <see cref="IDatabaseConsoleService" /> itself (the Postgres module's adapter, which adds
    /// the plan and the what-if) registers that first and keeps the answer.
    /// </summary>
    /// <param name="services">The application's service collection.</param>
    public static void AddDatabaseConsole(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Scoped, like the gate it stands behind: the resolver and the audit are about one circuit.
        services.TryAddScoped<DatabaseConsoleService>();
        services.TryAddScoped<IDatabaseConsoleService>(static provider => provider.GetRequiredService<DatabaseConsoleService>());
    }

    /// <summary>
    /// Registers the database browser's services, which read through the module's catalog source and engine: the catalog cache, the per-visitor access, the object
    /// service and Find's relation kind, which asks it. <b>Only a module that registers an <see cref="IDatabaseCatalogSource" /> and an <see cref="IDatabaseEngine" /> calls it</b> (the Postgres module, and through
    /// it the Marten module), after registering them, so a host with the kit and no source still builds.
    /// </summary>
    /// <param name="services">The application's service collection.</param>
    public static void AddDatabaseBrowser(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // DB-1: database browser. The catalog is a singleton because what it caches is a fact about the database, the same for every circuit, and the per-visitor
        // gate is applied after the cache. The gate and the service are about one circuit's visitor, so scoped.
        services.TryAddSingleton<DatabaseCatalog>();
        services.TryAddScoped<DatabaseAccess>();
        services.TryAddScoped<IDatabaseObjectService, DatabaseObjectService>();

        // DB-3: table rows. Scoped, like the gate it stands behind: it remembers, for this circuit only, which first page of a relation it has already
        // audited, so a refresh is not a second opening. It reads through the module's row source.
        services.TryAddScoped<ITableRowService, TableRowService>();

        // Relationships: the foreign-key graph and its reads, over the module's catalog source. What only a store's own tables change in the graph is the module's
        // rules; a module that registers none gets the kit's no-op default, in which a table is a table.
        services.TryAddSingleton<IRelationshipGraphRules>(RelationshipGraphRules.None);

        // What Relationships' reads remember between circuits: the core's single-flight cache, a fact about the database. The Postgres engine registers it as well, which TryAdd keeps one of; a
        // module with no engine behind it (SQLite) has it from here.
        services.TryAddSingleton<StudioSnapshotCache>();
        services.TryAddScoped<RelationshipReads>();
        services.TryAddScoped<IRelationshipDataService, RelationshipDataService>();

        // 1.2-SCOPE-3: Find by id, the relation kind: the kit's contributor, which asks the object service registered just above (REVIEW-2A: a host whose module
        // registers no object service must still build in Development, where every registration is validated).
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IFindContributor, RelationFindContributor>());
    }

    /// <summary>
    /// Registers what a module with a health advisor shows of it: the report's service, the visitor's mutes and alerts, the sidebar's rail with its
    /// badges, and the sweep behind them (<see cref="HealthSweepRegistration" />).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Before the call</b> the module registers its <see cref="IHealthSettings" />, <see cref="IHealthEngine" />, <see cref="IHealthVisitorModule" />
    /// and, where it has them, an <see cref="IHealthStatementMask" /> and an <see cref="IHealthActionService" />. With no mask the report shows no
    /// statement and none of the server's words; with no action service no finding offers an action (<see cref="NoHealthActions" />).
    /// </para>
    /// <para>
    /// The rail registered here is the module's rail: a module that calls this registers no <see cref="PlainDatabaseModuleRail" />.
    /// </para>
    /// </remarks>
    /// <param name="services">The application's service collection.</param>
    /// <param name="muteKeyPurpose">
    /// The Data Protection purpose of the key a browser's mute keys are kept under (<see cref="HealthMuteKeys" />). The module's own, and stable:
    /// a new one forgets every mute a browser holds.
    /// </param>
    public static void AddDatabaseHealth(IServiceCollection services, string muteKeyPurpose)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(muteKeyPurpose);

        HealthSweepRegistration.AddHealthSweep(services);

        // Wave 6 (SEC2): the protector a browser's mute key is kept under, created once per process from the host's Data
        // Protection - which AddRazorComponents() has already registered - or, in a container without it, from an
        // in-memory provider this constructs and registers nowhere.
        services.TryAddSingleton(provider => new HealthMuteKeys(provider.GetService<IDataProtectionProvider>(), muteKeyPurpose));

        // H1: what a visitor is shown of the sweep, what they muted and which Critical they have already been toasted about
        // are that circuit's, so scoped.
        services.TryAddScoped<HealthMutes>();
        services.TryAddScoped<HealthAlerts>();
        services.TryAddScoped<IHealthService, HealthService>();
        services.TryAddScoped<IHealthActionService, NoHealthActions>();

        // The sidebar's badges. Scoped like the pages they point at, and reading through the same services, so a badge is subject to the same
        // source, database and tenant policies as the screen. The cache is the one AddDatabaseBrowser and a module's engine register.
        services.TryAddSingleton<StudioSnapshotCache>();
        services.TryAddScoped<INavIndicatorService, NavIndicatorService>();

        // The database's half of the rail (D34): its links carry the scope, its entries follow the scope's state, and the badges are read here.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStudioModuleRail, DatabaseModuleRail>());
    }
}
