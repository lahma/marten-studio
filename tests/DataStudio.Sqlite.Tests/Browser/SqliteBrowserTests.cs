using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The shared parts of the browser scenarios: the runner, the address of a module page, and waits that are conditions on the page (Playwright's own <c>Expect</c>, which polls), never a
/// sleep. Every scenario is one test, so a failure names the page it was walking.
/// </summary>
/// <param name="fixture">The suite's Chromium and sample host.</param>
public abstract class SqliteBrowserTests(BrowserSuiteFixture fixture)
{
    /// <summary>How long a wait on the page's content may take: generous, because a CI runner is slow.</summary>
    protected const float Timeout = StudioPage.ContentTimeout;

    internal BrowserSuiteFixture Fixture { get; } = fixture;

    internal SampleSite Host => Fixture.Host;

    internal Task RunAsync(string name, string user, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(Fixture.Browser, name, Host, user, body);

    internal Task AdminAsync(string name, Func<StudioPage, Task> body) => RunAsync(name, "admin", body);

    /// <summary>Opens a page of the SQLite module and waits for the circuit to carry it.</summary>
    internal static Task OpenAsync(StudioPage studio, string modulePath) => studio.GoAsync(studio.Host.ModuleUrl(modulePath));

    internal static Task OpenObjectAsync(StudioPage studio, string name, string tab) =>
        OpenAsync(studio, "database/object?schema=main&name=" + name + "&tab=" + tab);

    /// <summary>The studio's content column, without the rail and the header.</summary>
    internal static ILocator Content(StudioPage studio) => studio.Page.Locator(".ms-content");

    /// <summary>Waits until <paramref name="locator" /> shows <paramref name="text" />, in the page's own text (what the DOM holds, before any CSS upper-casing).</summary>
    internal static Task ShowsAsync(ILocator locator, string text) =>
        Assertions.Expect(locator).ToContainTextAsync(text, new LocatorAssertionsToContainTextOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> matches exactly <paramref name="count" /> elements.</summary>
    internal static Task HasCountAsync(ILocator locator, int count) =>
        Assertions.Expect(locator).ToHaveCountAsync(count, new LocatorAssertionsToHaveCountOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> matches an element that is visible.</summary>
    internal static Task VisibleAsync(ILocator locator) =>
        Assertions.Expect(locator.First).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = Timeout });

    /// <summary>The rows of the row grid, as the kit draws them for every module.</summary>
    internal static ILocator GridRows(StudioPage studio) => studio.Page.Locator(".ms-row-grid tbody tr.ms-row-item");

    /// <summary>The cell of a grid row that holds its first column (the cell before it is the expander).</summary>
    internal static ILocator FirstColumn(ILocator row) => row.Locator("td").Nth(1);
}
