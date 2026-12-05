using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>
/// <c>EXPLAIN QUERY PLAN</c> as a tree (P205B): the Plan button and a typed plan give the kit neutral nodes and never a JSON plan (REVIEW-2G, B6), a typed <c>EXPLAIN</c> of opcodes is a
/// grid, and the engine's advisory pieces - the prefix before the gate, the text it reads - are pure strings (B5).
/// </summary>
public sealed class SqliteConsolePlanTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private const string Join = "select * from t join o on o.id = t.owner where t.x = 'row1'";

    [Fact]
    public async Task The_plan_button_gives_the_kit_a_tree_of_nodes_and_never_a_json_plan_so_nothing_is_shown_whole_and_unbounded()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync(Join, SqlExplain.Plan, Token);

        result.Succeeded.Should().BeTrue(result.Error?.MessageText);
        result.PlanJson.Should().BeNull("the plan of this module is a tree the kit draws within bounds; there is no plan component for a JSON one");
        result.PlanUnavailable.Should().BeNull();
        result.HasPlan.Should().BeTrue();
        result.PlanTree.Should().NotBeNull().And.NotBeEmpty();
        result.PlanTree!.Select(static x => x.Text).Should().Contain(static x => x.StartsWith("SEARCH", StringComparison.Ordinal) || x.StartsWith("SCAN", StringComparison.Ordinal));
        result.Rows.Should().HaveCount(result.PlanTree!.Count, "the grid holds the same lines, as SQLite said them");
        result.Columns.Select(static x => x.Name).Should().Equal("id", "parent", "notused", "detail");
        DataStudio.Sqlite.Services.Sqlite.SqliteDescriptor.Instance.PlanComponent.Should().BeNull();
        ConsolePlanTree.Build(result.PlanTree, out IReadOnlyList<ConsolePlanTreeNode>? roots).Should().Be(ConsolePlanTreeProblem.None);
        roots.Should().NotBeEmpty();
    }

    [Fact]
    public async Task A_plan_that_nests_keeps_its_parents_and_siblings_in_the_order_sqlite_gave_them()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync(
            "select (select count(*) from t where t.owner = o.id) as n, (select max(id) from seq) as m from o where o.id in (select owner from t)",
            SqlExplain.Plan,
            Token);

        result.PlanTree.Should().NotBeNull();
        result.PlanTree!.Any(static x => x.ParentId != 0).Should().BeTrue("a subquery is under its statement");
        ConsolePlanTree.Build(result.PlanTree, out IReadOnlyList<ConsolePlanTreeNode>? roots).Should().Be(ConsolePlanTreeProblem.None);
        roots!.Count.Should().BeLessThan(result.PlanTree.Count);
        result.PlanTree.Select(static x => x.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task A_typed_explain_query_plan_is_a_tree_too_and_a_typed_explain_of_opcodes_is_a_grid()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult typedPlan = await bed.RunAsync("explain query plan select * from t", cancellationToken: Token);
        SqlConsoleResult opcodes = await bed.RunAsync("explain select * from t", cancellationToken: Token);

        typedPlan.PlanTree.Should().NotBeNullOrEmpty();
        typedPlan.PlanJson.Should().BeNull();
        opcodes.Succeeded.Should().BeTrue();
        opcodes.PlanTree.Should().BeNull();
        opcodes.PlanJson.Should().BeNull();
        opcodes.HasPlan.Should().BeFalse();
        opcodes.Columns.Select(static x => x.Name).Should().Contain("opcode");
        opcodes.Rows.Should().NotBeEmpty();
    }

    [Fact]
    public async Task A_plan_cut_by_the_row_cap_is_a_prefix_whose_every_line_has_its_parent_so_it_draws_whole_as_far_as_it_goes()
    {
        const string Nested =
            "select (select count(*) from t where t.owner = o.id) as n, (select max(id) from seq) as m from o where o.id in (select owner from t) "
            + "union all select id, 1 from t where owner in (select id from o where id in (select owner from t where x = 'row1')) order by 1";
        await using ConsoleBed whole = await ConsoleBed.CreateAsync(options => options.MaxSqlConsoleRows = 100);
        await using ConsoleBed cut = await ConsoleBed.CreateAsync(options => options.MaxSqlConsoleRows = 7);

        SqlConsoleResult all = await whole.RunAsync(Nested, SqlExplain.Plan, Token);
        SqlConsoleResult cutResult = await cut.RunAsync(Nested, SqlExplain.Plan, Token);

        all.Truncated.Should().BeFalse();
        all.PlanTree!.Count.Should().BeGreaterThan(7, "the statement's plan is longer than the cap, or the test proves nothing");
        cutResult.Truncated.Should().BeTrue();
        cutResult.PlanTree.Should().HaveCount(7);

        // SQLite gives a line after the line it belongs under, so a cut at the tail never leaves a line without its parent: the cut plan is the first lines of the whole one, and draws.
        cutResult.PlanTree.Should().Equal(all.PlanTree!.Take(7));
        cutResult.PlanTree!.Where(static x => x.ParentId != 0).Should().OnlyContain(x => cutResult.PlanTree!.Any(y => y.Id == x.ParentId));
        ConsolePlanTree.Build(cutResult.PlanTree!, out IReadOnlyList<ConsolePlanTreeNode>? roots).Should().Be(ConsolePlanTreeProblem.None);
        roots.Should().NotBeEmpty();
    }

    [Fact]
    public void The_prefix_is_a_string_in_front_of_the_typed_text_and_nothing_else()
    {
        SqliteConsoleEngine engine = new(null, () => throw new InvalidOperationException("the library must not be asked"));

        ConsoleSent plan = engine.Wrap("select 1", SqlExplain.Plan);
        ConsoleSent none = engine.Wrap("select 1", SqlExplain.None);
        ConsoleSent empty = engine.Wrap(string.Empty, SqlExplain.Plan);

        plan.Should().Be(new ConsoleSent("explain query plan select 1", 19));
        none.Should().Be(new ConsoleSent("select 1", 0));
        empty.Should().Be(new ConsoleSent("explain query plan ", 19));
        engine.Wrap("select 1", SqlExplain.Analyze).Should().Be(plan, "SQLite has no EXPLAIN ANALYZE: the mode the console never offers can only plan");
        engine.ExplainModes.Should().Be(ConsoleExplainModes.Plan);
        engine.HasNotices.Should().BeFalse();
    }

    [Fact]
    public void The_prefix_runs_before_the_gate_so_it_opens_nothing_reads_no_library_and_prepares_nothing()
    {
        // The engine is built over a library check and a clock that fail the test if they are touched, and no database exists: Wrap, the examples and Check answer.
        SqliteConsoleEngine engine = new(new ThrowingClock(), () => throw new InvalidOperationException("the library must not be asked"));

        engine.Wrap("select 1", SqlExplain.Plan).Text.Should().StartWith("explain query plan ");
        engine.Check("delete from t").Allowed.Should().BeTrue("the check says only what it can without parsing; the connection decides");
        engine.Examples.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("", false, "Empty", "There is no statement to run.")]
    [InlineData("  \r\n ", false, "Empty", "There is no statement to run.")]
    [InlineData("-- only\n/* comments */", false, "Empty", "There is no statement to run, only comments.")]
    public void The_check_refuses_nothing_to_run_in_a_sentence(string statement, bool allowed, string reason, string message)
    {
        ConsoleGuardResult result = new SqliteConsoleEngine().Check(statement);

        (result.Allowed, result.Reason, result.Message).Should().Be((allowed, reason, message));
    }

    [Fact]
    public void The_check_refuses_a_nul_character_at_its_position_because_sqlite_would_stop_reading_there()
    {
        ConsoleGuardResult result = new SqliteConsoleEngine().Check("select 1\0delete from t");

        (result.Allowed, result.Reason, result.Position).Should().Be((false, "NulCharacter", 8));
        result.Message.Should().Contain("NUL character");
    }

    [Theory]
    [InlineData("select 1", false)]
    [InlineData("explain select 1", true)]
    [InlineData("EXPLAIN QUERY PLAN select 1", true)]
    [InlineData("  \n-- a note\n/* another */ Explain select 1", true)]
    [InlineData("with e as (select 1) select * from e", false)]
    [InlineData("explained_name", false)]
    public void The_check_knows_an_explain_only_by_its_first_word_after_whitespace_and_comments(string statement, bool isExplain)
    {
        ConsoleGuardResult result = new SqliteConsoleEngine().Check(statement);

        result.Allowed.Should().BeTrue();
        result.IsExplain.Should().Be(isExplain);
    }

    [Fact]
    public void The_check_refuses_nothing_it_would_have_to_parse_to_refuse_so_every_write_is_the_connections_to_refuse()
    {
        SqliteConsoleEngine engine = new();

        foreach (string statement in new[] { "delete from t", "insert into t values (1)", "attach 'x' as y", "pragma query_only = 0", "select 1; select 2", "vacuum into 'x'" })
        {
            engine.Check(statement).Allowed.Should().BeTrue(statement);
        }
    }

    [Fact]
    public void The_examples_are_catalog_reads_that_the_guard_accepts()
    {
        SqliteConsoleStatements.Examples.Select(static x => x.Title).Should().OnlyHaveUniqueItems();
        SqliteConsoleStatements.Examples.Should().OnlyContain(static x => x.Alias == null && x.Snippet.TrimStart().StartsWith("select", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_example_runs_on_a_real_database()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        foreach ((string title, string snippet, string? _) in SqliteConsoleStatements.Examples)
        {
            SqlConsoleResult result = await bed.RunAsync(snippet, cancellationToken: Token);

            result.Succeeded.Should().BeTrue(title + ": " + result.Error?.MessageText);
            result.Rows.Should().NotBeEmpty(title);
        }
    }

    [Fact]
    public async Task Plans_and_runs_and_every_refusal_leave_the_file_byte_identical_and_create_no_sidecar_file()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();
        (IReadOnlyDictionary<string, string> fingerprint, string[] files) = bed.Snapshot();
        DateTime modified = File.GetLastWriteTimeUtc(bed.Path);

        string copy = bed.Folder.Replace('\\', '/') + "/copy.db";

        foreach (string statement in new[] { Join, "select * from docs", "pragma table_info(t)", "begin", "savepoint a", "insert into t (x) values ('y')", "select 1; select 2", "vacuum into '" + copy + "'" })
        {
            await bed.RunAsync(statement, cancellationToken: Token);
            await bed.RunAsync(statement, SqlExplain.Plan, Token);
        }

        File.Exists(copy).Should().BeFalse("VACUUM INTO wrote no copy, in the folder the test can see");

        bed.ShouldBeUnchanged(fingerprint, files, "no -wal, -shm, -journal or copy was created and the bytes are the same");
        File.GetLastWriteTimeUtc(bed.Path).Should().Be(modified);
    }

    private sealed class ThrowingClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException("the clock must not be read");
    }
}
