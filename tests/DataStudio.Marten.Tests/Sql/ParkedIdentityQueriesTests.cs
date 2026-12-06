using DataStudio.Marten.Internal.Sql;

using Npgsql;

namespace DataStudio.Marten.Tests.Sql;

/// <summary>
/// Task x6sz: the statements that read <c>mt_parked_identities</c> (Marten 10). Each test pins one rule the studio keeps about them: only parameters carry values, a pinned
/// tenant narrows the counts and the list, the page is bounded, and the existence of the table is asked of the catalog and nothing else.
/// </summary>
public class ParkedIdentityQueriesTests
{
    private const string Schema = "studio_events";

    private static readonly (string Name, int Version)[] Current = [("DailySales", 1), ("Orders", 3)];

    private static readonly string[] CurrentNames = ["DailySales", "Orders"];

    private static readonly int[] CurrentVersions = [1, 3];

    [Fact]
    public void The_table_is_probed_in_the_catalog_with_the_schema_and_the_name_as_parameters()
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildTableProbe(Schema);

        command.CommandText.Should().Contain("pg_catalog.pg_class").And.Contain("pg_catalog.pg_namespace")
            .And.Contain("n.nspname = @schema").And.Contain("c.relname = @table").And.Contain("c.relkind in ('r', 'p')");
        command.CommandText.Should().NotContain(Schema).And.NotContain("mt_parked_identities", "the identifiers are parameters, and nothing is read from the table itself");
        command.Parameters["schema"].Value.Should().Be(Schema);
        command.Parameters["table"].Value.Should().Be("mt_parked_identities");
    }

    [Fact]
    public void The_counts_group_by_projection_and_shard_and_carry_the_quoted_table()
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildCounts(Schema, tenantId: null, Current);

        command.CommandText.Should().Contain("from \"studio_events\".\"mt_parked_identities\" p")
            .And.Contain("group by p.projection_name, p.shard_key, p.tenant_id")
            .And.Contain("pg_catalog.count(*)")
            .And.Contain("limit @limit");
        command.Parameters["limit"].Value.Should().Be(DataStudio.StoreKit.Services.Projections.ParkedIdentityLimits.MaxCountGroups + 1, "one group more than the cap, so that hitting it is known");

        // Only each registered projection's current version: the names and versions are two parameter arrays the statement joins on.
        command.CommandText.Should().Contain("join rows from (pg_catalog.unnest(@names), pg_catalog.unnest(@versions))").And.Contain("v.vers = p.projection_version");
        command.Parameters["names"].Value.Should().BeEquivalentTo(CurrentNames);
        command.Parameters["versions"].Value.Should().BeEquivalentTo(CurrentVersions);
        command.CommandText.Should().NotContain("DailySales", "a name is a value, never statement text");
        command.CommandText.Should().NotContain("parked_count", "the progression table's count is store-wide; only the list itself is counted");
    }

    [Fact]
    public void A_pinned_tenant_filters_the_counts_and_an_unpinned_scope_does_not()
    {
        using NpgsqlCommand pinned = ParkedIdentityQueries.BuildCounts(Schema, "acme", Current);
        using NpgsqlCommand open = ParkedIdentityQueries.BuildCounts(Schema, null, Current);

        pinned.CommandText.Should().Contain("where p.tenant_id = @tenant");
        pinned.Parameters["tenant"].Value.Should().Be("acme");
        pinned.CommandText.Should().NotContain("acme", "a tenant is a value, never statement text");

        open.CommandText.Should().NotContain("where p.tenant_id", "the tenant is still a column of the grouping, so a per-tenant shard row can count its own");
        open.Parameters.Contains("tenant").Should().BeFalse();
    }

    [Fact]
    public void A_pinned_tenant_filters_the_list_and_an_unpinned_scope_does_not()
    {
        ParkedIdentityQuery query = new() { ProjectionName = "DailySales" };

        using NpgsqlCommand pinned = ParkedIdentityQueries.BuildPage(Schema, query, "acme", 1);
        using NpgsqlCommand open = ParkedIdentityQueries.BuildPage(Schema, query, null, 1);

        pinned.CommandText.Should().Contain("and p.tenant_id = @tenant");
        pinned.Parameters["tenant"].Value.Should().Be("acme");
        open.CommandText.Should().NotContain("tenant_id =");
        open.Parameters.Contains("tenant").Should().BeFalse();
    }

    [Fact]
    public void Every_value_of_the_list_is_a_parameter_and_the_text_columns_are_cut_in_the_statement()
    {
        ParkedIdentityQuery query = new() { ProjectionName = "Daily'; drop table x;--", ShardKey = "A\"ll", Offset = 100, PageSize = 25 };

        using NpgsqlCommand command = ParkedIdentityQueries.BuildPage(Schema, query, "t'enant", 1);

        command.CommandText.Should().Contain("where p.projection_name = @projection").And.Contain("and p.shard_key = @shard")
            .And.Contain("order by p.parked_at desc, p.identity").And.Contain("limit @limit offset @offset")
            .And.Contain("pg_catalog.left(p.exception_message, @text_length)").And.Contain("pg_catalog.left(p.last_attempt_error, @text_length)");
        command.CommandText.Should().NotContain("drop table").And.NotContain("A\"ll").And.NotContain("t'enant");
        command.Parameters["projection"].Value.Should().Be("Daily'; drop table x;--");
        command.Parameters["shard"].Value.Should().Be("A\"ll");
        command.Parameters["tenant"].Value.Should().Be("t'enant");
        command.Parameters["text_length"].Value.Should().Be(4_000);
        command.Parameters["offset"].Value.Should().Be(100);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(-5, 2)]
    [InlineData(1, 2)]
    [InlineData(50, 51)]
    [InlineData(200, 201)]
    [InlineData(5_000, 201)]
    public void The_page_size_is_clamped_and_one_row_more_is_asked_for(int asked, int limit)
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildPage(Schema, new ParkedIdentityQuery { ProjectionName = "p", PageSize = asked }, null, 1);

        command.Parameters["limit"].Value.Should().Be(limit);
    }

    [Fact]
    public void A_negative_offset_is_zero_and_a_blank_shard_is_every_shard()
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildPage(Schema, new ParkedIdentityQuery { ProjectionName = "p", ShardKey = "", Offset = -3 }, null, 1);

        command.Parameters["offset"].Value.Should().Be(0);
        command.CommandText.Should().NotContain("shard_key =");
    }

    [Fact]
    public void A_schema_that_is_not_an_identifier_is_refused_before_any_statement_is_built()
    {
        Action counts = () => ParkedIdentityQueries.BuildCounts("a\"b; drop", null, Current);

        counts.Should().Throw<ArgumentException>("identifiers go through SqlIdentifier, which refuses a quote rather than escaping it");
    }

    [Fact]
    public void The_command_timeout_is_rounded_up_and_never_zero()
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildCounts(Schema, null, Current, TimeSpan.FromMilliseconds(100));

        command.CommandTimeout.Should().Be(1);
    }

    [Fact]
    public void The_health_statement_counts_every_tenant_with_a_bounded_read()
    {
        DataStudio.Postgres.Internal.Sql.HealthQuery query = HealthDaemonQueries.ParkedByProjection(Schema, Current);

        query.Sql.Should().Contain("from \"studio_events\".\"mt_parked_identities\" p").And.Contain("pg_catalog.count(*)").And.Contain("pg_catalog.min(p.parked_at)")
            .And.Contain("group by 1").And.Contain("limit " + HealthDaemonQueries.MaxShardRows);
        query.Sql.Should().NotContain("tenant", "the sweep is the database's, as D06's is");
        query.Sql.Should().Contain("join rows from (pg_catalog.unnest(@names), pg_catalog.unnest(@versions))").And.Contain("v.vers = p.projection_version", "an older version's leftover rows are not counted");
        query.Parameters.Select(static x => x.ParameterName).Should().BeEquivalentTo("names", "versions");
    }

    [Fact]
    public void The_list_reads_one_projections_current_version_only()
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildPage(Schema, new ParkedIdentityQuery { ProjectionName = "Orders" }, null, 3);

        command.CommandText.Should().Contain("where p.projection_name = @projection and p.projection_version = @version");
        command.Parameters["version"].Value.Should().Be(3);
        command.Parameters["projection"].Value.Should().Be("Orders");
    }

    [Fact]
    public void The_count_of_the_list_carries_the_same_filters_and_no_page()
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildListCount(Schema, new ParkedIdentityQuery { ProjectionName = "Orders", ShardKey = "All", Offset = 400 }, "acme", 3);

        command.CommandText.Should().StartWith("select pg_catalog.count(*)")
            .And.Contain("p.projection_version = @version").And.Contain("and p.shard_key = @shard").And.Contain("and p.tenant_id = @tenant")
            .And.NotContain("limit").And.NotContain("offset");
        command.Parameters["shard"].Value.Should().Be("All");
        command.Parameters["tenant"].Value.Should().Be("acme");
        command.Parameters["version"].Value.Should().Be(3);
    }

    [Fact]
    public void No_registered_projection_is_two_empty_arrays_and_so_no_rows()
    {
        using NpgsqlCommand command = ParkedIdentityQueries.BuildCounts(Schema, null, []);

        ((string[]) command.Parameters["names"].Value!).Should().BeEmpty();
        ((int[]) command.Parameters["versions"].Value!).Should().BeEmpty();
    }
}
