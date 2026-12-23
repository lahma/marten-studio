using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The kit's database browser over SQLite, walked in Chromium: the Tables list and the flags SQLite's own kinds of table carry, a table's tabs, its rows (paging, a filter, a row's detail and
/// its references), the rows of tables with no key (P207's fixes), a view's and a trigger's definition, Relationships and Find.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class DatabaseBrowserBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private static readonly string[] KeylessTables = ["sqlite_stat1", "sqlite_sequence"];

    private static ILocator TableRow(StudioPage studio, string name) =>
        studio.Page.Locator("table.ms-db-relations tbody tr").Filter(new LocatorFilterOptions { Has = studio.Page.Locator("a.ms-db-name[title='main." + name + "']") });

    [BrowserFact]
    public async Task The_Tables_list_names_every_table_and_flags_what_SQLite_makes_of_it()
    {
        await AdminAsync("tables-list", async studio =>
        {
            await OpenAsync(studio, "database");

            // 11 of the sample's own tables (customers ... product_search_*) and the two SQLite keeps for itself.
            await HasCountAsync(studio.Page.Locator("table.ms-db-relations tbody tr"), 13);

            await ShowsAsync(TableRow(studio, "products"), "STRICT");
            await ShowsAsync(TableRow(studio, "order_lines"), "WITHOUT ROWID");
            await ShowsAsync(TableRow(studio, "product_search"), "virtual · fts5");
            await ShowsAsync(TableRow(studio, "product_search_data"), "shadow · product_search");
            await ShowsAsync(TableRow(studio, "product_search_idx"), "WITHOUT ROWID");
            await ShowsAsync(TableRow(studio, "sqlite_stat1"), "internal");
            await ShowsAsync(TableRow(studio, "sqlite_sequence"), "internal");
            await ShowsAsync(TableRow(studio, "orders"), "1 in");

            // The name filter writes the address and narrows the list.
            await studio.Page.Locator("input[aria-label='Filter tables by name']").FillAsync("order");
            await HasCountAsync(studio.Page.Locator("table.ms-db-relations tbody tr"), 3);

            studio.AssertClean("reading the Tables list and filtering it");
        });
    }

    [BrowserFact]
    public async Task The_Views_and_Triggers_lists_show_the_view_and_expand_the_triggers_definition()
    {
        await AdminAsync("views-and-triggers", async studio =>
        {
            await OpenAsync(studio, "database?kind=views");
            await ShowsAsync(studio.Page.Locator("table.ms-db-relations tbody"), "order_totals");

            await OpenAsync(studio, "database?kind=triggers");
            ILocator row = studio.Page.Locator("tbody tr").Filter(new LocatorFilterOptions { HasText = "trg_orders_audit" });
            await ShowsAsync(row, "AFTER");
            await ShowsAsync(row, "INSERT");
            await ShowsAsync(row, "main.orders");

            await studio.Page.Locator("button.ms-db-expander").First.ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-db-definition-row"), "CREATE TRIGGER trg_orders_audit");

            studio.AssertClean("reading the lists of views and triggers and expanding a trigger's definition");
        });
    }

    [BrowserFact]
    public async Task A_tables_columns_keys_and_indexes_are_on_their_tabs()
    {
        await AdminAsync("table-tabs", async studio =>
        {
            await OpenObjectAsync(studio, "products", "columns");
            ILocator content = Content(studio);
            await ShowsAsync(content, "price_with_tax_cents");
            await ShowsAsync(content, "sku");
            await ShowsAsync(content, "INTEGER");

            await OpenObjectAsync(studio, "products", "keys");
            await ShowsAsync(content, "Rows are identified by (id)");
            await ShowsAsync(content, "pk_products");
            await ShowsAsync(content, "sqlite_autoindex_products_1");
            await ShowsAsync(content, "UNIQUE (\"sku\")");
            await ShowsAsync(content, "main.order_lines");

            await OpenObjectAsync(studio, "orders", "definition");
            await ShowsAsync(content, "CREATE TABLE orders");
            await ShowsAsync(content, "AUTOINCREMENT");

            studio.AssertClean("reading a table's Columns, Keys & indexes and Definition tabs");
        });
    }

    [BrowserFact]
    public async Task A_views_definition_is_its_query_and_it_keeps_no_rows()
    {
        await AdminAsync("view-definition", async studio =>
        {
            await OpenObjectAsync(studio, "order_totals", "definition");

            ILocator content = Content(studio);

            // The note is the page's About, closed until the visitor asks for it.
            await studio.Page.Locator(".ms-about-toggle").ClickAsync();
            await ShowsAsync(content, "A view keeps no rows");
            await ShowsAsync(content, "CREATE VIEW order_totals AS");
            await ShowsAsync(content, "GROUP BY o.id");

            studio.AssertClean("reading a view's definition");
        });
    }

    [BrowserFact]
    public async Task Rows_page_by_key_filter_and_open_into_a_rows_detail_with_its_references()
    {
        await AdminAsync("rows", async studio =>
        {
            await OpenObjectAsync(studio, "orders", "rows");

            ILocator rows = GridRows(studio);
            await HasCountAsync(rows, 50);
            await Assertions.Expect(FirstColumn(rows.First)).ToHaveTextAsync("1", new LocatorAssertionsToHaveTextOptions { Timeout = Timeout });

            // Paging: Next reads the next 50 by key.
            await studio.Page.Locator(".ms-pager button:text-is('Next')").ClickAsync();
            await Assertions.Expect(FirstColumn(rows.First)).ToHaveTextAsync("51", new LocatorAssertionsToHaveTextOptions { Timeout = Timeout });
            await HasCountAsync(rows, 50);

            await studio.Page.Locator(".ms-pager button:text-is('First')").ClickAsync();
            await Assertions.Expect(FirstColumn(rows.First)).ToHaveTextAsync("1", new LocatorAssertionsToHaveTextOptions { Timeout = Timeout });

            // A filter: every row of the page says paid, and a Clear button appears.
            await studio.Page.Locator("#ms-row-filter-input").FillAsync("status = paid");
            await studio.Page.Locator("#ms-row-filter-input").BlurAsync();
            await studio.Page.Locator("form.ms-row-filter button[type=submit]").ClickAsync();
            await HasCountAsync(rows.Filter(new LocatorFilterOptions { HasNotText = "paid" }), 0);
            await HasCountAsync(rows, 50);
            await VisibleAsync(studio.Page.Locator("form.ms-row-filter button:text-is('Clear')"));

            // A row's detail: its key opens it, and the page says what it points at and what points at it.
            await rows.First.Locator("a.ms-row-open-link").ClickAsync();
            await studio.WaitForLocationAsync("location.pathname.endsWith('/database/row')");

            ILocator content = Content(studio);
            await ShowsAsync(content, "main.orders");
            await ShowsAsync(content, "customer_id");
            await ShowsAsync(content, "References");
            await ShowsAsync(content, "main.customers");
            await ShowsAsync(content, "Referenced by");
            await ShowsAsync(content, "main.order_lines");

            studio.AssertClean("paging, filtering and opening rows");
        });
    }

    /// <summary>The position, among the grid's rows, of the element that has the focus, or -1.</summary>
    private const string FocusedRowIndex = "() => [...document.querySelectorAll('.ms-row-grid tbody tr.ms-row-item')].indexOf(document.activeElement)";

    /// <summary>
    /// Whether the grid's last row lies inside the window, with the numbers that say why not: its rect, the window and the scroll position. One pixel is tolerated: the page scrolls in whole pixels while the
    /// layout is fractional, so the last row's bottom can be a fraction of a pixel past the window at the furthest scroll.
    /// </summary>
    private const string LastRowGeometry = """
        () => {
          const r = [...document.querySelectorAll('.ms-row-grid tbody tr.ms-row-item')].at(-1).getBoundingClientRect();
          return JSON.stringify({ top: r.top, bottom: r.bottom, innerHeight, scrollY, inView: r.top >= -1 && r.bottom <= innerHeight + 1 });
        }
        """;

    private static async Task<(bool InView, string Geometry)> LastRowAsync(IPage page)
    {
        string json = await page.EvaluateAsync<string>(LastRowGeometry);
        return (json.Contains("\"inView\":true", StringComparison.Ordinal), json);
    }

    [BrowserFact]
    public async Task The_arrow_keys_Home_and_End_move_the_focus_between_rows_and_never_scroll_the_page_or_leave_a_controls_own_keys()
    {
        await AdminAsync("rows-arrow-keys", async studio =>
        {
            await OpenObjectAsync(studio, "orders", "rows");

            ILocator rows = GridRows(studio);
            await HasCountAsync(rows, 50);

            IPage page = studio.Page;

            // The row itself has the focus: ArrowDown moves it to the next row and the window does not scroll under the key.
            await rows.Nth(0).FocusAsync();
            double scrollY = await page.EvaluateAsync<double>("() => window.scrollY");
            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(1, "ArrowDown moves to the next row");
            (await page.EvaluateAsync<double>("() => window.scrollY")).Should().Be(scrollY, "the browser's own scroll is stopped while a row has the focus");

            await page.Keyboard.PressAsync("ArrowUp");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(0);

            // At the first row ArrowUp does nothing: no wrap, and no scroll.
            await page.Keyboard.PressAsync("ArrowUp");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(0, "there is no wrap");
            (await page.EvaluateAsync<double>("() => window.scrollY")).Should().Be(scrollY);

            // The page is taller than the window: the last row is below the fold until End brings it in, by the least that shows it.
            var before = await LastRowAsync(page);
            before.InView.Should().BeFalse("the 50 rows are taller than the window, so the last one starts out of view (the premise of this test): " + before.Geometry);
            await page.Keyboard.PressAsync("End");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(49, "End goes to the last row of the page");
            var after = await LastRowAsync(page);
            after.InView.Should().BeTrue("the focused row is scrolled into view: " + after.Geometry);

            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(49, "there is no wrap at the end either");

            await page.Keyboard.PressAsync("Home");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(0, "Home goes to the first row");

            // With a modifier down the key is the browser's own: the focused row does not change.
            await page.Keyboard.PressAsync("Shift+ArrowDown");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(0, "Shift+ArrowDown is not a row move");
            await page.Keyboard.PressAsync("Control+ArrowDown");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(0, "Ctrl+ArrowDown is not a row move");

            // A row opened in place: its preview is not a row, so ArrowDown steps over it.
            await page.Keyboard.PressAsync("Space");
            await HasCountAsync(page.Locator(".ms-row-grid tbody tr.ms-row-preview-row"), 1);
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(0, "opening a row in place leaves the focus on it");

            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(1, "the open row's preview is skipped");
            (await page.EvaluateAsync<bool>("() => document.activeElement.previousElementSibling.classList.contains('ms-row-preview-row')"))
                .Should().BeTrue("the second row is the one after the preview");

            // A control inside a row keeps its own keys: ArrowDown on a link moves no row focus.
            ILocator link = rows.Nth(1).Locator("a.ms-row-open-link");
            await link.FocusAsync();
            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<bool>("() => document.activeElement.matches('tr.ms-row-item a.ms-row-open-link')"))
                .Should().BeTrue("a link's own ArrowDown is not the grid's");
            (await page.EvaluateAsync<int>(FocusedRowIndex)).Should().Be(-1);

            studio.AssertClean("moving between the rows of a table with the arrow keys");
        });
    }

    [BrowserFact]
    public async Task A_row_of_a_table_with_no_key_is_named_by_its_rowid_and_its_references_render()
    {
        await AdminAsync("keyless-rows", async studio =>
        {
            // P207: the references of a keyless rowid row read by the rowid and say it points at nothing.
            foreach (string table in KeylessTables)
            {
                await OpenAsync(studio, "database/row?schema=main&name=" + table + "&key.rowid=i:1");

                ILocator content = Content(studio);
                await ShowsAsync(content, "This table has no key that names every row, so this row is named by its rowid");
                await Assertions.Expect(content.Locator(".ms-page-identity .ms-row-locator-note")).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = Timeout });
                await ShowsAsync(content, "No foreign key goes out of this table.");
                await ShowsAsync(content, "Referenced by");
                await HasCountAsync(content.Locator(".ms-db-refusal"), 0);
            }

            // The Rows tab of a table with no key pages by physical position.
            await OpenObjectAsync(studio, "sqlite_sequence", "rows");
            await ShowsAsync(Content(studio), "keyset on rowid");
            await ShowsAsync(GridRows(studio).First, "orders");

            studio.AssertClean("opening the rows of tables with no key");
        });
    }

    [BrowserFact]
    public async Task The_Rows_tab_of_an_FTS_shadow_table_shows_a_composite_key_and_its_blob_cells()
    {
        await AdminAsync("shadow-table-rows", async studio =>
        {
            await OpenObjectAsync(studio, "product_search_idx", "rows");

            ILocator content = Content(studio);
            await ShowsAsync(content, "keyset on (segid, term)");

            ILocator rows = GridRows(studio);
            await HasCountAsync(rows, 2);

            // An empty blob and a short one, each said by its length rather than drawn as bytes.
            await ShowsAsync(rows.First, "(0 bytes)");
            await ShowsAsync(rows.Nth(1), "2 B");

            studio.AssertClean("opening the rows of product_search_idx");
        });
    }

    [BrowserFact]
    public async Task Relationships_draws_the_foreign_keys_and_lists_the_tables_with_none()
    {
        await AdminAsync("relationships", async studio =>
        {
            await OpenAsync(studio, "relationships");

            await VisibleAsync(studio.Page.Locator("svg.ms-graph-svg"));

            ILocator content = Content(studio);
            await ShowsAsync(content, "Every foreign key between the tables of this database");

            ILocator table = studio.Page.Locator(".ms-graph-table-panel table tbody tr");
            await HasCountAsync(table, 3);
            await ShowsAsync(table.Filter(new LocatorFilterOptions { HasText = "main.order_lines" }).First, "main.orders");
            await ShowsAsync(table.Filter(new LocatorFilterOptions { HasText = "main.orders" }).Last, "customer_id");

            // The tables that have no foreign key are named apart.
            await ShowsAsync(content, "No foreign keys");
            await ShowsAsync(content, "main.order_audit");

            studio.AssertClean("reading Relationships");
        });
    }

    [BrowserFact]
    public async Task Find_by_a_tables_name_leads_to_the_table()
    {
        await AdminAsync("find", async studio =>
        {
            await OpenAsync(studio, "database");

            ILocator input = studio.Page.Locator("#ms-find-input");
            await input.FillAsync("order_totals");
            await input.PressAsync("Enter");

            // The one hit is in the scope on screen, so the box may follow it by itself; otherwise it is a link in the panel.
            await studio.Page.WaitForFunctionAsync(
                "() => location.search.includes('name=order_totals') || document.querySelector('.ms-find-hit') !== null",
                null,
                new PageWaitForFunctionOptions { Timeout = Timeout });

            if (!await studio.Page.EvaluateAsync<bool>("() => location.search.includes('name=order_totals')"))
            {
                await ShowsAsync(studio.Page.Locator(".ms-find-panel"), "main.order_totals");
                await studio.Page.Locator(".ms-find-hit").First.ClickAsync();
            }

            await studio.WaitForLocationAsync("location.pathname.endsWith('/database/object') && location.search.includes('name=order_totals')");
            await ShowsAsync(Content(studio), "order_totals");

            studio.AssertClean("finding a view by its name");
        });
    }

    [BrowserFact]
    public async Task A_tenants_database_and_the_memory_database_are_other_sources_of_the_same_pages()
    {
        await AdminAsync("other-sources", async studio =>
        {
            await studio.GoAsync(Host.ModuleUrl("database/object?schema=main&name=notes&tab=rows&store=tenants&db=tenant-b"));

            ILocator rows = GridRows(studio);
            await HasCountAsync(rows, 50);
            await ShowsAsync(rows.First, "Note 1");

            await studio.GoAsync(Host.ModuleUrl("database/object?schema=main&name=cache_entries&tab=rows&store=cache&db=default"));
            await ShowsAsync(GridRows(studio).First, "entry:");

            studio.AssertClean("opening a tenant's file and the shared memory database");
        });
    }
}
