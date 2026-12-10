using System.Text.RegularExpressions;

using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>
/// W5-B1's statements hold D27 in their text: a list locks nothing it lists - no size function, no <c>pg_partition_tree</c>,
/// no sequence value, no deparse that opens what it describes - and every built-in is <c>pg_catalog</c>-qualified. The live
/// half is <c>LintMatrixLiveTests</c>, behind a held <c>ACCESS EXCLUSIVE</c> on 14 and 18, and the version matrix's
/// <c>MatrixReads</c> on every leg; <c>IndexLintLiveTests</c> runs the sweep under the probe that sees any lock.
/// </summary>
public partial class LintQueriesTests
{
    public static TheoryData<string> Statements =>
    [
        .. IndexLintQueries.ListStatements.Select((_, i) => "IndexLintQueries[" + i + "]"),
        .. PartitionQueries.ListStatements.Select((_, i) => "PartitionQueries[" + i + "]"),
        .. ColumnSkewQueries.ListStatements.Select((_, i) => "ColumnSkewQueries[" + i + "]"),
        .. ColumnValueRowsQueries.ListStatements.Select((_, i) => "ColumnValueRowsQueries[" + i + "]"),
    ];

    private static string Sql(string name)
    {
        int index = int.Parse(name[(name.IndexOf('[', StringComparison.Ordinal) + 1)..^1], System.Globalization.CultureInfo.InvariantCulture);

        return name.StartsWith("IndexLint", StringComparison.Ordinal) ? IndexLintQueries.ListStatements[index]
            : name.StartsWith("ColumnSkew", StringComparison.Ordinal) ? ColumnSkewQueries.ListStatements[index]
            : name.StartsWith("ColumnValueRows", StringComparison.Ordinal) ? ColumnValueRowsQueries.ListStatements[index]
            : PartitionQueries.ListStatements[index];
    }

    /// <summary>
    /// INT-W1: the health runner's one preamble statement pins <c>search_path</c> as every catalog read does and <c>DateStyle</c>
    /// to ISO beside it - the output style alone, local to the transaction, with no value from anybody - so T20 reads its bounds
    /// on any server. The live half is <c>PartitionHeadroomLiveTests</c>, on a database whose sessions default to <c>SQL, DMY</c>.
    /// </summary>
    [Fact]
    public void The_health_runner_pins_search_path_and_an_ISO_DateStyle_for_its_transaction_only()
    {
        HealthSessionQueries.PinSessionSql.Should().Contain("pg_catalog.set_config('search_path', 'pg_catalog', true)")
            .And.Contain("pg_catalog.set_config('datestyle', 'ISO', true)")
            .And.NotContain("@", "a session setting takes no value from anybody")
            .And.NotContain("MDY").And.NotContain("DMY", "only the output style is set; the field order stays the session's");
        PartitionBoundText.IsIsoDateStyle("ISO, DMY").Should().BeTrue("what a DMY session reads back under the pin");
    }

    /// <summary>
    /// JIT-1: the same preamble pins <c>jit</c> to <c>off</c> where it is <c>on</c>, local to the transaction (the third argument), because compiling
    /// the big catalog statements was about 90% of their time; and what it pins is a setting the Server page reports, so the
    /// settings read takes <c>reset_val</c> for it, as for the three timeouts the read-only transaction sets.
    /// </summary>
    [Fact]
    public void The_health_runner_pins_jit_off_for_its_transaction_only_and_the_settings_read_takes_its_reset_value()
    {
        HealthSessionQueries.PinSessionSql.Should().Contain(
                "case when pg_catalog.current_setting('jit') = 'on' then pg_catalog.set_config('jit', 'off', true) end",
                "pinned only where it is on, so a server's own off keeps its source, and local to the transaction")
            .And.NotContain("false)", "no pin outlives the transaction on the pooled connection")
            .And.NotContain("\\", "no backslash in SQL text (standard_conforming_strings = off)");

        ServerPostureQueries.StudioSetSettings.Should().Contain("jit", "inside the pinned transaction setting says off, whatever the server has");
    }

    [Fact]
    public void X4s_reads_deparse_only_bounds_with_no_relation_and_leave_the_parsing_to_the_studio()
    {
        // The partition read returns the bound text and parses nothing in SQL (PartitionBoundText does), reads the session's
        // DateStyle with it, and finds a DEFAULT partition by pg_partitioned_table.partdefid rather than by deparsing.
        PartitionQueries.PartitionsSql.Should().Contain("pg_catalog.current_setting('DateStyle')").And.Contain("p.partdefid")
            .And.NotContain("::timestamptz").And.NotContain("btrim").And.NotContain("pg_stat_all_tables");
        PartitionQueries.PartitionsSql.Should().Contain("k.partstrat = 'r'", "only a range's own partitions are deparsed, never a tenant list's");
        PartitionQueries.PartitionsSql.Should().Contain("pg_catalog.pg_stat_get_live_tuples(c.oid)", "where the rows stop, from a counter");

        // T18's read: the column is a parameter, the statistics are the leaves' own, and pg_stats is asked only where the role
        // may read the column - which comes back beside it.
        ColumnSkewQueries.SkewSql.Should().Contain("a.attname = @column").And.Contain("s.attname = @column").And.Contain("not s.inherited")
            .And.Contain("pg_catalog.has_column_privilege(lf.oid, a.attnum, 'SELECT')")
            .And.Contain("pg_catalog.pg_get_expr(c.relpartbound, 0)")
            .And.Contain("limit 2", "only the two largest values come back: a tenant partition's name is never listed");
        ColumnSkewQueries.Skew([new HealthTableTarget("app", "orders")], "tenant_id").ParameterNames.Should().Equal("@schemas", "@tables", "@column");
    }

    /// <summary>
    /// 1.2-SCOPE-2: the Tenants overview's two reads take their values as parameters, deparse a bound with no relation, never list a
    /// partition's name, and answer for the caller's values alone.
    /// </summary>
    [Fact]
    public void The_column_value_reads_take_values_as_parameters_and_return_no_partition_name()
    {
        ColumnValueRowsQueries.PartitionRowsSql.Should().Contain("= any(@bounds)").And.Contain("pg_catalog.pg_get_expr(c.relpartbound, 0)")
            .And.Contain("pg_catalog.pg_inherits").And.NotContain("pg_partition_tree").And.NotContain("pg_get_partkeydef");
        ColumnValueRowsQueries.StatisticsRowsSql.Should().Contain("v.value = any(@values)").And.Contain("pg_catalog.unnest(@values)")
            .And.Contain("not s.inherited").And.Contain("pg_catalog.has_column_privilege(lf.oid, a.attnum, 'SELECT')");

        // The select lists: a name is the partitioned parent's (a table the caller listed), the bound the caller's own text, and no
        // partition's relname - a leaf's name is selected into a column only inside the CTEs, never into the result.
        string partitionSelect = ColumnValueRowsQueries.PartitionRowsSql[ColumnValueRowsQueries.PartitionRowsSql.LastIndexOf("select l.nspname", StringComparison.Ordinal)..];
        partitionSelect.Should().NotContain("c.relname").And.NotContain("ch.relname");

        HealthQuery partitions = ColumnValueRowsQueries.PartitionRows([new HealthTableTarget("app", "orders")], "tenant_id", ["FOR VALUES IN ('acme')"]);
        partitions.ParameterNames.Should().BeEquivalentTo("@schemas", "@tables", "@column", "@bounds");
        partitions.Sql.Should().NotContain("acme", "the values travel as parameters");

        HealthQuery statistics = ColumnValueRowsQueries.StatisticsRows([new HealthTableTarget("app", "orders")], "tenant_id", ["acme", "o'hara"]);
        statistics.ParameterNames.Should().BeEquivalentTo("@schemas", "@tables", "@column", "@values");
        statistics.Sql.Should().NotContain("acme").And.NotContain("hara");
    }

    [Theory]
    [MemberData(nameof(Statements))]
    public void A_list_locks_nothing_it_lists(string name)
    {
        string sql = Sql(name);

        Locking().IsMatch(sql).Should().BeFalse(name + ": a size function queues behind a migration, pg_partition_tree locks every partition, and a sequence's value is read only under a lock (D27, B0 §3)");
        OpeningDeparse().IsMatch(sql).Should().BeFalse(name + ": these deparse functions open what they describe and queue behind ACCESS EXCLUSIVE (14-18, measured 2026-10-26)");
        ExpressionWithRelation().IsMatch(sql).Should().BeFalse(name + ": pg_get_expr with a relation opens it; with 0 it opens nothing");
        sql.Should().NotContain("pg_sequences", "the view locks every sequence it lists on 18 (B0 §3)");
    }

    [Theory]
    [MemberData(nameof(Statements))]
    public void Every_built_in_is_pg_catalog_qualified(string name)
    {
        foreach (Match call in UnqualifiedCall().Matches(Sql(name)))
        {
            Keywords.Should().Contain(call.Groups[1].Value, name + " calls " + call.Groups[1].Value + "() without pg_catalog.");
        }
    }

    [Fact]
    public void The_partition_read_deparses_a_bound_with_no_relation_and_the_index_read_never_deparses_for_b1()
    {
        PartitionQueries.PartitionsSql.Should().Contain("pg_catalog.pg_get_expr(m.relpartbound, 0)");
        PartitionQueries.PartitionsSql.Should().Contain("pg_catalog.pg_inherits").And.NotContain("pg_get_partkeydef");

        // The columns W5-B1 adds to the shared index read are catalog values: the deparse stays behind the pg_locks guard.
        string added = HealthTableQueries.IndexesSql[HealthTableQueries.IndexesSql.IndexOf("i.root_oid in (select lk.oid from locked lk) or i.partition_locked,", StringComparison.Ordinal)..];
        added.Should().NotContain("pg_get_indexdef").And.Contain("last_idx_scan");

        // #182 and REVIEW-FK-3 B1: the widths are one scalar lookup per key column, as before, because the planner turns each into index
        // lookups on pg_class, pg_attribute and pg_statistic; a set-based join to pg_stats inside the correlated subplan loads the whole
        // view and rescans it for every key (18.6, 1,202 indexes and 9,924 statistics rows: the read went from about 1.4 s to 3.8 s). Only the
        // partitions' average is no set-based CTE either (REVIEW-FK-3 B2: a join hashed the whole view, 110 ms on a 140 ms read, growing with the
        // database's statistics): it is the same per-key lookups, run for a partitioned index's 8 largest partitions alone (tenant and time partitions of one table have near-identical key widths, and the lookups per key position are the remaining cost). Those 8 are
        // picked once per partitioned index, by a narrow `leaves` CTE (B3: a pick that scanned the whole partition tree for every partitioned
        // index was quadratic in the schema, 165 to 962 ms over 100 partitioned tables of 50 partitions), and `offset 0` keeps the planner
        // from flattening the lateral, which would run each lookup once per use of the width. No deparse.
        string sql = HealthTableQueries.IndexesSql;
        sql.Should().NotContain("leaf_widths").And.NotContain("own_widths").And.NotContain("parent_widths").And.NotContain("materialized");
        sql.Should().Contain("leaves as (").And.Contain("[1:8] as relids").And.Contain("order by d.reltuples desc, d.oid")
            .And.Contain("left join leaves lv on lv.root = i.oid").And.Contain("pg_catalog.unnest(lv.relids) as t(relid)");
        sql.Should().NotContain("from tree t0").And.NotContain("limit 32");
        Regex.Count(sql, @"\boffset 0\b").Should().Be(1, "the lateral is not flattened");
        Regex.Count(sql, @"st\.avg_width").Should().Be(4,
            "scalar lookups: an own column, an own expression, a partition's (by the column's name) and the parent's inherited row");
        Regex.IsMatch(sql, @"pg_stats\s+\w+\s+on\s+(?:(?!\bjoin\b|\bwhere\b|\bgroup\b)[\s\S])*?\bor\b", RegexOptions.None, TimeSpan.FromSeconds(2))
            .Should().BeFalse("an OR in a pg_stats join measured 2.1 s against 120 ms over 2,000 partitions");
        sql.Should().NotContain("\\", "no backslash in a SQL literal: standard_conforming_strings = off reads it as an escape");

        // T25's widths are every stored column's, INCLUDE ones too; the coverage keys stay the key columns (W5-B1 review F6).
        added.Should().Contain("a.attnum between 1 and i.indnatts").And.Contain("::pg_catalog.int2[])[1:i.indnkeyatts],");
        sql.Should().Contain("[1:i.indnatts]");
        IndexLintQueries.IntegerKeysSql.Should().Contain("q.seqmax < 9223372036854775807", "a bigint sequence capped by its own MAXVALUE is judged (F8)");
        PartitionQueries.PartitionsSql.Should().Contain("pg_catalog.current_setting('TimeZone')", "months are looked for in the session's zone (F10)");
    }

    /// <summary>
    /// #178: the indexes built on a judged partitioned table's partitions that none of its own indexes holds come back in the one
    /// statement, by two recursive CTEs over <c>pg_inherits</c> - never <c>pg_partition_tree</c>, never a deparse of a partition's
    /// index behind a lock: every lock test and tree walk is by the judged table (<c>root_oid</c>), and a lock on the partition itself
    /// (<c>partition_locked</c>) makes the table a locked one.
    /// </summary>
    [Fact]
    public void The_index_read_returns_the_partition_indexes_no_own_index_holds_and_locks_them_by_their_root()
    {
        string sql = HealthTableQueries.IndexesSql;

        sql.Should().Contain("leaf_tree (root, relid, relkind) as (").And.Contain("held (relid) as (")
            .And.Contain("where t.relkind = 'p' and ch.relispartition")
            .And.Contain("join pg_catalog.pg_class lt on lt.oid = t.relid and lt.relkind = 'r'")
            .And.Contain("where x.indexrelid not in (select h.relid from held h)")
            .And.Contain("where l.relkind = 'p' and x.indisvalid", "held starts from the table's valid indexes: one attached to an index still invalid is planned on, and returned")
            .And.Contain("ic.relispartition as attached_elsewhere");
        sql.Should().NotContain("pg_partition_tree");

        Regex.Matches(sql, @"i\.root_oid in \(select lk\.oid from locked lk\) or i\.partition_locked").Should().HaveCount(3, "both deparse guards and the TableLocked column");
        sql.Should().Contain("lt.oid in (select k.oid from pg_catalog.unnest(@exclusive_locks::oid[]) as k(oid)) as partition_locked",
            "a lock on the partition itself: its index is never deparsed behind it, and the table it belongs to is counted locked");
        sql.Should().NotContain("i.table_oid in (select lk.oid from locked lk)");
        Regex.Matches(sql, @"from table_tree t where t\.root = i\.root_oid").Should().HaveCount(2, "the partitioned-index branch of the build phase, and the table's");
        sql.Should().NotContain("t.root = i.table_oid");

        // The index's own table keeps table_oid: its referenced columns, collations and widths are the partition's.
        sql.Should().Contain("a.attrelid = i.table_oid").And.Contain("where ia.attrelid = i.oid");
        sql.Should().Contain("st.schemaname = i.rel_nspname and st.tablename = i.rel_name").And.Contain("st.schemaname = i.rel_nspname and st.tablename = i.index_name");

        // The mapping of the partition's attributes to the table's, by name, and the partition's writes, as the last columns.
        sql.Should().Contain("pa.attrelid = i.root_oid and pa.attname = la.attname and pa.attnum > 0 and not pa.attisdropped")
            .And.Contain("s2.n_tup_ins + s2.n_tup_upd + s2.n_tup_del");
        sql.IndexOf("i.partition_schema::text,", StringComparison.Ordinal).Should().BeGreaterThan(sql.IndexOf("pg_catalog.pg_snapshot_xmin(sn.snapshot)::text::bigint", StringComparison.Ordinal),
            "appended after the last column the sweep's other readers know");
    }

    /// <summary>
    /// V2ST: the constraint an index backs and the foreign keys that depend on it are read against the table each row is on, so a
    /// partition row gets its own: a constraint defined on one partition alone, a foreign key into a partition.
    /// </summary>
    [Fact]
    public void The_constraints_and_dependents_ctes_read_the_tables_the_index_rows_are_on_not_only_the_listed_ones()
    {
        string sql = HealthTableQueries.IndexesSql;
        string constraints = sql[sql.IndexOf("constraints as (", StringComparison.Ordinal)..sql.IndexOf("dependents as (", StringComparison.Ordinal)];
        string dependents = sql[sql.IndexOf("dependents as (", StringComparison.Ordinal)..sql.IndexOf("table_tree (root, relid) as (", StringComparison.Ordinal)];

        constraints.Should().Contain("con.conrelid in (select i.table_oid from indexes i)").And.NotContain("from listed l");
        dependents.Should().Contain("con.confrelid in (select i.table_oid from indexes i)").And.NotContain("from listed l");
    }

    [Fact]
    public void The_counters_age_read_names_the_last_scan_columns_only_from_16()
    {
        IndexLintQueries.CountersAge([], lastScanColumns: false).Sql.Should().NotContain("last_seq_scan").And.NotContain("last_idx_scan");
        IndexLintQueries.CountersAge([], lastScanColumns: true).Sql.Should().Contain("s.last_seq_scan, s.last_idx_scan").And.Contain("pg_catalog.pg_stat_all_indexes");
        IndexLintQueries.CountersAgeSql.Should().Contain("not c.relisshared", "a shared catalog's statistics are the cluster's, not this database's");
    }

    [Fact]
    public void The_integer_key_read_follows_pg_depend_and_never_matches_nextval_in_text()
    {
        IndexLintQueries.IntegerKeysSql.Should().Contain("dep.deptype in ('a', 'i')").And.Contain("dep.deptype = 'n'")
            .And.NotContain("nextval").And.NotContain("adbin");
    }

    [Theory]
    [InlineData("select pg_catalog.pg_get_expr(c.relpartbound, c.oid) from pg_catalog.pg_class c", true)]
    [InlineData("select pg_catalog.pg_get_expr(c.relpartbound,c.oid)", true)]
    [InlineData("select pg_catalog.pg_get_expr(c.relpartbound, 0) from pg_catalog.pg_class c", false)]
    [InlineData("select pg_catalog.pg_get_expr(c.relpartbound,0)", false)]
    public void The_screens_still_see_an_offender(string sql, bool offends)
    {
        // Anti-vacuity: the screens above are only as good as their patterns.
        ExpressionWithRelation().IsMatch(sql).Should().Be(offends);
        Locking().IsMatch("select pg_catalog.pg_total_relation_size(c.oid)").Should().BeTrue();
        Locking().IsMatch("select pg_catalog.pg_sequence_last_value(s.oid)").Should().BeTrue();
        OpeningDeparse().IsMatch("select pg_catalog.pg_get_partkeydef(c.oid)").Should().BeTrue();
        UnqualifiedCall().Matches("select format_type(a.atttypid, a.atttypmod), pg_catalog.lower(x)").Select(static x => x.Groups[1].Value)
            .Should().Equal("format_type");
    }

    private static readonly string[] Keywords =
    [
        "any", "all", "exists", "in", "coalesce", "greatest", "least", "case", "u", "ordinality", "select", "and", "or", "not",
        "when", "then", "else", "is", "on", "as", "filter", "from", "extract", "rows", "lateral", "union", "where", "join",
        "listed", "tree", "keys", "referenced", "leaves", "fed", "members", "keyed", "bounds", "valued", "read_back", "settings",
        "judged", "sized", "candidates", "h", "x", "d", "b", "n", "m", "v", "w", "sampled", "plain", "partitioned", "leaf_tree", "held",

        // ARRAY(subquery) is syntax, not a function: it cannot be schema-qualified (#179's cast columns).
        "array",
    ];

    [GeneratedRegex(@"pg_(?:total_)?relation_size|pg_indexes_size|pg_table_size|pg_database_size|pg_partition_(?:tree|ancestors|root)|pg_sequence_last_value", RegexOptions.IgnoreCase)]
    private static partial Regex Locking();

    [GeneratedRegex(@"pg_get_(?:indexdef|viewdef|constraintdef|triggerdef|partkeydef|ruledef)", RegexOptions.IgnoreCase)]
    private static partial Regex OpeningDeparse();

    [GeneratedRegex(@"pg_get_expr\s*\([^,()]+,(?>\s*)(?!0\s*\))", RegexOptions.IgnoreCase)]
    private static partial Regex ExpressionWithRelation();

    [GeneratedRegex(@"(?<![.\w""])([a-z_]+)\s*\(")]
    private static partial Regex UnqualifiedCall();
}
