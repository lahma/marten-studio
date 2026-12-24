using DataStudio.Database.Internal.Sql;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Postgres;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// What a row source says of walking one relation, as data: the orders a cursor holds no place in, the orders an index serves, a table read in the order its rows are stored,
/// a column a <c>~</c> cannot search, and the row's cells handed to the text a person copies. Where a source says none of it, the kit does what it did.
/// </summary>
public class RowWalkDataTests
{
    private const string Unserved = "every row is read and sorted";

    private static readonly CatalogRelation Table = new(1, "s", "t", DatabaseObjectKind.Table, null, 0, false, true, false, true, 0, null, null, true);

    private static readonly CatalogRelation View = Table with { Kind = DatabaseObjectKind.View };

    private static readonly DatabaseColumnInfo[] Columns = [Column("a", 1), Column("b", 2)];

    private static readonly DatabaseRowKey Key = new(DatabaseRowKeySource.PrimaryKey, "pk", ["a"]);

    // ---------------------------------------------------------------------------------------------------------------
    // Orders a cursor holds no place in.

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("a", false)]
    public void A_key_order_a_cursor_holds_no_place_in_pages_by_offset_and_says_why(string? sort, bool descending)
    {
        TableRowPlan plan = Plan(Table, Key, sort, descending, new RowWalkCapabilities(false) { UnplacedKeyOrder = "the key holds no place" });

        plan.Mode.Should().Be(TableRowPagingMode.Offset);
        plan.KeyColumns.Should().Equal("a");
        plan.Note.Should().Be("the key holds no place");
        plan.StoredOrder.Should().BeFalse();
        plan.KeysetUnavailable.Should().BeTrue("there is no walk to switch to");
        plan.Describe(0).KeysetUnavailable.Should().BeTrue();
    }

    [Fact]
    public void A_sort_a_cursor_holds_no_place_in_pages_by_offset_and_every_other_sort_keeps_its_cursor()
    {
        var walk = new RowWalkCapabilities(false) { UnplacedSorts = new Dictionary<string, string> { ["b"] = "b holds no place" } };

        TableRowPlan sorted = Plan(Table, Key, "b", false, walk);

        sorted.Mode.Should().Be(TableRowPagingMode.Offset);
        sorted.SortColumn.Should().Be("b");
        sorted.Note.Should().Be("b holds no place");
        sorted.KeysetUnavailable.Should().BeTrue();
        Plan(Table, Key, null, false, walk).KeysetUnavailable.Should().BeFalse();
        Plan(Table, Key, null, false, walk).Mode.Should().Be(TableRowPagingMode.Key);
        Plan(Table, Key, "a", true, walk).Mode.Should().Be(TableRowPagingMode.Key);
    }

    [Fact]
    public void A_visitor_who_asked_for_offset_pages_is_told_no_reason()
    {
        TableRowPlan plan = TableRowService.Plan(
            Table, Columns, Key, TableRowPagingPreference.Offset, "b", false,
            new RowWalkCapabilities(false) { UnplacedSorts = new Dictionary<string, string> { ["b"] = "b holds no place" } }, PostgresEngine.ForRole(), PostgresText.Instance);

        plan.Mode.Should().Be(TableRowPagingMode.Offset);
        plan.Note.Should().BeNull();
        plan.KeysetUnavailable.Should().BeFalse("offset pages are the visitor's own choice here, and the switch is how they leave them");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // A table with no key, read in the order its rows are stored.

    [Fact]
    public void A_table_with_no_key_is_read_in_stored_order_where_the_source_says_so()
    {
        TableRowPlan plan = Plan(Table, null, null, false, new RowWalkCapabilities(false, "no walk", LocatorWalksOnly: true) { UnkeyedInStoredOrder = true });

        plan.Mode.Should().Be(TableRowPagingMode.Offset);
        plan.StoredOrder.Should().BeTrue();
        plan.TieBreakColumns.Should().BeEmpty();
        plan.Note.Should().Be("no walk", "stored order is an order: nothing says a page may repeat rows");
    }

    [Theory]
    [InlineData("a", false, false)]
    [InlineData(null, true, false)]
    [InlineData(null, false, true)]
    public void A_sorted_or_descending_page_and_a_view_keep_the_order_of_their_columns(string? sort, bool descending, bool view)
    {
        TableRowPlan plan = Plan(view ? View : Table, null, sort, descending, new RowWalkCapabilities(false, "no walk", LocatorWalksOnly: true) { UnkeyedInStoredOrder = true });

        plan.StoredOrder.Should().BeFalse();
        plan.TieBreakColumns.Should().Equal("a", "b");
    }

    [Theory]
    [InlineData(true, false, "walk\n")]
    [InlineData(true, true, "filtered walk\n")]
    [InlineData(false, false, "walk\n")]
    [InlineData(false, true, "filtered walk\n")]
    public void A_stored_order_is_written_by_the_dialect_with_a_filter_and_without(bool byOffset, bool filtered, string walk)
    {
        TableRowPagingMode mode = byOffset ? TableRowPagingMode.Offset : TableRowPagingMode.Locator;
        var own = new RowSqlBuilder<string>(new StoredDialect());

        string sql = own.BuildList(new TableRowListSpec
        {
            Schema = "s",
            Name = "t",
            Columns = [],
            Paging = mode,
            SelectLocator = mode == TableRowPagingMode.Locator,
            StoredOrder = mode == TableRowPagingMode.Offset,
            Filter = filtered ? [new RowFilterTerm("a", RowFilterOperator.Equal, "1", 0, 0)] : [],
            PageSize = 5,
        }).Sql;

        sql.Should().EndWith(walk + "page @limit").And.NotContain("order by");
    }

    [Fact]
    public void A_dialect_that_says_nothing_of_a_filtered_walk_writes_its_walk()
    {
        var own = new RowSqlBuilder<string>(new PlainDialect());

        own.BuildList(new TableRowListSpec
        {
            Schema = "s",
            Name = "t",
            Columns = [],
            Paging = TableRowPagingMode.Locator,
            SelectLocator = true,
            Filter = [new RowFilterTerm("a", RowFilterOperator.Equal, "1", 0, 0)],
            PageSize = 5,
        }).Sql.Should().EndWith("order by t.loc\npage @limit");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // What the verdict says of an order.

    [Theory]
    // key, sort, mode, descending, ascending index serves, descending index serves, the level
    [InlineData(true, null, "Key", false, true, false, "Green")]
    [InlineData(true, null, "Key", true, true, false, "Red")]
    [InlineData(true, null, "Offset", false, true, false, "Green")]
    [InlineData(true, null, "Key", true, false, true, "Green")]
    [InlineData(true, null, "Key", false, false, true, "Red")]
    [InlineData(true, "b", "Key", false, true, false, "Red")]
    [InlineData(true, "a", "Offset", false, true, false, "Red")]
    [InlineData(false, null, "Offset", false, false, false, "Amber")]
    [InlineData(false, null, "Offset", true, false, false, "Red")]
    [InlineData(false, null, "Locator", false, false, false, "Green")]
    public void An_order_no_index_serves_is_red_in_the_sources_words(
        bool keyed,
        string? sort,
        string walked,
        bool descending,
        bool keyAscending,
        bool keyDescending,
        string expected)
    {
        TableRowPagingMode mode = Enum.Parse<TableRowPagingMode>(walked);
        IndexVerdictLevel level = Enum.Parse<IndexVerdictLevel>(expected);
        var walk = new RowWalkCapabilities(true) { ServedOrders = new RowServedOrders(keyAscending, keyDescending, Unserved), UnkeyedInStoredOrder = true };

        RowFilterVerdict verdict = TableRowService.BuildVerdict(
            Detail(), keyed ? Key : null, RowFilterGrammar.Parse(null, Columns, PostgresText.Instance), sort, mode, PostgresText.Instance, walk, descending);

        verdict.SortLevel.Should().Be(level);
        verdict.Chips.Should().ContainSingle();
        verdict.Chips[0].Reason.Contains(Unserved, StringComparison.Ordinal).Should().Be(level == IndexVerdictLevel.Red);
    }

    [Theory]
    [InlineData(null, true, "Key", "The row key's index serves this order.")]
    [InlineData("a", false, "Key", "a leads the index pk.")]
    [InlineData(null, false, "Offset", "The row key's index serves this order.")]
    public void A_source_that_says_nothing_of_orders_leaves_the_verdict_to_the_catalog(string? sort, bool descending, string walked, string reason)
    {
        TableRowPagingMode mode = Enum.Parse<TableRowPagingMode>(walked);
        RowFilterVerdict verdict = TableRowService.BuildVerdict(
            Detail(), Key, RowFilterGrammar.Parse(null, Columns, PostgresText.Instance), sort, mode, PostgresText.Instance, new RowWalkCapabilities(true), descending);

        verdict.Chips.Single().Reason.Should().Be(reason);
    }

    [Theory]
    [InlineData(true, "Red")]
    [InlineData(false, "Green")]
    public void An_operator_no_index_serves_is_red_in_the_sources_words(bool unserved, string expected)
    {
        var walk = new RowWalkCapabilities(true)
        {
            UnservedOperators = unserved ? new Dictionary<RowFilterOperator, string> { [RowFilterOperator.IsNotNull] = Unserved } : null,
        };

        RowFilterVerdict verdict = TableRowService.BuildVerdict(
            Detail(), Key, RowFilterGrammar.Parse("a is:notnull", Columns, PostgresText.Instance), null, TableRowPagingMode.Key, PostgresText.Instance, walk);

        verdict.FilterLevel.Should().Be(Enum.Parse<IndexVerdictLevel>(expected));
        verdict.Chips[0].Reason.Should().Be(unserved ? Unserved : "a leads the index pk.");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // A column a ~ cannot search.

    [Fact]
    public void A_column_that_cannot_be_searched_refuses_the_search_with_its_reason()
    {
        DatabaseColumnInfo[] columns = [Column("a", 1) with { NotSearched = "a holds bytes." }, Column("b", 2) with { NotSearched = "b holds bytes.", Sortable = false }];

        RowFilterParse parse = RowFilterGrammar.Parse("a ~ x a = 1 a is:null b = 1", columns, PostgresText.Instance);

        parse.Terms.Select(static x => x.Operator).Should().Equal(RowFilterOperator.Equal, RowFilterOperator.IsNull);
        parse.Errors.Select(static x => x.Message).Should().Equal(
            "a holds bytes.",
            "'b' is integer, " + PostgresText.Instance.UncomparableColumnClause + ". Use is:null on it.");
        parse.Errors[0].Position.Should().Be(2);
    }

    [Fact]
    public void A_columns_refusal_of_a_search_reaches_the_grant_with_what_the_guard_left_out()
    {
        DatabaseColumnInfo[] columns = [Column("a", 1), Column("b", 2)];

        IReadOnlyList<DatabaseColumnInfo> marked = TableRowService.NotSearched(columns, new Dictionary<string, string> { ["b"] = "b holds bytes." });

        marked.Select(static x => x.NotSearched).Should().Equal(null, "b holds bytes.");
        TableRowService.NotSearched(columns, null).Should().BeSameAs(columns);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The row's cells, for the text a person copies.

    [Fact]
    public void The_text_a_person_copies_is_handed_each_key_columns_cell()
    {
        SqlCell bytes = new("x'41' (1 bytes)", SqlCellKind.Binary, false, 1, "x'41'");

        IReadOnlyList<SqlKeyColumn> key = SqlKeyColumn.Of(
            [new("b", "x'41'"), new("a", "1")],
            ["a", "b"],
            [new SqlCell("1", SqlCellKind.Number, false, 1), bytes]);

        key.Select(static x => (x.Name, x.Value)).Should().Equal(("b", "x'41'"), ("a", "1"));
        key[0].Cell.Should().Be(bytes);
        key[1].Cell!.Kind.Should().Be(SqlCellKind.Number);
    }

    [Fact]
    public void A_dialect_that_writes_no_value_by_its_cell_writes_what_it_wrote()
    {
        PostgresSqlText text = new();
        IReadOnlyList<KeyValuePair<string, string?>> literals = [new("a", "x'41'")];
        IReadOnlyList<SqlKeyColumn> columns = [new("a", "x'41'", new SqlCell("x'41'", SqlCellKind.Binary, false, 1, "x'41'"))];

        text.WhereClauseOf(columns).Should().Be(text.WhereClause(literals));
        text.RowStatementOf("s", "t", columns).Should().Be(text.RowStatement("s", "t", literals));
    }

    // ---------------------------------------------------------------------------------------------------------------

    private static TableRowPlan Plan(CatalogRelation relation, DatabaseRowKey? key, string? sort, bool descending, RowWalkCapabilities walk) =>
        TableRowService.Plan(relation, Columns, key, TableRowPagingPreference.Keyset, sort, descending, walk, PostgresEngine.ForRole(), PostgresText.Instance);

    private static CatalogRelationDetail Detail() =>
        new(
            Table,
            [],
            [],
            [new CatalogIndex("pk", "", true, true, true, false, false, ["a"])],
            [],
            new CatalogList<CatalogForeignKey>([], false),
            CatalogList<CatalogViewDependency>.Empty);

    private static DatabaseColumnInfo Column(string name, int position) =>
        new(name, position, "integer", true, null, DatabaseIdentityKind.None, false, true, null, true);

    /// <summary>An engine of no one's that writes its walk by stored order in words of its own, and another with a filter.</summary>
    private class PlainDialect : RowSqlDialect<string>
    {
        public override string LocatorName => "locator";

        public override string LocatorExpression => Alias + ".loc";

        public override string LocatorSelect => Alias + ".loc";

        public override bool OpensRowsByLocator => false;

        public override string OneRowEnd => "one";

        public override string Quote(string name) => "\"" + name + "\"";

        public override string KeyText(string expression) => expression;

        public override string Cell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, TableRowCaps caps) => column.Name;

        public override string WholeCell(RowSqlSelectList select, RowSqlParameters parameters, TableRowColumnRead column, int cap) => column.Name;

        public override object BindKey(string value) => value;

        public override object BindFilter(string value, bool quoted) => value;

        public override string Contains(string column, string parameter) => "holds(" + column + ", " + parameter + ")";

        public override string PageEnd(RowSqlParameters parameters, long rows, int? offset) => "page " + parameters.Add("limit", RowSqlParameterKind.BigCount, rows);

        public override string BoundedEnd(string parameter) => "page " + parameter;
    }

    private sealed class StoredDialect : PlainDialect
    {
        public override string UnsortedLocatorWalk => "walk\n";

        public override string FilteredLocatorWalk => "filtered walk\n";
    }
}
