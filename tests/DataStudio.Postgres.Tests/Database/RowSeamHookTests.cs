using System.Globalization;

using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Postgres;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// The database kit's hooks for an engine that neither Postgres nor SQLite uses: a locator walk written otherwise than as an order, values bound by the column's type, a
/// locator that only walks and one that names no row. Under a dialect of no engine's, and with the defaults beside each, which are what the two modules send.
/// </summary>
public class RowSeamHookTests
{
    private static readonly CatalogRelation Table = new(1, "s", "t", DatabaseObjectKind.Table, null, 0, false, true, false, true, 0, null, null, true);

    private static readonly DatabaseColumnInfo[] Columns = [Column("a", 1), Column("b", 2)];

    [Fact]
    public void An_unsorted_forward_locator_walk_is_written_by_the_dialect()
    {
        var own = new RowSqlBuilder<string>(new TypedDialect());
        var cursor = new TableRowCursor(null, false, null, ["7"], IsLocator: true);

        own.BuildList(Walk(cursor)).Sql.Should().Be("select t.loc\nfrom \"s\".\"t\" as t\nwhere t.loc > @c\nwalk\npage @limit");
    }

    [Fact]
    public void A_sorted_or_descending_page_read_by_the_locator_keeps_its_order()
    {
        var own = new RowSqlBuilder<string>(new TypedDialect());

        own.BuildList(Walk(null, sort: "a")).Sql.Should().Contain("order by t.\"a\" asc nulls last, t.loc\n").And.NotContain("walk");
        own.BuildList(Walk(null, descending: true)).Sql.Should().Contain("order by t.loc desc\n").And.NotContain("walk");
        own.BuildList(Walk(null) with { Paging = TableRowPagingMode.Offset }).Sql.Should().Contain("order by t.loc\n").And.NotContain("walk");
    }

    [Fact]
    public void A_cursor_a_filter_and_a_reference_check_bind_each_value_by_its_column()
    {
        var own = new RowSqlBuilder<string>(new TypedDialect());

        RowSqlStatement<string> list = own.BuildList(new TableRowListSpec
        {
            Schema = "s",
            Name = "t",
            Columns = [],
            Paging = TableRowPagingMode.Key,
            KeyColumns = ["a"],
            SortColumn = "b",
            Cursor = new TableRowCursor("b", false, "2", ["1"]),
            PageSize = 5,
            Filter = [new RowFilterTerm("b", RowFilterOperator.Equal, "3", 0, 0)],
        });

        list.Parameters.Where(static x => x.Kind == RowSqlParameterKind.Key).Select(static x => (x.Name, (string) x.Value))
            .Should().BeEquivalentTo([("f1", "filter t.b=3"), ("s", "key t.b=2"), ("k1", "key t.a=1")]);

        own.BuildRow("s", "t", [], ["a"], ["1"], null, TableRowCaps.Detail).Parameters.Select(static x => (string) x.Value).Should().Equal("key t.a=1");
        own.BuildExists("s", "parent", ["id"], ["4"]).Parameters.Select(static x => (string) x.Value).Should().Equal("key parent.id=4");
        own.BuildInboundCount("s", "child", ["parent_id"], ["4"], 10).Parameters[0].Value.Should().Be("key child.parent_id=4");
    }

    [Theory]
    [InlineData(false, null, false, true, true)]
    [InlineData(false, "a", false, true, false)]
    [InlineData(false, null, true, true, false)]
    [InlineData(true, null, false, true, false)]
    [InlineData(false, null, false, false, false)]
    public void A_locator_that_only_walks_is_read_by_the_unsorted_forward_walk_and_by_no_other_page(
        bool byOffset,
        string? sort,
        bool descending,
        bool walks,
        bool readByLocator)
    {
        TableRowPlan plan = TableRowService.Plan(
            Table,
            Columns,
            null,
            byOffset ? TableRowPagingPreference.Offset : TableRowPagingPreference.Keyset,
            sort,
            descending,
            new RowWalkCapabilities(walks, "no walk", LocatorWalksOnly: true),
            PostgresEngine.ForRole(),
            PostgresText.Instance);

        plan.Mode.Should().Be(readByLocator ? TableRowPagingMode.Locator : TableRowPagingMode.Offset);
        plan.SelectLocator.Should().Be(readByLocator);
        plan.TieBreakColumns.Should().Equal(readByLocator ? [] : ["a", "b"]);
    }

    [Fact]
    public void A_locator_that_may_be_ordered_by_is_read_on_every_page_of_a_table_with_no_key()
    {
        TableRowPlan plan = TableRowService.Plan(
            Table, Columns, null, TableRowPagingPreference.Keyset, "a", false, new RowWalkCapabilities(true), PostgresEngine.ForRole(), PostgresText.Instance);

        plan.SelectLocator.Should().BeTrue();
        plan.TieBreakColumns.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void A_locator_that_names_no_row_reads_no_cell(bool namesRows, bool matches)
    {
        var locator = new RowLocator("loc", Stable: false, null, NamesRows: namesRows);
        Dictionary<string, string> key = new(StringComparer.Ordinal) { ["loc"] = "7" };

        TableRowService.MatchedKey? matched = TableRowService.KeyOf(null, locator, key, allowLocator: true, static _ => true);

        (matched is not null).Should().Be(matches);
    }

    private static DatabaseColumnInfo Column(string name, int position) =>
        new(name, position, "integer", true, null, DatabaseIdentityKind.None, false, true, null, true);

    private static TableRowListSpec Walk(TableRowCursor? cursor, string? sort = null, bool descending = false) => new()
    {
        Schema = "s",
        Name = "t",
        Columns = [],
        Paging = TableRowPagingMode.Locator,
        SelectLocator = true,
        SortColumn = sort,
        Descending = descending,
        Cursor = cursor,
        PageSize = 5,
    };

    /// <summary>An engine of no one's that binds by the column, written here as the column a value was bound for, and walks by its locator in words of its own.</summary>
    private sealed class TypedDialect : RowSqlDialect<string>
    {
        public override string LocatorName => "locator";

        public override string LocatorExpression => Alias + ".loc";

        public override string LocatorSelect => Alias + ".loc";

        public override bool OpensRowsByLocator => false;

        public override string UnsortedLocatorWalk => "walk\n";

        public override string OneRowEnd => "one";

        public override string Quote(string name) => "\"" + name + "\"";

        public override string KeyText(string expression) => expression;

        public override string Cell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, TableRowCaps caps) => column.Name;

        public override string WholeCell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, int cap) => column.Name;

        public override object BindKey(string value) => value;

        public override object BindKey(RowSqlRelation relation, string column, string value) => "key " + relation.Name + "." + column + "=" + value;

        public override object BindFilter(string value, bool quoted) => value;

        public override object BindFilter(RowSqlRelation relation, string column, string value, bool quoted) =>
            string.Create(CultureInfo.InvariantCulture, $"filter {relation.Name}.{column}={value}");

        public override string Contains(string column, string parameter) => "holds(" + column + ", " + parameter + ")";

        public override string PageEnd(RowSqlParameters parameters, long rows, int? offset) => "page " + parameters.Add("limit", RowSqlParameterKind.BigCount, rows);

        public override string BoundedEnd(string parameter) => "page " + parameter;
    }
}
