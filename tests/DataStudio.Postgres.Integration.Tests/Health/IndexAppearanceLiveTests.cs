using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Postgres.Integration.Tests.Versions;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Postgres.Integration.Tests.Health;

/// <summary>
/// #181: T05 judges an index the advisor saw appear from the sweep that first saw it, and the index read says what that needs -
/// the OID, the transaction that wrote the index's row and the snapshot's horizon - on every supported major measured here.
/// </summary>
/// <remarks>
/// <b>A server of its own.</b> An index is dated against the oldest transaction running anywhere on the server, so a transaction
/// another class holds open - the shared container runs several at once - would make a test's own transaction ids unpredictable, and a
/// test cannot assert "new" or "not new" on a server it shares. The class holds one transaction open itself, to prove the rule survives it.
/// </remarks>
public class IndexAppearanceLiveTests(PostgresVersionMatrix matrix)
{
    private static readonly DateTimeOffset Covering = DateTimeOffset.UtcNow.AddDays(8);

    private static readonly StudioScope Scope = new("default", "default", null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Sweep 1 sees <c>old_idx</c>, which keeps today's rule. <c>new_idx</c> is created and nothing scans it; sweep 2, two minutes on,
    /// sees it appear and does not judge it, and says so. Eight days on, sweep 3 judges it from the sweep that first saw it.
    /// </summary>
    /// <remarks>
    /// <b>The regression step</b> (REVIEW-IX-3 B1): an idle-in-transaction session that holds a transaction id, opened before <c>old_idx</c> is
    /// created, is held across all three sweeps. It holds the snapshot's horizon below <c>old_idx</c>'s row, which once made sweep 2 read
    /// <c>old_idx</c> as appeared and withhold it for 7 days.
    /// </remarks>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(18)]
    [HealthFires("T05")]
    public async Task An_index_created_while_the_advisor_watches_is_judged_from_the_sweep_that_saw_it(int major)
    {
        const string schema = "ps_health_ix3";
        MatrixServer server = await matrix.IsolatedServerAsync(major, "ix3");
        server.SkipIfUnavailable();

        ManualClock clock = new(Covering);
        await server.ExecuteAsync("create schema if not exists " + schema, cancellationToken: Token);
        await using StudioHost host = Host(server, schema, clock);

        // An idle-in-transaction session holding a transaction id from before old_idx exists, held across every sweep below.
        await using NpgsqlConnection holder = await server.OpenAsync(cancellationToken: Token);
        await using NpgsqlTransaction held = await holder.BeginTransactionAsync(Token);
        await using (NpgsqlCommand assign = new("select pg_catalog.pg_current_xact_id()::text", holder, held))
        {
            await assign.ExecuteScalarAsync(Token);
        }

        await ExecuteAsync(
            server,
            "create table ps_health_ix3.orders (id int primary key, customer int not null, name text not null)",
            "insert into ps_health_ix3.orders select g, g % 1000, 'name ' || g from generate_series(1, 120000) g",
            "create index old_idx on ps_health_ix3.orders (name)",
            "create table ps_health_ix3.anchor (id int primary key)",
            "analyze ps_health_ix3.orders",
            "analyze ps_health_ix3.anchor");

        // 1. The first sweep of the process: every index there keeps today's rule.
        HealthReport first = await ReportAsync(host);
        OnTable(first, "T05", schema + ".orders").Should().ContainSingle().Which.Finding.Subject.Should().Be(schema + ".orders.old_idx");

        // 2. An index appears and nothing scans it.
        await ExecuteAsync(server, "create index new_idx on ps_health_ix3.orders (customer, name)");
        clock.Advance(TimeSpan.FromMinutes(2));

        HealthReport second = await ReportAsync(host);
        OnTable(second, "T05", schema + ".orders").Should().ContainSingle().Which.Finding.Subject.Should().Be(schema + ".orders.old_idx",
            "new_idx appeared since the previous sweep, and old_idx did not - though the held transaction is older than old_idx");
        second.Checks.Single(static x => x.Code == "T05").Note.Should().Contain("1 index nothing has scanned is not judged yet");

        // 3. Watched for more than 7 days: judged, from the sweep that first saw it.
        clock.Advance(TimeSpan.FromDays(8));

        HealthReport third = await ReportAsync(host);
        IReadOnlyList<HealthReportFinding> found = OnTable(third, "T05", schema + ".orders");
        found.Select(static x => x.Finding.Subject).Should().BeEquivalentTo([schema + ".orders.old_idx", schema + ".orders.new_idx"]);

        HealthFinding seen = found.Single(static x => x.Finding.Subject!.EndsWith(".new_idx", StringComparison.Ordinal)).Finding;
        seen.WhyItMatters.Should().Contain("when the advisor first saw it");
        seen.Evidence.Should().Contain(static x => x.Label == "Watched since");
        found.Single(static x => x.Finding.Subject!.EndsWith(".old_idx", StringComparison.Ordinal)).Finding.Evidence
            .Should().NotContain(static x => x.Label == "Watched since");
        third.Checks.Single(static x => x.Code == "T05").Note.Should().BeNull();
        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// The statement alone: an index created after an earlier read is at or above that read's horizon, one created before it is
    /// below; a plain <c>REINDEX</c> keeps the OID, <c>REINDEX CONCURRENTLY</c> changes it and keeps the scans; and a role with no
    /// grant beyond <c>CONNECT</c> and <c>USAGE</c> on the schema reads it.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(18)]
    public async Task The_index_read_dates_an_indexs_row_against_its_own_snapshot_and_tells_a_reindex_from_a_new_index(int major)
    {
        const string schema = "ps_health_ix3s";
        const string role = "ps_health_ix3s_reader";
        MatrixServer server = await matrix.IsolatedServerAsync(major, "ix3");
        server.SkipIfUnavailable();

        await ExecuteAsync(
            server,
            "create schema if not exists ps_health_ix3s",
            "create table ps_health_ix3s.probe (id int primary key, v int not null, w int not null)",
            "insert into ps_health_ix3s.probe select g, g, g from generate_series(1, 5000) g",
            "create index probe_before on ps_health_ix3s.probe (v)");

        IReadOnlyDictionary<string, HealthIndexRow> earlier = await ReadIndexesAsync(server, schema, "probe");
        long horizon = earlier["probe_before"].SnapshotHorizon;
        horizon.Should().BeGreaterThan(0);
        earlier["probe_before"].RowXid.Should().NotBeNull().And.BeLessThan(horizon, "it was created, and committed, before this read's snapshot");

        await ExecuteAsync(server, "create index probe_after on ps_health_ix3s.probe (w)");

        IReadOnlyDictionary<string, HealthIndexRow> later = await ReadIndexesAsync(server, schema, "probe");
        later["probe_after"].RowXid.Should().BeGreaterThanOrEqualTo(horizon, "it was created after the earlier read's snapshot");
        later["probe_before"].RowXid.Should().BeLessThan(horizon);
        later["probe_before"].SnapshotHorizon.Should().BeGreaterThanOrEqualTo(horizon);

        // Scan it, so its counters are not zero and a REINDEX CONCURRENTLY has something to copy.
        await ExecuteAsync(
            server,
            "set enable_seqscan = off",
            "select count(*) from ps_health_ix3s.probe where v = 1",
            "select count(*) from ps_health_ix3s.probe where v = 2");
        HealthIndexRow scanned = (await ReadIndexesAsync(server, schema, "probe"))["probe_before"];
        scanned.Scans.Should().BeGreaterThan(0);

        await ExecuteAsync(server, "reindex index ps_health_ix3s.probe_before");
        HealthIndexRow plain = (await ReadIndexesAsync(server, schema, "probe"))["probe_before"];
        plain.Oid.Should().Be(scanned.Oid, "a plain REINDEX keeps the index's OID");
        plain.Scans.Should().Be(scanned.Scans, "and its counters");

        await ExecuteAsync(server, "reindex index concurrently ps_health_ix3s.probe_before");
        HealthIndexRow concurrently = (await ReadIndexesAsync(server, schema, "probe"))["probe_before"];
        concurrently.Oid.Should().NotBe(scanned.Oid, "REINDEX CONCURRENTLY swaps in a new OID");
        concurrently.Scans.Should().Be(scanned.Scans, "and copies the counters");

        await ExecuteAsync(
            server,
            "create role " + role + " nologin",
            "grant usage on schema " + schema + " to " + role);

        try
        {
            IReadOnlyDictionary<string, HealthIndexRow> asRole = await ReadIndexesAsync(server, schema, "probe", role);

            asRole.Keys.Should().Contain(["probe_before", "probe_after", "probe_pkey"]);
            asRole["probe_after"].RowXid.Should().BeGreaterThanOrEqualTo(horizon);
            asRole["probe_after"].SnapshotHorizon.Should().BeGreaterThan(0);
        }
        finally
        {
            await ExecuteAsync(server, "revoke usage on schema " + schema + " from " + role, "drop role " + role);
        }
    }

    /// <summary>
    /// REVIEW-FK-4 R1 (#181): the index read still reads the statistics row's columns by name - <c>last_idx_scan</c> from 16, <c>stats_reset</c> from 19 -
    /// beside the columns this packet added. A column of the read's own named like the statistics row's alias once turned every one of them into null,
    /// on every version, with no error: T05's "last scanned long ago" rule never fired and the diagnostics API's index list never had a last scan.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task An_index_scanned_before_the_read_has_its_last_scan_and_a_reset_one_its_reset_time(int major)
    {
        const string schema = "ps_health_ix3r";

        // The class's own server, not the shared one: the test creates and drops a schema, and on 19 resets an index's counters, and
        // VersionMatrixLiveTests fingerprints the shared server's objects and probes its statistics while it runs.
        MatrixServer server = await matrix.IsolatedServerAsync(major, "ix3");
        server.SkipIfUnavailable();

        await ExecuteAsync(
            server,
            "drop schema if exists ps_health_ix3r cascade",
            "create schema ps_health_ix3r",
            "create table ps_health_ix3r.scanned (id int primary key, v int not null, w int not null)",
            "insert into ps_health_ix3r.scanned select g, g, g from generate_series(1, 5000) g",
            "create index scanned_v on ps_health_ix3r.scanned (v)",
            "create index scanned_w on ps_health_ix3r.scanned (w)",
            "analyze ps_health_ix3r.scanned");

        try
        {
            DateTimeOffset before = DateTimeOffset.UtcNow.AddMinutes(-1);

            await ExecuteAsync(
                server,
                "set enable_seqscan = off",
                "select count(*) from ps_health_ix3r.scanned where v = 1",
                "select count(*) from ps_health_ix3r.scanned where v = 2");

            if (major >= 19)
            {
                // stats_reset is the index's own reset time, null until somebody resets it: reset scanned_w, then scan it again.
                await ExecuteAsync(
                    server,
                    "select pg_catalog.pg_stat_reset_single_table_counters('ps_health_ix3r.scanned_w'::regclass)",
                    "set enable_seqscan = off",
                    "select count(*) from ps_health_ix3r.scanned where w = 3");
            }

            IReadOnlyDictionary<string, HealthIndexRow> read = await ReadIndexesAsync(server, schema, "scanned");
            HealthIndexRow scanned = read["scanned_v"];

            scanned.Scans.Should().BeGreaterThan(0);

            if (major >= 16)
            {
                scanned.LastScan.Should().NotBeNull("last_idx_scan is read by name through to_jsonb, on 16 and later").And.BeOnOrAfter(before);
            }
            else
            {
                scanned.LastScan.Should().BeNull("15 has no last_idx_scan");
            }

            if (major >= 19)
            {
                read["scanned_w"].CountersReset.Should().NotBeNull("stats_reset is the index's own on 19").And.BeOnOrAfter(before);
                scanned.CountersReset.Should().BeNull("nobody reset scanned_v");
            }
            else
            {
                read.Values.Should().OnlyContain(static x => x.CountersReset == null, "PostgreSQL before 19 keeps no reset time per index");
            }
        }
        finally
        {
            await ExecuteAsync(server, "drop schema if exists ps_health_ix3r cascade");
        }
    }

    /// <summary>Runs the sweep's index read on <paramref name="table" /> in a transaction of its own, optionally as <paramref name="role" />.</summary>
    private static async Task<IReadOnlyDictionary<string, HealthIndexRow>> ReadIndexesAsync(MatrixServer server, string schema, string table, string? role = null)
    {
        await using NpgsqlConnection connection = await server.OpenAsync(cancellationToken: Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Token);

        if (role is not null)
        {
            await using NpgsqlCommand setRole = new("set local role " + role, connection, transaction);
            await setRole.ExecuteNonQueryAsync(Token);
        }

        HealthQuery query = HealthTableQueries.Indexes([new HealthTableTarget(schema, table)], []);
        await using NpgsqlCommand command = new(query.Sql, connection, transaction);
        command.Parameters.AddRange(query.Parameters.Select(static p => p.Clone()).ToArray());
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        Dictionary<string, HealthIndexRow> indexes = [];

        while (await reader.ReadAsync(Token))
        {
            HealthIndexRow row = HealthTableQueries.ReadIndex(reader);
            indexes[row.Name] = row;
        }

        return indexes;
    }

    /// <summary>A host over the server's <c>postgres</c> database whose only browsable schema is <paramref name="schema" />.</summary>
    private static StudioHost Host(MatrixServer server, string schema, ManualClock clock) =>
        StudioHost.Create(
            services =>
            {
                services.AddSingleton(_ => NpgsqlDataSource.Create(server.ConnectionString(MatrixRole.Superuser)));
                services.AddSingleton<TimeProvider>(clock);
            },
            options =>
            {
                options.BrowsableSchemas.Add(schema);
            });

    /// <summary>The visitor's report of the regular checks, through a circuit of its own.</summary>
    private static Task<HealthReport> ReportAsync(StudioHost host) =>
        host.CircuitAsync("admin", services => services.GetRequiredService<IHealthService>().GetReportAsync(Scope, HealthReportRequest.Regular, Token));

    /// <summary>The findings of one code about one table or its indexes.</summary>
    private static IReadOnlyList<HealthReportFinding> OnTable(HealthReport report, string code, string tableKey) =>
        [.. report.Findings.Where(x => x.Code == code
            && (x.Finding.Subject == tableKey || x.Finding.Subject?.StartsWith(tableKey + ".", StringComparison.Ordinal) == true))];

    /// <summary>Runs statements on one connection of the test's own, then flushes its statistics.</summary>
    private static async Task ExecuteAsync(MatrixServer server, params string[] statements)
    {
        await using NpgsqlConnection connection = await server.OpenAsync(cancellationToken: Token);

        foreach (string sql in statements)
        {
            await using NpgsqlCommand command = new(sql, connection) { CommandTimeout = 300 };
            await command.ExecuteNonQueryAsync(Token);
        }

        await using NpgsqlCommand flush = new("select pg_catalog.pg_stat_force_next_flush()", connection);
        await flush.ExecuteNonQueryAsync(Token);
    }
}
