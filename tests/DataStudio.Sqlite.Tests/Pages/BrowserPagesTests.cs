using AngleSharp.Dom;

using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages.Relationships;
using DataStudio.Database.Components.Pages.Database;
using DataStudio.Database.Services.Find;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>
/// The database kit's browser, drawn for SQLite over a real file (P204D): the kinds of object SQLite has, the badges of how a table is stored, no column the engine never fills, a table's
/// definition, a blob's cell, a link the engine cannot name a value for, and Find. Each page is rendered as the circuit renders it - at its address, over the real services.
/// </summary>
public sealed class BrowserPagesTests : IDisposable
{
    private readonly BrowserDatabase database = new(analyze: true);

    public void Dispose() => database.Dispose();

    private async Task<SqliteComponentContext> ContextAsync(bool definitions = false) =>
        await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true, ViewDefinitions = definitions };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            }).ReadyAsync();

    private static string[] BadgesOf(IRenderedComponent<DatabaseObjects> page, string table) =>
    [
        .. page.FindAll(".ms-db-relations tbody tr")
            .Single(row => row.QuerySelector(".ms-db-name")?.TextContent.EndsWith(table, StringComparison.Ordinal) == true)
            .QuerySelectorAll(".ms-db-badge")
            .Select(static x => x.TextContent.Trim()),
    ];

    private static IRenderedComponent<DatabaseObjects> Browser(SqliteComponentContext context, string query = "")
    {
        context.Navigate("studio/sqlite/database" + query);
        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-relations tbody tr .ms-db-name").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));
        return page;
    }

    [Fact]
    public async Task The_browser_draws_the_three_kinds_of_object_SQLite_has_and_no_other()
    {
        await using SqliteComponentContext context = await ContextAsync();
        IRenderedComponent<DatabaseObjects> page = Browser(context);

        string[] tabs = [.. page.FindAll(".ms-db-kind-tabs a").Select(static x => x.TextContent.Trim())];

        tabs.Should().HaveCount(3);
        tabs[0].Should().StartWith("Tables");
        tabs[1].Should().StartWith("Views");
        tabs[2].Should().StartWith("Triggers");
        page.Markup.Should().NotContain("Functions").And.NotContain("Sequences");
    }

    [Theory]
    [InlineData("?kind=functions")]
    [InlineData("?kind=sequences")]
    [InlineData("?kind=types")]
    public async Task A_link_to_a_kind_SQLite_does_not_have_opens_the_first(string query)
    {
        await using SqliteComponentContext context = await ContextAsync();
        IRenderedComponent<DatabaseObjects> page = Browser(context, query);

        page.Find(".ms-db-kind-tabs a[aria-current='page']").TextContent.Trim().Should().StartWith("Tables");
    }

    [Fact]
    public async Task The_list_draws_no_size_and_no_comment_column_for_an_engine_that_knows_neither_and_never_says_zero_bytes()
    {
        await using SqliteComponentContext context = await ContextAsync();
        IRenderedComponent<DatabaseObjects> page = Browser(context);

        string[] headers = [.. page.FindAll(".ms-db-relations thead th").Select(static x => x.TextContent.Trim())];

        headers.Should().Contain(["Name", "~Rows", "Key", "Foreign keys"]);
        headers.Should().NotContain(["Size", "Comment"]);
        page.Find(".ms-db-relations").TextContent.Should().NotContain(" B").And.NotContain("0 B");
    }

    [Fact]
    public async Task How_a_table_is_stored_is_a_badge_in_SQLites_words()
    {
        await using SqliteComponentContext context = await ContextAsync();
        IRenderedComponent<DatabaseObjects> page = Browser(context);

        BadgesOf(page, "strict_t").Should().Contain("STRICT");
        BadgesOf(page, "pairs").Should().Contain("WITHOUT ROWID");
        BadgesOf(page, "docs").Should().Contain("virtual · fts5");
        BadgesOf(page, "docs_data").Should().Contain("shadow · docs");
        BadgesOf(page, "sqlite_sequence").Should().Contain("internal");

        // A table with a column called rowid has a row id, hidden: it is not WITHOUT ROWID, and an ordinary table carries none of these.
        BadgesOf(page, "shadowed").Should().NotContain("WITHOUT ROWID");
        BadgesOf(page, "loose").Should().BeEmpty();

        page.Find(".ms-db-badge:not(.ms-db-badge-kind)").GetAttribute("title").Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_tables_page_has_no_tab_for_uses_because_SQLite_keeps_no_record_of_them()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=pairs&tab=uses");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.FindAll(".ms-db-object-tabs a").Should().HaveCount(6), TimeSpan.FromSeconds(10));
        page.FindAll(".ms-db-object-tabs a").Select(static x => x.TextContent.Trim()).Should().NotContain(static x => x.StartsWith("Uses", StringComparison.Ordinal));
        page.FindAll(".ms-db-object-notice, .ms-db-uses").Should().BeEmpty();
    }

    [Fact]
    public async Task A_tables_definition_is_the_statement_it_was_created_with()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=pairs&tab=definition");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.Find(".ms-db-definition-tab").TextContent.Should().Contain("CREATE TABLE pairs").And.Contain("WITHOUT ROWID"), TimeSpan.FromSeconds(10));
        page.Find(".ms-db-definition-tab").TextContent.Should().NotContain("Tables have no stored definition");
        page.Find(".ms-db-object-meta").TextContent.Should().Contain("WITHOUT ROWID");
    }

    [Fact]
    public async Task A_definition_needs_one_of_the_two_ways_in_a_view_needs_and_ViewDefinitions_alone_opens_it()
    {
        await using SqliteComponentContext closed = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)))).ReadyAsync();
        closed.Navigate("studio/sqlite/database/object?schema=main&name=pairs&tab=definition");
        IRenderedComponent<ObjectDetail> refused = closed.Render<ObjectDetail>();

        refused.WaitForAssertion(() => refused.Find(".ms-db-definition-tab .ms-db-refusal").TextContent.Should().Contain("ViewDefinitions"), TimeSpan.FromSeconds(10));
        refused.Find(".ms-db-definition-tab").TextContent.Should().NotContain("CREATE TABLE");

        await using SqliteComponentContext definitions = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { ViewDefinitions = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            }).ReadyAsync();
        definitions.Navigate("studio/sqlite/database/object?schema=main&name=pairs&tab=definition");
        IRenderedComponent<ObjectDetail> opened = definitions.Render<ObjectDetail>();

        opened.WaitForAssertion(() => opened.Find(".ms-db-definition-tab").TextContent.Should().Contain("CREATE TABLE pairs"), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_view_keeps_its_query_as_before()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=v_t&tab=definition");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();

        page.WaitForAssertion(() => page.Find(".ms-db-definition-tab").TextContent.Should().Contain("CREATE VIEW v_t"), TimeSpan.FromSeconds(10));
        page.Find(".ms-about").TextContent.Should().Contain("A view keeps no rows", "the note about a stored definition is the page's About now");
    }

    [Fact]
    public async Task A_tables_definition_caption_is_the_about_of_the_definition_tab_only()
    {
        await using SqliteComponentContext context = await ContextAsync();

        context.Navigate("studio/sqlite/database/object?schema=main&name=pairs&tab=definition");
        IRenderedComponent<ObjectDetail> definition = context.Render<ObjectDetail>();
        definition.WaitForAssertion(() => definition.Find(".ms-db-definition-tab").TextContent.Should().Contain("CREATE TABLE pairs"), TimeSpan.FromSeconds(10));

        definition.Find(".ms-about").TextContent.Should().Contain("The statement this table was created with, as the database keeps it.");
        definition.Find(".ms-db-definition-tab").TextContent.Should().NotContain("The statement this table was created with", "it is said once, in the About");

        context.Navigate("studio/sqlite/database/object?schema=main&name=pairs&tab=rows");
        IRenderedComponent<ObjectDetail> rows = context.Render<ObjectDetail>();
        rows.WaitForAssertion(() => rows.FindAll(".ms-row-grid tbody tr, table tbody tr").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));

        rows.FindAll(".ms-about, .ms-about-toggle").Should().BeEmpty("the Rows tab has no About: the caption is about the Definition tab");
    }

    [Fact]
    public async Task The_note_that_a_row_is_named_by_its_rowid_stands_on_the_identity_line_and_in_no_about()
    {
        await using SqliteComponentContext context = await ContextAsync();

        context.Navigate("studio/sqlite/database/row?schema=main&name=loose&key.rowid=i:2");
        IRenderedComponent<RowDetail> page = context.Render<RowDetail>();

        page.WaitForAssertion(() => page.FindAll(".ms-page-identity .ms-row-locator-note").Should().ContainSingle(), TimeSpan.FromSeconds(10));
        page.Find(".ms-page-identity .ms-row-locator-note").TextContent.Should().Contain("This table has no key that names every row, so this row is named by its rowid");
        page.FindAll(".ms-about .ms-row-locator-note").Should().BeEmpty("the note changes how to read the key, so it is not folded away");
        page.FindAll(".ms-about").Should().BeEmpty();
    }

    [Fact]
    public async Task A_blobs_cell_closes_its_quote_shows_its_length_and_offers_no_filter_built_from_its_text()
    {
        await using SqliteComponentContext context = await ContextAsync();

        // blobs has a nullable BLOB primary key, so no row key: the row is opened by its rowid.
        context.Navigate("studio/sqlite/database/row?schema=main&name=blobs&key.rowid=i:1");
        IRenderedComponent<RowDetail> page = context.Render<RowDetail>();

        page.WaitForAssertion(() => System.Net.WebUtility.HtmlDecode(page.Markup).Should().Contain("x'deadbeef' (4 bytes)"), TimeSpan.FromSeconds(10));

        // The byte panel knows SQLite's prefix as it knows Postgres's: a sniffed size chip, from the hex it was shown.
        page.Markup.Should().Contain("4 B");

        // No link filters the rows by a blob's display text.
        page.FindAll("a").Select(static x => x.GetAttribute("href") ?? string.Empty).Should().NotContain(static x => x.Contains("deadbeef", StringComparison.OrdinalIgnoreCase));

        page.Markup.Should().Contain("VACUUM may renumber the rowids");
    }

    [Fact]
    public async Task A_stored_infinity_offers_no_filter_and_never_links_to_is_null()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using (Microsoft.Data.Sqlite.SqliteConnection host = new(TestDatabase.HostString(path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE reals (id INTEGER PRIMARY KEY, r REAL)");
            TestDatabase.Execute(host, "INSERT INTO reals VALUES (1, 9e999), (2, 0.1 + 0.2), (3, NULL)");
        }

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            }).ReadyAsync();

        context.Navigate("studio/sqlite/database/row?schema=main&name=reals&key.id=i:1");
        IRenderedComponent<RowDetail> infinity = context.Render<RowDetail>();
        infinity.WaitForAssertion(() => infinity.Markup.Should().Contain("Inf"), TimeSpan.FromSeconds(10));

        string[] filters = [.. infinity.FindAll("a.ms-row-filter-by").Select(static x => x.GetAttribute("aria-label") ?? string.Empty)];
        filters.Should().Contain(static x => x.Contains("id = 1", StringComparison.Ordinal), "the premise: the key column offers its filter");
        filters.Should().NotContain(static x => x.Contains("r is:null", StringComparison.Ordinal) || x.Contains("r =", StringComparison.Ordinal),
            "a value that is not NULL and has no key names nothing to filter by, and is never linked as a NULL");

        // A real outside the key links by the value the row holds, not by SQLite's 15-digit print of it.
        context.Navigate("studio/sqlite/database/row?schema=main&name=reals&key.id=i:2");
        IRenderedComponent<RowDetail> sum = context.Render<RowDetail>();
        sum.WaitForAssertion(() => sum.Markup.Should().Contain("0.3"), TimeSpan.FromSeconds(10));

        sum.FindAll("a.ms-row-filter-by").Select(static x => x.GetAttribute("aria-label") ?? string.Empty).Should()
            .Contain(static x => x.Contains("r = 0.30000000000000004", StringComparison.Ordinal), "the link carries the real at full precision");
    }

    /// <summary>P402-J: a JSON value on a SQLite row page is copied as SQLite reads it, and the menu offers no Postgres expression, no containment filter and no LINQ path of a store.</summary>
    [Fact]
    public async Task A_json_value_of_a_row_offers_SQLite_expressions_and_nothing_of_Postgres()
    {
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<RowValue> value = context.Render<RowValue>(parameters => parameters
            .Add(x => x.Column, "payload")
            .Add(x => x.Kind, "json")
            .Add(x => x.Text, """{"customer":{"first name":"Ada"}}"""));

        value.WaitForAssertion(() => value.FindAll(".ms-json-key").Should().HaveCountGreaterThan(1));
        await value.FindAll(".ms-json-key")[1].ClickAsync();
        value.WaitForAssertion(() => value.Find(".ms-copy-menu-path").TextContent.Should().Be("customer"));

        string[] labels = [.. value.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent)];

        labels.Should().Equal("Copy value", "Copy JSONPath", "Copy SQLite json_extract", "Copy SQLite ->> path");
        labels.Should().NotContain(static x => x.Contains("Postgres", StringComparison.Ordinal) || x.Contains("Marten", StringComparison.Ordinal) || x.Contains("LINQ", StringComparison.Ordinal) || x.Contains("containment", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_rows_grid_of_a_table_with_no_key_links_each_row_by_its_rowid()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=loose&tab=rows");

        IRenderedComponent<ObjectDetail> rows = context.Render<ObjectDetail>();

        rows.WaitForAssertion(
            () => rows.FindAll("a").Select(static x => Uri.UnescapeDataString(x.GetAttribute("href") ?? string.Empty)).Should().Contain(static x => x.Contains("key.rowid=i:1", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_references_link_whose_address_carries_a_text_key_opens_the_row_it_names()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using (Microsoft.Data.Sqlite.SqliteConnection host = new(TestDatabase.HostString(path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE parent (code TEXT NOT NULL PRIMARY KEY, label TEXT)");
            TestDatabase.Execute(host, "CREATE TABLE child (id INTEGER PRIMARY KEY, pcode TEXT REFERENCES parent (code))");
            TestDatabase.Execute(host, "INSERT INTO parent VALUES ('007', 'bond'), ('7', 'seven')");
            TestDatabase.Execute(host, "INSERT INTO child VALUES (1, '007')");
        }

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            }).ReadyAsync();

        context.Navigate("studio/sqlite/database/row?schema=main&name=child&key.id=i:1");
        IRenderedComponent<RowDetail> child = context.Render<RowDetail>();

        child.WaitForAssertion(() => child.FindAll(".ms-row-detail-references a").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));
        string href = child.FindAll(".ms-row-detail-references a").Select(static x => x.GetAttribute("href") ?? string.Empty).First(static x => x.Contains("key.code=", StringComparison.Ordinal));
        Uri.UnescapeDataString(href).Should().Contain("key.code=t:007", "the key carries its storage class: a text that reads as a number is still the text");

        // Following it opens the parent row it names: '007' and not '7'.
        context.Navigate(href);
        IRenderedComponent<RowDetail> parent = context.Render<RowDetail>();
        parent.WaitForAssertion(() => parent.Markup.Should().Contain("bond"), TimeSpan.FromSeconds(10));
        parent.Markup.Should().NotContain("seven");
    }

    [Fact]
    public async Task The_browsers_triggers_have_no_function_and_no_state_to_show_and_their_definitions_open_from_the_page()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database?kind=triggers");

        IRenderedComponent<DatabaseObjects> page = context.Render<DatabaseObjects>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-triggers tbody tr .ms-db-name").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));

        page.FindAll(".ms-db-triggers thead th").Select(static x => x.TextContent.Trim()).Should().NotContain(["Function", "State"]).And.Contain(["Name", "Table", "Timing", "Events", "Level"]);
        page.Markup.Should().NotContain("not visible").And.NotContain("does not show you");

        IElement row = page.FindAll(".ms-db-triggers tbody tr").First(static x => x.TextContent.Contains("trg_t_ai", StringComparison.Ordinal));
        row.QuerySelector(".ms-db-expander")!.GetAttribute("data-definition").Should().BeNull("the definition may be asked for: the gate says yes");
        await row.QuerySelector(".ms-db-expander")!.ClickAsync();

        page.WaitForAssertion(() => page.Find(".ms-db-triggers .ms-db-definition-row").TextContent.Should().Contain("CREATE TRIGGER trg_t_ai"), TimeSpan.FromSeconds(10));
        page.Find(".ms-db-triggers .ms-db-definition-row").TextContent.Should().NotContain("function");
    }

    [Fact]
    public async Task A_tables_triggers_tab_is_the_same_grid_with_its_definition_one_click_away()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=t&tab=triggers");

        IRenderedComponent<ObjectDetail> page = context.Render<ObjectDetail>();
        page.WaitForAssertion(() => page.FindAll(".ms-db-triggers tbody tr .ms-db-name").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));

        page.FindAll(".ms-db-triggers thead th").Select(static x => x.TextContent.Trim()).Should().NotContain(["Function", "State"]);
        page.Markup.Should().NotContain("not visible");

        await page.FindAll(".ms-db-triggers tbody tr").First(static x => x.TextContent.Contains("trg_t_bu", StringComparison.Ordinal)).QuerySelector(".ms-db-expander")!.ClickAsync();

        page.WaitForAssertion(() => page.Find(".ms-db-triggers .ms-db-definition-row").TextContent.Should().Contain("CREATE TRIGGER trg_t_bu"), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_composite_foreign_key_with_a_blob_part_offers_no_link_that_would_match_more_rows_than_the_key_names()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using (Microsoft.Data.Sqlite.SqliteConnection host = new(TestDatabase.HostString(path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE pp (a INTEGER, b BLOB, UNIQUE (a, b))");
            TestDatabase.Execute(host, "CREATE TABLE cc (id INTEGER PRIMARY KEY, a INTEGER, b BLOB, FOREIGN KEY (a, b) REFERENCES pp (a, b))");
            TestDatabase.Execute(host, "INSERT INTO pp VALUES (1, X'0102'), (1, X'0304')");
            TestDatabase.Execute(host, "INSERT INTO cc VALUES (1, 1, X'0102')");
            TestDatabase.Execute(host, "CREATE TABLE pp2 (a INTEGER, b TEXT, UNIQUE (a, b))");
            TestDatabase.Execute(host, "CREATE TABLE cc2 (id INTEGER PRIMARY KEY, a INTEGER, b TEXT, FOREIGN KEY (a, b) REFERENCES pp2 (a, b))");
            TestDatabase.Execute(host, "INSERT INTO pp2 VALUES (1, 'x'), (1, 'y')");
            TestDatabase.Execute(host, "INSERT INTO cc2 VALUES (1, 1, 'x')");
        }

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            }).ReadyAsync();

        // The control: with both parts nameable the link is there.
        context.Navigate("studio/sqlite/database/object?schema=main&name=cc2&tab=rows");
        IRenderedComponent<ObjectDetail> plain = context.Render<ObjectDetail>();
        plain.WaitForAssertion(() => plain.FindAll(".ms-row-grid tbody td").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));
        plain.FindAll("a.ms-row-fk-link").Should().NotBeEmpty("both parts of the key are values the engine can name");

        // A blob is not: leaving it out would filter pp to every row with a = 1, more than the key names.
        context.Navigate("studio/sqlite/database/object?schema=main&name=cc&tab=rows");
        IRenderedComponent<ObjectDetail> blob = context.Render<ObjectDetail>();
        blob.WaitForAssertion(() => blob.FindAll(".ms-row-grid tbody td").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));
        blob.FindAll("a.ms-row-fk-link").Should().BeEmpty();
    }

    [Fact]
    public async Task Find_finds_a_table_or_a_view_by_its_name()
    {
        await using SqliteComponentContext context = await ContextAsync();
        FindService find = context.Services.GetRequiredService<FindService>();

        find.IsAvailable.Should().BeTrue();

        FindResult table = await find.FindAsync(context.State.ActiveScope!, "pairs", Xunit.TestContext.Current.CancellationToken);
        table.Found.Should().BeTrue();
        table.Hits.Should().ContainSingle().Which.Id.Should().Contain("pairs");

        FindResult view = await find.FindAsync(context.State.ActiveScope!, "V_T", Xunit.TestContext.Current.CancellationToken);
        view.Hits.Should().ContainSingle().Which.Id.Should().Contain("v_t");

        (await find.FindAsync(context.State.ActiveScope!, "no_such_table", Xunit.TestContext.Current.CancellationToken)).Found.Should().BeFalse();
    }

    [Fact]
    public async Task A_filter_chip_keeps_the_quotes_that_tell_a_text_from_a_number()
    {
        await using SqliteComponentContext context = await ContextAsync();
        context.Navigate("studio/sqlite/database/object?schema=main&name=codes&tab=rows&q=" + Uri.EscapeDataString("code = \"5\""));

        IRenderedComponent<ObjectDetail> quoted = context.Render<ObjectDetail>();
        quoted.WaitForAssertion(() => quoted.FindAll(".ms-row-chip-text").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));
        quoted.Find(".ms-row-chip-text").TextContent.Should().Be("code = \"5\"");

        context.Navigate("studio/sqlite/database/object?schema=main&name=codes&tab=rows&q=" + Uri.EscapeDataString("code = 5"));
        IRenderedComponent<ObjectDetail> number = context.Render<ObjectDetail>();
        number.WaitForAssertion(() => number.FindAll(".ms-row-chip-text").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));
        number.Find(".ms-row-chip-text").TextContent.Should().Be("code = 5");
    }

    [Fact]
    public async Task A_rows_row_opened_by_its_rowid_has_previous_and_next_where_the_page_it_came_from_has_them_and_copies_a_key_the_address_reads()
    {
        await using SqliteComponentContext context = await ContextAsync();

        // The Rows tab of a table with no key: the page remembers each row's rowid for row detail's previous and next.
        context.Navigate("studio/sqlite/database/object?schema=main&name=loose&tab=rows");
        IRenderedComponent<ObjectDetail> rows = context.Render<ObjectDetail>();
        rows.WaitForAssertion(() => rows.FindAll(".ms-row-grid tbody tr, table tbody tr").Count.Should().BeGreaterThan(2), TimeSpan.FromSeconds(10));

        context.Navigate("studio/sqlite/database/row?schema=main&name=loose&key.rowid=i:2");
        IRenderedComponent<RowDetail> detail = context.Render<RowDetail>();
        detail.WaitForAssertion(() => detail.FindAll("a[aria-label='Previous row']").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));

        Uri.UnescapeDataString(detail.Find("a[aria-label='Previous row']").GetAttribute("href")!).Should().Contain("key.rowid=i:1");
        Uri.UnescapeDataString(detail.Find("a[aria-label='Next row']").GetAttribute("href")!).Should().Contain("key.rowid=i:3");

        // "Copy key" on a row opened by its rowid is the locator as the address writes it: the Rows tab's filter would refuse "rowid = 2", which names no column.
        string[] copies = [.. detail.FindAll(".ms-menu-item").Where(static x => x.QuerySelector(".ms-menu-item-label")?.TextContent == "Copy key").Select(static x => x.QuerySelector(".ms-menu-item-detail")!.TextContent)];
        copies.Should().Equal("key.rowid=i:2");
    }
    [Fact]
    public async Task A_tables_foreign_key_is_said_to_be_declared_and_not_enforced()
    {
        await using SqliteComponentContext context = await ContextAsync();
        IRenderedComponent<Relationships> page = context.Render<Relationships>();

        page.WaitForAssertion(() => page.FindAll(".ms-graph-row").Should().NotBeEmpty(), TimeSpan.FromSeconds(10));

        // Whether SQLite enforces a key depends on each connection's PRAGMA foreign_keys, so no row says that it does.
        page.FindAll(".ms-graph-row .ms-badge").Select(static x => x.TextContent.Trim()).Should().OnlyContain(static x => x == "declared");
        page.Find(".ms-graph-row .ms-badge").GetAttribute("title").Should().Contain("PRAGMA foreign_keys = ON");
        page.Markup.Should().NotContain(">enforced<");
    }
}
