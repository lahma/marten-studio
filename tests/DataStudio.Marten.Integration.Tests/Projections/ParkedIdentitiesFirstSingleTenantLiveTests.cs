using System.Security.Claims;

using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Internal.Sql;

using JasperFx;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;

using Marten;
using Marten.Storage;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

using ParkedIdentityQuery = DataStudio.StoreKit.Services.Projections.ParkedIdentityQuery;

namespace DataStudio.Marten.Integration.Tests.Projections;

/// <summary>
/// Task x6sz, FU2, live: the most common database-per-tenant setup, <c>AddSingleTenantDatabase</c>, pinned today's answer. Marten makes the <em>first</em> single-tenant database the tenancy's default database
/// (<c>StaticMultiTenancy.AddSingleTenantDatabase</c> at <c>V10.0.0-rc.5</c>), and the module's exclusivity rule (<c>DatabaseReach.IsExclusivelyTenantsAsync</c>) never calls a default database exclusively one
/// tenant's - so a visitor pinned to its tenant is told its parked identities cannot be attributed, and sees them only under All tenants. Safe, and strict by decision: widening the rule is authorization work
/// of its own. This test holds the answer, so that the day the rule is widened the change is seen and chosen.
/// </summary>
public class ParkedIdentitiesFirstSingleTenantLiveTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Projection = "ParkingTally";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IHost? host;

    private IDocumentStore Store => host?.Services.GetRequiredService<IDocumentStore>()
        ?? throw new InvalidOperationException("The host was not started: a test that needs it must be a [PostgresFact], which skips when Docker is absent.");

    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        string schema = GetType().Name.ToLowerInvariant();
        string eventSchema = schema + "_events";

        await using (var connection = new NpgsqlConnection(postgres.ConnectionString))
        {
            await connection.OpenAsync(Token);
            string first = SqlIdentifier.Quote(schema);
            string second = SqlIdentifier.Quote(eventSchema);
            await using var command = new NpgsqlCommand(
                $"drop schema if exists {first} cascade; create schema {first}; drop schema if exists {second} cascade; create schema {second};",
                connection);
            await command.ExecuteNonQueryAsync(Token);
        }

        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services
            .AddMarten(options =>
            {
                options.DatabaseSchemaName = schema;
                options.Events.DatabaseSchemaName = eventSchema;
                options.AutoCreateSchemaObjects = AutoCreate.All;
                options.Events.AddEventType<ParkingNoted>();
                options.Projections.Snapshot<ParkingTally>(SnapshotLifecycle.Async);
                options.Projections.Errors.ApplyErrors = ProjectionErrorAction.Park;
                options.Projections.Errors.SerializationErrors = ProjectionErrorAction.Park;
                options.Projections.LeadershipPollingTime = 1_000;

                // The first, and so far the only, single-tenant database.
                options.MultiTenantedDatabases(tenancy => tenancy.AddSingleTenantDatabase(postgres.ConnectionString, "acme"));
            })
            .UseLightweightSessions()
            .AddAsyncDaemon(DaemonMode.Solo);

        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<AuthenticationStateProvider, Anonymous>();
        builder.Services.AddDataStudio().AddMarten(options => options.Capabilities = MartenCapabilities.All());

        host = builder.Build();

        await Store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        await host.StartAsync(Token);
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);

        if (host is null)
        {
            return;
        }

        try
        {
            await host.StopAsync(TimeSpan.FromSeconds(30));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A daemon that will not stop must not fail the test that already passed.
        }

        host.Dispose();
    }

    private async Task<T> ReadAsync<T>(Func<IParkedIdentityDataService, Task<T>> call)
    {
        await using AsyncServiceScope circuit = host!.Services.CreateAsyncScope();
        return await call(circuit.ServiceProvider.GetRequiredService<IParkedIdentityDataService>());
    }

    [PostgresFact]
    public async Task The_first_single_tenant_database_is_the_default_so_its_tenant_is_told_its_rows_cannot_be_attributed()
    {
        await using (IDocumentSession session = Store.LightweightSession("acme"))
        {
            session.Events.StartStream(Guid.NewGuid(), new ParkingNoted(false), new ParkingNoted(true, "tenant acme"));
            await session.SaveChangesAsync(Token);
        }

        IMartenDatabase database = (await Store.Storage.AllDatabases()).Single();
        var everyone = new StudioScope(MartenStoreRegistry.DefaultStoreKey, database.Id.Identity, null);
        StudioScope pinned = everyone with { TenantId = "acme" };

        await ProjectionsFixture.WaitForAsync(
            async () => (await ReadAsync(service => service.GetCountsAsync(everyone, Token))).CountOf(Projection) >= 1,
            "the failure to be parked",
            TimeSpan.FromSeconds(90),
            Token);

        // The premise, said in the tenancy's own terms: it is the default database.
        Store.Options.Tenancy.Default.Should().NotBeNull();
        Store.Options.Tenancy.Default!.Database.Id.Identity.Should().Be(database.Id.Identity);

        ParkedCounts counts = await ReadAsync(service => service.GetCountsAsync(pinned, Token));
        counts.Availability.Should().Be(ParkedAvailability.NotAttributable);
        counts.Rows.Should().BeEmpty();

        ParkedIdentityPage page = await ReadAsync(service => service.ListAsync(pinned, new ParkedIdentityQuery { ProjectionName = Projection }, Token));
        page.Availability.Should().Be(ParkedAvailability.NotAttributable);
        page.Rows.Should().BeEmpty();

        // Under All tenants it is there.
        (await ReadAsync(service => service.ListAsync(everyone, new ParkedIdentityQuery { ProjectionName = Projection }, Token))).Rows.Should().ContainSingle();
    }

    private sealed class Anonymous : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }
}
