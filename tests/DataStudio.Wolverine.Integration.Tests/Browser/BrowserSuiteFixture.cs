using Microsoft.Playwright;

namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another. A scenario that replays a dead letter changes what the next one reads, and a sign-in
/// must never wait behind the rest of the suite.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WolverineBrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Wolverine browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Wolverine</c> on real Kestrel over the throwaway PostgreSQL it starts (no configuration: the zero-config <c>dotnet run</c>), with Wolverine sending its traffic.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host is warm, and has data, before the first scenario.</b> The first sign-in and studio page of a fresh host pay for JIT, component discovery and the first circuit, and the sample's traffic takes a few seconds to
/// reach every page's data: the fixture waits (on conditions, never on a delay) for a dead letter, a scheduled message and a node to be on their pages.
/// </para>
/// <para><b>Nothing is started when Chromium or Docker is missing</b>, locally; on CI a missing one is a failure raised here (D19).</para>
/// </remarks>
public sealed class BrowserSuiteFixture : IAsyncLifetime
{
    private IPlaywright? playwright;
    private IBrowser? browser;
    private WolverineSampleProcess? process;

    /// <summary>The shared browser.</summary>
    public IBrowser Browser => browser
        ?? throw new InvalidOperationException("The browser was not started. A test that needs it must be a [BrowserFact] so that it skips instead of failing when Chromium or Docker is absent.");

    /// <summary>The sample host.</summary>
    internal SampleSite Host { get; private set; } = null!;

    /// <summary>The address Wolverine gives the main message store (<c>wolverinedb://postgresql/{server}/{database}/{schema}</c>), as the Message stores page shows it to staff: a tenant-only visitor reaches the store by naming it.</summary>
    public string MainStore { get; private set; } = string.Empty;

    /// <summary>Starts Chromium and the sample, unless one of them is missing.</summary>
    public async ValueTask InitializeAsync()
    {
        BrowserAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!BrowserAvailability.CanRun)
        {
            return;
        }

        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });

        process = await WolverineSampleProcess.StartAsync(TestContext.Current.CancellationToken);
        Host = new SampleSite(process);

        // Paid here, outside any scenario's timeout: the pages whose data the scenarios measure.
        await using StudioPage studio = await StudioPage.SignInAsync(browser, Host, "staff", StudioPage.WarmUpTimeout);
        float timeout = (float) StudioPage.WarmUpTimeout.TotalMilliseconds;

        await studio.Page.GotoAsync(Host.WolverineUrl(), new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = timeout });
        ILocator store = studio.Page.Locator("[data-ms-main] table.ms-table tbody tr td[title^='wolverinedb://']").First;
        await store.WaitForAsync(new LocatorWaitForOptions { Timeout = timeout });
        MainStore = await store.GetAttributeAsync("title") ?? string.Empty;

        foreach ((string path, string row) in new[]
        {
            ("dead-letters", "[data-ms-main] table.ms-table tbody tr"),
            ("scheduled", "[data-ms-main] table.ms-table tbody tr"),
            ("nodes", "[data-ms-main] table.ms-table tbody tr"),
            // The rows of the queue that paused itself are released to no owner, which Wolverine's own read of recoverable incoming messages counts at once, at any stale time.
            ("stuck", "[data-ms-main] details.ms-finding-row"),
        })
        {
            // A page whose data is not there yet is read again: the queue pauses on its first failure, a moment after the burst.
            DateTime until = DateTime.UtcNow + StudioPage.WarmUpTimeout;

            while (true)
            {
                await studio.Page.GotoAsync(Host.WolverineUrl(path), new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = timeout });

                try
                {
                    await studio.Page.Locator(row).First.WaitForAsync(new LocatorWaitForOptions { Timeout = 10_000 });
                    break;
                }
                catch (TimeoutException) when (DateTime.UtcNow < until)
                {
                    // Not yet: ask the page again.
                }
            }
        }
    }

    /// <summary>Closes the browser and stops the host.</summary>
    public async ValueTask DisposeAsync()
    {
        if (browser is not null)
        {
            await browser.CloseAsync();
        }

        playwright?.Dispose();

        if (process is not null)
        {
            await process.DisposeAsync();
        }
    }
}

/// <summary>The runner every scenario shares: a browser context of its own, signed in, and on failure a screenshot, the page's console and network, and the sample host's log.</summary>
internal static class BrowserScenario
{
    /// <summary>Runs one scenario, leaving evidence behind when it fails.</summary>
    public static async Task RunAsync(IBrowser browser, string name, SampleSite host, string user, Func<StudioPage, Task> body)
    {
        await using StudioPage studio = await StudioPage.SignInAsync(browser, host, user, StudioPage.SignInTimeout);

        try
        {
            await body(studio);
        }
        catch
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "browser-screenshots");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, name + ".png");

            try
            {
                await studio.ScreenshotAsync(path);
                Write("Screenshot: " + path);
            }
            catch (PlaywrightException exception)
            {
                Write("No screenshot could be taken: " + exception.Message);
            }

            Write("URL:              " + studio.Page.Url);
            Write("Page errors:      " + Join(studio.PageErrors));
            Write("Console problems: " + Join(studio.ConsoleProblems));
            Write("Failed responses: " + Join(studio.FailedResponses));
            Write("Sample host log, last 60 lines:");
            Write(host.LogTail());

            throw;
        }
    }

    private static void Write(string line) => TestContext.Current.TestOutputHelper?.WriteLine(line);

    private static string Join(IReadOnlyList<string> lines) =>
        lines.Count == 0 ? "(none)" : Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", lines);
}
