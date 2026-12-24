using Bunit;

using DataStudio.Database.Services.Live;
using DataStudio.Internal;
using DataStudio.Services.Settings;
using DataStudio.Services;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Marten.Tests.Events;
using DataStudio.Marten.Tests.Projections;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DataStudio.Postgres.Services.Live;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// A bUnit context carrying everything the studio's components inject, so a page can be rendered by
/// naming it and nothing else.
/// </summary>
/// <remarks>
/// <para>
/// The data sources are hand-written fakes - <see cref="FakeStudioScopeCatalog" /> for the header's
/// listings, <see cref="FakeStoreInfoService" /> for the Overview's store facts, and the events,
/// projections and nav-indicator fakes that the shell itself now reaches for (the Overview's tiles and
/// the sidebar's badges). Everything else is the real service, because those are the ones the components
/// actually talk to and they are cheap. bUnit supplies the navigation manager and the JavaScript runtime.
/// An area with more of its own to add either passes a <c>configure</c> action or derives, as
/// <c>DocumentsComponentContext</c> does - there is one context class, not one per packet.
/// </para>
/// <para>
/// The time zone is pinned to UTC: <see cref="StudioPreferences" /> formats every timestamp in the selected
/// zone, which otherwise is the machine's and makes rendered text machine-dependent.
/// </para>
/// </remarks>
internal class StudioComponentContext : BunitContext
{
    /// <summary>The policy name <see cref="WithPolicy" /> configures.</summary>
    public const string StorePolicyName = "MartenStoreOwner";

    /// <param name="configure">
    /// Extra registrations, applied after the studio's own and before anything is resolved.
    /// </param>
    /// <remarks>
    /// The hook exists because bUnit locks its service provider the first time anything is resolved from
    /// it, so a page test that needs its own area's <c>Fake*DataService</c> has to be able to add one
    /// while the collection is still open. Nothing in this constructor resolves anything (every property
    /// below is resolved on first use), so the hook and a derived context both still work. Every page
    /// area needs exactly this, which is why it is a parameter here rather than a duplicate of this class
    /// per area.
    /// </remarks>
    public StudioComponentContext(Action<IServiceCollection>? configure = null)
    {
        Options = new MartenOptions();
        ShellOptions = new DataStudioOptions();
        Catalog = new FakeStudioScopeCatalog();
        StoreInfo = new FakeStoreInfoService();
        EventData = new FakeEventDataService();
        ProjectionData = new FakeProjectionDataService();
        ParkedData = new FakeParkedIdentityDataService();
        NavBadges = new FakeNavIndicatorService();
        RelationshipData = new FakeRelationshipDataService();
        DatabaseObjects = new FakeDatabaseObjectService();
        TableRows = new FakeTableRowService();
        DatabaseBrowser = new DataStudio.Database.Services.Database.DatabaseBrowserState();
        AuthorizationService = new TestStoreAuthorizationService();
        AuthenticationState = new TestAuthenticationStateProvider();

        // CopyBadge and the theme picker reach for JavaScript, so a strict runtime would fail every page
        // that renders one for a call no test is about.
        JSInterop.Mode = JSRuntimeMode.Loose;

        Services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Warning));
        Services.AddSingleton<IOptions<MartenOptions>>(Microsoft.Extensions.Options.Options.Create(Options));

        // What the shared shell reads in place of the options: the live settings adapter over the same options
        // instance - so WithPolicy, WithReadOnly and every test that sets an option after construction are seen - the
        // descriptor, and the links into the Marten module's own screens.
        Services.AddSingleton<IOptions<DataStudioOptions>>(Microsoft.Extensions.Options.Options.Create(ShellOptions));
        Services.AddSingleton<IShellSettings, ShellSettings>();
        Services.AddSingleton<IStudioSettings>(static provider =>
            new MartenSettings(provider.GetRequiredService<IOptions<MartenOptions>>(), provider.GetRequiredService<IShellSettings>()));
        Services.AddSingleton<IDatabaseSettings>(static provider => provider.GetRequiredService<IStudioSettings>());
        Services.AddSingleton<IHealthSettings>(static provider => provider.GetRequiredService<IStudioSettings>());
        Services.AddSingleton<IStoreSettings>(static provider => (IStoreSettings) provider.GetRequiredService<IStudioSettings>());
        Services.AddSingleton<DataStudio.Database.Services.Database.IDatabaseEngine>(DataStudio.Postgres.Services.Database.PostgresEngine.ForRole());
        Services.AddSingleton<DataStudio.Database.Services.Query.IDatabaseConsoleEngine, DataStudio.Postgres.Services.Query.PostgresConsoleEngine>();
        Services.AddSingleton(MartenDescriptor.Instance);
        Services.AddSingleton<IStudioLinks, MartenLinks>();
        Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor());
        Services.AddSingleton<IStudioScopeCatalog>(Catalog);
        Services.AddSingleton<IStoreInfoService>(StoreInfo);

        // The area data services, faked. They are here rather than in a context of their own because
        // every one of them is now reachable from the shell: the Overview reads events and projections
        // for its tiles, and the sidebar reads both for its badges, so a layout test that did not have
        // them would fail on a component it is not about.
        Services.AddSingleton<IEventDataService>(EventData);
        Services.AddSingleton<IProjectionDataService>(ProjectionData);
        Services.AddSingleton<IParkedIdentityDataService>(ParkedData);
        Services.AddSingleton<INavIndicatorService>(NavBadges);

        // Document detail renders the "referenced by" panel, so every detail test needs this one too. A
        // test about the relationships screen registers its own instance through the hook, which wins.
        Services.AddSingleton<DataStudio.Database.Services.Relationships.IRelationshipDataService>(RelationshipData);

        // The database browser's pages read through this one; a test that needs other answers sets them on
        // the fake rather than registering its own.
        Services.AddSingleton<DataStudio.Database.Services.Database.IDatabaseObjectService>(DatabaseObjects);
        Services.AddSingleton<DataStudio.Database.Services.Database.ITableRowService>(TableRows);
        Services.AddSingleton(DatabaseBrowser);

        // Every live page builds its own loop from this, so the circuit's container never tracks one.
        Services.AddSingleton(DataStudio.Database.Services.Live.DatabaseLiveLogs.For());
        Services.AddScoped<StudioLiveUpdatesFactory>();
        Services.AddScoped<StudioRailBadges>();
        Services.AddScoped<StudioRailEntries>();

        // 1.2-H-A: Mark on Statements, Storage and Maintenance - the circuit's, so the context's one root is the one circuit.
        Services.AddSingleton<SinceMarks>();

        // H1: the Overview's Health region, the Health page and the sidebar's badge all read through this;
        // the mutes and the toast memory are the real ones, because they are per circuit and cheap.
        Health = new DataStudio.Marten.Tests.Health.FakeHealthService();
        Services.AddSingleton<DataStudio.Database.Services.Health.IHealthService>(Health);
        HealthActions = new DataStudio.Marten.Tests.Health.FakeHealthActionService();
        Services.AddSingleton<DataStudio.Database.Services.Health.IHealthActionService>(HealthActions);
        Services.AddSingleton<DataStudio.Database.Services.Health.HealthMutes>();
        Services.AddSingleton<DataStudio.Database.Services.Health.HealthAlerts>();

        // P301-F1: the store kit's holes, filled as AddMarten() fills them, so the pages that host a slot (the health banners) draw what they drew before.
        Services.AddSingleton(DataStudio.Marten.Components.Slots.MartenStoreSlots.Instance);

        // 1.1-NP3: the Overview's one line about the connection, and Database > Connection itself.
        Connection = new FakeConnectionInsightService();
        Services.AddSingleton<DataStudio.Postgres.Services.Connection.IConnectionInsightService>(Connection);
        Services.AddSingleton<DataStudio.Postgres.Services.Connection.IConnectionCompareService>(new UnusedConnectionCompareService());

        Services.AddSingleton<IAuthorizationService>(AuthorizationService);
        Services.AddSingleton<AuthenticationStateProvider>(AuthenticationState);
        Services.AddSingleton<StudioAuthorization>();

        // 1.2-SCOPE-3: the header's Find box. No contributor is registered, so the box is not drawn; a test that wants it adds its own.
        Services.AddSingleton<DataStudio.Database.Services.Find.FindService>();

        // The time zone is pinned here rather than by resolving the state in this constructor: bUnit
        // seals its service provider the moment anything is resolved from it, and a derived context - one
        // per area, each with its own fake data service - has to be able to add services after this
        // constructor has run.
        Services.AddSingleton(static provider =>
        {
            StudioPreferences preferences = ActivatorUtilities.CreateInstance<StudioPreferences>(provider);
            preferences.SelectedTimeZoneId = TimeZoneInfo.Utc.Id;
            return preferences;
        });
        Services.AddSingleton<StudioState>();

        Services.AddSingleton<StudioCapabilityGuard>();
        Services.AddSingleton<PageFailures>();

        // The shell as AddMarten() leaves a circuit: the database as the root module, the shell's descriptor composed from the modules
        // registered, and what the module's scope gate answered. The context's one root is the one circuit, so all three are singletons here.
        Services.AddSingleton<IStudioModule>(static provider => new DatabaseStudioModule(
            provider.GetRequiredService<StudioDescriptor>(), provider.GetRequiredService<IStudioSettings>(), provider.GetRequiredService<StudioCapabilityGuard>()));
        Services.AddSingleton(static provider =>
            StudioModuleComposition.Compose(provider.GetServices<IStudioModule>()));
        Services.AddSingleton<DatabaseScopeAccess>();
        Services.AddSingleton<IStudioModuleRail, DatabaseModuleRail>();
        Services.AddSingleton<ToastService>();
        Services.AddSingleton<StudioActionLogService>();
        Services.AddSingleton<StudioActivity>();
        Services.AddSingleton<StudioActionLog>();
        Services.AddSingleton<IStudioAuditScopeGate, DatabaseAuditGate>();

        // What the layout reads to decide whether to draw the "served to anyone" banner. The real
        // singleton, so a test says what it says by handing it real endpoint metadata. Constructed
        // here rather than resolved, so it does not seal the service provider either.
        MappedEndpoints = new StudioMappedEndpoints();
        Services.AddSingleton(MappedEndpoints);

        // AddRazorComponents() would register these; a bUnit context has neither, and the layout carries
        // the prerendered theme and time zone across to the circuit through them.
        Services.AddSingleton<ComponentStatePersistenceManager>();
        Services.AddSingleton(static provider =>
            provider.GetRequiredService<ComponentStatePersistenceManager>().State);

        configure?.Invoke(Services);
    }

    /// <summary>The options an application would have configured.</summary>
    public MartenOptions Options { get; }

    /// <summary>The shell's options: the mount, the title, the entry policy, the application path and the poll interval are its, not the module's.</summary>
    public DataStudioOptions ShellOptions { get; }

    /// <summary>What the header is offered.</summary>
    public FakeStudioScopeCatalog Catalog { get; }

    /// <summary>What the Overview page is given about the stores this application registered.</summary>
    public FakeStoreInfoService StoreInfo { get; }

    /// <summary>
    /// What the Events pages - and the Overview's event tiles - are given.
    /// </summary>
    /// <remarks>
    /// Named for its area rather than <c>Data</c>, because <c>DocumentsComponentContext</c> derives from
    /// this class and already has a <c>Data</c> of its own; two areas sharing one name on a base class is
    /// how a subclass silently starts hiding the wrong fake.
    /// </remarks>
    public FakeEventDataService EventData { get; }

    /// <summary>What the projections page - and the Overview's projection tiles - are given.</summary>
    public FakeProjectionDataService ProjectionData { get; }

    /// <summary>What the projections page's parked badges and the parked identities page are given (task x6sz).</summary>
    public FakeParkedIdentityDataService ParkedData { get; }

    /// <summary>What the sidebar's badges are told.</summary>
    public FakeNavIndicatorService NavBadges { get; }

    /// <summary>What the Health page, the Overview's Health region and the badge are told (H1).</summary>
    public DataStudio.Marten.Tests.Health.FakeHealthService Health { get; }

    /// <summary>What the Health page's finding cards are offered and given when an action is pressed (1.2-H-C).</summary>
    public DataStudio.Marten.Tests.Health.FakeHealthActionService HealthActions { get; }

    /// <summary>What Database › Connection and the Overview's connection line are told (NP3).</summary>
    public FakeConnectionInsightService Connection { get; }

    /// <summary>What document detail's "referenced by" panel and the relationships screen are given.</summary>
    public FakeRelationshipDataService RelationshipData { get; }

    /// <summary>What the database browser's pages are given.</summary>
    public FakeDatabaseObjectService DatabaseObjects { get; }

    /// <summary>What the database browser's Rows tab and row detail are given, and what they asked.</summary>
    public FakeTableRowService TableRows { get; }

    /// <summary>The Rows tab's per-circuit memory - "Run anyway", keyset history, the page a row came from.</summary>
    public DataStudio.Database.Services.Database.DatabaseBrowserState DatabaseBrowser { get; }

    /// <summary>The policy engine, and the record of what it was asked.</summary>
    public TestStoreAuthorizationService AuthorizationService { get; }

    /// <summary>Who the circuit belongs to.</summary>
    public TestAuthenticationStateProvider AuthenticationState { get; }

    /// <summary>The circuit's scope state, as the components see it.</summary>
    /// <remarks>
    /// Resolved on first use, not in the constructor: see the note there about bUnit's service provider.
    /// </remarks>
    public StudioState State => Services.GetRequiredService<StudioState>();

    /// <summary>The circuit's preferences (theme, time zone, clock), as the components see them; the time zone is pinned to UTC.</summary>
    public StudioPreferences Preferences => Services.GetRequiredService<StudioPreferences>();

    /// <summary>What the startup guard observed about the mapping, as the layout reads it.</summary>
    public StudioMappedEndpoints MappedEndpoints { get; }

    public ToastService Toasts => Services.GetRequiredService<ToastService>();

    public StudioActionLog ActionLog => Services.GetRequiredService<StudioActionLog>();

    /// <summary>The ring's neutral way in and out: what the Activity page and the Overview read through.</summary>
    public StudioActivity ActivityRing => Services.GetRequiredService<StudioActivity>();

    /// <summary>Where the browser is now.</summary>
    public string CurrentUri => Services.GetRequiredService<NavigationManager>().Uri;

    /// <summary>
    /// Turns the per-store policy on and says which stores the visitor passes for. Every other store is
    /// one they may not see.
    /// </summary>
    public StudioComponentContext WithPolicy(params string[] allowedStoreKeys)
    {
        Options.StoreAuthorizationPolicy = StorePolicyName;
        AuthorizationService.AllowStores(allowedStoreKeys);
        return this;
    }

    /// <summary>Adds a store to the header's listing, with the databases named.</summary>
    public StudioComponentContext WithStores(params string[] storeKeys)
    {
        foreach (string key in storeKeys)
        {
            Catalog.WithStore(key, key == "default" ? "Default" : key, databaseIdentities: "localhost.marten");
        }

        return this;
    }

    /// <summary>Enables every mutating capability, the way a host opts in with one line.</summary>
    public StudioComponentContext WithAllCapabilities()
    {
        Options.Capabilities = MartenCapabilities.All();
        return this;
    }

    /// <summary>Turns the master switch on, which turns every capability off however they were set.</summary>
    public StudioComponentContext WithReadOnly()
    {
        Options.Capabilities = MartenCapabilities.All();
        Options.ReadOnly = true;
        return this;
    }

    /// <summary>
    /// Settles an active scope, the way the layout does on a real circuit.
    /// </summary>
    /// <remarks>
    /// A page rendered on its own never runs the layout, and every page that reads anything reads
    /// <see cref="StudioState.ActiveScope" /> first - so without this it renders its "nothing selected"
    /// state and the test is about nothing.
    /// </remarks>
    /// <param name="storeKey">The store to settle on.</param>
    public async Task<StudioComponentContext> ReadyAsync(string storeKey = "default")
    {
        Catalog.WithStore(storeKey, storeKey == "default" ? "Default" : storeKey, databaseIdentities: "localhost.marten");

        await State.EnsureInitializedAsync();

        return this;
    }

    /// <summary>
    /// Renders a component. The shell's own chrome (the layout, the rail, the header's scope and search) is rendered on the Marten module's home when the
    /// test put the browser nowhere: that is a page of a module, which is where the layout draws the module's scope selector and search, and a page of no module
    /// (the document root, where bUnit's navigation manager starts) draws neither. A test that navigated goes where it said.
    /// </summary>
    public new IRenderedComponent<TComponent> Render<TComponent>(Action<ComponentParameterCollectionBuilder<TComponent>>? parameterBuilder = null)
        where TComponent : IComponent
    {
        if (typeof(TComponent) == typeof(DataStudio.Components.Layout.StudioLayout)
            || typeof(TComponent) == typeof(DataStudio.Components.Layout.NavMenu)
            || typeof(TComponent) == typeof(DataStudio.Database.Components.Layout.ScopeSelector))
        {
            NavigationManager navigation = Services.GetRequiredService<NavigationManager>();
            if (string.Equals(navigation.Uri, navigation.BaseUri, StringComparison.Ordinal))
            {
                navigation.NavigateTo("studio/marten");
            }
        }

        return base.Render(parameterBuilder);
    }

    /// <summary>Puts the browser on <paramref name="relativeUri" /> before a page is rendered.</summary>
    public StudioComponentContext Navigate(string relativeUri)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(relativeUri);
        return this;
    }

    /// <summary>
    /// Says the studio was mapped with <c>AllowAnonymous()</c>, the way the startup guard finds out:
    /// by looking at a finished page endpoint's metadata.
    /// </summary>
    public StudioComponentContext ServedAnonymously()
    {
        RouteEndpointBuilder endpoint = new(
            static _ => Task.CompletedTask,
            RoutePatternFactory.Parse("/marten"),
            order: 0);

        endpoint.Metadata.Add(new StudioEndpointMarker("Data Studio", "(remedies)", isPage: true));
        endpoint.Metadata.Add(new AllowAnonymousAttribute());

        MappedEndpoints.ObserveAnonymousPages([endpoint.Build()]);
        return this;
    }

    /// <summary>
    /// What the prerender scope would have handed the circuit's scope, restored before anything renders.
    /// </summary>
    /// <remarks>
    /// The circuit's DI scope is not the request's and has no <c>HttpContext</c>, so the cookie that
    /// themed the prerendered page is invisible to it; persisted component state is how the answer
    /// crosses. Restored through <see cref="ComponentStatePersistenceManager" /> rather than poked in,
    /// so the test exercises the same path the framework uses.
    /// </remarks>
    public StudioComponentContext WithPersistedState(string key, object value)
    {
        ComponentStatePersistenceManager manager = Services.GetRequiredService<ComponentStatePersistenceManager>();
        TestPersistentComponentStateStore store = new();
        store.Seed(key, value);
        manager.RestoreStateAsync(store).GetAwaiter().GetResult();
        return this;
    }
}
