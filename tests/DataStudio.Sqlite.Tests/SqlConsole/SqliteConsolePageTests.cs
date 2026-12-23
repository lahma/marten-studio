using Bunit;

using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages;
using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>The kit's console page over the SQLite module (P205B): what it draws, what it runs and what it says, in bUnit over a real file.</summary>
public sealed class SqliteConsolePageTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private readonly BrowserDatabase database = new(analyze: true);

    public void Dispose() => database.Dispose();

    private SqliteComponentContext Context(bool runSql = true) => new(options =>
    {
        options.Capabilities = new SqliteCapabilities { RunSql = runSql };
        options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
    });

    [Fact]
    public async Task The_shared_query_route_renders_the_kits_console_with_the_plan_button_and_no_analyze_button_and_the_modules_note()
    {
        await using SqliteComponentContext context = await Context().ReadyAsync();

        IRenderedComponent<QueryPage> page = context.Render<QueryPage>();

        page.FindComponent<DatabaseSqlQuery>().Should().NotBeNull();
        page.FindAll(".ms-query-explain").Should().ContainSingle();
        page.Find(".ms-query-explain").GetAttribute("title").Should().Contain("EXPLAIN QUERY PLAN").And.NotContain("FORMAT JSON", "the button's tooltip is SQLite's own words");
        page.FindAll(".ms-query-more-explain .ms-menu-item-label").Select(static x => x.TextContent.Trim()).Should().NotContain("Explain analyze", "SQLite has no EXPLAIN ANALYZE");
        page.Markup.Should().NotContain("Explain analyze");
        page.Find(".ms-hint-popover code").TextContent.Should().Be("PRAGMA query_only");
        page.FindAll(".ms-query-example, .ms-examples li, button").Should().NotBeEmpty();
        page.Markup.Should().NotContain("Postgres").And.NotContain("BEGIN; SET TRANSACTION READ ONLY");
    }

    [Fact]
    public async Task The_saved_panel_is_closed_until_the_headers_button_opens_it()
    {
        await using SqliteComponentContext context = await Context().ReadyAsync();

        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        // D55: the page's one title row holds the title and the Saved button; the panel is drawn closed and the browser script owns it.
        page.Find(".ms-page-header h1.ms-page-title").TextContent.Should().Be("Query");
        var toggle = page.Find(".ms-page-header .ms-page-head-actions button.ms-query-saved-toggle");
        toggle.TextContent.Should().Be("Saved");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        toggle.GetAttribute("aria-controls").Should().Be("ms-query-side");
        toggle.GetAttribute("data-ms-toggle").Should().Be("query-saved");
        var side = page.Find("aside#ms-query-side");
        side.HasAttribute("hidden").Should().BeTrue();
        side.QuerySelector(".ms-query-drawer").Should().NotBeNull("the drawer is rendered, so a Save… has a name field to bring up");
    }

    [Fact]
    public async Task Save_brings_the_closed_saved_panel_up_before_it_asks_for_a_name()
    {
        await using SqliteComponentContext context = await Context().ReadyAsync();
        context.JSInterop.Setup<bool>("martenStudio.remember.show", "query-saved").SetResult(true);
        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        await page.Find("#ms-query-sql").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "select 1" });
        await page.Find(".ms-query-save").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll("#ms-query-save-name").Should().ContainSingle(), Wait);
        context.JSInterop.Invocations["martenStudio.remember.show"].Should().ContainSingle();
    }

    [Fact]
    public async Task With_run_sql_off_the_page_says_one_sentence_and_names_no_option()
    {
        await using SqliteComponentContext context = await Context(runSql: false).ReadyAsync();

        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        page.Find(".ms-capability-disabled").TextContent.Trim().Should().Be("Running SQL is not available here.");
        page.FindAll("#ms-query-sql").Should().BeEmpty();
        page.FindAll(".ms-query-saved-toggle, #ms-query-side").Should().BeEmpty("the saved lists are the console's, so they are left out while it cannot run");
        page.Markup.Should().NotContain("RunSql").And.NotContain("SqliteOptions").And.NotContain("Capabilities");
    }

    [Fact]
    public async Task A_visitor_the_write_policy_refuses_reads_the_console_with_run_and_explain_off_and_the_service_refuses_them_too()
    {
        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { RunSql = true };
                options.WriteAuthorizationPolicy = "no";
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            },
            static services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false))).ReadyAsync();

        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        page.WaitForAssertion(() => page.Find(".ms-write-refusal").TextContent.Should().StartWith("Your account may not run SQL here."), Wait);
        page.Find(".ms-query-run").HasAttribute("disabled").Should().BeTrue();
        page.Find(".ms-query-explain").HasAttribute("disabled").Should().BeTrue();
        page.FindAll(".ms-query-more-explain .ms-menu-item").Should().OnlyContain(static x => x.GetAttribute("aria-disabled") == "true");
        page.Find(".ms-query-save").HasAttribute("disabled").Should().BeFalse("saving a text runs nothing");

        using IServiceScope scope = context.Services.CreateScope();
        IDatabaseConsoleService service = scope.ServiceProvider.GetRequiredService<IDatabaseConsoleService>();
        await Assert.ThrowsAsync<StudioNotAuthorizedException>(
            () => service.RunSqlAsync(context.State.ActiveScope!, new SqlConsoleRequest("select 1"), Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_policy_that_answers_after_the_visitor_has_moved_on_decides_nothing_for_the_source_they_moved_to()
    {
        TaskCompletionSource slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { RunSql = true };
                options.WriteAuthorizationPolicy = "slow";
                options.AddDataSource("one", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
                options.AddDataSource("two", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            },
            services => services.AddAuthorizationBuilder().AddPolicy("slow", policy => policy.RequireAssertion(async asked =>
            {
                if (asked.Resource is not SqliteResource { Source: "one" })
                {
                    return true;
                }

                await slow.Task.WaitAsync(Wait);
                answered.TrySetResult();
                return false;
            }))).ReadyAsync();
        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        await page.InvokeAsync(() => context.State.SetScopeAsync("two", null, null));
        page.WaitForAssertion(() => page.Find(".ms-query-run").HasAttribute("disabled").Should().BeFalse(), Wait);

        slow.SetResult();
        await answered.Task.WaitAsync(Wait, Xunit.TestContext.Current.CancellationToken);

        // Time for the late answer to reach the panel: without the check it turns Run off within it.
        await page.InvokeAsync(static () => Task.Delay(TimeSpan.FromMilliseconds(100)));
        page.Find(".ms-query-run").HasAttribute("disabled").Should().BeFalse("the answer was about the source they left");
        page.FindAll(".ms-write-refusal").Should().BeEmpty();
    }

    [Fact]
    public async Task A_statement_runs_to_a_grid_whose_header_of_an_expression_has_no_type_and_there_is_no_messages_tab()
    {
        await using SqliteComponentContext context = await Context().ReadyAsync();
        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        await page.Find("#ms-query-sql").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "select id, label, 1 + 1 as two from seq" });
        await page.Find(".ms-query-run").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll("table.ms-query-grid").Should().ContainSingle(), Wait);
        page.FindAll(".ms-query-grid-type").Select(static x => x.TextContent.Trim()).Should().Equal("INTEGER", "TEXT", string.Empty);
        page.FindAll("[role=tab]").Select(static x => x.TextContent.Trim()).Should().NotContain(static x => x.StartsWith("Messages", StringComparison.Ordinal));
        page.FindAll("table.ms-query-grid tbody tr").Should().HaveCount(2);
    }

    [Fact]
    public async Task The_plan_button_draws_the_plan_as_a_tree_of_text_in_the_plan_tab_and_hides_the_grid()
    {
        await using SqliteComponentContext context = await Context().ReadyAsync();
        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        await page.Find("#ms-query-sql").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "select * from t join o on o.id = t.owner where t.x = 'row1'" });
        await page.Find(".ms-query-explain").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll("ul.ms-query-plan-tree li.ms-query-plan-line").Should().NotBeEmpty(), Wait);
        page.FindAll("table.ms-query-grid").Should().BeEmpty();
        page.FindAll("pre.ms-query-plan-json").Should().BeEmpty("nothing is shown as a whole, unbounded JSON");
        page.Find(".ms-query-status-text").TextContent.Should().Contain("Planned in").And.Contain("nothing ran");
    }

    [Fact]
    public async Task A_write_is_refused_with_the_guards_headline_and_sqlites_words_and_nothing_changes()
    {
        await using SqliteComponentContext context = await Context().ReadyAsync();
        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        await page.Find("#ms-query-sql").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "delete from t" });
        await page.Find(".ms-query-run").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.Find(".ms-query-error-message").TextContent.Should().Contain("Refused by the read guard.").And.Contain("SQLITE_AUTH"), Wait);
    }

    [Fact]
    public async Task The_module_registers_the_engine_and_the_kits_console_and_a_host_that_registered_its_own_engine_first_keeps_it()
    {
        await using SqliteComponentContext context = await Context().ReadyAsync();
        using IServiceScope scope = context.Services.CreateScope();

        context.Services.GetRequiredService<IDatabaseConsoleEngine>().Should().BeOfType<SqliteConsoleEngine>().And.BeSameAs(context.Services.GetRequiredService<IDatabaseConsoleEngine>());
        scope.ServiceProvider.GetRequiredService<IDatabaseConsoleService>().Should().BeOfType<DatabaseConsoleService>();

        using ServiceProvider host = SqliteHost.Build(register: services => services.AddSingleton<IDatabaseConsoleEngine>(new SqliteConsoleEngine(null, () => "3.50.9")));
        host.GetRequiredService<IDatabaseConsoleEngine>().RefuseBeforeRun().Should().BeNull();
    }
}
