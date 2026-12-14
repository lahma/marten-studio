using DataStudio.Marten.Internal.Sql;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// 1.2-SCOPE-2 OPEN-5: tenant discovery's last tier is built in <c>Internal/Sql</c> - moved out of <c>TenantDiscovery</c> with the
/// statement unchanged - and nothing in the statement but quoted names and the one constant limit.
/// </summary>
public class TenantIdQueriesTests
{
    [Fact]
    public void The_statement_is_the_one_tier_three_always_ran()
    {
        string sql = TenantIdQueries.DistinctTenantIds([("app_events", "mt_streams"), ("app", "mt_doc_note")], 200);

        sql.Should().Be(
            "select tenant_id from ("
            + "(select distinct tenant_id from \"app_events\".\"mt_streams\" order by tenant_id limit 201)"
            + " union "
            + "(select distinct tenant_id from \"app\".\"mt_doc_note\" order by tenant_id limit 201)"
            + ") as tenants where tenant_id is not null order by tenant_id limit 201");
    }

    [Fact]
    public void A_name_is_quoted_and_a_name_that_cannot_be_is_refused_rather_than_spliced()
    {
        TenantIdQueries.DistinctTenantIds([("app", "c;drop")], 5).Should().Contain("\"app\".\"c;drop\"").And.Contain("limit 6");

        Action hostile = () => TenantIdQueries.DistinctTenantIds([("a\"b", "c")], 5);
        hostile.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void No_table_is_refused_rather_than_an_empty_union()
    {
        Action none = () => TenantIdQueries.DistinctTenantIds([], 200);

        none.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void The_existing_tables_are_one_catalog_read_over_pairs_unnested_side_by_side()
    {
        ExistingTablesQuery query = TenantIdQueries.ExistingTables([("app_events", "mt_streams"), ("app", "mt_doc_note")]);

        query.Sql.Should().Be(
            "select n.nspname, c.relname\n"
            + "from pg_catalog.pg_class c\n"
            + "join pg_catalog.pg_namespace n on n.oid = c.relnamespace\n"
            + "join rows from (pg_catalog.unnest(@schemas), pg_catalog.unnest(@tables)) as t(schema_name, table_name) on t.schema_name = n.nspname and t.table_name = c.relname\n"
            + "where c.relkind in ('r', 'p')");
        query.Schemas.Should().Equal("app_events", "app");
        query.Tables.Should().Equal("mt_streams", "mt_doc_note");
        TenantIdQueries.SchemasParameter.Should().Be("schemas");
        TenantIdQueries.TablesParameter.Should().Be("tables");
    }

    [Fact]
    public void The_existing_tables_statement_is_the_same_whatever_the_names_and_never_holds_one()
    {
        ExistingTablesQuery query = TenantIdQueries.ExistingTables([("a\"b", "c';drop table x;--")]);

        query.Sql.Should().NotContain("drop").And.NotContain("a\"b").And.NotContain("to_regclass", "to_regclass raises 42501 for a schema the role has no USAGE on");
        query.Schemas.Should().Equal("a\"b");
        query.Tables.Should().Equal("c';drop table x;--");
        query.Sql.Should().Be(TenantIdQueries.ExistingTables([("x", "y")]).Sql);
    }

    [Fact]
    public void No_candidate_is_refused_rather_than_asked_about_nothing()
    {
        Action none = () => TenantIdQueries.ExistingTables([]);

        none.Should().Throw<ArgumentOutOfRangeException>();
    }
}
