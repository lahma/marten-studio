using DataStudio.Services.Settings;
using Marten;

using DataStudio.Marten.Services;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// The seams PS-1a put between the shared studio and the Marten module: the settings adapter, the descriptor, the source
/// provider, the registration marker and the pass-throughs - each answering exactly what the code it replaced did.
/// </summary>
public class StudioSpineTests
{
    /// <summary>Never connected to: only descriptors and configuration are read.</summary>
    private const string DummyConnectionString =
        "Host=marten-studio-spine-test.invalid;Database=spine;Username=none;Password=none";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------
    // Settings
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void The_settings_read_the_shells_options_live_so_a_path_written_after_startup_is_seen()
    {
        DataStudioOptions options = new();
        MartenSettings settings = MartenSettings.Of(new MartenOptions(), new ShellSettings(Options.Create(options)));

        settings.TrimmedPath.Should().Be("/studio");
        settings.HasCustomPath.Should().BeFalse();

        // What MapDataStudio(pattern) does to the resolved instance.
        options.Path = "/ops/my studio/";

        settings.TrimmedPath.Should().Be("/ops/my studio");
        settings.EscapedPath.Should().Be("/ops/my%20studio");
        settings.HasCustomPath.Should().BeTrue();
    }

    [Fact]
    public void The_settings_spell_every_option_the_way_a_host_registration_does()
    {
        IStudioSettings settings = MartenSpine.Settings();

        settings.ProductName.Should().Be("Data Studio");
        settings.OptionName("ReadOnly").Should().Be("MartenOptions.ReadOnly");
        settings.CapabilityOption(StudioCapability.RunSql).Should().Be("MartenOptions.Capabilities.RunSql");
        settings.ReadOnlyOption().Should().Be("MartenOptions.ReadOnly");
        settings.AllCapabilities().Should().Be("MartenCapabilities.All()");
    }

    [Fact]
    public void The_settings_map_every_capability_and_offer_all_eleven()
    {
        MartenOptions options = new() { Capabilities = new MartenCapabilities { BrowseDatabase = true } };
        MartenSettings settings = MartenSpine.Settings(options);

        settings.Capabilities.Should().Equal(StudioCapabilityGuard.All);
        foreach (StudioCapability capability in StudioCapabilityGuard.All)
        {
            settings.IsConfigured(capability).Should().Be(capability == StudioCapability.BrowseDatabase, "{0}", capability);
        }

        Action unknown = () => settings.IsConfigured((StudioCapability) 999);
        unknown.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void The_settings_carry_the_policies_and_the_limits_unchanged()
    {
        MartenOptions options = new()
        {
            StoreAuthorizationPolicy = "store",
            WriteAuthorizationPolicy = "write",
            MaxInlineValueBytes = 1234,
            SqlConsoleRole = "studio_reader",
            IsDocumentTypeVisible = static _ => false,
        };
        options.BrowsableSchemas.Add("legacy");

        MartenSettings settings = MartenSpine.Settings(options);

        settings.ScopePolicy.Should().Be("store");
        settings.WritePolicy.Should().Be("write");
        settings.MaxInlineValueBytes.Should().Be(1234);
        settings.SqlConsoleRole.Should().Be("studio_reader");
        settings.BrowsableSchemas.Should().Equal("legacy");
        settings.IsDocumentTypeVisible.Should().BeSameAs(options.IsDocumentTypeVisible);
        settings.EffectiveHealthInterval.Should().Be(options.HealthInterval);
    }

    // ---------------------------------------------------------------------------------------------
    // Descriptor
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void The_descriptor_builds_the_resource_a_policy_has_always_been_shown()
    {
        StudioScope scope = new("default", "server.database", "acme");

        MartenSpine.Descriptor.CreateResource(scope, null).Should().Be(new MartenStoreResource("default", "server.database", "acme", null));
        MartenSpine.Descriptor.CreateResource(scope, "EditDocuments")
            .Should().Be(new MartenStoreResource("default", "server.database", "acme", "EditDocuments"));
    }

    [Fact]
    public void The_descriptor_carries_the_sidebar_and_its_conditions()
    {
        StudioDescriptor descriptor = MartenSpine.Descriptor;

        descriptor.SourceQueryParameter.Should().Be("store");
        descriptor.Navigation(MartenSpine.Settings()).SelectMany(static x => x.Items).Select(static x => x.Label).Should().Equal(
            "Overview", "Stores", "Tenants", "Documents", "Query", "Plan", "Tables", "Connection", "Relationships", "Streams", "Feed", "Event types", "Event flow", "Dead letters",
            "Health", "Statements", "Maintenance", "Storage", "Replication", "Projections", "Schema", "Server", "Configuration");

        // The navigation is built for the settings the studio is registered with, so a condition that reads them closes over them (5.6).
        MartenSettings visible = MartenSpine.Settings();
        MartenSettings hidden = MartenSpine.Settings(new MartenOptions { IsDocumentTypeVisible = static _ => false });
        StudioNavItem deadLetters = descriptor.Navigation(visible).SelectMany(static x => x.Items).Single(static x => x.Label == "Dead letters");
        deadLetters.IsShown.Should().NotBeNull();
        deadLetters.IsShown!(visible).Should().BeTrue();
        descriptor.Navigation(hidden).SelectMany(static x => x.Items).Single(static x => x.Label == "Dead letters").IsShown!(hidden)
            .Should().BeFalse("a hidden DeadLetterEvent takes its entry with it, failing closed (D27)");

        // Issue #37: Query also hosts Mode A and LINQ mode, which need no RunSql, so it carries no condition; and since 1.0-P3A Plan
        // carries none either - pasting a plan reads nothing, and running one keeps the console's gate on the page.
        StudioNavItem[] items = [.. descriptor.Navigation(MartenSpine.Settings()).SelectMany(static x => x.Items)];
        items.Single(static x => x.Label == "Query").IsShown.Should().BeNull();
        items.Single(static x => x.Label == "Plan").IsShown.Should().BeNull();
    }

    // ---------------------------------------------------------------------------------------------
    // Registration
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Registering_the_same_module_twice_is_allowed_and_a_second_database_module_is_refused()
    {
        ServiceCollection services = new();
        services.AddDataStudio().AddMarten();
        services.AddDataStudio().AddMarten();

        services.Count(static x => x.ServiceType == typeof(StudioRegistrationMarker)).Should().Be(1);

        Action other = () => StudioRegistrationMarker.Claim(services, new StudioRegistrationMarker("postgre", "the Postgres module", "AddPostgres()"));

        other.Should().Throw<InvalidOperationException>()
            .WithMessage("AddPostgres() was called in an application that already registered the Marten module with AddMarten()*");
    }

    [Fact]
    public async Task AddMarten_registers_every_seam_in_Marten_s_terms()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddMarten(x => x.Connection(DummyConnectionString));
        services.AddDataStudio().AddMarten();

        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider scoped = scope.ServiceProvider;

        scoped.GetRequiredService<IStudioSettings>().Should().BeOfType<MartenSettings>();
        scoped.GetRequiredService<StudioDescriptor>().Should().BeSameAs(MartenDescriptor.Instance);
        scoped.GetRequiredService<IStudioLinks>().Should().BeOfType<MartenLinks>();
        scoped.GetRequiredService<IStudioSourceProvider>().Should().BeOfType<MartenSourceProvider>();
        scoped.GetRequiredService<ISessionLockLabeler>().Should().BeOfType<MartenSessionLockLabeler>();
        scoped.GetRequiredService<IHealthTableSource>().Should().BeOfType<MartenHealthTableSource>();
        scoped.GetRequiredService<DataStudio.Postgres.Services.Health.Checks.IHealthTableRemedies>().Should().BeSameAs(MartenHealthRemedyProvider.Instance);
        services.Where(static x => x.ServiceType == typeof(INavIndicatorContributor))
            .Should().ContainSingle().Which.ImplementationType.Should().Be<StoreNavIndicatorContributor>();
        services.Should().Contain(static x => x.ServiceType == typeof(DataStudio.Postgres.Services.Query.SqlConsoleService)
            && x.ImplementationType == typeof(DataStudio.Postgres.Services.Query.SqlConsoleService));
        services.Should().ContainSingle(static x => x.ServiceType == typeof(ISqlConsoleService))
            .Which.ImplementationFactory.Should().NotBeNull("the interface forwards to the one scoped console the Query service also uses");
        services.Should().Contain(static x => x.ServiceType == typeof(IRelationshipNodeSource) && x.ImplementationType == typeof(MartenRelationshipNodeSource));
        services.Should().Contain(static x => x.ServiceType == typeof(IDatabaseDeclarationsSource) && x.ImplementationType == typeof(MartenDatabaseDeclarationsSource));
    }

    // ---------------------------------------------------------------------------------------------
    // Sources
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_source_provider_answers_the_store_its_databases_and_their_identity()
    {
        await using SourceHarness harness = SourceHarness.Create();

        harness.Sources.Registrations().Should().Equal(new StudioSourceRegistration("default", "Default", StudioSourceKind.Store));
        harness.Sources.Find("DEFAULT").Should().Be(harness.Sources.Registrations()[0], "keys compare ignoring case");
        harness.Sources.Find("nope").Should().BeNull();

        harness.Sources.TryResolve(harness.Sources.Registrations()[0], out IStudioSource? source).IsAvailable.Should().BeTrue();
        source!.Cardinality.Should().Be(StudioDatabaseCardinality.Single);
        source.ShowsTenantSelector.Should().BeFalse();

        IReadOnlyList<IStudioDatabase> databases = await source.DatabasesAsync(Token);
        global::Marten.Storage.IMartenDatabase marten = (await harness.Store.Storage.AllDatabases())[0];

        databases.Should().ContainSingle();
        databases[0].Identity.Should().Be(marten.Id.Identity);
        databases[0].Name.Should().Be("spine");
        databases[0].DataSource.Should().NotBeNull("Marten 9's database is a Weasel PostgresqlDatabase with a data source");
        MartenSourceDatabase.Unwrap(databases[0]).Should().BeSameAs(marten);
    }

    [Fact]
    public async Task Resolving_through_the_shared_resolver_answers_Marten_s_resolved_scope()
    {
        await using SourceHarness harness = SourceHarness.Create();

        ResolvedScope resolved = await harness.Resolver.ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        resolved.Store.Should().BeSameAs(harness.Store);
        resolved.Source.Should().Be(new StudioSourceRegistration("default", "Default", StudioSourceKind.Store));
        resolved.Target.Identity.Should().Be(resolved.Database.Id.Identity);
        MartenSourceDatabase.Unwrap(resolved.Target).Should().BeSameAs(resolved.Database);
        resolved.Should().Be(new ResolvedScope(resolved.Scope, resolved.Registration, resolved.Store, resolved.Database), "a wrapper of one instance is equal to another of it");
    }

    /// <summary>
    /// The shared view and Marten's cannot be split by a copy: the members the base record is built from, and the base
    /// record's own, are get-only, so no <c>with</c> can replace one without the other; <c>with { Scope = … }</c> still works.
    /// </summary>
    [Fact]
    public async Task A_copy_cannot_split_the_shared_view_from_Marten_s()
    {
        await using SourceHarness harness = SourceHarness.Create();
        ResolvedScope resolved = await harness.Resolver.ResolveAsync(new StudioScope("default", string.Empty, null), null, Token);

        foreach ((Type type, string property) in new[]
                 {
                     (typeof(ResolvedSource), nameof(ResolvedSource.Source)),
                     (typeof(ResolvedSource), nameof(ResolvedSource.Target)),
                     (typeof(ResolvedScope), nameof(ResolvedScope.Registration)),
                     (typeof(ResolvedScope), nameof(ResolvedScope.Database)),
                 })
        {
            type.GetProperty(property)!.SetMethod.Should().BeNull("{0}.{1} is get-only", type.Name, property);
        }

        ResolvedScope moved = resolved with { Scope = resolved.Scope with { TenantId = "acme" } };

        moved.TenantId.Should().Be("acme");
        moved.Target.Should().Be(resolved.Target);
        moved.Database.Should().BeSameAs(resolved.Database);
    }

    [Fact]
    public async Task A_tenant_of_a_store_without_tenancy_is_not_found()
    {
        await using SourceHarness harness = SourceHarness.Create();

        await harness.Resolver
            .Invoking(x => x.ResolveAsync(new StudioScope("default", string.Empty, "acme"), null, Token).AsTask())
            .Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task A_sweep_with_no_visitor_covers_every_database_the_store_holds()
    {
        await using SourceHarness harness = SourceHarness.Create();

        List<StudioListedDatabase> listed = [];
        await foreach (StudioListedDatabase entry in harness.Sources.ListUnattendedAsync(Token))
        {
            listed.Add(entry);
        }

        StudioListedDatabase only = listed.Should().ContainSingle().Subject;
        only.Outcome.Should().Be(StudioSweepTargetOutcome.Database);
        only.SingleDatabaseSource.Should().BeTrue("a default tenancy is one database");

        StudioUnattendedResolution resolved = await harness.Sources.ResolveUnattendedAsync(only.Source.Key, only.DatabaseId!, Token);
        resolved.Resolved.Should().BeOfType<ResolvedScope>().Which.TenantId.Should().BeNull();
        resolved.Resolved!.Scope.DatabaseId.Should().Be(resolved.Resolved.Target.Identity);

        (await harness.Sources.ResolveUnattendedAsync(only.Source.Key, "", Token)).Resolved!.Target.Identity
            .Should().Be(only.DatabaseId, "an empty id is the store's first database, as the visitor's resolver takes it");
        (await harness.Sources.ResolveUnattendedAsync(only.Source.Key, "elsewhere", Token)).Outcome
            .Should().Be(StudioUnattendedOutcome.NotFound, "only a database the tenancy holds");
    }

    [Fact]
    public async Task A_store_that_will_not_build_is_a_sweep_target_not_reached()
    {
        ServiceCollection services = new();
        services.AddSingleton<MartenStoreRegistryTest.IBrokenStore>(static _ => throw new InvalidOperationException("broken"));
        await using ServiceProvider provider = services.BuildServiceProvider();

        IOptions<MartenOptions> options = Options.Create(new MartenOptions());
        MartenSourceProvider sources = new(
            options,
            new MartenStoreRegistry(services),
            new TenantDiscovery(options, NullLogger<TenantDiscovery>.Instance),
            provider,
            NullLogger<MartenSourceProvider>.Instance);

        List<StudioListedDatabase> listed = [];
        await foreach (StudioListedDatabase entry in sources.ListUnattendedAsync(Token))
        {
            listed.Add(entry);
        }

        listed.Should().ContainSingle().Which.Outcome.Should().Be(StudioSweepTargetOutcome.SourceNotReached);
        (await sources.ResolveUnattendedAsync(listed[0].Source.Key, "", Token)).Outcome.Should().Be(StudioUnattendedOutcome.NotReached);
    }

    /// <summary>
    /// Issue #56: C18 identifies a pool the host named through the data sources the studio resolves, and a Marten store's databases
    /// are among them - the data source a store was handed (<c>UseNpgsqlDataSource()</c>) is offered under the name the host gave it,
    /// from the databases the tenancy already holds, without building anything.
    /// </summary>
    [Fact]
    public async Task A_stores_held_data_source_is_offered_to_the_pool_identification_under_the_name_the_host_gave_it()
    {
        await using Npgsql.NpgsqlDataSource named = new Npgsql.NpgsqlDataSourceBuilder(DummyConnectionString) { Name = "orders-pool" }.Build();

        ServiceCollection services = new();
        services.AddSingleton(named);
        services.AddMarten(x => x.DatabaseSchemaName = "spine").UseNpgsqlDataSource();
        await using ServiceProvider provider = services.BuildServiceProvider();

        IOptions<MartenOptions> options = Options.Create(new MartenOptions());
        MartenSourceProvider sources = new(
            options,
            new MartenStoreRegistry(services),
            new TenantDiscovery(options, NullLogger<TenantDiscovery>.Instance),
            provider,
            NullLogger<MartenSourceProvider>.Instance);

        List<Npgsql.NpgsqlDataSource> held = [];
        await foreach (Npgsql.NpgsqlDataSource dataSource in sources.HeldDataSourcesAsync(Token))
        {
            held.Add(dataSource);
        }

        Npgsql.NpgsqlDataSource only = held.Should().ContainSingle().Subject;
        DataStudio.Postgres.Services.Connection.NamedPoolIdentities.NameOf(only).Should().Be("orders-pool");
        DataStudio.Postgres.Services.Connection.ConnectionPoolSiblings.IdentityOf(only.ConnectionString)
            .Should().Be(DataStudio.Postgres.Services.Connection.ConnectionPoolSiblings.IdentityOf(DummyConnectionString));
    }

    [Fact]
    public async Task A_store_that_will_not_build_offers_no_data_source_to_the_pool_identification()
    {
        ServiceCollection services = new();
        services.AddSingleton<MartenStoreRegistryTest.IBrokenStore>(static _ => throw new InvalidOperationException("broken"));
        await using ServiceProvider provider = services.BuildServiceProvider();

        IOptions<MartenOptions> options = Options.Create(new MartenOptions());
        MartenSourceProvider sources = new(
            options,
            new MartenStoreRegistry(services),
            new TenantDiscovery(options, NullLogger<TenantDiscovery>.Instance),
            provider,
            NullLogger<MartenSourceProvider>.Instance);

        int count = 0;
        await foreach (Npgsql.NpgsqlDataSource _ in sources.HeldDataSourcesAsync(Token))
        {
            count++;
        }

        count.Should().Be(0);
    }

    // ---------------------------------------------------------------------------------------------
    // The pass-throughs' pure parts
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("qrtz_triggers", "Quartz.NET")]
    [InlineData("wolverine_incoming_envelopes", "Wolverine")]
    [InlineData("mt_events", "Marten")]
    [InlineData("mt_hilo", "Marten")]
    [InlineData("mt_doc_order", null)]
    [InlineData("__EFMigrationsHistory", "Entity Framework Core")]
    [InlineData("VersionInfo", "FluentMigrator")]
    [InlineData("orders", null)]
    public void A_library_s_table_is_recognised_by_name(string table, string? library)
    {
        StudioTableLibraries.LibraryOf(table).Should().Be(library);
    }

    [Fact]
    public void The_sidebar_badges_read_as_they_always_have()
    {
        IReadOnlyDictionary<string, StudioNavBadge> badges = StoreNavBadges.From(1234, projectionsNeedAttention: true, "OrderSummary:All is 5,000 events behind");

        badges[StoreNavigation.DeadLettersBadge].Should().Be(
            new StudioNavBadge("1,234", StudioNavBadgeTone.Danger, "1,234 events the async daemon could not apply"));
        badges[MartenDescriptor.ProjectionsBadge].Should().Be(
            new StudioNavBadge(string.Empty, StudioNavBadgeTone.Warning, "OrderSummary:All is 5,000 events behind"));
        badges[MartenDescriptor.ProjectionsBadge].IsDot.Should().BeTrue("a shard that needs a look has no number, so it is a dot");
        badges[StoreNavigation.DeadLettersBadge].IsDot.Should().BeFalse();

        StoreNavBadges.From(1, false, null)[StoreNavigation.DeadLettersBadge].Title.Should().Be("One event the async daemon could not apply");
        StoreNavBadges.From(0, false, null).Should().BeEmpty("zero draws no badge");
        StoreNavBadges.From(null, false, null).Should().BeEmpty("could not tell draws no badge");
    }

    /// <summary>The worst lag is judged by the two fixed figures, and by nothing else: a shard's own row says nothing about it.</summary>
    [Theory]
    [InlineData(0L, nameof(LagSeverity.Ok))]
    [InlineData(1_000L, nameof(LagSeverity.Ok))]
    [InlineData(1_001L, nameof(LagSeverity.Warning))]
    [InlineData(100_000L, nameof(LagSeverity.Warning))]
    [InlineData(100_001L, nameof(LagSeverity.Critical))]
    public void The_projections_tile_and_dot_judge_the_worst_lag_by_the_fixed_figures(long lag, string expected)
    {
        ProjectionSummary summary = new(1, 1, lag, "Trips:All", 0, 0, null!, null);

        bool behind = expected != nameof(LagSeverity.Ok);

        summary.Severity.ToString().Should().Be(expected);
        summary.NeedsAttention.Should().Be(behind);
        (StoreNavBadges.Explain(summary) is not null).Should().Be(behind, "the dot and its words agree");
    }

    [Fact]
    public void The_projections_dot_says_which_shard_is_how_far_behind_and_what_is_paused_or_failed()
    {
        StoreNavBadges.Explain(new ProjectionSummary(1, 1, 2_000, "Trips:All", 0, 0, null!, null)).Should().Be("Trips:All is 2,000 events behind");
        StoreNavBadges.Explain(new ProjectionSummary(1, 1, 2_000, null, 0, 0, null!, null)).Should().Be("a shard is 2,000 events behind");
        StoreNavBadges.Explain(new ProjectionSummary(1, 1, 5, "Trips:All", 1, 2, null!, null)).Should().Be("one shard is paused; 2 shards have failed");
        StoreNavBadges.Explain(new ProjectionSummary(1, 1, 2_000, "Trips:All", 1, 0, null!, "no answer")).Should().BeNull("could not tell is not a verdict");
    }

    [Fact]
    public void A_storage_parameter_remedy_is_a_StoreOptions_line_for_a_document_table_and_nothing_otherwise()
    {
        StudioTable document = new("public", "mt_doc_order", StudioTableKind.DocumentTable, StudioTableOwnership.Owned) { TypeName = "Order" };
        StudioTable events = new("public", "mt_events", StudioTableKind.EventTable, StudioTableOwnership.Library) { Library = "Marten" };

        MartenHealthRemedyProvider.StorageParameter(document, "fillfactor", "90", "Leaves room for HOT updates.")!.Code
            .Should().Be("opts.Schema.For<Order>().StorageParameter(\"fillfactor\", 90);");
        MartenHealthRemedyProvider.StorageParameter(events, "fillfactor", "90", "x").Should().BeNull();
        MartenHealthRemedyProvider.Instance.AutovacuumSetting(document, "autovacuum_vacuum_scale_factor", "0.05", "Vacuums sooner.")!.Code
            .Should().Be("opts.Schema.For<Order>().StorageParameter(\"autovacuum_vacuum_scale_factor\", 0.05);",
                "the one table-remedy seam words a storage parameter the way the folded IHealthRemedyProvider did");
        MartenHealthRemedyProvider.Instance.AutovacuumSetting(events, "autovacuum_vacuum_scale_factor", "0.05", "x").Should().BeNull();
        events.ExemptFromIndexDesign.Should().BeTrue("a library's table is exempt from the index-design rules only");
        document.ExemptFromIndexDesign.Should().BeFalse();
    }

    /// <summary>A Marten store over a connection string nothing connects to, and the Marten module's sources over it.</summary>
    private sealed class SourceHarness : IAsyncDisposable
    {
        private readonly ServiceProvider provider;

        private SourceHarness(ServiceProvider provider, MartenSourceProvider sources, StudioScopeResolver resolver)
        {
            this.provider = provider;
            Sources = sources;
            Resolver = resolver;
        }

        public MartenSourceProvider Sources { get; }

        public StudioScopeResolver Resolver { get; }

        public IDocumentStore Store => provider.GetRequiredService<IDocumentStore>();

        public static SourceHarness Create()
        {
            ServiceCollection services = new();
            services.AddMarten(x => x.Connection(DummyConnectionString));
            ServiceProvider provider = services.BuildServiceProvider();

            IOptions<MartenOptions> options = Options.Create(new MartenOptions());
            StudioAuthorization authorization = MartenSpine.Authorization(options, new TestStoreAuthorizationService(), new TestAuthenticationStateProvider());
            var (sources, _, resolver) = MartenSpine.Scope(
                options,
                new MartenStoreRegistry(services),
                authorization,
                new TenantDiscovery(options, NullLogger<TenantDiscovery>.Instance),
                provider);

            return new SourceHarness(provider, sources, resolver);
        }

        public ValueTask DisposeAsync() => provider.DisposeAsync();
    }
}
