using System.Security.Claims;

using DataStudio.Database.Services;
using DataStudio.Marten.Services;

using Marten;
using Marten.Storage;

using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Marten.Integration.Tests.Tenancy;

/// <summary>
/// Task 5b4v, live: the tenancy's default database is one tenant's when Marten refuses every untenanted session there. The most common database-per-tenant setup is
/// <c>MultiTenantedDatabases</c> with <c>AddSingleTenantDatabase</c>, whose first call is <c>AsDefault()</c> - a <c>*DEFAULT*</c> tenant over that database - and which turns
/// <c>Advanced.DefaultTenantUsageEnabled</c> off, so <c>SessionOptions.Initialize</c> throws <c>DefaultTenantUsageDisabledException</c> for every untenanted session (from <c>V10.0.0-rc.5</c>; rc.6 also refuses before it resolves a tenant).
/// Nothing untenanted lands in that database, and a visitor pinned to its tenant is asked the tenant question alone. The control sets the flag back on after the tenancy, which
/// is the old answer. Single-server tenancy is the second half (Marten 10.0.0-rc.6, marten#6244 and #6245): it has no default tenant and refuses an untenanted session, so a
/// database named for its tenant (Marten's default naming) that lists it alone is that tenant's.
/// </summary>
public class DefaultDatabaseReachLiveTests(PostgresFixture postgres)
{
    private const string Prefix = "reach5b4v_";

    private const string Acme = "acme";

    private const string Globex = "globex";

    private const string Schema = "app";

    private const string Events = "app_events";

    private const string Store = "default";

    private static readonly StudioScope Scope = new(Store, string.Empty, null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task A_static_tenancys_first_database_is_its_tenants_when_untenanted_sessions_are_refused()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "off_a", Prefix + "off_b"], Token);

        void Configure(StoreOptions options) => Static(options, owned, defaultTenantUsage: false);

        await SeedAsync(Configure);
        RecordingPolicy policy = new();

        await using TenancyStudio studio = TenancyStudio.Start(Configure, services => services.AddSingleton<IAuthorizationService>(policy), Guarded);
        studio.Store.Options.Advanced.DefaultTenantUsageEnabled.Should().BeFalse("the premise: MultiTenantedDatabases switched it off");
        studio.Store.Options.Tenancy.Default!.TenantId.Should().Be("*DEFAULT*", "the premise: the first single-tenant database is the default, under the id Marten's refusal covers");

        IMartenDatabase acmeDatabase = await DatabaseOfAsync(studio.Store, Acme);
        studio.Store.Options.Tenancy.Default!.Database.Id.Identity.Should().Be(acmeDatabase.Id.Identity, "the premise: acme's database is the default");

        // 1. The rule.
        (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, acmeDatabase, Acme, Token)).Should().BeTrue();
        (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, await DatabaseOfAsync(studio.Store, Globex), Globex, Token)).Should().BeTrue();

        // 2. The reach authorization of a whole-database operation asks no database-wide question.
        policy.Allow(resource => resource.DatabaseIdentifier == acmeDatabase.Id.Identity && resource.TenantId == Acme);

        await using (AsyncServiceScope circuit = studio.Services.CreateAsyncScope())
        {
            ResolvedScope resolved = await circuit.ServiceProvider.GetRequiredService<StudioScopeResolver>()
                .ResolveAsync(new StudioScope(Store, acmeDatabase.Id.Identity, Acme), null, Token);
            var reach = new DatabaseReachAuthorization(circuit.ServiceProvider.GetRequiredService<StudioAuthorization>(), NullLogger.Instance);

            policy.Calls.Clear();
            await reach.RequireWholeDatabaseAsync(resolved, acmeDatabase, StudioCapability.RebuildProjections, Token);

            policy.Calls.Should().NotBeEmpty("the tenant question is asked");
            policy.Calls.Should().NotContain(static x => x.TenantId == null, "no untenanted session reaches this database, so there is nothing wider to ask about");
        }

        // 3. The Tenants overview places acme as exclusive (the page's own scope is the store's, which the policy here lets through).
        policy.Allow(static _ => true);
        TenantOverview overview = await OverviewAsync(studio);
        TenantRow acmeRow = overview.Rows.Single(static x => x.TenantId == Acme);
        acmeRow.Placement.Should().Be(TenantPlacement.OwnDatabase);
        acmeRow.ReadProblem.Should().BeNull();
        overview.Rows.Single(static x => x.TenantId == Globex).Placement.Should().Be(TenantPlacement.OwnDatabase);
    }

    [PostgresFact]
    public async Task Control_with_untenanted_sessions_allowed_the_first_database_keeps_the_whole_database_question()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "on_a", Prefix + "on_b"], Token);

        void Configure(StoreOptions options) => Static(options, owned, defaultTenantUsage: true);

        await SeedAsync(Configure);
        RecordingPolicy policy = new();

        await using TenancyStudio studio = TenancyStudio.Start(Configure, services => services.AddSingleton<IAuthorizationService>(policy), Guarded);
        studio.Store.Options.Advanced.DefaultTenantUsageEnabled.Should().BeTrue("the premise: the host turned it back on after its tenancy");

        IMartenDatabase acmeDatabase = await DatabaseOfAsync(studio.Store, Acme);

        (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, acmeDatabase, Acme, Token)).Should().BeFalse("untenanted sessions reach acme's database again");
        (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, await DatabaseOfAsync(studio.Store, Globex), Globex, Token)).Should().BeTrue("globex's is not the default database");

        policy.Allow(resource => resource.DatabaseIdentifier == acmeDatabase.Id.Identity && resource.TenantId == Acme);

        await using (AsyncServiceScope circuit = studio.Services.CreateAsyncScope())
        {
            ResolvedScope resolved = await circuit.ServiceProvider.GetRequiredService<StudioScopeResolver>()
                .ResolveAsync(new StudioScope(Store, acmeDatabase.Id.Identity, Acme), null, Token);
            var reach = new DatabaseReachAuthorization(circuit.ServiceProvider.GetRequiredService<StudioAuthorization>(), NullLogger.Instance);

            Func<Task> asking = () => reach.RequireWholeDatabaseAsync(resolved, acmeDatabase, StudioCapability.RebuildProjections, Token);

            (await asking.Should().ThrowAsync<StudioNotAuthorizedException>()).Which.Scope.TenantId.Should().BeNull("the database-wide grant is asked for, and refused");
        }

        policy.Allow(static _ => true);
        TenantOverview overview = await OverviewAsync(studio);
        overview.Rows.Single(static x => x.TenantId == Acme).Placement.Should().NotBe(TenantPlacement.OwnDatabase);
        overview.Rows.Single(static x => x.TenantId == Globex).Placement.Should().Be(TenantPlacement.OwnDatabase);
    }

    /// <summary>
    /// Task 5b4v's second half, on Marten 10.0.0-rc.6 (marten#6244 and #6245): a single-server tenancy has no default tenant (<c>Default</c> throws), refuses a tenant-less session
    /// and a tenant-less bulk insert before it resolves a tenant, and lists each database's tenants. So a database that lists exactly one tenant is that tenant's alone, as the static
    /// default database is, and a visitor pinned to the tenant is asked the tenant question alone. The tenant here is named as Marten's default naming has it: the database is named by its id,
    /// which no other tenant can reach unlisted.
    /// </summary>
    [PostgresFact]
    public async Task A_single_server_database_that_lists_exactly_one_tenant_is_exclusively_that_tenants()
    {
        string name = Prefix + "single_server_one";
        await TenancyDatabases.DropAsync(postgres, name, Token);

        try
        {
            void Configure(StoreOptions options)
            {
                options.MultiTenantedWithSingleServer(
                    postgres.ConnectionString,
                    tenancy => tenancy.WithTenants(name));

                // A tenanted collection, so that the store keeps rows per tenant and the Tenants overview has tenants to place.
                options.Schema.For<TenancyNote>().MultiTenanted();
            }

            RecordingPolicy policy = new();

            await using TenancyStudio studio = TenancyStudio.Start(Configure, services => services.AddSingleton<IAuthorizationService>(policy), Guarded);

            await AssertNothingUntenantedCanReachAsync(studio.Store);

            IReadOnlyList<IMartenDatabase> databases = await studio.Store.Storage.AllDatabases();
            IMartenDatabase database = databases.Should().ContainSingle(x => x.TenantIds.Contains(name)).Subject;
            database.TenantIds.Should().Equal(name);

            (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, database, name, Token)).Should().BeTrue("the database lists the one tenant, and nothing without a tenant can reach it");
            (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, database, "another-tenant", Token)).Should().BeFalse("it is not that tenant's");

            // The reach authorization of a whole-database operation asks no database-wide question.
            policy.Allow(resource => resource.DatabaseIdentifier == database.Id.Identity && resource.TenantId == name);

            await using (AsyncServiceScope circuit = studio.Services.CreateAsyncScope())
            {
                ResolvedScope resolved = await circuit.ServiceProvider.GetRequiredService<StudioScopeResolver>()
                    .ResolveAsync(new StudioScope(Store, database.Id.Identity, name), null, Token);
                var reach = new DatabaseReachAuthorization(circuit.ServiceProvider.GetRequiredService<StudioAuthorization>(), NullLogger.Instance);

                policy.Calls.Clear();
                await reach.RequireWholeDatabaseAsync(resolved, database, StudioCapability.RebuildProjections, Token);

                policy.Calls.Should().NotBeEmpty("the tenant question is asked");
                policy.Calls.Should().NotContain(static x => x.TenantId == null, "no untenanted session reaches this database, so there is nothing wider to ask about");
            }

            // The Tenants overview places the tenant in a database of its own.
            policy.Allow(static _ => true);
            TenantOverview overview = await OverviewAsync(studio, new StudioScope(Store, database.Id.Identity, null));
            overview.Rows.Single(x => x.TenantId == name).Placement.Should().Be(TenantPlacement.OwnDatabase);
        }
        finally
        {
            await TenancyDatabases.DropAsync(postgres, name, CancellationToken.None);
        }
    }

    /// <summary>
    /// The control for the naming: a tenant mapped with <c>InDatabaseNamed</c> to a name that is not its id is the only tenant its database lists, and the database is still asked as a whole,
    /// because a tenant whose id is that name opens it too.
    /// </summary>
    [PostgresFact]
    public async Task A_single_server_database_a_tenant_was_mapped_to_under_another_name_is_not_exclusive_though_it_lists_one_tenant()
    {
        string name = Prefix + "single_server_mapped";
        await TenancyDatabases.DropAsync(postgres, name, Token);

        try
        {
            await using TenancyStudio studio = TenancyStudio.Start(options => options.MultiTenantedWithSingleServer(
                postgres.ConnectionString,
                tenancy => tenancy.WithTenants("5b4v-mapped").InDatabaseNamed(name)));

            IMartenDatabase database = (await studio.Store.Storage.AllDatabases()).Should().ContainSingle(static x => x.TenantIds.Contains("5b4v-mapped")).Subject;
            database.TenantIds.Should().Equal("5b4v-mapped");
            database.Id.Name.Should().Be(name, "the premise: the name Marten reads is the mapped name");

            (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, database, "5b4v-mapped", Token)).Should().BeFalse("the database is not named for its tenant");
        }
        finally
        {
            await TenancyDatabases.DropAsync(postgres, name, CancellationToken.None);
        }
    }

    /// <summary>
    /// The premise of that rule, pinned to Marten 10.0.0-rc.6: nothing stops a session for a tenant whose id is the name of a database another tenant was mapped to. It opens that very database and
    /// is listed beside the first tenant from then on. Should a Marten refuse such an id, the rule above can go.
    /// </summary>
    [PostgresFact]
    public async Task A_session_for_a_tenant_named_as_a_mapped_database_opens_that_database_and_lists_it_beside_the_first_tenant()
    {
        string name = Prefix + "single_server_alias";
        await TenancyDatabases.DropAsync(postgres, name, Token);

        try
        {
            await using TenancyStudio studio = TenancyStudio.Start(options => options.MultiTenantedWithSingleServer(
                postgres.ConnectionString,
                tenancy => tenancy.WithTenants("5b4v-first").InDatabaseNamed(name)));

            IMartenDatabase database = (await studio.Store.Storage.AllDatabases()).Should().ContainSingle(static x => x.TenantIds.Contains("5b4v-first")).Subject;
            database.TenantIds.Should().Equal("5b4v-first");

            await using (IQuerySession session = studio.Store.QuerySession(name))
            {
                session.TenantId.Should().Be(name);
                session.Database.Should().BeSameAs(database, "the tenant's database is the database named as it");
            }

            (await studio.Store.Storage.AllDatabases()).Should().ContainSingle("no database of its own was made for the tenant");
            database.TenantIds.Should().BeEquivalentTo(["5b4v-first", name], "it is listed beside the first tenant from the moment it is resolved");
        }
        finally
        {
            await TenancyDatabases.DropAsync(postgres, name, CancellationToken.None);
        }
    }

    /// <summary>The control: two tenants mapped to one database name share that database, so it is neither tenant's alone, however many sessions are refused.</summary>
    [PostgresFact]
    public async Task A_single_server_database_that_lists_two_tenants_is_not_exclusive_to_either()
    {
        string name = Prefix + "single_server_two";
        await TenancyDatabases.DropAsync(postgres, name, Token);

        try
        {
            await using TenancyStudio studio = TenancyStudio.Start(options => options.MultiTenantedWithSingleServer(
                postgres.ConnectionString,
                tenancy => tenancy.WithTenants("5b4v-first", "5b4v-second").InDatabaseNamed(name)));

            await AssertNothingUntenantedCanReachAsync(studio.Store);

            IMartenDatabase database = (await studio.Store.Storage.AllDatabases()).Should().ContainSingle(static x => x.TenantIds.Contains("5b4v-first")).Subject;
            database.TenantIds.Should().BeEquivalentTo(["5b4v-first", "5b4v-second"]);

            foreach (string tenant in new[] { "5b4v-first", "5b4v-second" })
            {
                (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, database, tenant, Token)).Should().BeFalse("the database holds two tenants");
            }
        }
        finally
        {
            await TenancyDatabases.DropAsync(postgres, name, CancellationToken.None);
        }
    }

    /// <summary>The premise, on Marten rc.6: a single-server tenancy has no default, and every way in without a tenant is refused before a tenant is resolved.</summary>
    private static async Task AssertNothingUntenantedCanReachAsync(IDocumentStore store)
    {
        store.Options.Advanced.DefaultTenantUsageEnabled.Should().BeFalse("the premise: single-server switches it off");

        Func<Tenant?> readDefault = () => store.Options.Tenancy.Default;
        readDefault.Should().Throw<NotSupportedException>("the premise: there is no default tenant to fall back on (marten#6244)");

        Func<Task> lightweight = () => Task.FromResult(store.LightweightSession());
        await lightweight.Should().ThrowAsync<global::Marten.Exceptions.DefaultTenantUsageDisabledException>("a tenant-less session is refused before a tenant resolves");

        Func<Task> query = () => Task.FromResult(store.QuerySession());
        await query.Should().ThrowAsync<global::Marten.Exceptions.DefaultTenantUsageDisabledException>();

        Func<Task> bulk = () => store.BulkInsertAsync([new TenancyNote { Id = Guid.NewGuid(), Text = "untenanted" }]);
        await bulk.Should().ThrowAsync<global::Marten.Exceptions.DefaultTenantUsageDisabledException>("a bulk insert with no tenant is refused too, at rc.6");
    }

    private static void Static(StoreOptions options, OwnedDatabases owned, bool defaultTenantUsage)
    {
        // The first single-tenant database is the default; the second is not.
        options.MultiTenantedDatabases(tenancy =>
        {
            tenancy.AddSingleTenantDatabase(owned[0], Acme);
            tenancy.AddSingleTenantDatabase(owned[1], Globex);
        });

        if (defaultTenantUsage)
        {
            // After the tenancy, which switches it off.
            options.Advanced.DefaultTenantUsageEnabled = true;
        }

        options.DatabaseSchemaName = Schema;
        options.Events.DatabaseSchemaName = Events;
        options.Schema.For<TenancyNote>().MultiTenanted();
        options.Events.AddEventType<TenancyNoteWritten>();
    }

    private static async Task SeedAsync(Action<StoreOptions> configure)
    {
        await using DocumentStore seed = DocumentStore.For(configure);
        await seed.Storage.ApplyAllConfiguredChangesToDatabaseAsync();

        foreach (string tenant in new[] { Acme, Globex })
        {
            await using IDocumentSession session = seed.LightweightSession(tenant);
            session.Store(new TenancyNote { Id = Guid.NewGuid(), Text = tenant });
            session.Events.StartStream(Guid.NewGuid(), new TenancyNoteWritten(tenant));
            await session.SaveChangesAsync(Token);
        }
    }

    private static void Guarded(MartenOptions options)
    {
        options.Capabilities = MartenCapabilities.All();
        options.StoreAuthorizationPolicy = "studio-store";
        options.WriteAuthorizationPolicy = "studio-write";
    }

    private static async Task<IMartenDatabase> DatabaseOfAsync(IDocumentStore store, string tenant) =>
        (await store.Storage.AllDatabases()).Single(x => x.TenantIds.Contains(tenant));

    private static async Task<TenantOverview> OverviewAsync(TenancyStudio studio, StudioScope? scope = null)
    {
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        return await circuit.ServiceProvider.GetRequiredService<ITenantOverviewService>().GetAsync(scope ?? Scope, new TenantOverviewRequest(), Token);
    }

    /// <summary>An <see cref="IAuthorizationService" /> that answers for <see cref="MartenStoreResource" /> by a rule, and records every question it was asked.</summary>
    private sealed class RecordingPolicy : IAuthorizationService
    {
        private Func<MartenStoreResource, bool> rule = static _ => true;

        public List<MartenStoreResource> Calls { get; } = [];

        public void Allow(Func<MartenStoreResource, bool> predicate) => rule = predicate;

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) =>
            Task.FromResult(AuthorizationResult.Failed());

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName)
        {
            if (resource is not MartenStoreResource store)
            {
                return Task.FromResult(AuthorizationResult.Failed());
            }

            Calls.Add(store);
            return Task.FromResult(rule(store) ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        }
    }
}
