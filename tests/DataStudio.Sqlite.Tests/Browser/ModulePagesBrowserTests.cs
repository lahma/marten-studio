using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The SQLite module's own pages, walked as an operator with every capability on (the sample's configuration) in Chromium, over the files the sample made: the front page and the rail,
/// Overview, Connection and Storage. Each scenario ends by asserting the page made no console error, no uncaught exception and no response of 400 or more.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class ModulePagesBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private static readonly string[] RailEntries = ["Overview", "Tables", "Connection", "Relationships", "Storage", "Activity"];

    [BrowserFact]
    public async Task The_front_page_and_the_rail_lead_to_the_SQLite_modules_pages()
    {
        await AdminAsync("front-and-rail", async studio =>
        {
            await studio.GoAsync(Host.Url(SampleSite.StudioPath), scoped: false);

            ILocator page = studio.Page.Locator(".ms-studio");
            await ShowsAsync(page, "SQLite");

            // The rail's entries, each a link the module owns, and the shell's own Activity.
            foreach (string entry in RailEntries)
            {
                await VisibleAsync(studio.Page.Locator("a.ms-nav-link:has(.ms-nav-link-text:text-is('" + entry + "'))"));
            }

            // The sample registers a default source, a memory database and a folder of tenants, and the capabilities chip counts all three on.
            await ShowsAsync(page, "tenants");
            await ShowsAsync(page, "cache");
            await ShowsAsync(page, "3 / 3");

            studio.AssertClean("opening the front page and reading the rail");
        });
    }

    [BrowserFact]
    public async Task Overview_says_which_file_it_is_and_how_it_is_stored()
    {
        await AdminAsync("overview", async studio =>
        {
            await OpenAsync(studio, string.Empty);

            ILocator content = Content(studio);
            await ShowsAsync(content, "Overview");
            await ShowsAsync(content, "demo.db");
            await ShowsAsync(content, "Journal mode");
            await ShowsAsync(content, "wal");
            await ShowsAsync(content, "Page size");
            await ShowsAsync(content, "Tables");

            // The two tables SQLite keeps for itself are counted apart and said so (sqlite_sequence and sqlite_stat1).
            await ShowsAsync(content, "leaves out 2 tables SQLite keeps for itself");

            studio.AssertClean("reading Overview");
        });
    }

    [BrowserFact]
    public async Task Connection_shows_the_settings_one_by_one_and_never_the_connection_string()
    {
        await AdminAsync("connection", async studio =>
        {
            await OpenAsync(studio, "database/connection");

            ILocator content = Content(studio);
            await ShowsAsync(content, "How this application connects to this database");
            await ShowsAsync(content, "Foreign Keys");
            await ShowsAsync(content, "Mode=ReadOnly for a file");
            await ShowsAsync(content, "Pooling=False");
            await ShowsAsync(content, "sqlite_version()");

            string text = await content.InnerTextAsync();
            text.Should().NotContain("Foreign Keys=True", "the settings are shown one by one, and the connection string never is (D33)");
            text.Should().NotContain("Data Source=", "the connection string is never shown");

            studio.AssertClean("reading Connection");
        });
    }

    [BrowserFact]
    public async Task Storage_shows_the_files_and_the_pages_and_measures_the_tables_where_the_library_can()
    {
        await AdminAsync("storage", async studio =>
        {
            await OpenAsync(studio, "storage");

            ILocator content = Content(studio);
            await ShowsAsync(content, "The files");
            await ShowsAsync(content, "Database file");
            await ShowsAsync(content, "Write-ahead log");
            await ShowsAsync(content, "Page size");

            // Measuring reads every page of the file, so it is an action the visitor asks for; a SQLite without the dbstat table (the bundle this suite's host runs on is one) says so instead.
            ILocator measure = studio.Page.Locator("[data-action=measure]");
            ILocator withheld = studio.Page.Locator("[data-note=no-dbstat]");

            await studio.Page.WaitForFunctionAsync(
                "() => document.querySelector('[data-action=measure]') !== null || document.querySelector('[data-note=no-dbstat]') !== null",
                null,
                new PageWaitForFunctionOptions { Timeout = Timeout });

            if (await measure.CountAsync() > 0)
            {
                await measure.ClickAsync();
                await VisibleAsync(content.Locator("table tbody tr"));
                await ShowsAsync(content, "customers");
            }
            else
            {
                await ShowsAsync(withheld, "SQLITE_ENABLE_DBSTAT_VTAB");
            }

            studio.AssertClean("reading Storage and measuring the table sizes");
        });
    }
}
