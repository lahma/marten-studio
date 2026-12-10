using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Postgres.Integration.Tests.Versions;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Server;

namespace DataStudio.Postgres.Integration.Tests.Health;

/// <summary>
/// JIT-1: the health runner's preamble pins <c>jit</c> to <c>off</c> (<c>HealthSessionQueries</c>), so the studio's own catalog
/// reads are not compiled to machine code on every sweep - and what the Server page and the snapshot report of <c>jit</c> is
/// still the server's value, not the pin.
/// </summary>
/// <remarks>
/// Run on PostgreSQL 18, on the official Debian image, which ships <c>llvmjit</c> (the matrix's Alpine ones do not). The host's own data source starts every session with the three
/// <c>jit_*_above_cost</c> settings at <c>0</c> (a startup option, so for that test's connections only), which makes the
/// smallest statement cross them; the control is the same statement on the same data source with no pin, which must show a
/// <c>JIT:</c> section - the test fails there, rather than passing for nothing, on a server without JIT.
/// </remarks>
public class HealthJitPinLiveTests(PostgresVersionMatrix matrix)
{
    /// <summary>A PostgreSQL 18 with <c>llvmjit</c>: the official Debian image.</summary>
    private const string JitImage = "postgres:18";

    private const string Statement = "explain (analyze, timing off) select count(*) from pg_catalog.generate_series(1, 1000) as g";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static void CompileEverything(NpgsqlConnectionStringBuilder builder) =>
        builder.Options = "-c jit=on -c jit_above_cost=0 -c jit_inline_above_cost=0 -c jit_optimize_above_cost=0";

    [PostgresFact]
    public async Task A_health_statement_is_not_JIT_compiled_where_the_same_statement_without_the_pin_is()
    {
        // The matrix's images are Alpine, which ships no llvmjit: this one's own server runs the Debian image, which does.
        await using MatrixServer server = await MatrixServer.StartAsync(new MatrixVersion(18, JitImage), "jit");
        server.SkipIfUnavailable();

        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, connection: CompileEverything);

        // The control: no preamble, the data source's own session, every cost above the thresholds.
        List<string> unpinned = [];
        await using (NpgsqlConnection connection = await host.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Token))
        await using (NpgsqlCommand command = new(Statement, connection))
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token))
        {
            while (await reader.ReadAsync(Token))
            {
                unpinned.Add(reader.GetString(0));
            }
        }

        string conditions;

        await using (NpgsqlConnection connection = await host.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Token))
        await using (NpgsqlCommand command = new("select 'jit=' || current_setting('jit') || ', jit_above_cost=' || current_setting('jit_above_cost') || ', available=' || pg_jit_available()", connection))
        {
            conditions = (string) (await command.ExecuteScalarAsync(Token))!;
        }

        unpinned.Should().Contain(static x => x.TrimStart().StartsWith("JIT:", StringComparison.Ordinal),
            "the control must be compiled (" + conditions + "), or this test proves nothing: " + string.Join(" | ", unpinned));

        // Through the health runner, whose every statement's transaction starts with HealthSessionQueries.PinSessionSql.
        (HealthCheckContext context, HealthConnection health) = host.Context();

        await using (health)
        {
            IReadOnlyList<string> pinned = await context.Sql.QueryAsync(new HealthQuery(Statement), static reader => reader.GetString(0), Token);

            pinned.Should().NotBeEmpty().And.NotContain(static x => x.TrimStart().StartsWith("JIT:", StringComparison.Ordinal),
                "the preamble pinned jit off: " + string.Join(" | ", pinned));

            // Local to the transaction: on the runner's own connection, once its transaction has rolled back, jit is the session's again.
            NpgsqlConnection own = await health.OpenAsync(Token);
            await using NpgsqlCommand show = new("select current_setting('jit')", own);
            (await show.ExecuteScalarAsync(Token)).Should().Be("on", "the pin does not outlive the health transaction");
        }
    }

    [PostgresFact]
    public async Task The_Server_pages_jit_is_the_servers_value_whatever_the_pin_says()
    {
        MatrixServer server = await matrix.ServerAsync(18);
        server.SkipIfUnavailable();

        await using (MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App))
        {
            ServerSettingsFacts facts = await host.Services.GetRequiredService<IServerSettingsFactsReader>().ReadAsync(host.Resolved, Token);

            ServerSettingValue jit = facts.Settings.Value!.Find("jit")!;

            jit.StudioSet.Should().BeTrue("the preamble pins it inside the read's own transaction");
            jit.Value.Should().Be("on", "PostgreSQL 18's default, not the pin's off");
            jit.Source.Should().Be("default");
        }

        // A startup option of the connection string is the value a new session starts with, and says so.
        await using MatrixHost off = await MatrixHost.CreateAsync(server, MatrixRole.App, connection: static x => x.Options = "-c jit=off");
        ServerSettingsFacts offFacts = await off.Services.GetRequiredService<IServerSettingsFactsReader>().ReadAsync(off.Resolved, Token);

        offFacts.Settings.Value!.Find("jit")!.Value.Should().Be("off");
        offFacts.Settings.Value.Find("jit")!.Source.Should().Be("client");
    }

    /// <summary>
    /// Where the server's own <c>jit</c> is already <c>off</c> the preamble sets nothing, so the Server page keeps where that came
    /// from: <c>configuration file</c> after <c>ALTER SYSTEM SET jit = off</c>, not "not known". On a server of this test's own,
    /// whose setting is reset at the end.
    /// </summary>
    [PostgresFact]
    public async Task A_server_whose_jit_is_off_keeps_its_source_because_the_pin_is_set_only_where_it_is_on()
    {
        await using MatrixServer server = await MatrixServer.StartAsync(new MatrixVersion(18, "postgres:18-alpine"), "jit-off");
        server.SkipIfUnavailable();

        try
        {
            // ALTER SYSTEM refuses a transaction block, which two statements in one command would be.
            await server.ExecuteAsync("alter system set jit = off", MatrixServer.Database, Token);
            await server.ExecuteAsync("select pg_catalog.pg_reload_conf()", MatrixServer.Database, Token);

            // The reload reaches new sessions a moment later: wait on the condition, over sessions of their own.
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(100));

            do
            {
                await using NpgsqlConnection probe = new(new NpgsqlConnectionStringBuilder(server.ConnectionString(MatrixRole.Superuser, MatrixServer.Database)) { Pooling = false }.ConnectionString);
                await probe.OpenAsync(deadline.Token);
                await using NpgsqlCommand current = new("select current_setting('jit')", probe);

                if ((string?) await current.ExecuteScalarAsync(deadline.Token) == "off")
                {
                    break;
                }
            }
            while (await timer.WaitForNextTickAsync(deadline.Token));

            await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App);
            ServerSettingsFacts facts = await host.Services.GetRequiredService<IServerSettingsFactsReader>().ReadAsync(host.Resolved, Token);
            ServerSettingValue jit = facts.Settings.Value!.Find("jit")!;

            jit.Value.Should().Be("off");
            jit.StudioSet.Should().BeFalse("nothing was pinned, so the row is read as any other");
            jit.Source.Should().Be("configuration file", "ALTER SYSTEM writes postgresql.auto.conf");
        }
        finally
        {
            await server.ExecuteAsync("alter system reset jit", MatrixServer.Database, Token);
            await server.ExecuteAsync("select pg_catalog.pg_reload_conf()", MatrixServer.Database, Token);
        }
    }

    /// <summary>
    /// The gain, on the sweep's real index read (<c>HealthTableQueries.Indexes</c>) over a database of one partitioned table with
    /// 2,000 partitions and 300 tables of four indexes each (three, with the primary key), at the server's own default thresholds: the cost
    /// estimate is far above <c>jit_above_cost</c>, so unpinned the server compiles the statement on every run. The timings are
    /// written to the test output; the assertion is only that the pinned read is the quicker, which is not a close call (the
    /// compile is most of the time).
    /// </summary>
    [PostgresFact]
    public async Task The_index_read_is_quicker_pinned_than_compiled_and_shows_no_JIT_section()
    {
        await using MatrixServer server = await MatrixServer.StartAsync(new MatrixVersion(18, JitImage), "jit-gain");
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("jit_gain", Token);

        await server.ExecuteAsync(
            """
            create table public.big (id bigint, k int, d date) partition by list (k);
            do $$
            begin
                for i in 1..2000 loop
                    execute format('create table public.big_%s partition of public.big for values in (%s)', i, i);
                end loop;
                for i in 1..300 loop
                    execute format('create table public.t_%s (id int primary key, a int, b text, c timestamptz)', i);
                    execute format('create index on public.t_%s (a)', i);
                    execute format('create index on public.t_%s (b)', i);
                    execute format('create index on public.t_%s (c)', i);
                end loop;
            end $$;
            create index on public.big (id);
            create index on public.big (d);
            analyze;
            """,
            database,
            Token);

        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, database);

        // Every table the query lists, partitions included: the sweep hands it the store's tables, and the statement walks the rest.
        List<HealthTableTarget> targets = [new("public", "big")];
        targets.AddRange(Enumerable.Range(1, 300).Select(static i => new HealthTableTarget("public", "t_" + i.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        HealthQuery query = HealthTableQueries.Indexes(targets, []);

        NpgsqlDataSource source = host.Services.GetRequiredService<NpgsqlDataSource>();

        async Task<double> UnpinnedAsync(bool explain)
        {
            await using NpgsqlConnection connection = await source.OpenConnectionAsync(Token);
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Token);
            await using (NpgsqlCommand pin = new("select pg_catalog.set_config('search_path', 'pg_catalog', true), pg_catalog.set_config('datestyle', 'ISO', true)", connection, transaction))
            {
                await pin.ExecuteNonQueryAsync(Token);
            }

            await using NpgsqlCommand command = new((explain ? "explain (analyze, timing off) " : string.Empty) + query.Sql, connection, transaction);

            foreach (NpgsqlParameter parameter in query.Parameters)
            {
                command.Parameters.Add(parameter.Clone());
            }

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);
            bool jit = false;

            while (await reader.ReadAsync(Token))
            {
                jit |= explain && reader.GetString(0).TrimStart().StartsWith("JIT:", StringComparison.Ordinal);
            }

            watch.Stop();
            return explain ? (jit ? 1 : 0) : watch.Elapsed.TotalMilliseconds;
        }

        (await UnpinnedAsync(explain: true)).Should().Be(1, "the control must be compiled at the server's own thresholds, or the gain is not measured");

        (HealthCheckContext context, HealthConnection health) = host.Context();
        List<double> compiled = [];
        List<double> pinned = [];

        await using (health)
        {
            // The same query as the runner's preamble then runs it, alternately, three times each.
            for (int round = 0; round < 3; round++)
            {
                compiled.Add(await UnpinnedAsync(explain: false));

                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                IReadOnlyList<HealthIndexRow> rows = await context.Sql.QueryAsync(query, HealthTableQueries.ReadIndex, Token);
                watch.Stop();
                pinned.Add(watch.Elapsed.TotalMilliseconds);
                rows.Should().NotBeEmpty();
            }

            HealthQuery explained = new("explain (analyze, timing off) " + query.Sql, query.Parameters);
            IReadOnlyList<string> plan = await context.Sql.QueryAsync(explained, static reader => reader.GetString(0), Token);
            plan.Should().NotContain(static x => x.TrimStart().StartsWith("JIT:", StringComparison.Ordinal), "the pinned read is not compiled");
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            "index read, ms - JIT on (server default): {0}; JIT off (the pin): {1}",
            string.Join(", ", compiled.Select(static x => x.ToString("F0", System.Globalization.CultureInfo.InvariantCulture))),
            string.Join(", ", pinned.Select(static x => x.ToString("F0", System.Globalization.CultureInfo.InvariantCulture))));

        pinned.Min().Should().BeLessThan(compiled.Min(), "compiling was most of the time");
    }
}
