using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Query;

using Npgsql;

namespace DataStudio.Marten.Tests.Sql;

/// <summary>
/// REVIEW-PL-7 F1: a descending sort is written in the order an index can serve (<c>desc</c>, NULLs first) where the column allows it, and its verdict
/// says when no index serves the order the statement asks for.
/// </summary>
public class DocumentDescendingSortTests
{
    private const string LastModifiedIndex =
        "CREATE INDEX idx_lm ON studio_sql.mt_doc_sqltestcustomer USING btree (mt_last_modified)";

    /// <summary>The fully featured table, with the catalog's word on three columns: <c>tenant_id</c>, <c>mt_version</c> and <c>email</c> are <c>NOT NULL</c>.</summary>
    private static DocumentTableInfo Catalogued()
    {
        DocumentTableInfo table = SqlTestTables.FullyFeatured();

        return table.WithPhysicalColumns(new TableColumns(table.Schema, table.Table,
        [
            new PostgresColumn("id", "uuid", "uuid", false),
            new PostgresColumn("data", "jsonb", "jsonb", false),
            new PostgresColumn("tenant_id", "character varying", "varchar", false),
            new PostgresColumn("mt_version", "uuid", "uuid", false),
            new PostgresColumn("mt_last_modified", "timestamp with time zone", "timestamptz", true),
            new PostgresColumn("mt_created_at", "timestamp with time zone", "timestamptz", true),
            new PostgresColumn("mt_deleted", "boolean", "bool", true),
            new PostgresColumn("mt_deleted_at", "timestamp with time zone", "timestamptz", true),
            new PostgresColumn("mt_dotnet_type", "character varying", "varchar", true),
            new PostgresColumn("email", "character varying", "varchar", false),
            new PostgresColumn("order_count", "integer", "int4", true),
        ]));
    }

    [Fact]
    public void WithPhysicalColumns_reads_NOT_NULL_from_the_catalog_for_exactly_the_columns_it_says()
    {
        DocumentTableInfo table = Catalogued();

        table.MetadataColumns.Where(static x => x.NotNull).Select(static x => x.ColumnName).Should().BeEquivalentTo(["tenant_id", "mt_version"]);
        table.DuplicatedColumns.Where(static x => x.NotNull).Select(static x => x.ColumnName).Should().BeEquivalentTo(["email"]);
        table.DuplicatedColumns.Single(static x => x.ColumnName == "order_count").NotNull.Should().BeFalse();
    }

    [Fact]
    public void The_mapping_alone_decides_nothing()
    {
        DocumentTableInfo table = SqlTestTables.FullyFeatured();

        table.MetadataColumns.Should().OnlyContain(static x => !x.NotNull);
        table.DuplicatedColumns.Should().OnlyContain(static x => !x.NotNull);
    }

    [Fact]
    public void An_ascending_sort_never_puts_NULLs_first()
    {
        DocumentTableInfo table = Catalogued();

        foreach (DocumentColumn sort in new DocumentColumn[]
                 {
                     new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified),
                     new DocumentColumn.Metadata(DocumentMetadataColumn.TenantId),
                     new DocumentColumn.Duplicated("email"),
                     DocumentColumn.ById,
                 })
        {
            DocumentQueryBuilder.SortsNullsFirst(table, sort, SortDirection.Ascending).Should().BeFalse();
        }
    }

    [Fact]
    public void A_descending_sort_puts_NULLs_first_only_where_the_column_allows_it()
    {
        DocumentTableInfo table = Catalogued();
        DocumentTableInfo uncatalogued = SqlTestTables.FullyFeatured();

        bool First(DocumentTableInfo t, DocumentColumn sort) => DocumentQueryBuilder.SortsNullsFirst(t, sort, SortDirection.Descending);

        First(table, new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified)).Should().BeTrue("Marten fills it on every write");
        First(table, new DocumentColumn.Metadata(DocumentMetadataColumn.CreatedAt)).Should().BeTrue();
        First(table, new DocumentColumn.Metadata(DocumentMetadataColumn.TenantId)).Should().BeTrue("NOT NULL");
        First(table, new DocumentColumn.Metadata(DocumentMetadataColumn.Version)).Should().BeTrue("NOT NULL");
        First(uncatalogued, new DocumentColumn.Metadata(DocumentMetadataColumn.TenantId)).Should().BeFalse("the mapping alone does not decide it");
        First(uncatalogued, new DocumentColumn.Metadata(DocumentMetadataColumn.Version)).Should().BeFalse();
        First(table, new DocumentColumn.Metadata(DocumentMetadataColumn.SoftDeletedAt)).Should().BeFalse();
        First(table, new DocumentColumn.Metadata(DocumentMetadataColumn.DotNetType)).Should().BeFalse();
        First(table, new DocumentColumn.Duplicated("email")).Should().BeTrue("declared notNull");
        First(table, new DocumentColumn.Duplicated("order_count")).Should().BeFalse("nullable");
        First(table, DocumentColumn.ById).Should().BeFalse();
        First(table, new DocumentColumn.JsonPath(["Name"])).Should().BeFalse();
    }

    [Fact]
    public void The_order_by_follows_the_order_an_index_can_serve()
    {
        DocumentTableInfo table = Catalogued();

        string Sql(DocumentColumn sort, SortDirection direction)
        {
            using NpgsqlCommand command = DocumentQueryBuilder.BuildList(table, new DocumentListQuery { Sort = sort, Direction = direction });
            return command.CommandText;
        }

        Sql(new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified), SortDirection.Descending).Should().Contain("order by d.\"mt_last_modified\" desc, d.\"id\"\n");
        Sql(new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified), SortDirection.Ascending).Should().Contain("order by d.\"mt_last_modified\" nulls last, d.\"id\"\n");
        Sql(new DocumentColumn.Duplicated("email"), SortDirection.Descending).Should().Contain("order by d.\"email\" desc, d.\"id\"\n");
        Sql(new DocumentColumn.Duplicated("order_count"), SortDirection.Descending).Should().Contain("order by d.\"order_count\" desc nulls last, d.\"id\"\n");
        Sql(new DocumentColumn.JsonPath(["Name"]), SortDirection.Descending).Should().Contain("desc nulls last, d.\"id\"\n");
    }

    [Fact]
    public void The_keyset_walks_the_NULL_group_first_then_the_values_descending()
    {
        DocumentTableInfo table = Catalogued();
        var lastModified = new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified);

        using NpgsqlCommand value = DocumentQueryBuilder.BuildList(table, new DocumentListQuery
        {
            Sort = lastModified,
            Direction = SortDirection.Descending,
            Cursor = new DocumentKeysetCursor("2026-01-01T10:00:00Z", Guid.NewGuid().ToString("D")),
        });

        value.CommandText.Should().Contain(
            "and (d.\"mt_last_modified\" < @k or (d.\"mt_last_modified\" = @k and d.\"id\" > @i))\n");
        value.CommandText.Should().NotContain("is null");

        using NpgsqlCommand none = DocumentQueryBuilder.BuildList(table, new DocumentListQuery
        {
            Sort = lastModified,
            Direction = SortDirection.Descending,
            Cursor = new DocumentKeysetCursor(null, Guid.NewGuid().ToString("D")),
        });

        none.CommandText.Should().Contain(
            "and ((d.\"mt_last_modified\" is null and d.\"id\" > @i) or d.\"mt_last_modified\" is not null)\n");
        none.Parameters.Contains("k").Should().BeFalse();
    }

    [Fact]
    public void Every_other_keyset_is_what_it_was()
    {
        DocumentTableInfo table = Catalogued();
        var number = new DocumentColumn.Duplicated("order_count");

        using NpgsqlCommand descending = DocumentQueryBuilder.BuildList(table, new DocumentListQuery
        {
            Sort = number,
            Direction = SortDirection.Descending,
            Cursor = new DocumentKeysetCursor("5", Guid.NewGuid().ToString("D")),
        });

        descending.CommandText.Should().Contain(
            "and (d.\"order_count\" < @k or d.\"order_count\" is null or (d.\"order_count\" = @k and d.\"id\" > @i))\n");

        using NpgsqlCommand ascending = DocumentQueryBuilder.BuildList(table, new DocumentListQuery
        {
            Sort = new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified),
            Cursor = new DocumentKeysetCursor(null, Guid.NewGuid().ToString("D")),
        });

        ascending.CommandText.Should().Contain("and (d.\"mt_last_modified\" is null and d.\"id\" > @i)\n");
    }

    [Fact]
    public void No_statement_holds_a_backslash()
    {
        DocumentTableInfo table = Catalogued();

        foreach (SortDirection direction in new[] { SortDirection.Ascending, SortDirection.Descending })
        {
            foreach (DocumentColumn sort in new DocumentColumn[] { new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified), new DocumentColumn.Duplicated("email"), new DocumentColumn.Duplicated("order_count") })
            {
                using NpgsqlCommand command = DocumentQueryBuilder.BuildList(table, new DocumentListQuery
                {
                    Sort = sort,
                    Direction = direction,
                    Cursor = new DocumentKeysetCursor(null, Guid.NewGuid().ToString("D")),
                });

                command.CommandText.Should().NotContain("\\");
            }
        }
    }

    // ------------------------------------------------------------------------------------------------
    // The verdict
    // ------------------------------------------------------------------------------------------------

    private static IndexVerdict Verdict(DocumentColumn sort, SortDirection direction, bool tenant, params string[] definitions) =>
        IndexAdvisor.EvaluateSort(
            Catalogued(),
            [.. definitions.Select(static (x, i) => new PostgresIndex("index_" + i, x))],
            sort,
            testsTenantId: tenant,
            direction: direction);

    private static string Wanted(string index, string column, string order) =>
        "The index " + index + " leads with " + column + " but cannot give this order (" + order + "), so Postgres reads and sorts the whole collection.";

    [Fact]
    public void A_default_index_on_last_modified_serves_both_directions()
    {
        var sort = new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified);

        Verdict(sort, SortDirection.Ascending, false, LastModifiedIndex).Level.ToString().Should().Be("Green");
        Verdict(sort, SortDirection.Descending, false, LastModifiedIndex).Level.ToString().Should().Be("Green");
    }

    [Fact]
    public void A_descending_sort_by_a_nullable_column_is_amber_when_only_the_ascending_order_is_indexed()
    {
        var sort = new DocumentColumn.Duplicated("order_count");
        IndexVerdict verdict = Verdict(sort, SortDirection.Descending, false, "CREATE INDEX idx_n ON studio_sql.mt_doc_sqltestcustomer USING btree (order_count)");

        verdict.Level.ToString().Should().Be("Amber");
        verdict.Reason.Should().Be(Wanted("index_0", "order_count", "descending, with NULLs last"));
        verdict.Suggestion.Should().BeNull();
    }

    [Fact]
    public void An_index_declared_in_the_order_the_statement_asks_for_is_green_and_the_other_direction_is_not()
    {
        var sort = new DocumentColumn.Duplicated("order_count");
        const string Index = "CREATE INDEX idx_n ON studio_sql.mt_doc_sqltestcustomer USING btree (order_count DESC NULLS LAST)";

        Verdict(sort, SortDirection.Descending, false, Index).Level.ToString().Should().Be("Green");

        IndexVerdict ascending = Verdict(sort, SortDirection.Ascending, false, Index);

        ascending.Level.ToString().Should().Be("Amber");
        ascending.Reason.Should().Be(Wanted("index_0", "order_count", "ascending, with NULLs last"));
    }

    [Fact]
    public void An_index_that_is_not_a_btree_serves_no_order()
    {
        IndexVerdict verdict = Verdict(
            new DocumentColumn.Duplicated("order_count"),
            SortDirection.Ascending,
            false,
            "CREATE INDEX idx_h ON studio_sql.mt_doc_sqltestcustomer USING hash (order_count)");

        verdict.Level.ToString().Should().Be("Amber");
        verdict.Reason.Should().Be(Wanted("index_0", "order_count", "ascending, with NULLs last"));
    }

    [Fact]
    public void Another_index_that_serves_the_order_wins_over_a_misordered_one()
    {
        IndexVerdict verdict = Verdict(
            new DocumentColumn.Duplicated("order_count"),
            SortDirection.Descending,
            false,
            "CREATE INDEX a ON studio_sql.mt_doc_sqltestcustomer USING btree (order_count)",
            "CREATE INDEX b ON studio_sql.mt_doc_sqltestcustomer USING btree (order_count DESC NULLS LAST)");

        verdict.Level.ToString().Should().Be("Green");
    }

    [Fact]
    public void Sorting_by_last_modified_with_no_index_is_still_red_and_suggests_IndexLastModified()
    {
        IndexVerdict verdict = Verdict(new DocumentColumn.Metadata(DocumentMetadataColumn.LastModified), SortDirection.Descending, false);

        verdict.Level.ToString().Should().Be("Red");
        verdict.Suggestion.Should().Be("options.Schema.For<SqlTestCustomer>().IndexLastModified();");
    }

    [Fact]
    public void A_NOT_NULL_column_behind_tenant_id_is_green_descending_where_the_statement_tests_the_tenant()
    {
        IndexVerdict verdict = Verdict(
            new DocumentColumn.Duplicated("email"),
            SortDirection.Descending,
            true,
            "CREATE INDEX idx_e ON studio_sql.mt_doc_sqltestcustomer USING btree (tenant_id, email DESC)");

        verdict.Level.ToString().Should().Be("Green");

        Verdict(
                new DocumentColumn.Duplicated("email"),
                SortDirection.Descending,
                true,
                "CREATE INDEX idx_e ON studio_sql.mt_doc_sqltestcustomer USING btree (tenant_id, email)")
            .Level.ToString().Should().Be("Green", "an ascending NULLS LAST index read backwards is DESC NULLS FIRST, the order a NOT NULL column is written in");
    }

    [Fact]
    public void An_unordered_filter_verdict_is_what_it_was()
    {
        IndexAdvisor.Evaluate(
                SqlTestTables.FullyFeatured(),
                [new PostgresIndex("index_0", "CREATE INDEX i ON studio_sql.mt_doc_sqltestcustomer USING btree (email DESC)")],
                SearchGrammar.Parse("email = bob@example.com").Predicates)
            .Predicates.Single().Verdict.Level.ToString().Should().Be("Green");
    }
}
