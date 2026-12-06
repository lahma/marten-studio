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
/// Task x6sz, B1, live: a database that <em>lists</em> one tenant is not therefore that tenant's alone. Here it is the tenancy's default database (<c>AsDefault()</c>), where untenanted writes land
/// beside <c>acme</c>'s: Marten writes <c>*DEFAULT*</c> for both, so a visitor pinned to <c>acme</c> must not be handed the untenanted failure - the module's own rule for "exclusively this tenant's"
/// (<c>DatabaseReach.IsExclusivelyTenantsAsync</c>), not "the database lists one tenant", decides it, and the answer is <see cref="ParkedAvailability.NotAttributable" />.
/// </summary>
public class ParkedIdentitiesDefaultDatabaseLiveTests(PostgresFixture postgres) : IAsyncLifetime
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

                // The one database lists one tenant, and is the default database too.
                options.MultiTenantedDatabases(tenancy => tenancy.AddMultipleTenantDatabase(postgres.ConnectionString, "main").ForTenants("acme").AsDefault());

                // Untenanted writes land in the default database, which a multi-tenant store only allows when asked - after the tenancy, which switches it off.
                options.Advanced.DefaultTenantUsageEnabled = true;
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
    public async Task A_default_database_that_lists_one_tenant_is_not_attributable_to_it_and_leaks_no_untenanted_failure()
    {
        // An untenanted failure (it lands in the default database) and acme's.
        await using (IDocumentSession untenanted = Store.LightweightSession())
        {
            untenanted.Events.StartStream(Guid.NewGuid(), new ParkingNoted(false), new ParkingNoted(true, "untenanted secret"));
            await untenanted.SaveChangesAsync(Token);
        }

        await using (IDocumentSession acme = Store.LightweightSession("acme"))
        {
            acme.Events.StartStream(Guid.NewGuid(), new ParkingNoted(false), new ParkingNoted(true, "tenant acme"));
            await acme.SaveChangesAsync(Token);
        }

        IMartenDatabase database = (await Store.Storage.AllDatabases()).Single();
        var everyone = new StudioScope(MartenStoreRegistry.DefaultStoreKey, database.Id.Identity, null);
        StudioScope pinned = everyone with { TenantId = "acme" };

        await ProjectionsFixture.WaitForAsync(
            async () => (await ReadAsync(service => service.GetCountsAsync(everyone, Token))).CountOf(Projection) >= 2,
            "both failures to be parked",
            TimeSpan.FromSeconds(90),
            Token);

        // The pinned visitor is told they cannot be told apart, and is handed neither row, nor a count.
        ParkedCounts counts = await ReadAsync(service => service.GetCountsAsync(pinned, Token));
        counts.Availability.Should().Be(ParkedAvailability.NotAttributable);
        counts.Rows.Should().BeEmpty();

        ParkedIdentityPage page = await ReadAsync(service => service.ListAsync(pinned, new ParkedIdentityQuery { ProjectionName = Projection }, Token));
        page.Availability.Should().Be(ParkedAvailability.NotAttributable);
        page.Rows.Should().BeEmpty("the untenanted failure's exception text is not acme's to read");

        // Unpinned, both are there.
        (await ReadAsync(service => service.ListAsync(everyone, new ParkedIdentityQuery { ProjectionName = Projection }, Token))).Rows.Should().HaveCount(2);
    }

    private sealed class Anonymous : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }
}
