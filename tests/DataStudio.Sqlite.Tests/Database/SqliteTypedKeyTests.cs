using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// REVIEW-2E on real files: a key carries its storage class, so a row opens as itself and a walk never repeats or drops a row whatever a column's affinity (F1); a primary key that can
/// hold NULL is no row key, and such a table is walked, opened and followed by its row id (F2); a key whose far end cannot be resolved is not followed, and the rest of the row's
/// references show (F4); the row id's index has a name no index of the table can have (F5).
/// </summary>
public sealed class SqliteTypedKeyTests : IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private readonly TempFolder folder = new();
    private readonly string path;
    private readonly ServiceProvider host = SqliteHost.Build();

    public SqliteTypedKeyTests()
    {
        path = TestDatabase.Create(folder);

        using SqliteConnection connection = new(TestDatabase.HostString(path));
        connection.Open();

        // SQLite takes a foreign key whose far end is no key when foreign keys are off, which is its own default; the connection library may turn them on.
        TestDatabase.Execute(connection, "PRAGMA foreign_keys = OFF");

        // Text ids from a scripting language: an untyped primary key holding '1'..'60'.
        TestDatabase.Execute(connection, "CREATE TABLE text_ids (id PRIMARY KEY, v)");
        TestDatabase.Execute(connection, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 60) INSERT INTO text_ids SELECT CAST(i AS TEXT), 'v' || i FROM n");

        // Both '5' and 5, a real 5.0, a real that SQLite prints with fewer digits than it holds, and a text shaped like a blob.
        TestDatabase.Execute(connection, "CREATE TABLE mixed (k PRIMARY KEY, v)");
        TestDatabase.Execute(connection, "INSERT INTO mixed VALUES ('5', 'the text'), (5, 'the integer'), (5.5, 'the real'), (0.1 + 0.2, 'the long real'), ('x''00ff''', 'looks like a blob'), (X'00FF', 'the blob')");
        TestDatabase.Execute(connection, "CREATE TABLE five_point_oh (k PRIMARY KEY, v)");
        TestDatabase.Execute(connection, "INSERT INTO five_point_oh VALUES (5.0, 'a real that is whole')");
        TestDatabase.Execute(connection, "CREATE TABLE blobby_text (code TEXT PRIMARY KEY NOT NULL, v)");
        TestDatabase.Execute(connection, "INSERT INTO blobby_text VALUES ('x''00''', 'a text of the shape of a blob'), ('b:00', 'a text of the shape of a key')");

        // Every class in one key, in SQLite's own order: numbers, texts, blobs.
        TestDatabase.Execute(connection, "CREATE TABLE every_class (k PRIMARY KEY NOT NULL, v)");
        TestDatabase.Execute(connection, "INSERT INTO every_class VALUES (1, 'int'), (2.5, 'real'), (3, 'int again'), ('a', 'text'), ('b', 'text again'), (X'01', 'blob'), (X'02', 'blob again')");

        // A TEXT PRIMARY KEY that is not NOT NULL: SQLite lets it hold any number of NULLs.
        TestDatabase.Execute(connection, "CREATE TABLE nullable_key (code TEXT PRIMARY KEY, parent INTEGER REFERENCES o (id), note TEXT)");
        TestDatabase.Execute(connection, "INSERT INTO nullable_key VALUES (NULL, 1, 'null key one'), (NULL, NULL, 'null key two'), ('', 1, 'empty key'), ('a', NULL, 'plain a'), ('b', 1, 'plain b')");

        // A foreign key whose far end is no key: a parent with no declared key, and a key of another width.
        TestDatabase.Execute(connection, "CREATE TABLE no_key_parent (x)");
        TestDatabase.Execute(connection, "CREATE TABLE ch (pid REFERENCES no_key_parent, ok INTEGER REFERENCES o (id))");
        TestDatabase.Execute(connection, "INSERT INTO ch VALUES (1, 1)");
        TestDatabase.Execute(connection, "CREATE TABLE q (a PRIMARY KEY)");
        TestDatabase.Execute(connection, "CREATE TABLE wide (x, y, FOREIGN KEY (x, y) REFERENCES q)");
        TestDatabase.Execute(connection, "INSERT INTO wide VALUES (1, 2)");
        TestDatabase.Execute(connection, "CREATE TABLE mixed_case_to (ID INTEGER PRIMARY KEY)");
        TestDatabase.Execute(connection, "CREATE TABLE pointing (pid INTEGER REFERENCES mixed_case_to (id))");

        // A real index called pk_t beside the row id's.
        TestDatabase.Execute(connection, "CREATE INDEX pk_t ON t (x)");
    }

    private IDatabaseSettings Settings => host.GetRequiredService<IDatabaseSettings>();

    private SqliteDatabase Database => new("typed", TestDatabase.HostString(path), null);

    public void Dispose()
    {
        host.Dispose();
        folder.Dispose();
    }

    private static TableRowListSpec Spec(
        string table,
        IReadOnlyList<TableRowColumnRead> columns,
        TableRowPagingMode paging,
        IReadOnlyList<string>? key = null,
        bool locator = false,
        bool descending = false,
        TableRowCursor? cursor = null,
        int pageSize = 10) =>
        new()
        {
            Schema = "main",
            Name = table,
            Columns = columns,
            Paging = paging,
            KeyColumns = key ?? [],
            SelectLocator = locator,
            Descending = descending,
            Cursor = cursor,
            PageSize = pageSize,
        };

    private async Task<T> InAsync<T>(Func<SqliteRowSource, IDatabaseRowTransaction, Task<T>> work)
    {
        SqliteRowSource source = new(Settings);
        await using IDatabaseRowSession session = source.Begin(Database);
        return await session.InTransactionAsync(500, null, (transaction, token) => work(source, transaction), Token);
    }

    private Task<RowPageRead> PageAsync(TableRowListSpec spec) => InAsync((source, transaction) => transaction.ReadRowsAsync(source.BuildList(spec), TableRowCaps.List, Token));

    private Task<RowPageRead> OpenAsync(string table, IReadOnlyList<TableRowColumnRead> columns, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator = null) =>
        InAsync((source, transaction) => transaction.ReadRowsAsync(source.BuildRow("main", table, columns, keyColumns, keyValues, locator, TableRowCaps.Detail), TableRowCaps.Detail, Token));

    /// <summary>Walks a keyed table to its end in pages of <paramref name="pageSize" />, the way the service does: the cursor is the last row kept.</summary>
    private async Task<List<TableRow>> WalkAsync(string table, IReadOnlyList<TableRowColumnRead> columns, string key, int pageSize, bool descending = false)
    {
        List<TableRow> seen = [];
        TableRowCursor? cursor = null;

        for (int page = 0; page < 500; page++)
        {
            RowPageRead read = await PageAsync(Spec(table, columns, TableRowPagingMode.Key, [key], descending: descending, cursor: cursor, pageSize: pageSize));
            List<TableRow> kept = [.. read.Rows.Take(pageSize)];
            seen.AddRange(kept);

            if (read.Rows.Count <= pageSize)
            {
                return seen;
            }

            cursor = new TableRowCursor(null, descending, null, [kept[^1].Key![key]]);
        }

        throw new InvalidOperationException("The walk of " + table + " did not end: Next repeats a page.");
    }

    private static readonly TableRowColumnRead[] KV = [new("k", string.Empty), new("v", string.Empty)];

    // ---------------------------------------------------------------------------------------------------
    // F1: a key carries its storage class
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Text_ids_in_a_column_with_no_type_are_walked_to_the_end_and_every_row_opens_itself()
    {
        TableRowColumnRead[] columns = [new("id", string.Empty), new("v", string.Empty)];

        List<TableRow> walked = await WalkAsync("text_ids", columns, "id", pageSize: 25);

        walked.Should().HaveCount(60);
        walked.Select(static x => x.Key!["id"]).Should().OnlyHaveUniqueItems("Next never repeats a page");
        walked.Select(static x => x.Key!["id"]).Should().OnlyContain(static x => x.StartsWith("t:", StringComparison.Ordinal));

        foreach (TableRow row in walked)
        {
            RowPageRead one = await OpenAsync("text_ids", columns, ["id"], [row.Key!["id"]]);
            one.Rows.Should().ContainSingle().Which.Cells[1].Text.Should().Be(row.Cells[1].Text, "the key " + row.Key["id"] + " opens its own row");
        }

        List<TableRow> backwards = await WalkAsync("text_ids", columns, "id", pageSize: 25, descending: true);
        backwards.Select(static x => x.Key!["id"]).Should().OnlyHaveUniqueItems().And.HaveCount(60);
        backwards.Select(static x => x.Key!["id"]).Should().Equal(walked.Select(static x => x.Key!["id"]).Reverse());
    }

    [Fact]
    public async Task A_column_holding_both_text_5_and_integer_5_opens_the_row_that_was_clicked()
    {
        RowPageRead page = await PageAsync(Spec("mixed", KV, TableRowPagingMode.Key, ["k"], pageSize: 50));

        page.Rows.Select(static x => x.Key!["k"]).Should().BeEquivalentTo("i:5", "t:5", "r:5.5", "r:0.30000000000000004", "t:x'00ff'", "b:00FF");

        foreach (TableRow row in page.Rows)
        {
            RowPageRead one = await OpenAsync("mixed", KV, ["k"], [row.Key!["k"]]);
            one.Rows.Should().ContainSingle(because: row.Key!["k"] + " opens one row").Which.Cells[1].Text.Should().Be(row.Cells[1].Text);
        }

        (await OpenAsync("mixed", KV, ["k"], ["t:5"])).Rows.Single().Cells[1].Text.Should().Be("the text");
        (await OpenAsync("mixed", KV, ["k"], ["i:5"])).Rows.Single().Cells[1].Text.Should().Be("the integer");
    }

    [Fact]
    public async Task A_whole_real_a_real_that_sqlite_prints_short_and_a_text_shaped_like_a_blob_are_each_found()
    {
        RowPageRead whole = await PageAsync(Spec("five_point_oh", KV, TableRowPagingMode.Key, ["k"]));
        whole.Rows.Single().Key!["k"].Should().Be("r:5");
        (await OpenAsync("five_point_oh", KV, ["k"], ["r:5"])).Rows.Should().ContainSingle();

        (await OpenAsync("mixed", KV, ["k"], ["r:0.30000000000000004"])).Rows.Single().Cells[1].Text.Should().Be("the long real");
        (await OpenAsync("mixed", KV, ["k"], ["r:0.3"])).Rows.Should().BeEmpty("a key keeps every digit of a real, so 0.3 is another number");

        TableRowColumnRead[] columns = [new("code", "TEXT"), new("v", string.Empty)];
        RowPageRead blobby = await PageAsync(Spec("blobby_text", columns, TableRowPagingMode.Key, ["code"]));
        blobby.Rows.Select(static x => x.Key!["code"]).Should().Equal("t:b:00", "t:x'00'");

        foreach (TableRow row in blobby.Rows)
        {
            (await OpenAsync("blobby_text", columns, ["code"], [row.Key!["code"]])).Rows.Should().ContainSingle().Which.Cells[1].Text.Should().Be(row.Cells[1].Text);
        }
    }

    [Fact]
    public async Task A_walk_across_every_storage_class_in_either_direction_drops_and_repeats_nothing()
    {
        List<TableRow> up = await WalkAsync("every_class", KV, "k", pageSize: 1);
        up.Select(static x => x.Key!["k"]).Should().Equal("i:1", "r:2.5", "i:3", "t:a", "t:b", "b:01", "b:02");

        List<TableRow> down = await WalkAsync("every_class", KV, "k", pageSize: 2, descending: true);
        down.Select(static x => x.Key!["k"]).Should().Equal(up.Select(static x => x.Key!["k"]).Reverse());

        foreach (TableRow row in up)
        {
            (await OpenAsync("every_class", KV, ["k"], [row.Key!["k"]])).Rows.Should().ContainSingle().Which.Cells[1].Text.Should().Be(row.Cells[1].Text);
        }
    }

    [Fact]
    public async Task A_sort_value_of_every_class_is_a_cursor_that_continues_the_walk()
    {
        TableRowColumnRead[] columns = [new("k", string.Empty), new("v", string.Empty)];

        // Sorted by k, with the row id as the tiebreak: the cursor carries the sort value's class.
        List<string?> sortValues = [];
        List<string> seen = [];
        TableRowCursor? cursor = null;

        for (int page = 0; page < 20; page++)
        {
            TableRowListSpec spec = Spec("every_class", columns, TableRowPagingMode.Locator, locator: true, cursor: cursor, pageSize: 2) with { SortColumn = "k" };
            RowPageRead read = await PageAsync(spec);
            List<TableRow> kept = [.. read.Rows.Take(2)];
            seen.AddRange(kept.Select(static x => x.Cells[1].Text));
            sortValues.AddRange(read.SortValues.Take(2));

            if (read.Rows.Count <= 2)
            {
                break;
            }

            cursor = new TableRowCursor("k", false, read.SortValues[1], [kept[^1].Locator!], IsLocator: true);
        }

        seen.Should().HaveCount(7).And.OnlyHaveUniqueItems();
        sortValues.Should().OnlyContain(static x => x != null && x.Length > 2 && x[1] == ':');
    }

    [Fact]
    public void A_value_from_an_earlier_form_or_typed_by_hand_is_refused_where_it_arrives()
    {
        SqliteEngine engine = SqliteEngine.Instance;
        DatabaseRowKey rowKey = new(DatabaseRowKeySource.PrimaryKey, "pk", ["id"]);
        RowLocator locator = SqliteEngine.RowId;

        // The key and the cursor values P204C wrote (bare text) are no keys.
        foreach (string old in new[] { "5", "x'00ff'", "hello", "", "i:five", "z:1" })
        {
            engine.IsKeyValue(old).Should().BeFalse(old);
            TableRowService.KeyOf(rowKey, null, new Dictionary<string, string> { ["id"] = old }, allowLocator: false, engine.IsQuotable, engine.IsKeyValue).Should().BeNull(old);
        }

        TableRowService.KeyOf(rowKey, null, new Dictionary<string, string> { ["id"] = "i:5" }, allowLocator: false, engine.IsQuotable, engine.IsKeyValue)!.Values.Should().Equal("i:5");
        TableRowService.KeyOf(null, locator, new Dictionary<string, string> { ["rowid"] = "5" }, allowLocator: true, engine.IsQuotable, engine.IsKeyValue).Should().BeNull();
        TableRowService.KeyOf(null, locator, new Dictionary<string, string> { ["rowid"] = "i:5" }, allowLocator: true, engine.IsQuotable, engine.IsKeyValue)!.Locator.Should().Be("i:5");
    }

    [Theory]
    [InlineData("i:5", "5", false)]
    [InlineData("r:2.5", "2.5", false)]
    [InlineData("t:hello", "hello", false)]
    [InlineData("t:5", "5", true)]
    [InlineData("t:2.5", "2.5", true)]
    [InlineData("t:x'00ff'", "x'00ff'", true)]
    [InlineData("b:00FF", "x'00FF'", false)]
    public void A_key_is_shown_as_its_value_and_a_text_that_reads_as_a_number_is_quoted_in_a_filter(string key, string shown, bool quote)
    {
        KeyPresentation presentation = SqliteEngine.Instance.PresentKey(key);

        presentation.Text.Should().Be(shown);
        presentation.Quote.Should().Be(quote);
    }

    [Fact]
    public void A_filter_made_from_a_key_finds_that_key_back_whatever_its_class()
    {
        // The filter text a link writes is read by the grammar and bound by what it parsed: 5 the number, "5" the text.
        foreach ((string key, Type bound) in new[] { ("i:5", typeof(long)), ("t:5", typeof(string)), ("r:2.5", typeof(double)), ("t:hello", typeof(string)), ("b:00FF", typeof(byte[])) })
        {
            KeyPresentation shown = SqliteEngine.Instance.PresentKey(key);
            string filter = RowFilterGrammar.Format("k", RowFilterOperator.Equal, shown.Text, shown.Quote);

            RowFilterParse parse = RowFilterGrammar.Parse(filter, [Column("k")], SqliteText.Instance);

            parse.Errors.Should().BeEmpty(filter);
            RowFilterTerm term = parse.Terms.Single();
            SqliteValues.BindFilter(term.Value!, term.ValueQuoted).Should().BeOfType(bound, filter);
        }
    }

    [Fact]
    public async Task A_filter_by_a_text_that_looks_like_a_number_finds_the_text_and_one_by_the_number_finds_the_number()
    {
        TableRowColumnRead[] columns = KV;

        async Task<string[]> Find(string filter)
        {
            RowFilterParse parse = RowFilterGrammar.Parse(filter, [Column("k"), Column("v")], SqliteText.Instance);
            parse.Errors.Should().BeEmpty(filter);
            RowPageRead page = await PageAsync(Spec("mixed", columns, TableRowPagingMode.Key, ["k"], pageSize: 50) with { Filter = parse.Terms });
            return [.. page.Rows.Select(static x => x.Cells[1].Text)];
        }

        (await Find("k = 5")).Should().Equal("the integer");
        (await Find("k = \"5\"")).Should().Equal("the text");
        (await Find("k = 5.5")).Should().Equal("the real");
        (await Find("k = x'00ff'")).Should().Equal("the blob");
        (await Find("k = \"x'00ff'\"")).Should().Equal("looks like a blob");
    }

    [Fact]
    public void A_cell_becomes_the_key_of_the_value_it_shows_so_a_link_from_a_column_that_is_no_key_names_the_value()
    {
        SqliteEngine engine = SqliteEngine.Instance;

        engine.KeyFromCell(new SqlCell("5", SqlCellKind.Number, false, 1)).Should().Be("i:5");
        engine.KeyFromCell(new SqlCell("2.5", SqlCellKind.Number, false, 3)).Should().Be("r:2.5");
        engine.KeyFromCell(new SqlCell("5", SqlCellKind.Text, false, 1)).Should().Be("t:5", "a text is a text whatever it looks like");
        engine.KeyFromCell(new SqlCell("1", SqlCellKind.Boolean, false, 1)).Should().Be("i:1");
        engine.KeyFromCell(new SqlCell("x'cafe' (2 bytes)", SqlCellKind.Binary, false, 2)).Should().BeNull("a blob's cell shows its first bytes, never the value");
        engine.KeyFromCell(SqlCell.Null).Should().BeNull();
    }

    private static DatabaseColumnInfo Column(string name) =>
        new(name, 1, string.Empty, true, null, DatabaseIdentityKind.None, false, true, null, true);

    // ---------------------------------------------------------------------------------------------------
    // F2: a primary key that can hold NULL is no row key
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_nullable_primary_key_is_no_row_key_a_not_null_one_a_without_rowid_one_and_the_rowid_alias_are()
    {
        SqliteCatalogSource source = new(Settings);

        async Task<DatabaseRowKey?> KeyOfAsync(string table) =>
            DatabaseObjectAssembler.RowKey((await source.ReadRelationAsync(Database, "main", table, Token))!);

        (await KeyOfAsync("nullable_key")).Should().BeNull("a TEXT PRIMARY KEY holds any number of NULLs in a table with a row id");
        (await KeyOfAsync("text_ids")).Should().BeNull("an untyped primary key can be NULL too");
        (await KeyOfAsync("blobby_text"))!.Columns.Should().Equal("code");
        (await KeyOfAsync("every_class"))!.Columns.Should().Equal("k");
        (await KeyOfAsync("t"))!.Columns.Should().Equal("id");
    }

    [Fact]
    public async Task The_pages_note_says_that_a_primary_key_may_hold_null_and_not_that_there_is_none()
    {
        SqliteCatalogSource source = new(Settings);

        async Task<string?> NoteOfAsync(string table)
        {
            CatalogRelation relation = (await source.ReadRelationAsync(Database, "main", table, Token))!.Relation;

            return TableRowService.Plan(
                relation, [], null, TableRowPagingPreference.Keyset, null, false, SqliteRowSource.Walk, SqliteEngine.Instance, SqliteText.Instance).Note;
        }

        (await NoteOfAsync("nullable_key")).Should().StartWith("Its primary key may hold NULL, so it pages by physical position (rowid). VACUUM ");
        (await NoteOfAsync("no_key_parent")).Should().StartWith("No key, so it pages by physical position (rowid). VACUUM ");
    }

    [Fact]
    public async Task Rows_with_a_null_key_and_an_empty_key_are_all_listed_and_each_opens_as_itself_in_both_directions()
    {
        TableRowColumnRead[] columns = [new("code", "TEXT"), new("parent", "INTEGER"), new("note", "TEXT")];
        SqliteCatalogSource source = new(Settings);
        CatalogRelation relation = (await source.ReadRelationAsync(Database, "main", "nullable_key", Token))!.Relation;
        SqliteEngine.Instance.LocatorFor(relation).Should().BeSameAs(SqliteEngine.RowId);
        SqliteEngine.RowId.OpensRows.Should().BeTrue();

        async Task<List<TableRow>> Walk(bool descending)
        {
            List<TableRow> seen = [];
            TableRowCursor? cursor = null;

            for (int page = 0; page < 20; page++)
            {
                RowPageRead read = await PageAsync(Spec("nullable_key", columns, TableRowPagingMode.Locator, locator: true, descending: descending, cursor: cursor, pageSize: 2));
                List<TableRow> kept = [.. read.Rows.Take(2)];
                seen.AddRange(kept);

                if (read.Rows.Count <= 2)
                {
                    return seen;
                }

                cursor = new TableRowCursor(null, descending, null, [kept[^1].Locator!], IsLocator: true);
            }

            throw new InvalidOperationException("the walk did not end");
        }

        List<TableRow> up = await Walk(descending: false);
        List<TableRow> down = await Walk(descending: true);

        up.Select(static x => x.Cells[2].Text).Should().Equal("null key one", "null key two", "empty key", "plain a", "plain b");
        down.Select(static x => x.Cells[2].Text).Should().Equal(up.Select(static x => x.Cells[2].Text).Reverse(), "nothing drops out of a descending walk");
        up.Should().OnlyContain(static x => x.Key == null && x.Locator != null);

        foreach (TableRow row in up)
        {
            RowPageRead one = await OpenAsync("nullable_key", columns, [], [], row.Locator);
            one.Rows.Should().ContainSingle().Which.Cells[2].Text.Should().Be(row.Cells[2].Text, "the row id " + row.Locator + " opens its own row");
        }

        // The two NULL-key rows are told apart by their row ids, the empty key is its own row.
        (await OpenAsync("nullable_key", columns, [], [], up[0].Locator)).Rows.Single().Cells[0].Kind.Should().Be(SqlCellKind.Null);
        (await OpenAsync("nullable_key", columns, [], [], up[2].Locator)).Rows.Single().Cells[0].Text.Should().BeEmpty();
    }

    [Fact]
    public async Task The_references_of_a_row_opened_by_its_row_id_read_that_row_by_its_row_id()
    {
        SqliteRowSource source = new(Settings);
        await using IDatabaseRowSession session = source.Begin(Database);
        RowPageRead listed = await session.InTransactionAsync(
            500,
            null,
            (transaction, token) => transaction.ReadRowsAsync(
                source.BuildList(Spec("nullable_key", [new("note", "TEXT")], TableRowPagingMode.Locator, locator: true)),
                TableRowCaps.List,
                token),
            Token);

        Dictionary<string, string?> parents = [];

        foreach (TableRow row in listed.Rows)
        {
            IReadOnlyDictionary<string, string?>? read = await session.InTransactionAsync(
                500,
                null,
                (transaction, token) => transaction.ReadKeyAsync(source.BuildKeyRead("main", "nullable_key", [], [], ["parent"], row.Locator), ["parent"], token),
                Token);

            read.Should().NotBeNull(because: "the row id " + row.Locator + " names a row");
            parents[row.Cells[0].Text] = read!["parent"];
        }

        parents.Should().Equal(new Dictionary<string, string?>
        {
            ["null key one"] = "i:1",
            ["null key two"] = null,
            ["empty key"] = "i:1",
            ["plain a"] = null,
            ["plain b"] = "i:1",
        });
    }

    [Fact]
    public void A_row_is_opened_by_its_locator_only_where_the_engine_says_so_and_a_keyed_row_by_its_key()
    {
        SqliteEngine engine = SqliteEngine.Instance;
        DatabaseRowKey rowKey = new(DatabaseRowKeySource.PrimaryKey, "pk", ["id"]);

        // A key wins where there is one; the locator stands in only where there is none.
        TableRowService.KeyOf(rowKey, SqliteEngine.RowId, new Dictionary<string, string> { ["rowid"] = "i:5" }, allowLocator: true, engine.IsQuotable, engine.IsKeyValue).Should().BeNull();
        TableRowService.KeyOf(null, SqliteEngine.RowId, new Dictionary<string, string> { ["rowid"] = "i:5" }, allowLocator: false, engine.IsQuotable, engine.IsKeyValue).Should().BeNull();
        TableRowService.KeyOf(null, SqliteEngine.RowId, new Dictionary<string, string> { ["rowid"] = "i:5" }, allowLocator: true, engine.IsQuotable, engine.IsKeyValue)!.Locator.Should().Be("i:5");
    }

    // ---------------------------------------------------------------------------------------------------
    // F4: a key whose far end cannot be resolved
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_key_whose_referenced_columns_cannot_be_resolved_names_none_and_every_other_key_of_the_table_is_still_there()
    {
        SqliteCatalogSource source = new(Settings);
        CatalogRelationDetail ch = (await source.ReadRelationAsync(Database, "main", "ch", Token))!;

        CatalogForeignKey noKey = ch.ForeignKeys.Items.Single(static x => x.Columns.SequenceEqual(["pid"]));
        noKey.LinkedTable.Should().Be("no_key_parent");
        noKey.LinkedColumns.Should().BeEmpty("a parent with no declared key has no key to follow");

        CatalogForeignKey fine = ch.ForeignKeys.Items.Single(static x => x.Columns.SequenceEqual(["ok"]));
        fine.LinkedColumns.Should().Equal("id");

        CatalogForeignKey wide = (await source.ReadRelationAsync(Database, "main", "wide", Token))!.ForeignKeys.Items.Single(static x => x.Table == "wide");
        wide.Columns.Should().Equal("x", "y");
        wide.LinkedColumns.Should().BeEmpty("two columns point at a key of one");

        PhysicalForeignKeyRead physical = await source.ReadForeignKeysAsync(Database, ["main"], 1000, Token);
        physical.Keys.Single(static x => x.Table == "wide").LinkedColumns.Should().BeEmpty();
    }

    [Fact]
    public async Task A_referenced_column_is_spelled_as_the_parent_spells_it()
    {
        SqliteCatalogSource source = new(Settings);
        CatalogRelationDetail pointing = (await source.ReadRelationAsync(Database, "main", "pointing", Token))!;

        pointing.ForeignKeys.Items.Single(static x => x.Table == "pointing").LinkedColumns.Should().Equal(["ID"], "the key said id, the parent has ID: the browser compares names exactly");
    }

    // ---------------------------------------------------------------------------------------------------
    // F5: the row id's index
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_row_ids_index_is_named_where_no_index_of_the_table_can_be()
    {
        SqliteCatalogSource source = new(Settings);
        CatalogRelationDetail t = (await source.ReadRelationAsync(Database, "main", "t", Token))!;

        t.Indexes.Select(static x => x.Name).Should().Contain("pk_t", "a real index of that name").And.Contain("sqlite_studio_pk_t");
        t.Indexes.Select(static x => x.Name).Should().OnlyHaveUniqueItems();
        t.Indexes.Single(static x => x.IsPrimary).Name.Should().Be("sqlite_studio_pk_t");
        t.Indexes.Single(static x => x.IsPrimary).ShownName.Should().Be("the table's row id", "the name is the studio's own, which nobody could find in the database");
        t.Indexes.Where(static x => !x.IsPrimary).Should().OnlyContain(static x => x.ShownName == null);
        TableRowService.IndexVerdict(t, "id", Settings.Text).Should().Be((IndexVerdictLevel.Green, "id is the table's row id."));
        t.Indexes.Single(static x => x.Name == "pk_t").IsPrimary.Should().BeFalse();

        Func<Task> createOne = () => Task.Run(() =>
        {
            using SqliteConnection connection = new(TestDatabase.HostString(path));
            connection.Open();
            TestDatabase.Execute(connection, "CREATE INDEX sqlite_studio_pk_t ON t (x)");
        });

        (await Assert.ThrowsAsync<SqliteException>(createOne)).Message.Should().Contain("reserved");
    }

    // ---------------------------------------------------------------------------------------------------
    // F9: the nits that can be tested here
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_definition_built_from_names_quotes_them_so_a_column_with_a_comma_is_one_column()
    {
        SqliteCatalogQueries.KeyDefinition("PRIMARY KEY", ["a, b"]).Should().Be("PRIMARY KEY (\"a, b\")");
        SqliteCatalogQueries.KeyDefinition("UNIQUE", ["a\"b", null]).Should().Be("UNIQUE (\"a\"\"b\", (expression))");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_trigger_whose_header_cannot_be_read_says_unknown_and_never_a_guess()
    {
        CatalogTrigger trigger = SqliteCatalogSource.Trigger(new SqliteTriggerRow("odd", "t", "this is not a trigger"));

        trigger.Timing.Should().Be("unknown");
        trigger.Events.Should().Equal("unknown");
        await Task.CompletedTask;
    }
}
