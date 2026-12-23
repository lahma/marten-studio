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
using DataStudio.Services;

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
    // 1 and 2. The two reads the walk found failing, as the pages draw them
    // ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("sqlite_stat1")]
    [InlineData("sqlite_sequence")]
    public async Task The_references_panel_of_a_keyless_rowid_row_renders_without_an_error(string table)
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/row?schema=main&name=" + table + "&key.rowid=i:1");

        IRenderedComponent<RowDetail> detail = context.Render<RowDetail>();
        detail.WaitForAssertion(() => detail.FindAll(".ms-row-detail-references .ms-loading-spinner").Should().BeEmpty(), Wait);
        detail.WaitForAssertion(() => detail.FindAll(".ms-row-refs").Should().HaveCount(2), Wait);

        detail.FindAll(".ms-row-detail-references .ms-db-refusal").Should().BeEmpty("a failed read of the references is drawn as a refusal");
        detail.Find(".ms-row-detail-references").TextContent
            .Should().Contain("No foreign key goes out of this table.").And.Contain("No foreign key from a table you can see points at this table.")
            .And.NotContain("refused");
    }

    [Fact]
    public async Task The_rows_tab_of_a_table_whose_column_holds_an_empty_blob_draws_it_as_zero_bytes()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using (Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE TABLE blobby (k PRIMARY KEY, v) WITHOUT ROWID");
            TestDatabase.Execute(connection, "INSERT INTO blobby VALUES (1, X''), (2, X'CAFE')");
        }

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            }).ReadyAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=blobby&tab=rows");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();
        page.WaitForAssertion(() => page.FindAll(".ms-row-grid tbody td").Should().NotBeEmpty(), Wait);

        page.FindAll(".ms-db-refusal, .ms-alert-error").Should().BeEmpty();
        string cells = string.Join(" | ", page.FindAll(".ms-row-grid tbody td").Select(static x => x.TextContent.Trim()));
        cells.Should().Contain("x'' (0 bytes)").And.Contain("x'cafe' (2 bytes)");
    }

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
        notice.Should().Contain("the structure of main").And.Contain("definitions of tables, views and triggers in it").And.Contain("SqliteOptions.Capabilities.BrowseDatabase").And.NotContain("BrowsableSchemas").And.NotContain("\"*\"");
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
            .And.Contain("definitions of tables, views and triggers in main")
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
        help.Should().Contain("a bare number is a number, a quoted value is a text").And.Contain("is compared by the column's type, as SQLite does").And.Contain("country = \"FI\" id > 100");
        help.Should().NotContain("never the number");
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

        // The row id's key is an index SQLite does not list: the page says what it is, never the studio's name for it.
        keys.Markup.Should().NotContain("sqlite_studio_pk_");
        keys.Find(".ms-db-rowkey").TextContent.Should().Contain("the primary key, the table's row id.");
        keys.Find(".ms-db-index-unnamed").TextContent.Should().Be("the table's row id");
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
        log.Record("MeasureTables", "main", StudioActionOutcome.Succeeded, "done");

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
        overview.WaitForAssertion(() => overview.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);

        overview.Markup.Should().Contain("The tables count leaves out 2 tables SQLite keeps for itself (names that start with sqlite_), which the browser lists.");

        context.Navigate("studio/sqlite/database");
        IRenderedComponent<DatabaseObjects> browser = context.Render<DatabaseObjects>();
        browser.WaitForAssertion(() => browser.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty(), Wait);

        int own = browser.FindAll(".ms-db-relations tbody tr .ms-db-name").Count(static x => x.TextContent.Trim().StartsWith("main.sqlite_", StringComparison.Ordinal));
        own.Should().Be(2, "the two the overview says it leaves out are the two the browser lists");
    }
}
