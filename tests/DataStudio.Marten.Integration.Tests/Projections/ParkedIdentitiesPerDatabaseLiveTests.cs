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
/// Task x6sz, F8, live: parked identities on a <b>database-per-tenant</b> store - one database that holds one tenant (<c>acme</c>) and one that holds two (<c>globex</c> and <c>initech</c>), one daemon.
/// What Marten writes in <c>mt_parked_identities.tenant_id</c> there decides how a tenant-pinned visitor is narrowed, so the test records it and holds the studio to it: a pinned scope never
/// sees another tenant's rows, and never sees a false "nothing is parked".
/// </summary>
public class ParkedIdentitiesPerDatabaseLiveTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string SecondDatabaseName = "martenstudio_parked_second_database";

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

        string first = postgres.ConnectionString;
        string second = await CreateSecondDatabaseAsync(first);

        await CreateSchemasAsync(first, schema, eventSchema);
        await CreateSchemasAsync(second, schema, eventSchema);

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

                options.MultiTenantedDatabases(tenancy =>
                {
                    tenancy.AddMultipleTenantDatabase(first, "single").ForTenants("acme");
                    tenancy.AddMultipleTenantDatabase(second, "shared").ForTenants("globex", "initech");
                });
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

    private async Task<StudioScope> ScopeOfAsync(string? tenant, bool second)
    {
        IReadOnlyList<IMartenDatabase> databases = await Store.Storage.AllDatabases();
        IMartenDatabase database = databases.Single(x => x.Id.Identity.EndsWith(SecondDatabaseName, StringComparison.Ordinal) == second);

        return new StudioScope(MartenStoreRegistry.DefaultStoreKey, database.Id.Identity, tenant);
    }

    private async Task<T> ReadAsync<T>(Func<IParkedIdentityDataService, Task<T>> call)
    {
        await using AsyncServiceScope circuit = host!.Services.CreateAsyncScope();
        return await call(circuit.ServiceProvider.GetRequiredService<IParkedIdentityDataService>());
    }

    private async Task AppendAsync(string tenant)
    {
        await using IDocumentSession session = Store.LightweightSession(tenant);
        session.Events.StartStream(Guid.NewGuid(), new ParkingNoted(false), new ParkingNoted(true, "tenant " + tenant));
        await session.SaveChangesAsync(Token);
    }

    private async Task WaitForAsync(StudioScope scope, long atLeast)
    {
        ParkedCounts? last = null;

        try
        {
            await ProjectionsFixture.WaitForAsync(
                async () =>
                {
                    last = await ReadAsync(service => service.GetCountsAsync(scope, Token));
                    return last.CountOf(Projection) >= atLeast;
                },
                atLeast + " parked identities in " + scope.DatabaseId,
                TimeSpan.FromSeconds(60),
                Token);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("Counts last read: " + last?.Availability + " rows=" + last?.Rows.Count + " error=" + last?.Error?.Display);
        }
    }

    /// <summary>
    /// Records what Marten writes in <c>tenant_id</c> for a parked identity whose event was appended in a database-per-tenant store (its default tenant, <c>*DEFAULT*</c>), and holds the studio's
    /// narrowing to it: pinned on a database that is exclusively one tenant's, everything in it; pinned on a database of two, not attributable.
    /// </summary>
    [PostgresFact]
    public async Task On_a_database_per_tenant_store_a_one_tenant_database_is_the_scope_and_a_shared_one_is_not_attributable()
    {
        await AppendAsync("acme");
        await AppendAsync("globex");
        await AppendAsync("initech");

        StudioScope acmeDatabase = await ScopeOfAsync(null, second: false);
        StudioScope sharedDatabase = await ScopeOfAsync(null, second: true);

        await WaitForAsync(acmeDatabase, 1);
        await WaitForAsync(sharedDatabase, 2);

        string[] acmeRows = [.. (await ReadAsync(service => service.ListAsync(acmeDatabase, new ParkedIdentityQuery { ProjectionName = Projection }, Token))).Rows.Select(static x => x.TenantId)];
        string[] sharedRows = [.. (await ReadAsync(service => service.ListAsync(sharedDatabase, new ParkedIdentityQuery { ProjectionName = Projection }, Token))).Rows.Select(static x => x.TenantId)];

        // What Marten writes: its default tenant id, whichever tenant the failing event was appended in - the column says nothing about the tenant on a store whose events are not conjoined.
        acmeRows.Should().Equal("*DEFAULT*");
        sharedRows.Should().Equal("*DEFAULT*", "*DEFAULT*");

        // A database that holds exactly one tenant: the resolved database is the scope, so the pinned visitor sees all of it - never a false "nothing".
        (await ReadAsync(service => service.GetCountsAsync(acmeDatabase with { TenantId = "acme" }, Token))).CountOf(Projection).Should().Be(1);
        (await ReadAsync(service => service.ListAsync(acmeDatabase with { TenantId = "acme" }, new ParkedIdentityQuery { ProjectionName = Projection }, Token)))
            .Rows.Should().ContainSingle().Which.ExceptionMessage.Should().Contain("tenant acme");

        // A database that holds two: the rows carry no tenant to be told apart by, so a pinned visitor is told they cannot be attributed - nothing is read, nothing is counted, no other tenant is named.
        // The unpinned scope sees both.
        foreach (string tenant in new[] { "globex", "initech" })
        {
            ParkedCounts counts = await ReadAsync(service => service.GetCountsAsync(sharedDatabase with { TenantId = tenant }, Token));
            counts.Availability.Should().Be(ParkedAvailability.NotAttributable);
            counts.Rows.Should().BeEmpty();
            counts.CountOf(Projection).Should().Be(0);

            ParkedIdentityPage page = await ReadAsync(service => service.ListAsync(sharedDatabase with { TenantId = tenant }, new ParkedIdentityQuery { ProjectionName = Projection }, Token));
            page.Availability.Should().Be(ParkedAvailability.NotAttributable);
            page.Rows.Should().BeEmpty();
            page.Error.Should().BeNull("a state, not a failure");
        }

        (await ReadAsync(service => service.GetCountsAsync(sharedDatabase, Token))).CountOf(Projection).Should().Be(2);
    }

    private static async Task<string> CreateSecondDatabaseAsync(string connectionString)
    {
        await using var maintenance = new NpgsqlConnection(connectionString);
        await maintenance.OpenAsync(Token);

        await using var exists = new NpgsqlCommand("select 1 from pg_database where datname = @name", maintenance);
        exists.Parameters.AddWithValue("name", SecondDatabaseName);

        if (await exists.ExecuteScalarAsync(Token) is null)
        {
            await using var create = new NpgsqlCommand("create database " + SqlIdentifier.Quote(SecondDatabaseName), maintenance);
            await create.ExecuteNonQueryAsync(Token);
        }

        return new NpgsqlConnectionStringBuilder(connectionString) { Database = SecondDatabaseName }.ConnectionString;
    }

    private static async Task CreateSchemasAsync(string connectionString, string schema, string eventSchema)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Token);

        string first = SqlIdentifier.Quote(schema);
        string second = SqlIdentifier.Quote(eventSchema);

        await using var command = new NpgsqlCommand(
            $"drop schema if exists {first} cascade; create schema {first}; drop schema if exists {second} cascade; create schema {second};",
            connection);

        await command.ExecuteNonQueryAsync(Token);
    }

    private sealed class Anonymous : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }
}
