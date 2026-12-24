using System.Collections.Concurrent;
using System.Globalization;

using FirebirdSql.Data.FirebirdClient;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Integration.Tests.Rows;

/// <summary>
/// Walks that reach every row once, the verdicts against the server's own plans, and addresses that open no other row. Every test reads one database, seeded once per server.
/// </summary>
public abstract partial class RowTests
{
    private static readonly ConcurrentDictionary<FirebirdServer, Lazy<Task<TestDatabase>>> Seeded = new();

    private Task<TestDatabase> SeededAsync() => Seeded.GetOrAdd(server, static x => new Lazy<Task<TestDatabase>>(() => SeedAsync(x))).Value;

    // ---------------------------------------------------------------------------------------------------------------
    // Every row once, in both directions.

    [FirebirdFact]
    public async Task Every_order_reaches_every_row_once_in_both_directions()
    {
        TestDatabase database = await SeededAsync();
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);
        bool wide = server.Major >= 4;

        // table, sort, how the page walks it, and the order by that says in which order
        List<(string Table, string? Sort, TableRowPagingMode Mode, string Order)> walks =
        [
            ("CI1", null, TableRowPagingMode.Key, "K{0}"),
            ("CI2", null, TableRowPagingMode.Offset, "K{0}, N{0}"),
            ("CI2", "SEQ", TableRowPagingMode.Offset, "SEQ{0} nulls last, K, N"),
            ("AI2", null, TableRowPagingMode.Offset, "K{0}, N{0}"),
            ("FLOATS", null, TableRowPagingMode.Offset, "K{0}"),
            ("REALS", null, TableRowPagingMode.Offset, "K{0}"),
            ("SORTS", "T", TableRowPagingMode.Offset, "T{0} nulls last, ID"),
            ("SORTS", "F", TableRowPagingMode.Offset, "F{0} nulls last, ID"),
            ("SORTS", "R", TableRowPagingMode.Offset, "R{0} nulls last, ID"),
            ("SORTS", "O", TableRowPagingMode.Offset, "O{0} nulls last, ID"),
            ("SORTS", "I", TableRowPagingMode.Key, "I{0} nulls last, ID"),
            ("SORTS", "N", TableRowPagingMode.Key, "N{0} nulls last, ID"),
            ("SORTS", "D", TableRowPagingMode.Key, "D{0} nulls last, ID"),
            ("SORTS", "B", TableRowPagingMode.Key, "B{0} nulls last, ID"),
        ];

        if (wide)
        {
            walks.Add(("DECS", null, TableRowPagingMode.Offset, "K{0}"));
            walks.Add(("SORTS4", "DF", TableRowPagingMode.Offset, "DF{0} nulls last, ID"));
            walks.Add(("ZONED", null, TableRowPagingMode.Key, "K{0}"));
            walks.Add(("SORTS4", "TZ", TableRowPagingMode.Key, "TZ{0} nulls last, ID"));
        }

        foreach ((string table, string? sort, TableRowPagingMode mode, string order) in walks)
        {
            foreach (SortDirection direction in new[] { SortDirection.Ascending, SortDirection.Descending })
            {
                string dir = direction == SortDirection.Descending ? " desc" : " asc";
                string what = table + " " + sort + " " + direction;

                List<TableRowPage> pages = await PagesAsync(studio, table, new TableRowRequest { PageSize = 2, SortColumn = sort, Direction = direction });
                List<string> expected = await ColumnAsync(
                    database.Owner, "select SEQ from " + table + " order by " + string.Format(CultureInfo.InvariantCulture, order, dir));

                SeqOf(pages).Should().Equal(expected, what);
                pages[0].Paging!.Mode.Should().Be(mode, what);

                if (mode == TableRowPagingMode.Offset)
                {
                    pages[0].Paging!.Note.Should().StartWith(
                        sort is null ? "In the key's order it pages by offset, up to 10,000 rows in: " : "Sorted by " + sort + ", it pages by offset, up to 10,000 rows in: ",
                        what);
                }
            }
        }
    }

    /// <summary>
    /// A text key whose values end in a character below a space is sorted one way and compared another, so a walk by the key misses rows: the known limit. The offset walk of
    /// the same key reaches every row.
    /// </summary>
    [FirebirdFact]
    public async Task A_text_key_that_ends_in_a_control_character_is_whole_by_offset()
    {
        TestDatabase database = await SeededAsync();
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        foreach (SortDirection direction in new[] { SortDirection.Ascending, SortDirection.Descending })
        {
            List<string> expected = await ColumnAsync(database.Owner, "select SEQ from CTL order by K" + (direction == SortDirection.Descending ? " desc" : " asc"));

            List<TableRowPage> pages = await PagesAsync(
                studio, "CTL", new TableRowRequest { PageSize = 2, Direction = direction, Paging = TableRowPagingPreference.Offset });

            SeqOf(pages).Should().Equal(expected, direction.ToString());
        }
    }

    [FirebirdFact]
    public async Task The_two_instants_of_a_repeated_hour_are_two_keys()
    {
        Assert.SkipUnless(server.Major >= 4, "Time zones came with Firebird 4.0.");

        TestDatabase database = await SeededAsync();
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        List<TableRow> rows = await WalkAsync(studio, "ZONED", new TableRowRequest { PageSize = 1 });

        rows.Select(static x => x.Key!["K"]).Should().OnlyHaveUniqueItems().And.OnlyContain(static x => x.EndsWith(" UTC", StringComparison.Ordinal));
        rows.Select(static x => x.Cells[0].Text).Should().Contain("2026-10-25 03:30:00.0000 Europe/Helsinki", "a cell keeps its zone");

        foreach (TableRow row in rows)
        {
            TableRowDetail detail = await studio.Rows.GetRowAsync(studio.Scope, Schema, "ZONED", row.Key!, Token);
            detail.Error.Should().BeNull();
            detail.Cells[1].Text.Should().Be(row.Cells[1].Text, "the key " + row.Key!["K"] + " opens its own row");
        }
    }

    [FirebirdFact]
    public async Task A_table_with_no_key_and_an_indexed_filter_spread_over_it_is_walked_once()
    {
        TestDatabase database = await SeededAsync();
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);
        List<string> expected = await ColumnAsync(database.Owner, "select SEQ from KEYLESS where G = 3");
        expected.Should().HaveCountGreaterThan(20);

        foreach (TableRowPagingPreference paging in new[] { TableRowPagingPreference.Keyset, TableRowPagingPreference.Offset })
        {
            List<TableRowPage> pages = await PagesAsync(studio, "KEYLESS", new TableRowRequest { PageSize = 3, Filter = "G = 3", Paging = paging });

            SeqOf(pages).Should().BeEquivalentTo(expected, paging.ToString()).And.OnlyHaveUniqueItems();
            pages[0].Sql.Should().NotContain("natural").And.NotContain("order by");
            (await PlanAsync(database.Owner, pages[^1].Sql)).Should().Contain("KEYLESS_G");
        }

        // With no filter and by offset - every page of 3.0 - the first page reads the page, in the order the records are stored.
        TableRowPage stored = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "KEYLESS", new TableRowRequest { Paging = TableRowPagingPreference.Offset }, Token);
        stored.Sql.Should().Contain("plan (t natural)").And.NotContain("order by");
        SeqOf(await PagesAsync(studio, "KEYLESS", new TableRowRequest { PageSize = 40, Paging = TableRowPagingPreference.Offset }))
            .Should().BeEquivalentTo(await ColumnAsync(database.Owner, "select SEQ from KEYLESS")).And.OnlyHaveUniqueItems();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The verdict against the server's plan.

    [FirebirdFact]
    public async Task The_sorts_chip_is_red_exactly_where_the_server_sorts()
    {
        TestDatabase database = await SeededAsync();
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        List<(string Table, string? Sort, SortDirection Direction, string? Filter)> reads =
        [
            ("INDEXED", null, SortDirection.Ascending, null),
            ("INDEXED", null, SortDirection.Descending, null),
            ("INDEXED", "ID", SortDirection.Ascending, null),
            ("INDEXED", "NAME", SortDirection.Ascending, null),
            ("INDEXED", "NAME", SortDirection.Descending, null),
            ("INDEXED", "G", SortDirection.Ascending, null),
            ("INDEXED", null, SortDirection.Ascending, "G = 3"),
            ("INDEXED", null, SortDirection.Ascending, "NAME = n1"),
            ("DESCPK", null, SortDirection.Ascending, null),
            ("DESCPK", null, SortDirection.Descending, null),
            ("CI2", null, SortDirection.Ascending, null),
            ("CI2", null, SortDirection.Descending, null),
            ("KEYLESS", null, SortDirection.Ascending, null),
            ("KEYLESS", null, SortDirection.Ascending, "G = 3"),
            ("KEYLESS", null, SortDirection.Descending, null),
            ("KEYLESS", "G", SortDirection.Ascending, null),
            ("INDEXED", null, SortDirection.Ascending, "G != 3"),
            ("INDEXED", null, SortDirection.Ascending, "G > 3"),
            ("INDEXED", null, SortDirection.Ascending, "G <= 3"),
            ("INDEXED", null, SortDirection.Ascending, "G is:null"),
            ("INDEXED", null, SortDirection.Ascending, "G is:notnull"),
            ("INDEXED", null, SortDirection.Ascending, "NAME ~ n1"),
            ("INDEXED", "NAME", SortDirection.Ascending, "NAME > n1"),
            ("DESCPK", null, SortDirection.Descending, "ID > 5"),
            ("DESCPK", null, SortDirection.Descending, "ID = 5"),
        ];

        List<string> table = [];
        List<string> wrong = [];

        foreach ((string name, string? sort, SortDirection direction, string? filter) in reads)
        {
            TableRowPage page = await studio.Rows.ListRowsAsync(
                studio.Scope, Schema, name, new TableRowRequest { SortColumn = sort, Direction = direction, Filter = filter, RunAnyway = true }, Token);
            page.Error.Should().BeNull(name);
            SearchChip chip = page.Verdict.Chips.Single(static x => x.Kind == SearchChipKind.Sort);
            string plan = (await PlanAsync(database.Owner, page.Sql)).Trim();
            bool sorts = plan.Contains("SORT", StringComparison.Ordinal);
            string line = name + " | " + (sort ?? "(key)") + " " + direction + " | " + (filter ?? "-") + " | " + chip.Level + " | " + plan;
            table.Add(line);

            foreach (SearchChip predicate in page.Verdict.Chips.Where(static x => x.Kind == SearchChipKind.Predicate))
            {
                table.Add("    " + predicate.Level + " | " + predicate.Text + " | " + predicate.Reason);

                // Green says an index of the column serves the term. INDEXED is read in its key's order, so a second index in the plan is the term's.
                if (name == "INDEXED" && sort is null && (predicate.Level == IndexVerdictLevel.Green) != plan.Contains("INDEX (", StringComparison.Ordinal))
                {
                    wrong.Add("filter " + predicate.Text + " | " + predicate.Level + " | " + plan);
                }
            }

            // A read the filter narrows by an index sorts what matched, not every row.
            if (filter is null && sorts != (chip.Level == IndexVerdictLevel.Red))
            {
                wrong.Add(line);
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine("Firebird " + server.Major + "\n" + string.Join('\n', table));
        wrong.Should().BeEmpty();
    }

    [FirebirdFact]
    public async Task A_partial_index_is_not_said_to_serve_a_column_that_is_not_null()
    {
        Assert.SkipUnless(server.Major >= 5, "Partial indexes came with Firebird 5.0.");

        TestDatabase database = await server.CreateDatabaseAsync("partial");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table NK (PA int not null, ST varchar(3), SEQ int not null)");
        await FirebirdServer.ExecuteAsync(database.Owner, "create index IPA on NK (PA) where ST = 'x'");
        await FirebirdServer.ExecuteAsync(database.Owner, "insert into NK values (7, 'y', 1)");
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        TableRowPage page = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "NK", new TableRowRequest { Filter = "PA = 7" }, Token);

        page.Error.Should().BeNull();
        SearchChip chip = page.Verdict.Chips.Single(static x => x.Kind == SearchChipKind.Predicate);
        chip.Level.Should().Be(IndexVerdictLevel.Amber, chip.Reason);
        chip.Reason.Should().Contain("partial index IPA");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // What is searched.

    [FirebirdFact]
    public async Task A_uuid_is_searched_by_its_text_and_bytes_are_not_searched()
    {
        TestDatabase database = await SeededAsync();
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        TableRowPage found = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "BYTES", new TableRowRequest { Filter = "U ~ 4455-6677" }, Token);
        found.Error.Should().BeNull();
        found.Verdict.Errors.Should().BeEmpty();
        found.Rows.Should().ContainSingle().Which.Cells[1].Text.Should().StartWith("00112233-4455-6677-");

        foreach (string column in new[] { "OC", "BB" })
        {
            TableRowPage refused = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "BYTES", new TableRowRequest { Filter = column + " ~ 01" }, Token);
            refused.State.Should().Be(TableRowPageState.Invalid, column);
            refused.Verdict.Errors.Should().ContainSingle(column).Which.Message.Should().StartWith("'" + column + "' holds bytes, not text");

            (await studio.Rows.CountExactAsync(studio.Scope, Schema, "BYTES", column + " ~ 01", Token)).Sql.Should().NotContain("containing", column);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Addresses.

    [FirebirdFact]
    public async Task An_address_of_the_wrong_length_or_form_opens_no_row_and_says_a_sentence_of_the_studios()
    {
        TestDatabase database = await SeededAsync();
        await using RowStudio studio = await RowStudio.OpenAsync(database.Owner);

        foreach ((string table, string value) in new[]
        {
            ("UUIDS", "x'41'"),
            ("UUIDS", "A"),
            ("UUIDS", "x'4100000000000000000000000000000000'"),
            ("FIXED", "x'41'"),
            ("FIXED", "A"),
            ("FLOATS", "1e999"),
        })
        {
            Dictionary<string, string> key = new() { ["K"] = value };

            TableRowDetail detail = await studio.Rows.GetRowAsync(studio.Scope, Schema, table, key, Token);

            detail.Found.Should().BeFalse(table + " " + value);
            (detail.Error?.Sentence ?? FirebirdWords.ReadValueNotOfType).Should().Be(FirebirdWords.ReadValueNotOfType, table + " " + value);
        }

        // The record key of a walk, forged: whatever is not one is the start of the table, and says nothing.
        TableRowPage walked = await studio.Rows.ListRowsAsync(studio.Scope, Schema, "KEYLESS", new TableRowRequest { PageSize = 3 }, Token);

        if (walked.NextCursor is { } cursor)
        {
            foreach (string forged in new[] { "A", "x'41'", "x'414141414141414141414141'" })
            {
                TableRowPage page = await studio.Rows.ListRowsAsync(
                    studio.Scope, Schema, "KEYLESS", new TableRowRequest { PageSize = 3, Cursor = cursor with { Key = [forged] } }, Token);

                page.Error.Should().BeNull(forged);
                SeqOf([page]).Should().Equal(SeqOf([walked]), forged);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The values of the column SEQ on the pages, which every table of the seeded database has.</summary>
    private static List<string> SeqOf(IReadOnlyList<TableRowPage> pages)
    {
        List<string> values = [];

        foreach (TableRowPage page in pages)
        {
            int at = page.Columns.ToList().FindIndex(static x => x.Name == "SEQ");
            values.AddRange(page.Rows.Select(x => x.Cells[at].Text));
        }

        return values;
    }

    private static async Task<TestDatabase> SeedAsync(FirebirdServer server)
    {
        TestDatabase database = await server.CreateDatabaseAsync("seeded");
        bool wide = server.Major >= 4;

        await using FbConnection connection = new(database.Owner);
        await connection.OpenAsync();

        async Task Run(string sql, params object?[] values)
        {
            await using FbCommand command = new(sql, connection);

            for (int i = 0; i < values.Length; i++)
            {
                command.Parameters.AddWithValue("@p" + i.ToString(CultureInfo.InvariantCulture), values[i] ?? DBNull.Value);
            }

            await command.ExecuteNonQueryAsync();
        }

        await Run("create domain D_CI as varchar(20) character set utf8 collate unicode_ci");
        await Run("create domain D_AI as varchar(20) character set utf8 collate unicode_ci_ai");

        // Keys and sorts.
        await Run("create table CI1 (K D_CI not null primary key, SEQ int not null)");
        await Run("create table CI2 (K D_CI not null, N int not null, SEQ int not null, primary key (K, N))");
        await Run("create table AI2 (K D_AI not null, N int not null, SEQ int not null, primary key (K, N))");
        await Run("create table FLOATS (K double precision not null primary key, SEQ int not null)");
        await Run("create table REALS (K float not null primary key, SEQ int not null)");
        await Run("create table CTL (K varchar(10) character set utf8 not null primary key, SEQ int not null)");
        await Run(
            "create table SORTS (ID int not null primary key, T varchar(10) character set utf8, F double precision, R float, O varchar(8) character set octets, "
            + "I int, N numeric(9,2), D date, B boolean, SEQ int not null)");

        int seq = 0;

        foreach (string value in new[] { "b", "A", "c", "aa", "AB", "Ba" })
        {
            await Run("insert into CI1 values (@p0, @p1)", value, ++seq);
        }

        foreach ((string k, int n) in new[] { ("abc", 2), ("ABC", 1), ("abc", 3), ("Abc", 4), ("abd", 0), ("ABC", 5) })
        {
            await Run("insert into CI2 values (@p0, @p1, @p2)", k, n, ++seq);
        }

        foreach ((string k, int n) in new[] { ("é", 2), ("e", 1), ("E", 3), ("É", 4), ("f", 0), ("e", 5) })
        {
            await Run("insert into AI2 values (@p0, @p1, @p2)", k, n, ++seq);
        }

        foreach (double value in new[] { double.NegativeInfinity, -1.5, double.NaN, 0d, 2.5, double.PositiveInfinity })
        {
            await Run("insert into FLOATS values (@p0, @p1)", value, ++seq);
            await Run("insert into REALS values (@p0, @p1)", (float) value, ++seq);
        }

        foreach (string value in new[] { "a", "a\t", "a\n", "a\r", "a\u0001", "a!", "b" })
        {
            await Run("insert into CTL values (@p0, @p1)", value, ++seq);
        }

        string?[] texts = ["a", "a\t", "a\n", "a!", "A", "b", null, "a"];
        double?[] floats = [1.5, double.NaN, double.PositiveInfinity, -1.5, double.NegativeInfinity, double.NaN, null, 0];

        for (int i = 0; i < texts.Length; i++)
        {
            await Run(
                "insert into SORTS values (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9)",
                i,
                texts[i],
                floats[i],
                floats[i] is { } f ? (float) f : null,
                texts[i] is { } t ? System.Text.Encoding.UTF8.GetBytes(t) : null,
                i % 3 == 0 ? null : i % 4,
                i % 3 == 0 ? null : (i % 4) + 0.25m,
                i % 3 == 0 ? null : new DateTime(2026, 1, 1 + (i % 4)),
                i % 3 == 0 ? null : i % 2 == 0,
                ++seq);
        }

        if (wide)
        {
            await Run("create table DECS (K decfloat(34) not null primary key, SEQ int not null)");
            await Run("create table SORTS4 (ID int not null primary key, DF decfloat(16), TZ timestamp with time zone, SEQ int not null)");
            await Run("create table ZONED (K timestamp with time zone not null primary key, SEQ int not null)");

            // No NaN in the key: its unique index refuses other values beside one, as an invalid comparison. SORTS4 sorts them.
            foreach (string value in new[] { "-1E6000", "0", "1.5", "1E-6000" })
            {
                await Run("insert into DECS values (cast('" + value + "' as decfloat(34)), " + (++seq).ToString(CultureInfo.InvariantCulture) + ")");
            }

            int id = 0;

            foreach (string value in new[] { "1", "NaN", "-1", "1.00", "NaN" })
            {
                await Run(
                    "insert into SORTS4 values (" + (++id).ToString(CultureInfo.InvariantCulture) + ", cast('" + value + "' as decfloat(16)), "
                    + "cast('2026-10-25 0" + (id % 3).ToString(CultureInfo.InvariantCulture) + ":30:00 UTC' as timestamp with time zone) at time zone 'Europe/Helsinki', "
                    + (++seq).ToString(CultureInfo.InvariantCulture) + ")");
            }

            // 03:30 in Helsinki twice, and a row on each side.
            foreach (string utc in new[] { "2026-10-24 23:30:00", "2026-10-25 00:30:00", "2026-10-25 01:30:00", "2026-10-25 02:30:00" })
            {
                await Run(
                    "insert into ZONED values (cast('" + utc + " UTC' as timestamp with time zone) at time zone 'Europe/Helsinki', "
                    + (++seq).ToString(CultureInfo.InvariantCulture) + ")");
            }
        }

        // Plans: indexes, a key whose index is descending, a table with no key.
        await Run("create table INDEXED (ID int not null primary key, G int, NAME varchar(20), PAD char(100), SEQ int not null)");
        await Run("create table DESCPK (ID int not null, SEQ int not null, constraint PK_DESCPK primary key (ID) using descending index IX_DESCPK)");
        await Run("create table KEYLESS (G int not null, PAD char(200), SEQ int not null)");
        await Run("""
            execute block as declare i int = 0; begin
              while (i < 400) do begin
                i = i + 1;
                insert into INDEXED values (:i, mod(:i, 7), 'n' || mod(:i, 50), 'x', :i);
                insert into DESCPK values (:i, :i);
                insert into KEYLESS values (mod(:i, 7), 'x', :i);
              end
            end
            """);
        await Run("delete from KEYLESS where mod(SEQ, 5) = 0");
        await Run("""
            execute block as declare i int = 400; begin while (i < 440) do begin i = i + 1; insert into KEYLESS values (mod(:i, 7), 'x', :i); end end
            """);
        await Run("create index INDEXED_G on INDEXED (G)");
        await Run("create index INDEXED_NAME on INDEXED (NAME)");
        await Run("create index KEYLESS_G on KEYLESS (G)");

        // Keys of bytes.
        await Run("create table UUIDS (K char(16) character set octets not null primary key, SEQ int not null)");
        await Run("create table FIXED (K char(4) character set octets not null primary key, SEQ int not null)");
        await Run("create table BYTES (ID int not null primary key, U char(16) character set octets, OC varchar(8) character set octets, BB blob sub_type binary, SEQ int not null)");

        await Run("insert into UUIDS values (x'00112233445566778899AABBCCDDEEFF', 1)");
        await Run("insert into UUIDS values (x'41000000000000000000000000000000', 2)");
        await Run("insert into FIXED values (x'41000000', 1)");
        await Run("insert into BYTES values (1, x'00112233445566778899AABBCCDDEEFF', x'0102', x'0102', 1)");
        await Run("insert into BYTES values (2, x'FFEEDDCCBBAA99887766554433221100', x'03', x'03', 2)");

        return database;
    }
}
