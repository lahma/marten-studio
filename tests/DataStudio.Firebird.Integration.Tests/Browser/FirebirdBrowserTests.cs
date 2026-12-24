using Microsoft.Playwright;

namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// The shared parts of the browser scenarios: the runner, the address of a module page, and waits that are conditions on the page (Playwright's own <c>Expect</c>, which polls),
/// never a sleep. Every scenario is one test, so a failure names the page it was walking.
/// </summary>
/// <param name="fixture">The suite's Chromium and sample host.</param>
public abstract class FirebirdBrowserTests(BrowserSuiteFixture fixture)
{
    /// <summary>How long a wait on the page's content may take: generous, because a CI runner is slow.</summary>
    protected const float Timeout = StudioPage.ContentTimeout;

    internal BrowserSuiteFixture Fixture { get; } = fixture;

    internal SampleSite Host => Fixture.Host;

    internal Task RunAsync(string name, string user, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(Fixture.Browser, name, Host, user, body);

    internal Task AdminAsync(string name, Func<StudioPage, Task> body) => RunAsync(name, "admin", body);

    /// <summary>Opens a page of the Firebird module and waits for the circuit to carry it.</summary>
    internal static Task OpenAsync(StudioPage studio, string modulePath) => studio.GoAsync(studio.Host.ModuleUrl(modulePath));

    /// <summary>The studio's content column, without the rail and the header.</summary>
    internal static ILocator Content(StudioPage studio) => studio.Page.Locator(".ms-content");

    /// <summary>Waits until <paramref name="locator" /> shows <paramref name="text" />, in the page's own text (what the DOM holds, before any CSS upper-casing).</summary>
    internal static Task ShowsAsync(ILocator locator, string text) =>
        Assertions.Expect(locator).ToContainTextAsync(text, new LocatorAssertionsToContainTextOptions { Timeout = Timeout, UseInnerText = false });

    /// <summary>Waits until <paramref name="locator" /> matches exactly <paramref name="count" /> elements.</summary>
    internal static Task HasCountAsync(ILocator locator, int count) =>
        Assertions.Expect(locator).ToHaveCountAsync(count, new LocatorAssertionsToHaveCountOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> matches an element that is visible.</summary>
    internal static Task VisibleAsync(ILocator locator) =>
        Assertions.Expect(locator.First).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = Timeout });

    /// <summary>The rows of the row grid, as the kit draws them for every module.</summary>
    internal static ILocator GridRows(StudioPage studio) => studio.Page.Locator(".ms-row-grid tbody tr.ms-row-item");

    /// <summary>
    /// Goes to the tables list and follows the link of <paramref name="relation" />, so that no test writes the address of an object itself: the schema the module gives a
    /// Firebird object is the module's business.
    /// </summary>
    internal static async Task OpenRelationAsync(StudioPage studio, string relation)
    {
        await OpenAsync(studio, "database");
        await studio.Page.Locator(".ms-content a.ms-db-name").Filter(new LocatorFilterOptions { HasTextRegex = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(relation) + "$") })
            .First.ClickAsync(new LocatorClickOptions { Timeout = Timeout });
        await studio.WaitForLocationAsync("location.pathname.endsWith('/database/object')");
        await studio.WaitForInteractiveAsync();
    }

    /// <summary>Follows a tab of the object page by its label.</summary>
    internal static Task OpenTabAsync(StudioPage studio, string label) =>
        studio.Page.Locator(".ms-db-object-tabs a.ms-tab").Filter(new LocatorFilterOptions { HasText = label }).First.ClickAsync(new LocatorClickOptions { Timeout = Timeout });
}
