using System.Globalization;

using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// One browser page, with everything the page said and everything the server answered recorded beside it: the Postgres browser suite's <c>StudioPage</c>, trimmed to what this suite uses.
/// </summary>
/// <remarks>
/// <para>
/// <b>Console and network cleanliness is an assertion, not an eyeball.</b> A Blazor Server page that lost its circuit or threw inside a script still <em>renders</em>: the prerendered HTML
/// is there. What it does is write to the console and leave a failed response in the network log, so every scenario asserts no console error or warning, no uncaught page error and no
/// response of 400 or more.
/// </para>
/// <para>
/// <b>Nothing is allowed.</b> No page of this sample answers 400 or more by design (a refusal is words in a 200 page), so there is no way to excuse a response or a console message.
/// </para>
/// <para>
/// <b>Every handler here is synchronous.</b> Playwright's page events are <c>EventHandler&lt;T&gt;</c>, and an <c>async</c> lambda converted to one is an <c>async void</c> with different
/// spelling, forbidden in every shape (AGENTS.md hard rule 6). They append to lists under a lock, because Playwright raises them on its own dispatch loop.
/// </para>
/// </remarks>
internal sealed class StudioPage : IAsyncDisposable
{
    /// <summary>The viewport every scenario uses.</summary>
    public const int ViewportWidth = 1440;

    /// <summary>The viewport every scenario uses.</summary>
    public const int ViewportHeight = 900;

    /// <summary>How long each sign-in step may take in a scenario: generous, because a CI runner is slow.</summary>
    internal static readonly TimeSpan SignInTimeout = TimeSpan.FromSeconds(60);

    /// <summary>How long the fixture's warm-up may take: the first request to a cold host.</summary>
    internal static readonly TimeSpan WarmUpTimeout = TimeSpan.FromSeconds(180);

    /// <summary>How long a wait on a page's content may take.</summary>
    internal const float ContentTimeout = 30_000;

    private readonly IBrowserContext context;
    private readonly List<string> consoleProblems = [];
    private readonly List<string> pageErrors = [];
    private readonly List<string> failedResponses = [];
    private readonly List<string> webSockets = [];
    private readonly Lock gate = new();

    private StudioPage(IBrowserContext context, IPage page, SampleSite host)
    {
        this.context = context;
        Page = page;
        Host = host;

        // Synchronous by construction; see the note on the type.
        page.Console += OnConsole;
        page.PageError += OnPageError;
        page.Response += OnResponse;
        page.WebSocket += OnWebSocket;
    }

    /// <summary>The Playwright page.</summary>
    public IPage Page { get; }

    /// <summary>The host it is pointed at.</summary>
    public SampleSite Host { get; }

    /// <summary>Every <c>console.error</c> and <c>console.warn</c>, in order.</summary>
    public IReadOnlyList<string> ConsoleProblems
    {
        get
        {
            lock (gate)
            {
                return [.. consoleProblems];
            }
        }
    }

    /// <summary>Every uncaught exception the page reported.</summary>
    public IReadOnlyList<string> PageErrors
    {
        get
        {
            lock (gate)
            {
                return [.. pageErrors];
            }
        }
    }

    /// <summary>Every response of 400 or more.</summary>
    public IReadOnlyList<string> FailedResponses
    {
        get
        {
            lock (gate)
            {
                return [.. failedResponses];
            }
        }
    }

    /// <summary>Every WebSocket the page opened, by URL.</summary>
    public IReadOnlyList<string> WebSockets
    {
        get
        {
            lock (gate)
            {
                return [.. webSockets];
            }
        }
    }

    /// <summary>Opens a page against <paramref name="host" />, signed in as <paramref name="user" /> (the demo's password is the user name), in a browser context of its own.</summary>
    /// <param name="browser">The shared browser.</param>
    /// <param name="host">The host to drive.</param>
    /// <param name="user">One of the demo users.</param>
    /// <param name="timeout">How long each step may take.</param>
    /// <remarks>
    /// The landing is waited for in the page, never through Playwright's navigation events (the Postgres suite's <c>StudioPage.SignInAsync</c> measured the race in the client that
    /// a navigation wait loses): a locator wait is evaluated by the driver in the page and holds once the landing page says who is signed in.
    /// </remarks>
    internal static async Task<StudioPage> SignInAsync(IBrowser browser, SampleSite host, string user, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(host);

        IBrowserContext context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = ViewportWidth, Height = ViewportHeight },
            BaseURL = host.BaseAddress.AbsoluteUri,
            ColorScheme = ColorScheme.Light,
            TimezoneId = "UTC",
            Locale = "en-GB",
        });

        IPage page = await context.NewPageAsync();
        StudioPage studio = new(context, page, host);

        float ms = (float) timeout.TotalMilliseconds;

        await Step("open /login", () => page.GotoAsync(host.Url("/login"), new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = ms }));
        await Step("fill the form", async () =>
        {
            await page.FillAsync("#username", user, new PageFillOptions { Timeout = ms });
            await page.FillAsync("#password", user, new PageFillOptions { Timeout = ms });
        });
        await Step("submit", () => page.ClickAsync("form[action='/login'] button[type=submit]", new PageClickOptions { Timeout = ms }));

        ILocator signedIn = page.Locator("p", new PageLocatorOptions { HasTextString = "Signed in as" });
        await Step("land on /", () => signedIn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = ms }));

        string said = await signedIn.InnerTextAsync(new LocatorInnerTextOptions { Timeout = ms });

        if (!said.StartsWith("Signed in as " + user + " ", StringComparison.Ordinal) || !string.Equals(page.Url, host.Url("/"), StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Signing in as '{user}' at {host.BaseAddress} landed on {page.Url}, which says \"{said}\".");
        }

        return studio;

        async Task Step(string name, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (TimeoutException exception)
            {
                throw new TimeoutException(
                    $"Signing in as '{user}' at {host.BaseAddress} timed out at step '{name}' after {timeout.TotalSeconds:0} s. The page is at {page.Url}. The sample host's log, last 30 lines:{Environment.NewLine}{host.LogTail(30)}",
                    exception);
            }
        }
    }

    /// <summary>Navigates to <paramref name="url" /> and waits until the Blazor circuit has attached and the studio has asked for navigation interception.</summary>
    /// <param name="url">An absolute URL.</param>
    /// <param name="scoped">Whether the page is one of a module's, which the studio writes its scope into the address of; the shell's own pages (Activity) carry no scope.</param>
    public async Task GoAsync(string url, bool scoped = true)
    {
        await Page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForCircuitAsync();

        if (scoped)
        {
            await WaitForScopeInUrlAsync();
        }

        await WaitForInteractiveAsync();
        await FontsReadyAsync();
    }

    /// <summary>
    /// Waits until every face the studio's stylesheet declares (D56) is loaded: a measurement of a page's layout (a budget in pixels, a column's edge)
    /// is taken in the studio's own typeface, never in the system fallback the browser draws until the faces arrive. It loads the declared faces itself
    /// rather than waiting for the ones the first render happened to use, so a face first used by a later page is loaded too. A wait on a condition, not a delay.
    /// </summary>
    public Task FontsReadyAsync() =>
        Page.WaitForFunctionAsync(
            "() => { if (!window.__msFontsReady) { window.__msFontsReady = Promise.all([...document.fonts].map(f => f.load().catch(() => { throw new Error('the font ' + f.family + ' ' + f.weight + ' ' + f.style + ' did not load'); }))).then(() => document.fonts.ready).then(() => true); } return window.__msFontsReady; }",
            null,
            new PageWaitForFunctionOptions { Timeout = 30_000 });

    /// <summary>
    /// Waits until the shell's <c>data-ms-interactive</c> marker is in the page: a click now is rendered by the circuit, which is the one signal that does not depend on whether the
    /// address needed a rewrite.
    /// </summary>
    public Task WaitForInteractiveAsync() =>
        Page.WaitForFunctionAsync("() => document.querySelector('.ms-studio[data-ms-interactive]') !== null", null, new PageWaitForFunctionOptions { Timeout = ContentTimeout });

    /// <summary>Waits for a condition on <c>window.location</c> (<paramref name="predicate" /> is a JavaScript expression over <c>location</c>): the way to wait for an address the circuit wrote.</summary>
    /// <param name="predicate">For example <c>location.search.includes('page=2')</c>.</param>
    public Task WaitForLocationAsync(string predicate) =>
        Page.WaitForFunctionAsync("() => " + predicate, null, new PageWaitForFunctionOptions { Timeout = ContentTimeout });

    /// <summary>
    /// Waits until the studio has written its active scope into the query string: its own proof that the circuit attached (<c>StudioLayout</c> does it in its first interactive render,
    /// and during prerendering a <c>NavigateTo</c> would be a redirect).
    /// </summary>
    public Task WaitForScopeInUrlAsync() =>
        Page.WaitForFunctionAsync("() => window.location.search.includes('store=')", null, new PageWaitForFunctionOptions { Timeout = ContentTimeout });

    /// <summary>
    /// Waits until the page is interactive, not merely prerendered: <c>window.Blazor</c> is defined and the circuit's WebSocket, <c>{studio path}/_blazor</c>, is open.
    /// </summary>
    public async Task WaitForCircuitAsync()
    {
        await Page.WaitForFunctionAsync("() => window.Blazor !== undefined", null, new PageWaitForFunctionOptions { Timeout = ContentTimeout });

        string marker = SampleSite.StudioPath + "/_blazor";

        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));

        while (!WebSockets.Any(x => x.Contains(marker, StringComparison.Ordinal)))
        {
            timeout.Token.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);
        }
    }

    /// <summary>Writes a screenshot of the whole page to <paramref name="path" />.</summary>
    /// <param name="path">Where to write it.</param>
    public async Task ScreenshotAsync(string path)
    {
        await Page.EvaluateAsync("() => (document.activeElement instanceof HTMLElement) && document.activeElement.blur()");
        await Page.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = true });
    }

    /// <summary>
    /// Fails the scenario if the page complained or the server refused anything: no uncaught exception, no console error or warning, no response of 400 or more (so none of 500 or more).
    /// </summary>
    /// <param name="because">What the scenario was doing, for the failure message.</param>
    public void AssertClean(string because)
    {
        PageErrors.Should().BeEmpty("an uncaught exception in the page means the circuit is broken or a script threw, while " + because + "; the page reported: " + string.Join(" | ", PageErrors));

        ConsoleProblems.Should().BeEmpty(
            "a studio page must produce no console error and no console warning while " + because + "; the page said: " + string.Join(" | ", ConsoleProblems));

        FailedResponses.Should().BeEmpty(
            "no request a studio page makes may answer 400 or more while " + because + "; these did: " + string.Join(" | ", FailedResponses));
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Page.Console -= OnConsole;
        Page.PageError -= OnPageError;
        Page.Response -= OnResponse;
        Page.WebSocket -= OnWebSocket;

        await context.CloseAsync();
    }

    private void OnConsole(object? sender, IConsoleMessage message)
    {
        if (message.Type is not ("error" or "warning"))
        {
            return;
        }

        lock (gate)
        {
            consoleProblems.Add(message.Type + ": " + message.Text + " @ " + message.Location);
        }
    }

    private void OnPageError(object? sender, string error)
    {
        lock (gate)
        {
            pageErrors.Add(error);
        }
    }

    private void OnResponse(object? sender, IResponse response)
    {
        if (response.Status < 400)
        {
            return;
        }

        lock (gate)
        {
            failedResponses.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1}", response.Status, response.Url));
        }
    }

    private void OnWebSocket(object? sender, IWebSocket socket)
    {
        lock (gate)
        {
            webSockets.Add(socket.Url);
        }
    }
}
