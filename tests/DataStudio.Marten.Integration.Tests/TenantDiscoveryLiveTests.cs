using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using JasperFx.MultiTenancy;
using Marten;
using Marten.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataStudio.Marten.Integration.Tests;

/// <summary>
/// Tier 3 of tenant discovery against a real store: the tenant ids that exist as data rather than as
/// configuration.
/// </summary>
/// <remarks>
/// The shape this is about is the common one and was the one that did not work: conjoined
/// <em>documents</em> and a single-tenant event store. Tenancy is a per-document-type setting in Marten,
/// so a store like the sample's — a multi-tenanted <c>Invoice</c> alongside events that are not tenanted
/// at all — keeps its tenant ids only in the document tables. Asking <c>mt_streams</c> and nothing else
/// found none, the selector offered none, and <c>StudioScopeResolver</c> then refused every tenant the
/// visitor could have typed; the sample only appeared to work because it sets <c>KnownTenantIds</c>.
/// </remarks>
public class TenantDiscoveryLiveTests(PostgresFixture fixture) : PostgresTestBase(fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A conjoined document type. The event store around it stays single-tenant.</summary>
    private sealed class TenantedInvoice
    {
        public Guid Id { get; set; }

        public string Number { get; set; } = string.Empty;
    }

    /// <summary>A document type that is not tenanted, so its table has no tenant column to read.</summary>
    private sealed class GlobalNote
    {
        public Guid Id { get; set; }

        public string Text { get; set; } = string.Empty;
    }

    private DocumentStore CreateStore()
    {
        return DocumentStore.For(options =>
        {
            options.Connection(Fixture.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = Schema;

            // Conjoined documents, single-tenant events: the combination that found nothing.
            options.Schema.For<TenantedInvoice>().MultiTenanted();
            options.Schema.For<GlobalNote>();
        });
    }

    private static TenantDiscovery CreateDiscovery(Action<MartenOptions>? configure = null)
    {
        MartenOptions options = new();
        configure?.Invoke(options);

        // No KnownTenantIds: the point is that nothing was configured.
        options.KnownTenantIds.Should().BeEmpty();

        return new TenantDiscovery(Options.Create(options), NullLogger<TenantDiscovery>.Instance);
    }

    private static async Task WriteAsync(DocumentStore store, string tenantId, string number)
    {
        await using IDocumentSession session = store.LightweightSession(tenantId);
        session.Store(new TenantedInvoice { Id = Guid.NewGuid(), Number = number });
        await session.SaveChangesAsync(Token);
    }

    [PostgresFact]
    public async Task Conjoined_documents_give_up_their_tenants_even_when_the_event_store_is_single_tenant()
    {
        await using DocumentStore store = CreateStore();

        await WriteAsync(store, "acme", "INV-1");
        await WriteAsync(store, "globex", "INV-2");

        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();

        TenantList tenants = await CreateDiscovery().DiscoverAsync("default", store, database, [database], Token);

        tenants.Source.Should().Be(TenantListSource.Queried);
        tenants.Ids.Should().Equal("acme", "globex");
        tenants.IsTruncated.Should().BeFalse();
    }

    /// <summary>
    /// Issue #215, live: the host that reported it. Documents and events are both conjoined, Marten creates a table on first
    /// use, documents were stored for two tenants and no event was ever appended, so <c>mt_streams</c> does not exist. One missing
    /// relation used to fail the whole union (42P01) and the failure was filed as "discovery is off".
    /// </summary>
    [PostgresFact]
    public async Task A_conjoined_event_store_that_never_appended_does_not_hide_the_tenants_of_the_documents()
    {
        await using DocumentStore store = CreateConjoinedStore();

        await WriteAsync(store, "acme", "INV-1");
        await WriteAsync(store, "globex", "INV-2");

        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
        (await TableExistsAsync("mt_streams")).Should().BeFalse("the premise: no event was ever appended");

        TenantList tenants = await CreateDiscovery().DiscoverAsync("default", store, database, [database], Token);

        tenants.Source.Should().Be(TenantListSource.Queried);
        tenants.Ids.Should().Equal("acme", "globex");
        tenants.IsTruncated.Should().BeFalse();
    }

    /// <summary>
    /// #215, outcome (b): a conjoined store where nothing was ever stored has no tenanted table at all. That is "no tenant yet": an empty list of source
    /// <c>Queried</c>, not cut, and it refuses every typed tenant - the check is fail-closed whether the tables are missing or empty.
    /// </summary>
    [PostgresFact]
    public async Task A_conjoined_store_where_nothing_was_ever_stored_lists_no_tenant_yet_and_refuses_every_typed_one()
    {
        await using DocumentStore store = CreateConjoinedStore();
        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();
        (await TableExistsAsync("mt_streams")).Should().BeFalse("the premise");

        TenantList tenants = await CreateDiscovery().DiscoverAsync("default", store, database, [database], Token);

        tenants.Source.Should().Be(TenantListSource.Queried);
        tenants.Ids.Should().BeEmpty();
        tenants.IsTruncated.Should().BeFalse();
        TenantList.IsAcceptable(tenants, "acme").Should().BeFalse("no tenant yet is not 'any tenant'");
    }

    private sealed class D01 { public Guid Id { get; set; } }

    private sealed class D02 { public Guid Id { get; set; } }

    private sealed class D03 { public Guid Id { get; set; } }

    private sealed class D04 { public Guid Id { get; set; } }

    private sealed class D05 { public Guid Id { get; set; } }

    private sealed class D06 { public Guid Id { get; set; } }

    private sealed class D07 { public Guid Id { get; set; } }

    private sealed class D08 { public Guid Id { get; set; } }

    private sealed class D09 { public Guid Id { get; set; } }

    private sealed class D10 { public Guid Id { get; set; } }

    private sealed class D11 { public Guid Id { get; set; } }

    private sealed class D12 { public Guid Id { get; set; } }

    private sealed class D13 { public Guid Id { get; set; } }

    private sealed class D14 { public Guid Id { get; set; } }

    private sealed class D15 { public Guid Id { get; set; } }

    private sealed class D16 { public Guid Id { get; set; } }

    private sealed class D17 { public Guid Id { get; set; } }

    private sealed class D18 { public Guid Id { get; set; } }

    private static readonly Type[] ManyTypes =
    [
        typeof(D01), typeof(D02), typeof(D03), typeof(D04), typeof(D05), typeof(D06), typeof(D07), typeof(D08), typeof(D09),
        typeof(D10), typeof(D11), typeof(D12), typeof(D13), typeof(D14), typeof(D15), typeof(D16), typeof(D17), typeof(D18),
    ];

    /// <summary>
    /// #215, decision 2: the cap is taken after the filter. More tables exist than the studio reads (16), so the list is marked truncated and a tenant whose rows are only in a table past the
    /// cap can still be typed, instead of being refused as "not a tenant".
    /// </summary>
    [PostgresFact]
    public async Task More_tenanted_tables_than_are_read_give_a_truncated_list_so_that_a_tenant_past_the_cap_can_be_typed()
    {
        await using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(Fixture.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = Schema;

            options.Schema.For<D01>().MultiTenanted();
            options.Schema.For<D02>().MultiTenanted();
            options.Schema.For<D03>().MultiTenanted();
            options.Schema.For<D04>().MultiTenanted();
            options.Schema.For<D05>().MultiTenanted();
            options.Schema.For<D06>().MultiTenanted();
            options.Schema.For<D07>().MultiTenanted();
            options.Schema.For<D08>().MultiTenanted();
            options.Schema.For<D09>().MultiTenanted();
            options.Schema.For<D10>().MultiTenanted();
            options.Schema.For<D11>().MultiTenanted();
            options.Schema.For<D12>().MultiTenanted();
            options.Schema.For<D13>().MultiTenanted();
            options.Schema.For<D14>().MultiTenanted();
            options.Schema.For<D15>().MultiTenanted();
            options.Schema.For<D16>().MultiTenanted();
            options.Schema.For<D17>().MultiTenanted();
            options.Schema.For<D18>().MultiTenanted();
        });

        // One tenant per type, each written through a session of that tenant: every one of the eighteen tables exists.
        for (int index = 0; index < ManyTypes.Length; index++)
        {
            await using IDocumentSession session = store.LightweightSession("t" + (index + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture));
            session.Store(Activator.CreateInstance(ManyTypes[index])!);
            await session.SaveChangesAsync(Token);
        }

        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();

        TenantList tenants = await CreateDiscovery().DiscoverAsync("default", store, database, [database], Token);

        tenants.Source.Should().Be(TenantListSource.Queried);
        tenants.IsTruncated.Should().BeTrue("eighteen tables exist and the studio reads sixteen");
        tenants.Ids.Should().HaveCount(16, "one tenant per table read");

        // Marten's own order of its types decides which two tables are past the cap; the one tenant it left out is one the list does not name, and can still be typed.
        string left = Enumerable.Range(1, ManyTypes.Length).Select(static x => "t" + x.ToString("00", System.Globalization.CultureInfo.InvariantCulture)).Except(tenants.Ids).First();
        tenants.Ids.Should().NotContain(left);
        TenantList.IsAcceptable(tenants, left).Should().BeTrue("a tenant whose rows are past the cap can still be typed");
    }

    /// <summary>
    /// #215, decision 2: filter, <em>then</em> cap. The candidates are <c>mt_streams</c> (which does not exist: no event was ever appended) and seventeen conjoined document types, all of whose tables exist.
    /// Filtering first leaves seventeen tables, reads the first sixteen and marks the list truncated: sixteen tenants. Capping first would take the first sixteen candidates, <c>mt_streams</c> and fifteen
    /// document tables, and the list would hold fifteen tenants and no sign that a table was left out.
    /// </summary>
    [PostgresFact]
    public async Task The_cap_is_taken_after_the_tables_that_do_not_exist_are_dropped_not_before()
    {
        await using DocumentStore store = DocumentStore.For(options =>
        {
            options.Connection(Fixture.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = Schema;
            options.Events.TenancyStyle = TenancyStyle.Conjoined;

            options.Schema.For<D01>().MultiTenanted();
            options.Schema.For<D02>().MultiTenanted();
            options.Schema.For<D03>().MultiTenanted();
            options.Schema.For<D04>().MultiTenanted();
            options.Schema.For<D05>().MultiTenanted();
            options.Schema.For<D06>().MultiTenanted();
            options.Schema.For<D07>().MultiTenanted();
            options.Schema.For<D08>().MultiTenanted();
            options.Schema.For<D09>().MultiTenanted();
            options.Schema.For<D10>().MultiTenanted();
            options.Schema.For<D11>().MultiTenanted();
            options.Schema.For<D12>().MultiTenanted();
            options.Schema.For<D13>().MultiTenanted();
            options.Schema.For<D14>().MultiTenanted();
            options.Schema.For<D15>().MultiTenanted();
            options.Schema.For<D16>().MultiTenanted();
            options.Schema.For<D17>().MultiTenanted();
        });

        for (int index = 0; index < 17; index++)
        {
            await using IDocumentSession session = store.LightweightSession("t" + (index + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture));
            session.Store(Activator.CreateInstance(ManyTypes[index])!);
            await session.SaveChangesAsync(Token);
        }

        (await TableExistsAsync("mt_streams")).Should().BeFalse("the premise: the first candidate does not exist");

        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();

        TenantList tenants = await CreateDiscovery().DiscoverAsync("default", store, database, [database], Token);

        tenants.Source.Should().Be(TenantListSource.Queried);
        tenants.Ids.Should().HaveCount(16, "seventeen tables exist and sixteen are read; cap-then-filter would have read fifteen");
        tenants.IsTruncated.Should().BeTrue("a seventeenth table exists that was not read; cap-then-filter would not know it");
    }

    /// <summary>
    /// #215, the overview over a list that is cut and empty: seventeen conjoined tables exist and hold no row, so the sixteen that are read find no tenant while a seventeenth is left unread. That is
    /// not "no tenant yet" - a tenant could be in the table not read - so the overview says the list is cut and never "nothing yet". (<c>TenantDiscovery</c> is sealed and reads a database, so this is
    /// a live case rather than a unit case.)
    /// </summary>
    [PostgresFact]
    public async Task A_cut_list_that_found_no_tenant_is_cut_and_never_no_tenant_yet()
    {
        void Configure(StoreOptions options)
        {
            options.Connection(Fixture.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = Schema;

            options.Schema.For<D01>().MultiTenanted();
            options.Schema.For<D02>().MultiTenanted();
            options.Schema.For<D03>().MultiTenanted();
            options.Schema.For<D04>().MultiTenanted();
            options.Schema.For<D05>().MultiTenanted();
            options.Schema.For<D06>().MultiTenanted();
            options.Schema.For<D07>().MultiTenanted();
            options.Schema.For<D08>().MultiTenanted();
            options.Schema.For<D09>().MultiTenanted();
            options.Schema.For<D10>().MultiTenanted();
            options.Schema.For<D11>().MultiTenanted();
            options.Schema.For<D12>().MultiTenanted();
            options.Schema.For<D13>().MultiTenanted();
            options.Schema.For<D14>().MultiTenanted();
            options.Schema.For<D15>().MultiTenanted();
            options.Schema.For<D16>().MultiTenanted();
            options.Schema.For<D17>().MultiTenanted();
        }

        await using (DocumentStore seed = DocumentStore.For(Configure))
        {
            await seed.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        }

        await using Tenancy.TenancyStudio studio = Tenancy.TenancyStudio.Start(Configure);
        await using AsyncServiceScope circuit = studio.Services.CreateAsyncScope();

        DataStudio.StoreKit.Services.Tenants.TenantOverview overview = await circuit.ServiceProvider
            .GetRequiredService<DataStudio.StoreKit.Services.Tenants.ITenantOverviewService>()
            .GetAsync(new StudioScope("default", string.Empty, null), new DataStudio.StoreKit.Services.Tenants.TenantOverviewRequest(), Token);

        overview.Rows.Should().BeEmpty();
        overview.ListTruncated.Should().BeTrue("a seventeenth table exists that was not read");
        overview.ListNothingYet.Should().BeFalse("the unread table may hold a tenant");
        overview.ListFailed.Should().BeFalse();
    }

    /// <summary>
    /// #215, outcome (d): the union itself fails - here a table of the store's own name exists without the <c>tenant_id</c> column a conjoined type needs (42703) - and the failure is its own
    /// state, one Warning with event 9219, and a list that accepts no tenant.
    /// </summary>
    [PostgresFact]
    public async Task A_union_that_fails_is_Failed_with_one_warning_9219_and_no_tenant_acceptable()
    {
        // The table of TenantedInvoice made by a store that does not keep it per tenant: it exists, and has no tenant_id.
        await using (DocumentStore single = DocumentStore.For(options =>
        {
            options.Connection(Fixture.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Schema.For<TenantedInvoice>();
        }))
        {
            await using IDocumentSession session = single.LightweightSession();
            session.Store(new TenantedInvoice { Id = Guid.NewGuid(), Number = "INV-1" });
            await session.SaveChangesAsync(Token);
        }

        await using DocumentStore store = CreateStore();
        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();

        Logging.LogCapture logs = new();
        using ILoggerFactory factory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddProvider(logs);
        });
        TenantDiscovery discovery = new(Options.Create(new MartenOptions()), factory.CreateLogger<TenantDiscovery>(), null, new StudioLogThrottle());

        TenantList first = await discovery.DiscoverAsync("default", store, database, [database], Token);
        TenantList second = await discovery.DiscoverAsync("default", store, database, [database], Token);

        first.Should().BeSameAs(TenantList.Failed);
        second.Should().BeSameAs(first, "a failure is cached like an answer");
        TenantList.IsAcceptable(first, "acme").Should().BeFalse();
        logs.Lines.Where(static x => x.EventId.Id == 9219).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    private async Task<bool> TableExistsAsync(string table)
    {
        await using Npgsql.NpgsqlConnection connection = await OpenAsync();
        object? found = await ScalarAsync(connection, $"select to_regclass('{Schema}.{table}') is not null");

        return found is true;
    }

    /// <summary>Conjoined documents and conjoined events, under the default <c>AutoCreate</c>: a table exists once it has been used.</summary>
    private DocumentStore CreateConjoinedStore()
    {
        return DocumentStore.For(options =>
        {
            options.Connection(Fixture.ConnectionString);
            options.DatabaseSchemaName = Schema;
            options.Events.DatabaseSchemaName = Schema;
            options.Events.TenancyStyle = TenancyStyle.Conjoined;
            options.Schema.For<TenantedInvoice>().MultiTenanted();
        });
    }

    /// <summary>
    /// The selector has to be relevant before it is filled, and that question is asked of the document
    /// types as well as of the event store.
    /// </summary>
    [PostgresFact]
    public async Task A_store_with_a_conjoined_document_type_has_a_tenant_scope()
    {
        await using DocumentStore store = CreateStore();

        // Touch the database so the store is built the way a page would have built it.
        await WriteAsync(store, "acme", "INV-1");

        CreateDiscovery().IsTenantScopeRelevant(store).Should().BeTrue();
    }

    /// <summary>
    /// A document type the host hid is hidden in the data layer too, not only in navigation — so its
    /// tenants are not discovered on its behalf either.
    /// </summary>
    [PostgresFact]
    public async Task A_hidden_document_types_tenants_are_not_discovered()
    {
        await using DocumentStore store = CreateStore();

        await WriteAsync(store, "acme", "INV-1");

        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();

        TenantDiscovery discovery = CreateDiscovery(options =>
            options.IsDocumentTypeVisible = static type => type != typeof(TenantedInvoice));

        TenantList tenants = await discovery.DiscoverAsync("default", store, database, [database], Token);

        tenants.Source.Should().Be(TenantListSource.Unavailable, "nothing tenanted is left to read");
    }

    /// <summary>
    /// A host that named its tenants has answered, and nothing is queried — which is also the only tier
    /// that can list a tenant that has no rows yet.
    /// </summary>
    [PostgresFact]
    public async Task Configured_tenants_still_win_over_anything_discovered()
    {
        await using DocumentStore store = CreateStore();

        await WriteAsync(store, "acme", "INV-1");

        IMartenDatabase database = (await store.Storage.AllDatabases()).Single();

        TenantDiscovery discovery = CreateDiscoveryWithKnownTenants("alpha", "beta");

        TenantList tenants = await discovery.DiscoverAsync("default", store, database, [database], Token);

        tenants.Source.Should().Be(TenantListSource.Configured);
        tenants.Ids.Should().Equal("alpha", "beta");
    }

    private static TenantDiscovery CreateDiscoveryWithKnownTenants(params string[] tenantIds)
    {
        MartenOptions options = new();
        foreach (string tenantId in tenantIds)
        {
            options.KnownTenantIds.Add(tenantId);
        }

        return new TenantDiscovery(Options.Create(options), NullLogger<TenantDiscovery>.Instance);
    }
}
