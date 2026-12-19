using System.Runtime.CompilerServices;

using DataStudio.Marten.Tests.Conventions;

using Microsoft.Playwright;

namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>Whether the Wolverine screenshots are retaken by this run: opt-in, because the run overwrites tracked PNGs under <c>docs/screenshots/</c>.</summary>
public static class WolverineScreenshotCapture
{
    /// <summary>The variable that turns the capture on. Set it to <c>1</c>.</summary>
    public const string EnvironmentVariable = "MARTENSTUDIO_SCREENSHOTS";

    /// <summary>Why the capture skipped.</summary>
    public const string SkipReason =
        "Retaking the Wolverine screenshots is opt-in: set " + EnvironmentVariable + "=1 with Docker running and Chromium installed (`" + BrowserAvailability.InstallCommand + "`). It overwrites the tracked PNGs "
        + "under docs/screenshots/, so an ordinary test run must not do it.";

    /// <summary>Whether the capture runs.</summary>
    public static bool IsEnabled =>
        BrowserAvailability.CanRun && string.Equals(Environment.GetEnvironmentVariable(EnvironmentVariable)?.Trim(), "1", StringComparison.Ordinal);
}

/// <summary>A fact that retakes the Wolverine screenshots, and skips with a reason otherwise.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WolverineScreenshotFactAttribute : FactAttribute
{
    /// <summary>Wires up xunit's conditional skip against <see cref="WolverineScreenshotCapture.IsEnabled" />.</summary>
    /// <param name="sourceFilePath">Supplied by the compiler; xunit uses it to locate the test.</param>
    /// <param name="sourceLineNumber">Supplied by the compiler; xunit uses it to locate the test.</param>
    public WolverineScreenshotFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = WolverineScreenshotCapture.SkipReason;
        SkipType = typeof(WolverineScreenshotCapture);
        SkipUnless = nameof(WolverineScreenshotCapture.IsEnabled);
    }
}

/// <summary>
/// Retakes the Wolverine module's screenshots (<c>docs/screenshots/wolverine-*.png</c>, shown by <c>docs/screenshots.md</c>) from the Wolverine sample in a real browser: 1440x900, the light theme chosen explicitly, each page settled and at
/// rest (no toast, no control under the pointer, no transition half way), the picture of the window and not of the whole page. Run it filtered to this class with <c>MARTENSTUDIO_SCREENSHOTS=1</c>.
/// </summary>
[Collection(WolverineBrowserSuite.Name)]
public sealed class WolverineScreenshotCaptureTests(BrowserSuiteFixture fixture)
{
    [WolverineScreenshotFact]
    public async Task Retake_the_wolverine_screenshots()
    {
        string directory = Path.Combine(RepositoryRoot.FullPath, "docs", "screenshots");
        Directory.CreateDirectory(directory);

        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-screenshots", fixture.Host, "staff", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            await studio.Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = ColorScheme.Light });

            await studio.GoAsync(fixture.Host.WolverineUrl());
            await WolverineBrowserTests.SettledAsync(studio, "message stores");
            await CaptureAsync(studio, directory, "wolverine-stores");

            await studio.GoAsync(fixture.Host.WolverineUrl("dead-letters"));
            await WolverineBrowserTests.SettledAsync(studio, "dead letters");
            await CaptureAsync(studio, directory, "wolverine-dead-letters");

            // The partner notification that timed out: a JSON body with an address in it, an exception and a masked credential header.
            await studio.GoAsync(await WolverineBrowserTests.FirstDeadLetterAddressAsync(studio, fixture.Host, "?type=DataStudio.Sample.Wolverine.Messaging.NotifyPartner"));
            await WolverineBrowserTests.SettledAsync(studio, "one dead letter");
            await CaptureAsync(studio, directory, "wolverine-dead-letter");

            await studio.GoAsync(fixture.Host.WolverineUrl("stuck"));
            await WolverineBrowserTests.SettledAsync(studio, "stuck");
            ILocator finding = studio.Page.Locator("details.ms-finding-row#stuck-IncomingNotHandled");
            await finding.Locator("> summary").ClickAsync();
            await finding.Locator("table.ms-table tbody tr").First.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
            await CaptureAsync(studio, directory, "wolverine-stuck");

            await studio.GoAsync(fixture.Host.WolverineUrl("nodes"));
            await WolverineBrowserTests.SettledAsync(studio, "nodes");
            await CaptureAsync(studio, directory, "wolverine-nodes");

            await studio.GoAsync(fixture.Host.WolverineUrl("handlers"));
            await WolverineBrowserTests.SettledAsync(studio, "handlers");
            await CaptureAsync(studio, directory, "wolverine-handlers");

            studio.AssertClean("retaking the Wolverine screenshots");
        });
    }

    private static async Task CaptureAsync(StudioPage studio, string directory, string name)
    {
        IPage page = studio.Page;

        foreach (ILocator close in await page.Locator(".ms-toast-close").AllAsync())
        {
            await close.ClickAsync();
        }

        await page.WaitForFunctionAsync("() => document.querySelectorAll('.ms-toast').length === 0", null, new PageWaitForFunctionOptions { Timeout = 15_000 });

        // Off the page: the pointer hovers nothing; no focus ring from the click that opened a finding; every animation finished.
        await page.Mouse.MoveAsync(-1, -1);
        await page.EvaluateAsync("() => (document.activeElement instanceof HTMLElement) && document.activeElement.blur()");
        await page.EvaluateAsync(
            """
            async () => {
                const finite = document.getAnimations().filter(a => a.effect?.getComputedTiming().iterations !== Infinity);
                await Promise.all(finite.map(a => a.finished.catch(() => null)));
            }
            """);

        string path = Path.Combine(directory, name + ".png");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = false });
        TestContext.Current.TestOutputHelper?.WriteLine(name + ".png -> " + path);
    }
}
