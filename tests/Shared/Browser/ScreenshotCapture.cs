using System.Runtime.CompilerServices;

using DataStudio.Marten.Tests.Conventions;

using Microsoft.Playwright;

namespace DataStudio.Tests.Browser;

/// <summary>Whether the screenshot sets of <c>docs/screenshots/</c> are retaken by this run, and how a picture is taken.</summary>
/// <remarks>
/// Opt-in, and emphatically not part of an ordinary run: a capture writes tracked PNGs. A suite that rewrote checked-in binaries on every <c>dotnet test</c> would
/// put a diff in front of everybody who ran the tests and make "is this change intentional" unanswerable.
/// </remarks>
public static class ScreenshotCapture
{
    /// <summary>The variable that turns the capture on. Set it to <c>1</c>.</summary>
    public const string EnvironmentVariable = "MARTENSTUDIO_SCREENSHOTS";

    /// <summary>Why the capture skipped.</summary>
    public static string SkipReason =>
        "Retaking the screenshots is opt-in: set " + EnvironmentVariable + "=1 with Docker running "
        + "and Chromium installed (`" + BrowserAvailability.InstallCommand + "`). It overwrites the "
        + "tracked PNGs under docs/screenshots/, so an ordinary test run must not do it.";

    /// <summary>Whether the capture runs.</summary>
    public static bool IsEnabled =>
        BrowserAvailability.CanRun
        && string.Equals(
            Environment.GetEnvironmentVariable(EnvironmentVariable)?.Trim(),
            "1",
            StringComparison.Ordinal);

    /// <summary>The folder the pictures are written to, <c>docs/screenshots/</c>, created if it is not there.</summary>
    public static string Folder()
    {
        string directory = RepositoryRoot.Combine("docs", "screenshots");
        Directory.CreateDirectory(directory);

        return directory;
    }

    /// <summary>Takes <paramref name="name" />.png of the page at rest (<see cref="AtRestAsync" />).</summary>
    /// <param name="studio">The page.</param>
    /// <param name="directory">Where to write it.</param>
    /// <param name="name">The file's name, without its extension.</param>
    /// <param name="fullPage">Whether to capture past the viewport.</param>
    /// <param name="clip">The part of the page to keep, or <see langword="null" /> for all of it.</param>
    internal static async Task CaptureAsync(StudioPage studio, string directory, string name, bool fullPage = true, Clip? clip = null)
    {
        string path = Path.Combine(directory, name + ".png");

        await AtRestAsync(studio);
        await studio.ScreenshotAsync(path, fullPage, clip);

        TestContext.Current.TestOutputHelper?.WriteLine(name + ".png -> " + path);
    }

    /// <summary>
    /// The picture is of the page at rest, as a visitor who arrived and looked would see it: nothing still loading, no notification over it, no control under the pointer
    /// (a click that opened the preferences or ran a refresh leaves the pointer on that button, drawn hovered), no focus ring from a click, every rail at its top (the rail with
    /// the mark, a list of objects with its first one), and no transition half way, such as the theme's after the picker changed it.
    /// </summary>
    /// <param name="studio">The page.</param>
    internal static async Task AtRestAsync(StudioPage studio)
    {
        IPage page = studio.Page;

        foreach (ILocator close in await page.Locator(".ms-toast-close").AllAsync())
        {
            await close.ClickAsync();
        }

        await page.WaitForFunctionAsync("() => document.querySelectorAll('.ms-toast').length === 0", null, new PageWaitForFunctionOptions { Timeout = 15_000 });
        await page.WaitForFunctionAsync("() => document.querySelector('.ms-page .ms-loading-spinner') === null", null, new PageWaitForFunctionOptions { Timeout = 30_000 });

        // Off the page: the pointer hovers nothing (a point inside it always hovers something, and some of what it can hover is drawn differently).
        await page.Mouse.MoveAsync(-1, -1);

        await page.EvaluateAsync(
            """
            async () => {
                if (document.activeElement instanceof HTMLElement) { document.activeElement.blur(); }
                for (const e of document.querySelectorAll('.ms-sidebar-inner, .ms-sidebar-nav, [class*="-rail"]')) {
                    if (e.scrollTop > 0) { e.scrollTop = 0; }
                }
                const finite = document.getAnimations().filter(a => a.effect?.getComputedTiming().iterations !== Infinity);
                await Promise.all(finite.map(a => a.finished.catch(() => null)));
            }
            """);

        int hovered = await page.EvaluateAsync<int>("() => document.querySelectorAll('.ms-studio :hover').length");
        hovered.Should().Be(0, "the pointer is off the page, so the picture shows no control hovered");
    }
}

/// <summary>A fact that retakes a screenshot set, and skips with a reason otherwise.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ScreenshotFactAttribute : FactAttribute
{
    /// <summary>Wires up xunit's conditional skip against <see cref="ScreenshotCapture.IsEnabled" />.</summary>
    /// <param name="sourceFilePath">Supplied by the compiler; xunit uses it to locate the test.</param>
    /// <param name="sourceLineNumber">Supplied by the compiler; xunit uses it to locate the test.</param>
    public ScreenshotFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = ScreenshotCapture.SkipReason;
        SkipType = typeof(ScreenshotCapture);
        SkipUnless = nameof(ScreenshotCapture.IsEnabled);
    }
}
