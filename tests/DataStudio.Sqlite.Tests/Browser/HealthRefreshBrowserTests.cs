using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// A press of Refresh on Health, soon after the page read its report: what the page says then is a line of its own, and nothing of the header moves. In the header's facts it
/// squeezed the time to a letter a line on a narrow window and pushed Refresh onto a second row on a wide one.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class HealthRefreshBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private static readonly int[] Widths = [390, 1440];

    [BrowserFact]
    public async Task A_press_of_Refresh_moves_nothing_of_the_header()
    {
        await AdminAsync("health-refresh", async studio =>
        {
            foreach (int width in Widths)
            {
                await studio.Page.SetViewportSizeAsync(width, 900);
                await OpenAsync(studio, "health");
                await ShowsAsync(Content(studio), "What was checked");

                // The box around Refresh, not Refresh itself: a button lifts by a pixel under the pointer, and the press puts the pointer on it.
                ILocator actions = studio.Page.Locator(".ms-health-actions");
                ILocator time = studio.Page.Locator(".ms-page-head .ms-fact .ms-fact-value").Last;
                LocatorBoundingBoxResult before = (await actions.BoundingBoxAsync())!;

                await actions.Locator("button").First.ClickAsync();
                await ShowsAsync(Content(studio), "The checks run at most once every");

                LocatorBoundingBoxResult after = (await actions.BoundingBoxAsync())!;
                new[] { after.X - before.X, after.Y - before.Y, after.Width - before.Width, after.Height - before.Height }
                    .Should().OnlyContain(x => Math.Abs(x) < 0.5f, "Refresh stays under the pointer at {0} px", width);
                (await time.EvaluateAsync<bool>("x => x.getClientRects().length === 1 && x.getBoundingClientRect().height < 2 * parseFloat(getComputedStyle(x).fontSize)"))
                    .Should().BeTrue("the time is on one line at {0} px", width);
                (await studio.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1"))
                    .Should().BeTrue("the page does not scroll sideways at {0} px", width);
            }

            studio.AssertClean("pressing Refresh on Health");
        });
    }
}
