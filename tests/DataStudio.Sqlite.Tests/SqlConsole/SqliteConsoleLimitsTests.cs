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

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>The collection that holds the tests that read SQLite's process-wide memory statistics: nothing else runs beside them, so what they read is theirs.</summary>
[CollectionDefinition(SqliteConsoleLimitsTests.CollectionName, DisableParallelization = true)]
public sealed class SqliteConsoleMemoryDefinition;

/// <summary>
/// One row of a console statement is bounded in memory (REVIEW-2H, F1, P205C): SQLite builds every column of a row before it returns it and an interrupt cannot stop it inside the row, so
/// the console's connection - and only the console's - has a 1 MiB value limit, 127 function arguments, and refuses a result of over 100 columns before a step.
/// </summary>
/// <remarks>
/// The memory is SQLite's own: <c>sqlite3_memory_highwater</c> of the process, reset before each measure. It is process-wide, so the tests are in a collection that runs alone.
/// </remarks>
[Collection(CollectionName)]
public sealed class SqliteConsoleLimitsTests
{
    internal const string CollectionName = "SqliteConsoleMemory";

    /// <summary>
    /// The most SQLite may allocate at once for a row the limits allow: 100 columns of 1,000,000 bytes measured 102 MB (97.5 MiB), so 160 MiB is that and room, and well under the 1.27 GB and
    /// 4.6 GB the same statements took without the limits (REVIEW-2H).
    /// </summary>
    private const long PeakBound = 160L * 1024 * 1024;

    /// <summary>The most SQLite may allocate for a statement that fails at the value limit: measured about 1 MB.</summary>
    private const long RefusedBound = 8L * 1024 * 1024;

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static string Repeated(string expression, int times) => string.Join(", ", Enumerable.Repeat(expression, times));

    private static long HighwaterAfter(Action act)
    {
        raw.sqlite3_memory_highwater(1);
        act();

        return raw.sqlite3_memory_highwater(0);
    }

    [Fact]
    public async Task The_most_a_row_may_hold_is_100_columns_of_the_value_limit_and_the_measure_sees_it()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // 100 columns of 1,000,000 bytes: the most the limits let one row hold, about 100 MB. If this read 0 the other tests would pass for nothing.
        long peak = 0;
        SqlConsoleResult? result = null;
        raw.sqlite3_memory_highwater(1);
        result = await bed.RunAsync($"with v(x) as (select printf('%.*c', 1000000, 'x')) select {Repeated("x", 100)} from v", cancellationToken: Token);
        peak = raw.sqlite3_memory_highwater(0);

        result.Succeeded.Should().BeTrue(result.Error?.MessageText);
        result.Columns.Should().HaveCount(100);
        peak.Should().BeGreaterThan(50L * 1024 * 1024, "SQLite's own memory statistics are on, and the row is built whole");
        peak.Should().BeLessThan(PeakBound, "100 columns of the value limit: bounded by the limits, not by the visitor");
    }

    [Theory]
    [InlineData(40, "select " + "{0}")]
    [InlineData(20, "with v(x) as (select printf('%.*c', 60000000, 'x')) select {0} from v")]
    public async Task The_statements_that_took_gigabytes_fail_at_the_value_limit_and_the_process_does_not_grow(int columns, string shape)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        string expression = columns == 40 ? "printf('%.*c', 60000000, 'x')" : "x";
        string statement = string.Format(CultureInfo.InvariantCulture, shape, Repeated(expression, columns));
        SqlConsoleResult? result = null;

        raw.sqlite3_memory_highwater(1);
        result = await bed.RunAsync(statement, cancellationToken: Token);
        long peak = raw.sqlite3_memory_highwater(0);

        result.Succeeded.Should().BeFalse();
        result.Error!.SqlState.Should().Be("SQLITE_TOOBIG");
        result.Rows.Should().BeEmpty();
        peak.Should().BeLessThan(RefusedBound, "the first value over the limit ends the statement, so nothing like 60 MB is ever built");
    }

    [Fact]
    public async Task A_value_of_tens_of_megabytes_is_refused_by_the_limit_before_it_is_built_and_the_cap_still_cuts_what_the_limit_allows()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.MaxSqlConsoleRows = 100);
        long before = GC.GetTotalAllocatedBytes(precise: false);

        SqlConsoleResult tooBig = await bed.RunAsync("select hex(zeroblob(20000000)) as t", cancellationToken: Token);
        SqlConsoleResult allowed = await bed.RunAsync(
            "with recursive n(i) as (select 1 union all select i + 1 from n where i < 10) select hex(zeroblob(400000)) as t, zeroblob(900000) as b from n",
            cancellationToken: Token);

        long allocated = GC.GetTotalAllocatedBytes(precise: false) - before;
        tooBig.Error!.SqlState.Should().Be("SQLITE_TOOBIG");
        allowed.Succeeded.Should().BeTrue(allowed.Error?.MessageText);
        allowed.Rows.Should().HaveCount(10);
        SqlCell text = allowed.Rows[0][0];
        text.IsTruncated.Should().BeTrue();
        text.FullLength.Should().Be(800_000, "the value's length in bytes");
        text.Text.Length.Should().BeLessThanOrEqualTo(ConsoleCellCaps.DefaultMaxCellLength + 1);
        SqlCell blob = allowed.Rows[0][1];
        blob.IsTruncated.Should().BeTrue();
        blob.FullLength.Should().Be(900_000);
        blob.Text.Should().StartWith("x'00000000").And.Contain("(900000 bytes)");

        // Ten rows of an 800 KB text copied whole would be 16 MB as strings; the cap copies 1 KB of each. Nothing near it was allocated: nothing else runs beside this test.
        allocated.Should().BeLessThan(8L * 1024 * 1024);
    }

    [Fact]
    public async Task A_stored_value_over_the_limit_is_not_selected_but_its_length_is()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.Capabilities = SqliteCapabilities.All());
        using (SqliteConnection host = new(TestDatabase.HostString(bed.Path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE big (id INTEGER PRIMARY KEY, v BLOB)");
            TestDatabase.Execute(host, "INSERT INTO big (v) VALUES (zeroblob(2097152))");
        }

        IDatabaseConsoleEngine engine = bed.Context.Services.GetService<IDatabaseConsoleEngine>()!;
        SqlConsoleResult selected = await bed.RunAsync("select v from big", cancellationToken: Token);
        SqlConsoleResult length = await bed.RunAsync("select length(v) from big", cancellationToken: Token);
        SqlConsoleResult part = await bed.RunAsync("select hex(substr(v, 1, 4)) as head from big", cancellationToken: Token);
        using IServiceScope scope = bed.Context.Services.CreateScope();
        TableRowPage browsed = await scope.ServiceProvider.GetRequiredService<ITableRowService>().ListRowsAsync(bed.StudioScope, "main", "big", new TableRowRequest(), Token);

        selected.Error!.SqlState.Should().Be("SQLITE_TOOBIG");
        engine.DescribeError(selected.Error, TimeSpan.FromSeconds(30), bed.Context.Services.GetService<IDatabaseSettings>()!.Text)
            .Should().Contain("1 MiB").And.Contain("length()");
        length.Rows[0][0].Text.Should().Be("2097152");
        browsed.State.Should().Be(TableRowPageState.Loaded, "the browser's connection keeps its 64 MiB: the value it shows is capped by its own cell caps");
        part.Error!.SqlState.Should().Be("SQLITE_TOOBIG", "substr() reads the whole value first: only length() is answered without reading it");
    }

    [Fact]
    public async Task A_result_of_101_columns_is_refused_after_the_prepare_and_before_a_step_and_one_of_100_runs()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // A statement that would never end if it were stepped, and whose rows are not capped by anything but the row cap: it is refused, so it neither ran nor held anything.
        SqlConsoleResult refused = await bed.RunAsync($"with recursive c(x) as (select 1 union all select x + 1 from c) select {Repeated("x", 101)} from c", cancellationToken: Token);
        SqlConsoleResult exact = await bed.RunAsync($"select {Repeated("1", 100)}", cancellationToken: Token);

        refused.Succeeded.Should().BeFalse();
        refused.Error!.SqlState.Should().Be("TOO_MANY_COLUMNS");
        refused.Error.MessageText.Should().Be("This statement returns 101 columns, and the SQL console returns at most 100: name the columns you want. Nothing ran.");
        refused.Rows.Should().BeEmpty();
        bed.Audit.Should().HaveCount(2);
        bed.Audit[1].Succeeded.Should().BeFalse();
        bed.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9205);
        exact.Succeeded.Should().BeTrue(exact.Error?.MessageText);
        exact.Columns.Should().HaveCount(100);
    }

    [Fact]
    public async Task The_limits_are_the_consoles_connections_alone_and_the_words_name_what_they_are()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // The console's connection is the one that lowers them: the module's own read connection, which the browser uses, keeps the 64 MiB of D52.
        using SqliteReadConnection read = SqliteReadConnection.Create(TestDatabase.HostString(bed.Path));
        read.Open();
        raw.sqlite3_limit(read.Handle, raw.SQLITE_LIMIT_LENGTH, -1).Should().Be(SqliteReadConnection.MaxValueBytes);
        raw.sqlite3_limit(read.Handle, raw.SQLITE_LIMIT_FUNCTION_ARG, -1).Should().BeGreaterThanOrEqualTo(SqliteConsoleRunner.MaxFunctionArguments);

        SqliteConsoleRunner.MaxValueBytes.Should().Be(1024 * 1024);
        SqliteWords.ConsoleValueTooLarge.Should().Contain("1 MiB");
        SqliteText.Instance.ConsoleNote.Should().Contain("1 MiB").And.Contain("100 columns").And.Contain("is interrupted").And.Contain("one function call that builds one value").And.NotContain("between rows");
        SqliteConsoleRunner.MaxResultColumns.Should().Be(100);
        SqliteConsoleRunner.MaxFunctionArguments.Should().Be(127);
        SqliteReadConnection.MaxValueBytes.Should().BeGreaterThan(SqliteConsoleRunner.MaxValueBytes);
    }

    [Fact]
    public async Task A_host_table_with_more_than_100_columns_and_a_generated_column_with_many_arguments_still_loads_browses_and_is_queried()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.Capabilities = SqliteCapabilities.All());
        string columns = string.Join(", ", Enumerable.Range(1, 150).Select(static i => "c" + i.ToString(CultureInfo.InvariantCulture) + " INTEGER"));
        string arguments = string.Join(", ", Enumerable.Range(1, 120).Select(static i => "c" + i.ToString(CultureInfo.InvariantCulture)));

        using (SqliteConnection host = new(TestDatabase.HostString(bed.Path)))
        {
            host.Open();
            TestDatabase.Execute(host, $"CREATE TABLE wide (id INTEGER PRIMARY KEY, {columns}, many INTEGER GENERATED ALWAYS AS (coalesce({arguments})) VIRTUAL)");
            TestDatabase.Execute(host, "INSERT INTO wide (id, c7) VALUES (1, 70)");
        }

        SqlConsoleResult some = await bed.RunAsync("select id, c7, many from wide", cancellationToken: Token);
        SqlConsoleResult all = await bed.RunAsync("select * from wide", cancellationToken: Token);

        some.Succeeded.Should().BeTrue(some.Error?.MessageText);
        some.Rows[0].Select(static x => x.Text).Should().Equal("1", "70", "70");
        all.Error!.SqlState.Should().Be("TOO_MANY_COLUMNS", "152 columns is more than the console returns, and it is refused as that - not as a schema that would not load");

        // The browser's connection is unchanged: the table lists, its row opens, with every column.
        using IServiceScope scope = bed.Context.Services.CreateScope();
        ITableRowService rows = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        TableRowPage page = await rows.ListRowsAsync(bed.StudioScope, "main", "wide", new TableRowRequest(), Token);
        page.State.Should().Be(TableRowPageState.Loaded);
        (await rows.GetRowAsync(bed.StudioScope, "main", "wide", new Dictionary<string, string> { ["id"] = "i:1" }, Token)).Found.Should().BeTrue();
    }

    [Fact]
    public async Task A_host_schema_with_a_function_of_more_arguments_than_the_consoles_limit_is_said_so_and_does_not_hurt_the_browser()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.Capabilities = SqliteCapabilities.All());
        string arguments = string.Join(", ", Enumerable.Range(1, 200).Select(static i => i.ToString(CultureInfo.InvariantCulture)));

        using (SqliteConnection host = new(TestDatabase.HostString(bed.Path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE manyargs (id INTEGER PRIMARY KEY, a INTEGER, b INTEGER GENERATED ALWAYS AS (coalesce(" + arguments + ")) VIRTUAL)");
            TestDatabase.Execute(host, "INSERT INTO manyargs (id, a) VALUES (1, 5)");
        }

        SqlConsoleResult other = await bed.RunAsync("select 1 as one", cancellationToken: Token);
        using IServiceScope scope = bed.Context.Services.CreateScope();
        TableRowPage page = await scope.ServiceProvider.GetRequiredService<ITableRowService>().ListRowsAsync(bed.StudioScope, "main", "manyargs", new TableRowRequest(), Token);

        other.Succeeded.Should().BeFalse("the schema is read under the console's 127-argument limit and one function has 200");
        other.Error!.SqlState.Should().Be("SQLITE_CORRUPT");
        other.Error.MessageText.Should().Be(SqliteWords.ConsoleSchemaFunctionLimit(127)).And.Contain("not damaged").And.NotContain("malformed");
        page.State.Should().Be(TableRowPageState.Loaded, "the browser's connection keeps SQLite's own limit");
    }
}
