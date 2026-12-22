using System.Security.Claims;
using System.Text.Json;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Marten.Integration.Tests.Database;
using DataStudio.Marten.Services.Schema;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Services;
using JasperFx;
using Marten;
using Marten.Schema;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Schema;

/// <summary>
/// DB-7-fix against a real Postgres, over a store whose documents Marten partitions per tenant
/// (<c>PartitionMultiTenantedDocumentsUsingMartenManagement</c>) with three tenants in it - the shape in which
/// the DDL tab printed every tenant's name, one <c>CREATE TABLE … partition of … for values in ('tenant')</c>
/// per tenant, to a visitor the store policy let see one.
/// </summary>
/// <remarks>
/// <para>
/// Items 1, 2, 4 and 5 of the packet: the check, the preview and the script need the store policy for the
/// database as a whole and - while a document type is hidden - the database browser's gate; the partition count of a Marten table and the row
/// figures of <c>mt_tenant_partitions</c> are withheld while the gate is shut; and the sentence names the
/// policy that actually refused.
/// </para>
/// <para>
/// One store per test, in a schema of the test's own. Every call goes through the studio's own services, so
/// the gate is exercised rather than bypassed.
/// </para>
/// </remarks>
public class SchemaScriptGateLiveTests(PostgresFixture fixture)
{
    private const string StorePolicy = "gate-store";

    private const string WritePolicy = "gate-write";

    private static readonly string[] Tenants = ["acme", "globex", "initech"];

    private static readonly StudioScope WholeDatabase = new("default", string.Empty, null);

    private static readonly StudioScope AcmeOnly = new("default", string.Empty, "acme");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------------------------------------
    // (a) The store policy for the database as a whole
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The measured leak: a visitor the store policy lets see one tenant is refused the script, the check and
    /// the preview.
    /// </summary>
    [PostgresFact]
    public async Task A_visitor_the_store_policy_restricts_to_one_tenant_is_refused_every_script()
    {
        var policy = new ResourcePolicy(static resource => resource.TenantId == "acme");

        await using Host host = await StartAsync("db7f_tenant", hideSecret: false, policy, static options =>
        {
            options.Capabilities = MartenCapabilities.All();
            options.StoreAuthorizationPolicy = StorePolicy;
            options.WriteAuthorizationPolicy = WritePolicy;
        });

        DdlScript ddl = await host.SchemaAsync(x => x.DdlAsync(AcmeOnly, Token));
        ddl.Withheld!.Kind.Should().Be(DatabaseRefusal.StorePolicy);
        ddl.Withheld.Reason.Should().Contain("spans every tenant").And.Contain("MartenOptions.StoreAuthorizationPolicy");
        ddl.Text.Should().BeEmpty();

        SchemaCheck check = await host.SchemaAsync(x => x.CheckAsync(AcmeOnly, Token));
        check.Status.Should().Be(SchemaCheckStatus.Withheld);
        check.Withheld!.Kind.Should().Be(DatabaseRefusal.StorePolicy);

        MigrationPreview preview = await host.SchemaAsync(x => x.PreviewAsync(AcmeOnly, Token));
        preview.Withheld!.Kind.Should().Be(DatabaseRefusal.StorePolicy);
        preview.HasSql.Should().BeFalse();

        foreach (object refused in new object[] { ddl, check, preview })
        {
            string json = JsonSerializer.Serialize(refused);
            json.Should().NotContain("globex").And.NotContain("initech", "a refusal carries nothing of the script");
        }

        // Audited, against the database as a whole - the question that was refused.
        IReadOnlyList<StudioActionLogEntry> ring = host.Audit.GetLatest();
        ring.Should().Contain(static x => x.Action == "Generate schema script" && x.Outcome == StudioActionOutcome.Refused && x.DatabaseScope()!.TenantId == null);
        ring.Should().Contain(static x => x.Action == "Check schema" && x.Outcome == StudioActionOutcome.Refused);
        ring.Should().Contain(static x => x.Action == "Preview schema migration" && x.Outcome == StudioActionOutcome.Refused);

        policy.Calls.Should().Contain(static x => x.Policy == StorePolicy && x.Resource.TenantId == null,
            "the store policy is asked about the database with no tenant");
    }

    /// <summary>No policy and no hidden type: every visitor sees what they always saw, every tenant's partition included.</summary>
    [PostgresFact]
    public async Task With_no_policy_and_no_hidden_type_the_script_is_shown_as_before()
    {
        await using Host host = await StartAsync("db7f_open", hideSecret: false);

        DdlScript ddl = await host.SchemaAsync(x => x.DdlAsync(AcmeOnly, Token));

        ddl.Withheld.Should().BeNull();
        ddl.Reason.Should().BeNull();
        foreach (string tenant in Tenants)
        {
            ddl.Text.Should().Contain("for values in ('" + tenant + "')", "Marten writes each tenant's partition into the script");
        }

        ddl.Text.Should().Contain("mt_doc_gatesecret");

        SchemaCheck check = await host.SchemaAsync(x => x.CheckAsync(WholeDatabase, Token));
        check.Status.Should().NotBe(SchemaCheckStatus.Withheld);
        check.Status.Should().NotBe(SchemaCheckStatus.Unavailable, check.Reason);

        MigrationPreview preview = await host.SchemaAsync(x => x.PreviewAsync(WholeDatabase, Token));
        preview.Withheld.Should().BeNull();
    }

    // ------------------------------------------------------------------------------------------------
    // (b) A hidden document type: the database browser's gate as well
    // ------------------------------------------------------------------------------------------------

    [PostgresFact]
    public async Task With_a_hidden_type_and_the_capability_off_every_script_is_refused_naming_BrowseDatabase()
    {
        await using Host host = await StartAsync("db7f_hid_off", hideSecret: true);

        DdlScript ddl = await host.SchemaAsync(x => x.DdlAsync(WholeDatabase, Token));
        SchemaCheck check = await host.SchemaAsync(x => x.CheckAsync(WholeDatabase, Token));
        MigrationPreview preview = await host.SchemaAsync(x => x.PreviewAsync(WholeDatabase, Token));

        foreach (SchemaScriptRefusal? refusal in new[] { ddl.Withheld, check.Withheld, preview.Withheld })
        {
            refusal!.Kind.Should().Be(DatabaseRefusal.CapabilityOff);
            refusal.Reason.Should().Contain("MartenOptions.Capabilities.BrowseDatabase")
                .And.Contain("document types the host hides");
        }

        JsonSerializer.Serialize(new object[] { ddl, check, preview }).Should().NotContain("gatesecret");

        host.Audit.GetLatest().Should().Contain(static x =>
            x.Action == "Generate schema script" && x.Outcome == StudioActionOutcome.Refused && x.Capability == nameof(StudioCapability.BrowseDatabase));
    }

    /// <summary>
    /// The capability on and the write policy refusing <c>BrowseDatabase</c>: refused, naming the write policy.
    /// </summary>
    [PostgresFact]
    public async Task With_a_hidden_type_the_capability_on_and_the_write_policy_refusing_it_every_script_is_refused()
    {
        var policy = new ResourcePolicy(static resource => resource.Capability != nameof(StudioCapability.BrowseDatabase));

        await using Host host = await StartAsync("db7f_hid_wp", hideSecret: true, policy, static options =>
        {
            options.Capabilities = MartenCapabilities.All();
            options.StoreAuthorizationPolicy = StorePolicy;
            options.WriteAuthorizationPolicy = WritePolicy;
        });

        DdlScript ddl = await host.SchemaAsync(x => x.DdlAsync(WholeDatabase, Token));
        ddl.Withheld!.Kind.Should().Be(DatabaseRefusal.WritePolicy);
        ddl.Withheld.Reason.Should().Contain("MartenOptions.WriteAuthorizationPolicy").And.Contain("BrowseDatabase");

        (await host.SchemaAsync(x => x.PreviewAsync(WholeDatabase, Token))).Withheld!.Kind.Should().Be(DatabaseRefusal.WritePolicy);
        (await host.SchemaAsync(x => x.CheckAsync(WholeDatabase, Token))).Withheld!.Kind.Should().Be(DatabaseRefusal.WritePolicy);

        policy.Calls.Where(static x => x.Resource.Capability == nameof(StudioCapability.BrowseDatabase))
            .Should().NotBeEmpty().And.OnlyContain(static x => x.Resource.TenantId == null);
    }

    [PostgresFact]
    public async Task With_a_hidden_type_a_visitor_past_the_gate_reads_the_whole_script()
    {
        await using Host host = await StartAsync("db7f_hid_open", hideSecret: true, configure: static options =>
            options.Capabilities = MartenCapabilities.All());

        DdlScript ddl = await host.SchemaAsync(x => x.DdlAsync(WholeDatabase, Token));

        ddl.Withheld.Should().BeNull();
        ddl.Text.Should().Contain("mt_doc_gatesecret", "past the gate the hidden type's table is part of what Marten would run");
        ddl.Text.Should().Contain("for values in ('acme')");

        (await host.SchemaAsync(x => x.PreviewAsync(WholeDatabase, Token))).Withheld.Should().BeNull();
        (await host.SchemaAsync(x => x.CheckAsync(WholeDatabase, Token))).Withheld.Should().BeNull();
    }

    // ------------------------------------------------------------------------------------------------
    // F9 on Marten's own per-tenant partitions, and the tenancy table
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// F9 closed on a Marten table, not only a host's: the tenant-partitioned document table says it is
    /// partitioned and not how many times, and <c>mt_tenant_partitions</c> - a row per tenant - shows no row
    /// figure at all. No partition's name is anywhere in the answer.
    /// </summary>
    [PostgresFact]
    public async Task While_the_gate_is_shut_a_Marten_tables_partition_count_and_the_tenancy_tables_rows_are_withheld()
    {
        await using Host host = await StartAsync("db7f_f9_shut", hideSecret: false);

        SchemaTables tables = await host.SchemaAsync(x => x.TablesAsync(WholeDatabase, Token));
        tables.Reason.Should().BeNull();

        TableStats invoices = tables.Tables.Single(static x => x.Table == "mt_doc_gateinvoice");
        invoices.IsPartitioned.Should().BeTrue();
        invoices.PartitionCount.Should().BeNull("a per-tenant partition count is the number of tenants");

        TableStats registry = tables.Tables.Single(static x => x.Table == "mt_tenant_partitions");
        registry.FiguresWithheld.Should().BeTrue();
        registry.EstimatedRows.Should().Be(-1);
        registry.LiveRows.Should().BeNull();
        registry.DeadRows.Should().BeNull();
        registry.SequentialScans.Should().BeNull();
        registry.IndexScans.Should().BeNull();

        tables.PartitionCountsWithheld.Should().Contain("MartenOptions.Capabilities.BrowseDatabase");

        string json = JsonSerializer.Serialize(tables);
        foreach (string tenant in Tenants)
        {
            json.Should().NotContain(tenant, "a partition is named after its tenant and is never listed");
        }
    }

    [PostgresFact]
    public async Task Past_the_gate_the_partition_count_and_the_tenancy_tables_rows_are_shown()
    {
        await using Host host = await StartAsync("db7f_f9_open", hideSecret: false, configure: static options =>
            options.Capabilities = MartenCapabilities.All());

        SchemaTables tables = await host.SchemaAsync(x => x.TablesAsync(WholeDatabase, Token));

        tables.PartitionCountsWithheld.Should().BeNull();
        tables.Tables.Single(static x => x.Table == "mt_doc_gateinvoice").PartitionCount.Should().Be(Tenants.Length);

        TableStats registry = tables.Tables.Single(static x => x.Table == "mt_tenant_partitions");
        registry.FiguresWithheld.Should().BeFalse();
        registry.EstimatedRows.Should().Be(Tenants.Length, "ANALYZE counted one row per tenant");

        // n_live_tup is whatever the statistics collector has been told so far: ANALYZE sets it, and the
        // inserting backend's own pending counts may be flushed after that and added on top (seen: 6 for 3).
        // That it is shown at all is the point here; its exact value is the collector's.
        registry.LiveRows.Should().NotBeNull().And.BeGreaterThanOrEqualTo(Tenants.Length);
    }

    /// <summary>
    /// The migration preview says how big the tables it changes are, and <c>mt_tenant_partitions</c> has a row per tenant: its row
    /// count needs the same gate there as on the Tables tab.
    /// </summary>
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_previewed_change_of_the_tenancy_table_shows_its_rows_only_past_the_gate(bool browse)
    {
        string schema = "db7f_impact_" + (browse ? "open" : "shut");
        await using Host host = await StartAsync(schema, hideSecret: false, configure: options => options.Capabilities.BrowseDatabase = browse);

        await using (NpgsqlConnection connection = await fixture.OpenAsync(Token))
        await using (NpgsqlCommand drift = new("alter table " + SqlIdentifier.Qualify(schema, "mt_tenant_partitions") + " add column stray int", connection))
        {
            await drift.ExecuteNonQueryAsync(Token);
        }

        MigrationPreview preview = await host.SchemaAsync(x => x.PreviewAsync(WholeDatabase, Token));

        preview.Withheld.Should().BeNull();
        preview.Impact.Notice.Should().BeNull();
        TableFootprint registry = preview.Impact.Tables.Single(static x => x.Display.EndsWith(".mt_tenant_partitions", StringComparison.Ordinal)).Footprint!;

        registry.RowsWithheld.Should().Be(!browse);
        registry.EstimatedRows.Should().Be(browse ? Tenants.Length : -1);
        registry.TotalBytes.Should().BePositive("its size says nothing of how many tenants there are, and the Tables tab shows it too");
    }

    /// <summary>
    /// Item 5: the sentence names the policy that refused - capability on, the store policy refusing the
    /// database as a whole to a visitor it lets see one tenant, and then the write policy refusing
    /// <c>BrowseDatabase</c> to one the store policy lets see everything.
    /// </summary>
    [PostgresFact]
    public async Task The_withheld_sentence_names_the_store_policy_or_the_write_policy_whichever_refused()
    {
        var storeRefuses = new ResourcePolicy(static resource => resource.TenantId == "acme");

        await using (Host host = await StartAsync("db7f_names_sp", hideSecret: false, storeRefuses, static options =>
        {
            options.Capabilities = MartenCapabilities.All();
            options.StoreAuthorizationPolicy = StorePolicy;
            options.WriteAuthorizationPolicy = WritePolicy;
        }))
        {
            SchemaTables tables = await host.SchemaAsync(x => x.TablesAsync(AcmeOnly, Token));

            tables.Reason.Should().BeNull();
            tables.PartitionCountsWithheld.Should().Contain("The store policy (MartenOptions.StoreAuthorizationPolicy)")
                .And.NotContain("WriteAuthorizationPolicy");
            tables.Tables.Single(static x => x.Table == "mt_doc_gateinvoice").PartitionCount.Should().BeNull();
        }

        var writeRefuses = new ResourcePolicy(static resource => resource.Capability != nameof(StudioCapability.BrowseDatabase));

        await using (Host host = await StartAsync("db7f_names_wp", hideSecret: false, writeRefuses, static options =>
        {
            options.Capabilities = MartenCapabilities.All();
            options.StoreAuthorizationPolicy = StorePolicy;
            options.WriteAuthorizationPolicy = WritePolicy;
        }))
        {
            SchemaTables tables = await host.SchemaAsync(x => x.TablesAsync(WholeDatabase, Token));

            tables.PartitionCountsWithheld.Should().Contain("The write policy (MartenOptions.WriteAuthorizationPolicy");
            tables.Tables.Single(static x => x.Table == "mt_tenant_partitions").FiguresWithheld.Should().BeTrue();
        }
    }

    // ------------------------------------------------------------------------------------------------
    // The store
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// A store with every document partitioned per tenant by Marten, three tenants with a document each, and
    /// everything analysed - built, applied and filled by Marten, then handed to a studio.
    /// </summary>
    private async Task<Host> StartAsync(
        string schema,
        bool hideSecret,
        IAuthorizationService? authorization = null,
        Action<MartenOptions>? configure = null)
    {
        await fixture.CreateSchemaAsync(schema, Token);

        var services = new ServiceCollection();

        services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider, SignedInProvider>();

        services.AddMarten(options =>
        {
            options.Connection(fixture.ConnectionString);
            options.DatabaseSchemaName = schema;
            options.AutoCreateSchemaObjects = AutoCreate.None;

            options.Policies.AllDocumentsAreMultiTenanted();
            options.Policies.PartitionMultiTenantedDocumentsUsingMartenManagement(schema);

            options.Schema.For<GateInvoice>().Index(static x => x.Name);
            options.Schema.For<GateSecret>();
        });

        services.AddDataStudio().AddMarten(options =>
        {
            foreach (string tenant in Tenants)
            {
                options.KnownTenantIds.Add(tenant);
            }

            if (hideSecret)
            {
                options.IsDocumentTypeVisible = static type => type != typeof(GateSecret);
            }

            configure?.Invoke(options);
        });

        if (authorization is not null)
        {
            services.AddSingleton(authorization);
        }

        ServiceProvider provider = services.BuildServiceProvider();
        var host = new Host(provider);

        try
        {
            IDocumentStore store = provider.GetRequiredService<IDocumentStore>();
            await store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
            await store.Advanced.AddMartenManagedTenantsAsync(Token, Tenants);

            foreach (string tenant in Tenants)
            {
                await using IDocumentSession session = store.LightweightSession(tenant);
                session.Store(new GateInvoice { Id = Guid.NewGuid(), Name = "n" });
                await session.SaveChangesAsync(Token);
            }

            // Only this test's own schema. A bare ANALYZE analyses every other class's tables in the shared
            // database, and several of them are about a table that has never been analysed - which a
            // parallel run then quietly turned into a test of the other branch (and a failure).
            await using NpgsqlConnection connection = await fixture.OpenAsync(Token);
            List<string> statements = [];
            await using (var list = new NpgsqlCommand(
                "select pg_catalog.format('analyze %I.%I', n.nspname, c.relname) from pg_catalog.pg_class c " +
                "join pg_catalog.pg_namespace n on n.oid = c.relnamespace " +
                "where n.nspname = @schema and c.relkind in ('r', 'p') and not c.relispartition",
                connection))
            {
                list.Parameters.AddWithValue("schema", schema);
                await using NpgsqlDataReader reader = await list.ExecuteReaderAsync(Token);
                while (await reader.ReadAsync(Token))
                {
                    statements.Add(reader.GetString(0));
                }
            }

            foreach (string statement in statements)
            {
                await using var analyze = new NpgsqlCommand(statement, connection);
                await analyze.ExecuteNonQueryAsync(Token);
            }

            return host;
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
    }

    /// <summary>One built studio.</summary>
    private sealed class Host(ServiceProvider provider) : IAsyncDisposable
    {
        public StudioActionLogService Audit => provider.GetRequiredService<StudioActionLogService>();

        public async Task<T> SchemaAsync<T>(Func<ISchemaDataService, Task<T>> action)
        {
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            return await action(scope.ServiceProvider.GetRequiredService<ISchemaDataService>());
        }

        public async ValueTask DisposeAsync() => await provider.DisposeAsync();
    }

    /// <summary>Somebody is signed in; who they are is not what these tests are about.</summary>
    private sealed class SignedInProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "integration")], "test"))));
    }
}

/// <summary>A document Marten partitions per tenant.</summary>
[DocumentAlias("gateinvoice")]
public class GateInvoice
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>The document type the host hides, in the tests that hide one.</summary>
[DocumentAlias("gatesecret")]
public class GateSecret
{
    public Guid Id { get; set; }
}
