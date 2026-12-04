using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// The fold of <c>dbstat</c>'s b-trees into tables: a pure function of what the database said, so it is tested without a library that has the <c>dbstat</c> table (the bundled one has not),
/// and the branch where it does is covered by these tests alone.
/// </summary>
public class SqliteTableSizesTests
{
    private static SqliteTableSizeFacts Facts(
        SqliteBTreeSize[] btrees,
        SqliteSchemaObject[] objects,
        Dictionary<string, string>? kinds = null) =>
        new(btrees, objects, kinds ?? new Dictionary<string, string>());

    [Fact]
    public void An_index_is_folded_into_the_table_its_tbl_name_names_and_the_largest_table_is_first()
    {
        IReadOnlyList<SqliteTableSize> tables = SqliteTableSizes.Fold(Facts(
            [
                new("small", 4096), new("big", 40960), new("ix_big_a", 8192), new("ix_big_b", 4096), new("ix_small", 4096),
            ],
            [
                new("table", "small", "small"), new("table", "big", "big"),
                new("index", "ix_big_a", "big"), new("index", "ix_big_b", "big"), new("index", "ix_small", "small"),
            ]));

        tables.Select(static x => (x.Name, x.OwnBytes, x.IndexBytes, x.Indexes, x.TotalBytes)).Should().Equal(
            ("big", 40960L, 12288L, 2, 53248L),
            ("small", 4096L, 4096L, 1, 8192L));
    }

    [Fact]
    public void A_table_dbstat_did_not_measure_is_still_named_with_no_bytes()
    {
        IReadOnlyList<SqliteTableSize> tables = SqliteTableSizes.Fold(Facts(
            [new("t", 8192)],
            [new("table", "t", "t"), new("table", "product_search", "product_search")],
            new Dictionary<string, string> { ["product_search"] = "virtual" }));

        tables.Should().HaveCount(2);
        SqliteTableSize virtualTable = tables.Single(static x => x.Name == "product_search");
        virtualTable.TotalBytes.Should().Be(0);
        virtualTable.IsVirtual.Should().BeTrue();
    }

    [Fact]
    public void Sqlites_own_tables_and_shadow_tables_are_named_and_flagged()
    {
        IReadOnlyList<SqliteTableSize> tables = SqliteTableSizes.Fold(Facts(
            [new("sqlite_master", 4096), new("sqlite_sequence", 4096), new("product_search_data", 12288), new("t", 4096)],
            [
                new("table", "sqlite_sequence", "sqlite_sequence"), new("table", "product_search_data", "product_search_data"), new("table", "t", "t"),
            ],
            new Dictionary<string, string> { ["product_search_data"] = "shadow", ["t"] = "table", ["sqlite_sequence"] = "table" }));

        tables.Select(static x => (x.Name, x.IsSqliteOwn, x.IsShadow)).Should().BeEquivalentTo(
        [
            ("product_search_data", false, true),
            ("sqlite_master", true, false),
            ("sqlite_sequence", true, false),
            ("t", false, false),
        ]);
        tables.Single(static x => x.Name == "sqlite_master").OwnBytes.Should().Be(4096, "the schema's own b-tree is listed as dbstat names it, and is SQLite's");
    }

    [Fact]
    public void A_btree_no_object_names_is_listed_under_the_name_dbstat_gives_it_so_no_byte_goes_unaccounted()
    {
        IReadOnlyList<SqliteTableSize> tables = SqliteTableSizes.Fold(Facts([new("mystery", 4096), new("t", 4096)], [new("table", "t", "t")]));

        tables.Sum(static x => x.TotalBytes).Should().Be(8192);
        tables.Should().Contain(static x => x.Name == "mystery" && x.OwnBytes == 4096);
    }

    [Fact]
    public void Names_are_compared_the_way_sqlite_compares_them()
    {
        IReadOnlyList<SqliteTableSize> tables = SqliteTableSizes.Fold(Facts(
            [new("Orders", 4096), new("IX_ORDERS", 4096)],
            [new("table", "orders", "orders"), new("index", "ix_orders", "ORDERS")]));

        SqliteTableSize orders = tables.Should().ContainSingle().Which;
        (orders.OwnBytes, orders.IndexBytes).Should().Be((4096L, 4096L));
    }

    [Fact]
    public void Ties_are_ordered_by_name()
    {
        IReadOnlyList<SqliteTableSize> tables = SqliteTableSizes.Fold(Facts(
            [new("b", 4096), new("a", 4096)],
            [new("table", "b", "b"), new("table", "a", "a")]));

        tables.Select(static x => x.Name).Should().Equal("a", "b");
    }

    [Fact]
    public void An_empty_database_folds_to_nothing()
    {
        SqliteTableSizes.Fold(Facts([], [])).Should().BeEmpty();
    }
}
