using System.Diagnostics;
using System.Globalization;
using System.Text;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Postgres.Integration.Tests.Health;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Server;

namespace DataStudio.Postgres.Integration.Tests.Versions;

/// <summary>
/// The studio's core reads on PostgreSQL 15 to 19 (19 on its release candidate until its general-availability image): every one of the shared
/// studio's health checks - the regular and the statement checks; it has no deeper ones, and the Marten module's checks are not
/// in the matrix - ends read, not applicable or not checked, never failed, never on an unknown column, function, relation
/// or syntax, as the application's role and as a role with no grant at all, and C01 judges the host's pool; every
/// database-browser, Sessions and relationship read runs;
/// the lists and the regular sweep return behind somebody's <c>ACCESS EXCLUSIVE</c> lock under a 300 ms
/// <c>lock_timeout</c>; nothing creates anything; and <see cref="PostgresFeatures" /> agrees with each server's own catalog.
/// </summary>
/// <remarks>
/// <para>
/// <b>A preview leg reports, and never fails.</b> A finding on a leg whose <see cref="MatrixVersion.Preview" /> is set is
/// written to the test's output and the row is skipped with it as the reason, so a run on CI stays green while the report
/// says what that major broke. 19 is not one since 1.1: its release candidate is a supported leg and its findings fail the
/// run. The mechanism stays for the next major's beta.
/// </para>
/// <para>
/// <b>Wall clock</b> (this machine, images local, 2026-10-26): about 40 s for the folder - the first test of each major
/// starts its server, the rest share it.
/// </para>
/// </remarks>
public class VersionMatrixLiveTests(PostgresVersionMatrix matrix)
{
    /// <summary>What every index check's status row says while one of its tables is locked for a schema change.</summary>
    private const string OneLockedTable = "1 table was locked for a schema change and not judged this sweep.";

    /// <summary>What a statement that names something missing, or does not parse, raises - a read that does not fit the version.</summary>
    private static readonly HashSet<string> VersionStates = ["42703", "42883", "42P01", "42601"];

    /// <summary>Every role a sweep and a read run as: the owner of the fixtures, and a role with no grant at all.</summary>
    public static TheoryData<int, MatrixRole> SweepLegs
    {
        get
        {
            TheoryData<int, MatrixRole> legs = [];

            foreach (MatrixVersion version in PostgresVersionMatrix.Versions)
            {
                legs.Add(version.Major, MatrixRole.App);
                legs.Add(version.Major, MatrixRole.Probe);
            }

            return legs;
        }
    }

    /// <summary>
    /// A regular, a deeper and a statements sweep of the core checks: each check read, was not applicable, or was not
    /// checked for a reason the host chose - never failed, and never on a version's missing column or function; a refused
    /// privilege says which grant and who gives it; and the database is exactly as it was.
    /// </summary>
    [PostgresTheory]
    [MemberData(nameof(SweepLegs))]
    public async Task A_core_sweep_reads_or_says_why_not_and_creates_nothing(int major, MatrixRole role)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        IReadOnlySet<string> before = await server.SnapshotAsync();
        await using MatrixHost host = await MatrixHost.CreateAsync(server, role);

        List<string> problems = [];
        StringBuilder report = new();

        foreach (HealthSweepKind kind in Enum.GetValues<HealthSweepKind>())
        {
            HealthSweep sweep = await host.SweepAsync(kind);

            foreach (HealthCheckResult result in sweep.Results)
            {
                report.Append(CultureInfo.InvariantCulture, $"{kind} {result.Check.Code} {result.Outcome}");
                report.AppendLine(result.Problem is { } p ? " - " + p.SqlState + " " + p.Reason : string.Empty);

                if (result.Outcome == HealthCheckOutcome.Failed)
                {
                    problems.Add($"{result.Check.Code} failed ({kind}): {result.Problem?.SqlState} {result.Problem?.Reason} {result.Problem?.PostgresText}");
                }

                if (result.Problem?.SqlState is { } state && VersionStates.Contains(state))
                {
                    problems.Add($"{result.Check.Code} ran a statement this version does not have ({state}): {result.Problem.PostgresText}");
                }

                // The host's pool is its own (MatrixHost), so C01 judges it on every leg rather than standing down.
                if (result.Check.Code == "C01" && result.Outcome != HealthCheckOutcome.Checked)
                {
                    problems.Add($"C01 did not judge the host's own pool: {result.Outcome} {result.Problem?.Reason}");
                }
            }
        }

        // No core check is refused anything as probe on 15 to 19 - every statistics view it reads is open to every role - so
        // the 42501 wording is proved where a check is refused on purpose: ServerGrantsLiveTests' T95.

        TestContext.Current.TestOutputHelper?.WriteLine("PostgreSQL {0} as {1}:\n{2}", server.ServerVersion, role, report);

        MatrixServer.AssertUnchanged(before, await server.SnapshotAsync(), "a read path creates and drops nothing, on any version");
        Report(server, problems);
    }

    /// <summary>Every <see cref="MatrixReads" /> read runs on every version, as the owner and as a role with no grant.</summary>
    [PostgresTheory]
    [MemberData(nameof(SweepLegs))]
    public async Task Every_matrix_read_runs(int major, MatrixRole role)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        IReadOnlySet<string> before = await server.SnapshotAsync();
        await using MatrixHost host = await MatrixHost.CreateAsync(server, role);

        List<string> problems = [];

        foreach (MatrixRead read in MatrixReads.All)
        {
            if (await host.RunAsync(read, TimeSpan.FromSeconds(3)) is { } failure)
            {
                problems.Add(read.Name + ": " + Describe(failure));
            }
        }

        MatrixServer.AssertUnchanged(before, await server.SnapshotAsync(), "a read path creates and drops nothing, on any version");
        Report(server, problems);
    }

    /// <summary>
    /// D27 on every version: while a second session holds <c>ACCESS EXCLUSIVE</c> on a table and on a partition - what a
    /// migration's <c>ALTER</c> takes - every lock-free read and the regular sweep return under a 300 ms
    /// <c>lock_timeout</c>, so neither queues behind the migration (B0's "waits" method, the one that is proof). The index
    /// checks judge every other table and count the locked one as not judged, and the sweep holds no lock beyond a catalog
    /// read (B0's "held" method).
    /// </summary>
    [PostgresTheory]
    [MemberData(nameof(PostgresVersionMatrix.All), MemberType = typeof(PostgresVersionMatrix))]
    public async Task Behind_an_access_exclusive_lock_every_list_and_the_sweep_return_under_300ms(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        TimeSpan lockTimeout = TimeSpan.FromMilliseconds(300);
        CancellationToken token = TestContext.Current.CancellationToken;
        HealthSweepProbe probe = new(cancellation => server.OpenAsync(cancellationToken: cancellation));

        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, services: s => s.AddSingleton<IHealthStatementObserver>(probe));
        await using NpgsqlConnection holder = await server.OpenAsync(cancellationToken: token);
        await using NpgsqlTransaction held = await holder.BeginTransactionAsync(token);

        await using (NpgsqlCommand lockThem = new("lock table store.child in access exclusive mode; lock table store.r_2026_10 in access exclusive mode", holder, held))
        {
            await lockThem.ExecuteNonQueryAsync(token);
        }

        List<string> problems = [];
        Stopwatch clock = Stopwatch.StartNew();

        foreach (MatrixRead read in MatrixReads.All.Where(static x => x.LockFree))
        {
            if (await host.RunAsync(read, lockTimeout) is { } failure)
            {
                problems.Add(read.Name + " behind the lock: " + Describe(failure));
            }
        }

        HealthSweep sweep = await host.SweepAsync(HealthSweepKind.Regular, lockTimeout);

        problems.AddRange(sweep.Results
            .Where(static x => x.Problem?.SqlState == PostgresErrorCodes.LockNotAvailable || x.Outcome == HealthCheckOutcome.Failed)
            .Select(static x => $"{x.Check.Code} behind the lock: {x.Outcome} {x.Problem?.SqlState} {x.Problem?.Reason}"));

        // The index checks would deparse store.child's indexes, which opens the locked table: they judge every other table
        // and count that one, rather than queue or stand down whole (HealthTableQueries.IndexesSql, HealthTables.ReadIndexesAsync).
        foreach (string code in (string[]) ["T03", "T04", "T05", "T06"])
        {
            HealthCheckResult? result = sweep.Results.SingleOrDefault(x => x.Check.Code == code);

            if (result is not { Outcome: HealthCheckOutcome.Checked } || result.Note?.Contains(OneLockedTable, StringComparison.Ordinal) != true)
            {
                problems.Add($"{code} behind the lock on store.child did not judge the rest and count the one: {result?.Outcome} {result?.Note} {result?.Problem?.Reason}");
            }
        }

        // The partition store.r_2026_10 is locked too, but no index read deparses a partition: it is not among them.
        probe.StatementsObserved.Should().BePositive("so 'no lock' is not 'nothing ran'");
        problems.AddRange(probe.BeyondCatalogReads.Select(static x => "held behind the lock: " + x));

        TestContext.Current.TestOutputHelper?.WriteLine("PostgreSQL {0}: lists and the regular sweep behind the lock in {1:0} ms", server.ServerVersion, clock.Elapsed.TotalMilliseconds);

        await held.RollbackAsync(token);
        Report(server, problems);
    }

    /// <summary>
    /// The gate table against each server's own catalog: every feature that can be seen in the catalog is present exactly
    /// from the version <see cref="PostgresFeatures" /> says - which is also what proves the 19 block on 19's release
    /// candidate - and every feature that cannot is named here as such, so a new row must say which it is.
    /// </summary>
    [PostgresTheory]
    [MemberData(nameof(PostgresVersionMatrix.All), MemberType = typeof(PostgresVersionMatrix))]
    public async Task The_gate_table_agrees_with_each_servers_catalog(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        await using NpgsqlConnection connection = await server.OpenAsync(cancellationToken: TestContext.Current.CancellationToken);
        List<string> problems = [];

        foreach (PostgresFeatureGate gate in PostgresFeatures.Gates)
        {
            if (Unprobed.Contains(gate.Feature))
            {
                continue;
            }

            bool present = await PresentAsync(connection, gate.Feature);
            bool expected = PostgresFeatures.Has(gate.Feature, server.VersionNumber);

            if (present != expected)
            {
                problems.Add($"{gate.Feature}: the gate says {(expected ? "present" : "absent")} from {gate.Since}, and PostgreSQL {server.ServerVersion} has it {(present ? "present" : "absent")}");
            }
        }

        Report(server, problems);
    }

    /// <summary>
    /// 1.1: 19 is a supported leg on its release candidate (it fails a run), 14 has left, and a leg is a preview only when it
    /// says so - never because of what its tag looks like.
    /// </summary>
    [Fact]
    public void The_matrix_is_15_to_19_and_only_a_leg_that_says_so_is_a_preview()
    {
        PostgresVersionMatrix.Versions.Select(static x => x.Major).Should().Equal(15, 16, 17, 18, 19);
        PostgresVersionMatrix.Versions.Should().OnlyContain(static x => !x.Preview, "19's release candidate is a supported leg, not a preview");
        PostgresVersionMatrix.Versions.Single(static x => x.Major == 19).Tag.Should().Be("19rc2-alpine");

        new MatrixVersion(19, "postgres:19rc2-alpine").Preview.Should().BeFalse("a release candidate's tag does not make a leg a preview");
        new MatrixVersion(19, "postgres:19rc2-alpine", Preview: true).Preview.Should().BeTrue("a leg says so itself");
    }

    /// <summary>
    /// The no-DDL assertion's anti-vacuity half, no database: it passes for the same objects, and refuses a fingerprint that
    /// gained one or lost one, naming each - a role made and dropped beside the sweep is the "dropped" W5's CI saw.
    /// </summary>
    [Fact]
    public void The_no_DDL_assertion_names_what_was_created_and_what_was_dropped()
    {
        HashSet<string> before = ["schema:store", "role:app", "role:s2_expiring_run"];
        HashSet<string> after = ["schema:store", "role:app", "relation:store.t:r"];

        MatrixServer.AssertUnchanged(before, new HashSet<string>(before, StringComparer.Ordinal), "nothing changed");

        Action changed = () => MatrixServer.AssertUnchanged(before, after, "a read path creates and drops nothing");

        changed.Should().Throw<Exception>().Which.Message.Should()
            .Contain("created relation:store.t:r").And.Contain("dropped role:s2_expiring_run");
    }

    [Fact]
    public void Every_feature_is_probed_against_the_catalog_or_named_as_one_that_cannot_be()
    {
        PostgresFeatures.Gates.Select(static x => x.Feature).Should().OnlyContain(
            static x => Unprobed.Contains(x) || Probes.ContainsKey(x),
            "a new gate row says how the matrix proves it, or that it cannot");
        Unprobed.Should().NotIntersectWith(Probes.Keys);
    }

    /// <summary>
    /// The features no catalog read can show: a JIT plan's shape, which needs a plan costly enough to compile. What one
    /// statement locks, and how many of its locks take the fast path, are read from <c>pg_locks</c> by the statement itself
    /// (W5-B1 review F11): its own locks are taken while it is parsed and planned, before it reads them.
    /// </summary>
    private static readonly HashSet<PostgresFeature> Unprobed =
    [
        PostgresFeature.ExplainGenerationObject,

        // Seen only on a column that is one: Pg18SurfacingLiveTests makes a virtual generated column, in a database of its own,
        // on every leg - read as virtual from 18, a syntax error below it.
        PostgresFeature.VirtualGeneratedColumns,
    ];

    /// <summary>
    /// Twenty-five non-shared catalogs, each named in a sublink so the statement takes an <c>AccessShareLock</c> on every one -
    /// weak locks on relations of this database, which take the fast path while a slot is free: 16 slots a backend up to 17,
    /// and from 18 the smallest power of two at or above <c>max_locks_per_transaction</c> (64 on these servers, 128 on 19).
    /// </summary>
    private static readonly string FastPathProbe =
        // Relation locks only: the transaction's own virtualxid lock is shown as fastpath too, and would make 16 read as 17.
        "select (select pg_catalog.count(*) from pg_catalog.pg_locks l where l.pid = pg_catalog.pg_backend_pid() and l.fastpath and l.locktype = 'relation') > 16 where "
        + string.Join(
            " or ",
            new[]
            {
                "pg_class", "pg_attribute", "pg_type", "pg_proc", "pg_namespace", "pg_index", "pg_constraint", "pg_depend",
                "pg_description", "pg_attrdef", "pg_trigger", "pg_rewrite", "pg_inherits", "pg_statistic", "pg_am", "pg_amop",
                "pg_amproc", "pg_opclass", "pg_opfamily", "pg_operator", "pg_cast", "pg_collation", "pg_conversion",
                "pg_language", "pg_aggregate",
            }.Select(static x => "exists (select 1 from pg_catalog." + x + ")"));

    /// <summary>How the matrix sees each feature, as one boolean query; the null ones are answered in code.</summary>
    private static readonly Dictionary<PostgresFeature, string?> Probes = new()
    {
        [PostgresFeature.StatementsInfo] = Relation("public.pg_stat_statements_info"),
        [PostgresFeature.StatementsToplevel] = Column("public.pg_stat_statements", "toplevel"),
        [PostgresFeature.ActivityQueryId] = Column("pg_catalog.pg_stat_activity", "query_id"),
        [PostgresFeature.PgStatWal] = Relation("pg_catalog.pg_stat_wal"),
        [PostgresFeature.ReplicationSlotStats] = Relation("pg_catalog.pg_stat_replication_slots"),
        [PostgresFeature.WalReplayPauseState] = Function("pg_get_wal_replay_pause_state"),
        [PostgresFeature.LocksWaitStart] = Column("pg_catalog.pg_locks", "waitstart"),
        [PostgresFeature.DatabaseSessionCounters] = Column("pg_catalog.pg_stat_database", "sessions"),
        [PostgresFeature.VacuumFailsafeAge] = Setting("vacuum_failsafe_age"),
        [PostgresFeature.DatabaseOwnerRole] = Role("pg_database_owner"),
        [PostgresFeature.ReadAllDataRole] = Role("pg_read_all_data"),
        [PostgresFeature.ReltuplesUnknownIsMinusOne] = "select c.reltuples = -1 from pg_catalog.pg_class c where c.oid = 'store.l'::pg_catalog.regclass",
        [PostgresFeature.StatementsJit] = Column("public.pg_stat_statements", "jit_functions"),
        [PostgresFeature.ForceNextFlush] = Function("pg_stat_force_next_flush"),

        // A fresh server's database counters were never reset: 14's collector still stamped the time, 15 leaves it null.
        [PostgresFeature.DatabaseStatsResetNullAfterCrash] =
            "select d.stats_reset is null from pg_catalog.pg_stat_database d where d.datname = pg_catalog.current_database()",
        [PostgresFeature.PublicSchemaOwnedByDatabaseOwner] =
            "select n.nspowner = 'pg_database_owner'::pg_catalog.regrole from pg_catalog.pg_namespace n where n.nspname = 'public'",
        [PostgresFeature.PgStatIo] = Relation("pg_catalog.pg_stat_io"),
        [PostgresFeature.LastScanColumns] = Column("pg_catalog.pg_stat_all_tables", "last_seq_scan"),
        [PostgresFeature.NewPageUpdates] = Column("pg_catalog.pg_stat_all_tables", "n_tup_newpage_upd"),
        [PostgresFeature.ExplainGenericPlan] = null,
        [PostgresFeature.SlotConflicting] = Column("pg_catalog.pg_replication_slots", "conflicting"),
        [PostgresFeature.ReservedConnections] = Setting("reserved_connections"),
        [PostgresFeature.PgStatCheckpointer] = Relation("pg_catalog.pg_stat_checkpointer"),
        [PostgresFeature.SlotInactiveSince] = Column("pg_catalog.pg_replication_slots", "inactive_since"),
        [PostgresFeature.ProgressIndexesTotal] = Column("pg_catalog.pg_stat_progress_vacuum", "indexes_total"),
        [PostgresFeature.StatementsSharedBlkTimeNames] = Column("public.pg_stat_statements", "shared_blk_read_time"),
        [PostgresFeature.WaitEventsView] = Relation("pg_catalog.pg_wait_events"),
        [PostgresFeature.MaintainRole] = Role("pg_maintain"),
        [PostgresFeature.TransactionTimeout] = Setting("transaction_timeout"),
        [PostgresFeature.HugePagesStatus] = Setting("huge_pages_status"),
        [PostgresFeature.RelAllFrozen] = Column("pg_catalog.pg_class", "relallfrozen"),
        [PostgresFeature.VacuumMaxThreshold] = Setting("autovacuum_vacuum_max_threshold"),
        [PostgresFeature.PgStatIoBytes] = Column("pg_catalog.pg_stat_io", "read_bytes"),
        [PostgresFeature.PgStatIoWal] = "select not " + Column("pg_catalog.pg_stat_wal", "wal_write")[7..],
        [PostgresFeature.CheckpointerNumDone] = Column("pg_catalog.pg_stat_checkpointer", "num_done"),
        [PostgresFeature.NotNullConstraints] =
            "select exists (select 1 from pg_catalog.pg_constraint k where k.conrelid = 'store.child'::pg_catalog.regclass and k.contype = 'n')",
        [PostgresFeature.SequencesViewLocksAll] =
            "select pg_catalog.pg_get_viewdef('pg_catalog.pg_sequences'::pg_catalog.regclass) not like '%has_sequence_privilege%'",
        [PostgresFeature.ExplainFractionalRows] = null,
        [PostgresFeature.ExplainBuffersByDefault] = null,
        [PostgresFeature.ExplainMemory] = null,
        [PostgresFeature.ExplainSerialize] = null,
        [PostgresFeature.IdleSlotTimeout] = Setting("idle_replication_slot_timeout"),
        [PostgresFeature.ChecksumsDefaultOn] = "select pg_catalog.current_setting('data_checksums') = 'on'",
        [PostgresFeature.TotalVacuumTime] = Column("pg_catalog.pg_stat_all_tables", "total_vacuum_time"),
        [PostgresFeature.StatsResetPerTable] = Column("pg_catalog.pg_stat_all_tables", "stats_reset"),
        [PostgresFeature.AutovacuumScores] = Relation("pg_catalog.pg_stat_autovacuum_scores"),
        [PostgresFeature.MultixactStats] = Function("pg_get_multixact_stats"),
        [PostgresFeature.PgStatLock] = Relation("pg_catalog.pg_stat_lock"),
        [PostgresFeature.JitOffByDefault] = "select coalesce((select s.boot_val = 'off' from pg_catalog.pg_settings s where s.name = 'jit'), false)",
        [PostgresFeature.MaxLocksDefault128] = "select (select s.boot_val from pg_catalog.pg_settings s where s.name = 'max_locks_per_transaction') = '128'",

        // W5-B1: an unpruned read of store.r locks its partitioned index r_id too from 16 (B0's 601 against 603), and the
        // statement's own locks are held by the time it reads pg_locks.
        [PostgresFeature.PartitionedIndexLocks] =
            "select (select pg_catalog.count(*) from store.r where id = 1) >= 0 and exists (select 1 from pg_catalog.pg_locks l "
            + "join pg_catalog.pg_class c on c.oid = l.relation where l.pid = pg_catalog.pg_backend_pid() and c.relkind = 'I')",
        [PostgresFeature.FastPathSlotsFromMaxLocks] = FastPathProbe,
        [PostgresFeature.TemporalConstraints] = Column("pg_catalog.pg_constraint", "conperiod"),
        [PostgresFeature.BackendIo] = Function("pg_stat_get_backend_io"),
        [PostgresFeature.StatementsParallelWorkers] = Column("public.pg_stat_statements", "parallel_workers_launched"),
        [PostgresFeature.WaitTypeBufferRenamed] = null,
        [PostgresFeature.SubscriptionSyncTableErrorCount] = Column("pg_catalog.pg_stat_subscription_stats", "sync_table_error_count"),
        [PostgresFeature.AutoanalyzeLogDuration] = Setting("log_autoanalyze_min_duration"),
    };

    private static async Task<bool> PresentAsync(NpgsqlConnection connection, PostgresFeature feature)
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        switch (feature)
        {
            case PostgresFeature.ExplainGenericPlan:
                // No $1: Npgsql's extended protocol would bind no value to it. Below 16 the option itself is 42601.
                return await SucceedsAsync(connection, "explain (generic_plan) select * from store.child where id = 1");

            case PostgresFeature.ExplainMemory:
                // Below 17 the option itself is 42601.
                return await SucceedsAsync(connection, "explain (memory) select * from store.child where id = 1");

            case PostgresFeature.ExplainSerialize:
                return await SucceedsAsync(connection, "explain (analyze, serialize) select * from store.child where id = 1");

            case PostgresFeature.ExplainFractionalRows:
                return (await ExplainAsync(connection)).Contains("\"Actual Rows\": 1.00", StringComparison.Ordinal);

            case PostgresFeature.ExplainBuffersByDefault:
                return (await ExplainAsync(connection)).Contains("\"Shared Hit Blocks\"", StringComparison.Ordinal);

            case PostgresFeature.WaitTypeBufferRenamed:
                return await ScalarAsync(connection, Relation("pg_catalog.pg_wait_events"))
                    && await ScalarAsync(connection, "select exists (select 1 from pg_catalog.pg_wait_events w where w.type = 'Buffer')");

            default:
                return await ScalarAsync(connection, Probes[feature]!);
        }

        async Task<bool> SucceedsAsync(NpgsqlConnection c, string sql)
        {
            await using NpgsqlCommand command = new(sql, c);

            try
            {
                await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token))
                {
                }

                return true;
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.SyntaxError)
            {
                return false;
            }
        }

        async Task<string> ExplainAsync(NpgsqlConnection c)
        {
            await using NpgsqlCommand command = new("explain (analyze, format json) select 1 from store.child where id = 1", c);
            return Convert.ToString(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) ?? string.Empty;
        }
    }

    private static async Task<bool> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand command = new(sql, connection);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) is true;
    }

    private static string Relation(string name) => "select pg_catalog.to_regclass('" + name + "') is not null";

    private static string Column(string relation, string column) =>
        "select exists (select 1 from pg_catalog.pg_attribute a where a.attrelid = pg_catalog.to_regclass('" + relation + "') and a.attname = '" + column + "' and not a.attisdropped)";

    private static string Function(string name) => "select exists (select 1 from pg_catalog.pg_proc p where p.proname = '" + name + "')";

    private static string Setting(string name) => "select exists (select 1 from pg_catalog.pg_settings s where s.name = '" + name + "')";

    private static string Role(string name) => "select exists (select 1 from pg_catalog.pg_roles r where r.rolname = '" + name + "')";

    private static string Describe(Exception failure) => failure switch
    {
        PostgresException postgres => postgres.SqlState + " " + postgres.MessageText,
        _ => failure.GetType().Name + ": " + failure.Message + (failure.InnerException is PostgresException inner ? " (" + inner.SqlState + " " + inner.MessageText + ")" : string.Empty),
    };

    /// <summary>Fails with every problem - or, on the preview leg, reports them and skips (it never fails a run).</summary>
    private static void Report(MatrixServer server, List<string> problems)
    {
        if (problems.Count == 0)
        {
            return;
        }

        string text = "PostgreSQL " + server.ServerVersion + " (" + server.Version.Image + "):\n" + string.Join("\n", problems);

        if (server.Version.Preview)
        {
            TestContext.Current.TestOutputHelper?.WriteLine("Preview leg findings - {0}", text);
            Assert.Skip("Preview leg (" + server.Version.Image + "), reported and not failed: " + text);
        }

        problems.Should().BeEmpty(text);
    }
}
