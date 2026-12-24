using Microsoft.Playwright;

namespace DataStudio.Tests.Browser;

/// <summary>
/// What every suite's collection fixture does: raise the gates, start one Chromium, start the suite's own hosts, and put everything away again. A suite's fixture says what it starts
/// (<see cref="StartAsync" />) and what it stops (<see cref="StopAsync" />).
/// </summary>
/// <remarks>
/// <b>Nothing is started when the gates are shut.</b> Without Chromium there is nothing to drive, and without the Docker a suite needs there is no server to point a host at; in both
/// cases every scenario skips, so the fixture does no work at all. On CI a missing one is a failure rather than a skip, raised here, before a scenario can quietly not happen (D19).
/// </remarks>
public abstract class BrowserFixture : IAsyncLifetime
{
    private IPlaywright? playwright;
    private IBrowser? browser;

    /// <summary>The shared browser.</summary>
    public IBrowser Browser => browser
        ?? throw new InvalidOperationException("The browser was not started. A test that needs it must be a [BrowserFact] so that it skips instead of failing when what it needs is absent.");

    /// <summary>Starts Chromium and the suite's hosts, unless a gate is shut.</summary>
    public async ValueTask InitializeAsync()
    {
        BrowserAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!BrowserAvailability.CanRun)
        {
            return;
        }

        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });

        await StartAsync();
    }

    /// <summary>Closes the browser, so that no circuit is left open, then stops the suite's hosts.</summary>
    public async ValueTask DisposeAsync()
    {
        if (browser is not null)
        {
            await browser.CloseAsync();
        }

        playwright?.Dispose();

        await StopAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Pays a freshly started host's first sign-in and first page - JIT, Razor component discovery and the first circuit - outside any scenario's timeout, so that a scenario measures
    /// the studio rather than a cold process.
    /// </summary>
    /// <param name="browser">The shared browser.</param>
    /// <param name="host">The host.</param>
    /// <param name="url">The page to open.</param>
    /// <param name="user">Who opens it.</param>
    /// <param name="then">What else is waited for on it, or <see langword="null" /> for nothing.</param>
    internal static async Task WarmUpAsync(IBrowser browser, SampleSiteBase host, string url, string user = "admin", Func<StudioPage, Task>? then = null)
    {
        await using StudioPage studio = await StudioPage.SignInAsync(browser, host, user, StudioPage.WarmUpTimeout);
        await studio.Page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = (float) StudioPage.WarmUpTimeout.TotalMilliseconds });

        if (then is not null)
        {
            await then(studio);
        }
    }

    /// <summary>Starts the suite's hosts, once the browser is there.</summary>
    protected abstract ValueTask StartAsync();

    /// <summary>Stops what <see cref="StartAsync" /> started, once the browser is closed; also run when the gates were shut.</summary>
    protected virtual ValueTask StopAsync() => ValueTask.CompletedTask;
}
