using System.Globalization;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using SQLitePCL;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>The collection that holds the tests that read SQLite's process-wide memory statistics: nothing else runs beside them, so what they read is theirs.</summary>
[CollectionDefinition(SqliteConsoleLimitsTests.CollectionName, DisableParallelization = true)]
public sealed class SqliteConsoleMemoryDefinition;

/// <summary>
/// The console's limits (REVIEW-2H, F1, P205C to P205F): the console's connection - and only the console's - has a 64 KiB value limit, an 8 KiB statement limit and a 100-column limit, all set
/// after SQLite has read the host's schema. These tests pin what the limits do to the ordinary shapes the review measured.
/// </summary>
/// <remarks>
/// <para>
/// <b>They pin the limits, and prove no general bound.</b> A statement that refers to a <c>WITH</c> table or a subquery many times makes SQLite copy the referred expression into every
/// reference, and no limit of a connection stops that: it is the documented contract, and no test here runs such a statement, because it takes gigabytes.
/// </para>
/// <para>
/// The memory is SQLite's own: <c>sqlite3_memory_highwater</c> of the process, reset before each measure. It is process-wide, so the tests are in a collection that runs alone. Each shape is
/// one of the review's, at the longest statement the console accepts where it can be built.
/// </para>
/// </remarks>
[Collection(CollectionName)]
public sealed class SqliteConsoleLimitsTests
{
    internal const string CollectionName = "SqliteConsoleMemory";

    /// <summary>
    /// The most SQLite may allocate for the ordinary shapes below at the longest statement the console accepts (8 KiB): nested calls of bare references to a 65,000-byte value cost two bytes
    /// of statement and a copy of the value each, about 250 MB. It is the ceiling these shapes are pinned to, not a bound for every statement.
    /// </summary>
    private const long LongestStatementBound = 300L * 1000 * 1000;

    /// <summary>A value just under the console's limit: the most one expression can hold.</summary>
    private const int Big = 60_000;

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static string Repeated(string expression, int times) => string.Join(", ", Enumerable.Repeat(expression, times));

    /// <summary>The CTE every shape reads: one value of 60,000 bytes, and a reference to it that makes a fresh copy (<c>x||''</c>), which is what costs.</summary>
    private static string Value(int bytes = Big) => $"with v(x) as (select printf('%.*c', {bytes}, 'x'))";

    /// <summary>
    /// <c>max(126 fresh values, max(126 fresh values, ...))</c>, <paramref name="depth" /> calls deep: the review's nested calls. Each call is built whole before it returns, and an interrupt
    /// is not looked for inside.
    /// </summary>
    private static string Nested(int depth)
    {
        string inner = Repeated("x||''", 126);

        for (int level = 1; level < depth; level++)
        {
            inner = Repeated("x||''", 126) + ", max(" + inner + ")";
        }

        return $"{Value()} select length(max({inner})) from v";
    }

    /// <summary>
    /// The costliest shape (REVIEW-2H, third round): <c>max(v,v,...,max(v,v,...,max(...)))</c> over a CTE of one 65,000-byte value. SQLite computes the value once, and copies it deeply into
    /// every argument register, so each <c>v,</c> costs two bytes of statement and 65,000 bytes of memory; nesting keeps every level's arguments alive until the row is built.
    /// </summary>
    private static string BareNested(int perCall, int depth)
    {
        string references = string.Join(",", Enumerable.Repeat("v", perCall));
        string inner = references;

        for (int level = 1; level < depth; level++)
        {
            inner = references + ",max(" + inner + ")";
        }

        return $"with w(v) as (select printf('%.*c', 65000, 'x')) select length(max({inner})) from w";
    }

    private static async Task<(SqlConsoleResult Result, long Peak)> MeasureAsync(ConsoleBed bed, string statement)
    {
        raw.sqlite3_memory_highwater(1);
        SqlConsoleResult result = await bed.RunAsync(statement, cancellationToken: Token);

        return (result, raw.sqlite3_memory_highwater(0));
    }

    [Fact]
    public async Task The_measure_sees_the_memory_of_a_statement_that_the_limits_allow()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // 100 columns of 60,000 bytes: the most one row can hold, 6 MB. If the measure read 0 the other tests would pass for nothing.
        (SqlConsoleResult result, long peak) = await MeasureAsync(bed, $"{Value()} select {Repeated("x||''", 100)} from v");

        result.Succeeded.Should().BeTrue(result.Error?.MessageText);
        result.Columns.Should().HaveCount(100);
        peak.Should().BeGreaterThan(5L * 1000 * 1000, "SQLite's own memory statistics are on, and the row is built whole");
        peak.Should().BeLessThan(30L * 1000 * 1000);
    }

    [Fact]
    public async Task Nested_calls_of_fresh_values_cost_a_fraction_of_what_they_cost_at_1_MiB()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        string statement = Nested(8);

        (SqlConsoleResult result, long peak) = await MeasureAsync(bed, statement);

        statement.Length.Should().BeLessThan(SqliteConsoleRunner.MaxSqlBytes);
        result.Succeeded.Should().BeTrue(result.Error?.MessageText);
        peak.Should().BeLessThan(100L * 1000 * 1000, "12 levels of it took 1,457 MB at a value limit of 1 MiB");
    }

    [Fact]
    public async Task The_ordinary_shapes_stay_under_a_stated_peak_at_the_longest_statement_the_console_accepts()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // Nested calls of bare references to one value, as many levels as fit: two bytes of statement and a copy of 65,000 bytes each (REVIEW-2H, third round: 993 MB at 32 KiB).
        const int PerCall = 500;
        int depth = 1;
        while (BareNested(PerCall, depth + 1).Length <= SqliteConsoleRunner.MaxSqlBytes)
        {
            depth++;
        }

        string longest = BareNested(PerCall, depth);
        (SqlConsoleResult nested, long nestedPeak) = await MeasureAsync(bed, longest);

        longest.Length.Should().BeInRange(SqliteConsoleRunner.MaxSqlBytes - 1_100, SqliteConsoleRunner.MaxSqlBytes);
        nested.Succeeded.Should().BeTrue(nested.Error?.MessageText);
        nestedPeak.Should().BeGreaterThan(150L * 1000 * 1000, "the shape is a costly one, or the ceiling pins nothing");
        nestedPeak.Should().BeLessThan(LongestStatementBound, "half the statement's bytes in bare references of 64 KiB: about 250 MB at 8 KiB, for this shape");

        // The same bytes split the other way: few levels of calls of 990 arguments, which SQLite allows 1,000 of.
        string wide = BareNested(990, 4);
        wide.Length.Should().BeLessThanOrEqualTo(SqliteConsoleRunner.MaxSqlBytes);
        (SqlConsoleResult wideResult, long widePeak) = await MeasureAsync(bed, wide);
        wideResult.Succeeded.Should().BeTrue(wideResult.Error?.MessageText);
        widePeak.Should().BeLessThan(LongestStatementBound);

        // Hundreds of group_concat accumulators, the scalar max() evaluating each. SQLite counts aggregate terms against the column limit, so 150 are refused at the prepare; 100 are the most, and
        // with one row each holds 60 KB (6 MB), where with more rows one grows past the value limit and the statement stops.
        string Accumulators(int count) => string.Join(", ", Enumerable.Range(0, count).Select(static k => "length(group_concat(x||i||" + k.ToString(CultureInfo.InvariantCulture) + "))"));
        (SqlConsoleResult tooMany, long tooManyPeak) = await MeasureAsync(bed, $"with v(x) as (select printf('%.*c', {Big}, 'x')), s(i) as (select 1) select max({Accumulators(150)}) from s, v");
        (SqlConsoleResult oneRow, long oneRowPeak) = await MeasureAsync(bed, $"with v(x) as (select printf('%.*c', {Big}, 'x')), s(i) as (select 1) select max({Accumulators(100)}) from s, v");
        (SqlConsoleResult aggregates, long aggregatePeak) = await MeasureAsync(
            bed,
            $"with recursive s(i) as (select 1 union all select i + 1 from s where i < 40), v(x) as (select printf('%.*c', {Big}, 'x')) select max({Accumulators(100)}) from s, v");

        tooMany.Error!.MessageText.Should().Contain("aggregate terms");
        tooManyPeak.Should().BeLessThan(8L * 1000 * 1000, "it took 919 MB at the default limit");
        oneRow.Succeeded.Should().BeTrue(oneRow.Error?.MessageText);
        oneRowPeak.Should().BeLessThan(30L * 1000 * 1000);
        aggregatePeak.Should().BeLessThan(30L * 1000 * 1000);
        aggregates.Error!.SqlState.Should().Be("SQLITE_TOOBIG", "an accumulator grows past 64 KiB at its second row, and the statement stops there");

        // Hundreds of window functions.
        (SqlConsoleResult windows, long windowPeak) = await MeasureAsync(
            bed,
            $"with recursive s(i) as (select 1 union all select i + 1 from s where i < 40), v(x) as (select printf('%.*c', {Big}, 'x')) "
            + "select length(" + string.Join(" || ", Enumerable.Range(0, 200).Select(static k => "group_concat(x||i||" + k.ToString(CultureInfo.InvariantCulture) + ") over ()")) + ") from s, v");

        windowPeak.Should().BeLessThan(LongestStatementBound);
        windows.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task A_statement_that_refers_to_a_WITH_table_several_times_still_runs_and_returns_the_right_value()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // Small on purpose: what a statement that refers to a WITH table many times costs SQLite is not bounded by the limits (documented), and is not run here. This one says only that such a statement
        // is not refused, and answers.
        SqlConsoleResult numbers = await bed.RunAsync("with w(v) as (select 21) select v + v + v + v as four from w", cancellationToken: Token);
        SqlConsoleResult text = await bed.RunAsync("with w(v) as (select printf('%.*c', 1000, 'x')) select length(v || v || v) as chars, length(max(v, v, v)) as longest from w", cancellationToken: Token);

        numbers.Succeeded.Should().BeTrue(numbers.Error?.MessageText);
        numbers.Rows[0][0].Text.Should().Be("84");
        text.Succeeded.Should().BeTrue(text.Error?.MessageText);
        text.Rows[0].Select(static x => x.Text).Should().Equal("3000", "1000");
    }

    [Fact]
    public async Task A_distinct_subquery_row_of_2000_columns_is_refused_at_the_prepare_before_anything_is_built()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        string columns = Repeated("x", 2000);

        (SqlConsoleResult result, long peak) = await MeasureAsync(bed, $"{Value()} select count(*) from (select distinct {columns} from v)");

        result.Error!.SqlState.Should().Be("TOO_MANY_COLUMNS");
        result.Error.MessageText.Should().Be(SqliteWords.ConsoleTooManyColumns(100));
        result.Rows.Should().BeEmpty();
        peak.Should().BeLessThan(8L * 1000 * 1000, "it took 1,911 MB at the default column limit");
    }

    [Theory]
    [InlineData(40, "select {0}")]
    [InlineData(20, "with v(x) as (select printf('%.*c', 60000000, 'x')) select {0} from v")]
    public async Task The_statements_that_took_gigabytes_fail_at_the_value_limit_and_the_process_does_not_grow(int columns, string shape)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        string expression = columns == 40 ? "printf('%.*c', 60000000, 'x')" : "x";
        string statement = string.Format(CultureInfo.InvariantCulture, shape, Repeated(expression, columns));

        (SqlConsoleResult result, long peak) = await MeasureAsync(bed, statement);

        result.Succeeded.Should().BeFalse();
        result.Error!.SqlState.Should().Be("SQLITE_TOOBIG");
        result.Rows.Should().BeEmpty();
        peak.Should().BeLessThan(8L * 1000 * 1000, "the first value over the limit ends the statement, so nothing like 60 MB is ever built");
    }

    [Fact]
    public async Task A_statement_longer_than_the_console_reads_is_refused_with_its_own_sentence_and_nothing_ran()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        string longer = "select 1 as c" + new string(' ', SqliteConsoleRunner.MaxSqlBytes) + ";";

        SqlConsoleResult result = await bed.RunAsync(longer, cancellationToken: Token);
        SqlConsoleResult exact = await bed.RunAsync("select 1" + new string(' ', SqliteConsoleRunner.MaxSqlBytes - 8), cancellationToken: Token);

        result.Error!.SqlState.Should().Be("STATEMENT_TOO_LONG");
        result.Error.MessageText.Should().Be(SqliteWords.ConsoleStatementTooLong(SqliteConsoleRunner.MaxSqlBytes, SqliteConsoleRunner.MaxValueBytes)).And.Contain("8 KiB").And.Contain("64 KiB");
        exact.Succeeded.Should().BeTrue(exact.Error?.MessageText, "exactly the limit is not past it");
    }

    [Fact]
    public async Task A_value_under_the_limit_is_capped_for_its_cell_and_a_value_over_it_is_refused_before_it_is_built()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.MaxSqlConsoleRows = 100);

        SqlConsoleResult tooBig = await bed.RunAsync("select hex(zeroblob(20000000)) as t", cancellationToken: Token);
        SqlConsoleResult allowed = await bed.RunAsync(
            "with recursive n(i) as (select 1 union all select i + 1 from n where i < 10) select hex(zeroblob(20000)) as t, zeroblob(60000) as b from n",
            cancellationToken: Token);

        tooBig.Error!.SqlState.Should().Be("SQLITE_TOOBIG");
        allowed.Succeeded.Should().BeTrue(allowed.Error?.MessageText);
        allowed.Rows.Should().HaveCount(10);
        SqlCell text = allowed.Rows[0][0];
        text.IsTruncated.Should().BeTrue();
        text.FullLength.Should().Be(40_000, "the value's length in bytes");
        text.Text.Length.Should().BeLessThanOrEqualTo(ConsoleCellCaps.DefaultMaxCellLength + 1);
        SqlCell blob = allowed.Rows[0][1];
        blob.IsTruncated.Should().BeTrue();
        blob.FullLength.Should().Be(60_000);
        blob.Text.Should().StartWith("x'00000000").And.Contain("(60000 bytes)");
    }

    [Fact]
    public async Task A_stored_value_over_the_limit_is_not_selected_but_its_length_type_and_octets_are()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.Capabilities = SqliteCapabilities.All());
        using (SqliteConnection host = new(TestDatabase.HostString(bed.Path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE big (id INTEGER PRIMARY KEY, v BLOB)");
            TestDatabase.Execute(host, "INSERT INTO big (v) VALUES (zeroblob(102400))");
        }

        IDatabaseConsoleEngine engine = bed.Context.Services.GetService<IDatabaseConsoleEngine>()!;
        SqlConsoleResult selected = await bed.RunAsync("select v from big", cancellationToken: Token);
        SqlConsoleResult measures = await bed.RunAsync("select length(v), typeof(v), octet_length(v) from big", cancellationToken: Token);
        SqlConsoleResult part = await bed.RunAsync("select hex(substr(v, 1, 4)) as head from big", cancellationToken: Token);
        using IServiceScope scope = bed.Context.Services.CreateScope();
        TableRowPage browsed = await scope.ServiceProvider.GetRequiredService<ITableRowService>().ListRowsAsync(bed.StudioScope, "main", "big", new TableRowRequest(), Token);

        selected.Error!.SqlState.Should().Be("SQLITE_TOOBIG");
        engine.DescribeError(selected.Error, TimeSpan.FromSeconds(30), bed.Context.Services.GetService<IDatabaseSettings>()!.Text)
            .Should().Be(SqliteWords.ConsoleValueTooLarge).And.Contain("64 KiB").And.Contain("octet_length()");
        measures.Succeeded.Should().BeTrue(measures.Error?.MessageText);
        measures.Rows[0].Select(static x => x.Text).Should().Equal("102400", "blob", "102400");
        browsed.State.Should().Be(TableRowPageState.Loaded, "the browser's connection keeps its 64 MiB: the value it shows is capped by its own cell caps");
        part.Error!.SqlState.Should().Be("SQLITE_TOOBIG", "substr() reads the whole value first: only length(), typeof() and octet_length() are answered without reading it");
    }

    [Fact]
    public async Task A_result_of_101_columns_is_refused_at_the_prepare_and_one_of_100_runs()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // A statement that would never end if it were stepped: it is refused, so it neither ran nor held anything.
        SqlConsoleResult refused = await bed.RunAsync($"with recursive c(x) as (select 1 union all select x + 1 from c) select {Repeated("x", 101)} from c", cancellationToken: Token);
        SqlConsoleResult exact = await bed.RunAsync($"select {Repeated("1", 100)}", cancellationToken: Token);

        refused.Succeeded.Should().BeFalse();
        refused.Error!.SqlState.Should().Be("TOO_MANY_COLUMNS");
        refused.Error.MessageText.Should().Be("A result, a subquery or a view of this statement has more than 100 columns, which the SQL console does not read: name the columns you want, in each. Nothing ran.");
        refused.Rows.Should().BeEmpty();
        bed.Audit.Should().HaveCount(2);
        bed.Audit[1].Outcome.Should().Be(StudioActionOutcome.Failed);
        bed.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9205);
        exact.Succeeded.Should().BeTrue(exact.Error?.MessageText);
        exact.Columns.Should().HaveCount(100);
    }

    [Fact]
    public async Task The_limits_are_the_consoles_connections_alone_and_the_words_name_what_they_are()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // The module's own read connection, which the browser uses, keeps what D52 gave it.
        using SqliteReadConnection read = SqliteReadConnection.Create(TestDatabase.HostString(bed.Path));
        read.Open();
        raw.sqlite3_limit(read.Handle, raw.SQLITE_LIMIT_LENGTH, -1).Should().Be(SqliteReadConnection.MaxValueBytes);
        raw.sqlite3_limit(read.Handle, raw.SQLITE_LIMIT_SQL_LENGTH, -1).Should().BeGreaterThan(SqliteConsoleRunner.MaxSqlBytes);
        raw.sqlite3_limit(read.Handle, raw.SQLITE_LIMIT_COLUMN, -1).Should().BeGreaterThan(SqliteConsoleRunner.MaxResultColumns);

        SqliteConsoleRunner.MaxValueBytes.Should().Be(64 * 1024);
        SqliteConsoleRunner.MaxSqlBytes.Should().Be(8 * 1024).And.BeLessThan(DataStudio.Database.Services.StudioLogValue.MaxStatementLength, "9204 still keeps a statement whole up to 32 KB; the console reads less");
        SqliteWords.ConsoleValueTooLarge.Should().Contain("64 KiB");
        SqliteConsoleRunner.MaxResultColumns.Should().Be(100);
        SqliteText.Instance.ConsoleNote.Should().Contain("64 KiB").And.Contain("8 KiB").And.Contain("100 columns")
            .And.Contain("interrupts a running statement, a long scan, sort or count included").And.Contain("building of one row's values").And.Contain("SQLite's preparing of a statement")
            .And.Contain("not one that refers to a WITH table or a subquery many times").And.Contain("gigabytes").And.NotContain("function call").And.NotContain("256 MiB");
    }

    [Fact]
    public async Task A_host_table_with_more_than_100_columns_still_loads_joins_and_is_queried_by_column_and_browsed_and_a_select_star_is_refused()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.Capabilities = SqliteCapabilities.All());
        string columns = string.Join(", ", Enumerable.Range(1, 150).Select(static i => "c" + i.ToString(CultureInfo.InvariantCulture) + " INTEGER"));
        string arguments = string.Join(", ", Enumerable.Range(1, 120).Select(static i => "c" + i.ToString(CultureInfo.InvariantCulture)));

        using (SqliteConnection host = new(TestDatabase.HostString(bed.Path)))
        {
            host.Open();
            TestDatabase.Execute(host, $"CREATE TABLE wide (id INTEGER PRIMARY KEY, {columns}, many INTEGER GENERATED ALWAYS AS (coalesce({arguments})) VIRTUAL)");
            TestDatabase.Execute(host, "INSERT INTO wide (id, c7) VALUES (1, 70)");
            TestDatabase.Execute(host, "CREATE VIEW wv AS SELECT * FROM wide");
        }

        SqlConsoleResult some = await bed.RunAsync("select id, c7, many from wide", cancellationToken: Token);
        SqlConsoleResult joined = await bed.RunAsync("select w.c7, o.name from wide w join o on o.id = w.id", cancellationToken: Token);
        SqlConsoleResult all = await bed.RunAsync("select * from wide", cancellationToken: Token);
        SqlConsoleResult view = await bed.RunAsync("select c7 from wv", cancellationToken: Token);

        some.Succeeded.Should().BeTrue(some.Error?.MessageText);
        some.Rows[0].Select(static x => x.Text).Should().Equal("1", "70", "70");
        joined.Succeeded.Should().BeTrue(joined.Error?.MessageText);
        all.Error!.SqlState.Should().Be("TOO_MANY_COLUMNS");
        view.Error!.SqlState.Should().Be("TOO_MANY_COLUMNS", "a select through a view wider than 100 columns is refused, narrow or not: the cost of the limit, documented");
        view.Error.MessageText.Should().Be(SqliteWords.ConsoleTooManyColumns(100));

        // The browser's connection is unchanged: the table lists, its row opens, with every column.
        using IServiceScope scope = bed.Context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        TableRowPage page = await rows.ListRowsAsync(bed.StudioScope, "main", "wide", new TableRowRequest(), Token);
        page.State.Should().Be(TableRowPageState.Loaded);
        (await rows.GetRowAsync(bed.StudioScope, "main", "wide", new Dictionary<string, string> { ["id"] = "i:1" }, Token)).Found.Should().BeTrue();
    }

    [Fact]
    public async Task A_host_schema_with_a_function_of_200_arguments_and_a_create_text_over_1_MiB_still_lets_the_console_and_the_browser_read_other_tables()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.Capabilities = SqliteCapabilities.All());
        string arguments = string.Join(", ", Enumerable.Range(1, 200).Select(static i => i.ToString(CultureInfo.InvariantCulture)));
        string literal = new('x', 1_300_000);

        using (SqliteConnection host = new(TestDatabase.HostString(bed.Path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE manyargs (id INTEGER PRIMARY KEY, a INTEGER, b INTEGER GENERATED ALWAYS AS (coalesce(" + arguments + ")) VIRTUAL)");
            TestDatabase.Execute(host, "INSERT INTO manyargs (id, a) VALUES (1, 5)");
            TestDatabase.Execute(host, "CREATE TABLE longcreate (id INTEGER PRIMARY KEY, s TEXT CHECK (s <> '" + literal + "'))");
            TestDatabase.Execute(host, "INSERT INTO longcreate (id, s) VALUES (1, 'ok')");
        }

        SqlConsoleResult one = await bed.RunAsync("select 1 as one", cancellationToken: Token);
        SqlConsoleResult other = await bed.RunAsync("select count(*) from t", cancellationToken: Token);
        SqlConsoleResult own = await bed.RunAsync("select s from longcreate", cancellationToken: Token);
        using IServiceScope scope = bed.Context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        TableRowPage args = await rows.ListRowsAsync(bed.StudioScope, "main", "manyargs", new TableRowRequest(), Token);
        TableRowPage create = await rows.ListRowsAsync(bed.StudioScope, "main", "longcreate", new TableRowRequest(), Token);

        one.Succeeded.Should().BeTrue(one.Error?.MessageText, "the schema was read first, under the limits it was written under");
        other.Rows[0][0].Text.Should().Be("100");
        own.Rows[0][0].Text.Should().Be("ok");
        args.State.Should().Be(TableRowPageState.Loaded);
        create.State.Should().Be(TableRowPageState.Loaded);
    }
}
