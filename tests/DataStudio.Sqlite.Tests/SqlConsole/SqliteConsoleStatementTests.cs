using System.Diagnostics;

using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>
/// What the SQLite console runs, on real files and through the kit's real service (P205B, D52): one statement of any storage class, SQLite's own tail deciding that there is only one, every
/// statement that writes refused while SQLite prepares it - with nothing run and the file byte-identical - and a runaway stopped by the mechanism, not by a clock.
/// </summary>
public sealed class SqliteConsoleStatementTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_select_of_every_storage_class_is_read_as_the_value_it_is()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync("select 42 as i, 2.5 as r, 'text' as t, x'cafe' as b, null as n, true as flag", cancellationToken: Token);

        result.Succeeded.Should().BeTrue();
        result.Columns.Select(static x => x.Name).Should().Equal("i", "r", "t", "b", "n", "flag");
        result.Columns.Select(static x => x.TypeName).Should().OnlyContain(static x => x == string.Empty, "an expression has no declared type");
        IReadOnlyList<SqlCell> row = result.Rows.Should().ContainSingle().Subject;
        row[0].Should().Be(new SqlCell("42", SqlCellKind.Number, false, 2));
        row[1].Should().Be(new SqlCell("2.5", SqlCellKind.Number, false, 3, "2.5"), "a real carries its exact form beside SQLite's print");
        row[2].Should().Be(new SqlCell("text", SqlCellKind.Text, false, 4));
        row[3].Should().Be(new SqlCell("x'cafe' (2 bytes)", SqlCellKind.Binary, false, 2));
        row[4].Should().Be(SqlCell.Null);
        row[5].Kind.Should().Be(SqlCellKind.Number);
        result.PlanJson.Should().BeNull();
        result.PlanTree.Should().BeNull();
    }

    [Fact]
    public async Task A_cell_of_a_column_that_declares_a_type_takes_its_kind_from_the_value_and_the_declaration()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync("select id, label from seq order by id", cancellationToken: Token);

        result.Columns.Select(static x => (x.Name, x.TypeName)).Should().Equal(("id", "INTEGER"), ("label", "TEXT"));
        result.Rows.Select(static x => x[1].Text).Should().Equal("a", "b");
    }

    [Theory]
    [InlineData("select 1;")]
    [InlineData("select 1; ")]
    [InlineData("select 1 -- a trailing comment")]
    [InlineData("select 1; /* and another */")]
    [InlineData("select 1;;")]
    [InlineData("-- before\nselect 1")]
    public async Task A_trailing_semicolon_and_comments_are_not_a_second_statement(string statement)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync(statement, cancellationToken: Token);

        result.Succeeded.Should().BeTrue(result.Error?.MessageText);
        result.Rows.Should().ContainSingle();
    }

    [Theory]
    [InlineData("select 1; select 2")]
    [InlineData("select 1; delete from t")]
    [InlineData("select 1; this is not sql")]
    [InlineData("select 1;\n-- c\ninsert into t (x) values ('y')")]
    public async Task A_second_statement_fails_on_sqlites_own_tail_and_nothing_runs(string statement)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        (IReadOnlyDictionary<string, string> fingerprint, string[] files) = bed.Snapshot();

        SqlConsoleResult result = await bed.RunAsync(statement, cancellationToken: Token);

        result.Succeeded.Should().BeFalse();
        result.Rows.Should().BeEmpty();
        result.Error.Should().NotBeNull();
        result.Error!.SqlState.Should().Be("ONE_STATEMENT");
        result.Error.Position.Should().Be(statement.IndexOf(';', StringComparison.Ordinal) + 2, "one-based, the first character after the first statement's semicolon");
        bed.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        bed.ShouldBeUnchanged(fingerprint, files);
    }

    [Fact]
    public async Task The_carets_offset_is_in_the_statement_as_typed_also_behind_an_explain_prefix()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        IDatabaseConsoleEngine engine = bed.Context.Services.GetService<IDatabaseConsoleEngine>()!;

        SqlConsoleResult plain = await bed.RunAsync("select 1; select 2", cancellationToken: Token);
        SqlConsoleResult planned = await bed.RunAsync("select 1; select 2", SqlExplain.Plan, Token);

        engine.ErrorOffset(plain.Error!, engine.Wrap(string.Empty, SqlExplain.None)).Should().Be(9, "the space after the semicolon, zero-based");
        engine.ErrorOffset(planned.Error!, engine.Wrap(string.Empty, SqlExplain.Plan)).Should().Be(9);
        engine.ErrorOffset(new SqlError("SQLITE_ERROR", "x", 0, null, null), engine.Wrap(string.Empty, SqlExplain.None)).Should().Be(-1, "SQLite gives no offset");
    }

    [Fact]
    public async Task A_text_with_nothing_but_a_semicolon_is_a_sentence_and_not_a_run()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync(";", cancellationToken: Token);

        result.Error.Should().NotBeNull().And.Subject.As<SqlError>().SqlState.Should().Be("NO_STATEMENT");
    }

    public static TheoryData<string> Writes() =>
    [
        "insert into t (x) values ('y')",
        "update t set x = 'z'",
        "delete from t",
        "create table made (a)",
        "drop table t",
        "alter table t add column more",
        "create index ix_made on t (owner)",
        "replace into t (id, x) values (1, 'y')",
        "attach ':memory:' as other",
        "attach database 'other.db' as other",
        "vacuum",
        "vacuum into 'copy.db'",
        "pragma user_version = 3",
        "pragma journal_mode = delete",
        "pragma query_only = 0",
        "pragma optimize",
        "pragma wal_checkpoint(truncate)",
        "select load_extension('nothing')",
        "select fts3_tokenizer('x')",
        "reindex",
        "analyze",
        "explain query plan insert into t (x) values ('y')",
        "explain query plan delete from t",
        "explain query plan update t set x = 'z'",
        "explain query plan create table made (a)",
        "explain query plan attach ':memory:' as other",
        "explain insert into t (x) values ('y')",
    ];

    // Every one is refused by the authorizer while SQLite prepares it, but VACUUM and VACUUM INTO: they prepare, and are refused at their first step by the ATTACH they run (measured: no
    // file is created). The outcome is the same - SQLITE_AUTH, nothing written - which is what the test holds.
    [Theory]
    [MemberData(nameof(Writes))]
    public async Task A_statement_that_writes_fails_so_nothing_is_written_and_the_file_is_byte_identical(string statement)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        (IReadOnlyDictionary<string, string> fingerprint, string[] files) = bed.Snapshot();
        statement = statement.Replace("'copy.db'", "'" + bed.Folder.Replace('\\', '/') + "/copy.db'", StringComparison.Ordinal);

        SqlConsoleResult result = await bed.RunAsync(statement, cancellationToken: Token);

        result.Succeeded.Should().BeFalse();
        result.Rows.Should().BeEmpty();
        result.Error.Should().NotBeNull();
        result.Error!.SqlState.Should().Be("SQLITE_AUTH", result.Error.MessageText);
        bed.Audit.Should().ContainSingle().Which.Should().Match<DataStudio.Services.StudioActionLogEntry>(static x => x.Outcome == StudioActionOutcome.Failed && x.Message!.StartsWith("SQLITE_AUTH:", StringComparison.Ordinal));
        bed.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9205);
        bed.Logs.Lines.Should().NotContain(static x => x.EventId == 9204);
        bed.ShouldBeUnchanged(fingerprint, files);
        Directory.GetFiles(bed.Folder, "copy.db*").Should().BeEmpty("VACUUM INTO wrote no copy");
        (await bed.RunAsync("select count(*) from t", cancellationToken: Token)).Rows[0][0].Text.Should().Be("100", "the table is as it was");
    }

    [Fact]
    public async Task The_explain_button_on_a_write_is_refused_the_same_way()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync("delete from t", SqlExplain.Plan, Token);

        result.Error!.SqlState.Should().Be("SQLITE_AUTH");
        result.PlanTree.Should().BeNull();
    }

    [Fact]
    public async Task A_refused_statement_is_told_to_the_visitor_with_the_guards_headline_above_sqlites_own_words()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        IDatabaseConsoleEngine engine = bed.Context.Services.GetService<IDatabaseConsoleEngine>()!;

        SqlConsoleResult result = await bed.RunAsync("delete from t", cancellationToken: Token);

        engine.DescribeError(result.Error!, TimeSpan.FromSeconds(30), bed.Context.Services.GetService<DataStudio.Database.Services.Settings.IDatabaseSettings>()!.Text)
            .Should().StartWith("Refused by the read guard.").And.Contain("read-only").And.Contain("query_only").And.Contain("authorizer");
        result.Error!.MessageText.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("begin")]
    [InlineData("savepoint s1")]
    [InlineData("begin; ")]
    [InlineData("pragma compile_options")]
    [InlineData("pragma page_count")]
    [InlineData("pragma table_info(t)")]
    [InlineData("pragma journal_mode")]
    [InlineData("select * from pragma_table_list")]
    [InlineData("with recursive c(x) as (select 1 union all select x + 1 from c where x < 5) select x from c")]
    public async Task Transaction_control_and_the_pragma_reads_the_authorizer_allows_run_and_end_with_the_call(string statement)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        (IReadOnlyDictionary<string, string> fingerprint, string[] files) = bed.Snapshot();

        SqlConsoleResult result = await bed.RunAsync(statement, cancellationToken: Token);

        result.Succeeded.Should().BeTrue(result.Error?.MessageText);
        bed.ShouldBeUnchanged(fingerprint, files);
        (await bed.RunAsync("select count(*) from t", cancellationToken: Token)).Rows[0][0].Text.Should().Be("100", "the next call has a connection of its own: nothing is left open");
    }

    [Theory]
    [InlineData("begin immediate")]
    [InlineData("begin exclusive")]
    public async Task A_transaction_that_would_take_the_write_lock_is_refused_as_read_only_with_the_guards_headline(string statement)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        IDatabaseConsoleEngine engine = bed.Context.Services.GetService<IDatabaseConsoleEngine>()!;

        SqlConsoleResult result = await bed.RunAsync(statement, cancellationToken: Token);

        result.Error!.SqlState.Should().Be("SQLITE_READONLY");
        engine.DescribeError(result.Error, TimeSpan.FromSeconds(30), bed.Context.Services.GetService<DataStudio.Database.Services.Settings.IDatabaseSettings>()!.Text)
            .Should().Be(SqliteWords.ConsoleRefusedByGuard);
    }

    [Fact]
    public async Task A_runaway_statement_is_interrupted_when_the_budget_runs_out_and_the_visitor_is_told_which_option_sets_it()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.QueryTimeout = TimeSpan.FromSeconds(1));
        IDatabaseConsoleEngine engine = bed.Context.Services.GetService<IDatabaseConsoleEngine>()!;

        Stopwatch watch = Stopwatch.StartNew();
        SqlConsoleResult result = await bed.RunAsync("with recursive c(x) as (select 1 union all select x + 1 from c) select count(*) from c", cancellationToken: Token);
        watch.Stop();

        // The mechanism, not the clock: the statement counts to infinity, so that it ended at all is the interrupt; the bound is generous on purpose.
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30));
        result.Error!.SqlState.Should().Be("SQLITE_INTERRUPT");
        result.Error.MessageText.Should().Contain("1 s");
        engine.DescribeError(result.Error, TimeSpan.FromSeconds(1), bed.Context.Services.GetService<DataStudio.Database.Services.Settings.IDatabaseSettings>()!.Text)
            .Should().Be("Statement timed out after 1 s. SqliteOptions.QueryTimeout is what sets that.");
        bed.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        (await bed.RunAsync("select 1", cancellationToken: Token)).Succeeded.Should().BeTrue("no transaction or reader was left by the interrupted statement");
    }

    [Fact]
    public async Task A_run_cancelled_through_the_circuits_token_is_audited_as_cancelled_and_rethrown()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        using CancellationTokenSource cancel = new();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => bed.RunAsync("with recursive c(x) as (select 1 union all select x + 1 from c) select count(*) from c", cancellationToken: cancel.Token));

        bed.Audit.Should().ContainSingle().Which.Should().Match<DataStudio.Services.StudioActionLogEntry>(static x => x.Outcome == StudioActionOutcome.Failed && x.Message == "cancelled");
    }

    [Fact]
    public async Task A_runaway_statement_of_the_console_is_stopped_inside_the_call_when_the_token_is_cancelled_once_it_is_running()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(60));
        using CancellationTokenSource cancel = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConsoleLimits limits = new(500, TimeSpan.FromSeconds(60), ConsoleCellCaps.Default);

        // The delegate says it is about to run the statement; the interrupt is repeated until the call ends, so it lands whether the statement has begun or not - what it proves is that the
        // console's run is the one the interrupt stops, and that it ends as the caller's cancellation and not as a result.
        Task<ConsoleOutcome> call = runner.RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                started.SetResult();
                return SqliteConsoleRunner.Run(connection, "with recursive c(x) as (select 1 union all select x + 1 from c) select count(*) from c", limits);
            },
            cancel.Token);

        await started.Task.WaitAsync(Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(30), Token));
    }

    [Fact]
    public async Task The_row_cap_stops_the_reader_one_row_past_it_and_no_limit_is_appended()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.MaxSqlConsoleRows = 5);

        SqlConsoleResult capped = await bed.RunAsync("select * from t", cancellationToken: Token);
        SqlConsoleResult exact = await bed.RunAsync("select * from t limit 5", cancellationToken: Token);

        capped.Rows.Should().HaveCount(5);
        capped.Truncated.Should().BeTrue();
        capped.RowLimit.Should().Be(5);
        exact.Rows.Should().HaveCount(5);
        exact.Truncated.Should().BeFalse("exactly the cap is not past it");
    }

    [Fact]
    public async Task A_text_cut_for_its_cap_never_lands_inside_a_character()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        // 700 three-byte characters are 2,100 bytes: past the 1,024-byte cap, which falls between the bytes of a character.
        SqlConsoleResult result = await bed.RunAsync("select replace(hex(zeroblob(700)), '00', char(8364)) as t", cancellationToken: Token);

        SqlCell cell = result.Rows[0][0];
        cell.IsTruncated.Should().BeTrue();
        cell.FullLength.Should().Be(2100);
        cell.Text.Should().EndWith("…").And.NotContain("\uFFFD");
        cell.Text[..^1].Should().MatchRegex("^\u20AC+$").And.HaveLength(341);
    }

    [Fact]
    public async Task A_value_past_the_connections_limit_is_a_sqlite_error_with_the_headline_that_says_what_it_is()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        IDatabaseConsoleEngine engine = bed.Context.Services.GetService<IDatabaseConsoleEngine>()!;

        SqlConsoleResult result = await bed.RunAsync("select zeroblob(70000000)", cancellationToken: Token);

        result.Error!.SqlState.Should().Be("SQLITE_TOOBIG");
        result.Error.MessageText.Should().Contain("too big");
        engine.DescribeError(result.Error, TimeSpan.FromSeconds(30), bed.Context.Services.GetService<DataStudio.Database.Services.Settings.IDatabaseSettings>()!.Text)
            .Should().Be(SqliteWords.ConsoleValueTooLarge).And.Contain("64 KiB");
    }

    [Theory]
    [InlineData("selec 1", "SQLITE_ERROR", "syntax error")]
    [InlineData("select * from nope", "SQLITE_ERROR", "no such table: nope")]
    [InlineData("select nope from t", "SQLITE_ERROR", "no such column: nope")]
    public async Task A_statement_error_says_sqlites_own_words_because_they_are_the_visitors_own(string statement, string state, string words)
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync(statement, cancellationToken: Token);

        result.Error!.SqlState.Should().Be(state);
        result.Error.MessageText.Should().Contain(words);
        bed.Audit.Should().ContainSingle().Which.Message.Should().StartWith(state + ": ");
        bed.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9205);
    }

    [Fact]
    public async Task A_database_that_cannot_be_opened_says_a_sentence_and_never_a_path_and_is_audited_as_a_failure()
    {
        string secret = "secret-folder-" + Guid.NewGuid().ToString("N");
        using TempFolder folder = new();
        string missing = Path.Combine(folder.Path, secret, "missing.db");
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.AddDataSource("gone", _ => new SqliteTestDataSource(TestDatabase.HostString(missing))));

        SqlConsoleResult result = await bed.Service.RunSqlAsync(new DataStudio.Database.Services.StudioScope("gone", "gone", null), new SqlConsoleRequest("select 1"), Token);

        result.Succeeded.Should().BeFalse();
        result.Error!.SqlState.Should().Be("SQLITE_CANTOPEN");
        result.Error.MessageText.Should().Be("The database file does not exist yet, and looking creates nothing.", "no path is in the sentence (D33)");
        bed.Audit.Should().ContainSingle().Which.Should().Match<DataStudio.Services.StudioActionLogEntry>(static x => x.Outcome == StudioActionOutcome.Failed);
        bed.Audit[0].Message.Should().NotContain(secret);
        bed.Logs.Lines.Should().NotContain(x => x.Message.Contains(secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_file_that_is_not_a_database_says_a_sentence_and_never_what_sqlite_said_of_it()
    {
        using TempFolder folder = new();
        string path = folder.File("notadb-" + Guid.NewGuid().ToString("N") + ".db");
        await File.WriteAllTextAsync(path, "this is not a SQLite database, it is " + new string('x', 4096), Token);
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(options => options.AddDataSource("junk", _ => new SqliteTestDataSource(TestDatabase.HostString(path))));

        SqlConsoleResult result = await bed.Service.RunSqlAsync(new DataStudio.Database.Services.StudioScope("junk", "junk", null), new SqlConsoleRequest("select 1"), Token);

        result.Succeeded.Should().BeFalse();
        result.Error!.SqlState.Should().BeOneOf("SQLITE_NOTADB", "SQLITE_CORRUPT");
        result.Error.MessageText.Should().Contain("damaged or is not a database").And.NotContain(folder.Path);
    }
}
