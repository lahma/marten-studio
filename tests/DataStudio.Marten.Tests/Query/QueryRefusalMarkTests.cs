using Bunit;

using DataStudio.Database.Services.Query;
using DataStudio.Marten.Components.Pages.Query;
using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Components;
using DataStudio.Database.Components.Pages.Query;

using QueryPage = DataStudio.Marten.Components.Pages.Query.Query;

namespace DataStudio.Marten.Tests.Query;

/// <summary>
/// UX3-QUERY-ROWS: a box whose own text was refused is marked (<c>aria-invalid</c> and the refused border) while the refusal is on screen, and
/// not marked by a failure that is not about its text; the events' range label; the document rows leave their id out of the preview.
/// </summary>
public class QueryRefusalMarkTests
{
    private sealed class Services(FakeQueryService queries, FakeLinqQueryService linq) : IServiceProvider
    {
        public object? GetService(Type requested) =>
            requested == typeof(IQueryService) || requested == typeof(DataStudio.Postgres.Services.Sources.ISqlConsoleService) || requested == typeof(IDatabaseConsoleService)
                ? queries
                : requested == typeof(ILinqQueryService) ? linq : null;
    }

    private static StudioComponentContext CreateContext(FakeQueryService queries, FakeLinqQueryService linq, bool runSql = true)
    {
        var context = new StudioComponentContext();
        context.WithStores("default");
        context.Options.Capabilities.RunLinqQueries = true;
        context.Options.Capabilities.RunSql = runSql;
        context.Services.AddFallbackServiceProvider(new Services(queries, linq));
        return context;
    }

    private static MartenQueryResult Where(SqlError? error = null) =>
        new("person", [new MartenQueryRow("42", """{"Name":"Alice"}""")], "select d.id from studio.mt_doc_person as d", [], TimeSpan.FromMilliseconds(2), 50, false,
            error, ExplainResult.Unavailable("No plan."));

    private static void AssertMarked(AngleSharp.Dom.IElement box)
    {
        box.GetAttribute("aria-invalid").Should().Be("true");
        box.ParentElement!.ClassList.Should().Contain("ms-query-editor-refused");
    }

    private static void AssertNotMarked(AngleSharp.Dom.IElement box)
    {
        box.HasAttribute("aria-invalid").Should().BeFalse();
        box.ParentElement!.ClassList.Should().NotContain("ms-query-editor-refused");
    }

    [Fact]
    public async Task The_where_clause_box_is_marked_while_postgres_refuses_it_and_is_not_after_a_run_that_works()
    {
        var queries = new FakeQueryService().WithType("person");
        queries.MartenResult = Where(new SqlError("42601", "syntax error at or near \"=\"", 20, null, null));
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var page = context.Render<QueryPage>();
        AssertNotMarked(page.Find("#ms-query-where"));

        await page.Find("#ms-query-where").ChangeAsync("where data ->> 'Name' == 'Alice'");
        await page.Find(".ms-query-run").ClickAsync();

        page.Find(".ms-query-error-message").Should().NotBeNull();
        AssertMarked(page.Find("#ms-query-where"));

        queries.MartenResult = Where();
        await page.Find(".ms-query-run").ClickAsync();

        page.FindAll(".ms-query-error-message").Should().BeEmpty();
        AssertNotMarked(page.Find("#ms-query-where"));
    }

    [Fact]
    public async Task The_where_clause_box_is_not_marked_by_a_failure_that_is_not_about_its_text()
    {
        var queries = new FakeQueryService().WithType("person");
        queries.MartenFailure = new KeyNotFoundException("No document type 'person' is registered.");
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var page = context.Render<QueryPage>();
        await page.Find(".ms-query-run").ClickAsync();

        page.Find(".ms-query-error-message").Should().NotBeNull("the failure is on screen");
        AssertNotMarked(page.Find("#ms-query-where"));
    }

    [Fact]
    public async Task The_sql_statement_box_is_marked_by_a_refusal_of_the_statement_and_by_nothing_else()
    {
        var queries = new FakeQueryService();
        queries.SqlResult = SqlConsoleResult.Refused(new SqlRejection("MultipleStatements", "The SQL console runs one statement at a time.", "drop", 9), 500);
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var panel = context.Render<SqlConsolePanel>();
        await panel.Find("#ms-query-sql").ChangeAsync("select 1; drop table x");
        await panel.Find(".ms-query-run").ClickAsync();

        panel.Find(".ms-query-error-message").Should().NotBeNull();
        AssertMarked(panel.Find("#ms-query-sql"));

        // The first keystroke takes the refusal away, and the mark with it.
        await panel.Find("#ms-query-sql").InputAsync("select 1");
        panel.FindAll(".ms-query-error-message").Should().BeEmpty();
        AssertNotMarked(panel.Find("#ms-query-sql"));
    }

    /// <summary>
    /// The real service does not throw when the connection is lost: it returns a result whose error is the connection's (<c>08006</c>, or <c>CONNECTION</c>
    /// from an engine that gives none), flagged <see cref="SqlConsoleResult.ConnectionFailed" />. Nothing ran, so the statement is not what was refused.
    /// </summary>
    [Theory]
    [InlineData("08006", "terminating connection due to administrator command")]
    [InlineData("CONNECTION", "The connection to the database failed.")]
    public async Task The_sql_statement_box_is_not_marked_by_a_lost_connection_the_way_the_real_service_reports_one(string state, string message)
    {
        var queries = new FakeQueryService
        {
            SqlResult = new SqlConsoleResult([], [], false, 500, TimeSpan.Zero, [], new SqlError(state, message, 0, null, null), null) { ConnectionFailed = true },
        };
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var panel = context.Render<SqlConsolePanel>();
        await panel.Find("#ms-query-sql").ChangeAsync("select 1");
        await panel.Find(".ms-query-run").ClickAsync();

        panel.Find(".ms-query-error-message").TextContent.Should().Contain(message, "the failure is on screen");
        AssertNotMarked(panel.Find("#ms-query-sql"));
    }

    [Theory]
    [InlineData("42601")]
    [InlineData("57014")]
    [InlineData("42501")]
    public async Task The_sql_statement_box_is_marked_by_the_engines_answer_to_the_statement(string state)
    {
        var queries = new FakeQueryService
        {
            SqlResult = new SqlConsoleResult([], [], false, 500, TimeSpan.Zero, [], new SqlError(state, "the engine refused it", 3, null, null), null),
        };
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var panel = context.Render<SqlConsolePanel>();
        await panel.Find("#ms-query-sql").ChangeAsync("select 1");
        await panel.Find(".ms-query-run").ClickAsync();

        AssertMarked(panel.Find("#ms-query-sql"));
    }

    [Fact]
    public async Task The_sql_statement_box_is_not_marked_by_a_thrown_failure_either()
    {
        var queries = new FakeQueryService { SqlFailure = new InvalidOperationException("The connection was closed.") };
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var panel = context.Render<SqlConsolePanel>();
        await panel.Find("#ms-query-sql").ChangeAsync("select 1");
        await panel.Find(".ms-query-run").ClickAsync();

        panel.Find(".ms-query-error-message").TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why");
        AssertNotMarked(panel.Find("#ms-query-sql"));
    }

    [Fact]
    public async Task The_where_clause_boxs_refusal_and_mark_go_with_the_first_keystroke()
    {
        var queries = new FakeQueryService().WithType("person");
        queries.MartenResult = Where(new SqlError("42601", "syntax error at or near \"=\"", 20, null, null));
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-where").ChangeAsync("where data ->> 'Name' == 'Alice'");
        await page.Find(".ms-query-run").ClickAsync();
        AssertMarked(page.Find("#ms-query-where"));

        await page.Find("#ms-query-where").InputAsync("where data ->> 'Name' = 'Alice'");

        page.FindAll(".ms-query-error-message").Should().BeEmpty("the error was about the text as it was");
        AssertNotMarked(page.Find("#ms-query-where"));
    }

    [Fact]
    public async Task The_linq_predicate_box_is_marked_while_its_refusal_shows_and_the_first_keystroke_takes_the_mark_away()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = LinqQueryResult.Refused("order", new LinqRefusal(LinqStage.Screen, LinqClause.Where, "The predicate names 'System'.", 8), 0, 50);
        using var context = CreateContext(new FakeQueryService(), linq);

        var panel = context.Render<LinqQueryPanel>();
        AssertNotMarked(panel.Find("#ms-query-linq-where"));

        await panel.Find("#ms-query-linq-where").ChangeAsync("Name == System.X");
        await panel.Find(".ms-query-run").ClickAsync();

        AssertMarked(panel.Find("#ms-query-linq-where"));
        panel.Find("#ms-query-linq-orderby").HasAttribute("aria-invalid").Should().BeFalse("the refusal is the predicate's");

        await panel.Find("#ms-query-linq-where").InputAsync("Name == 1");
        AssertNotMarked(panel.Find("#ms-query-linq-where"));
    }

    [Fact]
    public async Task The_order_by_input_is_marked_while_its_refusal_shows_and_the_first_keystroke_takes_the_mark_away()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = LinqQueryResult.Refused("order", new LinqRefusal(LinqStage.Screen, LinqClause.OrderBy, "The ordering names 'Nope'.", 0), 0, 50);
        using var context = CreateContext(new FakeQueryService(), linq);

        var panel = context.Render<LinqQueryPanel>();
        panel.Find("#ms-query-linq-orderby").HasAttribute("aria-invalid").Should().BeFalse();

        await panel.Find("#ms-query-linq-orderby").ChangeAsync("Nope desc");
        await panel.Find(".ms-query-run").ClickAsync();

        var input = panel.Find("#ms-query-linq-orderby");
        input.GetAttribute("aria-invalid").Should().Be("true");
        input.ClassList.Should().Contain("ms-input-refused");
        AssertNotMarked(panel.Find("#ms-query-linq-where"));

        await panel.Find("#ms-query-linq-orderby").InputAsync("Name");

        input = panel.Find("#ms-query-linq-orderby");
        input.HasAttribute("aria-invalid").Should().BeFalse();
        input.ClassList.Should().NotContain("ms-input-refused");
    }

    [Fact]
    public async Task The_range_label_of_an_event_query_says_the_events_range_in_the_words_of_the_rows_range()
    {
        var linq = new FakeLinqQueryService();
        linq.Status = linq.Status with
        {
            Events = new LinqEventTargetInfo(true, false, JasperFx.Events.StreamIdentity.AsGuid, ["Sequence"], [], "Sequence desc", "public"),
            MayRun = true,
        };
        linq.Result = new LinqQueryResult(LinqQueryService.EventsAlias, [], true, 0, 50, "select data from public.mt_events as d", [], TimeSpan.FromMilliseconds(2))
        {
            EventRows = [Event(1), Event(2), Event(3)],
            EventScope = new LinqEventScope("acme", CrossTenant: false, ArchivedFilter.Exclude, WholeDatabase: false, PerTenantSequences: false),
        };
        using var context = CreateContext(new FakeQueryService(), linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find(".ms-query-run").ClickAsync(new());

        panel.Find(".ms-query-linq-range").TextContent.Should().Be("Rows 1–3, more follow");
    }

    private static LinqEventRow Event(long sequence) =>
        new(sequence, Guid.NewGuid().ToString(), "aaaaaaaa-0000-0000-0000-000000000001", 1, "order_placed", "App.OrderPlaced, App", DateTimeOffset.UtcNow, "acme",
            IsArchived: false, CorrelationId: null, CausationId: null, UserName: null, HasBinary: false, Json: """{"Total":5}""", NotInlined: null);

    [Fact]
    public async Task A_document_row_leaves_the_member_that_is_its_id_out_of_its_preview_by_value_and_the_tree_still_shows_it()
    {
        var linq = new FakeLinqQueryService().WithType("order");
        linq.Result = new LinqQueryResult("order", [new LinqQueryRow("42", """{"Key":"42","Name":"Ada","Total":5}""")], false, 0, 25, "select 1", [], TimeSpan.FromMilliseconds(1));
        using var context = CreateContext(new FakeQueryService(), linq);

        var panel = context.Render<LinqQueryPanel>();
        await panel.Find(".ms-query-run").ClickAsync(new());

        var peek = panel.Find(".ms-query-row-document .ms-json-peek");
        DataStudio.Marten.Tests.Json.PreviewText.Plain(peek.TextContent).Should().Be("""{ Name: "Ada", Total: 5 }""");
        panel.Find(".ms-query-row-document .ms-json-count").TextContent.Trim().Should().Be("3 properties");

        await panel.Find(".ms-query-row-document .ms-json-toggle").ClickAsync();
        panel.Find(".ms-query-row-document [role=tree]").TextContent.Should().Contain("Key").And.Contain("42");
    }

    [Fact]
    public async Task A_where_row_leaves_the_member_that_is_its_id_out_of_its_preview()
    {
        var queries = new FakeQueryService().WithType("person");
        queries.MartenResult = new MartenQueryResult(
            "person", [new MartenQueryRow("42", """{"Id":"42","Name":"Alice"}""")], "select 1", [], TimeSpan.FromMilliseconds(2), 50, false, null, ExplainResult.Unavailable("No plan."));
        using var context = CreateContext(queries, new FakeLinqQueryService());

        var page = context.Render<QueryPage>();
        await page.Find(".ms-query-run").ClickAsync();

        DataStudio.Marten.Tests.Json.PreviewText.Plain(page.Find(".ms-query-row-document .ms-json-peek").TextContent).Should().Be("""{ Name: "Alice" }""");
    }
}
