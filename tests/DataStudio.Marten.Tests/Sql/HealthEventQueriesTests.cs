using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Tests.Sql;

/// <summary>
/// The event checks' statements: what each reads, that every value is a parameter, that the traffic profile is one
/// bounded, ordered read the planner can see the bound of, and that nothing locks what it lists. No database - the live tests run them.
/// </summary>
public class HealthEventQueriesTests
{
    private const string Schema = "studio_events";

    private static readonly string[] ShapeTableNames =
        ["mt_events", "mt_streams", "mt_event_progression", "mt_high_water_skips", "mt_high_water_late_events", "mt_dcb_tag_version", "mt_parked_identities"];

    private static readonly string[] EventColumnNames = ["type", "mt_dotnet_type", "is_archived"];

    private static readonly string[] StreamColumnNames = ["version", "is_archived"];

    private static readonly string[] ProgressionNames = ["DailySales:All", "HighWaterMark"];

    private static readonly TrafficProfileShape Plain = new(Schema, "tombstone", HasBinaryData: false, HasIsArchived: true, ByTenant: false);

    public static TheoryData<string> Every()
    {
        TheoryData<string> data = new();

        foreach (string name in (string[]) ["shape", "shape-dead-letters", "statistics", "traffic", "traffic-tenants", "skips", "skips-partitioned", "late-events", "progression", "dcb"])
        {
            data.Add(name);
        }

        return data;
    }

    private static HealthQuery Build(string name) => name switch
    {
        "shape" => HealthEventQueries.EventStoreShape(Schema),
        "shape-dead-letters" => HealthEventQueries.EventStoreShape(Schema, Schema, "mt_doc_failures"),
        "statistics" => HealthEventQueries.EventStatistics(Schema),
        "traffic" => HealthEventQueries.TrafficProfile(Plain),
        "traffic-tenants" => HealthEventQueries.TrafficProfile(Plain with { ByTenant = true, HasBinaryData = true }),
        "skips" => HealthEventQueries.HighWaterSkips(Schema, HighWaterSkipsShape.Full, false),
        "skips-partitioned" => HealthEventQueries.HighWaterSkips(Schema, HighWaterSkipsShape.Full, true),
        "late-events" => HealthEventQueries.LateEvents(Schema),
        "progression" => HealthEventQueries.ProgressionModes(Schema, true, ["DailySales:All"]),
        "dcb" => HealthEventQueries.DcbTagVersion(Schema),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    /// <summary>D27: a list locks nothing it lists. None of these functions takes a lock per object, and none is here.</summary>
    [Theory]
    [MemberData(nameof(Every))]
    public void No_statement_calls_a_function_that_locks_what_it_lists_or_selects_star(string name)
    {
        string sql = Build(name).Sql;

        sql.Should().NotContain("pg_partition_").And.NotContain("pg_sequence_last_value").And.NotContain("pg_relation_size")
            .And.NotContain("pg_total_relation_size").And.NotContain("pg_table_size").And.NotContain("select *");
    }

    /// <summary>A fresh statement every call: an NpgsqlParameter belongs to one command.</summary>
    [Theory]
    [MemberData(nameof(Every))]
    public void Every_call_builds_fresh_parameters(string name)
    {
        HealthQuery first = Build(name);
        HealthQuery second = Build(name);

        first.Parameters.Should().NotIntersectWith(second.Parameters);
    }

    /// <summary>Every parameter the text names is bound, and every bound one is named.</summary>
    [Theory]
    [MemberData(nameof(Every))]
    public void The_parameters_the_text_names_are_the_ones_it_binds(string name)
    {
        HealthQuery query = Build(name);

        HashSet<string> named = [.. System.Text.RegularExpressions.Regex.Matches(query.Sql, @"@[a-z_]+").Select(static x => x.Value)];

        named.Should().BeEquivalentTo(query.ParameterNames);
    }

    [Fact]
    public void The_shape_is_a_catalog_read_with_every_name_a_value()
    {
        HealthQuery query = HealthEventQueries.EventStoreShape(Schema);

        query.Sql.Should().Contain("pg_catalog.pg_class").And.Contain("pg_catalog.pg_attribute").And.Contain("pg_catalog.pg_inherits");
        query.Sql.Should().NotContain(Schema).And.NotContain("mt_events", "names are parameters, never text");
        query.Parameters.Single(static x => x.ParameterName == "tables").Value.Should().BeEquivalentTo(ShapeTableNames);
    }

    /// <summary>
    /// CL1 item 6: the one statement the daemon checks and the event checks share - the event store's tables, its sequence
    /// (which the daemon checks' own statement used to ask about), and the dead-letter table by its own schema and name
    /// (item 3) - and every row says which schema it came from, so the dead letters can live elsewhere.
    /// </summary>
    [Fact]
    public void The_shape_asks_about_the_sequence_and_the_dead_letters_where_the_store_keeps_them()
    {
        HealthQuery query = HealthEventQueries.EventStoreShape(Schema, "ops", "mt_doc_failures");

        query.Sql.Should().StartWith("select n.nspname::text as nspname,", "a row says which schema it is in");
        query.Sql.Should().Contain("c.relname = @sequence and c.relkind = 'S'");
        query.Sql.Should().Contain("n.nspname = @dead_letter_schema and c.relname = @dead_letter_table and c.relkind in ('r', 'p')");
        query.Sql.Should().NotContain("ops").And.NotContain("mt_doc_failures", "names are parameters, never text");

        query.Parameters.Single(static x => x.ParameterName == "sequence").Value.Should().Be("mt_events_sequence");
        query.Parameters.Single(static x => x.ParameterName == "dead_letter_schema").Value.Should().Be("ops");
        query.Parameters.Single(static x => x.ParameterName == "dead_letter_table").Value.Should().Be("mt_doc_failures");
    }

    /// <summary>
    /// A host that hides <c>DeadLetterEvent</c> gets a shape that does not name its table at all: the caller passes no
    /// dead-letter table, and the statement has no clause and no parameter for one.
    /// </summary>
    [Fact]
    public void Without_a_dead_letter_table_the_shape_names_none()
    {
        HealthQuery query = HealthEventQueries.EventStoreShape(Schema);

        query.Sql.Should().NotContain("dead_letter");
        query.ParameterNames.Should().BeEquivalentTo("@schema", "@tables", "@sequence");

        Action half = () => HealthEventQueries.EventStoreShape(Schema, "ops", null);
        half.Should().Throw<ArgumentException>("a dead-letter table is named by its schema and its name, or not at all");
    }

    [Fact]
    public void The_statistics_read_pg_stats_and_never_return_a_partitions_name()
    {
        HealthQuery query = HealthEventQueries.EventStatistics(Schema);

        query.Sql.Should().Contain("pg_catalog.pg_stats").And.Contain("pg_catalog.pg_inherits").And.Contain("pg_stat_get_last_autoanalyze_time");
        query.Sql.Should().NotContain("from \"" + Schema + "\"", "no event table is read, only the catalog's statistics about them");

        int select = query.Sql.LastIndexOf("select k.root", StringComparison.Ordinal);
        string output = query.Sql[select..query.Sql.IndexOf("from kept k", select, StringComparison.Ordinal)];
        output.Should().NotContain("relname", "a partition's name spells its tenant under per-tenant partitioning");

        query.Parameters.Single(static x => x.ParameterName == "event_columns").Value.Should().BeEquivalentTo(EventColumnNames);
        query.Parameters.Single(static x => x.ParameterName == "stream_columns").Value.Should().BeEquivalentTo(StreamColumnNames);
        query.Parameters.Single(static x => x.ParameterName == "max_relations").Value.Should().Be(HealthEventQueries.MaxStatisticsRelations);
    }

    [Fact]
    public void The_traffic_profile_is_the_newest_hundred_thousand_events_as_an_ordered_limit_the_planner_can_see()
    {
        HealthQuery query = HealthEventQueries.TrafficProfile(Plain);

        query.Sql.Should().Contain("from \"studio_events\".\"mt_events\" e\n   order by e.seq_id desc\n   limit @window\n",
            "an ordered limit is an Index Scan Backward of the primary key, stopped at the bound");
        query.Sql.Should().NotContain("newest").And.NotContain("- @window",
            "a bound computed in an InitPlan is invisible to the planner, which then chose a Seq Scan of the whole table");
        query.Sql.Should().Contain("win as materialized", "every branch reads one window, so the table is read once");
        query.Sql.Split("\"mt_events\"").Length.Should().Be(2, "mt_events is named once, by the window");
        query.Parameters.Single(static x => x.ParameterName == "window").Value.Should().Be(100_000L);
        query.Parameters.Single(static x => x.ParameterName == "tombstone").Value.Should().Be("tombstone");
    }

    [Fact]
    public void The_traffic_profile_groups_a_stream_by_its_id_alone_unless_the_store_is_conjoined()
    {
        string plain = HealthEventQueries.TrafficProfile(Plain).Sql;
        string conjoined = HealthEventQueries.TrafficProfile(Plain with { ByTenant = true }).Sql;

        plain.Should().Contain("(select 'stream', w.stream, null::text,")
            .And.Contain("group by w.stream\n  order by 4 desc, 2\n  limit @max_streams)",
                "rows of one stream that carry different tenant ids are still one stream, and one finding key");
        plain.Should().NotContain("group by w.tenant_id, w.stream");
        plain.Should().Contain("e.xmin::text::bigint as xact", "the window carries each row's writing transaction")
            .And.Contain("pg_catalog.count(distinct w.xact)\n   from win w\n  where w.type <> @tombstone",
                "a stream's rate counts the transactions that wrote it, so one bulk SaveChanges is one writer");
        plain.Split("count(distinct w.xact)").Length.Should().Be(2, "only the stream rows count transactions");
        conjoined.Should().Contain("(select 'stream', w.stream, w.tenant_id,")
            .And.Contain("group by w.tenant_id, w.stream\n  order by 4 desc, 3, 2\n  limit @max_streams)",
                "on a conjoined store two tenants may each have a stream of the same id");
    }

    [Fact]
    public void The_traffic_profile_computes_its_percentiles_in_the_database_and_ships_no_payload()
    {
        string sql = HealthEventQueries.TrafficProfile(Plain).Sql;

        sql.Should().Contain("pg_catalog.pg_column_size(e.data)").And.Contain("percentile_disc(0.95::float8) within group (order by w.bytes)");
        sql.Should().NotContain("e.data,").And.NotContain("e.data\n", "the payload itself is never selected");
        sql.Should().Contain("where w.type <> @tombstone", "Marten's own tombstone stream is never the hottest one");
    }

    [Fact]
    public void The_traffic_profile_adds_binary_payloads_and_the_tenant_rows_only_when_asked()
    {
        string plain = HealthEventQueries.TrafficProfile(Plain).Sql;
        string full = HealthEventQueries.TrafficProfile(Plain with { HasBinaryData = true, ByTenant = true }).Sql;
        string noArchive = HealthEventQueries.TrafficProfile(Plain with { HasIsArchived = false }).Sql;

        plain.Should().NotContain("bdata").And.NotContain("'tenant'");
        full.Should().Contain("coalesce(pg_catalog.pg_column_size(e.bdata), 0)").And.Contain("(select 'tenant'");
        noArchive.Should().Contain("false as archived").And.NotContain("e.is_archived");
    }

    [Fact]
    public void Without_tenant_partitioning_the_skips_are_the_primary_keys_last_rows_with_the_servers_clock()
    {
        HealthQuery query = HealthEventQueries.HighWaterSkips(Schema, HighWaterSkipsShape.Full, tenantPartitioned: false);

        query.Sql.Should().Contain("from \"studio_events\".\"mt_high_water_skips\" s");
        query.Sql.Should().Contain("order by s.ending_sequence desc\n   limit @limit", "the primary-key walk, which is time order for the one store-wide mark")
            .And.NotContain("order by s.\"timestamp\"", "an unindexed column would make it a read of the whole table")
            .And.EndWith("order by k.ending_sequence desc nulls last");
        query.Sql.Should().Contain("s.tenant_id::text as tenant_id").And.Contain("s.reason::text as reason").And.Contain("s.closed_at as closed_at");
        query.Sql.Should().Contain("pg_catalog.transaction_timestamp() as server_now");
        query.Sql.Should().Contain("left join lateral", "the clock comes back even when no gap was ever skipped");
        query.Parameters.Should().ContainSingle().Which.Value.Should().Be(HealthEventQueries.MaxSkipRows);
    }

    [Fact]
    public void Under_tenant_partitioning_the_skips_are_ordered_by_time_then_mark_because_the_marks_sequences_are_unrelated()
    {
        HealthQuery query = HealthEventQueries.HighWaterSkips(Schema, HighWaterSkipsShape.Full, tenantPartitioned: true);

        query.Sql.Should().Contain("order by s.\"timestamp\" desc nulls last, s.tenant_id, s.ending_sequence desc\n   limit @limit")
            .And.EndWith("order by k.skipped_at desc nulls last, k.tenant_id, k.ending_sequence desc nulls last");
        query.Parameters.Should().ContainSingle().Which.Value.Should().Be(HealthEventQueries.MaxSkipRows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_skips_column_the_database_does_not_have_yet_is_read_as_null_and_never_named(bool partitioned)
    {
        HealthQuery old = HealthEventQueries.HighWaterSkips(Schema, new HighWaterSkipsShape(false, false, false), partitioned);

        old.Sql.Should().Contain("null::text as tenant_id").And.Contain("null::text as reason").And.Contain("null::timestamptz as closed_at").And.Contain("null::bigint[] as gaps");
        old.Sql.Should().NotContain("s.tenant_id").And.NotContain("s.reason").And.NotContain("s.closed_at").And.NotContain("s.gaps");

        HealthEventQueries.HighWaterSkips(Schema, HighWaterSkipsShape.Full, partitioned).Sql.Should().Contain("s.gaps as gaps");

        HealthQuery partial = HealthEventQueries.HighWaterSkips(Schema, new HighWaterSkipsShape(true, false, true), partitioned);
        partial.Sql.Should().Contain("s.tenant_id::text").And.Contain("null::text as reason").And.Contain("s.closed_at");
    }

    [Fact]
    public void The_late_events_table_is_read_only_with_the_columns_the_read_walks()
    {
        EventStoreRelation full = new("mt_high_water_late_events", "r", ["seq_id", "tenant_id", "detected_at", "skip_reason"], 0);
        EventStoreRelation noTime = new("mt_high_water_late_events", "r", ["seq_id", "tenant_id"], 0);

        LateEventsShape.CanBeRead(full).Should().BeTrue();
        LateEventsShape.CanBeRead(noTime).Should().BeFalse();
        LateEventsShape.Of(full).Should().Be(new LateEventsShape(true, false));
    }

    [Fact]
    public void The_skips_shape_is_read_off_the_catalogs_columns()
    {
        EventStoreRelation table = new("mt_high_water_skips", "r", ["ending_sequence", "starting_sequence", "timestamp", "tenant_id", "reason"], 0);

        HighWaterSkipsShape.Of(table).Should().Be(new HighWaterSkipsShape(true, true, false, false));
        HighWaterSkipsShape.Of(new EventStoreRelation("mt_high_water_skips", "r", ["ending_sequence", "starting_sequence", "gaps"], 0)).HasGaps.Should().BeTrue();
    }

    [Fact]
    public void The_late_events_read_is_one_bounded_statement_with_every_value_a_parameter()
    {
        HealthQuery query = HealthEventQueries.LateEvents(Schema);

        query.Sql.Should().Contain("from \"studio_events\".\"mt_high_water_late_events\" e");
        query.Sql.Should().NotContain("server_now", "the clock is not read: the window is measured by the server in the statement");
        query.Sql.Should().Contain("order by e.seq_id desc, e.tenant_id desc").And.Contain("limit @limit", "the sums run over a bounded subquery");
        query.Sql.Should().Contain("filter (where l.detected_at >= pg_catalog.transaction_timestamp() - (@window_seconds * interval '1 second'))")
            .And.Contain("l.skip_reason = @proven").And.Contain("cardinality(l.repaired_projections)").And.Contain("pg_catalog.max(l.detected_at)");
        query.Sql.Should().NotContain("Proven").And.NotContain("86400", "no value is spelled into the statement");
        query.Parameters.Select(static x => x.ParameterName).Should().BeEquivalentTo(["window_seconds", "proven", "limit"]);
        query.Parameters.Single(static x => x.ParameterName == "window_seconds").Value.Should().Be(86_400);
        query.Parameters.Single(static x => x.ParameterName == "proven").Value.Should().Be("Proven");
        query.Parameters.Single(static x => x.ParameterName == "limit").Value.Should().Be(1_001, "one more than the cap, so 1,001 reads 1,000 or more");
    }

    [Fact]
    public void A_late_events_column_the_database_does_not_have_is_read_as_null_and_a_window_is_a_value()
    {
        HealthQuery query = HealthEventQueries.LateEvents(Schema, new LateEventsShape(false, false), 3_600);

        query.Sql.Should().Contain("null::text as skip_reason").And.Contain("null::text[] as repaired_projections");
        query.Sql.Should().NotContain("e.skip_reason").And.NotContain("e.repaired_projections");
        query.Parameters.Single(static x => x.ParameterName == "window_seconds").Value.Should().Be(3_600);

        Action refused = () => HealthEventQueries.LateEvents(Schema, null, 0);
        refused.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void The_progression_read_asks_for_mode_only_where_the_table_has_it_and_always_for_the_mark()
    {
        HealthQuery withMode = HealthEventQueries.ProgressionModes(Schema, true, ["DailySales:All"]);
        HealthQuery withoutMode = HealthEventQueries.ProgressionModes(Schema, false, ["DailySales:All"]);

        withMode.Sql.Should().Contain("p.mode::text as mode");
        withoutMode.Sql.Should().Contain("null::text as mode").And.NotContain("p.mode");
        withMode.Sql.Should().Contain("p.name = any(@names)").And.EndWith("limit 1001");
        withMode.Parameters.Single().Value.Should().BeEquivalentTo(ProgressionNames);
    }

    [Fact]
    public void The_dcb_read_is_the_collectors_counters_and_names_the_table_as_a_value()
    {
        HealthQuery query = HealthEventQueries.DcbTagVersion(Schema);

        query.Sql.Should().Contain("pg_stat_get_tuples_updated").And.Contain("pg_stat_get_tuples_hot_updated").And.Contain("reloptions");
        query.Sql.Should().NotContain("mt_dcb_tag_version");
        query.Parameters.Select(static x => x.Value).Should().BeEquivalentTo(new object[] { Schema, "mt_dcb_tag_version" });
    }

    [Theory]
    [InlineData("bad\"schema")]
    [InlineData("nul\0schema")]
    public void A_schema_that_cannot_be_quoted_is_refused(string schema)
    {
        Action build = () => HealthEventQueries.HighWaterSkips(schema, HighWaterSkipsShape.Full, false);

        build.Should().Throw<ArgumentException>();
    }
}
