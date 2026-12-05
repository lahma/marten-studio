using AngleSharp.Dom;

using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Components.Pages;
using DataStudio.Database.Components.Layout;
using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>
/// What the browser walk of the sample found that was not a read (P207), drawn for SQLite over a real file: a refusal that names no option the module does not have, a filter's help in
/// SQLite's own words, no column an engine with no owners, no comments and no index statistics never fills, a Find box that says what it finds, a button that says what it copies, a scope
/// without a tenant, and an overview whose count of tables says what it leaves out.
/// </summary>
public sealed class SampleWalkPagesTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly BrowserDatabase database = new(analyze: true);

    public void Dispose() => database.Dispose();

    private async Task<SqliteComponentContext> ContextAsync(bool browse = true) =>
        await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = browse };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            }).ReadyAsync();

    private static DatabaseAccessState Access(DatabaseRefusal refusal) =>
        new(true, false, refusal == DatabaseRefusal.CapabilityOff ? null : false, true, [], [], 0, refusal, "The reason, in the gate's words.");

    // ---------------------------------------------------------------------------------------------------
    // 3. A refusal names an option the module has
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_browsers_notice_names_the_one_schema_and_no_option_that_does_not_exist()
    {
        await using SqliteComponentContext context = await ContextAsync(browse: false);
        context.Navigate("studio/sqlite/database");

        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-access").Should().NotBeEmpty(), Wait);

        string notice = page.Find(".ms-db-access").TextContent;
        notice.Should().Contain("the structure of main").And.Contain("SqliteOptions.Capabilities.BrowseDatabase").And.NotContain("BrowsableSchemas").And.NotContain("\"*\"");
    }

    [Theory]
    [InlineData(nameof(DatabaseRefusal.WritePolicy))]
    [InlineData(nameof(DatabaseRefusal.StorePolicy))]
    public async Task A_policy_refusals_notice_says_its_one_schemas_structure_is_still_shown(string refusal)
    {
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<DatabaseAccessNotice> notice = context.Render<DatabaseAccessNotice>(parameters => parameters.Add(static x => x.Model, Access(Enum.Parse<DatabaseRefusal>(refusal))));

        notice.Markup.Should().Contain("The structure of its one schema, <code>main</code>, is still shown").And.NotContain("BrowsableSchemas");
    }

    [Fact]
    public async Task With_only_ViewDefinitions_open_the_notice_says_the_rows_need_BrowseDatabase_and_names_no_schemas_option()
    {
        await using SqliteComponentContext context = await ContextAsync();
        DatabaseAccessState access = Access(DatabaseRefusal.CapabilityOff) with { DefinitionRefusal = DatabaseRefusal.None, DefinitionDenial = null, DefinitionSchemas = ["main"] };

        IRenderedComponent<DatabaseAccessNotice> notice = context.Render<DatabaseAccessNotice>(parameters => parameters.Add(static x => x.Model, access));

        notice.Find(".ms-db-access").TextContent
            .Should().Contain("Definitions are shown").And.Contain("Rows need SqliteOptions.Capabilities.BrowseDatabase")
            .And.Contain("definitions of views and triggers in main")
            .And.NotContain("BrowsableSchemas").And.NotContain("\"*\"");
    }

    // ---------------------------------------------------------------------------------------------------
    // 4. The row filter's help
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_row_filters_help_speaks_of_SQLites_values_and_gives_an_example_from_a_plain_table()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=t&tab=rows");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();
        page.WaitForAssertion(() => page.FindAll(".ms-row-syntax-popover").Should().NotBeEmpty(), Wait);

        string help = page.Find(".ms-row-syntax-popover").TextContent;
        help.Should().NotContain("psql").And.NotContain("WAITING").And.NotContain("next_fire_time").And.NotContain("enum");
        help.Should().Contain("a bare number is a number, a quoted value is a text").And.Contain("country = \"FI\" id > 100");
    }

    // ---------------------------------------------------------------------------------------------------
    // 5. Columns that mean nothing for SQLite
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_browsers_list_has_no_owner_column_and_no_chip_that_says_other()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database");

        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty(), Wait);

        string[] headers = [.. page.FindAll(".ms-db-relations thead th").Select(static x => x.TextContent.Trim())];
        headers.Should().NotContain("Owner").And.Contain(["Name", "~Rows", "Key", "Foreign keys"]);
        page.FindAll(".ms-db-cell-owner, .ms-db-owner").Should().BeEmpty();
        page.FindAll(".ms-db-relations tbody tr").Should().OnlyContain(row => row.QuerySelectorAll("td").Length == headers.Length, "every row draws as many cells as the table has columns");
    }

    [Fact]
    public async Task The_triggers_list_has_no_owner_column()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database?kind=triggers");

        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-table tbody tr .ms-db-name").Should().NotBeEmpty(), Wait);

        page.FindAll(".ms-db-table thead th").Select(static x => x.TextContent.Trim()).Should().NotContain("Owner");
        page.FindAll(".ms-db-cell-owner").Should().BeEmpty();
    }

    [Fact]
    public async Task An_objects_page_has_no_owner_chip_beside_its_name_and_its_columns_have_no_comment_column()
    {
        await using SqliteComponentContext context = await ContextAsync();

        context.Navigate("studio/sqlite/database/object?schema=main&name=t&tab=columns");
        IRenderedComponent<ObjectDetail> columns = context.Render<ObjectDetail>();
        columns.WaitForAssertion(() => columns.FindAll(".ms-db-columns tbody tr").Should().NotBeEmpty(), Wait);

        columns.FindAll(".ms-db-object-meta .ms-db-owner").Should().BeEmpty();
        string[] headers = [.. columns.FindAll(".ms-db-columns thead th").Select(static x => x.TextContent.Trim())];
        headers.Should().Equal("#", "Name", "Type", "Null", "Default", "Key");
        columns.FindAll(".ms-db-columns tbody tr").Should().OnlyContain(static row => row.QuerySelectorAll("td").Length == 6);
        columns.FindAll(".ms-db-cell-comment").Should().BeEmpty();
    }

    [Fact]
    public async Task The_index_table_has_no_size_no_scans_no_last_scan_and_no_note_about_them()
    {
        await using SqliteComponentContext context = await ContextAsync();

        context.Navigate("studio/sqlite/database/object?schema=main&name=t&tab=keys");
        IRenderedComponent<ObjectDetail> keys = context.Render<ObjectDetail>();
        keys.WaitForAssertion(() => keys.FindAll(".ms-db-indexes tbody tr").Should().NotBeEmpty(), Wait);

        string[] headers = [.. keys.FindAll(".ms-db-indexes thead th").Select(static x => x.TextContent.Trim())];
        headers.Should().Equal("Name", "Definition");
        keys.FindAll(".ms-db-indexes tbody tr").Should().OnlyContain(static row => row.QuerySelectorAll("td").Length == 2);
        keys.FindAll(".ms-db-index-note").Should().BeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------
    // 6. Find says what it finds
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_find_box_says_it_finds_a_table_or_a_view_not_an_id()
    {
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<FindBox> box = context.Render<FindBox>();

        IElement input = box.Find("input#ms-find-input");
        input.GetAttribute("placeholder").Should().Be("Find a table or view (/)");
        input.GetAttribute("aria-label").Should().Be("Find a table or view");
        box.Find("button.ms-find-toggle").GetAttribute("aria-label").Should().Be("Find a table or view");
        box.Find("button.ms-find-toggle").GetAttribute("title").Should().Be("Find a table or view (/)");
        box.Markup.Should().NotContain("by id");
    }

    // ---------------------------------------------------------------------------------------------------
    // 7. A source with no tenants has no "all" tenant
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_activity_pages_scope_names_the_source_and_the_database_and_no_tenant()
    {
        await using SqliteComponentContext context = await ContextAsync();
        using IServiceScope scope = context.Services.CreateScope();
        StudioActionLog log = scope.ServiceProvider.GetRequiredService<StudioActionLog>();
        log.Record("MeasureTables", "main", succeeded: true, "done");

        IRenderedComponent<Activity> page = context.Render<Activity>();

        IElement cell = page.Find("td.ms-activity-scope");
        cell.TextContent.Replace(" ", string.Empty).Should().NotContain("all").And.Contain("·");
        cell.QuerySelectorAll(".ms-activity-scope-separator").Should().HaveCount(1, "two parts, one separator");
        cell.GetAttribute("title").Should().NotContain("tenant").And.StartWith("Store ");
    }

    // ---------------------------------------------------------------------------------------------------
    // 8. The copy button says what it copies
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_copy_button_beside_a_tables_name_says_it_copies_the_name()
    {
        await using SqliteComponentContext context = await ContextAsync();

        context.Navigate("studio/sqlite/database/object?schema=main&name=t&tab=columns");
        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();
        page.WaitForAssertion(() => page.FindAll(".ms-copy-badge").Should().NotBeEmpty(), Wait);

        page.Find(".ms-copy-badge .ms-copy-badge-value").TextContent.Should().Be("main.t");
        page.Find(".ms-copy-badge button").GetAttribute("aria-label").Should().Be("Copy name");

        context.Navigate("studio/sqlite/database/row?schema=main&name=t&key.id=i:1");
        IRenderedComponent<RowDetail> row = context.Render<RowDetail>();
        row.WaitForAssertion(() => row.FindAll(".ms-copy-badge").Should().NotBeEmpty(), Wait);
        row.Find(".ms-copy-badge button").GetAttribute("aria-label").Should().Be("Copy name");
    }

    // ---------------------------------------------------------------------------------------------------
    // 9. The overview's count of tables says what it leaves out
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_overviews_count_of_tables_says_how_many_of_SQLites_own_it_leaves_out_and_the_browser_lists()
    {
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<SqliteOverview> overview = context.Render<SqliteOverview>();
        overview.WaitForAssertion(() => overview.FindAll(".ms-stat-grid").Should().NotBeEmpty(), Wait);

        overview.Markup.Should().Contain("The tables count leaves out 2 tables SQLite keeps for itself (names that start with sqlite_), which the browser lists.");

        context.Navigate("studio/sqlite/database");
        IRenderedComponent<DatabaseObjects> browser = context.Render<DatabaseObjects>();
        browser.WaitForAssertion(() => browser.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty(), Wait);

        int own = browser.FindAll(".ms-db-relations tbody tr .ms-db-name").Count(static x => x.TextContent.Trim().StartsWith("main.sqlite_", StringComparison.Ordinal));
        own.Should().Be(2, "the two the overview says it leaves out are the two the browser lists");
    }
}
