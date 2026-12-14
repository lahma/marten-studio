using DataStudio.Database.Services;
using DataStudio.Marten.Integration.Tests.Database;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.Marten.Integration.Tests.Tenancy;

/// <summary>
/// Packet 960-H, against a real Postgres: a store policy whose handler throws for one tenant has allowed that tenant nothing, in every listing. The
/// Tenants overview - a page that lists per tenant - leaves that tenant out and lists the others, and nothing of the handler's words, which would name a
/// tenant the visitor may not know, can reach the page, because the handler's fault is no longer raised to it.
/// </summary>
public class ListingsPolicyFailureLiveTests(PostgresFixture postgres)
{
    private const string Prefix = "p960h_tenants_";

    private const string Secret = "SENTINEL-live-listing-secret-6a90";

    private const string Schema = "app";

    private const string Events = "app_events";

    private static readonly StudioScope Scope = new("default", string.Empty, null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task The_tenants_overview_leaves_out_the_tenant_whose_question_throws_and_lists_the_others()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "overview"], Token);
        string database = owned[0];

        void Configure(StoreOptions options)
        {
            options.Connection(database);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = Events;
            options.Schema.For<TenancyNote>().MultiTenanted();
            options.Events.AddEventType<TenancyNoteWritten>();
        }

        await using (DocumentStore seed = DocumentStore.For(Configure))
        {
            await seed.Storage.ApplyAllConfiguredChangesToDatabaseAsync();

            foreach (string tenant in new[] { "acme", "globex", "initech" })
            {
                await using IDocumentSession session = seed.LightweightSession(tenant);
                session.Store(new TenancyNote { Id = Guid.NewGuid(), Text = tenant });
                await session.SaveChangesAsync(Token);
            }
        }

        // The host's handler looks the tenant up in a table that has no row for globex.
        ResourcePolicy policy = new(static resource => resource.TenantId == "globex"
            ? throw new KeyNotFoundException("The given key 'globex' was not present in the dictionary: " + Secret)
            : true);

        await using TenancyStudio studio = TenancyStudio.Start(
            Configure,
            services =>
            {
                services.RemoveAll<IAuthorizationService>();
                services.AddSingleton<IAuthorizationService>(policy);
            },
            static options =>
            {
                options.StoreAuthorizationPolicy = "store";
                options.Capabilities = new MartenCapabilities { ViewDatabaseActivity = true };
            });

        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();

        TenantOverview overview = await circuit.ServiceProvider.GetRequiredService<ITenantOverviewService>()
            .GetAsync(Scope, new TenantOverviewRequest(), Token);

        overview.Rows.Select(static x => x.TenantId).Should().Equal("acme", "initech");
        policy.Calls.Should().Contain(static x => x.Resource.TenantId == "globex", "the premise: the handler was asked about the tenant, and threw");
        System.Text.Json.JsonSerializer.Serialize(overview).Should().NotContain(Secret).And.NotContain("globex");
    }
}
