using Microsoft.Playwright;

namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// Every page of the sample as <c>admin</c>, who holds every capability, with no console error and no failed request. The demo database's names are what each page is held to;
/// what a page says about what it refuses is its module's words, and is held only where the module's tests do not reach.
/// </summary>
[Collection(FirebirdBrowserSuite.Name)]
public sealed class AdminWalkBrowserTests(BrowserSuiteFixture fixture) : FirebirdBrowserTests(fixture)
{
    [BrowserFact]
    public async Task The_front_page_the_overview_and_activity_render()
    {
        await AdminAsync("admin-home", async studio =>
        {
            await studio.GoAsync(Host.StudioUrl(), scoped: false);
            await VisibleAsync(studio.Page.Locator(".ms-content"));

            await OpenAsync(studio, string.Empty);
            ILocator content = Content(studio);
            await ShowsAsync(content, "ODS version");
            await ShowsAsync(content, "/var/lib/firebird/data/demo.fdb");

            foreach (string entry in (string[]) ["Overview", "Query", "Tables", "Relationships"])
            {
                await VisibleAsync(studio.Page.Locator("a.ms-nav-link:has(.ms-nav-link-text:text-is('" + entry + "'))"));
            }

            await studio.GoAsync(Host.StudioUrl("activity"), scoped: false);
            await VisibleAsync(studio.Page.Locator(".ms-content"));

            studio.AssertClean("an admin opening the front page, the overview and Activity");
        });
    }

    [BrowserFact]
    public async Task The_second_database_is_a_source_of_its_own()
    {
        await AdminAsync("admin-reporting", async studio =>
        {
            await OpenAsync(studio, "database?store=reporting");
            await ShowsAsync(Content(studio), "DAILY_SALES");
            await ShowsAsync(Content(studio), "REGION");

            await OpenAsync(studio, "?store=reporting");
            await ShowsAsync(Content(studio), "reporting.fdb");

            studio.AssertClean("an admin reading the reporting database");
        });
    }

    [BrowserFact]
    public async Task The_tables_list_and_the_kinds_of_object_show_the_demo_schema()
    {
        await AdminAsync("admin-kinds", async studio =>
        {
            await OpenAsync(studio, "database");
            ILocator content = Content(studio);

            foreach (string relation in (string[]) ["CUSTOMER", "SALES_ORDER", "ORDER_LINE", "SHIPMENT_LINE", "EVENT_LOG", "Media Asset", "VehicleFleet", "TMP_CART", "EXT_PRICE_FEED"])
            {
                await ShowsAsync(content, relation);
            }

            (string Kind, string Name)[] kinds =
            [
                ("Views", "V_ORDER_TOTALS"),
                ("Functions", "ORDER_TOTAL"),
                ("Triggers", "TR_SALES_ORDER_BI"),
                ("Sequences", "SEQ_SALES_ORDER"),
                ("Domains", "D_MONEY"),
            ];

            foreach ((string kind, string name) in kinds)
            {
                await studio.Page.Locator(".ms-db-kind-tabs a.ms-tab").Filter(new LocatorFilterOptions { HasText = kind }).First.ClickAsync(new LocatorClickOptions { Timeout = Timeout });
                await ShowsAsync(content, name);
            }

            studio.AssertClean("an admin walking the kinds of object");
        });
    }

    [BrowserFact]
    public async Task A_table_shows_its_structure_and_its_rows()
    {
        await AdminAsync("admin-table", async studio =>
        {
            await OpenRelationAsync(studio, "ORDER_LINE");
            ILocator content = Content(studio);

            await OpenTabAsync(studio, "Columns");
            await ShowsAsync(content, "LINE_TOTAL");

            await OpenTabAsync(studio, "Keys");
            await ShowsAsync(content, "FK_ORDER_LINE_PRODUCT");

            await OpenTabAsync(studio, "Rows");
            await VisibleAsync(GridRows(studio));

            // A row, with its two-column key.
            await studio.Page.Locator(".ms-row-grid a[href*='database/row']").First.ClickAsync(new LocatorClickOptions { Timeout = Timeout });
            await studio.WaitForLocationAsync("location.pathname.endsWith('/database/row')");
            await ShowsAsync(content, "SKU");

            studio.AssertClean("an admin reading a table, its keys and a row");
        });
    }

    [BrowserFact]
    public async Task Views_and_computed_columns_that_advance_a_sequence_are_not_read()
    {
        await AdminAsync("admin-refused", async studio =>
        {
            string before = await Fixture.Database.StateAsync();

            // The view and the view over it: whatever the pages say, the sequences stand where they stood.
            foreach (string view in (string[]) ["V_NEXT_INVOICE_NUMBER", "V_INVOICE_PREVIEW"])
            {
                await OpenAsync(studio, "database");
                await studio.Page.Locator(".ms-db-kind-tabs a.ms-tab").Filter(new LocatorFilterOptions { HasText = "Views" }).First.ClickAsync(new LocatorClickOptions { Timeout = Timeout });
                await studio.Page.Locator(".ms-content a.ms-db-name").Filter(new LocatorFilterOptions { HasText = view }).First.ClickAsync(new LocatorClickOptions { Timeout = Timeout });
                await studio.WaitForLocationAsync("location.pathname.endsWith('/database/object')");
                await studio.WaitForInteractiveAsync();
                await ShowsAsync(Content(studio), view);
            }

            // The table is read; its computed column that advances a sequence is not.
            await OpenRelationAsync(studio, "TICKET");
            await OpenTabAsync(studio, "Rows");
            await ShowsAsync(Content(studio), "Parcel arrived open");

            (await Fixture.Database.StateAsync()).Should().Be(before, "reading the views and the table advanced no sequence and wrote nothing");

            studio.AssertClean("an admin opening what the studio refuses to read");
        });
    }

    [BrowserFact]
    public async Task Relationships_draw_the_demo_schema()
    {
        await AdminAsync("admin-relationships", async studio =>
        {
            await OpenAsync(studio, "relationships");
            await ShowsAsync(Content(studio), "SALES_ORDER");

            studio.AssertClean("an admin opening Relationships");
        });
    }

    [BrowserFact]
    public async Task The_console_reads_and_refuses_what_would_write()
    {
        await AdminAsync("admin-console", async studio =>
        {
            string before = await Fixture.Database.StateAsync();
            await OpenAsync(studio, "query");

            await RunSqlAsync(studio, "select count(*) from CUSTOMER");
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid"), "2000");

            await RunSqlAsync(studio, "select gen_id(SEQ_INVOICE_PREVIEW, 1) from rdb$database");
            await VisibleAsync(studio.Page.Locator(".ms-workbench-result .ms-query-error"));

            (await Fixture.Database.StateAsync()).Should().Be(before, "the console ran one read and refused the other");

            studio.AssertClean("an admin using the SQL console");
        });
    }

    /// <summary>The two pages that read the most of the server: the monitoring tables, and every check of Health with the evidence of each finding opened.</summary>
    [BrowserFact]
    public async Task Monitoring_and_health_show_the_demo_and_change_nothing()
    {
        await AdminAsync("admin-monitoring-health", async studio =>
        {
            string before = await Fixture.Database.StateAsync();
            ILocator content = Content(studio);

            await OpenAsync(studio, "activity");

            foreach (string section in (string[]) ["gap", "transactions", "connections", "statements", "reads"])
            {
                await VisibleAsync(content.Locator("#ms-fbact-" + section));
            }

            await OpenAsync(studio, "health");
            ILocator findings = content.Locator(".ms-health-findings");

            foreach (string subject in (string[]) ["IX_CUSTOMER_EMAIL", "AUDIT_NOTE", "TR_PRODUCT_AUDIT", "LEGACY_SETTINGS"])
            {
                await ShowsAsync(findings, subject);
            }

            (await Fixture.Database.StateAsync()).Should().Be(before, "a check reads");

            studio.AssertClean("an admin reading Monitoring and Health");
        });
    }

    [BrowserFact]
    public async Task The_connection_and_storage_pages_render_and_nothing_scrolls_sideways_at_phone_width()
    {
        await AdminAsync("admin-pages", async studio =>
        {
            await OpenAsync(studio, "database/connection");
            ILocator content = Content(studio);
            await ShowsAsync(content, "The application's connection string");
            await ShowsAsync(content, "What the server says of Data Studio's connection");

            await OpenAsync(studio, "storage");
            await ShowsAsync(content, "Indexes by selectivity");
            await studio.Page.Locator("button[data-action='measure']").ClickAsync(new LocatorClickOptions { Timeout = Timeout });
            await VisibleAsync(studio.Page.Locator(".ms-firebird-measured"));

            await studio.Page.SetViewportSizeAsync(390, 844);

            foreach (string page in (string[]) ["storage", "database/connection", string.Empty])
            {
                await OpenAsync(studio, page);
                await VisibleAsync(studio.Page.Locator(".ms-content [data-ms-main]"));

                (await studio.Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"))
                    .Should().BeLessThanOrEqualTo(0, "'{0}' does not scroll sideways as a page", page);
            }

            studio.AssertClean("an admin reading the connection and storage pages");
        });
    }

    private static async Task RunSqlAsync(StudioPage studio, string sql)
    {
        await studio.Page.Locator("#ms-query-sql").FillAsync(sql);
        await studio.Page.Locator("#ms-query-sql").BlurAsync();
        await studio.Page.Locator(".ms-query-run").ClickAsync();
    }
}
