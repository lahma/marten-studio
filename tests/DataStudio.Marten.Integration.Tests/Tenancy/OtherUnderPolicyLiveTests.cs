using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Marten.Integration.Tests.Tenancy;

/// <summary>
/// Task x8k4: under a store policy "Other…" takes a typed tenant id whatever the store listed, and the refusal is where every scope's is -
/// the Marten provider's own check at resolution - never the state's silent drop. Over real Postgres and the real provider.
/// </summary>
/// <remarks>
/// A conjoined store with one database. The three premises: a store whose tenant columns hold no tenant (the list comes back empty), a
/// store whose tenant tables cannot be read (the list could not be answered), and a host whose policy handler throws for a tenant. In
/// each the visitor types an id, the state takes it, and resolving it fails closed: the scope is never completed, so no data call reads
/// for it. A tenant the policy refuses is refused as before, which is the other half of what the visitor can tell apart.
/// </remarks>
public class OtherUnderPolicyLiveTests(PostgresFixture postgres)
{
    private const string Prefix = "x8k4_other_";

    private const string Typed = "typed-tenant";

    private const string Policy = "OtherUnderPolicy";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static void Configure(StoreOptions options, string database)
    {
        options.Connection(database);
        options.DatabaseSchemaName = "app";
        options.Events.DatabaseSchemaName = "app_events";
        options.Schema.For<TenancyNote>().MultiTenanted();
        options.Events.AddEventType<TenancyNoteWritten>();
    }

    private static TenancyStudio StartUnder(string database, Func<MartenStoreResource, bool> policy, LogCapture? logs = null) => TenancyStudio.Start(
        options => Configure(options, database),
        extra: services =>
        {
            services.AddAuthorization(options => options.AddPolicy(
                Policy,
                builder => builder.RequireAssertion(context => context.Resource is MartenStoreResource resource && policy(resource))));

            if (logs is not null)
            {
                services.AddLogging(builder => builder.AddProvider(logs));
            }
        },
        studio: options => options.StoreAuthorizationPolicy = Policy);

    /// <summary>What one studio logged, in an instance of its own: the test classes of this project run side by side.</summary>
    private sealed class LogCapture : ILoggerProvider, ILogger
    {
        private readonly List<(int Id, LogLevel Level, string Message)> entries = [];

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (entries)
                {
                    return [.. entries.Select(static x => x.Message)];
                }
            }
        }

        public IReadOnlyList<string> Warnings(int eventId)
        {
            lock (entries)
            {
                return [.. entries.Where(x => x.Id == eventId && x.Level == LogLevel.Warning).Select(static x => x.Message)];
            }
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (entries)
            {
                entries.Add((eventId.Id, logLevel, formatter(state, exception)));
            }
        }
    }

    private static async Task<StudioState> OpenAsync(IServiceProvider services)
    {
        var state = services.GetRequiredService<StudioState>();
        await state.EnsureInitializedAsync(Token);
        state.ActiveScope.Should().NotBeNull("the store lists its one database");
        state.ShowTenantSelector.Should().BeTrue("the store has a conjoined document type");

        return state;
    }

    /// <summary>What the visitor's pages do with the scope the state took: the gate asks the policy, then every data call resolves.</summary>
    private static async Task AssertRefusedAtResolutionAsync(IServiceProvider services, StudioState state, string tenant, string reason)
    {
        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, tenant, Token);
        state.ActiveScope!.TenantId.Should().Be(tenant, "the state takes what is typed: " + reason);

        var resolver = services.GetRequiredService<StudioScopeResolver>();
        var documents = services.GetRequiredService<IDocumentDataService>();

        KeyNotFoundException refusal = (await FluentActions
            .Awaiting(async () => await resolver.ResolveAsync(state.ActiveScope, null, Token))
            .Should().ThrowAsync<KeyNotFoundException>(reason)).Which;

        // The message every page shows (Documents' ErrorAlert, Query's martenError): the typed id, escaped and bounded, and a real database.
        refusal.Message.Should().Contain("is not a tenant of database").And.Contain("in Marten store 'default'");

        // A data call goes through the same resolution first, so it throws before it reads anything.
        await FluentActions
            .Awaiting(async () => await documents.GetCollectionsAsync(state.ActiveScope, Token))
            .Should().ThrowAsync<KeyNotFoundException>("no read runs for a tenant the source does not answer for");
    }

    [PostgresFact]
    public async Task A_store_whose_tenant_columns_hold_no_tenant_takes_a_typed_id_and_refuses_it_at_resolution()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "empty"], Token);

        // The schema exists and no document was written: discovery reads the tenant columns and finds none.
        await using (DocumentStore seed = DocumentStore.For(options => Configure(options, owned[0])))
        {
            await seed.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        }

        ServerSnapshot before = await ServerSnapshot.ReadAsync(owned.ConnectionStrings, Prefix, null, Token);

        await using TenancyStudio studio = StartUnder(owned[0], static _ => true);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        IServiceProvider services = circuit.ServiceProvider;
        StudioState state = await OpenAsync(services);

        state.AvailableTenants.Ids.Should().BeEmpty();
        state.AvailableTenants.Source.Should().Be(TenantListSource.Queried, "the premise: discovery answered, with nothing");
        state.AvailableTenants.IsTruncated.Should().BeTrue("under a policy even an empty list is not claimed to be the whole truth");

        await AssertRefusedAtResolutionAsync(services, state, Typed, "the list is empty, so the provider's own check refuses it");

        before.ShouldBeUnchangedIn(await ServerSnapshot.ReadAsync(owned.ConnectionStrings, Prefix, null, Token));
    }

    [PostgresFact]
    public async Task A_store_whose_tenant_tables_cannot_be_read_takes_a_typed_id_and_refuses_it_at_resolution()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "unread"], Token);

        // The table of TenancyNote made by a store that does not keep it per tenant: it exists and has no tenant_id, so the read of the
        // tenant ids fails. (A table that is not there at all is not a failure: discovery reads only the tables that exist, #215.)
        await using (DocumentStore single = DocumentStore.For(options =>
        {
            options.Connection(owned[0]);
            options.DatabaseSchemaName = "app";
            options.Schema.For<TenancyNote>();
        }))
        {
            await using IDocumentSession session = single.LightweightSession();
            session.Store(new TenancyNote { Id = Guid.NewGuid(), Text = "kept for every tenant" });
            await session.SaveChangesAsync(Token);
        }

        await using TenancyStudio studio = StartUnder(owned[0], static _ => true);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        IServiceProvider services = circuit.ServiceProvider;
        StudioState state = await OpenAsync(services);

        state.AvailableTenants.Ids.Should().BeEmpty();
        state.AvailableTenants.Source.Should().Be(TenantListSource.Failed);
        state.AvailableTenants.IsTruncated.Should().BeTrue();

        await AssertRefusedAtResolutionAsync(services, state, Typed, "the list could not be read, so the provider's own check refuses it");
    }

    [PostgresFact]
    public async Task A_store_that_lists_tenants_refuses_a_typed_stranger_the_same_way()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "listed"], Token);
        await SeedAsync(owned[0], "acme");

        await using TenancyStudio studio = StartUnder(owned[0], static _ => true);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        IServiceProvider services = circuit.ServiceProvider;
        StudioState state = await OpenAsync(services);

        state.AvailableTenants.Ids.Should().Equal("acme");
        string listed = (await FluentActions
            .Awaiting(async () => await ResolveTypedAsync(services, state, Typed))
            .Should().ThrowAsync<KeyNotFoundException>()).Which.Message;

        // The same words as for a store that listed none: nothing tells the visitor whether the store listed any tenant at all.
        listed.Should().Be($"'{Typed}' is not a tenant of database '{state.ActiveScope!.DatabaseId}' in Marten store 'default'.");

        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, "acme", Token);
        state.ActiveScope.TenantId.Should().Be("acme");
        _ = await services.GetRequiredService<StudioScopeResolver>().ResolveAsync(state.ActiveScope, null, Token);
    }

    /// <summary>
    /// A host whose policy handler throws for a tenant: the catalog lists nothing (9221), the state takes the typed id, and the scope is not
    /// authorized - resolution refuses it as it refuses any tenant the policy refuses, and so does every data call, which reads nothing. The
    /// handler's fault is one 9231 at Warning and none of its words reach the refusal.
    /// </summary>
    [PostgresFact]
    public async Task A_policy_handler_that_throws_for_a_tenant_never_lets_a_typed_id_resolve()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "throws"], Token);
        await SeedAsync(owned[0], "acme");

        LogCapture logs = new();
        await using TenancyStudio studio = StartUnder(
            owned[0],
            static resource => resource.TenantId is null
                ? true
                : throw new InvalidOperationException("The host's tenant handler could not reach its directory."),
            logs);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        IServiceProvider services = circuit.ServiceProvider;
        StudioState state = await OpenAsync(services);

        state.AvailableTenants.Ids.Should().BeEmpty("a policy that could not answer has allowed nothing");
        state.AvailableTenants.IsTruncated.Should().BeTrue();

        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, "acme", Token);
        state.ActiveScope!.TenantId.Should().Be("acme", "the state takes the typed id; resolution is where it is refused");

        var resolver = services.GetRequiredService<StudioScopeResolver>();
        var documents = services.GetRequiredService<IDocumentDataService>();

        StudioNotAuthorizedException refusal = (await FluentActions.Awaiting(async () => await resolver.ResolveAsync(state.ActiveScope, null, Token))
            .Should().ThrowAsync<StudioNotAuthorizedException>("a policy that could not answer has allowed nothing; it is never read as a yes")).Which;
        refusal.Message.Should().NotContain("directory");
        await FluentActions.Awaiting(async () => await documents.GetCollectionsAsync(state.ActiveScope, Token))
            .Should().ThrowAsync<StudioNotAuthorizedException>("and no data call reads for that tenant");

        logs.Warnings(9231).Should().ContainSingle("one Warning per window per policy and kind of failure; the repeat is Debug");
        logs.Messages.Should().NotContain(static x => x.Contains("directory", StringComparison.Ordinal), "the handler's words are in the exception, never in a line");
    }

    /// <summary>
    /// A handler that throws for one listed tenant and admits another: the catalog's whole list goes down the handler-failed path and lists
    /// nothing, the state takes the admitted tenant typed into "Other…", and both the policy and the provider accept it - it opens, and a read
    /// for it succeeds. The tenant the handler throws for is not authorized: resolution refuses it, and so does a read, which never runs.
    /// </summary>
    [PostgresFact]
    public async Task A_tenant_both_accept_opens_although_the_handler_threw_for_another_and_the_list_is_empty()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "one_throws"], Token);
        await SeedAsync(owned[0], "acme", "globex");

        LogCapture logs = new();
        await using TenancyStudio studio = StartUnder(
            owned[0],
            static resource => resource.TenantId == "globex"
                ? throw new InvalidOperationException("The host's tenant handler could not reach its directory.")
                : true,
            logs);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        IServiceProvider services = circuit.ServiceProvider;
        StudioState state = await OpenAsync(services);
        var resolver = services.GetRequiredService<StudioScopeResolver>();
        var documents = services.GetRequiredService<IDocumentDataService>();

        state.AvailableTenants.Ids.Should().BeEmpty("the handler threw while the list was filtered, so nothing is listed");
        state.AvailableTenants.IsTruncated.Should().BeTrue();

        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, "acme", Token);
        state.ActiveScope!.TenantId.Should().Be("acme");
        (await resolver.ResolveAsync(state.ActiveScope, null, Token)).Scope.TenantId.Should().Be("acme");
        (await documents.GetCollectionsAsync(state.ActiveScope, Token)).Should().NotBeNull("a read for the tenant both accept succeeds");

        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, "globex", Token);
        state.ActiveScope!.TenantId.Should().Be("globex");
        await FluentActions.Awaiting(async () => await resolver.ResolveAsync(state.ActiveScope, null, Token)).Should().ThrowAsync<StudioNotAuthorizedException>();
        await FluentActions.Awaiting(async () => await documents.GetCollectionsAsync(state.ActiveScope, Token)).Should().ThrowAsync<StudioNotAuthorizedException>("the tenant the handler throws for is not opened");

        logs.Warnings(9231).Should().ContainSingle("the handler's fault is written once, for the tenant it threw for");
        logs.Messages.Should().NotContain(static x => x.Contains("directory", StringComparison.Ordinal));
    }

    /// <summary>
    /// What the visitor can tell apart under a policy, written down so a change to it is a decision: a real tenant the policy refuses is
    /// "not authorized" (the gate, and the resolver's own refusal), and an id the policy admits that the source does not have is "not a
    /// tenant of" - the policy is asked first, so neither answer says whether a refused tenant exists.
    /// </summary>
    [PostgresFact]
    public async Task A_tenant_the_policy_refuses_and_a_tenant_the_source_lacks_are_told_apart_by_the_policy_only()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "apart"], Token);
        await SeedAsync(owned[0], "acme", "globex");

        await using TenancyStudio studio = StartUnder(owned[0], static resource => resource.TenantId is null or "acme" or Typed);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        IServiceProvider services = circuit.ServiceProvider;
        StudioState state = await OpenAsync(services);
        var authorization = services.GetRequiredService<StudioAuthorization>();
        var resolver = services.GetRequiredService<StudioScopeResolver>();

        state.AvailableTenants.Ids.Should().Equal(["acme"], "globex is not the visitor's to see");

        // (b) a real tenant the policy refuses.
        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, "globex", Token);
        state.ActiveScope!.TenantId.Should().Be("globex");
        (await authorization.IsAuthorizedAsync(state.ActiveScope, capability: null, Token)).Should().BeFalse("the page frame draws \"Not authorized\"");
        await FluentActions.Awaiting(async () => await resolver.ResolveAsync(state.ActiveScope, null, Token)).Should().ThrowAsync<StudioNotAuthorizedException>();

        // (b') a tenant that exists nowhere, which the policy refuses as well: the same answer as (b).
        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, "umbrella", Token);
        state.ActiveScope!.TenantId.Should().Be("umbrella");
        (await authorization.IsAuthorizedAsync(state.ActiveScope, capability: null, Token)).Should().BeFalse();
        await FluentActions.Awaiting(async () => await resolver.ResolveAsync(state.ActiveScope, null, Token)).Should().ThrowAsync<StudioNotAuthorizedException>();

        // (a) an id the policy admits and the source does not have: the page frame admits it, and the data call says it is not a tenant.
        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, Typed, Token);
        (await authorization.IsAuthorizedAsync(state.ActiveScope!, capability: null, Token)).Should().BeTrue();
        await FluentActions.Awaiting(async () => await resolver.ResolveAsync(state.ActiveScope!, null, Token)).Should().ThrowAsync<KeyNotFoundException>();
    }

    /// <summary>
    /// What the message says of an id that is not a tenant, for the longest id the state accepts (200 characters; a longer one is refused
    /// earlier, by <c>IsAcceptable</c>): the provider's own text with the id escaped. Razor encodes it where the page prints it.
    /// </summary>
    [PostgresFact]
    public async Task The_refusal_of_a_typed_id_escapes_what_was_typed()
    {
        await using OwnedDatabases owned = await OwnedDatabases.CreateAsync(postgres, [Prefix + "escaped"], Token);

        await using TenancyStudio studio = StartUnder(owned[0], static _ => true);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();
        IServiceProvider services = circuit.ServiceProvider;
        StudioState state = await OpenAsync(services);

        // The longest id the state accepts is 200 characters (TenantList.IsAcceptable); a line break and a quote are in it.
        string hostile = "a'b\nc<i>d" + new string('z', 200 - "a'b\nc<i>d".Length);
        hostile.Length.Should().Be(200);

        string message = (await FluentActions
            .Awaiting(async () => await ResolveTypedAsync(services, state, hostile))
            .Should().ThrowAsync<KeyNotFoundException>()).Which.Message;

        message.Should().NotContain("\n", "a line break in a typed id is escaped before it is logged and audited whole");
        message.Should().Contain("a'b\\nc<i>d" + new string('z', 200 - "a'b\nc<i>d".Length), "the id is there whole, its line break written as \\n: 200 characters is under the 256 StudioLogValue.Cap keeps");
        message.Should().Contain("is not a tenant of database").And.EndWith("in Marten store 'default'.");
    }

    private static async Task<ResolvedScope> ResolveTypedAsync(IServiceProvider services, StudioState state, string tenant)
    {
        await state.SetScopeAsync(MartenStoreRegistry.DefaultStoreKey, null, tenant, Token);
        state.ActiveScope!.TenantId.Should().Be(tenant);

        return await services.GetRequiredService<StudioScopeResolver>().ResolveAsync(state.ActiveScope, null, Token);
    }

    private static async Task SeedAsync(string database, params string[] tenants)
    {
        await using DocumentStore seed = DocumentStore.For(options => Configure(options, database));
        await seed.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        foreach (string tenant in tenants)
        {
            await using IDocumentSession session = seed.LightweightSession(tenant);
            session.Store(new TenancyNote { Id = Guid.NewGuid(), Text = tenant });
            await session.SaveChangesAsync(Token);
        }
    }
}
