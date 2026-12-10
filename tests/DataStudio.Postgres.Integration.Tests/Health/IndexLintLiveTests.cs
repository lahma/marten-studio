using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;

namespace DataStudio.Postgres.Integration.Tests.Health;

/// <summary>
/// W5-B1's checks on a plain database, through the Postgres module's whole-database table source: T15 (a foreign key no index
/// covers), T19 (partitions against the lock table), T20 (range partitions running out), T25 (a bloated index) and T26 (an
/// integer key running out) each made to fire with plain SQL in the test's own schema, and all of them quiet on healthy
/// tables - with a sweep that locks nothing it lists and writes nothing.
/// </summary>
/// <remarks>
/// The shared fixture is <c>postgres:17-alpine</c> with the server's defaults - <c>max_locks_per_transaction = 64</c>,
/// <c>max_connections = 100</c> - which is what T19's numbers below are. Every write ends with a forced statistics flush.
/// T25's test alone has a database of its own: its <c>VACUUM</c> must remove the deleted rows' index entries, and any session
/// of the same database with an older snapshot keeps them.
/// </remarks>
public class IndexLintLiveTests(PostgresFixture postgres)
{
    private static readonly string[] LintCodes = ["T15", "T19", "T20", "T25", "T26"];

    /// <summary>The studio's clock: 2026-10-26, so a monthly range that ended on 2026-10-01 has run out.</summary>
    private static readonly DateTimeOffset Start = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);

    private static readonly StudioScope Scope = new("default", "default", null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [PostgresFact]
    [HealthFires("T15")]
    public async Task A_foreign_key_on_a_table_of_8_MiB_with_no_index_leading_with_it_is_T15_with_a_concurrent_index()
    {
        const string schema = "ps_lint_t15";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t15.parent (id int primary key)",
            "create table ps_lint_t15.child (id int primary key, parent_id int not null references ps_lint_t15.parent (id), note text not null)",
            "insert into ps_lint_t15.parent select g from generate_series(1, 1000) g",
            "insert into ps_lint_t15.child select g, 1 + g % 1000, 'note ' || g from generate_series(1, 250000) g");

        // #177: an index whose predicate is anything but IS NOT NULL of the key may leave out rows the lookup must find (WHERE NOT deleted does).
        await ExecuteAsync(
            "create table ps_lint_t15.soft_child (id int primary key, parent_id int not null references ps_lint_t15.parent (id), deleted bool not null, note text not null)",
            "create index soft_child_live_by_parent on ps_lint_t15.soft_child (parent_id) where not deleted",
            "insert into ps_lint_t15.soft_child select g, 1 + g % 1000, g % 50 = 0, 'note ' || g from generate_series(1, 250000) g");

        // ANALYZE sets relpages, which the check sizes the table by.
        await ExecuteAsync("analyze ps_lint_t15.child", "analyze ps_lint_t15.parent", "analyze ps_lint_t15.soft_child");

        HealthReportFinding finding = OnTable(await ReportAsync(host), "T15", schema + ".child").Should().ContainSingle().Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Finding.Subject.Should().Be(schema + ".child.child_parent_id_fkey");
        finding.Evidence.Should().Contain(new HealthEvidence("References", schema + ".parent (id)"));
        finding.Finding.GatedSchemas.Should().BeEmpty("both ends are in the browsable schema");
        finding.Finding.Remedy!.Code.Should().Be("CREATE INDEX CONCURRENTLY ON \"ps_lint_t15\".\"child\" (\"parent_id\");");

        // #180: the evidence says over what period the deletes were counted - the guard's age, or that the counters look reset on a fresh server.
        finding.Evidence.Single(static x => x.Label == "Deletes from the referenced table").Value
            .Should().MatchRegex(@"since .*(under a minute|\d+ min|\d+ h|\d+ days)|since the counters were reset \(", "never a bare 'since the counters began'");

        HealthReportFinding soft = OnTable(await ReportAsync(host), "T15", schema + ".soft_child").Should().ContainSingle().Subject;
        soft.Severity.Should().Be(HealthSeverity.Warning);
        soft.Finding.Variant.Should().Be("uncovered", "WHERE NOT deleted is not an IS NOT NULL of the key: that index does not serve every lookup");

        (await BrowserCoveredAsync(schema, "soft_child")).Should().BeFalse("the Keys badge judges it as T15 does");
        (await BrowserCoveredAsync(schema, "child")).Should().BeFalse();
        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    [PostgresFact]
    [HealthFires("T19")]
    public async Task Two_hundred_partitions_of_two_indexes_each_are_more_locks_than_max_locks_per_transaction_and_T19()
    {
        const string schema = "ps_lint_t19";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t19.measures (k int not null, a int, b int) partition by list (k)",
            "create index measures_by_a on ps_lint_t19.measures (a)",
            "create index measures_by_b on ps_lint_t19.measures (b)",
            "do $$ begin for i in 1..200 loop execute pg_catalog.format('create table ps_lint_t19.measures_%s partition of ps_lint_t19.measures for values in (%s)', i, i); end loop; end $$");

        HealthReportFinding finding = OnTable(await ReportAsync(host), "T19", schema + ".measures").Should().ContainSingle().Subject;
        finding.Severity.Should().Be(HealthSeverity.Info, "603 locks are past 64 a transaction, and far from the 6,400 the server holds");
        finding.Finding.Variant.Should().Be("per-transaction");
        finding.Evidence.Should().Contain(static x => x.Label == "Locks one unpruned query takes" && x.Value.EndsWith("= 603", StringComparison.Ordinal),
            "1 + 200 partitions + 400 partition indexes + 2 partitioned indexes (16+)");
        finding.Finding.Remedy!.Kind.Should().Be(HealthRemedyKind.ServerSetting);
        finding.Finding.Remedy.Code.Should().EndWith("max_locks_per_transaction = 1024");
    }

    [PostgresFact]
    [HealthFires("T20")]
    public async Task A_monthly_range_that_ended_with_no_default_is_a_critical_T20_and_rows_in_a_default_a_warning()
    {
        const string schema = "ps_lint_t20";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t20.events (at timestamptz not null, v int) partition by range (at)",
            "create table ps_lint_t20.events_2026_08 partition of ps_lint_t20.events for values from ('2026-08-01 00:00+00') to ('2026-09-01 00:00+00')",
            "create table ps_lint_t20.events_2026_09 partition of ps_lint_t20.events for values from ('2026-09-01 00:00+00') to ('2026-10-01 00:00+00')",
            "create table ps_lint_t20.readings (at date not null, v int) partition by range (at)",
            "create table ps_lint_t20.readings_2026_12 partition of ps_lint_t20.readings for values from ('2026-12-01') to ('2027-01-01')",
            "create table ps_lint_t20.readings_default partition of ps_lint_t20.readings default",
            "insert into ps_lint_t20.readings select date '2027-02-01' + g % 20, g from generate_series(1, 500) g");
        await ExecuteAsync("analyze ps_lint_t20.readings");

        HealthReport report = await ReportAsync(host);

        HealthReportFinding runningOut = OnTable(report, "T20", schema + ".events").Should().ContainSingle().Subject;
        runningOut.Severity.Should().Be(HealthSeverity.Critical, "no DEFAULT partition: an insert for October fails");
        runningOut.Finding.Variant.Should().Be(RangePartitionsCheck.RunningOutVariant);
        runningOut.Finding.Title.Should().Contain("ran out at 2026-10-01 00:00:00 UTC");
        runningOut.Finding.Remedy!.Code.Should().Be(
            "CREATE TABLE \"ps_lint_t20\".\"events_p20261001\" PARTITION OF \"ps_lint_t20\".\"events\" FOR VALUES FROM ('2026-10-01 00:00:00+00') TO ('2026-11-01 00:00:00+00');",
            "a calendar month on from the newest bound, read from the catalog without opening a partition");

        HealthReportFinding defaults = OnTable(report, "T20", schema + ".readings").Should().ContainSingle().Subject;
        defaults.Finding.Variant.Should().Be(RangePartitionsCheck.DefaultRowsVariant, "the newest bound is 67 days ahead, but 500 rows found no range");
        defaults.Severity.Should().Be(HealthSeverity.Warning);
        defaults.Finding.Remedy.Should().BeNull();
    }

    [PostgresFact]
    [HealthFires("T25")]
    public async Task A_primary_key_index_left_at_its_size_by_deleting_almost_every_row_is_a_T25_warning_with_a_concurrent_reindex()
    {
        const string schema = "ps_lint_t25";

        // A database of its own, not a schema of the shared one. VACUUM removes a deleted row's index entries only once no
        // session of the table's database can still see the row (PostgreSQL 14 and later count that database's sessions
        // alone), and in the shared database other classes run beside this one, some holding a snapshot or a transaction id
        // - an ACCESS EXCLUSIVE lock takes one - for seconds. A VACUUM in that window removes nothing and leaves the index's
        // catalog row as the empty table's CREATE left it, one page and no entries, so T25 is rightly quiet (FLK-T25).
        string database = await postgres.CreateDatabaseAsync(schema, Token);
        await ExecuteInAsync(database, "create schema ps_lint_t25");
        await using StudioHost host = Host(database, schema);

        // 3.5 million int4 entries make a pkey of about 75 MiB (22.6 bytes an entry, measured on 17); deleting 39 rows in 40
        // and vacuuming leaves the pages and 87,500 entries - some 900 bytes an entry, past the issue's 640. Autovacuum is
        // off for the table, so the VACUUM below is the only one: an autovacuum worker that came for the insert would hold
        // pages and the table's lock while it ran.
        await ExecuteInAsync(
            database,
            "create table ps_lint_t25.ledger (id int primary key) with (autovacuum_enabled = false)",
            "insert into ps_lint_t25.ledger select g from generate_series(1, 3500000) g");
        await ExecuteInAsync(database, "delete from ps_lint_t25.ledger where id % 40 <> 0");

        // FREEZE, which makes the VACUUM aggressive and so a VACUUM that waits for a page's cleanup lock instead of skipping
        // the page. A plain VACUUM skips a heap page another backend has pinned for that instant - the checkpointer or the
        // background writer writing out the pages the delete just dirtied, on a CI disk - and the deleted rows on it stay in
        // the index: "tuples missed: 220 dead from 1 pages not removed due to cleanup lock contention" for each page, and a
        // pkey that read 100,060 here, 12,560 past the live rows' 87,500 (issue #27). Reproduced and measured on 17 with one
        // pinned page: a plain VACUUM leaves its 220, VACUUM (FREEZE) waits for the pin and removes every one.
        await ExecuteInAsync(database, "vacuum (freeze) ps_lint_t25.ledger");

        // The precondition, read where T25 reads it: the index's own reltuples, which only a VACUUM that removed entries writes.
        // With every page cleaned it is the 87,500 live rows' alone. T25's line is some 122,800.
        (await ScalarInAsync(database, "select c.reltuples::int8 from pg_catalog.pg_class c where c.oid = 'ps_lint_t25.ledger_pkey'::pg_catalog.regclass"))
            .Should().BeInRange(87_500, 100_000, "VACUUM removes the deleted rows' index entries once no session of this database can still see the rows");

        HealthReportFinding finding = OnTable(await ReportAsync(host), "T25", schema + ".ledger").Should().ContainSingle().Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Finding.Variant.Should().Be(BloatedIndexCheck.IssueRuleVariant);
        finding.Finding.Subject.Should().Be(schema + ".ledger.ledger_pkey");
        finding.Finding.Remedy!.Code.Should().Be("REINDEX INDEX CONCURRENTLY \"ps_lint_t25\".\"ledger_pkey\";");
    }

    [PostgresFact]
    [HealthFires("T26")]
    public async Task An_int4_identity_seventy_percent_through_its_range_is_a_T26_warning_that_widens_the_column()
    {
        const string schema = "ps_lint_t26";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t26.tickets (id int generated by default as identity primary key, note text)",
            "alter table ps_lint_t26.tickets alter column id restart with 1500000000",
            "insert into ps_lint_t26.tickets (note) select 'n' || g from generate_series(1, 1000) g");
        await ExecuteAsync("analyze ps_lint_t26.tickets");

        HealthReportFinding finding = OnTable(await ReportAsync(host), "T26", schema + ".tickets").Should().ContainSingle().Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning, "1,500,000,999 is 70% of 2,147,483,647");
        finding.Finding.Subject.Should().Be(schema + ".tickets.id");
        finding.Finding.Variant.Should().Be("column");
        finding.Finding.Remedy!.Code.Should().Be("ALTER TABLE \"ps_lint_t26\".\"tickets\" ALTER COLUMN \"id\" TYPE bigint;",
            "an identity column's sequence follows the column's type");
    }

    /// <summary>
    /// A covered foreign key on a table past T15's size, three months of a range ahead with an empty default, a small
    /// partitioned table, a young identity and a dense index: quiet on every W5-B1 check, by checks that looked - and the
    /// sweep that looked locked nothing it listed and wrote nothing.
    /// </summary>
    [PostgresFact]
    [HealthQuiet("T15")]
    [HealthQuiet("T19")]
    [HealthQuiet("T20")]
    [HealthQuiet("T25")]
    [HealthQuiet("T26")]
    public async Task Covered_keys_a_range_kept_ahead_and_young_keys_are_quiet_and_the_sweep_locks_and_writes_nothing()
    {
        const string schema = "ps_lint_quiet";
        HealthSweepProbe probe = new(postgres);
        await using StudioHost host = await HostAsync(schema, probe);

        await ExecuteAsync(
            "create table ps_lint_quiet.parent (id int generated always as identity primary key, name text)",
            "create table ps_lint_quiet.child (id int primary key, parent_id int not null references ps_lint_quiet.parent (id), note text not null)",
            "create index child_by_parent on ps_lint_quiet.child (parent_id)",
            "create table ps_lint_quiet.sparse_child (id int primary key, parent_id int references ps_lint_quiet.parent (id), note text not null)",
            "create index sparse_child_by_parent on ps_lint_quiet.sparse_child (parent_id) where parent_id is not null",
            "insert into ps_lint_quiet.parent (name) select 'p' || g from generate_series(1, 1000) g",
            "insert into ps_lint_quiet.child select g, 1 + g % 1000, 'note ' || g from generate_series(1, 250000) g",
            "insert into ps_lint_quiet.sparse_child select g, case when g % 10 = 0 then 1 + g % 1000 end, 'note ' || g from generate_series(1, 250000) g",
            "create table ps_lint_quiet.events (at timestamptz not null, v int) partition by range (at)",
            "create index events_by_v on ps_lint_quiet.events (v)",
            "create table ps_lint_quiet.events_2026_10 partition of ps_lint_quiet.events for values from ('2026-10-01 00:00+00') to ('2026-11-01 00:00+00')",
            "create table ps_lint_quiet.events_2026_11 partition of ps_lint_quiet.events for values from ('2026-11-01 00:00+00') to ('2026-12-01 00:00+00')",
            "create table ps_lint_quiet.events_2026_12 partition of ps_lint_quiet.events for values from ('2026-12-01 00:00+00') to ('2027-01-01 00:00+00')",
            "create table ps_lint_quiet.events_default partition of ps_lint_quiet.events default");

        // T25 judges a dense index past its 64 MiB line - (id) INCLUDE (payload), whose leaf entries carry the payload: counted
        // by the key alone it would read as some six times bloated (W5-B1 review F4 and F6).
        await ExecuteAsync(
            "create table ps_lint_quiet.ledger (id int primary key, payload text not null)",
            "create index ledger_by_id_inc on ps_lint_quiet.ledger (id) include (payload)",
            "insert into ps_lint_quiet.ledger select g, pg_catalog.repeat('p', 90) || g from pg_catalog.generate_series(1, 600000) g");
        await ExecuteAsync("analyze ps_lint_quiet.parent", "analyze ps_lint_quiet.child", "analyze ps_lint_quiet.sparse_child", "analyze ps_lint_quiet.events", "analyze ps_lint_quiet.ledger");
        (await ScalarAsync("select c.relpages::bigint * 8192 from pg_catalog.pg_class c where c.oid = 'ps_lint_quiet.sparse_child'::pg_catalog.regclass"))
            .Should().BeGreaterThanOrEqualTo(UnindexedForeignKeyCheck.MinTableBytes, "the key is on a table T15 judges, 90% of it NULL, with an index that skips them");

        // #177: Postgres itself uses the partial index for the referential check's lookup, a generic plan included.
        (await BrowserCoveredAsync(schema, "sparse_child")).Should().BeTrue("the Keys badge counts it as T15 does");
        (await GenericLookupPlanAsync("ps_lint_quiet.sparse_child", "int")).Should().Contain("sparse_child_by_parent",
            "the lookup's strict = proves parent_id IS NOT NULL, so the planner reads the partial index");
        (await ScalarAsync("select pg_catalog.pg_relation_size('ps_lint_quiet.ledger_by_id_inc'::pg_catalog.regclass)"))
            .Should().BeGreaterThanOrEqualTo(BloatedIndexCheck.MinIndexBytes, "the dense index is one T25 judges");

        IReadOnlySet<string> before = await HealthSweepProbe.SnapshotAsync(postgres, schema);

        HealthReport report = await ReportAsync(host);

        IReadOnlyList<HealthReportFinding> ours = [.. report.Findings.Where(x =>
            LintCodes.Contains(x.Code) && x.Finding.Subject?.StartsWith(schema + ".", StringComparison.Ordinal) == true)];
        ours.Should().BeEmpty(string.Join(" | ", ours.Select(static x => x.Code + " " + x.Finding.Subject + ": " + x.Finding.Title)));

        foreach (string code in LintCodes)
        {
            HealthCheckStatus status = report.Checks.Single(x => x.Code == code);
            status.Outcome.Should().Be(HealthCheckOutcome.Checked, "{0} is quiet because it looked, not because it did not run: {1}", code, status.Problem);
        }

        probe.StatementsObserved.Should().BePositive();
        probe.BeyondCatalogReads.Should().BeEmpty("a sweep locks nothing it lists (D27)");
        (await HealthSweepProbe.SnapshotAsync(postgres, schema)).Should().BeEquivalentTo(before, "a sweep writes nothing");
        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// #179: the lookup compares in the referencing column's own collation and casts it to the referenced column's type when
    /// the two differ, and Postgres itself - a generic plan of its own statement, rolled back - agrees with the rule: an index
    /// <c>(code COLLATE "C")</c> on a default-collation column and an index on an <c>int</c> column pointing at <c>numeric</c>
    /// are read as a whole table by the lookup, so T15 reports both and the Keys badge says not covered.
    /// </summary>
    [PostgresFact]
    [HealthFires("T15")]
    public async Task An_index_in_another_collation_and_an_index_on_a_column_the_lookup_casts_are_T15_and_not_covered()
    {
        const string schema = "ps_lint_t15_179";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t15_179.tparent (code text primary key)",
            "create table ps_lint_t15_179.c_child (id int primary key, code text not null references ps_lint_t15_179.tparent (code), note text not null)",
            "create index c_child_code_c on ps_lint_t15_179.c_child (code collate \"C\")",
            "create table ps_lint_t15_179.nparent (id numeric primary key)",
            "create table ps_lint_t15_179.n_child (id int primary key, parent_id int not null references ps_lint_t15_179.nparent (id), note text not null)",
            "create index n_child_parent on ps_lint_t15_179.n_child (parent_id)",
            "insert into ps_lint_t15_179.tparent select 'code ' || g from generate_series(1, 1000) g",
            "insert into ps_lint_t15_179.nparent select g from generate_series(1, 1000) g",
            "insert into ps_lint_t15_179.c_child select g, 'code ' || (1 + g % 1000), 'note ' || g from generate_series(1, 250000) g",
            "insert into ps_lint_t15_179.n_child select g, 1 + g % 1000, 'note ' || g from generate_series(1, 250000) g");
        await ExecuteAsync("analyze ps_lint_t15_179.tparent", "analyze ps_lint_t15_179.nparent", "analyze ps_lint_t15_179.c_child", "analyze ps_lint_t15_179.n_child");

        HealthReport report = await ReportAsync(host);

        HealthReportFinding collation = OnTable(report, "T15", schema + ".c_child").Should().ContainSingle().Subject;
        collation.Finding.Variant.Should().Be("uncovered", "the planner uses an index column only in the column's own collation");
        (await BrowserCoveredAsync(schema, "c_child")).Should().BeFalse("the Keys badge judges it as T15 does");
        (await GenericLookupPlanAsync(schema + ".c_child", "text", "code")).Should().NotContain("c_child_code_c").And.Contain("Seq Scan");

        HealthReportFinding cast = OnTable(report, "T15", schema + ".n_child").Should().ContainSingle().Subject;
        cast.Finding.Variant.Should().Be("uncovered");
        cast.Evidence.Should().Contain(new HealthEvidence("Compared as", "parent_id as numeric (the lookup casts it to the referenced column's type)"));
        cast.Finding.Remedy.Should().BeNull("an index on the column does not serve a lookup that casts it");
        (await BrowserCoveredAsync(schema, "n_child")).Should().BeFalse();
        (await GenericLookupPlanAsync(schema + ".n_child", "numeric")).Should().NotContain("n_child_parent").And.Contain("Seq Scan");

        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// #179's other side, as Postgres runs it: an index in the column's own collation (<c>COLLATE "default"</c>), an
    /// <c>int</c> column pointing at <c>bigint</c> and a <c>varchar</c> column pointing at <c>text</c> are served, so T15 is
    /// quiet and the Keys badge says covered.
    /// </summary>
    [PostgresFact]
    [HealthQuiet("T15")]
    public async Task An_index_in_the_columns_own_collation_and_a_lookup_that_needs_no_function_cast_are_covered_and_quiet()
    {
        const string schema = "ps_lint_t15_179_ok";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t15_179_ok.tparent (code text primary key)",
            "create table ps_lint_t15_179_ok.c_child (id int primary key, code text not null references ps_lint_t15_179_ok.tparent (code), note text not null)",
            "create index c_child_code_default on ps_lint_t15_179_ok.c_child (code collate \"default\")",
            "create table ps_lint_t15_179_ok.bparent (id bigint primary key)",
            "create table ps_lint_t15_179_ok.b_child (id int primary key, parent_id int not null references ps_lint_t15_179_ok.bparent (id), note text not null)",
            "create index b_child_parent on ps_lint_t15_179_ok.b_child (parent_id)",
            "create table ps_lint_t15_179_ok.vchild (id int primary key, code varchar not null references ps_lint_t15_179_ok.tparent (code), note text not null)",
            "create index vchild_code on ps_lint_t15_179_ok.vchild (code)",
            "insert into ps_lint_t15_179_ok.tparent select 'code ' || g from generate_series(1, 1000) g",
            "insert into ps_lint_t15_179_ok.bparent select g from generate_series(1, 1000) g",
            "insert into ps_lint_t15_179_ok.c_child select g, 'code ' || (1 + g % 1000), 'note ' || g from generate_series(1, 250000) g",
            "insert into ps_lint_t15_179_ok.b_child select g, 1 + g % 1000, 'note ' || g from generate_series(1, 250000) g",
            "insert into ps_lint_t15_179_ok.vchild select g, 'code ' || (1 + g % 1000), 'note ' || g from generate_series(1, 250000) g");
        await ExecuteAsync("analyze ps_lint_t15_179_ok.tparent", "analyze ps_lint_t15_179_ok.bparent", "analyze ps_lint_t15_179_ok.c_child", "analyze ps_lint_t15_179_ok.b_child", "analyze ps_lint_t15_179_ok.vchild");
        (await ScalarAsync("select c.relpages::bigint * 8192 from pg_catalog.pg_class c where c.oid = 'ps_lint_t15_179_ok.b_child'::pg_catalog.regclass"))
            .Should().BeGreaterThanOrEqualTo(UnindexedForeignKeyCheck.MinTableBytes, "T15 judges the table");

        HealthReport report = await ReportAsync(host);

        report.Findings.Where(x => x.Code == "T15" && x.Finding.Subject?.StartsWith(schema + ".", StringComparison.Ordinal) == true)
            .Should().BeEmpty();
        report.Checks.Single(x => x.Code == "T15").Outcome.Should().Be(HealthCheckOutcome.Checked);

        (await BrowserCoveredAsync(schema, "c_child")).Should().BeTrue();
        (await GenericLookupPlanAsync(schema + ".c_child", "text", "code")).Should().Contain("c_child_code_default");
        (await BrowserCoveredAsync(schema, "b_child")).Should().BeTrue("integer to bigint has a cross-type operator: no cast");
        (await GenericLookupPlanAsync(schema + ".b_child", "bigint")).Should().Contain("b_child_parent");
        (await BrowserCoveredAsync(schema, "vchild")).Should().BeTrue("varchar to text is a relabel the planner looks through");
        (await GenericLookupPlanAsync(schema + ".vchild", "text", "code")).Should().Contain("vchild_code");
    }

    /// <summary>
    /// #178: a partitioned table whose partitions each carry an index of their own on the key, built apart and never attached to an
    /// index of the table - <c>pchild_2</c> with another column order and a dropped column, <c>pchild_3</c> sub-partitioned with a
    /// partitioned index of its own - is covered, as Postgres plans the lookup on each partition's index. One partition without
    /// is counted, and the finding's own remedy attaches rather than builds a second index.
    /// </summary>
    [PostgresFact]
    [HealthFires("T15")]
    [HealthQuiet("T15")]
    public async Task A_partitioned_table_whose_partitions_are_each_indexed_apart_is_covered_and_one_without_is_counted()
    {
        const string schema = "ps_lint_t15_178";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t15_178.parent (id int primary key)",
            "create table ps_lint_t15_178.pchild (id int not null, parent_id int not null, note text not null, grp int not null) partition by list (grp)",
            "create table ps_lint_t15_178.pchild_1 partition of ps_lint_t15_178.pchild for values in (1)",
            "create table ps_lint_t15_178.pchild_2 (junk int, id int not null, note text not null, parent_id int not null, grp int not null)",
            "alter table ps_lint_t15_178.pchild_2 drop column junk",
            "alter table ps_lint_t15_178.pchild attach partition ps_lint_t15_178.pchild_2 for values in (2)",
            "create table ps_lint_t15_178.pchild_3 partition of ps_lint_t15_178.pchild for values in (3) partition by range (id)",
            "create table ps_lint_t15_178.pchild_3a partition of ps_lint_t15_178.pchild_3 for values from (0) to (500000)",
            "create table ps_lint_t15_178.pchild_3b partition of ps_lint_t15_178.pchild_3 for values from (500000) to (1000000)",
            "alter table ps_lint_t15_178.pchild add primary key (grp, id)",
            "alter table ps_lint_t15_178.pchild add constraint pchild_parent_fkey foreign key (parent_id) references ps_lint_t15_178.parent (id)",
            "insert into ps_lint_t15_178.parent select g from generate_series(1, 1000) g",
            "insert into ps_lint_t15_178.pchild (id, parent_id, note, grp) select g, 1 + g % 1000, 'note ' || g, 1 + g % 3 from generate_series(1, 250000) g",
            "create index concurrently pchild_1_parent_id_idx on ps_lint_t15_178.pchild_1 (parent_id)",
            "create index concurrently pchild_2_parent_id_idx on ps_lint_t15_178.pchild_2 (parent_id)",
            "create index pchild_3_pid on only ps_lint_t15_178.pchild_3 (parent_id)",
            "create index concurrently pchild_3a_parent_id_idx on ps_lint_t15_178.pchild_3a (parent_id)",
            "create index concurrently pchild_3b_parent_id_idx on ps_lint_t15_178.pchild_3b (parent_id)",
            "alter index ps_lint_t15_178.pchild_3_pid attach partition ps_lint_t15_178.pchild_3a_parent_id_idx",
            "alter index ps_lint_t15_178.pchild_3_pid attach partition ps_lint_t15_178.pchild_3b_parent_id_idx");
        await ExecuteAsync("analyze ps_lint_t15_178.pchild", "analyze ps_lint_t15_178.parent");
        (await ScalarAsync("select pg_catalog.sum(c.relpages)::bigint * 8192 from pg_catalog.pg_class c where c.relname like 'pchild%' and c.relkind = 'r' and c.relnamespace = 'ps_lint_t15_178'::pg_catalog.regnamespace"))
            .Should().BeGreaterThanOrEqualTo(UnindexedForeignKeyCheck.MinTableBytes, "T15 judges the table");

        // The read: the four leaves' indexes, mapped to the table's attributes by name, and the table's own indexes as before.
        IReadOnlyList<DataStudio.Postgres.Internal.Sql.HealthIndexRow> rows = await ReadIndexRowsAsync(schema, "pchild");
        rows.Where(static x => x.Partition is null).Select(static x => x.Name).Should().BeEquivalentTo(["pchild_pkey"], "the table's own indexes are what they were");
        IReadOnlyList<DataStudio.Postgres.Internal.Sql.HealthIndexRow> onPartitions = [.. rows.Where(static x => x.Partition is not null)];
        onPartitions.Select(static x => x.Partition).Should().BeEquivalentTo(["pchild_1", "pchild_2", "pchild_3a", "pchild_3b"]);
        onPartitions.Should().OnlyContain(static x => x.Table == "pchild" && x.PartitionSchema == "ps_lint_t15_178" && !x.IsPartitioned);
        onPartitions.Should().OnlyContain(static x => x.KeyAttributes.Count == 1 && x.KeyAttributes[0] == 2, "parent_id is the table's attribute 2, whatever number it has on the partition (pchild_2's is 4)");
        onPartitions.Single(static x => x.Partition == "pchild_2").Name.Should().Be("pchild_2_parent_id_idx");
        onPartitions.Where(static x => x.AttachedElsewhere).Select(static x => x.Partition).Should().BeEquivalentTo(["pchild_3a", "pchild_3b"], "attached to pchild_3's own partitioned index, which nothing of pchild holds");
        onPartitions.Should().OnlyContain(static x => x.PartitionWrites != null && x.PartitionWrites >= 0);

        HealthReport report = await ReportAsync(host);
        OnTable(report, "T15", schema + ".pchild").Should().BeEmpty("every partition has an index leading with parent_id");
        (await BrowserCoveredAsync(schema, "pchild")).Should().BeTrue();
        (await GenericLookupPlanAsync(schema + ".pchild", "integer", only: false)).Should().Contain("pchild_1_parent_id_idx").And.Contain("pchild_2_parent_id_idx")
            .And.Contain("pchild_3a_parent_id_idx", "the lookup runs on each partition's own index (pchild_3b is empty: a sequential scan)");

        await ExecuteAsync("drop index concurrently ps_lint_t15_178.pchild_2_parent_id_idx");

        // A report is cached for its interval on the studio's fixed clock: a host of its own sees the change.
        await using StudioHost afterDrop = Host(postgres.ConnectionString, schema);
        HealthReportFinding finding = OnTable(await ReportAsync(afterDrop), "T15", schema + ".pchild").Should().ContainSingle().Subject;
        finding.Finding.Variant.Should().Be("uncovered");
        finding.Finding.WhyItMatters.Should().Contain("on 1 of its 4 partitions no index leads with any of (parent_id)");
        finding.Evidence.Should().Contain(new HealthEvidence("Partitions", "1 of 4 with no index leading with the key's columns; 3 with indexes of their own, not attached to an index of the table"));
        (await BrowserCoveredAsync(schema, "pchild")).Should().BeFalse();

        // The remedy attaches each partition's matching index rather than building a second one.
        await ExecuteAsync(finding.Finding.Remedy!.Code);
        (await ScalarAsync("select count(*) from pg_catalog.pg_index x where x.indrelid = 'ps_lint_t15_178.pchild_1'::pg_catalog.regclass and x.indkey::text = '2'"))
            .Should().Be(1, "the partition's own index was attached, not joined by a second one");
        await using StudioHost afterRemedy = Host(postgres.ConnectionString, schema);
        OnTable(await ReportAsync(afterRemedy), "T15", schema + ".pchild").Should().BeEmpty();
        (await BrowserCoveredAsync(schema, "pchild")).Should().BeTrue();

        host.Logs.WarningsOrWorse.Should().BeEmpty();
        afterDrop.Logs.WarningsOrWorse.Should().BeEmpty();
        afterRemedy.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// #178, REVIEW-FK-4 F1: the documented online procedure, half done - <c>CREATE INDEX ... ON ONLY</c> (invalid until every
    /// partition has one attached), one partition's index attached, the other's built and not yet attached. Postgres plans the
    /// lookup on both partitions' indexes, so the key is covered; the attached one is returned as a partition row, because the table's
    /// own index holding it is still invalid, and once the last is attached the table's own index holds them both.
    /// </summary>
    [PostgresFact]
    [HealthQuiet("T15")]
    public async Task A_partitioned_index_still_invalid_halfway_through_ON_ONLY_does_not_hide_the_indexes_attached_to_it()
    {
        const string schema = "ps_lint_t15_178_only";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t15_178_only.parent (id int primary key)",
            "create table ps_lint_t15_178_only.pchild (id int not null, parent_id int not null, note text not null, grp int not null) partition by list (grp)",
            "create table ps_lint_t15_178_only.pchild_1 partition of ps_lint_t15_178_only.pchild for values in (1)",
            "create table ps_lint_t15_178_only.pchild_2 partition of ps_lint_t15_178_only.pchild for values in (2)",
            "alter table ps_lint_t15_178_only.pchild add constraint pchild_parent_fkey foreign key (parent_id) references ps_lint_t15_178_only.parent (id)",
            "insert into ps_lint_t15_178_only.parent select g from generate_series(1, 1000) g",
            "insert into ps_lint_t15_178_only.pchild (id, parent_id, note, grp) select g, 1 + g % 1000, 'note ' || g, 1 + g % 2 from generate_series(1, 250000) g",
            "create index pchild_pid on only ps_lint_t15_178_only.pchild (parent_id)",
            "create index concurrently pchild_1_pid on ps_lint_t15_178_only.pchild_1 (parent_id)",
            "create index concurrently pchild_2_pid on ps_lint_t15_178_only.pchild_2 (parent_id)",
            "alter index ps_lint_t15_178_only.pchild_pid attach partition ps_lint_t15_178_only.pchild_1_pid");
        await ExecuteAsync("analyze ps_lint_t15_178_only.pchild", "analyze ps_lint_t15_178_only.parent");

        IReadOnlyList<DataStudio.Postgres.Internal.Sql.HealthIndexRow> half = await ReadIndexRowsAsync(schema, "pchild");
        half.Single(static x => x.Partition is null).IsValid.Should().BeFalse("ON ONLY: invalid until every partition has an index attached");
        half.Where(static x => x.Partition is not null).Select(static x => (x.Partition, x.AttachedElsewhere)).Should()
            .BeEquivalentTo([("pchild_1", true), ("pchild_2", false)], "the attached one is returned too: the table's own index is not valid yet");

        (await GenericLookupPlanAsync(schema + ".pchild", "integer", only: false)).Should().Contain("pchild_1_pid").And.Contain("pchild_2_pid");
        OnTable(await ReportAsync(host), "T15", schema + ".pchild").Should().BeEmpty("Postgres uses both partitions' indexes");
        (await BrowserCoveredAsync(schema, "pchild")).Should().BeTrue();

        await ExecuteAsync("alter index ps_lint_t15_178_only.pchild_pid attach partition ps_lint_t15_178_only.pchild_2_pid");

        IReadOnlyList<DataStudio.Postgres.Internal.Sql.HealthIndexRow> done = await ReadIndexRowsAsync(schema, "pchild");
        done.Should().ContainSingle().Which.IsValid.Should().BeTrue("every partition has one attached: the table's own index now holds them");

        await using StudioHost after = Host(postgres.ConnectionString, schema);
        OnTable(await ReportAsync(after), "T15", schema + ".pchild").Should().BeEmpty();
        (await BrowserCoveredAsync(schema, "pchild")).Should().BeTrue();
        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// #178, FK-5: indexes built on one partition and attached to none of the table's own are judged as indexes of that partition.
    /// <c>ev_1_a_alone</c> duplicates a prefix of the table's valid <c>(a, b)</c> index (T04); <c>ev_2_b_alone</c> is never scanned on a
    /// partition with writes past <c>MinWrites</c> (T05); <c>ev_3_a</c> is attached to the sub-partitioned <c>ev_3</c>'s own index, which
    /// no index of <c>ev</c> holds, and cannot be dropped alone (neither). Each remedy runs on the server. T25's size gate (64 MiB) is too
    /// heavy for a live table, so T25 is proven by the fast tests and by this read: the partition index's own entries and widths.
    /// </summary>
    [PostgresFact]
    [HealthFires("T04")]
    [HealthFires("T05")]
    public async Task An_index_built_on_one_partition_alone_is_T04_and_T05_by_its_own_partition_and_an_attached_one_is_neither()
    {
        const string schema = "ps_lint_178_idx";
        await postgres.CreateSchemaAsync(schema, Token);
        await using StudioHost host = Host(postgres.ConnectionString, schema, at: DateTimeOffset.UtcNow.AddDays(8));

        await ExecuteAsync(
            "create table ps_lint_178_idx.ev (id int not null, grp int not null, a int not null, b int not null) partition by list (grp)",
            "create table ps_lint_178_idx.ev_1 partition of ps_lint_178_idx.ev for values in (1)",
            "create table ps_lint_178_idx.ev_2 partition of ps_lint_178_idx.ev for values in (2)",
            "create table ps_lint_178_idx.ev_3 partition of ps_lint_178_idx.ev for values in (3) partition by range (id)",
            "create table ps_lint_178_idx.ev_3a partition of ps_lint_178_idx.ev_3 for values from (0) to (1000000)",
            "create index ev_a_b on ps_lint_178_idx.ev (a, b)",
            "insert into ps_lint_178_idx.ev select g, 1 + g % 3, g, g from generate_series(1, 360000) g");
        await ExecuteAsync("analyze ps_lint_178_idx.ev");

        // The table's own (a, b) is scanned on every partition - before the other indexes exist, so none of them is the planner's
        // choice - so it is no unused index and stays T04's cover.
        await ExecuteAsync("set enable_seqscan = off", "select pg_catalog.count(*) from ps_lint_178_idx.ev where a = 1 and b = 1");
        await ExecuteAsync(
            "create index ev_3_a on ps_lint_178_idx.ev_3 (a)",
            "create index concurrently ev_1_a_alone on ps_lint_178_idx.ev_1 (a)",
            "create index concurrently ev_2_b_alone on ps_lint_178_idx.ev_2 (b)");
        await ExecuteAsync("analyze ps_lint_178_idx.ev");

        IReadOnlyList<DataStudio.Postgres.Internal.Sql.HealthIndexRow> rows = await ReadIndexRowsAsync(schema, "ev");
        rows.Where(static x => x.Partition is null).Select(static x => x.Name).Should().BeEquivalentTo(["ev_a_b"]);
        DataStudio.Postgres.Internal.Sql.HealthIndexRow alone = rows.Single(static x => x.Name == "ev_2_b_alone");
        alone.Partition.Should().Be("ev_2");
        alone.PartitionWrites.Should().BeGreaterThanOrEqualTo(UnusedIndexCheck.MinWrites);
        alone.EstimatedTuples.Should().BeInRange(100_000, 140_000, "its own entries, which T25 judges it by");
        alone.KeyWidths.Should().Equal([(short) 4]);
        alone.Bytes.Should().BeGreaterThan(UnusedIndexCheck.MinIndexBytes);
        rows.Single(static x => x.Name == "ev_3a_a_idx").AttachedElsewhere.Should().BeTrue("attached to ev_3_a, which no index of ev holds");

        HealthReport report = await ReportAsync(host);

        HealthReportFinding redundant = OnTable(report, "T04", schema + ".ev").Should().ContainSingle().Subject;
        redundant.Finding.Subject.Should().Be(schema + ".ev.ev_1_a_alone");
        redundant.Finding.Title.Should().Contain("on partition ps_lint_178_idx.ev_1 of ps_lint_178_idx.ev");
        redundant.Finding.Remedy!.Code.Should().Be("-- \"ev_a_b\" already does this index's whole job:\nDROP INDEX CONCURRENTLY \"ps_lint_178_idx\".\"ev_1_a_alone\";");

        IReadOnlyList<HealthReportFinding> unused = OnTable(report, "T05", schema + ".ev");
        unused.Select(static x => x.Finding.Subject).Should().Contain(schema + ".ev.ev_2_b_alone").And.NotContain(schema + ".ev.ev_3a_a_idx");
        HealthReportFinding unscanned = unused.Single(static x => x.Finding.Subject == schema + ".ev.ev_2_b_alone");
        unscanned.Evidence.Should().Contain(static x => x.Label == "Writes to the partition");
        unscanned.Finding.Remedy!.Code.Should().Be("DROP INDEX CONCURRENTLY \"ps_lint_178_idx\".\"ev_2_b_alone\";");

        // Neither check, nor the sweep as a whole, names the attached one or counts a partition twice.
        report.Findings.Where(static x => x.Finding.Subject == schema + ".ev.ev_3a_a_idx").Should().BeEmpty();

        await ExecuteAsync(redundant.Finding.Remedy.Code, unscanned.Finding.Remedy.Code);
        (await ReadIndexRowsAsync(schema, "ev")).Where(static x => x.Partition is not null).Select(static x => x.Name).Should().BeEquivalentTo(["ev_3a_a_idx"]);

        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// V2ST: the index read gives an index built on one partition its own constraint and its own foreign keys. <c>p1_local</c> is a unique
    /// constraint of the partition alone, a duplicate of the table's own: T04 words its removal as <c>ALTER TABLE</c> on the partition, with
    /// no statement of its own, and the statement runs. <c>p2_k</c> is the unique index a foreign key into <c>p2</c> depends on, beside a
    /// twin of it that sorts first: T04 keeps the one the key depends on and reports the twin (before, the name decided: it reported
    /// <c>p2_k</c>, which Postgres would refuse to drop).
    /// </summary>
    [PostgresFact]
    [HealthFires("T04")]
    public async Task A_constraint_of_one_partition_and_a_foreign_key_into_one_are_read_for_that_partitions_index_and_T04_judges_them()
    {
        const string schema = "ps_lint_v2st";
        await postgres.CreateSchemaAsync(schema, Token);
        await using StudioHost host = Host(postgres.ConnectionString, schema);

        await ExecuteAsync(
            "create table ps_lint_v2st.pt (k int not null, pk int not null, unique (k, pk)) partition by list (pk)",
            "create table ps_lint_v2st.p1 partition of ps_lint_v2st.pt for values in (1)",
            "create table ps_lint_v2st.p2 partition of ps_lint_v2st.pt for values in (2)",
            "alter table ps_lint_v2st.p1 add constraint p1_local unique (k, pk)",
            "create unique index p2_k on ps_lint_v2st.p2 (k)",
            "create unique index p2_a_twin on ps_lint_v2st.p2 (k)",
            "create table ps_lint_v2st.referrer (x int references ps_lint_v2st.p2 (k))");

        IReadOnlyList<DataStudio.Postgres.Internal.Sql.HealthIndexRow> rows = await ReadIndexRowsAsync(schema, "pt");
        rows.Single(static x => x.Name == "pt_k_pk_key").ConstraintName.Should().Be("pt_k_pk_key");
        DataStudio.Postgres.Internal.Sql.HealthIndexRow local = rows.Single(static x => x.Name == "p1_local");
        local.Partition.Should().Be("p1");
        local.AttachedElsewhere.Should().BeFalse();
        local.ConstraintName.Should().Be("p1_local", "a constraint defined on the partition alone is that partition's index's");
        DataStudio.Postgres.Internal.Sql.HealthIndexRow depended = rows.Single(static x => x.Name == "p2_k");
        depended.Partition.Should().Be("p2");
        depended.ReferencingKeys.Should().Be(1, "the foreign key references p2 directly");
        rows.Single(static x => x.Name == "p2_a_twin").ReferencingKeys.Should().Be(0);
        rows.Where(static x => x.Partition is null).Select(static x => x.ReferencingKeys).Should().OnlyContain(static x => x == 0, "no key references the table");
        rows.Where(static x => x.Name is not ("p1_local" or "p2_k" or "p2_a_twin")).Select(static x => x.ConstraintName).Should().BeEquivalentTo(["pt_k_pk_key"]);

        HealthReport report = await ReportAsync(host);
        IReadOnlyList<HealthReportFinding> redundant = OnTable(report, "T04", schema + ".pt");

        HealthReportFinding constrained = redundant.Single(static x => x.Finding.Subject == schema + ".pt.p1_local");
        constrained.Finding.Remedy.Should().BeNull("a constraint's index is never offered a DROP INDEX");
        System.Text.RegularExpressions.Match removal = System.Text.RegularExpressions.Regex.Match(
            constrained.Finding.WhyItMatters, "ALTER TABLE ps_lint_v2st[.]p1 DROP CONSTRAINT p1_local");
        removal.Success.Should().BeTrue("the words name the partition's own constraint: " + constrained.Finding.WhyItMatters);

        redundant.Select(static x => x.Finding.Subject).Should().Contain(schema + ".pt.p2_a_twin").And.NotContain(schema + ".pt.p2_k");

        await ExecuteAsync(removal.Value);
        (await ReadIndexRowsAsync(schema, "pt")).Select(static x => x.Name).Should().NotContain("p1_local");

        host.Logs.WarningsOrWorse.Should().BeEmpty();
    }

    /// <summary>
    /// #178: a lock on one partition that carries an index of its own, which no index of the table holds, makes the table a locked
    /// one (<c>partition_locked</c> in the index read), so the table is left out and counted, and that index is not deparsed behind
    /// the lock: the sweep does not wait. (The sweep's lock read lists the relations as they are locked; nothing rolls a partition's
    /// lock up to its table.)
    /// </summary>
    [PostgresFact]
    [HealthQuiet("T15")]
    public async Task A_partition_under_ACCESS_EXCLUSIVE_makes_the_table_locked_and_the_sweep_does_not_wait()
    {
        const string schema = "ps_lint_t15_178_lock";
        await using StudioHost host = await HostAsync(schema);

        await ExecuteAsync(
            "create table ps_lint_t15_178_lock.parent (id int primary key)",
            "create table ps_lint_t15_178_lock.pchild (id int not null, parent_id int not null, grp int not null) partition by list (grp)",
            "create table ps_lint_t15_178_lock.pchild_1 partition of ps_lint_t15_178_lock.pchild for values in (1)",
            "create table ps_lint_t15_178_lock.pchild_2 partition of ps_lint_t15_178_lock.pchild for values in (2)",
            "alter table ps_lint_t15_178_lock.pchild add constraint pchild_parent_fkey foreign key (parent_id) references ps_lint_t15_178_lock.parent (id)",
            "create index concurrently pchild_1_parent_id_idx on ps_lint_t15_178_lock.pchild_1 (parent_id)");

        await using NpgsqlConnection holder = new(postgres.ConnectionString);
        await holder.OpenAsync(Token);
        await using NpgsqlTransaction held = await holder.BeginTransactionAsync(Token);
        await using (NpgsqlCommand take = new("lock table ps_lint_t15_178_lock.pchild_1 in access exclusive mode", holder, held))
        {
            await take.ExecuteNonQueryAsync(Token);
        }

        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        HealthSweep sweep = await host.CircuitAsync("admin", async circuit =>
        {
            ResolvedSource resolved = await circuit.GetRequiredService<StudioSourceResolver>().ResolveAsync(Scope, null, Token);
            return await host.Services.GetRequiredService<HealthSweeper>().SweepAsync(resolved, HealthSweepKind.Regular, Token);
        });
        watch.Stop();

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30), "the read was handed the lock and deparsed nothing behind it");
        sweep.Results.Single(static x => x.Check.Code == "T15").Note.Should().Contain("1 table was locked for a schema change and not judged this sweep.");
        sweep.Results.Single(static x => x.Check.Code == "T15").Findings.Should().BeEmpty("a locked table is not judged");
        sweep.Results.Should().NotContain(static x => x.Outcome == HealthCheckOutcome.Failed, "every check reads or says why not");

        await held.RollbackAsync(Token);
    }

    /// <summary>The sweep's index read of <paramref name="table" />, as the engine maps it, with no lock reported.</summary>
    private async Task<IReadOnlyList<DataStudio.Postgres.Internal.Sql.HealthIndexRow>> ReadIndexRowsAsync(string schema, string table)
    {
        DataStudio.Postgres.Internal.Sql.HealthQuery query = DataStudio.Postgres.Internal.Sql.HealthTableQueries.Indexes([new(schema, table)], []);

        await using NpgsqlConnection connection = new(postgres.ConnectionString);
        await connection.OpenAsync(Token);
        await using NpgsqlCommand command = new(query.Sql, connection);

        foreach (NpgsqlParameter parameter in query.Parameters)
        {
            command.Parameters.Add(parameter);
        }

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);
        List<DataStudio.Postgres.Internal.Sql.HealthIndexRow> rows = [];

        while (await reader.ReadAsync(Token))
        {
            rows.Add(DataStudio.Postgres.Internal.Sql.HealthTableQueries.ReadIndex(reader));
        }

        return rows;
    }

    /// <summary>A host over the <c>postgres</c> database whose only browsable schema is <paramref name="schema" />, created empty.</summary>
    private async Task<StudioHost> HostAsync(string schema, IHealthStatementObserver? observer = null)
    {
        await postgres.CreateSchemaAsync(schema, Token);
        return Host(postgres.ConnectionString, schema, observer);
    }

    /// <summary>A host over the database <paramref name="connectionString" /> names, whose only browsable schema is <paramref name="schema" />.</summary>
    private static StudioHost Host(string connectionString, string schema, IHealthStatementObserver? observer = null, DateTimeOffset? at = null) =>
        StudioHost.Create(
            services =>
            {
                services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
                services.AddSingleton<TimeProvider>(new ManualClock(at ?? Start));

                if (observer is not null)
                {
                    services.AddSingleton(observer);
                }
            },
            options => options.BrowsableSchemas.Add(schema));

    private static Task<HealthReport> ReportAsync(StudioHost host) =>
        host.CircuitAsync("admin", services => services.GetRequiredService<IHealthService>().GetReportAsync(Scope, HealthReportRequest.Regular, Token));

    private static IReadOnlyList<HealthReportFinding> OnTable(HealthReport report, string code, string tableKey) =>
        [.. report.Findings.Where(x => x.Code == code
            && (x.Finding.Subject == tableKey || x.Finding.Subject?.StartsWith(tableKey + ".", StringComparison.Ordinal) == true))];

    /// <summary>One number the test reads for itself.</summary>
    private Task<long> ScalarAsync(string sql) => ScalarInAsync(postgres.ConnectionString, sql);

    /// <summary>One number the test reads for itself, in the database <paramref name="connectionString" /> names.</summary>
    private static async Task<long> ScalarInAsync(string connectionString, string sql)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(Token);
        await using NpgsqlCommand command = new(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Whether the database browser's foreign-key read says <paramref name="table" />'s key in <paramref name="schema" /> is covered.</summary>
    private async Task<bool?> BrowserCoveredAsync(string schema, string table)
    {
        await using NpgsqlConnection connection = new(postgres.ConnectionString);
        await connection.OpenAsync(Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Token);

        var keys = await DataStudio.Postgres.Internal.Sql.DatabaseCatalogQueries.ReadForeignKeysAsync(
            connection, transaction, [schema], null, null, DataStudio.Database.Services.Database.DatabaseCatalog.ListCap, 30, Token);

        return keys.Items.Single(x => x.Schema == schema && x.Table == table).Covered;
    }

    /// <summary>
    /// The plan of Postgres' own referential lookup (<c>SELECT 1 FROM ONLY child x WHERE $1 OPERATOR(pg_catalog.=) fk FOR KEY SHARE OF x</c>),
    /// generic, as JSON - inside a transaction that is rolled back.
    /// </summary>
    private async Task<string> GenericLookupPlanAsync(string table, string type, string column = "parent_id", bool only = true)
    {
        await using NpgsqlConnection connection = new(postgres.ConnectionString);
        await connection.OpenAsync(Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Token);

        foreach (string sql in new[]
        {
            "prepare fk(" + type + ") as select 1 from " + (only ? "only " : string.Empty) + table + " x where $1 operator(pg_catalog.=) " + column + " for key share of x",
            "set local plan_cache_mode = force_generic_plan",
        })
        {
            await using NpgsqlCommand command = new(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(Token);
        }

        await using NpgsqlCommand explain = new("explain (format json) execute fk(1)", connection, transaction);
        string plan = Convert.ToString(await explain.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

        await transaction.RollbackAsync(Token);
        return plan;
    }

    /// <summary>Runs statements on one connection of the test's own, then flushes its statistics.</summary>
    private Task ExecuteAsync(params string[] statements) => ExecuteInAsync(postgres.ConnectionString, statements);

    /// <summary>Runs statements on one connection of the test's own to the database <paramref name="connectionString" /> names, then flushes its statistics.</summary>
    private static async Task ExecuteInAsync(string connectionString, params string[] statements)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(Token);

        foreach (string sql in statements)
        {
            await using NpgsqlCommand command = new(sql, connection) { CommandTimeout = 300 };
            await command.ExecuteNonQueryAsync(Token);
        }

        await using NpgsqlCommand flush = new("select pg_catalog.pg_stat_force_next_flush()", connection);
        await flush.ExecuteNonQueryAsync(Token);
    }
}
