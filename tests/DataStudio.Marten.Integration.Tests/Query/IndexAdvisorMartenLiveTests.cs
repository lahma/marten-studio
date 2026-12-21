using System.Globalization;
using System.Security.Claims;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Query;
using DataStudio.Postgres.Services.Statements;
using DataStudio.Services;
using JasperFx;
using Marten;
using Marten.Schema;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace DataStudio.Marten.Integration.Tests.Query;

/// <summary>
/// 1.2-INDEX-A's server for the Marten suite: <see cref="MartenHypopgServer" />'s recipe (the Debian <c>postgres:17.11</c> with
/// hypopg from PGDG's apt), with <c>pg_stat_statements</c> preloaded, because the advisor plans the statements the statement
/// checks read. Never reused.
/// </summary>
public sealed class MartenAdvisorServer : IAsyncLifetime
{
    private PostgreSqlContainer? container;

    public string? Unavailable { get; private set; }

    public void SkipIfUnavailable()
    {
        if (Unavailable is { } why)
        {
            Assert.Skip(why);
        }
    }

    public async ValueTask InitializeAsync()
    {
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!DockerAvailability.IsAvailable)
        {
            Unavailable = "Docker is not available: start it so that `docker info` succeeds.";
            return;
        }

        container = new PostgreSqlBuilder(MartenHypopgServer.Image)
            .WithReuse(false)
            .WithName("ms-marten-advisor-" + Guid.NewGuid().ToString("N")[..8])
            .WithLabel("ms-purpose", "hypopg")
            .WithCommand("-c", "shared_preload_libraries=pg_stat_statements")
            .Build();

        try
        {
            await container.StartAsync();
        }
        catch (Exception exception) when (!DockerAvailability.OnContinuousIntegration)
        {
            await container.DisposeAsync();
            container = null;
            Unavailable = "The hypopg server could not start " + MartenHypopgServer.Image + " here (" + exception.GetType().Name + ").";
            return;
        }

        var installed = await container.ExecAsync(["bash", "-c", MartenHypopgServer.Install]);

        if (installed.ExitCode != 0)
        {
            string why = "hypopg could not be installed (`" + MartenHypopgServer.Install + "` exited " + Convert.ToString(installed.ExitCode, CultureInfo.InvariantCulture) + ").";

            if (DockerAvailability.OnContinuousIntegration)
            {
                throw new InvalidOperationException(why + " On CI this is a failure, not a skip.");
            }

            Unavailable = why + " It needs the network for apt.postgresql.org.";
        }
    }

    /// <summary>A database of the test's own with hypopg and <c>pg_stat_statements</c>, both installed by the superuser.</summary>
    public async Task<string> CreateDatabaseAsync(string name)
    {
        string root = (container ?? throw new InvalidOperationException(Unavailable)).GetConnectionString();

        await using (NpgsqlConnection connection = new(new NpgsqlConnectionStringBuilder(root) { Pooling = false }.ConnectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using NpgsqlCommand create = new("drop database if exists " + name + " with (force)", connection);
            await create.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            await using NpgsqlCommand again = new("create database " + name, connection);
            await again.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        string connectionString = new NpgsqlConnectionStringBuilder(root) { Database = name }.ConnectionString;

        await using (NpgsqlConnection connection = new(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using NpgsqlCommand extension = new("create extension hypopg; create extension pg_stat_statements", connection);
            await extension.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return connectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }
}

/// <summary>A document with a text member, a number and a collection: the shapes PL-4 judges.</summary>
public sealed class AdviceLiveDoc
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public int Number { get; set; }

    public List<string> Tags { get; set; } = [];
}

/// <summary>
/// 1.2-INDEX-A against a real Marten store and hypopg: a document type queried through Marten LINQ on a duplicated field is a statement
/// the advisor plans, and its recommendation is the <c>StoreOptions</c> line that declares the index - never SQL for an
/// <c>mt_doc_</c> table - with the index used by the plan under it. (Marten 9.57 writes a JSON member's key as a parameter,
/// <c>data -&gt;&gt; $2 = $1</c>, so a statement on an undeclared JSON member names no member in <c>pg_stat_statements</c> and the
/// advisor can offer none for it.)
/// </summary>
public class IndexAdvisorMartenLiveTests(MartenAdvisorServer server, PostgresFixture fixture) : IClassFixture<MartenAdvisorServer>
{
    private const string Schema = "adv_marten";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly StudioScope Scope = new(MartenStoreRegistry.DefaultStoreKey, string.Empty, null);

    [PostgresFact]
    public async Task A_duplicated_fields_lost_index_is_recommended_as_the_schema_apply_the_store_already_declares_not_as_SQL()
    {
        server.SkipIfUnavailable();

        string connectionString = await server.CreateDatabaseAsync("adv_marten_linq");
        ServiceCollection services = new();

        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider, SignedIn>();
        services.AddMarten(options =>
        {
            options.Connection(connectionString);
            options.DatabaseSchemaName = Schema;
            options.AutoCreateSchemaObjects = AutoCreate.All;
            options.Schema.For<WhatIfPaint>().Duplicate(x => x.Color);
        });
        services.AddDataStudio().AddMarten(options =>
        {
            options.Capabilities = MartenCapabilities.All();
            options.QueryTimeout = TimeSpan.FromSeconds(30);
        });

        await using ServiceProvider provider = services.BuildServiceProvider();
        IDocumentStore store = provider.GetRequiredService<IDocumentStore>();

        await store.BulkInsertAsync(
            [.. Enumerable.Range(1, 20_000).Select(static i => new WhatIfPaint { Id = Guid.NewGuid(), Color = "colour" + (i % 100).ToString(CultureInfo.InvariantCulture), Litres = i % 50 })],
            cancellation: Token);

        await using (NpgsqlConnection connection = new(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString))
        {
            await connection.OpenAsync(Token);
            // Duplicate() gives the table a column and an index on it; somebody dropped the index by hand, as the advisor's
            // "a duplicated field that has lost its own" has it.
            await using NpgsqlCommand analyze = new(
                "drop index " + Schema + ".mt_doc_whatifpaint_idx_color; analyze " + Schema + ".mt_doc_whatifpaint", connection);
            await analyze.ExecuteNonQueryAsync(Token);
        }

        for (int i = 0; i < 30; i++)
        {
            await using IQuerySession session = store.QuerySession();
            string color = "colour" + (i % 5).ToString(CultureInfo.InvariantCulture);
            (await session.Query<WhatIfPaint>().Where(x => x.Color == color).ToListAsync(Token)).Should().NotBeEmpty();
        }

        await using AsyncServiceScope circuit = provider.CreateAsyncScope();
        IndexAdviceView view = await circuit.ServiceProvider.GetRequiredService<IStatementsService>().AdviseIndexesAsync(Scope, new IndexAdviceRequest(), Token);

        view.Reason.Should().BeNull();
        view.Unavailable.Should().BeNull();
        IndexAdviceItem item = view.Recommended.Should().ContainSingle().Subject;
        item.Index.Origin.Should().Be(DataStudio.Postgres.Services.Query.HypotheticalIndexOrigin.Marten);
        item.Statements.Should().Contain(static x => x.Used && x.After < x.Before);
        item.Remedy.Should().BeNull("the store already declares the index: no line is the remedy, and never SQL for an mt_doc_ table");
        item.RemedyNote.Should().Be(DataStudio.Marten.Internal.Sql.MartenIndexDdl.AlreadyDeclaredNote);

        provider.GetRequiredService<StudioActionLogService>().GetLatest()
            .Should().ContainSingle(static x => x.Action == StatementsService.IndexAdviceAction && x.Outcome == StudioActionOutcome.Succeeded);
    }

    // ------------------------------------------------------------------------------------------------
    // PL-4: an index serves a statement only on the expression the statement compares. Each of these runs the statement a
    // studio surface really issues against a real server, and asks the surface's own advisor what it says of it.
    // ------------------------------------------------------------------------------------------------

    private const int Documents = 150_000;

    private async Task<ServiceProvider> HostAsync(string schema, Action<StoreOptions> configure, bool linq = false)
    {
        await fixture.CreateSchemaAsync(schema, Token);

        ServiceCollection services = new();

        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider, SignedIn>();
        services.AddMarten(options =>
        {
            options.Connection(fixture.ConnectionString);
            options.DatabaseSchemaName = schema;
            options.AutoCreateSchemaObjects = AutoCreate.All;
            configure(options);
        });
        services.AddDataStudio().AddMarten(options =>
        {
            options.Capabilities.RunLinqQueries = linq;
            options.QueryTimeout = TimeSpan.FromSeconds(30);
        });

        ServiceProvider provider = services.BuildServiceProvider();

        await provider.GetRequiredService<IDocumentStore>().BulkInsertAsync(
            [.. Enumerable.Range(0, Documents).Select(static i => new AdviceLiveDoc
            {
                Id = Guid.NewGuid(),
                Name = "n" + i.ToString(CultureInfo.InvariantCulture),
                Email = "e" + i.ToString(CultureInfo.InvariantCulture) + "@x",
                Number = i,
                Tags = ["t" + (i % 100).ToString(CultureInfo.InvariantCulture)],
            })],
            cancellation: Token);

        await using NpgsqlConnection connection = await fixture.OpenAsync(Token);
        await using NpgsqlCommand analyze = new("analyze " + schema + ".mt_doc_" + nameof(AdviceLiveDoc).ToLowerInvariant(), connection);
        await analyze.ExecuteNonQueryAsync(Token);

        return provider;
    }

    private static string TableOf(string schema) => schema + ".mt_doc_" + nameof(AdviceLiveDoc).ToLowerInvariant();

    private async Task<string> ExplainAsync(NpgsqlCommand command)
    {
        await using NpgsqlConnection connection = await fixture.OpenAsync(Token);

        command.Connection = connection;
        command.CommandText = "explain " + command.CommandText;

        List<string> lines = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        while (await reader.ReadAsync(Token))
        {
            lines.Add(reader.GetString(0));
        }

        return string.Join('\n', lines);
    }

    private async Task<IReadOnlyList<StoreIndex>> IndexesAsync(string schema)
    {
        await using NpgsqlConnection connection = await fixture.OpenAsync(Token);
        await using NpgsqlCommand command = new("select indexname, indexdef from pg_indexes where schemaname = @s and tablename = @t", connection);

        command.Parameters.AddWithValue("s", schema);
        command.Parameters.AddWithValue("t", "mt_doc_" + nameof(AdviceLiveDoc).ToLowerInvariant());

        List<StoreIndex> indexes = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        while (await reader.ReadAsync(Token))
        {
            indexes.Add(new StoreIndex(reader.GetString(0), reader.GetString(1)));
        }

        return indexes;
    }

    [PostgresFact]
    public async Task The_Documents_search_compares_a_JSON_member_as_a_path_which_a_computed_index_does_not_serve()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        const string schema = "adv_pl4_search";

        await using ServiceProvider provider = await HostAsync(schema, static o => o.Schema.For<AdviceLiveDoc>().Index(x => x.Email));

        IDocumentStore store = provider.GetRequiredService<IDocumentStore>();
        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(store.Options.FindOrResolveDocumentType(typeof(AdviceLiveDoc)));
        DocumentPredicate predicate = new DocumentPredicate.FieldCompare(["Email"], ComparisonOperator.Equal, new SearchValue.Text("e5@x"));
        DocumentListQuery query = new() { Predicates = [predicate], PageSize = 50 };

        // The index Marten declares for Index(x => x.Email) is on (data ->> 'Email'); the search compares (d.data #>> $path).
        (await IndexesAsync(schema)).Should().Contain(static x => x.Definition.Contains("(data ->> 'Email'", StringComparison.Ordinal));

        string declared = await ExplainAsync(DocumentQueryBuilder.BuildList(table, query));

        // A whole-table read: a Seq Scan, or the primary key's index in id order with the path as its Filter (the search orders by id and has a limit).
        declared.Should().Contain("Filter: ((data #>> '{Email}'", "the search compares the path, and reads every row to test it").And.NotContain("idx_email", "the declared index is on another expression of the member");

        IndexVerdict red = DataStudio.Marten.Services.Query.IndexAdvisor.Evaluate(table, await IndexesAsync(schema), predicate);

        red.Level.Should().Be(IndexVerdictLevel.Red);
        red.Reason.Should().Contain("does not serve: an index serves a filter on exactly the expression it starts with");
        red.Suggestion.Should().Contain(".Duplicate(x => x.Email)");

        // The expression the search does compare, made by hand: the scan uses it, and the verdict says so.
        await using (NpgsqlConnection connection = await fixture.OpenAsync(Token))
        {
            await using NpgsqlCommand create = new("create index ix_pl4_email_path on " + TableOf(schema) + " ((data #>> '{Email}')); analyze " + TableOf(schema), connection);
            await create.ExecuteNonQueryAsync(Token);
        }

        (await ExplainAsync(DocumentQueryBuilder.BuildList(table, query))).Should().Contain("ix_pl4_email_path");
        DataStudio.Marten.Services.Query.IndexAdvisor.Evaluate(table, await IndexesAsync(schema), predicate).Level.Should().Be(IndexVerdictLevel.Green);
    }

    /// <summary>
    /// REVIEW-PL-4 F1: Marten 10 leads a conjoined type's indexes with <c>tenant_id</c>, and the Documents search across all tenants adds no
    /// <c>tenant_id</c> test. Before Postgres 18's skip scan such a search cannot use the index, so its verdict is not green; with a tenant in
    /// scope it is.
    /// </summary>
    [PostgresFact]
    public async Task A_tenant_led_index_is_green_for_the_Documents_search_only_with_a_tenant_in_scope()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        const string schema = "adv_pl4_tenant";

        await using ServiceProvider provider = await HostAsync(schema, static o => o.Schema.For<AdviceLiveDoc>().MultiTenanted().Duplicate(x => x.Name));

        IDocumentStore store = provider.GetRequiredService<IDocumentStore>();
        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(store.Options.FindOrResolveDocumentType(typeof(AdviceLiveDoc)));
        DocumentPredicate predicate = new DocumentPredicate.FieldCompare(["Name"], ComparisonOperator.Equal, new SearchValue.Text("n5"));

        // What Marten 10 does for an index it leads with tenant_id (a computed index under StartIndexesByTenantId), on the duplicated column, made by hand.
        await using (NpgsqlConnection create = await fixture.OpenAsync(Token))
        {
            await using NpgsqlCommand ddl = new(
                "drop index " + schema + ".mt_doc_advicelivedoc_idx_name; create index ix_pl4_tenant_name on " + TableOf(schema) + " (tenant_id, name); analyze " + TableOf(schema), create);
            await ddl.ExecuteNonQueryAsync(Token);
        }

        IReadOnlyList<StoreIndex> indexes = await IndexesAsync(schema);

        indexes.Should().Contain(static x => x.Definition.Contains("(tenant_id, name)", StringComparison.Ordinal));

        DataStudio.Marten.Services.Query.IndexAdvisor.Evaluate(table, indexes, [predicate]).Worst.Should().NotBe(IndexVerdictLevel.Green, "no tenant is in scope");
        DataStudio.Marten.Services.Query.IndexAdvisor.Evaluate(table, indexes, [predicate], tenantInScope: true).Worst.Should().Be(IndexVerdictLevel.Green);

        // With the tenant the index is the plan's choice. Without it the planner may still walk the whole index on a small table, which is
        // why the verdict above is a rule about what the index is for, not a promise about this plan.
        string withTenant = await ExplainAsync(DocumentQueryBuilder.BuildList(table, new DocumentListQuery { Predicates = [predicate], PageSize = 50, TenantId = "*DEFAULT*" }));

        withTenant.Should().Contain("ix_pl4_tenant_name");
    }

    [PostgresFact]
    public async Task A_LIKE_prefix_mask_is_applied_without_a_rebuild_and_is_used_by_a_prefix()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        const string schema = "adv_pl4_mask";

        await using ServiceProvider provider = await HostAsync(schema, static o => o.Schema.For<AdviceLiveDoc>().Index(x => x.Name, i => i.Mask = "? text_pattern_ops"));

        IDocumentStore store = provider.GetRequiredService<IDocumentStore>();

        // Decision 13's gate: a schema apply that has nothing to do - the index the line declares is the index the database has.
        await store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        await store.Storage.Database.AssertDatabaseMatchesConfigurationAsync();

        Weasel.Core.SchemaMigration migration = await store.Storage.CreateMigrationAsync();

        migration.Difference.Should().Be(Weasel.Core.SchemaPatchDifference.None, "the text_pattern_ops line must not make Marten rebuild the index on every apply");

        IReadOnlyList<StoreIndex> indexes = await IndexesAsync(schema);

        indexes.Should().Contain(static x => x.Definition.Contains("text_pattern_ops", StringComparison.Ordinal));

        using NpgsqlCommand prefix = new("select d.data from " + TableOf(schema) + " as d where d.data ->> 'Name' like 'n12345%'");

        (await ExplainAsync(prefix)).Should().Contain("idx_name").And.NotContain("Seq Scan", "text_pattern_ops serves a LIKE prefix");
    }

    [PostgresFact]
    public async Task LINQ_mode_tells_a_ToLower_comparison_from_a_plain_one_by_the_index_it_needs()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        const string schema = "adv_pl4_linq";

        await using ServiceProvider provider = await HostAsync(schema, static o => o.Schema.For<AdviceLiveDoc>().Index(x => x.Name, i => i.Casing = ComputedIndex.Casings.Lower), linq: true);
        await using AsyncServiceScope circuit = provider.CreateAsyncScope();

        ILinqQueryService linq = circuit.ServiceProvider.GetRequiredService<ILinqQueryService>();
        LinqModeStatus status = await linq.DescribeAsync(Scope, Token);
        string alias = status.Types.Single(static x => x.TypeName == nameof(AdviceLiveDoc)).Alias;

        LinqQueryResult lowered = await linq.RunAsync(Scope, new LinqQueryRequest(alias, "Name.ToLower() == \"n5\""), Token);

        lowered.Error.Should().BeNull();
        lowered.Refusal.Should().BeNull();
        lowered.Advice!.Verdicts.Should().ContainSingle().Which.Verdict.Level.Should().Be(IndexVerdictLevel.Green);

        LinqQueryResult plain = await linq.RunAsync(Scope, new LinqQueryRequest(alias, "Name == \"n5\""), Token);

        plain.Error.Should().BeNull();
        plain.Advice!.Verdicts.Should().ContainSingle().Which.Verdict.Level.Should().Be(IndexVerdictLevel.Red);
        plain.Advice.Verdicts.Single().Verdict.Reason.Should().Contain("does not serve");
    }

    private sealed class SignedIn : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "ops")], "test"))));
    }
}
