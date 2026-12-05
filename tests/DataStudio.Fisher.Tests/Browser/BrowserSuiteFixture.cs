using DataStudio.Fisher.Tests.Sample;

using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another. Kept out of the parallel run for the reason
/// <see cref="FisherSampleHostSerial" /> is: the sample is started and stopped with console calls that are process-wide, and a sign-in must never wait behind the rest of the suite.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FisherBrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Fisher browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Fisher</c> on real Kestrel over the throwaway folder it makes (no Docker, no configuration: the zero-config <c>dotnet run</c>), with its
/// daemon running in Solo mode.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host is warm before the first scenario.</b> The first sign-in and studio page of a fresh host pay for JIT, component discovery and the first circuit, and the async daemon needs
/// a moment to read the demo events and park the poison one as a dead letter: the fixture waits for the first and the scenario that needs the second waits for it on a condition.
/// </para>
/// <para>
/// <b>Nothing is started when Chromium is missing</b>, locally; on CI a missing Chromium is a failure raised here (D19).
/// </para>
/// </remarks>
public sealed class BrowserSuiteFixture : IAsyncLifetime
{
    private IPlaywright? playwright;
    private IBrowser? browser;
    private FisherSampleProcess? process;

    /// <summary>The shared browser.</summary>
    public IBrowser Browser => browser
        ?? throw new InvalidOperationException("The browser was not started. A test that needs it must be a [BrowserFact] so that it skips instead of failing when Chromium is absent.");

    /// <summary>The sample host.</summary>
    internal SampleSite Host { get; private set; } = null!;

    /// <summary>Starts Chromium and the sample, unless Chromium is missing.</summary>
    public async ValueTask InitializeAsync()
    {
        BrowserAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!BrowserAvailability.CanRun)
        {
            return;
        }

        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });

        process = await FisherSampleProcess.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
        Host = new SampleSite(process);

        // Paid here, outside any scenario's timeout.
        await using StudioPage studio = await StudioPage.SignInAsync(browser, Host, "admin", StudioPage.WarmUpTimeout);
        await studio.Page.GotoAsync(
            Host.ModuleUrl(),
            new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = (float) StudioPage.WarmUpTimeout.TotalMilliseconds });
        await studio.Page.Locator(".ms-content").Filter(new LocatorFilterOptions { HasText = "Overview" })
            .WaitForAsync(new LocatorWaitForOptions { Timeout = (float) StudioPage.WarmUpTimeout.TotalMilliseconds });
    }

    /// <summary>Closes the browser and stops the host the way a person does, so that it removes its folder.</summary>
    public async ValueTask DisposeAsync()
    {
        if (browser is not null)
        {
            await browser.CloseAsync();
        }

        playwright?.Dispose();

        if (process is not null)
        {
            try
            {
                await process.StopAsync();
            }
            finally
            {
                await process.DisposeAsync();
            }
        }
    }
}

/// <summary>
/// The runner every scenario shares: a browser context of its own, signed in, and on failure a screenshot, the page's console and network, and the sample host's log.
/// </summary>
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
