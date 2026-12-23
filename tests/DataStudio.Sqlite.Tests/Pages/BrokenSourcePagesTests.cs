using Bunit;

using Microsoft.AspNetCore.Components.Web;

using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Components.Pages.Query;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>A source whose factory throws says so on every page in one sentence, with a Retry wherever the read can be asked for again.</summary>
public class BrokenSourcePagesTests
{
    private const string Sentence = "Data source 'broken' could not be built: InvalidOperationException was thrown; event 9210 in the server log says why";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static Task<SqliteComponentContext> ContextAsync() =>
        new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { RunSql = true };
                options.AddDataSource("broken", _ => throw new InvalidOperationException("secret words of the host"));
            }).ReadyAsync();

    private static void SaysSoWithRetry(IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> page)
    {
        page.WaitForAssertion(() => page.Find(".ms-error-alert span").TextContent.Should().Be(Sentence), Wait);
        page.Find(".ms-error-alert button").TextContent.Trim().Should().Be("Retry");
        page.Markup.Should().NotContain("secret words of the host");
    }

    [Fact]
    public async Task Storage_says_it_with_a_retry()
    {
        await using SqliteComponentContext context = await ContextAsync();
        SaysSoWithRetry(context.Render<SqliteStoragePage>());
    }

    [Fact]
    public async Task Connection_says_it_with_a_retry()
    {
        await using SqliteComponentContext context = await ContextAsync();
        SaysSoWithRetry(context.Render<SqliteConnectionPage>());
    }

    [Fact]
    public async Task Health_says_it_with_a_retry()
    {
        await using SqliteComponentContext context = await ContextAsync();
        SaysSoWithRetry(context.Render<SqliteHealthPage>());
    }

    [Fact]
    public async Task A_run_says_it_with_a_retry_that_runs_again()
    {
        await using SqliteComponentContext context = await ContextAsync();
        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        await page.Find("#ms-query-sql").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "select 1" });
        await page.Find(".ms-query-run").ClickAsync(new MouseEventArgs());

        SaysSoWithRetry(page);
        await page.Find(".ms-error-alert button").ClickAsync(new MouseEventArgs());
        SaysSoWithRetry(page);
    }

    [Fact]
    public async Task Another_statement_in_the_editor_or_another_source_takes_the_error_and_its_retry_away()
    {
        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { RunSql = true };
                options.AddDataSource("broken", _ => throw new InvalidOperationException("secret words of the host"));
                options.AddDataSource("two", _ => new SqliteTestDataSource("Data Source=:memory:"));
            }).ReadyAsync();
        IRenderedComponent<DatabaseSqlQuery> page = context.Render<DatabaseSqlQuery>();

        await page.Find("#ms-query-sql").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "select 1" });
        await page.Find(".ms-query-run").ClickAsync(new MouseEventArgs());
        SaysSoWithRetry(page);

        // Retry would run what the visitor sees no more, or run it on a source the error is not about.
        await page.Find(".ms-query-example-button").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => page.FindAll(".ms-error-alert").Should().BeEmpty(), Wait);

        await page.Find(".ms-query-run").ClickAsync(new MouseEventArgs());
        SaysSoWithRetry(page);
        await page.InvokeAsync(() => context.State.SetScopeAsync("two", null, null));
        page.WaitForAssertion(() => page.FindAll(".ms-error-alert").Should().BeEmpty(), Wait);
    }

    [Fact]
    public async Task One_row_of_a_file_that_is_not_there_says_so_and_nothing_of_the_row()
    {
        using TempFolder folder = new();
        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(folder.File("absent.db"))));
            }).ReadyAsync();
        context.Navigate("studio/sqlite/database/row?schema=main&name=whoami&key.name=one");

        IRenderedComponent<RowDetail> page = context.Render<RowDetail>();

        page.WaitForAssertion(() => page.Find(".ms-error-alert span").TextContent.Should().Contain("The database file does not exist yet, and looking creates nothing."), Wait);
        page.Markup.Should().NotContain("no row with this key").And.NotContain("deleted");
    }
}
