using Microsoft.Playwright;

namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>
/// Retakes the Wolverine module's screenshots (<c>docs/screenshots/wolverine-*.png</c>, shown by <c>docs/screenshots.md</c>) from the Wolverine sample in a real browser: 1440x900, the light theme chosen explicitly, each page settled and at
/// rest (no toast, no control under the pointer, no transition half way), the picture of the window and not of the whole page. Run it filtered to this class with <c>MARTENSTUDIO_SCREENSHOTS=1</c>.
/// </summary>
[Collection(WolverineBrowserSuite.Name)]
public sealed class WolverineScreenshotCaptureTests(BrowserSuiteFixture fixture)
{
    [ScreenshotFact]
    public async Task Retake_the_wolverine_screenshots()
    {
        string directory = ScreenshotCapture.Folder();

        // The operator, whom the sample's write policy lets replay and discard: a dead letter's page shows its actions as the reader who has them sees them.
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-screenshots", fixture.Host, "operator", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            await studio.Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = ColorScheme.Light });

            await studio.GoAsync(fixture.Host.WolverineUrl());
            await WolverineBrowserTests.SettledAsync(studio, "message stores");
            await ScreenshotCapture.CaptureAsync(studio, directory, "wolverine-stores", fullPage: false);

            await studio.GoAsync(fixture.Host.WolverineUrl("dead-letters"));
            await WolverineBrowserTests.SettledAsync(studio, "dead letters");
            await ScreenshotCapture.CaptureAsync(studio, directory, "wolverine-dead-letters", fullPage: false);

            // The partner notification that timed out: a JSON body with an address in it, an exception and a masked credential header.
            await studio.GoAsync(await WolverineBrowserTests.FirstDeadLetterAddressAsync(studio, fixture.Host, "?type=DataStudio.Sample.Wolverine.Messaging.NotifyPartner"));
            await WolverineBrowserTests.SettledAsync(studio, "one dead letter");
            await ScreenshotCapture.CaptureAsync(studio, directory, "wolverine-dead-letter", fullPage: false);

            await studio.GoAsync(fixture.Host.WolverineUrl("stuck"));
            await WolverineBrowserTests.SettledAsync(studio, "stuck");
            ILocator finding = studio.Page.Locator("details.ms-finding-row#stuck-IncomingNotHandled");
            await finding.Locator("> summary").ClickAsync();
            await finding.Locator("table.ms-table tbody tr").First.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
            await ScreenshotCapture.CaptureAsync(studio, directory, "wolverine-stuck", fullPage: false);

            await studio.GoAsync(fixture.Host.WolverineUrl("handlers"));
            await WolverineBrowserTests.SettledAsync(studio, "handlers");
            await ScreenshotCapture.CaptureAsync(studio, directory, "wolverine-handlers", fullPage: false);

            studio.AssertClean("retaking the Wolverine screenshots");
        });
    }
}
