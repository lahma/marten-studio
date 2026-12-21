using System.Security.Claims;
using DataStudio.Database.Services;
using DataStudio.Marten.Integration.Tests.Documents;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Sample.Marten.Domain.Events;
using JasperFx;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Projections;

/// <summary>
/// M4, live: an orphaned progression row is the database's bookkeeping, named by a projection, so on a conjoined database a
/// tenant scope is told how many there are and is shown their names only when the store policy allows the database as a whole.
/// </summary>
/// <remarks>
/// One real database, <c>acme</c> and <c>globex</c> both stored in it, no daemon. The visitor's store policy allows
/// <c>(db, acme)</c>, and <c>(db, null)</c> only where the test says so.
/// </remarks>
public class OrphanedProgressionTenantScopeLiveTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Acme = "acme";

    private const string Globex = "globex";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ServiceProvider? host;

    private string Schema => GetType().Name.ToLowerInvariant();

    private string EventSchema => Schema + "_events";

    private IDocumentStore Store => host?.GetRequiredService<IDocumentStore>()
        ?? throw new InvalidOperationException(
            "The store was not built. A test that needs it must be a [PostgresFact] so that it skips instead of "
            + "failing when Docker is absent.");

    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await postgres.CreateSchemaAsync(Schema, Token);
        await postgres.CreateSchemaAsync(EventSchema, Token);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMarten(options =>
        {
            options.Connection(postgres.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = EventSchema;
            options.AutoCreateSchemaObjects = AutoCreate.All;

            // Both tenants in one database, events and documents alike.
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Policies.AllDocumentsAreMultiTenanted();

            options.Projections.Add(new DailySalesProjection(), ProjectionLifecycle.Async);
        });

        host = services.BuildServiceProvider();

        await Store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);

        if (host is not null)
        {
            await host.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task Orphaned_rows_are_counted_for_a_tenant_scope_and_named_only_with_the_whole_database_allowed()
    {
        await WriteProgressionAsync("RetiredProjection:All", 3);

        await using (Studio refused = await BuildStudioAsync(allowWholeDatabase: false))
        {
            ProjectionsView view = await refused.Service.GetProjectionsAsync(refused.ScopeFor(Acme), Token);

            view.Orphans.Count.Should().Be(1, "how many there are is the scope's to know");
            view.Orphans.NamesShown.Should().BeFalse();
            view.Orphans.Rows.Should().BeEmpty();
            view.Orphans.Withheld.Should().Be(OrphanWording.NamesWithheld);
        }

        await using (Studio allowed = await BuildStudioAsync(allowWholeDatabase: true))
        {
            ProjectionsView view = await allowed.Service.GetProjectionsAsync(allowed.ScopeFor(Acme), Token);

            view.Orphans.Rows.Should().ContainSingle(static x => x.Name == "RetiredProjection:All");
        }
    }

    /// <summary>
    /// A studio over the store this class built, with a store policy that allows acme and refuses - unless
    /// <paramref name="allowWholeDatabase" /> - the database as a whole.
    /// </summary>
    private async Task<Studio> BuildStudioAsync(bool allowWholeDatabase)
    {
        string databaseId = (await Store.Storage.AllDatabases())[0].Id.Identity;

        var policy = new FakeStoreAuthorizationService();
        policy.Allow(resource => allowWholeDatabase || resource.TenantId is not null);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Store);
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider, NamedVisitor>();

        // Registered after AddAuthorization so that this is the one resolved.
        services.AddSingleton<IAuthorizationService>(policy);

        services.AddDataStudio().AddMarten(options =>
        {
            options.Capabilities = MartenCapabilities.All();
            options.StoreAuthorizationPolicy = "studio-store";
            options.WriteAuthorizationPolicy = "studio-write";
            options.KnownTenantIds.Add(Acme);
            options.KnownTenantIds.Add(Globex);
        });

        return new Studio(services.BuildServiceProvider(), databaseId);
    }

    private async Task WriteProgressionAsync(string name, long sequence)
    {
        await using NpgsqlConnection connection = await postgres.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            $"insert into {SqlIdentifier.Qualify(EventSchema, "mt_event_progression")} (name, last_seq_id) values (@name, @sequence) "
            + "on conflict (name) do update set last_seq_id = excluded.last_seq_id",
            connection);
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("sequence", sequence);
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>One studio container.</summary>
    private sealed class Studio(ServiceProvider provider, string database) : IAsyncDisposable
    {
        private readonly IServiceScope scope = provider.CreateScope();

        public IProjectionDataService Service => scope.ServiceProvider.GetRequiredService<IProjectionDataService>();

        public StudioScope ScopeFor(string tenantId) => new(MartenStoreRegistry.DefaultStoreKey, database, tenantId);

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await provider.DisposeAsync();
        }
    }

    /// <summary>A named visitor, so the studio has somebody to ask about.</summary>
    private sealed class NamedVisitor : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.Name, "tenant-admin")], "test"))));
    }
}
