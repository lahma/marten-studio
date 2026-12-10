using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Postgres.Integration.Tests.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;

namespace DataStudio.Postgres.Integration.Tests.Versions;

/// <summary>
/// W5-B1 on the version matrix: T05's usage guard over a new database's young counters on 15 and 16, T20's bounds on 15,
/// 18 and 19, the lint reads behind a held <c>ACCESS EXCLUSIVE</c> on a partitioned table - beside the two deparses that do
/// queue, which is AGENTS.md D27's sentence - and what <c>ALTER COLUMN … TYPE bigint</c> does to an identity's and a
/// serial's sequence, which T26's remedy relies on.
/// </summary>
/// <remarks>
/// Each test makes a database of its own (<see cref="MatrixServer.CreateDatabaseAsync" />), so nothing here touches the
/// seeded one the rest of the matrix reads.
/// </remarks>
public class LintMatrixLiveTests(PostgresVersionMatrix matrix)
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromMilliseconds(300);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A new database on 15 and 16 has no reset time of its own, so its counters are proven only from the oldest moment its
    /// statistics record: T05 withholds over them, and finds the unscanned index once the studio's clock is a week on.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(16)]
    public async Task T05_withholds_over_a_new_databases_young_counters_and_fires_once_they_have_counted_a_week(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b1_t05", Token);
        await server.ExecuteAsync(
            "create table public.orders (id int primary key, name text not null); "
            + "create index orders_by_name on public.orders (name); "
            + "insert into public.orders select g, 'name ' || g from pg_catalog.generate_series(1, 110000) g; "
            + "select pg_catalog.pg_stat_force_next_flush();",
            database,
            Token);
        await server.ExecuteAsync("analyze public.orders", database, Token);

        ManualClock clock = new(DateTimeOffset.UtcNow);
        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, database, services: s => s.AddSingleton<TimeProvider>(clock));

        HealthCheckResult young = (await host.SweepAsync(HealthSweepKind.Regular)).Results.Single(static x => x.Check.Code == "T05");
        young.Outcome.Should().Be(HealthCheckOutcome.Checked, young.Problem?.Reason);
        young.Findings.Should().BeEmpty("counters minutes old prove nothing about an index's use");
        young.Note.Should().StartWith("Withheld: ");

        clock.Advance(TimeSpan.FromDays(8));

        HealthCheckResult week = (await host.SweepAsync(HealthSweepKind.Regular)).Results.Single(static x => x.Check.Code == "T05");
        HealthFinding finding = week.Findings.Should().ContainSingle(static x => x.Subject == "public.orders.orders_by_name", week.Note).Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Evidence.Should().Contain(static x => x.Label == "Counters since");

        if (major >= 16)
        {
            finding.Evidence.Should().Contain(new HealthEvidence("Last scan", "never, since the counters began"), "16 records each index's last scan");
        }
        else
        {
            finding.Evidence.Should().NotContain(static x => x.Label == "Last scan", "15 has no last_idx_scan");
        }
    }

    /// <summary>T20's bounds, read through <c>pg_get_expr(relpartbound, 0)</c>, on the oldest and newest supported releases.</summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task T20_reads_its_bounds_and_judges_them_on_15_18_and_19(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b1_t20", Token);
        await server.ExecuteAsync(
            "create table public.events (at timestamptz not null, v int) partition by range (at); "
            + "create table public.events_2026_09 partition of public.events for values from ('2026-09-01 00:00+00') to ('2026-10-01 00:00+00'); "
            + "create table public.readings (at date not null, v int) partition by range (at); "
            + "create table public.readings_2026_12 partition of public.readings for values from ('2026-12-01') to ('2027-01-01'); "
            + "create table public.readings_default partition of public.readings default; "
            + "insert into public.readings select date '2027-02-01' + g % 20, g from pg_catalog.generate_series(1, 500) g; "
            + "create table public.kept (at timestamptz not null) partition by range (at); "
            + "create table public.kept_2026_12 partition of public.kept for values from ('2026-12-01 00:00+00') to ('2027-01-01 00:00+00'); "
            + "create table public.kept_default partition of public.kept default;",
            database,
            Token);
        await server.ExecuteAsync("analyze public.readings_default", database, Token);

        ManualClock clock = new(new DateTimeOffset(2026, 10, 26, 9, 0, 0, TimeSpan.Zero));
        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, database, services: s => s.AddSingleton<TimeProvider>(clock));

        HealthCheckResult t20 = (await host.SweepAsync(HealthSweepKind.Regular)).Results.Single(static x => x.Check.Code == "T20");
        t20.Outcome.Should().Be(HealthCheckOutcome.Checked, t20.Problem?.Reason);

        HealthFinding runningOut = t20.Findings.Should().ContainSingle(static x => x.Subject == "public.events").Subject;
        runningOut.Severity.Should().Be(HealthSeverity.Critical);
        runningOut.Remedy!.Code.Should().Be(
            "CREATE TABLE \"public\".\"events_p20261001\" PARTITION OF \"public\".\"events\" FOR VALUES FROM ('2026-10-01 00:00:00+00') TO ('2026-11-01 00:00:00+00');");

        t20.Findings.Should().ContainSingle(static x => x.Subject == "public.readings").Which.Variant.Should().Be(RangePartitionsCheck.DefaultRowsVariant);
        t20.Findings.Should().NotContain(static x => x.Subject == "public.kept", "67 days ahead with an empty DEFAULT is two widths and more");
    }

    /// <summary>
    /// A foreign key whose only index is partial on <c>IS NOT NULL</c> of its column is covered, on every release the matrix
    /// runs: the browser's Keys read says <c>Covered</c>, and the health sweep's index read decodes the stored node tree
    /// (<c>indpred::text</c>, whose text each release writes its own way - <c>:varnullingrels</c> from 16,
    /// <c>:varreturningtype</c> from 18) into the attribute the predicate tests. Any other predicate decodes to nothing and
    /// leaves the key uncovered (#177).
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task A_partial_IS_NOT_NULL_index_covers_its_key_and_its_predicate_decodes_on_every_release(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b177_notnull", Token);
        await server.ExecuteAsync(
            "create table public.parent (id bigint primary key); "
            + "create table public.nn_child (id int primary key, parent_id bigint references public.parent (id)); "
            + "create index nn_child_parent on public.nn_child (parent_id) where parent_id is not null; "
            + "create table public.pair_parent (a bigint, b int, primary key (a, b)); "
            + "create table public.not_null_pair (id int primary key, a bigint, b int, foreign key (a, b) references public.pair_parent (a, b)); "
            + "create index not_null_pair_ab on public.not_null_pair (a, b) where a is not null and b is not null; "
            + "create table public.neg_child (id int primary key, parent_id bigint references public.parent (id), deleted bool not null default false); "
            + "create index neg_child_parent on public.neg_child (parent_id) where not deleted; "
            + "create table public.nn_not (id int primary key, parent_id bigint references public.parent (id)); "
            + "create index nn_not_parent on public.nn_not (parent_id) where not (parent_id is null);",
            database,
            Token);

        await using NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Token);

        var keys = await DatabaseCatalogQueries.ReadForeignKeysAsync(
            connection, transaction, ["public"], null, null, DataStudio.Database.Services.Database.DatabaseCatalog.ListCap, 30, Token);

        Covered(keys, "nn_child").Should().BeTrue("a partial index on IS NOT NULL of the key's column serves the lookup");
        Covered(keys, "nn_not").Should().BeTrue("NOT (x IS NULL) is the same predicate");
        Covered(keys, "neg_child").Should().BeFalse("NOT deleted leaves out rows the lookup must find, and is no IS NOT NULL of the key");

        Covered(keys, "not_null_pair").Should().BeTrue("(a, b) where a is not null and b is not null: both are the key's columns");

        HealthQuery query = HealthTableQueries.Indexes(
            [new("public", "nn_child"), new("public", "not_null_pair"), new("public", "neg_child"), new("public", "nn_not")], []);
        await using NpgsqlCommand command = new(query.Sql, connection, transaction);
        command.Parameters.AddRange(query.Parameters.Select(static p => p.Clone()).ToArray());
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        Dictionary<string, HealthIndexRow> indexes = [];

        while (await reader.ReadAsync(Token))
        {
            HealthIndexRow row = HealthTableQueries.ReadIndex(reader);
            indexes[row.Name] = row;
        }

        indexes["nn_child_parent"].NotNullColumns.Should().Equal(2);
        indexes["nn_not_parent"].NotNullColumns.Should().Equal(2);
        indexes["not_null_pair_ab"].NotNullColumns.Should().Equal(2, 3);
        indexes["neg_child_parent"].NotNullColumns.Should().BeNull("NOT deleted is not a null test");
        indexes["neg_child_parent"].IsPartial.Should().BeTrue();
        indexes["nn_child_pkey"].NotNullColumns.Should().BeNull("no predicate");

        static bool Covered(DataStudio.Database.Services.Database.CatalogList<DataStudio.Database.Services.Database.CatalogForeignKey> keys, string table) =>
            keys.Items.Single(k => k.Table == table).Covered == true;
    }

    /// <summary>
    /// #178 on every release: the indexes built on a partitioned table's partitions and never attached - one on a partition built
    /// apart with another column order and a dropped column, one on each partition of a sub-partitioned partition whose own
    /// partitioned index nothing of the table holds - are read as the table's, matched by name, and cover its key: T15 is quiet
    /// and the browser's Keys read says covered, and a partition without one is counted.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task Indexes_built_on_each_partition_and_never_attached_cover_the_key_on_every_release(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b178_partition_indexes", Token);
        await server.ExecuteAsync(
            "create table public.parent (id int primary key); "
            + "create table public.pchild (id int not null, parent_id int not null, note text not null, grp int not null) partition by list (grp); "
            + "create table public.pchild_1 partition of public.pchild for values in (1); "
            + "create table public.pchild_2 (junk int, id int not null, note text not null, parent_id int not null, grp int not null); "
            + "alter table public.pchild_2 drop column junk; "
            + "alter table public.pchild attach partition public.pchild_2 for values in (2); "
            + "create table public.pchild_3 partition of public.pchild for values in (3) partition by range (id); "
            + "create table public.pchild_3a partition of public.pchild_3 for values from (0) to (500000); "
            + "create table public.pchild_3b partition of public.pchild_3 for values from (500000) to (1000000); "
            + "alter table public.pchild add primary key (grp, id); "
            + "alter table public.pchild add constraint pchild_parent_fkey foreign key (parent_id) references public.parent (id); "
            + "insert into public.parent select g from pg_catalog.generate_series(1, 1000) g; "
            + "insert into public.pchild (id, parent_id, note, grp) select g, 1 + g % 1000, 'note ' || g, 1 + g % 3 from pg_catalog.generate_series(1, 250000) g;",
            database,
            Token);

        // CREATE INDEX CONCURRENTLY cannot share a multi-statement text: one command each.
        foreach (string statement in new[]
        {
            "create index concurrently pchild_1_parent_id_idx on public.pchild_1 (parent_id)",
            "create index concurrently pchild_2_parent_id_idx on public.pchild_2 (parent_id)",
            "create index pchild_3_pid on only public.pchild_3 (parent_id)",
            "create index concurrently pchild_3a_parent_id_idx on public.pchild_3a (parent_id)",
            "create index concurrently pchild_3b_parent_id_idx on public.pchild_3b (parent_id)",
            "alter index public.pchild_3_pid attach partition public.pchild_3a_parent_id_idx",
            "alter index public.pchild_3_pid attach partition public.pchild_3b_parent_id_idx",
            "analyze public.pchild",
        })
        {
            await server.ExecuteAsync(statement, database, Token);
        }

        await using (NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token))
        await using (NpgsqlTransaction transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Token))
        {
            HealthQuery query = HealthTableQueries.Indexes([new("public", "pchild")], []);
            await using NpgsqlCommand command = new(query.Sql, connection, transaction);
            command.Parameters.AddRange(query.Parameters.Select(static p => p.Clone()).ToArray());
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

            List<HealthIndexRow> rows = [];

            while (await reader.ReadAsync(Token))
            {
                rows.Add(HealthTableQueries.ReadIndex(reader));
            }

            rows.Where(static x => x.Partition is null).Select(static x => x.Name).Should().Equal("pchild_pkey");
            rows.Where(static x => x.Partition is not null).Select(static x => x.Partition).Should().BeEquivalentTo(["pchild_1", "pchild_2", "pchild_3a", "pchild_3b"]);
            rows.Where(static x => x.Partition is not null).Should().OnlyContain(static x => x.KeyAttributes.Count == 1 && x.KeyAttributes[0] == 2, "matched by name: pchild_2's parent_id is its attribute 4");
            rows.Where(static x => x.AttachedElsewhere).Select(static x => x.Partition).Should().BeEquivalentTo(["pchild_3a", "pchild_3b"]);
        }

        HealthCheckResult quiet;

        await using (MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, database))
        {
            quiet = (await host.SweepAsync(HealthSweepKind.Regular)).Results.Single(static x => x.Check.Code == "T15");
        }

        quiet.Outcome.Should().Be(HealthCheckOutcome.Checked, quiet.Problem?.Reason);
        quiet.Findings.Should().NotContain(static x => x.Subject!.StartsWith("public.pchild.", StringComparison.Ordinal));
        (await BrowserCoveredAsync(server, database, "pchild")).Should().BeTrue();

        await server.ExecuteAsync("drop index concurrently public.pchild_2_parent_id_idx", database, Token);

        await using MatrixHost second = await MatrixHost.CreateAsync(server, MatrixRole.App, database);
        HealthCheckResult counted = (await second.SweepAsync(HealthSweepKind.Regular)).Results.Single(static x => x.Check.Code == "T15");
        counted.Findings.Should().ContainSingle(static x => x.Subject == "public.pchild.pchild_parent_fkey")
            .Which.WhyItMatters.Should().Contain("on 1 of its 4 partitions no index leads with any of (parent_id)");
        (await BrowserCoveredAsync(server, database, "pchild")).Should().BeFalse();
    }

    private static async Task<bool?> BrowserCoveredAsync(MatrixServer server, string database, string table)
    {
        await using NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Token);

        var keys = await DatabaseCatalogQueries.ReadForeignKeysAsync(
            connection, transaction, ["public"], null, null, DataStudio.Database.Services.Database.DatabaseCatalog.ListCap, 30, Token);

        return keys.Items.Single(k => k.Table == table).Covered;
    }

    /// <summary>
    /// #179 on every release: an index <c>(code COLLATE "C")</c> on a column of the database's collation does not cover its key
    /// (the browser's Keys read and the sweep's index and foreign-key reads agree), an <c>int</c> column pointing at
    /// <c>numeric</c> is read as cast by the foreign-key read and covered by no index on the column, and <c>COLLATE "default"</c>
    /// and <c>int</c> to <c>bigint</c> are served.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task A_collation_the_lookup_does_not_compare_in_and_a_cast_column_leave_the_key_uncovered_on_every_release(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b179_collation_cast", Token);
        await server.ExecuteAsync(
            "create table public.tparent (code text primary key); "
            + "create table public.c_child (id int primary key, code text references public.tparent (code)); "
            + "create index c_child_code on public.c_child (code collate \"C\"); "
            + "create table public.d_child (id int primary key, code text references public.tparent (code)); "
            + "create index d_child_code on public.d_child (code collate \"default\"); "
            + "create table public.nparent (id numeric primary key); "
            + "create table public.n_child (id int primary key, parent_id int references public.nparent (id)); "
            + "create index n_child_parent on public.n_child (parent_id); "
            + "create table public.bparent (id bigint primary key); "
            + "create table public.b_child (id int primary key, parent_id int references public.bparent (id)); "
            + "create index b_child_parent on public.b_child (parent_id);",
            database,
            Token);

        await using NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Token);

        var keys = await DatabaseCatalogQueries.ReadForeignKeysAsync(
            connection, transaction, ["public"], null, null, DataStudio.Database.Services.Database.DatabaseCatalog.ListCap, 30, Token);

        static bool Covered(DataStudio.Database.Services.Database.CatalogList<DataStudio.Database.Services.Database.CatalogForeignKey> keys, string table) =>
            keys.Items.Single(k => k.Table == table).Covered == true;

        Covered(keys, "c_child").Should().BeFalse("an index in another collation than the column's is not used");
        Covered(keys, "d_child").Should().BeTrue("COLLATE \"default\" is the column's own");
        Covered(keys, "n_child").Should().BeFalse("the lookup casts parent_id to numeric");
        Covered(keys, "b_child").Should().BeTrue("integer to bigint is a cross-type operator, no cast");

        HealthTableTarget[] tables = [new("public", "c_child"), new("public", "d_child"), new("public", "n_child"), new("public", "b_child")];

        HealthQuery indexQuery = HealthTableQueries.Indexes(tables, []);
        List<HealthIndexRow> indexes = [];
        await using (NpgsqlCommand command = new(indexQuery.Sql, connection, transaction))
        {
            command.Parameters.AddRange(indexQuery.Parameters.Select(static p => p.Clone()).ToArray());
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

            while (await reader.ReadAsync(Token))
            {
                indexes.Add(HealthTableQueries.ReadIndex(reader));
            }
        }

        HealthIndexRow inC = indexes.Single(static x => x.Name == "c_child_code");
        inC.KeyColumnCollations.Should().HaveCount(1).And.NotContain(0u);
        inC.Collations.Should().NotEqual(inC.KeyColumnCollations);
        DataStudio.Postgres.Services.Schema.ForeignKeyCoverage.Candidate(inC).KeyAttributes.Should().Equal([(short) 0]);

        HealthIndexRow own = indexes.Single(static x => x.Name == "d_child_code");
        own.Collations.Should().Equal(own.KeyColumnCollations);
        DataStudio.Postgres.Services.Schema.ForeignKeyCoverage.Candidate(own).KeyAttributes.Should().Equal([(short) 2]);

        HealthQuery keyQuery = IndexLintQueries.ForeignKeys(tables);
        List<HealthForeignKeyRow> read = [];
        await using (NpgsqlCommand command = new(keyQuery.Sql, connection, transaction))
        {
            command.Parameters.AddRange(keyQuery.Parameters.Select(static p => p.Clone()).ToArray());
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

            while (await reader.ReadAsync(Token))
            {
                read.Add(IndexLintQueries.ReadForeignKey(reader));
            }
        }

        HealthForeignKeyRow numeric = read.Single(static x => x.Table == "n_child");
        numeric.CastAttributes.Should().Equal([(short) 2]);
        numeric.CastTypes.Should().Equal("numeric");
        read.Single(static x => x.Table == "b_child").CastAttributes.Should().BeEmpty();
        read.Single(static x => x.Table == "c_child").CastAttributes.Should().BeEmpty();

        DataStudio.Postgres.Services.Schema.ForeignKeyCoverage.Judge(
                numeric.Attributes, numeric.PartitionKey, indexes.Where(static x => x.Table == "n_child").Select(DataStudio.Postgres.Services.Schema.ForeignKeyCoverage.Candidate), null, numeric.CastAttributes)
            .Should().Be(DataStudio.Postgres.Services.Schema.ForeignKeyCover.None);
        DataStudio.Postgres.Services.Schema.ForeignKeyCoverage.Judge(
                [2], [], [DataStudio.Postgres.Services.Schema.ForeignKeyCoverage.Candidate(inC)])
            .Should().Be(DataStudio.Postgres.Services.Schema.ForeignKeyCover.None);
    }

    /// <summary>
    /// The lint reads return behind somebody's <c>ACCESS EXCLUSIVE</c> on a partitioned table and its partitions, under a
    /// 300 ms <c>lock_timeout</c> - and the two deparses D27 names do not: <c>pg_get_partkeydef</c> and
    /// <c>pg_get_expr(relpartbound, &lt;relid&gt;)</c> open the relation and queue, <c>pg_get_expr(relpartbound, 0)</c> does not.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task The_lint_reads_take_no_lock_where_partkeydef_and_a_relids_deparse_queue(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b1_locks", Token);
        await server.ExecuteAsync(
            "set role app; "
            + "create table public.p (id int generated by default as identity, at timestamptz not null, parent_id int) partition by range (at); "
            + "create index p_by_parent on public.p (parent_id); "
            + "create table public.p_2026_10 partition of public.p for values from ('2026-10-01 00:00+00') to ('2026-11-01 00:00+00'); "
            + "create table public.parent (id int primary key); "
            + "create table public.child (id serial primary key, parent_id int references public.parent (id));",
            database,
            Token);

        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, database);
        HealthTableTarget[] tables = [new("public", "p"), new("public", "child"), new("public", "parent")];

        await using NpgsqlConnection holder = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlTransaction holding = await holder.BeginTransactionAsync(Token);
        await using (NpgsqlCommand lockThem = new("lock table public.p, public.child in access exclusive mode", holder, holding))
        {
            await lockThem.ExecuteNonQueryAsync(Token);
        }

        List<string> problems = [];

        foreach ((string name, HealthQuery query) in new (string, HealthQuery)[]
        {
            ("partitions", PartitionQueries.Partitions(tables)),
            ("foreign keys", IndexLintQueries.ForeignKeys(tables)),
            ("integer keys", IndexLintQueries.IntegerKeys(tables)),
            ("counters age", IndexLintQueries.CountersAge(tables, lastScanColumns: DataStudio.Postgres.Services.Server.PostgresFeatures.Has(DataStudio.Postgres.Services.Server.PostgresFeature.LastScanColumns, major * 10_000))),
            ("partition bounds, no relation", new HealthQuery("select pg_catalog.pg_get_expr(c.relpartbound, 0) from pg_catalog.pg_class c where c.oid = 'public.p_2026_10'::pg_catalog.regclass", [])),
        })
        {
            if (await host.RunAsync(Run(query), LockTimeout) is { } failure)
            {
                problems.Add(name + " behind the lock: " + failure.Message);
            }
        }

        // The database browser's foreign-key list with W5-B1's index aggregate, over the locked child (W5-B1 review F4).
        MatrixRead browserKeys = new("browser: foreign keys with their indexes", true, static async (x, t) =>
        {
            var keys = await DataStudio.Postgres.Internal.Sql.DatabaseCatalogQueries.ReadForeignKeysAsync(
                x.Connection, x.Transaction, ["public"], null, null, DataStudio.Database.Services.Database.DatabaseCatalog.ListCap, x.Timeout, t);

            if (!keys.Items.Any(static k => k.Table == "child" && k.Covered == false))
            {
                throw new InvalidOperationException("public.child's key to public.parent, which no index covers, was not read with its coverage.");
            }
        });

        if (await host.RunAsync(browserKeys, LockTimeout) is { } browserFailure)
        {
            problems.Add("browser foreign keys behind the lock: " + browserFailure.Message);
        }

        problems.Should().BeEmpty("a list locks nothing it lists (D27)");

        foreach ((string name, string sql) in new[]
        {
            ("pg_get_partkeydef", "select pg_catalog.pg_get_partkeydef('public.p'::pg_catalog.regclass)"),
            ("pg_get_expr with the partition's relid", "select pg_catalog.pg_get_expr(c.relpartbound, c.oid) from pg_catalog.pg_class c where c.oid = 'public.p_2026_10'::pg_catalog.regclass"),
        })
        {
            Exception? waited = await host.RunAsync(Run(new HealthQuery(sql, [])), LockTimeout);
            waited.Should().BeOfType<PostgresException>(name + " opens the relation, so it queues behind the lock")
                .Which.SqlState.Should().Be(PostgresErrorCodes.LockNotAvailable);
        }

        await holding.RollbackAsync(Token);
    }

    /// <summary>
    /// X4's two reads on the oldest and newest supported releases, behind somebody's <c>ACCESS EXCLUSIVE</c> on every table
    /// they read and on a partition of each partitioned one, under a 300 ms <c>lock_timeout</c>: T20's bounds parsed by the
    /// studio from each release's own text - a <c>bigint</c> range written bare and quoted, where its rows stop, and a
    /// <c>timestamptz</c> range read by a session in Helsinki, whose offsets differ either side of October's clock change - and
    /// T18's tenant shares, from a table's partitions and from <c>pg_stats</c>.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task X4s_partition_and_skew_reads_parse_each_releases_text_and_return_behind_a_held_lock(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("x4_reads", Token);
        await server.ExecuteAsync(
            "alter database x4_reads set timezone = 'Europe/Helsinki'; "
            + "set role app; "
            + "create table public.ledger (id bigint not null) partition by range (id); "
            + "create table public.ledger_p0 partition of public.ledger for values from (-1000) to (0); "
            + "create table public.ledger_p1 partition of public.ledger for values from (0) to (1000); "
            + "create table public.ledger_p2 partition of public.ledger for values from (1000) to (2000); "
            + "insert into public.ledger select g from pg_catalog.generate_series(-500, 500) g; "
            + "create table public.events (at timestamptz not null) partition by range (at); "
            + "create table public.events_2026_10 partition of public.events for values from ('2026-10-01 00:00+03') to ('2026-11-01 00:00+02'); "
            + "create table public.events_default partition of public.events default; "
            + "create table public.tenants (tenant_id text not null, id int not null) partition by list (tenant_id); "
            + "create table public.tenants_acme partition of public.tenants for values in ('acme'); "
            + "create table public.tenants_globex partition of public.tenants for values in ('globex'); "
            + "insert into public.tenants select case when g % 10 = 0 then 'globex' else 'acme' end, g from pg_catalog.generate_series(1, 1000) g; "
            + "create table public.shared (tenant_id text not null, id int not null); "
            + "insert into public.shared select case when g % 4 = 0 then 'globex' else 'acme' end, g from pg_catalog.generate_series(1, 2000) g; "
            + "analyze public.ledger; analyze public.tenants; analyze public.shared;",
            database,
            Token);

        await using MatrixHost host = await MatrixHost.CreateAsync(server, MatrixRole.App, database);
        HealthTableTarget[] tables = [new("public", "ledger"), new("public", "events"), new("public", "tenants"), new("public", "shared")];

        await using NpgsqlConnection holder = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlTransaction holding = await holder.BeginTransactionAsync(Token);
        await using (NpgsqlCommand lockThem = new(
            "lock table public.ledger, public.ledger_p1, public.events, public.events_2026_10, public.tenants, public.tenants_acme, public.shared in access exclusive mode",
            holder,
            holding))
        {
            await lockThem.ExecuteNonQueryAsync(Token);
        }

        List<HealthPartitionedTableRow> partitions = [];
        List<HealthColumnSkewRow> skews = [];
        List<ColumnPartitionRow> valuePartitions = [];
        List<ColumnStatisticsRow> valueStatistics = [];

        (await host.RunAsync(Read(PartitionQueries.Partitions(tables), PartitionQueries.ReadPartitionedTable, partitions), LockTimeout))
            .Should().BeNull("the partition read deparses bounds with no relation and counts rows from the catalog (D27)");
        (await host.RunAsync(Read(ColumnSkewQueries.Skew(tables, "tenant_id"), ColumnSkewQueries.ReadSkew, skews), LockTimeout))
            .Should().BeNull("the skew read takes pg_stats and the catalog, never the tables");

        // 1.2-SCOPE-2: the Tenants overview's two reads, behind the same held locks.
        (await host.RunAsync(
            Read(ColumnValueRowsQueries.PartitionRows(tables, "tenant_id", ["FOR VALUES IN ('acme')", "FOR VALUES IN ('nobody')"]), ColumnValueRowsQueries.ReadPartition, valuePartitions),
            LockTimeout)).Should().BeNull("the partition-rows read deparses bounds with no relation and counts rows from the catalog (D27)");
        (await host.RunAsync(
            Read(ColumnValueRowsQueries.StatisticsRows(tables, "tenant_id", ["acme", "zed"]), ColumnValueRowsQueries.ReadStatistics, valueStatistics),
            LockTimeout)).Should().BeNull("the statistics-rows read takes pg_stats and the catalog, never the tables");

        await holding.RollbackAsync(Token);

        static double Epoch(int year, int month, int day, int hour) => new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() / 1000d;

        HealthPartitionedTableRow ledger = partitions.Single(static x => x.Table == "ledger");
        ledger.Should().BeEquivalentTo(
            new { KeyType = "bigint", NewestLower = 1_000d, NewestUpper = 2_000d, PopulatedUpper = 1_000d, EmptyAbove = 1, UnreadBounds = 0, BoundedPartitions = 3 },
            static o => o.ExcludingMissingMembers(),
            "'-1000' quoted and 1000 bare, as {0} writes them; the rows stop in [0, 1000)", major);

        HealthPartitionedTableRow events = partitions.Single(static x => x.Table == "events");
        events.TimeZone.Should().Be("Europe/Helsinki");
        events.DateStyle.Should().StartWith("ISO");
        events.HasDefault.Should().BeTrue();
        events.NewestLower.Should().Be(Epoch(2026, 9, 30, 21), "'2026-10-01 00:00:00+03' is Helsinki's summer offset");
        events.NewestUpper.Should().Be(Epoch(2026, 10, 31, 22), "'2026-11-01 00:00:00+02' its winter one");

        HealthColumnSkewRow tenants = skews.Single(static x => x.Table == "tenants");
        tenants.ByPartition.Should().BeTrue();
        tenants.Values.Should().Be(2);
        PartitionBoundText.SingleListValue(tenants.TopValues[0]).Should().Be("acme", "the largest partition's bound, read with no relation");
        tenants.TopRows[0].Should().Be(900);

        HealthColumnSkewRow shared = skews.Single(static x => x.Table == "shared");
        shared.ByPartition.Should().BeFalse();
        shared.ReadableLeaves.Should().Be(1, "app owns the table, so pg_stats shows it the column");
        shared.TopValues[0].Should().Be("acme");
        (shared.TopRows[0] / shared.RowsCounted).Should().BeApproximately(0.75, 0.01, "1,500 of 2,000 rows, every one of them in ANALYZE's sample");

        // The Tenants overview's reads: a partition only for the bound asked about, and only the values asked about, on every release.
        ColumnPartitionRow acme = valuePartitions.Should().ContainSingle("only tenants is partitioned on the column; 'nobody' has no partition, and globex's bound was not asked about").Subject;
        (acme.Schema, acme.Table, acme.Bound).Should().Be(("public", "tenants", "FOR VALUES IN ('acme')"), "as {0} writes the bound", major);
        acme.Tuples.Should().Be(900);

        valueStatistics.Select(static x => x.Table).Distinct().Should().BeEquivalentTo(["ledger", "events", "shared"], "tenants is partitioned on the column, so it is the partition read's");
        valueStatistics.Select(static x => x.Value).Distinct().Should().BeEquivalentTo(["acme", "zed"], "no value but the ones asked about");

        ColumnStatisticsRow sharedAcme = valueStatistics.Single(static x => x.Table == "shared" && x.Value == "acme");
        sharedAcme.HasStatistics.Should().BeTrue();
        sharedAcme.ReadableLeaves.Should().Be(1);
        sharedAcme.Tuples.Should().BeApproximately(1_500, 30, "75% of 2,000 rows from the most common values");
        valueStatistics.Single(static x => x.Table == "shared" && x.Value == "zed").Tuples.Should().Be(0);
    }

    /// <summary>
    /// #182, on every release the matrix runs: T25's index read (<see cref="HealthIndexRow.KeyAverageWidths" />) takes an
    /// expression key's width from the statistics Postgres keeps under the <b>index's</b> name - which only the table's owner may
    /// read - and a partitioned index's from its partitions (a role needs <c>SELECT</c> on each) or else the parent's inherited
    /// row for a column; where none is readable it is <c>-1</c>.
    /// </summary>
    /// <remarks>A role is created, so the server is an isolated one (<c>tests/AGENTS.md</c>).</remarks>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task T25_reads_an_expression_keys_width_from_the_indexs_own_statistics_and_a_partitioned_indexs_from_its_partitions(int major)
    {
        MatrixServer server = await matrix.IsolatedServerAsync(major, "t25-widths");
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("fk3_widths", Token);
        await server.ExecuteAsync(
            "set role app; "
            + "create table public.e_lower (id bigint primary key, c text not null); "
            + "insert into public.e_lower select g, pg_catalog.repeat('C', 190) || pg_catalog.lpad(g::text, 6, '0') from pg_catalog.generate_series(1, 5000) g; "
            + "create index e_lower_idx on public.e_lower (lower(c)); "
            + "create table public.e_mix (id bigint primary key, j jsonb not null, c text not null); "
            + "insert into public.e_mix select g, pg_catalog.jsonb_build_object('X', 'v' || (g % 1000)), pg_catalog.repeat('C', 190) || pg_catalog.lpad(g::text, 6, '0') "
            + "from pg_catalog.generate_series(1, 5000) g; "
            + "create index e_mix_idx on public.e_mix (id, (j ->> 'X')) include (c); "
            + "create table public.pt (id bigint not null, c text not null) partition by range (id); "
            + "create table public.pt_1 partition of public.pt for values from (0) to (3000); "
            + "create table public.pt_2 partition of public.pt for values from (3000) to (6000); "
            + "insert into public.pt select g, pg_catalog.repeat('s', 40) || pg_catalog.lpad(g::text, 6, '0') from pg_catalog.generate_series(0, 2999) g; "
            + "insert into public.pt select g, pg_catalog.repeat('l', 140) || pg_catalog.lpad(g::text, 6, '0') from pg_catalog.generate_series(3000, 5999) g; "
            + "create index pt_c_idx on public.pt (c); "
            + "create index pt_lower_idx on public.pt (lower(c)); "
            + "analyze public.e_lower; analyze public.e_mix; analyze public.pt_1; analyze public.pt_2; "
            + "grant select on public.e_lower, public.e_mix, public.pt to probe;",
            database,
            Token);

        // The partitioned table and its indexes have no statistics of their own: only the partitions were analysed.
        (await ScalarAsync(server, database, "select pg_catalog.count(*) from pg_catalog.pg_stats where tablename in ('pt', 'pt_c_idx', 'pt_lower_idx')"))
            .Should().Be(0, "autovacuum never analyses a partitioned parent, and a partitioned index has none, ever");

        double lowerOwn = await StatsWidthAsync(server, database, "e_lower_idx", null);
        double mixExpressionOwn = await StatsWidthAsync(server, database, "e_mix_idx", null);
        double mixPayloadOwn = await StatsWidthAsync(server, database, "e_mix", "c");
        double smallPartition = await StatsWidthAsync(server, database, "pt_1", "c");
        double largePartition = await StatsWidthAsync(server, database, "pt_2", "c");
        double partitionsAverage = (smallPartition + largePartition) / 2;

        lowerOwn.Should().BeGreaterThan(150, "the index's own statistics are of the expression's value");

        // The table's owner reads every statistic.
        Dictionary<string, HealthIndexRow> owner = await IndexesAsync(server, MatrixRole.App, database, "e_lower", "e_mix", "pt");

        owner["e_lower_idx"].KeyAverageWidths.Should().HaveCount(1);
        ((double) owner["e_lower_idx"].KeyAverageWidths[0]).Should().BeApproximately(lowerOwn, lowerOwn * 0.1, "lower(c) is read from pg_stats under the index");

        owner["e_mix_idx"].KeyAverageWidths.Should().HaveCount(3, "(id, expression) include (c)");
        owner["e_mix_idx"].KeyAverageWidths[0].Should().Be(8, "a bigint column");
        ((double) owner["e_mix_idx"].KeyAverageWidths[1]).Should().BeApproximately(mixExpressionOwn, Math.Max(1, mixExpressionOwn * 0.1));
        ((double) owner["e_mix_idx"].KeyAverageWidths[2]).Should().BeApproximately(mixPayloadOwn, mixPayloadOwn * 0.1, "an INCLUDE column is the table column's");

        foreach (string name in new[] { "pt_c_idx", "pt_lower_idx" })
        {
            owner[name].KeyAverageWidths.Should().HaveCount(1);
            ((double) owner[name].KeyAverageWidths[0]).Should().BeApproximately(partitionsAverage, partitionsAverage * 0.1,
                name + " is the average over its two partitions' indexes, the partitions' statistics being the owner's to read");
        }

        // A role with SELECT on the tables alone: a column's statistics are the table's and readable, an expression's are not.
        Dictionary<string, HealthIndexRow> reader = await IndexesAsync(server, MatrixRole.Probe, database, "e_lower", "e_mix", "pt");

        reader["e_lower_idx"].KeyAverageWidths.Should().Equal([-1], "an expression's statistics are shown only to the table's owner");
        reader["e_mix_idx"].KeyAverageWidths[0].Should().Be(8);
        reader["e_mix_idx"].KeyAverageWidths[1].Should().Be(-1);
        ((double) reader["e_mix_idx"].KeyAverageWidths[2]).Should().BeApproximately(mixPayloadOwn, mixPayloadOwn * 0.1);
        reader["pt_c_idx"].KeyAverageWidths.Should().Equal([-1], "nobody analysed the parent, and the partitions' statistics need SELECT on each");
        reader["pt_lower_idx"].KeyAverageWidths.Should().Equal([-1]);

        // After ANALYZE of the parent, the same role reads the parent's inherited row for a column - and still nothing for an expression.
        await server.ExecuteAsync("analyze public.pt", database, Token);
        double inherited = await StatsWidthAsync(server, database, "pt", "c", inherited: true);
        Dictionary<string, HealthIndexRow> afterParent = await IndexesAsync(server, MatrixRole.Probe, database, "pt");

        ((double) afterParent["pt_c_idx"].KeyAverageWidths[0]).Should().BeApproximately(inherited, inherited * 0.1, "the parent's own inherited row");
        afterParent["pt_lower_idx"].KeyAverageWidths.Should().Equal([-1], "a partitioned index has no expression statistics, and the partitions' are not the role's to read");
    }

    private static async Task<Dictionary<string, HealthIndexRow>> IndexesAsync(MatrixServer server, MatrixRole role, string database, params string[] tables)
    {
        await using NpgsqlConnection connection = await server.OpenAsync(role, database, Token);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, Token);

        HealthQuery query = HealthTableQueries.Indexes([.. tables.Select(static x => new HealthTableTarget("public", x))], []);
        await using NpgsqlCommand command = new(query.Sql, connection, transaction);
        command.Parameters.AddRange(query.Parameters.Select(static p => p.Clone()).ToArray());
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);

        Dictionary<string, HealthIndexRow> rows = [];

        while (await reader.ReadAsync(Token))
        {
            HealthIndexRow row = HealthTableQueries.ReadIndex(reader);
            rows[row.Name] = row;
        }

        return rows;
    }

    private static async Task<long> ScalarAsync(MatrixServer server, string database, string sql)
    {
        await using NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlCommand command = new(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>One <c>pg_stats.avg_width</c>, as the superuser: of <paramref name="attribute" /> in <paramref name="relation" />, or of the one attribute an index has statistics for.</summary>
    private static async Task<double> StatsWidthAsync(MatrixServer server, string database, string relation, string? attribute, bool inherited = false)
    {
        await using NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlCommand command = new(
            "select s.avg_width from pg_catalog.pg_stats s where s.schemaname = 'public' and s.tablename = @relation and s.inherited = @inherited"
            + (attribute is null ? string.Empty : " and s.attname = @attribute"),
            connection);
        command.Parameters.AddWithValue("relation", relation);
        command.Parameters.AddWithValue("inherited", inherited);

        if (attribute is not null)
        {
            command.Parameters.AddWithValue("attribute", attribute);
        }

        object? width = await command.ExecuteScalarAsync(Token);
        width.Should().NotBeNull(relation + " has the statistics the test reads");
        return Convert.ToDouble(width, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>A matrix read that runs <paramref name="query" /> and keeps every row it maps.</summary>
    private static MatrixRead Read<T>(HealthQuery query, Func<NpgsqlDataReader, T> map, List<T> into) => new(query.Sql, true, async (x, t) =>
    {
        await using NpgsqlCommand command = new(query.Sql, x.Connection, x.Transaction) { CommandTimeout = x.Timeout };
        command.Parameters.AddRange(query.Parameters.Select(static p => p.Clone()).ToArray());
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(t);

        while (await reader.ReadAsync(t))
        {
            into.Add(map(reader));
        }
    });

    /// <summary>
    /// The database browser's one sequence value read, by a role without the privilege to read the value: answered at once
    /// behind somebody's lock on the sequence, because the privilege is asked before <c>pg_sequence_last_value</c> - which on
    /// 18 is what keeps its lock away - while the owner's read waits for it (W5-B1 review F4).
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task A_sequence_value_the_role_may_not_read_is_answered_behind_a_lock_and_the_owners_waits(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b1_seq", Token);
        await server.ExecuteAsync("set role app; create sequence public.locked_seq; select pg_catalog.nextval('public.locked_seq');", database, Token);

        await using NpgsqlConnection holder = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlTransaction holding = await holder.BeginTransactionAsync(Token);
        await using (NpgsqlCommand alter = new("alter sequence public.locked_seq increment by 1", holder, holding))
        {
            // ShareRowExclusiveLock until the transaction ends: pg_sequence_last_value's RowExclusiveLock waits for it.
            await alter.ExecuteNonQueryAsync(Token);
        }

        static MatrixRead Value(bool readable) => new("browser: sequence value", false, async (x, t) =>
        {
            var value = await DataStudio.Postgres.Internal.Sql.DatabaseCatalogQueries.ReadSequenceValueAsync(x.Connection, x.Transaction, "public", "locked_seq", x.Timeout, t)
                ?? throw new InvalidOperationException("public.locked_seq was not found.");

            if (value.CanReadValue != readable)
            {
                throw new InvalidOperationException("public.locked_seq read as " + (value.CanReadValue ? "readable" : "unreadable") + ".");
            }
        });

        await using (MatrixHost probe = await MatrixHost.CreateAsync(server, MatrixRole.Probe, database))
        {
            (await probe.RunAsync(Value(readable: false), LockTimeout)).Should().BeNull("no privilege, no pg_sequence_last_value, no lock");
        }

        await using (MatrixHost owner = await MatrixHost.CreateAsync(server, MatrixRole.App, database))
        {
            (await owner.RunAsync(Value(readable: true), LockTimeout)).Should().BeOfType<PostgresException>("the owner's read of the value takes the sequence's lock")
                .Which.SqlState.Should().Be(PostgresErrorCodes.LockNotAvailable);
        }

        await holding.RollbackAsync(Token);
    }

    /// <summary>
    /// What T26's remedy relies on: altering an identity column to <c>bigint</c> widens its sequence with it, and altering a
    /// serial's does not - its sequence needs its own <c>ALTER SEQUENCE … AS bigint</c>. An explicit <c>MAXVALUE</c> survives
    /// both, and the remedy's <c>NO MAXVALUE</c> lifts it - and the integer-key read judges the sequence it caps.
    /// </summary>
    [PostgresTheory]
    [InlineData(15)]
    [InlineData(18)]
    [InlineData(19)]
    public async Task Widening_an_identity_column_widens_its_sequence_and_a_serials_needs_its_own_statement(int major)
    {
        MatrixServer server = await matrix.ServerAsync(major);
        server.SkipIfUnavailable();

        string database = await server.CreateDatabaseAsync("b1_widen", Token);
        await server.ExecuteAsync(
            "create table public.ident (id int generated by default as identity primary key); "
            + "create table public.ser (id serial primary key); "
            + "alter table public.ident alter column id type bigint; "
            + "alter table public.ser alter column id type bigint;",
            database,
            Token);

        (await SequenceOfAsync(server, database, "public.ident")).Should().Be(("bigint", long.MaxValue), "an identity's sequence follows its column");
        (await SequenceOfAsync(server, database, "public.ser")).Should().Be(("integer", int.MaxValue), "a serial's sequence keeps its own type");

        await server.ExecuteAsync(MigrationSqlText.WidenSequenceToBigint("public", "ser_id_seq")!, database, Token);
        (await SequenceOfAsync(server, database, "public.ser")).Should().Be(("bigint", long.MaxValue), "ALTER SEQUENCE ... AS bigint raises its maximum with its type");

        // W5-B1 review F8: an identity capped at MAXVALUE 1,000,000 keeps its cap through the column's widening.
        await server.ExecuteAsync(
            "create table public.capped (id int generated by default as identity (maxvalue 1000000) primary key); "
            + MigrationSqlText.WidenColumnToBigint("public", "capped", "id"),
            database,
            Token);
        (await SequenceOfAsync(server, database, "public.capped")).Should().Be(("bigint", 1_000_000), "a change of type keeps an explicit MAXVALUE");

        // The integer-key read now judges the capped bigint sequence; the remedy's NO MAXVALUE lifts it.
        await using (NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token))
        {
            HealthQuery keys = IndexLintQueries.IntegerKeys([new HealthTableTarget("public", "capped")]);
            await using NpgsqlCommand command = new(keys.Sql, connection);
            command.Parameters.AddRange(keys.Parameters.ToArray());
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);
            (await reader.ReadAsync(Token)).Should().BeTrue("a bigint sequence capped below bigint's maximum is judged");
            HealthIntegerKeyRow capped = IndexLintQueries.ReadIntegerKey(reader);
            capped.Should().BeEquivalentTo(new { Column = "id", ColumnType = "bigint", SequenceType = "bigint", FedBy = "identity", Maximum = 1_000_000L }, o => o.ExcludingMissingMembers());
        }

        await server.ExecuteAsync(MigrationSqlText.IdentityNoMaxValue("public", "capped", "id")!, database, Token);
        (await SequenceOfAsync(server, database, "public.capped")).Should().Be(("bigint", long.MaxValue), "SET NO MAXVALUE lifts the cap to the type's own");
    }

    private static async Task<(string Type, long Maximum)> SequenceOfAsync(MatrixServer server, string database, string table)
    {
        await using NpgsqlConnection connection = await server.OpenAsync(MatrixRole.Superuser, database, Token);
        await using NpgsqlCommand command = new(
            "select s.seqtypid::pg_catalog.regtype::text, s.seqmax from pg_catalog.pg_sequence s "
            + "where s.seqrelid = pg_catalog.pg_get_serial_sequence(@table, 'id')::pg_catalog.regclass",
            connection);
        command.Parameters.AddWithValue("table", table);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).Should().BeTrue();
        return (reader.GetString(0), reader.GetInt64(1));
    }

    /// <summary>A matrix read that runs <paramref name="query" /> and reads every row.</summary>
    private static MatrixRead Run(HealthQuery query) => new(query.Sql, true, async (x, t) =>
    {
        await using NpgsqlCommand command = new(query.Sql, x.Connection, x.Transaction) { CommandTimeout = x.Timeout };
        command.Parameters.AddRange(query.Parameters.Select(static p => p.Clone()).ToArray());
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(t);

        while (await reader.ReadAsync(t))
        {
        }
    });
}
