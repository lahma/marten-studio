using System.Text.RegularExpressions;

using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The shared parts of the browser scenarios: the runner, the address of a module page, and waits that are conditions on the page (Playwright's own <c>Expect</c>, which polls), never a
/// sleep. Every scenario is one test, so a failure names the page it was walking.
/// </summary>
/// <param name="fixture">The suite's Chromium and sample host.</param>
public abstract class FisherBrowserTests(BrowserSuiteFixture fixture)
{
    /// <summary>How long a wait on the page's content may take: generous, because a CI runner is slow.</summary>
    protected const float Timeout = StudioPage.ContentTimeout;

    /// <summary>
    /// The words a Fisher store's page must never say (a Postgres or Marten word where SQLite and Fisher are meant), as a regular expression over what the page shows a visitor. Hidden menu items
    /// are not shown, so a copy menu is asserted on its own, open.
    /// </summary>
    private static readonly Regex ForeignWords = new(@"\b(postgres\w*|marten|jsonb|uuid)\b|\bGIN\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    internal BrowserSuiteFixture Fixture { get; } = fixture;

    internal SampleSite Host => Fixture.Host;

    /// <summary>
    /// Fails when the page says a word of another module's store, in what a visitor sees: Postgres, Marten, <c>jsonb</c>, <c>GIN</c> or <c>uuid</c>. The same call ends every scenario, so that a
    /// page that is right in its own checks still cannot describe a SQLite file as something else.
    /// </summary>
    /// <param name="studio">The page.</param>
    internal static async Task AssertNoForeignWordsAsync(StudioPage studio)
    {
        string text = await studio.Page.Locator(".ms-studio").InnerTextAsync();
        MatchCollection found = ForeignWords.Matches(text);

        found.Select(x => x.Value).Distinct(StringComparer.OrdinalIgnoreCase).Should().BeEmpty(
            "a Fisher page names no Postgres, Marten, jsonb, GIN or uuid; " + studio.Page.Url + " said: " + string.Join(" | ", found.Select(x => Context(text, x))));

        static string Context(string text, Match match)
        {
            int from = Math.Max(0, match.Index - 30);
            return text.Substring(from, Math.Min(text.Length - from, 70)).Replace('\n', ' ');
        }
    }

    internal Task RunAsync(string name, string user, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(Fixture.Browser, name, Host, user, body);

    /// <summary>A scenario as <c>admin</c>, who holds every scope: it ends by asserting that nothing went wrong in the page and that it said no other store's word.</summary>
    /// <param name="name">The scenario's name, for its screenshot.</param>
    /// <param name="body">The scenario.</param>
    internal Task AdminAsync(string name, Func<StudioPage, Task> body) =>
        RunAsync(name, "admin", async studio =>
        {
            await body(studio);
            await AssertNoForeignWordsAsync(studio);
            studio.AssertClean(name);
        });

    /// <summary>Opens a page of the Fisher module and waits for the circuit to carry it.</summary>
    internal static Task OpenAsync(StudioPage studio, string modulePath) => studio.GoAsync(studio.Host.ModuleUrl(modulePath));

    /// <summary>Opens a page of the SQLite module the Fisher module brings and waits for the circuit to carry it.</summary>
    internal static Task OpenSqliteAsync(StudioPage studio, string modulePath) => studio.GoAsync(((SampleSite) studio.Host).SqliteUrl(modulePath));

    /// <summary>Waits until the page's content has no loading spinner, which is when what it came to show is on screen.</summary>
    /// <param name="studio">The page.</param>
    internal static Task SettledAsync(StudioPage studio) =>
        studio.Page.WaitForFunctionAsync("() => document.querySelector('.ms-content :is(.ms-spinner, .ms-loading)') === null", null, new PageWaitForFunctionOptions { Timeout = Timeout });

    /// <summary>The studio's content column, without the rail and the header.</summary>
    internal static ILocator Content(StudioPage studio) => studio.Page.Locator(".ms-content");

    /// <summary>Waits until <paramref name="locator" /> shows <paramref name="text" />, in the page's own text (what the DOM holds, before any CSS upper-casing).</summary>
    internal static Task ShowsAsync(ILocator locator, string text) =>
        Assertions.Expect(locator).ToContainTextAsync(text, new LocatorAssertionsToContainTextOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> shows none of <paramref name="text" />.</summary>
    internal static Task ShowsNotAsync(ILocator locator, string text) =>
        Assertions.Expect(locator).Not.ToContainTextAsync(text, new LocatorAssertionsToContainTextOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> matches exactly <paramref name="count" /> elements.</summary>
    internal static Task HasCountAsync(ILocator locator, int count) =>
        Assertions.Expect(locator).ToHaveCountAsync(count, new LocatorAssertionsToHaveCountOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> matches an element that is visible.</summary>
    internal static Task VisibleAsync(ILocator locator) =>
        Assertions.Expect(locator.First).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> matches an element that is disabled.</summary>
    internal static Task DisabledAsync(ILocator locator) =>
        Assertions.Expect(locator.First).ToBeDisabledAsync(new LocatorAssertionsToBeDisabledOptions { Timeout = Timeout });

    /// <summary>Waits until <paramref name="locator" /> matches an element that is enabled.</summary>
    internal static Task EnabledAsync(ILocator locator) =>
        Assertions.Expect(locator.First).ToBeEnabledAsync(new LocatorAssertionsToBeEnabledOptions { Timeout = Timeout });

    /// <summary>The rail's links, by their text.</summary>
    internal static async Task<IReadOnlyList<string>> RailAsync(StudioPage studio)
    {
        await VisibleAsync(studio.Page.Locator("a.ms-nav-link"));
        return [.. (await studio.Page.Locator("a.ms-nav-link").AllInnerTextsAsync()).Select(static x => x.Trim().Split('\n')[0].Trim())];
    }
}
