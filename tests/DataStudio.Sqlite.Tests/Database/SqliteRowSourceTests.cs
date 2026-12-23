using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

using SqliteExceptionType = Microsoft.Data.Sqlite.SqliteException;
using SqliteRowLayout = DataStudio.Database.Internal.Sql.RowSqlLayout<DataStudio.Sqlite.Internal.Sql.SqliteCellLayout>;
using SqliteRowStatement = DataStudio.Database.Internal.Sql.RowSqlStatement<DataStudio.Sqlite.Internal.Sql.SqliteCellLayout>;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// The SQLite module's row source on real files (<see cref="SqliteRowSource" />): a page walked by key, by row id and by offset, filtered and sorted, each value type read as the value it
/// is, a cell, a count, the probe, a row's references, and what a failure says.
/// </summary>
public sealed class SqliteRowSourceTests : IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private readonly BrowserDatabase database = new(analyze: true);
    private readonly ServiceProvider host = SqliteHost.Build();

    private IDatabaseSettings Settings => host.GetRequiredService<IDatabaseSettings>();

    private SqliteRowSource Source => new(Settings);

    public void Dispose()
    {
        host.Dispose();
        database.Dispose();
    }

    private static TableRowColumnRead Column(string name, string type = "") => new(name, type);

    private static TableRowListSpec Spec(
        string table,
        IReadOnlyList<TableRowColumnRead> columns,
        TableRowPagingMode paging,
        IReadOnlyList<string>? key = null,
        bool locator = false,
        string? sort = null,
        bool descending = false,
        TableRowCursor? cursor = null,
        int offset = 0,
        int pageSize = 10,
        IReadOnlyList<RowFilterTerm>? filter = null,
        IReadOnlyList<string>? tieBreak = null) =>
        new()
        {
            Schema = "main",
            Name = table,
            Columns = columns,
            Paging = paging,
            KeyColumns = key ?? [],
            SelectLocator = locator,
            SortColumn = sort,
            Descending = descending,
            Cursor = cursor,
            Offset = offset,
            PageSize = pageSize,
            Filter = filter ?? [],
            TieBreakColumns = tieBreak ?? [],
        };

    private async Task<RowPageRead> ReadAsync(IRowStatement statement, TableRowCaps? caps = null)
    {
        await using IDatabaseRowSession session = Source.Begin(database.Database);
        return await session.InTransactionAsync(500, null, (transaction, token) => transaction.ReadRowsAsync(statement, caps ?? TableRowCaps.List, token), Token);
    }

    private async Task<T> InAsync<T>(Func<IDatabaseRowTransaction, Task<T>> work)
    {
        await using IDatabaseRowSession session = Source.Begin(database.Database);
        return await session.InTransactionAsync(500, null, (transaction, token) => work(transaction), Token);
    }

    private static RowFilterTerm Term(string column, RowFilterOperator op, string? value = null) => new(column, op, value, 0, 0);

    /// <summary>
    /// The work runs inside one delegate on the runner's worker thread, so every read of the transaction must be over when it hands its task back: the kit's loop awaits the
    /// provider, and a provider that finished later would leave the thread the connection belongs to.
    /// </summary>
    [Fact]
    public async Task Every_read_of_the_transaction_is_complete_when_its_task_is_returned()
    {
        IRowStatement page = Source.BuildList(Spec("seq", [Column("id"), Column("label")], TableRowPagingMode.Key, ["id"]));
        IRowStatement cell = Source.BuildCell("main", "seq", Column("label"), ["id"], [SqliteValues.Integer(1)], null, 16);
        IRowStatement key = Source.BuildKeyRead("main", "seq", ["id"], [SqliteValues.Integer(1)], ["label"]);
        IRowStatement count = Source.BuildCount("main", "seq", [], 10);
        var shell = new TableCellValue
        {
            Cap = 16,
            Sql = cell.Sql,
            ParameterNames = cell.ParameterNames,
        };

        List<bool> completed = await InAsync(transaction =>
        {
            Task[] reads =
            [
                transaction.ReadRowsAsync(page, TableRowCaps.List, Token),
                transaction.ReadCellAsync(cell, shell, 16, Token),
                transaction.ReadKeyAsync(key, ["label"], Token),
                transaction.ScalarAsync<long>(count, Token),
                transaction.IsAboveThresholdAsync("main", "seq", 1, Token),
            ];

            return Task.FromResult(reads.Select(static x => x.IsCompletedSuccessfully).ToList());
        });

        completed.Should().Equal(true, true, true, true, true);
    }

    // ---------------------------------------------------------------------------------------------------
    // A page, by key, by row id, by offset
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_table_with_a_key_is_walked_by_the_key_page_after_page_with_nothing_skipped_or_repeated()
    {
        TableRowColumnRead[] columns = [Column("id", "INTEGER"), Column("x", "TEXT")];
        List<string> seen = [];
        TableRowCursor? cursor = null;

        for (int page = 0; page < 20; page++)
        {
            RowPageRead read = await ReadAsync(Source.BuildList(Spec("t", columns, TableRowPagingMode.Key, ["id"], cursor: cursor, pageSize: 25)));
            List<TableRow> rows = [.. read.Rows.Take(25)];
            seen.AddRange(rows.Select(static x => x.Key!["id"]));

            if (read.Rows.Count <= 25)
            {
                break;
            }

            cursor = new TableRowCursor(null, false, null, [rows[^1].Key!["id"]]);
        }

        seen.Should().Equal(Enumerable.Range(1, 100).Select(static x => "i:" + x.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task A_descending_walk_by_key_goes_down_from_the_cursor()
    {
        TableRowColumnRead[] columns = [Column("id", "INTEGER")];
        TableRowCursor cursor = new(null, true, null, ["i:50"]);

        RowPageRead read = await ReadAsync(Source.BuildList(Spec("t", columns, TableRowPagingMode.Key, ["id"], descending: true, cursor: cursor, pageSize: 3)));

        read.Rows.Select(static x => x.Key!["id"]).Should().Equal("i:49", "i:48", "i:47", "i:46");
    }

    [Fact]
    public async Task A_composite_key_is_walked_with_row_values()
    {
        TableRowColumnRead[] columns = [Column("a", "INTEGER"), Column("b", "TEXT"), Column("v", "TEXT")];
        TableRowCursor cursor = new(null, false, null, ["i:1", "t:x"]);

        RowPageRead read = await ReadAsync(Source.BuildList(Spec("pairs", columns, TableRowPagingMode.Key, ["a", "b"], cursor: cursor)));

        read.Rows.Select(static x => (x.Key!["a"], x.Key["b"])).Should().Equal(("i:1", "t:y"), ("i:2", "t:x"));
    }

    [Fact]
    public async Task A_table_with_no_key_is_walked_by_its_row_id_and_each_row_carries_it()
    {
        TableRowColumnRead[] columns = [Column("n", "INTEGER"), Column("label", "TEXT")];

        RowPageRead first = await ReadAsync(Source.BuildList(Spec("loose", columns, TableRowPagingMode.Locator, locator: true, pageSize: 1)));
        first.Rows.Select(static x => x.Locator).Should().Equal("i:1", "i:2");

        RowPageRead second = await ReadAsync(Source.BuildList(Spec(
            "loose", columns, TableRowPagingMode.Locator, locator: true, cursor: new TableRowCursor(null, false, null, ["i:2"], IsLocator: true))));
        second.Rows.Select(static x => x.Locator).Should().Equal("i:3");
        second.Rows[0].Key.Should().BeNull();
    }

    [Fact]
    public async Task A_view_and_a_virtual_table_page_by_offset_with_a_deterministic_order()
    {
        TableRowColumnRead[] columns = [Column("id", "INTEGER"), Column("x", "TEXT")];

        RowPageRead page = await ReadAsync(Source.BuildList(Spec("v_t", columns, TableRowPagingMode.Offset, offset: 5, pageSize: 3, tieBreak: ["id"])));

        page.Rows.Should().HaveCount(4, "one more than the page, to know there is a next page");
        page.Rows[0].Cells[0].Text.Should().Be("6");

        RowPageRead docs = await ReadAsync(Source.BuildList(Spec("docs", [Column("body")], TableRowPagingMode.Offset)));
        docs.Rows.Should().ContainSingle().Which.Cells[0].Text.Should().Be("hello world");
    }

    [Fact]
    public async Task A_sort_with_nulls_last_continues_from_a_value_and_from_a_null()
    {
        TableRowColumnRead[] columns = [Column("n", "INTEGER"), Column("label", "TEXT")];

        RowPageRead all = await ReadAsync(Source.BuildList(Spec("loose", columns, TableRowPagingMode.Locator, locator: true, sort: "label")));
        all.Rows.Select(static x => x.Cells[1].Text).Should().Equal("ten", "twenty", "NULL");
        all.SortValues.Should().Equal("t:ten", "t:twenty", null);

        RowPageRead afterTen = await ReadAsync(Source.BuildList(Spec(
            "loose", columns, TableRowPagingMode.Locator, locator: true, sort: "label", cursor: new TableRowCursor("label", false, "t:ten", ["i:1"], IsLocator: true))));
        afterTen.Rows.Select(static x => x.Cells[1].Text).Should().Equal("twenty", "NULL");

        RowPageRead afterNull = await ReadAsync(Source.BuildList(Spec(
            "loose", columns, TableRowPagingMode.Locator, locator: true, sort: "label", cursor: new TableRowCursor("label", false, null, ["i:3"], IsLocator: true))));
        afterNull.Rows.Should().BeEmpty();

        RowPageRead descending = await ReadAsync(Source.BuildList(Spec("loose", columns, TableRowPagingMode.Locator, locator: true, sort: "label", descending: true)));
        descending.Rows.Select(static x => x.Cells[1].Text).Should().Equal(["twenty", "ten", "NULL"], "nulls are last in either direction");
    }

    [Fact]
    public async Task A_cursor_for_another_walk_or_sort_is_refused()
    {
        TableRowColumnRead[] columns = [Column("id", "INTEGER")];

        Action wrongOrder = () => Source.BuildList(Spec("t", columns, TableRowPagingMode.Key, ["id"], cursor: new TableRowCursor(null, false, null, ["i:1"], IsLocator: true)));
        Action wrongSort = () => Source.BuildList(Spec("t", columns, TableRowPagingMode.Key, ["id"], sort: "x", cursor: new TableRowCursor(null, false, null, ["i:1"])));
        Action wrongCount = () => Source.BuildList(Spec("t", columns, TableRowPagingMode.Key, ["id"], cursor: new TableRowCursor(null, false, null, ["i:1", "i:2"])));

        wrongOrder.Should().Throw<ArgumentException>();
        wrongSort.Should().Throw<ArgumentException>();
        wrongCount.Should().Throw<ArgumentException>();
    }

    // ---------------------------------------------------------------------------------------------------
    // Filters
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_filter_compares_as_the_column_does_and_the_substring_is_of_the_text()
    {
        TableRowColumnRead[] columns = [Column("id", "INTEGER"), Column("x", "TEXT")];

        async Task<string[]> Ids(params RowFilterTerm[] terms) =>
            [.. (await ReadAsync(Source.BuildList(Spec("t", columns, TableRowPagingMode.Key, ["id"], filter: terms, pageSize: 500)))).Rows.Select(static x => x.Key!["id"])];

        (await Ids(Term("id", RowFilterOperator.Equal, "7"))).Should().Equal("i:7");
        (await Ids(Term("id", RowFilterOperator.LessThanOrEqual, "3"))).Should().Equal("i:1", "i:2", "i:3");
        (await Ids(Term("id", RowFilterOperator.GreaterThan, "98"))).Should().Equal("i:99", "i:100");
        (await Ids(Term("id", RowFilterOperator.NotEqual, "1"), Term("id", RowFilterOperator.LessThan, "4"))).Should().Equal("i:2", "i:3");
        (await Ids(Term("x", RowFilterOperator.Equal, "row3"), Term("id", RowFilterOperator.LessThan, "30"))).Should().Equal("i:4", "i:14", "i:24");
        (await Ids(Term("x", RowFilterOperator.Contains, "ROW9"), Term("id", RowFilterOperator.LessThan, "20"))).Should().Equal("i:10");
        (await Ids(Term("id", RowFilterOperator.Contains, "00"))).Should().Equal(["i:100"], "the substring of a number is of its text");
        (await Ids(Term("x", RowFilterOperator.IsNull))).Should().BeEmpty();
        (await Ids(Term("x", RowFilterOperator.IsNotNull))).Should().HaveCount(100);
    }

    [Fact]
    public async Task A_text_that_looks_like_a_number_is_a_text_in_a_text_column_and_the_key_finds_the_row_it_came_from()
    {
        TableRowColumnRead[] columns = [Column("code", "TEXT"), Column("meaning", "TEXT")];

        RowPageRead page = await ReadAsync(Source.BuildList(Spec("codes", columns, TableRowPagingMode.Key, ["code"])));
        page.Rows.Select(static x => x.Key!["code"]).Should().Equal("t:007", "t:5", "t:x'y");

        foreach (TableRow row in page.Rows)
        {
            RowPageRead one = await ReadAsync(Source.BuildRow("main", "codes", columns, ["code"], [row.Key!["code"]], null, TableRowCaps.Detail));
            one.Rows.Should().ContainSingle().Which.Cells[1].Text.Should().Be(row.Cells[1].Text);
        }

        // A quoted value is a text; an unquoted one is a number where it reads as one: 007 unquoted is the number 7, which a TEXT column reads as '7'.
        (await ReadAsync(Source.BuildList(Spec("codes", columns, TableRowPagingMode.Key, ["code"], filter: [Term("code", RowFilterOperator.Equal, "007") with { ValueQuoted = true }]))))
            .Rows.Should().ContainSingle().Which.Cells[1].Text.Should().Be("bond");
        (await ReadAsync(Source.BuildList(Spec("codes", columns, TableRowPagingMode.Key, ["code"], filter: [Term("code", RowFilterOperator.Equal, "007")])))).Rows.Should().BeEmpty();
        (await ReadAsync(Source.BuildList(Spec("codes", columns, TableRowPagingMode.Key, ["code"], filter: [Term("code", RowFilterOperator.Equal, "5")]))))
            .Rows.Should().ContainSingle().Which.Cells[1].Text.Should().Be("five");
    }

    // ---------------------------------------------------------------------------------------------------
    // Cells
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_cells_kind_is_the_kind_of_the_value_in_the_row_not_of_the_column_it_is_in()
    {
        RowPageRead page = await ReadAsync(Source.BuildList(Spec("kinds", [Column("v")], TableRowPagingMode.Key, ["id"])));

        page.Rows.Select(static x => (x.Cells[0].Kind, x.Cells[0].Text)).Should().Equal(
            (SqlCellKind.Number, "42"),
            (SqlCellKind.Number, "2.5"),
            (SqlCellKind.Text, "text"),
            (SqlCellKind.Binary, "x'cafe' (2 bytes)"),
            (SqlCellKind.Null, "NULL"));
        page.Rows[3].Cells[0].FullLength.Should().Be(2);
    }

    [Fact]
    public void A_declared_json_or_date_column_says_what_its_text_is_and_the_header_kind_follows_the_declared_type()
    {
        Source.KindOf("JSON").Should().Be(SqlCellKind.Json);
        Source.KindOf("jsonb").Should().Be(SqlCellKind.Json);
        Source.KindOf("DATETIME").Should().Be(SqlCellKind.Timestamp);
        Source.KindOf("BOOLEAN").Should().Be(SqlCellKind.Boolean);
        Source.KindOf("BLOB").Should().Be(SqlCellKind.Binary);
        Source.KindOf("INTEGER").Should().Be(SqlCellKind.Number);
        Source.KindOf("VARCHAR(20)").Should().Be(SqlCellKind.Text);
        Source.KindOf("DECIMAL(10,2)").Should().Be(SqlCellKind.Number);
        Source.KindOf(null).Should().Be(SqlCellKind.Text);
        Source.KindOf(string.Empty).Should().Be(SqlCellKind.Text);
    }

    [Fact]
    public async Task A_long_text_is_cut_to_the_byte_cap_on_a_character_boundary_with_its_full_length_and_a_blob_to_its_byte_cap()
    {
        using BrowserDatabase own = new();
        using (Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(own.Path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE TABLE big (id INTEGER PRIMARY KEY, s TEXT, b BLOB)");
            TestDatabase.Execute(connection, "INSERT INTO big VALUES (1, hex(zeroblob(2000)) || 'é€', zeroblob(300))");
        }

        SqliteRowSource source = new(Settings);
        TableRowColumnRead[] columns = [Column("s", "TEXT"), Column("b", "BLOB")];
        TableRowCaps caps = new(Text: 1024, Json: 4096, Binary: 64);

        await using IDatabaseRowSession session = source.Begin(own.Database);
        RowPageRead page = await session.InTransactionAsync(
            2, null, (transaction, token) => transaction.ReadRowsAsync(source.BuildList(Spec("big", columns, TableRowPagingMode.Key, ["id"])), caps, token), Token);

        SqlCell text = page.Rows.Single().Cells[0];
        text.IsTruncated.Should().BeTrue();
        text.FullLength.Should().Be(4000 + 5, "2000 bytes of hex digits and the two characters, two and three bytes");
        text.Text.Should().EndWith("…").And.HaveLength(1024 + 1);

        SqlCell blob = page.Rows.Single().Cells[1];
        (blob.IsTruncated, blob.FullLength, blob.Kind).Should().Be((true, 300, SqlCellKind.Binary));
        blob.Text.Should().StartWith("x'00").And.EndWith("(300 bytes)");
    }

    [Fact]
    public async Task One_cell_is_read_whole_up_to_the_cap_by_key_by_row_id_and_by_a_blob_key()
    {
        TableCellValue shell = new();

        TableCellValue text = await InAsync(transaction => transaction.ReadCellAsync(
            Source.BuildCell("main", "codes", Column("meaning", "TEXT"), ["code"], ["t:007"], null, 3), shell, 3, Token));
        (text.Found, text.Text, text.Truncated, text.FullLength).Should().Be((true, "bon", true, 4));

        TableCellValue byRowId = await InAsync(transaction => transaction.ReadCellAsync(
            Source.BuildCell("main", "loose", Column("label", "TEXT"), [], [], "i:2", 100), shell, 100, Token));
        byRowId.Text.Should().Be("twenty");

        TableCellValue isNull = await InAsync(transaction => transaction.ReadCellAsync(
            Source.BuildCell("main", "loose", Column("label", "TEXT"), [], [], "i:3", 100), shell, 100, Token));
        (isNull.Found, isNull.IsNull).Should().Be((true, true));

        TableCellValue blob = await InAsync(transaction => transaction.ReadCellAsync(
            Source.BuildCell("main", "blobs", Column("body", "BLOB"), ["id"], ["b:00FF10"], null, 2), shell, 2, Token));
        (blob.Found, blob.Truncated, blob.FullLength).Should().Be((true, true, 4L));
        blob.Bytes.Should().Equal(0xDE, 0xAD);

        TableCellValue missing = await InAsync(transaction => transaction.ReadCellAsync(
            Source.BuildCell("main", "codes", Column("meaning", "TEXT"), ["code"], ["t:nope"], null, 100), shell, 100, Token));
        missing.Found.Should().BeFalse();
    }

    // ---------------------------------------------------------------------------------------------------
    // Keys of every storage class
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_row_is_found_by_the_key_text_it_was_read_as_whatever_its_storage_class_including_a_column_with_no_type()
    {
        RowPageRead page = await ReadAsync(Source.BuildList(Spec("untyped", [Column("k"), Column("v")], TableRowPagingMode.Key, ["k"], pageSize: 50)));
        page.Rows.Select(static x => x.Key!["k"]).Should().Equal("i:5", "i:6", "r:7.5", "t:s");

        foreach (TableRow row in page.Rows)
        {
            RowPageRead one = await ReadAsync(Source.BuildRow("main", "untyped", [Column("k"), Column("v")], ["k"], [row.Key!["k"]], null, TableRowCaps.Detail));
            one.Rows.Should().ContainSingle(because: "the key " + row.Key!["k"] + " finds the row it came from").Which.Cells[1].Text.Should().Be(row.Cells[1].Text);
        }

        RowPageRead blobs = await ReadAsync(Source.BuildList(Spec("blobs", [Column("id", "BLOB"), Column("note", "TEXT")], TableRowPagingMode.Key, ["id"])));
        blobs.Rows.Single().Key!["id"].Should().Be("b:00FF10");
        (await ReadAsync(Source.BuildRow("main", "blobs", [Column("note", "TEXT")], ["id"], ["b:00FF10"], null, TableRowCaps.Detail))).Rows.Should().ContainSingle();
    }

    // ---------------------------------------------------------------------------------------------------
    // Counts and the probe
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_exact_count_is_the_whole_table_or_at_most_the_cap_of_matches_for_a_filter()
    {
        (await InAsync(transaction => transaction.ScalarAsync<long>(Source.BuildCount("main", "t", [], 1000), Token))).Should().Be(100);

        long bounded = await InAsync(transaction => transaction.ScalarAsync<long>(Source.BuildCount("main", "t", [Term("x", RowFilterOperator.Equal, "row1")], 1000), Token));
        bounded.Should().Be(10);

        long capped = await InAsync(transaction => transaction.ScalarAsync<long>(Source.BuildCount("main", "t", [Term("id", RowFilterOperator.GreaterThan, "0")], 7), Token));
        capped.Should().Be(7, "a filtered count looks at no more matches than the cap");
    }

    [Fact]
    public async Task The_probe_says_whether_a_table_holds_more_than_the_threshold_and_a_threshold_is_never_negative()
    {
        (await InAsync(transaction => transaction.IsAboveThresholdAsync("main", "t", 99, Token))).Should().BeTrue();
        (await InAsync(transaction => transaction.IsAboveThresholdAsync("main", "t", 100, Token))).Should().BeFalse("exactly the threshold is not above it");
        (await InAsync(transaction => transaction.IsAboveThresholdAsync("main", "loose", -5, Token))).Should().BeTrue();
        SqliteRowQueryBuilder.BuildProbe("main", "t", 99).Sql.Should().Be("select 1 from \"main\".\"t\" limit 1 offset @threshold");
    }

    [Fact]
    public void The_withhold_judgement_is_always_the_probe()
    {
        CatalogRelation relation = new(null, "main", "t", DatabaseObjectKind.Table, null, 0, false, true, false, true, 0, null, null, true);

        Source.JudgeSize(relation).Should().Be(RowSizeJudgement.Probe);
        Source.JudgeSize(relation with { SizeBytes = long.MaxValue }).Should().Be(RowSizeJudgement.Probe);
    }

    // ---------------------------------------------------------------------------------------------------
    // References: one call, one connection, a check that fails fails alone
    // ---------------------------------------------------------------------------------------------------

    private static ReferenceBudget Budget(TimeSpan? perStatement = null) =>
        new(perStatement ?? TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), "SqliteOptions.QueryTimeout", SqliteText.Instance);

    [Fact]
    public async Task A_rows_references_run_in_one_call_and_a_check_that_fails_fails_alone()
    {
        ReferenceBudget budget = Budget();
        budget.Start();

        await using IDatabaseRowSession session = Source.Begin(database.Database);

        (bool, object, TableRowError?)[] results = await session.InTransactionAsync(
            500,
            budget.PerStatement,
            async (transaction, token) =>
            {
                IReadOnlyDictionary<string, string?>? row = await transaction.ReadKeyAsync(Source.BuildKeyRead("main", "t", ["id"], ["i:3"], ["owner", "x"]), ["owner", "x"], token);
                row.Should().NotBeNull();
                row!["owner"].Should().Be("i:1");

                (bool, bool, TableRowError?) present = await transaction.TryScalarAsync<bool>(Source.BuildExists("main", "o", ["id"], ["i:1"]), null!, budget, token);
                (bool, bool, TableRowError?) missing = await transaction.TryScalarAsync<bool>(Source.BuildExists("main", "o", ["id"], ["i:99"]), null!, budget, token);
                (bool, bool, TableRowError?) failing = await transaction.TryScalarAsync<bool>(Source.BuildExists("main", "gone", ["id"], ["i:1"]), null!, budget, token);
                (bool, long, TableRowError?) count = await transaction.TryScalarAsync<long>(Source.BuildInboundCount("main", "t", ["owner"], ["i:1"]), null!, budget, token);
                (bool, bool, TableRowError?) probe = await transaction.TryIsAboveThresholdAsync("main", "t", 50, null!, budget, token);

                return new (bool, object, TableRowError?)[] { (present.Item1, present.Item2, present.Item3), (missing.Item1, missing.Item2, missing.Item3), (failing.Item1, failing.Item2, failing.Item3), (count.Item1, count.Item2, count.Item3), (probe.Item1, probe.Item2, probe.Item3) };
            },
            Token);

        results[0].Should().Be((true, (object) true, (TableRowError?) null));
        results[1].Should().Be((true, (object) false, (TableRowError?) null));
        results[2].Item1.Should().BeFalse("a check on a table that is gone fails");
        results[2].Item3!.Sentence.Should().Be(SqliteWords.ReadNoSuchRelation);
        results[2].Item3!.SqlState.Should().Be("SQLITE_ERROR");
        results[2].Item3!.EngineMessage.Should().BeNull("SQLite's own words can carry a path or a name no gate has masked");
        results[3].Should().Be((true, (object) 100L, (TableRowError?) null), "the checks after the failed one still run");
        results[4].Should().Be((true, (object) true, (TableRowError?) null));
    }

    [Fact]
    public async Task A_check_that_runs_past_its_own_limit_is_stopped_alone_charged_its_whole_limit_and_the_next_check_runs()
    {
        ReferenceBudget budget = Budget(TimeSpan.FromMilliseconds(200));
        budget.Start();
        SqliteRowStatement runaway = new(
            "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c",
            [],
            SqliteRowLayout.Scalar);

        await using IDatabaseRowSession session = Source.Begin(database.Database);

        (TableRowError? Stopped, bool Next) outcome = await session.InTransactionAsync(
            500,
            budget.PerStatement,
            async (transaction, token) =>
            {
                (bool ok, long _, TableRowError? error) = await transaction.TryScalarAsync<long>(runaway, null!, budget, token);
                ok.Should().BeFalse();

                (bool next, bool value, TableRowError? _) = await transaction.TryScalarAsync<bool>(Source.BuildExists("main", "o", ["id"], ["i:1"]), null!, budget, token);
                return (error, next && value);
            },
            Token);

        outcome.Stopped!.Sentence.Should().Be(budget.TimeoutSentence);
        outcome.Next.Should().BeTrue("an interrupt is addressed to the statement that was running and to no other");
    }

    [Fact]
    public async Task A_check_the_calls_remaining_time_stops_is_not_checked_and_charged_nothing_and_never_said_to_have_used_the_limit_it_was_given()
    {
        // The call has one second; each check is given five: it is the call that runs out first, not the check's own limit.
        using ServiceProvider short_ = SqliteHost.Build(static o => o.QueryTimeout = TimeSpan.FromSeconds(1));
        SqliteRowSource source = new(short_.GetRequiredService<IDatabaseSettings>());
        ReferenceBudget budget = Budget(TimeSpan.FromSeconds(5));
        budget.Start();
        SqliteRowStatement runaway = new(
            "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c",
            [],
            SqliteRowLayout.Scalar);

        await using IDatabaseRowSession session = source.Begin(database.Database);

        (TableRowError? Stopped, TableRowError? Later) outcome = await session.InTransactionAsync(
            500,
            null,
            async (transaction, token) =>
            {
                (bool _, long _, TableRowError? stopped) = await transaction.TryScalarAsync<long>(runaway, null!, budget, token);
                (bool _, bool _, TableRowError? later) = await transaction.TryScalarAsync<bool>(source.BuildExists("main", "o", ["id"], ["i:1"]), null!, budget, token);
                return (stopped, later);
            },
            Token);

        outcome.Stopped!.NotRun.Should().BeTrue();
        outcome.Stopped.Sentence.Should().Be(budget.Sentence, "the budget's words, not 'took longer than the 5 s each check is given'");
        outcome.Stopped.Sentence.Should().NotContain("each reference check is given");
        budget.Spent.Should().BeFalse("nothing was charged: the clock is what counts, and it is a second into ten");
        outcome.Later!.NotRun.Should().BeTrue("there is no time left to start the next check, and that is a value too");
    }

    /// <summary>
    /// Task 5jk6, the CI failure of the test above: a check's timer runs on a coarser clock than the stopwatch that measures what the call has left (the timer's due
    /// time is truncated to milliseconds and kept on a coarse clock: one kernel tick on Linux, the system timer on Windows), so it can stop a check a few milliseconds before the limit has passed by
    /// the stopwatch. A check stopped by what the call had left means the call's time is gone: the next check must not start in the sliver the early timer left.
    /// Timers that fire 50 ms early (under the 100 ms margin) make that sliver on any machine.
    /// </summary>
    [Fact]
    public async Task A_check_stopped_by_the_calls_remaining_time_spends_it_even_when_its_timer_fired_early()
    {
        using ServiceProvider short_ = SqliteHost.Build(static o => o.QueryTimeout = TimeSpan.FromSeconds(1));
        SqliteRowSource source = new(short_.GetRequiredService<IDatabaseSettings>(), new EarlyTimers(TimeSpan.FromMilliseconds(50)));
        ReferenceBudget budget = Budget(TimeSpan.FromSeconds(5));
        budget.Start();
        SqliteRowStatement runaway = new(
            "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c",
            [],
            SqliteRowLayout.Scalar);

        await using IDatabaseRowSession session = source.Begin(database.Database);

        (TableRowError? Stopped, TableRowError? Later) outcome = await session.InTransactionAsync(
            500,
            null,
            async (transaction, token) =>
            {
                (bool _, long _, TableRowError? stopped) = await transaction.TryScalarAsync<long>(runaway, null!, budget, token);
                (bool _, bool _, TableRowError? later) = await transaction.TryScalarAsync<bool>(source.BuildExists("main", "o", ["id"], ["i:1"]), null!, budget, token);
                return (stopped, later);
            },
            Token);

        outcome.Stopped.Should().NotBeNull().And.Subject.As<TableRowError>().NotRun.Should().BeTrue();
        outcome.Later.Should().NotBeNull("the call's time is gone once what it had left stopped a check, whatever an early timer left on the stopwatch");
        outcome.Later!.NotRun.Should().BeTrue();
    }

    /// <summary>
    /// The system's clock, with every timer due later than <paramref name="early" /> firing that much before its due time: the skew a coarse timer clock makes, made
    /// large enough to see. A timer due sooner keeps its due time, so a short check in the sliver is not stopped by its own timer and the test fails on every run
    /// without the fix (REVIEW-5JK6).
    /// </summary>
    private sealed class EarlyTimers(TimeSpan early) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, dueTime > early ? dueTime - early : dueTime, period);
    }

    private const string RunawaySql = "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c";

    private static readonly TimeSpan Late = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// Task 84f5, the CI failure of <c>A_check_the_calls_remaining_time_stops...</c>: a check's timer and the runner's both interrupt a check's statement, and the check's deadline
    /// always comes first by the clock, but on a loaded machine the thread pool can run the runner's callback first. A check's timer that is held back past the runner's makes
    /// that order on any machine: the check must end the same way, as the budget's "not run", and the call must return.
    /// </summary>
    [Fact]
    public async Task A_check_the_runners_interrupt_reaches_before_its_own_timer_ends_the_same_way_as_one_its_own_timer_stopped()
    {
        using ServiceProvider short_ = SqliteHost.Build(static o => o.QueryTimeout = TimeSpan.FromSeconds(1));
        SqliteRowSource source = new(short_.GetRequiredService<IDatabaseSettings>(), new LateCheckTimers(TimeSpan.FromSeconds(1), Late));
        ReferenceBudget budget = Budget(TimeSpan.FromSeconds(5));
        budget.Start();
        SqliteRowStatement runaway = new(RunawaySql, [], SqliteRowLayout.Scalar);

        await using IDatabaseRowSession session = source.Begin(database.Database);

        (TableRowError? Stopped, TableRowError? Later) outcome = await session.InTransactionAsync(
            500,
            null,
            async (transaction, token) =>
            {
                (bool _, long _, TableRowError? stopped) = await transaction.TryScalarAsync<long>(runaway, null!, budget, token);
                (bool _, bool _, TableRowError? later) = await transaction.TryScalarAsync<bool>(source.BuildExists("main", "o", ["id"], ["i:1"]), null!, budget, token);
                return (stopped, later);
            },
            Token);

        outcome.Stopped!.NotRun.Should().BeTrue();
        outcome.Stopped.Sentence.Should().Be(budget.Sentence);
        budget.Spent.Should().BeFalse("what the call had left stopped it, so nothing is charged");
        outcome.Later!.NotRun.Should().BeTrue("the call's time is gone, and that is a value too");
    }

    [Fact]
    public async Task A_check_with_its_own_binding_limit_the_runners_interrupt_reached_first_is_charged_and_the_next_check_is_not_run()
    {
        // The check's own limit (800 ms) is under what the call has left (1.9 s), so it is the binding one even if the setup of the call takes a second under load; its timer is held back to 2.8 s, past the runner's two.
        using ServiceProvider short_ = SqliteHost.Build(static o => o.QueryTimeout = TimeSpan.FromSeconds(2));
        SqliteRowSource source = new(short_.GetRequiredService<IDatabaseSettings>(), new LateCheckTimers(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)));
        ReferenceBudget budget = Budget(TimeSpan.FromMilliseconds(800));
        budget.Start();
        SqliteRowStatement runaway = new(RunawaySql, [], SqliteRowLayout.Scalar);

        await using IDatabaseRowSession session = source.Begin(database.Database);

        (TableRowError? Stopped, TableRowError? Later) outcome = await session.InTransactionAsync(
            500,
            null,
            async (transaction, token) =>
            {
                (bool _, long _, TableRowError? stopped) = await transaction.TryScalarAsync<long>(runaway, null!, budget, token);
                (bool _, bool _, TableRowError? later) = await transaction.TryScalarAsync<bool>(source.BuildExists("main", "o", ["id"], ["i:1"]), null!, budget, token);
                return (stopped, later);
            },
            Token);

        outcome.Stopped!.NotRun.Should().BeFalse();
        outcome.Stopped.Sentence.Should().Be(budget.TimeoutSentence);
        outcome.Stopped.Sentence.Should().NotBe(budget.Sentence, "the check's own limit was the binding one: the sentence names it, and ChargeTimeout was called");
        outcome.Later!.NotRun.Should().BeTrue("not run and not charged: the call's budget has run out");
    }

    [Fact]
    public async Task A_callers_cancellation_during_a_check_ends_the_call_and_is_not_taken_for_the_checks_limit()
    {
        ReferenceBudget budget = Budget(TimeSpan.FromSeconds(5));
        budget.Start();
        SqliteRowStatement runaway = new(RunawaySql, [], SqliteRowLayout.Scalar);
        using CancellationTokenSource cancel = new();

        await using IDatabaseRowSession session = Source.Begin(database.Database);

        Func<Task> act = () => session.InTransactionAsync(
            500,
            null,
            async (transaction, token) =>
            {
                cancel.CancelAfter(TimeSpan.FromMilliseconds(200));
                return await transaction.TryScalarAsync<long>(runaway, null!, budget, token);
            },
            cancel.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        budget.Spent.Should().BeFalse();
    }

    [Fact]
    public async Task A_probe_the_runners_interrupt_reaches_before_its_own_timer_is_not_run_and_charged_nothing()
    {
        using (Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(database.Path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE VIEW slow AS " + RunawaySql.Replace("SELECT count(*) FROM c", "SELECT x AS id FROM c"));
        }

        using ServiceProvider short_ = SqliteHost.Build(static o => o.QueryTimeout = TimeSpan.FromSeconds(1));
        SqliteRowSource source = new(short_.GetRequiredService<IDatabaseSettings>(), new LateCheckTimers(TimeSpan.FromSeconds(1), Late));
        ReferenceBudget budget = Budget(TimeSpan.FromSeconds(5));
        budget.Start();

        await using IDatabaseRowSession session = source.Begin(database.Database);

        (bool Ok, TableRowError? Error) probe = await session.InTransactionAsync(
            500,
            null,
            async (transaction, token) =>
            {
                (bool ok, bool _, TableRowError? error) = await transaction.TryIsAboveThresholdAsync("main", "slow", 1_000_000_000_000, null!, budget, token);
                return (ok, error);
            },
            Token);

        probe.Ok.Should().BeFalse();
        probe.Error!.NotRun.Should().BeTrue();
        budget.Spent.Should().BeFalse();
    }

    /// <summary>
    /// The system's clock, with every timer of a check held back by <paramref name="late" />: the runner's budget timer (due at <paramref name="queryTimeout" />, once) and its
    /// 10 ms pump (periodic) pass through unchanged, and any other one-shot timer is a check's.
    /// </summary>
    private sealed class LateCheckTimers(TimeSpan queryTimeout, TimeSpan late) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            period == Timeout.InfiniteTimeSpan && dueTime != queryTimeout
                ? System.CreateTimer(callback, state, dueTime + late, period)
                : System.CreateTimer(callback, state, dueTime, period);
    }

    [Fact]
    public async Task All_of_a_calls_statements_see_one_snapshot_and_the_call_holds_nothing_open_when_it_ends()
    {
        using BrowserDatabase own = new();
        SqliteRowSource source = new(Settings);

        await using IDatabaseRowSession session = source.Begin(own.Database);
        long count = await session.InTransactionAsync(500, null, (transaction, token) => transaction.ScalarAsync<long>(source.BuildCount("main", "t", [], 100), token), Token);
        count.Should().Be(100);

        // Nothing outlives the call: the host can take the file away at once.
        File.Move(own.Path, own.Path + ".moved");
        File.Move(own.Path + ".moved", own.Path);
    }

    // ---------------------------------------------------------------------------------------------------
    // Failures
    // ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(5, 5, "SQLITE_BUSY")]
    [InlineData(6, 262, "SQLITE_LOCKED_SHAREDCACHE")]
    [InlineData(9, 9, "SQLITE_INTERRUPT")]
    [InlineData(23, 23, "SQLITE_AUTH")]
    [InlineData(18, 18, "SQLITE_TOOBIG")]
    [InlineData(11, 11, "SQLITE_CORRUPT")]
    [InlineData(26, 26, "SQLITE_NOTADB")]
    [InlineData(14, 14, "SQLITE_CANTOPEN")]
    [InlineData(1, 1, "SQLITE_ERROR")]
    [InlineData(8, 8, "SQLITE_READONLY")]
    [InlineData(99, 99, "SQLITE_99")]
    public void A_failure_is_the_code_it_carries_by_name_and_a_sentence_that_never_says_sqlites_own_words(int code, int extended, string name)
    {
        SqliteExceptionType exception = new("SQLite Error " + code + ": 'unable to open C:\\secret\\path.db'.", code, extended);

        TableRowError error = Source.Describe(exception, null);

        error.SqlState.Should().Be(name);
        error.EngineMessage.Should().BeNull();
        error.Sentence.Should().NotContain("secret").And.NotContain("path.db").And.NotBeEmpty();
        Source.IsReadFailure(exception).Should().BeTrue();
    }

    [Fact]
    public void The_sentences_say_what_governs_a_failure()
    {
        SqliteRowSource source = Source;

        source.Describe(new SqliteExceptionType("busy", 5, 5), null).Sentence.Should().Be(SqliteWords.ReadBusy("2"));
        source.Describe(new SqliteExceptionType("locked", 6, 6), null).Sentence.Should().Be(SqliteWords.ReadLocked);
        source.Describe(new SqliteExceptionType("SQL logic error: no such table: gone", 1, 1), null).Sentence.Should().Be(SqliteWords.ReadNoSuchRelation);
        source.Describe(new SqliteExceptionType("SQL logic error: no such column: gone", 1, 1), null).Sentence.Should().Be(SqliteWords.ReadNoSuchColumn);
        source.Describe(new SqliteExceptionType("SQL logic error: no such module: nope", 1, 1), null).Sentence.Should().Be(SqliteWords.ReadNoSuchModule);
        source.Describe(new SqliteExceptionType("SQL logic error: boom", 1, 1), null).Sentence.Should().Be(SqliteWords.ReadRefused);

        CatalogRelation view = new(null, "main", "v", DatabaseObjectKind.View, null, 0, false, true, false, true, 0, null, null, false);
        TableRowError timeout = source.Describe(new DataStudio.Database.Services.StudioSourceTimeoutException("stopped", new OperationCanceledException()), view);
        timeout.SqlState.Should().Be("SQLITE_INTERRUPT");
        timeout.Sentence.Should().Contain("SqliteOptions.QueryTimeout").And.Contain("A view runs its whole query for every page.");

        source.Describe(new TimeoutException("x"), null).Sentence.Should().Be(SqliteWords.ReadTimedOut);
        source.Describe(new InvalidCastException("x"), null).Sentence.Should().Be(SqliteWords.ReadFailed);
    }

    [Fact]
    public void A_visitors_timeout_busy_and_a_relation_changed_under_the_page_are_expected_and_the_guard_refusing_is_not()
    {
        SqliteRowSource source = Source;

        bool Expected(Exception exception) => source.IsExpected(source.Describe(exception, null), exception);

        Expected(new DataStudio.Database.Services.StudioSourceTimeoutException("stopped", new OperationCanceledException())).Should().BeTrue();
        Expected(new SqliteExceptionType("busy", 5, 5)).Should().BeTrue();
        Expected(new SqliteExceptionType("locked", 6, 6)).Should().BeTrue();
        Expected(new SqliteExceptionType("SQL logic error: no such table: gone", 1, 1)).Should().BeTrue();
        Expected(new SqliteExceptionType("auth", 23, 23)).Should().BeFalse("the studio's own guard refusing a statement it built is a bug, not a visitor's mistake");
        Expected(new SqliteExceptionType("corrupt", 11, 11)).Should().BeFalse();
        source.IsReadFailure(new OperationCanceledException()).Should().BeFalse();
        source.IsReadFailure(new ArgumentException("x")).Should().BeFalse();
    }

    [Fact]
    public async Task A_real_refusal_of_a_statement_comes_back_as_a_value_with_the_code_of_the_failure()
    {
        SqliteExceptionType? thrown = null;

        try
        {
            await InAsync(transaction => transaction.ScalarAsync<long>(new SqliteRowStatement("select count(*) from gone_for_good", [], SqliteRowLayout.Scalar), Token));
        }
        catch (SqliteExceptionType exception)
        {
            thrown = exception;
        }

        thrown.Should().NotBeNull();
        TableRowError error = Source.Describe(thrown!, null);
        (error.SqlState, error.Sentence).Should().Be(("SQLITE_ERROR", SqliteWords.ReadNoSuchRelation));
    }

    // ---------------------------------------------------------------------------------------------------
    // What a read leaves behind
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_row_read_leaves_the_file_byte_identical_and_creates_no_journal_wal_or_shared_memory_file()
    {
        using BrowserDatabase own = new();
        string[] companions = [own.Path + "-wal", own.Path + "-shm", own.Path + "-journal"];
        FileInfo file = new(own.Path);
        (long length, DateTime written) = (file.Length, file.LastWriteTimeUtc);
        IReadOnlyDictionary<string, string> before = TestDatabase.Fingerprint(own.Path);

        SqliteRowSource source = new(Settings);
        await using IDatabaseRowSession session = source.Begin(own.Database);
        TableRowColumnRead[] columns = [Column("id", "INTEGER"), Column("x", "TEXT")];

        await session.InTransactionAsync(
            500,
            null,
            async (transaction, token) =>
            {
                await transaction.ReadRowsAsync(source.BuildList(Spec("t", columns, TableRowPagingMode.Key, ["id"], pageSize: 50)), TableRowCaps.List, token);
                await transaction.ReadRowsAsync(source.BuildRow("main", "t", columns, ["id"], ["i:5"], null, TableRowCaps.Detail), TableRowCaps.Detail, token);
                await transaction.ReadCellAsync(source.BuildCell("main", "t", columns[1], ["id"], ["i:5"], null, 10), new TableCellValue(), 10, token);
                await transaction.ScalarAsync<long>(source.BuildCount("main", "t", [], 100), token);
                await transaction.IsAboveThresholdAsync("main", "t", 10, token);
                return 0;
            },
            Token);

        file.Refresh();
        (file.Length, file.LastWriteTimeUtc).Should().Be((length, written));
        TestDatabase.Fingerprint(own.Path).Should().Equal(before);
        companions.Should().OnlyContain(static x => !File.Exists(x));
    }
}
