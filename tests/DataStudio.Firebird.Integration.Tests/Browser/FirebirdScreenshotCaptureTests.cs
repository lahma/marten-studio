using Microsoft.Playwright;

namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// Retakes the Firebird pictures of <c>docs/screenshots/</c>, <c>firebird-*.png</c>, from the sample in a real browser: <c>admin</c>, the light theme, one window of 1440×900.
/// Opt-in (<see cref="ScreenshotCapture" />): it writes tracked files.
/// </summary>
/// <remarks>
/// <b>A sample of its own, started as <c>dotnet run</c> starts it: with its traffic on.</b> The suite's shared host turns the traffic off so that a walk can compare the database
/// before and after, and a database nobody uses has no transaction holding cleanup back, no running statement and no reads to show. It is stopped before the test ends, so that
/// it removes its container.
/// </remarks>
[Collection(FirebirdBrowserSuite.Name)]
public sealed class FirebirdScreenshotCaptureTests(BrowserSuiteFixture fixture) : FirebirdBrowserTests(fixture)
{
    /// <summary>How often Monitoring is read again while the traffic has not yet fallen behind the export's transaction.</summary>
    private const int GapAttempts = 12;

    /// <summary>A join with a filter and a sort, short enough that its rows and what it read are in one window.</summary>
    private const string JoinStatement =
        """
        select o.ID, c.NAME, c.COUNTRY_CODE, o.ORDERED_AT
        from SALES_ORDER o
        join CUSTOMER c on c.ID = o.CUSTOMER_ID
        where o.STATUS = 'OPEN'
        order by o.ORDERED_AT desc
        fetch first 8 rows only
        """;

    [ScreenshotFact]
    public async Task Retake_the_firebird_screenshots()
    {
        // The sample's own settings: the traffic on, and the largest table as large as `dotnet run` makes it.
        await using SampleProcess process = await FirebirdSample.StartAsync(
            new Dictionary<string, string?> { ["Sample__Traffic"] = "true", ["Sample__Rows"] = null },
            TestContext.Current.CancellationToken);
        SampleSite site = new(process);

        try
        {
            await BrowserFixture.WarmUpAsync(Fixture.Browser, site, site.ModuleUrl());
            await BrowserScenario.RunAsync(Fixture.Browser, "firebird-screenshots", site, "admin", CaptureAllAsync);
        }
        finally
        {
            await process.StopAsync();
        }
    }

    private static async Task CaptureAllAsync(StudioPage studio)
    {
        string directory = ScreenshotCapture.Folder();
        ILocator content = Content(studio);

        // The window, not the whole page: every picture of the set has the same size.
        Task CaptureAsync(string name) => ScreenshotCapture.CaptureAsync(studio, directory, name, fullPage: false);

        await OpenAsync(studio, string.Empty);
        await ShowsAsync(content, "ODS version");
        await studio.SetThemeAsync("light");
        await CaptureAsync("firebird-overview");

        await OpenAsync(studio, "database");
        await ShowsAsync(content, "CUSTOMER");
        await CaptureAsync("firebird-tables");

        await OpenRelationAsync(studio, "CUSTOMER");
        await OpenTabAsync(studio, "Rows");
        await VisibleAsync(GridRows(studio));
        await studio.Page.Locator("#ms-row-filter-input").FillAsync("COUNTRY_CODE = FI");
        await studio.Page.Locator("#ms-row-filter-input").BlurAsync();
        await studio.Page.Locator("form.ms-row-filter button[type=submit]").ClickAsync();
        await VisibleAsync(studio.Page.Locator(".ms-row-chip"));
        await VisibleAsync(studio.Page.Locator(".ms-row-tab[data-state='loaded'][aria-busy='false']"));
        await CaptureAsync("firebird-rows");

        await OpenRelationAsync(studio, "SALES_ORDER");
        await OpenTabAsync(studio, "Uses");
        await VisibleAsync(studio.Page.Locator(".ms-db-uses-table"));
        await CaptureAsync("firebird-object");

        await OpenAsync(studio, "query");
        await studio.Page.Locator("#ms-query-sql").FillAsync(JoinStatement);
        await studio.Page.Locator("#ms-query-sql").BlurAsync();
        await studio.Page.Locator(".ms-query-run").ClickAsync();
        await VisibleAsync(studio.Page.Locator("table.ms-query-grid"));
        await VisibleAsync(studio.Page.Locator(".ms-query-reads-table"));

        // The plan and what was read are two tabs of one result: a picture of each.
        await CaptureAsync("firebird-query-reads");
        await studio.Page.Locator(".ms-query-tab").Filter(new LocatorFilterOptions { HasText = "Plan" }).ClickAsync();
        await VisibleAsync(studio.Page.Locator(".ms-query-plan-tree"));
        await CaptureAsync("firebird-query-plan");

        await OpenAsync(studio, "health");
        ILocator finding = content.Locator(".ms-health-findings details.ms-finding-row").First;
        await finding.Locator("summary").ClickAsync();
        await VisibleAsync(finding.Locator(".ms-health-why"));
        await CaptureAsync("firebird-health");

        await OpenAsync(studio, "storage");
        await studio.Page.Locator("button[data-action='measure']").ClickAsync(new LocatorClickOptions { Timeout = Timeout });
        ILocator measured = studio.Page.Locator(".ms-firebird-measured");
        await VisibleAsync(measured);
        // What was measured is below the catalog's bound: the window is moved to it, centred so that its heading and button stay above it.
        await measured.EvaluateAsync("element => element.scrollIntoView({ block: 'center' })");
        await CaptureAsync("firebird-storage");

        // The last one: what to do about the export's transaction is said once it has been open for a minute.
        await OpenAsync(studio, "activity");
        await WaitForTheExportToHoldCleanupAsync(studio);
        await CaptureAsync("firebird-monitoring");

        studio.AssertClean("an admin taking the pictures of the docs");
    }

    /// <summary>
    /// Reads Monitoring again until it names the export as what holds cleanup back: the gap it speaks of opens only once the other jobs have committed past the
    /// transaction the export keeps, and what to do about it is said only of a transaction that has been open for a minute.
    /// </summary>
    private static async Task WaitForTheExportToHoldCleanupAsync(StudioPage studio)
    {
        ILocator holder = studio.Page.Locator(".ms-fbact-holder");

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await Assertions.Expect(holder).ToContainTextAsync("nightly-export", new LocatorAssertionsToContainTextOptions { Timeout = 5_000 });
                await Assertions.Expect(studio.Page.Locator(".ms-fbact-remedy")).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 5_000 });
                return;
            }
            catch (PlaywrightException) when (attempt < GapAttempts)
            {
                await studio.Page.Locator(".ms-fbact-refresh").ClickAsync(new LocatorClickOptions { Timeout = Timeout });
            }
        }
    }
}
