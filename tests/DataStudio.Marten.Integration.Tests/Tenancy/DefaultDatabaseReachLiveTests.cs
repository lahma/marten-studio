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
/// <c>Advanced.DefaultTenantUsageEnabled</c> off, so <c>SessionOptions.Initialize</c> throws <c>DefaultTenantUsageDisabledException</c> for every untenanted session (<c>V10.0.0-rc.5</c>).
/// Nothing untenanted lands in that database, and a visitor pinned to its tenant is asked the tenant question alone. The control sets the flag back on after the tenancy, which
/// is the old answer; single-server tenancy, whose default is a real resolved tenant, never changes.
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
    /// A single-server tenancy's databases list no tenant and its <c>Default</c> is its first resolved tenant, with that tenant's own id, which Marten's refusal never
    /// catches: it stays strict whatever the flag says, so a visitor pinned to a tenant is still asked the whole-database question.
    /// </summary>
    [PostgresFact]
    public async Task A_single_server_tenancy_is_never_exclusive()
    {
        string name = Prefix + "single_server";
        await TenancyDatabases.DropAsync(postgres, name, Token);

        try
        {
            await using TenancyStudio studio = TenancyStudio.Start(options => options.MultiTenantedWithSingleServer(
                postgres.ConnectionString,
                tenancy => tenancy.WithTenants("5b4v-tenant").InDatabaseNamed(name)));

            IReadOnlyList<IMartenDatabase> databases = await studio.Store.Storage.AllDatabases();
            studio.Store.Options.Advanced.DefaultTenantUsageEnabled.Should().BeFalse("the premise: single-server switches it off too");

            // The premise rests on Marten's own caching: BuildDatabases resolves a tenant named after the database, and Default is the first resolved tenant. Should a Marten
            // stop caching it, Default is null until a tenant is used and this premise no longer holds - the test then says so, instead of throwing a NullReferenceException.
            Tenant? tenancyDefault = studio.Store.Options.Tenancy.Default;
            tenancyDefault.Should().NotBeNull("the premise: single-server's Default is the first tenant its enumeration resolved (a phantom one named after the database, at V10.0.0-rc.5); "
                + "if Marten stopped caching it, this control needs a tenant opened first");
            tenancyDefault!.TenantId.Should().NotBe("*DEFAULT*", "the premise: its default is a real resolved tenant, which the refusal never catches");

            foreach (IMartenDatabase database in databases)
            {
                (await DatabaseReach.IsExclusivelyTenantsAsync(studio.Store, database, "5b4v-tenant", Token)).Should().BeFalse();
            }
        }
        finally
        {
            await TenancyDatabases.DropAsync(postgres, name, CancellationToken.None);
        }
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

    private static async Task<TenantOverview> OverviewAsync(TenancyStudio studio)
    {
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        return await circuit.ServiceProvider.GetRequiredService<ITenantOverviewService>().GetAsync(Scope, new TenantOverviewRequest(), Token);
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
