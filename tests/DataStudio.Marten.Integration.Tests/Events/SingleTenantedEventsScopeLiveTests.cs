using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Internal.Sql;
using JasperFx;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;
using Marten;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StreamState = DataStudio.StoreKit.Services.Events.StreamState;

namespace DataStudio.Marten.Integration.Tests.Events;

/// <summary>
/// A store whose documents are conjoined and whose events are not - Marten's default event tenancy beside
/// <c>AllDocumentsAreMultiTenanted()</c> - with the studio over it, every capability on and two tenants known.
/// </summary>
/// <remarks>
/// The shape SEC1 M1 is about: the scope selector offers tenants, sessions carry them, and Marten writes the session's
/// tenant into <c>mt_streams.tenant_id</c> and <c>mt_events.tenant_id</c> on every append - while its own reads
/// narrow by tenant only on a conjoined event store.
/// </remarks>
public sealed class SingleTenantedEventsFixture(PostgresFixture postgres) : IAsyncLifetime
{
    /// <summary>The tenant a guessed id is tried from.</summary>
    public const string Acme = "acme";

    /// <summary>The tenant whose session appended the stream.</summary>
    public const string Globex = "globex";

    private ServiceProvider? provider;

    /// <summary>The schema, for the tests' own reads of the tables.</summary>
    public string Schema { get; } = "sec1_single_tenanted_events";

    /// <summary>The store.</summary>
    public DocumentStore Store { get; private set; } = null!;

    /// <summary>The studio's event service, in one circuit.</summary>
    internal IEventDataService Events { get; private set; } = null!;

    /// <summary>The scope a visitor allowed only <c>acme</c> has.</summary>
    internal StudioScope AcmeScope { get; } = new(MartenStoreRegistry.DefaultStoreKey, string.Empty, Acme);

    /// <summary>The stream's own tenant's scope.</summary>
    internal StudioScope GlobexScope { get; } = new(MartenStoreRegistry.DefaultStoreKey, string.Empty, Globex);

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await postgres.CreateSchemaAsync(Schema);

        Store = DocumentStore.For(options =>
        {
            options.Connection(postgres.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = Schema;
            options.AutoCreateSchemaObjects = AutoCreate.All;

            // A conjoined document type, so the store is one whose scope carries tenants; the events stay Marten's default,
            // Single - and so must the aggregate they fold into, which Marten refuses to mix (InvalidProjectionException).
            options.Schema.For<PoisonNote>().MultiTenanted();

            options.Events.AddEventType<OrderPlaced>();
            options.Events.AddEventType<ItemAdded>();

            // The registered single-stream aggregate the replay folds into. Registered, never run.
            options.Projections.Add(new OrderSummaryProjection(), ProjectionLifecycle.Async);
        });

        await Store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider, StubAuthenticationStateProvider>();
        services.AddSingleton<IDocumentStore>(Store);
        services.AddDataStudio().AddMarten(static options =>
        {
            options.Capabilities = MartenCapabilities.All();
            options.DiscoverTenantIds = false;
            options.KnownTenantIds.Add(Acme);
            options.KnownTenantIds.Add(Globex);
        });

        provider = services.BuildServiceProvider();

        IServiceProvider circuit = provider.CreateScope().ServiceProvider;
        Events = circuit.GetRequiredService<IEventDataService>();
    }

    /// <summary>Starts a typed <c>OrderSummary</c> stream of three events from a <c>globex</c> session.</summary>
    public async Task<Guid> StartAsGlobexAsync()
    {
        Guid id = Guid.CreateVersion7();

        await using IDocumentSession session = Store.LightweightSession(Globex);
        session.Events.StartStream<OrderSummary>(id, new OrderPlaced("globex-customer"), new ItemAdded("sku-1", 10), new ItemAdded("sku-2", 5));
        await session.SaveChangesAsync();

        return id;
    }

    /// <summary>The stream's <c>mt_streams.tenant_id</c>, read straight from the table.</summary>
    public async Task<string?> StreamTenantAsync(Guid id) =>
        (string?) await ScalarAsync("select tenant_id from " + SqlIdentifier.Qualify(Schema, "mt_streams") + " where id = @id", id);

    private async Task<object?> ScalarAsync(string sql, Guid id)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);

        object? value = await command.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (provider is not null)
        {
            await provider.DisposeAsync();
        }

        if (Store is not null)
        {
            await Store.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// On a store with single-tenanted events and tenanted sessions, a stream id is proved to be the scope's before it is
/// replayed, and another tenant's stream gets exactly the answer a stream that does not exist gets. The test has its
/// refused half (from <c>acme</c>) and its working half (from <c>globex</c>, the stream's own tenant), at whichever Marten
/// the run resolves.
/// </summary>
/// <remarks>
/// Marten's replay narrows by tenant only on a conjoined event store, so without the studio's own check <c>acme</c> read
/// <c>globex</c>'s aggregate.
/// </remarks>
public class SingleTenantedEventsScopeLiveTests(SingleTenantedEventsFixture fixture) : IClassFixture<SingleTenantedEventsFixture>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Aggregate => typeof(OrderSummary).FullName!;

    [PostgresFact]
    public async Task From_another_tenants_scope_a_replay_gets_the_answer_a_missing_stream_gets()
    {
        Guid id = await fixture.StartAsGlobexAsync();

        fixture.Store.Options.Events.TenancyStyle.Should().Be(TenancyStyle.Single, "the premise: single-tenanted events");
        (await fixture.StreamTenantAsync(id)).Should().Be(SingleTenantedEventsFixture.Globex,
            "the premise: Marten records the appending session's tenant on a single-tenanted event store too");

        StreamState header = await fixture.Events.GetStreamAsync(fixture.AcmeScope, id.ToString(), Token);
        header.Exists.Should().BeFalse("the premise: the stream page and its timeline already narrow by the scope's tenant");

        AggregateSnapshot fromAcme = await fixture.Events.AggregateAtVersionAsync(fixture.AcmeScope, id.ToString(), Aggregate, 3, Token);
        AggregateSnapshot missing = await fixture.Events.AggregateAtVersionAsync(fixture.AcmeScope, Guid.CreateVersion7().ToString(), Aggregate, 3, Token);

        fromAcme.Error.Should().BeNull(fromAcme.Error?.Display);
        fromAcme.Found.Should().BeFalse("acme may not read globex's stream, however its id was learned");
        fromAcme.Json.Should().BeNull();
        fromAcme.Reason.Should().Be(AggregateMissingReason.StreamMissing);
        fromAcme.Should().Be(missing, "word for word the answer a stream that does not exist gets");

        AggregateSnapshot fromGlobex = await fixture.Events.AggregateAtVersionAsync(fixture.GlobexScope, id.ToString(), Aggregate, 3, Token);

        fromGlobex.Error.Should().BeNull(fromGlobex.Error?.Display);
        fromGlobex.Found.Should().BeTrue("from the stream's own tenant it replays");
        fromGlobex.Json.Should().Contain("globex-customer");
    }
}
