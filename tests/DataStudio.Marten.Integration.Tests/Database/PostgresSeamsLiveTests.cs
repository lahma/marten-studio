using System.Security.Claims;

using DataStudio.Database.Services.Database;
using DataStudio.Marten.Integration.Tests.Browser;
using DataStudio.Marten.Integration.Tests.Health;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Postgres;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Marten.Integration.Tests.Database;

/// <summary>
/// The Postgres module's seams (PS-3b) against a real server: a database holding Quartz.NET-like <c>qrtz_</c> tables, a Marten
/// table, EF Core's history and the application's own table. The table source judges each by whose it is and locks
/// nothing; the <c>mt_</c> rule refuses a Marten table's rows and a view over one; nothing writes DDL. PS-5 builds the
/// full the Postgres module suite; these are the seams' own few.
/// </summary>
/// <remarks>
/// <b>A database of each test's own</b>, never the assembly's shared one. Under <c>"*"</c> the table source lists every
/// table of every schema the role can use, and a sweep judges at most <see cref="PostgresHealthTableSource.TableCap" />
/// of them, the largest by estimated pages first. On the shared database every other class's schemas are admitted too,
/// so this class's empty tables fell past the cap once the run had made enough (CI run 40289006510: an NRE on
/// <c>qrtz_triggers</c>). W4-fix measured it with the Database, Health, Events and Documents namespaces in one run:
/// 2,019 admitted tables, a set of 2,000 whose coverage said so, <c>orders</c> (one page) in it and <c>qrtz_triggers</c>
/// and <c>ledger</c> (none) out. In a database of its own, <c>"*"</c> admits exactly what the test made, so the whole
/// set is asserted and no other class can move it.
/// </remarks>
public class PostgresSeamsLiveTests(PostgresFixture postgres)
{
    private const string App = "ps3b_app";
    private const string Legacy = "ps3b_legacy";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task The_table_source_judges_every_admitted_table_by_whose_it_is_and_locks_nothing_it_lists()
    {
        string connectionString = await SeedAsync("ps3b_seams_tables");
        HealthSweepProbe probe = new(connectionString);
        IReadOnlySet<string> before = await HealthSweepProbe.SnapshotAsync(connectionString, App, Legacy);

        await using ServiceProvider services = Host(connectionString, [App, "*"]);
        ResolvedSource resolved = await ResolveAsync(services);
        await using HealthConnection connection = new(resolved.Target);

        HealthCheckContext context = new(
            resolved,
            services.GetRequiredService<IStudioSettings>(),
            NoStudioRuntime.Instance,
            services,
            new HealthSqlRunner(connection, new ReadOnlySqlOptions(), probe),
            DateTimeOffset.UtcNow,
            new HealthSweepMemo(),
            Token);

        IStudioTableSet set = await HealthTables.SetAsync(context);

        set.Coverage.Should().BeNull("the database is the test's own, and holds six tables against a cap of 2,000");
        set.Tables.Select(static x => x.Schema + "." + x.Table).Should().BeEquivalentTo(
            [
                App + ".orders", App + ".qrtz_triggers", App + ".__EFMigrationsHistory", App + ".mt_doc_order", App + ".mt_hilo",
                Legacy + ".ledger",
            ],
            "\"*\" admits exactly the schemas the test made - public is empty - and nothing of the system's");

        set.Find(App, "orders")!.Should().Match<StudioTable>(static x => x.Kind == StudioTableKind.Relational
            && x.Ownership == StudioTableOwnership.Owned && x.GatedSchemas.Count == 0);
        set.Find(App, "qrtz_triggers")!.Should().Match<StudioTable>(static x => x.Ownership == StudioTableOwnership.Library
            && x.Library == "Quartz.NET" && x.ExemptFromIndexDesign);
        set.Find(App, "__EFMigrationsHistory")!.Library.Should().Be("Entity Framework Core");
        set.Find(App, "mt_hilo")!.Library.Should().Be("Marten");
        set.Find(App, "mt_doc_order")!.Should().Match<StudioTable>(static x => x.Kind == StudioTableKind.DocumentTable
            && x.Ownership == StudioTableOwnership.Library && x.Library == "Marten", "a Marten store manages it");
        set.Find(Legacy, "ledger")!.Should().Match<StudioTable>(static x => x.Ownership == StudioTableOwnership.Other
            && x.GatedSchemas.Single() == Legacy, "only \"*\" admits its schema");
        set.Tables.Should().NotContain(static x => x.Schema.StartsWith("pg_", StringComparison.Ordinal) || x.Schema == "information_schema");

        IReadOnlyList<TableFacts> facts = await HealthTables.TablesAsync(context);
        facts.Select(static x => x.Key).Should().Contain(App + ".orders", "the stats read works on a relational table");

        probe.StatementsObserved.Should().BePositive();
        probe.BeyondCatalogReads.Should().BeEmpty("a list locks nothing it lists (D27) - no size function, no row read");
        (await HealthSweepProbe.SnapshotAsync(connectionString, App, Legacy)).Should().BeEquivalentTo(before, "a read path writes nothing");
    }

    [PostgresFact]
    public async Task The_mt_rule_refuses_a_Marten_tables_rows_and_a_view_over_one_and_reads_the_hosts_own()
    {
        string connectionString = await SeedAsync("ps3b_seams_rows");
        IReadOnlySet<string> before = await HealthSweepProbe.SnapshotAsync(connectionString, App, Legacy);

        await using ServiceProvider services = Host(connectionString, [App]);
        await using AsyncServiceScope circuit = services.CreateAsyncScope();
        StudioScope scope = new("default", "default", null);

        DatabaseObjectList tables = await circuit.ServiceProvider.GetRequiredService<IDatabaseObjectService>()
            .ListAsync(scope, new DatabaseObjectQuery(DatabaseObjectCategory.Tables, App), Token);

        tables.Refusal.Should().Be(DatabaseRefusal.None);
        tables.Items.Single(static x => x.Name == "mt_doc_order").Ownership.Owner.Should().Be(DatabaseObjectOwner.StoreInfrastructure);
        tables.Items.Single(static x => x.Name == "qrtz_triggers").Ownership.RecognisedAs.Should().Be("Quartz.NET");
        tables.Items.Single(static x => x.Name == "orders").Ownership.Owner.Should().Be(DatabaseObjectOwner.Other);
        tables.Counts.Store.Should().BePositive("which is what puts the Data Studio notice on the page");

        ITableRowService rows = circuit.ServiceProvider.GetRequiredService<ITableRowService>();

        TableRowPage marten = await rows.ListRowsAsync(scope, App, "mt_doc_order", new TableRowRequest(), Token);
        marten.State.Should().Be(TableRowPageState.Refused);
        marten.Refusal.Should().Be(DatabaseRefusal.StoreOwned);
        marten.Rows.Should().BeEmpty();

        TableRowPage view = await rows.ListRowsAsync(scope, App, "order_docs", new TableRowRequest(), Token);
        view.Refusal.Should().Be(DatabaseRefusal.StoreOwned);
        view.Reason.Should().Be(PostgresText.Instance.StoreDependencyDenial, "the refusal is in the Postgres module's words");

        TableRowPage own = await rows.ListRowsAsync(scope, App, "orders", new TableRowRequest(), Token);
        own.State.Should().Be(TableRowPageState.Loaded);
        own.Rows.Should().HaveCount(2);

        (await HealthSweepProbe.SnapshotAsync(connectionString, App, Legacy)).Should().BeEquivalentTo(before, "a read path writes nothing");
    }

    private static ServiceProvider Host(string connectionString, string[] browsable)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider, Anonymous>();
        services.AddSingleton(NpgsqlDataSource.Create(connectionString));
        services.AddDataStudio().AddPostgres(options =>
        {
            options.BrowsableSchemas.Clear();

            foreach (string schema in browsable)
            {
                options.BrowsableSchemas.Add(schema);
            }

            options.Capabilities = PostgresCapabilities.All();
        });

        return services.BuildServiceProvider();
    }

    private static async Task<ResolvedSource> ResolveAsync(IServiceProvider services)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<StudioSourceResolver>()
            .ResolveAsync(new StudioScope("default", "default", null), null, Token);
    }

    /// <summary>A fresh database of the test's own on the assembly's container, seeded; its connection string.</summary>
    /// <param name="database">The database name; a literal of this class, never anything typed.</param>
    private async Task<string> SeedAsync(string database)
    {
        string connectionString = await BrowserSuiteFixture.CreateDatabaseAsync(postgres, database);

        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(Token);

        await using NpgsqlCommand command = new(
            """
            create schema ps3b_app;
            create schema ps3b_legacy;
            create table ps3b_app.orders (id int primary key, customer int not null);
            create index orders_by_customer on ps3b_app.orders (customer);
            insert into ps3b_app.orders values (1, 10), (2, 20);
            create table ps3b_app.qrtz_triggers (sched_name text, trigger_name text, primary key (sched_name, trigger_name));
            create table ps3b_app."__EFMigrationsHistory" ("MigrationId" varchar(150) primary key, "ProductVersion" varchar(32) not null);
            create table ps3b_app.mt_doc_order (id uuid primary key, data jsonb not null);
            insert into ps3b_app.mt_doc_order values ('00000000-0000-0000-0000-000000000001', '{"secret": "a Marten document"}');
            create table ps3b_app.mt_hilo (entity_name varchar primary key, hi_value bigint);
            create view ps3b_app.order_docs as select id, data from ps3b_app.mt_doc_order;
            create table ps3b_legacy.ledger (id int primary key);
            analyze ps3b_app.orders;
            """,
            connection);

        await command.ExecuteNonQueryAsync(Token);

        return connectionString;
    }

    private sealed class Anonymous : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }
}
