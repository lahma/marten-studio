using System.Diagnostics;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;

namespace DataStudio.Firebird.Integration.Tests.Rows;

/// <summary>
/// The row pages against the server, through the kit's row service: every type in a grid cell, a row page, a cell page and a key; keyset walks over composite keys, nulls,
/// quoted names and a table with no key; what the reach check keeps from being read; and the pages of a table of a million rows.
/// </summary>
public abstract partial class RowTests(FirebirdServer server)
{
    private const string Schema = "PUBLIC";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------------------------
    // Every type.

    [FirebirdFact]
    public async Task Every_type_reads_in_a_grid_cell_on_the_row_page_and_on_the_cell_page()
    {
        TestDatabase database = await server.CreateDatabaseAsync("types");
        List<TypedColumn> columns = EveryType(server.Major);
        await CreateAllTypesAsync(database.Owner, columns);
        await FirebirdServer.ExecuteAsync(database.Owner, "grant select on ALL_TYPES to user " + FirebirdServer.Reader);

        foreach (string login in new[] { database.Owner, database.Reader })
        {
            await using RowStudio studio = await RowStudio.OpenAsync(login);
            Dictionary<string, string> key = new() { ["ID"] = "1" };

            TableRowPage page = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "ALL_TYPES", new TableRowRequest(), Token);
            page.Error.Should().BeNull();
            page.State.Should().Be(TableRowPageState.Loaded);
            page.Rows.Should().HaveCount(2);
            Dictionary<string, string> grid = page.Columns.Select((x, i) => (x.Name, page.Rows[0].Cells[i].Text)).ToDictionary(x => x.Name, x => x.Text);

            TableRowDetail detail = await studio.Rows.GetRowAsync(studio.Scope, Schema, "ALL_TYPES", key, Token);
            detail.Error.Should().BeNull();
            detail.Found.Should().BeTrue();
            Dictionary<string, string> row = detail.Columns.Select((x, i) => (x.Name, detail.Cells[i].Text)).ToDictionary(x => x.Name, x => x.Text);

            foreach ((string column, _, _, string shown) in columns)
            {
                grid[column].Should().Be(shown, "the grid cell of " + column);
                row[column].Should().Be(shown, "the row page's cell of " + column);

                TableCellValue cell = await studio.Rows.GetCellAsync(studio.Scope, Schema, "ALL_TYPES", key, column, Token);
                cell.Error.Should().BeNull("the cell page of " + column);
                cell.Found.Should().BeTrue();
                cell.IsNull.Should().BeFalse();

                if (cell.Bytes is null)
                {
                    cell.Text.Should().NotBeNullOrEmpty("the cell page of " + column);
                }
            }

            grid["ARR"].Should().Be("array, not read");
            row["ARR"].Should().Be("array, not read");
            (await studio.Rows.GetCellAsync(studio.Scope, Schema, "ALL_TYPES", key, "ARR", Token)).Text.Should().Be("array, not read");

            page.Rows[1].Cells.Skip(1).Should().OnlyContain(static x => x.Kind == SqlCellKind.Null, "a row of NULLs, the array with it");
        }
    }

    /// <summary>One column of the table of every type: its declaration, the literal its row is given and what the row pages show of it.</summary>
    private sealed record TypedColumn(string Column, string Type, string Literal, string Shown);

    private static List<TypedColumn> EveryType(int major)
    {
        List<TypedColumn> columns =
        [
            new("SM", "smallint", "-32768", "-32768"),
            new("BI", "bigint", "9223372036854775807", "9223372036854775807"),
            new("NUM", "numeric(18,4)", "-99999999999999.9999", "-99999999999999.9999"),
            new("NZ", "numeric(9,2)", "12.50", "12.50"),
            new("FL", "float", "1.5", "1.5"),
            new("DB", "double precision", "0.30000000000000004", "0.30000000000000004"),
            new("BO", "boolean", "true", "TRUE"),
            new("DT", "date", "'2000-02-29'", "2000-02-29"),
            new("TM", "time", "'23:59:59.9999'", "23:59:59.9999"),
            new("TS", "timestamp", "'2026-12-23 10:20:30.1234'", "2026-12-23 10:20:30.1234"),
            new("CH", "char(6)", "'ab'", "ab"),
            new("VC", "varchar(40)", "'ä € o''brien'", "ä € o'brien"),
            new("WIN", "varchar(20) character set WIN1252", "'Ärger €'", "Ärger €"),
            new("NO_ASCII", "varchar(20) character set NONE", "cast(x'616263' as varchar(3) character set octets)", "abc"),
            new("NO_BYTES", "varchar(20) character set NONE", "cast(x'C4D6' as varchar(2) character set octets)", "x'c4d6' (2 bytes) not valid UTF8: FirebirdOptions.NoneCharacterSet names how to read it"),
            new("UU", "char(16) character set octets", "x'00112233445566778899AABBCCDDEEFF'", "00112233-4455-6677-8899-aabbccddeeff (x'00112233445566778899AABBCCDDEEFF')"),
            new("OC", "varchar(16) character set octets", "x'0102'", "x'0102' (2 bytes)"),
            new("TB", "blob sub_type text", "'blob text ä'", "blob text ä"),
            new("BB", "blob sub_type binary", "x'00FF10'", "x'00ff10' (3 bytes)"),
        ];

        if (major >= 4)
        {
            columns.AddRange(
            [
                new("N38", "numeric(38,4)", "-1234567890123456789012345678901234.5678", "-1234567890123456789012345678901234.5678"),
                new("I128", "int128", "170141183460469231731687303715884105727", "170141183460469231731687303715884105727"),
                new("DF", "decfloat(34)", "cast('1.234567890123456789012345678901234E-6000' as decfloat(34))", "1.234567890123456789012345678901234E-6000"),
                new("TMZ", "time with time zone", "'12:00:00.0000 +02:00'", "12:00:00.0000 +02:00"),
                new("TSZ", "timestamp with time zone", "'2026-06-01 12:00:00.0000 Europe/Helsinki'", "2026-06-01 12:00:00.0000 Europe/Helsinki"),
            ]);
        }

        return columns;
    }

    /// <summary><c>ALL_TYPES</c>: row 1 with a value of every column and an array, row 2 of NULLs.</summary>
    private static async Task CreateAllTypesAsync(string owner, List<TypedColumn> columns)
    {
        await FirebirdServer.ExecuteAsync(
            owner,
            "create table ALL_TYPES (ID int not null primary key, ARR integer [0:2], " + string.Join(", ", columns.Select(static x => x.Column + " " + x.Type)) + ")");
        await FirebirdServer.ExecuteAsync(
            owner,
            "insert into ALL_TYPES (ID, " + string.Join(", ", columns.Select(static x => x.Column)) + ") values (1, " + string.Join(", ", columns.Select(static x => x.Literal)) + ")");
        await FirebirdServer.ExecuteAsync(owner, "insert into ALL_TYPES (ID) values (2)");
        await SetArrayAsync(owner);
    }

    [FirebirdFact]
    public async Task The_row_page_and_the_console_show_a_value_of_every_type_alike()
    {
        TestDatabase database = await server.CreateDatabaseAsync("alike");
        List<TypedColumn> columns = EveryType(server.Major);
        await CreateAllTypesAsync(database.Owner, columns);
        string[] names = [.. columns.Select(static x => x.Column), "ARR"];

        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);
        TableRowDetail detail = await studio.Rows.GetRowAsync(studio.Scope, Schema, "ALL_TYPES", new Dictionary<string, string> { ["ID"] = "1" }, Token);
        detail.Error.Should().BeNull();
        Dictionary<string, string> row = detail.Columns.Select((x, i) => (x.Name, detail.Cells[i].Text)).ToDictionary(x => x.Name, x => x.Text);

        await using ConsoleHost host = await ConsoleHost.CreateAsync(database.Owner);

        // 3.0's provider cannot read a VARCHAR(16) of OCTETS that holds other than sixteen bytes; the console's own words say to cast it so.
        IEnumerable<string> selected = names.Select(x => server.Major < 4 && x == "OC" ? "cast(OC as varchar(17) character set octets)" : x);
        SqlConsoleResult result = await host.RunAsync("select " + string.Join(", ", selected) + " from ALL_TYPES where ID = 1", cancellationToken: Token);
        result.Error.Should().BeNull();

        string[] differ =
        [
            .. names.Select((name, i) => (name, Console: result.Rows[0][i].Text))
                .Where(x => !string.Equals(row[x.name], x.Console, StringComparison.Ordinal))
                .Select(x => x.name + ": the row page shows [" + row[x.name] + "], the console [" + x.Console + "]"),
        ];

        // Known, and left as they are: the console shows what the provider hands over, and the row page asks for each column by what it is. From 4.0 the server writes the
        // exact and the zoned values for both.
        List<string> known =
        [
            "CH: the row page shows [ab], the console [ab    ]",
            "NO_BYTES: the row page shows [x'c4d6' (2 bytes) not valid UTF8: FirebirdOptions.NoneCharacterSet names how to read it], the console [\uFFFD\uFFFD]",
            "UU: the row page shows [00112233-4455-6677-8899-aabbccddeeff (x'00112233445566778899AABBCCDDEEFF')], the console [00112233-4455-6677-8899-aabbccddeeff]",
            "ARR: the row page shows [array, not read], the console [(array, not read)]",
        ];

        if (server.Major < 4)
        {
            // On 3.0 the provider hands over a NUMERIC as a number, which drops the zeros it ends in (the guide says so).
            known.Insert(0, "NZ: the row page shows [12.50], the console [12.5]");
        }

        differ.Should().Equal(known);
    }

    private static async Task SetArrayAsync(string connectionString)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using FbCommand command = new("update ALL_TYPES set ARR = @a where ID = 1", connection);
        command.Parameters.Add("@a", FbDbType.Array).Value = new[] { 1, 2, 3 };
        await command.ExecuteNonQueryAsync();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Every type as a key.

    [FirebirdFact]
    public async Task Every_type_is_a_key_that_pages_opens_its_row_and_its_cell_and_is_followed_from_a_child()
    {
        TestDatabase database = await server.CreateDatabaseAsync("keys");
        List<(string Type, string[] Values)> keys =
        [
            ("smallint", ["-32768", "-1", "0", "7", "32767"]),
            ("integer", ["-2147483648", "0", "1", "42", "2147483647"]),
            // Not the type's smallest value: beside 0, Firebird 5.0.4's own index loses it from a strict comparison (K < 0 finds nothing; 3.0 and 4.0 find it).
            ("bigint", ["-9223372036854775807", "0", "5", "7", "9223372036854775807"]),
            ("numeric(18,4)", ["-99999999999999.9999", "0", "0.0001", "1.5", "99999999999999.9999"]),
            ("float", ["-1.5", "0", "0.1", "3.14159", "3.4e38"]),
            ("double precision", ["-1.7976931348623157e308", "0", "0.1", "0.30000000000000004", "1e-300"]),
            ("boolean", ["false", "true"]),
            ("date", ["'0001-01-01'", "'1858-11-17'", "'2000-02-29'", "'2026-12-23'", "'9999-12-31'"]),
            ("time", ["'00:00:00.0000'", "'00:00:00.0001'", "'12:30:00.1234'", "'23:59:59.0000'", "'23:59:59.9999'"]),
            ("timestamp", ["'0001-01-01 00:00:00'", "'1900-01-01 00:00:00'", "'2026-12-23 10:00:00.0001'", "'2026-12-23 10:00:00.0002'", "'9999-12-31 23:59:59.9999'"]),
            ("char(6)", ["'A'", "'Z'", "'a'", "'ab'", "'ä'"]),
            ("varchar(40)", ["''", "'A'", "'a b'", "'ä€'", "'o''brien'"]),
            ("varchar(20) character set WIN1252", ["'A'", "'Ä'", "'ö'", "'€'", "'ÿ'"]),
            ("varchar(20) character set NONE", ["'abc'", "cast(x'C4D6' as varchar(2) character set octets)", "cast(x'C3A4' as varchar(2) character set octets)", "cast(x'FF' as varchar(1) character set octets)", "'x''41'''"]),
            ("char(16) character set octets", ["x'00000000000000000000000000000001'", "x'00112233445566778899AABBCCDDEEFF'", "x'20202020202020202020202020202020'", "x'41414141414141414141414141414141'", "x'FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF'"]),
            ("varchar(16) character set octets", ["x'00'", "x'01'", "x'0102'", "x'41'", "x'FF00'"]),
        ];

        if (server.Major >= 4)
        {
            keys.AddRange(
            [
                ("numeric(38,4)", ["-1234567890123456789012345678901234.5678", "0", "0.0001", "0.0002", "1234567890123456789012345678901234.5678"]),
                ("int128", ["-170141183460469231731687303715884105728", "0", "1", "2", "170141183460469231731687303715884105727"]),
                ("decfloat(34)", ["cast('-9.999999999999999999999999999999999E6144' as decfloat(34))", "0", "cast('1E-6000' as decfloat(34))", "cast('1.234567890123456789012345678901234' as decfloat(34))", "cast('1E+6000' as decfloat(34))"]),
                ("time with time zone", ["'00:00:00.0000 +00:00'", "'12:00:00.0000 Europe/Helsinki'", "'12:00:00.0000 +00:00'", "'23:00:00.0000 -05:00'", "'23:59:00.0000 -10:00'"]),
                ("timestamp with time zone", ["'1900-01-01 00:00:00.0000 +05:30'", "'2026-01-01 00:00:00.0000 UTC'", "'2026-06-01 12:00:00.0000 Europe/Helsinki'", "'2026-06-01 12:00:00.0000 America/New_York'", "'2030-01-01 00:00:00.0000 Asia/Kolkata'"]),
            ]);
        }

        for (int k = 0; k < keys.Count; k++)
        {
            (string type, string[] values) = keys[k];
            string parent = "K" + k.ToString(CultureInfo.InvariantCulture);
            string child = "C" + k.ToString(CultureInfo.InvariantCulture);

            await FirebirdServer.ExecuteAsync(database.Owner, "create table " + parent + " (K " + type + " not null primary key, SEQ int not null)");
            await FirebirdServer.ExecuteAsync(database.Owner, "create table " + child + " (ID int not null primary key, K " + type + " references " + parent + ")");

            for (int i = 0; i < values.Length; i++)
            {
                await FirebirdServer.ExecuteAsync(database.Owner, "insert into " + parent + " values (" + values[i] + ", " + i.ToString(CultureInfo.InvariantCulture) + ")");
            }

            await FirebirdServer.ExecuteAsync(database.Owner, "insert into " + child + " values (1, " + values[values.Length - 1] + ")");
            await FirebirdServer.ExecuteAsync(database.Owner, "grant select on " + parent + " to user " + FirebirdServer.Reader);
            await FirebirdServer.ExecuteAsync(database.Owner, "grant select on " + child + " to user " + FirebirdServer.Reader);
        }

        // By the login that may only read, which is the one that matters: every read attaches to the database anew.
        await using RowStudio studio = await RowStudio.OpenAsync(database.Reader);

        for (int k = 0; k < keys.Count; k++)
        {
            (string type, string[] values) = keys[k];
            string parent = "K" + k.ToString(CultureInfo.InvariantCulture);
            string child = "C" + k.ToString(CultureInfo.InvariantCulture);

            foreach (SortDirection direction in new[] { SortDirection.Ascending, SortDirection.Descending })
            {
                List<TableRow> walked = await WalkAsync(studio, parent, new TableRowRequest { PageSize = 2, Direction = direction });
                List<string> expected = await ColumnAsync(database.Reader, "select SEQ from " + parent + " order by K " + (direction == SortDirection.Descending ? "desc" : "asc"));
                walked.Select(static x => x.Cells[1].Text).Should().Equal(expected, "the walk over a " + type + " key, " + direction);

                if (direction == SortDirection.Descending)
                {
                    continue;
                }

                // Every row is opened once, and one cell of each type: the other direction brings no new key.
                foreach (TableRow row in walked)
                {
                    TableRowDetail detail = await studio.Rows.GetRowAsync(studio.Scope, Schema, parent, row.Key!, Token);
                    detail.Error.Should().BeNull(type + " " + row.Key!["K"]);
                    detail.Found.Should().BeTrue(type + " opens by the key " + row.Key!["K"]);
                    detail.Cells[1].Text.Should().Be(row.Cells[1].Text);
                }

                TableCellValue cell = await studio.Rows.GetCellAsync(studio.Scope, Schema, parent, walked[^1].Key!, "K", Token);
                cell.Error.Should().BeNull();
                cell.Found.Should().BeTrue(type + " cell by the key " + walked[^1].Key!["K"]);
            }

            TableRowReferences up = await studio.Rows.GetReferencesAsync(studio.Scope, Schema, child, new Dictionary<string, string> { ["ID"] = "1" }, Token);
            up.Error.Should().BeNull(type);
            up.Outbound.Should().ContainSingle(type).Which.State.Should().Be(RowReferenceState.Present, type);

            TableRow last = (await WalkAsync(studio, parent, new TableRowRequest())).Single(x => x.Cells[1].Text == (values.Length - 1).ToString(CultureInfo.InvariantCulture));
            TableRowReferences down = await studio.Rows.GetReferencesAsync(studio.Scope, Schema, parent, last.Key!, Token);
            down.Error.Should().BeNull(type);
            down.Inbound.Should().ContainSingle(type).Which.Count.Should().Be(1, type);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Composite keys, nulls, names, a keyless table.

    [FirebirdFact]
    public async Task Walks_over_one_two_and_three_key_columns_sorted_over_nulls_and_with_names_that_need_quoting()
    {
        TestDatabase database = await server.CreateDatabaseAsync("walks");

        await FirebirdServer.ExecuteAsync(database.Owner, """
            create table "Order Lines" ("a a" int not null, "b$" varchar(10) not null, "q""uote" int not null, "Sort Me" int, SEQ int not null,
                constraint pk_ol primary key ("a a", "b$", "q""uote"))
            """);
        await FirebirdServer.ExecuteAsync(database.Owner, "create table \"two\" (\"x\" int not null, \"y\" int not null, SEQ int not null, primary key (\"x\", \"y\"))");
        await FirebirdServer.ExecuteAsync(database.Owner, """
            execute block as declare i int = 0; begin
              while (i < 18) do begin
                insert into "Order Lines" values (mod(:i, 3), 'b' || mod(:i / 3, 3), mod(:i / 9, 2), iif(mod(:i, 4) = 0, null, mod(:i * 7, 5)), :i);
                insert into "two" values (:i / 5, mod(:i, 5), :i);
                i = i + 1;
              end
            end
            """);
        await FirebirdServer.ExecuteAsync(database.Owner, "create table KEYLESS (V int, W varchar(10))");
        await FirebirdServer.ExecuteAsync(database.Owner, """
            execute block as declare i int = 0; begin while (i < 25) do begin insert into KEYLESS values (:i, 'w' || :i); i = i + 1; end end
            """);
        await FirebirdServer.ExecuteAsync(database.Owner, "delete from KEYLESS where V in (3, 4, 11)");

        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        foreach (int pageSize in new[] { 1, 2, 5 })
        {
            foreach (SortDirection direction in new[] { SortDirection.Ascending, SortDirection.Descending })
            {
                string dir = direction == SortDirection.Descending ? " desc" : " asc";

                List<TableRow> two = await WalkAsync(studio, "two", new TableRowRequest { PageSize = pageSize, Direction = direction });
                two.Select(static x => x.Cells[2].Text).Should().Equal(
                    await ColumnAsync(database.Owner, "select SEQ from \"two\" order by \"x\"" + dir + ", \"y\"" + dir), "two key columns " + direction);

                List<TableRow> three = await WalkAsync(studio, "Order Lines", new TableRowRequest { PageSize = pageSize, Direction = direction });
                three.Select(static x => x.Cells[4].Text).Should().Equal(
                    await ColumnAsync(database.Owner, "select SEQ from \"Order Lines\" order by \"a a\"" + dir + ", \"b$\"" + dir + ", \"q\"\"uote\"" + dir), "three " + direction);

                List<TableRow> sorted = await WalkAsync(studio, "Order Lines", new TableRowRequest { PageSize = pageSize, SortColumn = "Sort Me", Direction = direction });
                sorted.Select(static x => x.Cells[4].Text).Should().Equal(
                    await ColumnAsync(database.Owner, "select SEQ from \"Order Lines\" order by \"Sort Me\"" + dir + " nulls last, \"a a\", \"b$\", \"q\"\"uote\""),
                    "sorted over nulls " + direction + " " + pageSize);
            }
        }

        TableRow first = (await WalkAsync(studio, "Order Lines", new TableRowRequest()))[0];
        (await studio.Rows.GetRowAsync(studio.Scope, Schema, "Order Lines", first.Key!, Token)).Found.Should().BeTrue();

        // The table with no key: walked by record key from 4.0, by offset on 3.0 and whenever it is sorted or read backwards.
        List<TableRowPage> pages = await PagesAsync(studio, "KEYLESS", new TableRowRequest { PageSize = 4 });
        pages.SelectMany(static x => x.Rows).Select(static x => x.Cells[0].Text).Should().BeEquivalentTo(await ColumnAsync(database.Owner, "select V from KEYLESS"));
        pages.SelectMany(static x => x.Rows).Should().OnlyContain(static x => x.Locator == null && x.Key == null, "a record key is no identity, so no row carries one");
        pages[0].Paging!.Mode.Should().Be(server.Major >= 4 ? TableRowPagingMode.Locator : TableRowPagingMode.Offset);
        pages[0].LocatorOpensRows.Should().BeFalse();

        foreach (TableRowRequest request in new[]
        {
            new TableRowRequest { PageSize = 4, SortColumn = "V" },
            new TableRowRequest { PageSize = 4, SortColumn = "V", Direction = SortDirection.Descending },
        })
        {
            List<TableRowPage> sorted = await PagesAsync(studio, "KEYLESS", request);
            sorted[0].Paging!.Mode.Should().Be(TableRowPagingMode.Offset);
            sorted.SelectMany(static x => x.Rows).Select(static x => x.Cells[0].Text).Should().Equal(await ColumnAsync(
                database.Owner, "select V from KEYLESS order by V" + (request.Direction == SortDirection.Descending ? " desc" : " asc")));
        }
    }

    [FirebirdFact]
    public async Task Filters_and_counts_compare_in_the_columns_own_type()
    {
        TestDatabase database = await server.CreateDatabaseAsync("filters");

        await FirebirdServer.ExecuteAsync(database.Owner, """
            create table F (ID int not null primary key, NAME varchar(20), C char(5), N double precision, D date, B boolean, NUM numeric(18,4),
                NO_TEXT varchar(10) character set NONE, T blob sub_type text)
            """);
        await FirebirdServer.ExecuteAsync(database.Owner, """
            insert into F values (1, 'Alpha', 'ab', 0.1, '2026-01-01', true, 1.5, cast(x'C4D6' as varchar(2) character set octets), 'needle in the blob')
            """);
        await FirebirdServer.ExecuteAsync(database.Owner, "insert into F values (2, 'beta', 'cd', 2.5, '2027-01-01', false, 10, 'plain', 'nothing')");

        foreach (bool decoded in new[] { false, true })
        {
            await using RowStudio studio = await RowStudio.OpenAsync(database.Owner, options => options.NoneCharacterSet = decoded ? "WIN1252" : null);
            List<(string Filter, string[] Ids)> cases =
            [
                ("ID = 2", ["2"]), ("NAME = beta", ["2"]), ("NAME ~ LPH", ["1"]), ("C = ab", ["1"]), ("N = 0.1", ["1"]), ("N > 1", ["2"]), ("D >= 2027-01-01", ["2"]),
                ("B = true", ["1"]), ("NUM = 1.5000", ["1"]), ("NUM ~ 1", ["1", "2"]), ("NO_TEXT = plain", ["2"]), ("T ~ needle", ["1"]),
            ];

            // A NONE column is compared as bytes of its set; a search folds the case of ASCII letters alone.
            cases.Add(("NO_TEXT ~ LAI", ["2"]));

            if (decoded)
            {
                cases.Add(("NO_TEXT = ÄÖ", ["1"]));
                cases.Add(("NO_TEXT ~ Ö", ["1"]));
            }

            foreach ((string filter, string[] ids) in cases)
            {
                TableRowPage page = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "F", new TableRowRequest { Filter = filter }, Token);
                page.Error.Should().BeNull(filter);
                page.Verdict.Errors.Should().BeEmpty(filter);
                page.Rows.Select(static x => x.Cells[0].Text).Should().Equal(ids, filter);

                TableRowCount count = await studio.Rows.CountExactAsync(studio.Scope, Schema, "F", filter, Token);
                count.Error.Should().BeNull(filter);
                count.Count.Value.Should().Be(ids.Length, filter);
            }

            TableRowCount all = await studio.Rows.CountExactAsync(studio.Scope, Schema, "F", null, Token);
            all.Count.Value.Should().Be(2);

            // A cast to the column's type would round each of these onto a row that is there.
            foreach (string rounded in new[] { "ID = 1.5", "NUM = 1.50004" })
            {
                TableRowPage none = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "F", new TableRowRequest { Filter = rounded }, Token);
                none.Rows.Should().BeEmpty(rounded);
                none.Error.Should().NotBeNull(rounded);
            }

            (await studio.Rows.GetRowAsync(studio.Scope, Schema, "F", new Dictionary<string, string> { ["ID"] = "1.5" }, Token)).Found.Should().BeFalse();

            TableRowPage wrong = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "F", new TableRowRequest { Filter = "D = yesterday-ish" }, Token);
            (wrong.Error?.Sentence ?? (wrong.Verdict.Errors.Count > 0 ? wrong.Verdict.Errors[0].Message : null)).Should().NotBeNullOrEmpty("a value the type cannot hold is said");

            if (decoded)
            {
                foreach (string unwritable in new[] { "NO_TEXT = Ω", "NO_TEXT ~ Ω" })
                {
                    TableRowPage none = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "F", new TableRowRequest { Filter = unwritable }, Token);
                    none.Rows.Should().BeEmpty(unwritable);
                    none.Error.Should().NotBeNull(unwritable);
                }

                TableRowPage all2 = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "F", new TableRowRequest { SortColumn = "NO_TEXT" }, Token);
                all2.Columns.Select(static x => x.Name).Should().Contain("NO_TEXT");
                all2.Rows.Select((x, i) => x.Cells[7].Text).Should().Contain("ÄÖ");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // What the reach check keeps from being read.

    [FirebirdFact]
    public async Task A_relation_or_column_that_would_change_the_database_and_an_external_table_are_refused_and_nothing_moves()
    {
        TestDatabase database = await server.CreateDatabaseAsync("reach");

        await FirebirdServer.ExecuteAsync(database.Owner, "create sequence S1");
        await FirebirdServer.ExecuteAsync(database.Owner, "create view V_BUMP (X) as select gen_id(S1, 1) from rdb$database");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table C (ID int not null primary key, NAME varchar(10), BUMP computed by (gen_id(S1, 1)))");
        await FirebirdServer.ExecuteAsync(database.Owner, "insert into C (ID, NAME) values (1, 'one')");
        await FirebirdServer.ExecuteAsync(database.Owner, "insert into C (ID, NAME) values (2, 'two')");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table EXT external file '/tmp/ext.dat' (ID char(10))");

        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);
        long before = await SequenceAsync(database.Owner);

        foreach (string refused in new[] { "V_BUMP", "EXT" })
        {
            TableRowPage page = await studio.Rows.ListRowsAsync(studio.Scope, Schema, refused, new TableRowRequest(), Token);
            page.State.Should().Be(TableRowPageState.Refused, refused);
            // The catalog refuses an external table's rows before the reach check is asked.
            DatabaseRefusal refusal = refused == "EXT" ? DatabaseRefusal.NotApplicable : DatabaseRefusal.NotReadable;
            page.Refusal.Should().Be(refusal, refused);
            page.Reason.Should().Contain(refused == "EXT" ? "external table" : refused);

            (await studio.Rows.CountExactAsync(studio.Scope, Schema, refused, null, Token)).Refusal.Should().Be(refusal, refused);
        }

        TableRowPage rows = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "C", new TableRowRequest(), Token);
        rows.Error.Should().BeNull();
        rows.Columns.Select(static x => x.Name).Should().Equal("ID", "NAME");
        rows.AvailableColumns.Single(static x => x.Name == "BUMP").LeftOut.Should().Contain("BUMP").And.Contain("sequence S1");
        rows.Sql.Should().NotContain("BUMP");

        TableRowPage sorted = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "C", new TableRowRequest { SortColumn = "BUMP" }, Token);
        sorted.Sql.Should().NotContain("BUMP", "a column left out is in no order by");
        TableRowPage filtered = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "C", new TableRowRequest { Filter = "BUMP > 0" }, Token);
        filtered.Sql.Should().NotContain("BUMP");
        filtered.Verdict.Errors.Should().NotBeEmpty();
        (await studio.Rows.CountExactAsync(studio.Scope, Schema, "C", "BUMP > 0", Token)).Sql.Should().NotContain("BUMP");

        Dictionary<string, string> key = new() { ["ID"] = "1" };
        TableRowDetail detail = await studio.Rows.GetRowAsync(studio.Scope, Schema, "C", key, Token);
        detail.Found.Should().BeTrue();
        detail.Columns.Select(static x => x.Name).Should().Equal("ID", "NAME");
        detail.LeftOut.Select(static x => x.Name).Should().Equal("BUMP");
        (await studio.Rows.GetCellAsync(studio.Scope, Schema, "C", key, "BUMP", Token)).Found.Should().BeFalse();

        (await SequenceAsync(database.Owner)).Should().Be(before, "nothing of the above read the sequence's column");

        // Anti-vacuity: reading the column the plain way does move the sequence.
        await FirebirdServer.ScalarAsync(database.Owner, "select BUMP from C where ID = 1");
        (await SequenceAsync(database.Owner)).Should().Be(before + 1);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // A million rows.

    [FirebirdFact]
    public async Task The_first_and_the_next_page_of_a_million_rows_answer_by_the_keys_index()
    {
        TestDatabase database = await server.CreateDatabaseAsync("million");

        await FirebirdServer.ExecuteAsync(database.Owner, "create table BIG (ID int not null primary key, NAME varchar(40))");
        await FirebirdServer.ExecuteAsync(database.Owner, """
            execute block as declare i int = 0; begin while (i < 1000000) do begin i = i + 1; insert into BIG values (:i, 'row ' || :i); end end
            """);

        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        // The first call of a process builds and caches the reach map; the two measured are the pages after it.
        await studio.Rows.ListRowsAsync(studio.Scope, Schema, "BIG", new TableRowRequest(), Token);

        (TableRowPage first, TimeSpan firstTook) = await TimedAsync(studio, new TableRowRequest());
        (TableRowPage next, TimeSpan nextTook) = await TimedAsync(studio, new TableRowRequest { Cursor = first.NextCursor });

        first.Error.Should().BeNull();
        next.Rows[0].Cells[0].Text.Should().Be("51");

        // A page far down the key, which a walk of the index from its start would not answer in time.
        (TableRowPage deep, TimeSpan deepTook) = await TimedAsync(studio, new TableRowRequest { Cursor = first.NextCursor! with { Key = ["900000"] } });
        deep.Rows[0].Cells[0].Text.Should().Be("900001");

        string firstPlan = await PlanAsync(database.Owner, first.Sql);
        string nextPlan = await PlanAsync(database.Owner, next.Sql);
        TestContext.Current.TestOutputHelper!.WriteLine(
            "Firebird " + server.Major + ": first " + firstTook.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms " + firstPlan.Trim()
            + "; next " + nextTook.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms " + nextPlan.Trim());

        // The plan is the proof; the limit is generous, for a busy runner.
        foreach (TimeSpan took in new[] { firstTook, nextTook, deepTook })
        {
            took.Should().BeLessThan(TimeSpan.FromSeconds(5));
        }

        // "ORDER index" is the walk of the key's index, positioned at the cursor: Firebird prints no INDEX (…) of its own for a range on the index that gives the order.
        nextPlan.Should().Contain("ORDER RDB$PRIMARY").And.NotContain("NATURAL");
    }

    private static async Task<(TableRowPage Page, TimeSpan Took)> TimedAsync(RowStudio studio, TableRowRequest request)
    {
        Stopwatch watch = Stopwatch.StartNew();
        TableRowPage page = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "BIG", request, Token);

        return (page, watch.Elapsed);
    }

    private static async Task<string> PlanAsync(string connectionString, string sql)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using FbCommand command = new(sql, connection);

        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(sql, "@\\w+"))
        {
            if (!command.Parameters.Contains(match.Value))
            {
                command.Parameters.AddWithValue(match.Value, match.Value == "@limit" ? 51L : "50");
            }
        }

        await command.PrepareAsync();
        return await command.GetCommandPlanAsync();
    }

    // ---------------------------------------------------------------------------------------------------------------

    private static async Task<long> SequenceAsync(string connectionString) =>
        Convert.ToInt64(await FirebirdServer.ScalarAsync(connectionString, "select gen_id(S1, 0) from rdb$database"), CultureInfo.InvariantCulture);

    private static async Task<List<string>> ColumnAsync(string connectionString, string sql)
    {
        await using FbConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using FbCommand command = new(sql, connection);
        await using FbDataReader reader = await command.ExecuteReaderAsync();
        List<string> values = [];

        while (await reader.ReadAsync())
        {
            values.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)!);
        }

        return values;
    }

    private static async Task<List<TableRowPage>> PagesAsync(RowStudio studio, string table, TableRowRequest request)
    {
        List<TableRowPage> pages = [];

        while (true)
        {
            TableRowPage page = await studio.Rows.ListRowsAsync(studio.Scope, Schema, table, request, Token);
            page.Error.Should().BeNull(table);
            page.State.Should().Be(TableRowPageState.Loaded, table + " " + page.Reason);
            pages.Add(page);
            pages.Should().HaveCountLessThan(100, "a walk ends");

            if (!page.HasMore)
            {
                return pages;
            }

            request = request with { Cursor = page.NextCursor, Offset = page.NextOffset ?? 0 };
        }
    }

    private static async Task<List<TableRow>> WalkAsync(RowStudio studio, string table, TableRowRequest request) =>
        [.. (await PagesAsync(studio, table, request)).SelectMany(static x => x.Rows)];
}

/// <summary>The row pages on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultRowTests(DefaultFirebird server) : RowTests(server);

/// <summary>The row pages on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4RowTests(Firebird4 server) : RowTests(server);

/// <summary>The row pages on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3RowTests(Firebird3 server) : RowTests(server);
