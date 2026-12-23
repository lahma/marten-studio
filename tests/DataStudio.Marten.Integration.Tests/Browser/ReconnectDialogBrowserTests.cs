using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// What a visitor sees while the circuit is down: the shell's own dialog in the theme they chose, driven by Blazor's script and answered by <c>studio.js</c>, in place of the white one Blazor
/// builds when the document has none.
/// </summary>
[Collection(BrowserSuite.Name)]
public class ReconnectDialogBrowserTests(BrowserSuiteFixture fixture)
{
    private const string Dialog = "#components-reconnect-modal";

    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    /// <summary>
    /// The circuit's connection is cut for real and given back. The system is light and the visitor chose dark, so a dialog the theme's attribute does not reach would be light.
    /// </summary>
    [BrowserFact]
    public async Task A_lost_connection_shows_the_studios_dialog_in_the_chosen_theme_until_it_is_back()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "reconnect-lost", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            CircuitConnection connection = await CircuitConnection.InterceptAsync(page);
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await studio.SetThemeAsync("dark");

            // Another dialog is open when the connection goes: the reconnect dialog is drawn over it, and Esc closes neither.
            await page.Keyboard.PressAsync("?");
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-shortcuts').matches(':modal')", null, Wait);

            await connection.CutAsync();

            // Blazor tries ten times at once and then every five seconds, and writes the seconds itself.
            ILocator waiting = page.Locator(Dialog + " p", new PageLocatorOptions { HasTextRegex = new("Trying again in [1-5] s\\.") });
            await waiting.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            (await page.EvaluateAsync<bool>("() => document.querySelector('#components-reconnect-modal').matches(':modal')")).Should().BeTrue();

            string[] drawn = await page.EvaluateAsync<string[]>(
                """
                () => {
                    const probe = document.createElement('div');
                    probe.style.cssText = 'color: var(--ms-color-text); background-color: var(--ms-color-surface)';
                    document.querySelector('.ms-main').appendChild(probe);
                    const expected = getComputedStyle(probe);
                    const panel = getComputedStyle(document.querySelector('.ms-reconnect'));
                    const result = [expected.backgroundColor, panel.backgroundColor, expected.color, panel.color, expected.fontFamily, panel.fontFamily];
                    probe.remove();
                    return result;
                }
                """);
            drawn[1].Should().Be(drawn[0], "the panel is the theme's surface");
            drawn[3].Should().Be(drawn[2], "its text is the theme's");
            drawn[5].Should().Be(drawn[4], "it is set in the studio's typeface");

            await page.Keyboard.PressAsync("Escape");
            await page.Keyboard.PressAsync("Escape");
            (await page.EvaluateAsync<int>("() => document.querySelectorAll('dialog:modal').length")).Should().Be(2, "Esc dismisses neither the dialog nor the one under it");

            connection.Restore();

            await page.WaitForFunctionAsync("() => !document.querySelector('#components-reconnect-modal').open", null, Wait);
            await page.WaitForFunctionAsync("() => document.activeElement.closest('#ms-shortcuts') !== null", null, Wait);
            await page.Keyboard.PressAsync("Escape");
            await page.WaitForFunctionAsync("() => document.querySelector('dialog[open]') === null", null, Wait);

            // The same circuit answers again, and a second loss finds the dialog where the first one left it.
            await studio.SetThemeAsync("light");
            await connection.CutAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#components-reconnect-modal').matches(':modal')", null, Wait);
            connection.Restore();
            await page.WaitForFunctionAsync("() => !document.querySelector('#components-reconnect-modal').open", null, Wait);

            // Not AssertClean: the browser and Blazor write every failed attempt to the console, which is what this scenario causes.
            studio.PageErrors.Should().BeEmpty();
        });
    }

    /// <summary>
    /// What each state shows and where focus is, and what the buttons do. Blazor gives up after some six minutes, so the states are sent here as its script sends them, and its
    /// <c>reconnect</c> and <c>resumeCircuit</c> answer as they do for a server that is away, that is back, and that no longer has the session.
    /// </summary>
    [BrowserFact]
    public async Task Each_state_offers_what_helps_and_the_buttons_need_no_circuit()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "reconnect-states", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await page.EvaluateAsync("() => { Blazor.reconnect = Blazor.resumeCircuit = async () => { throw new Error('away'); }; }");

            await SendAsync(page, new { state = "show" });
            (await DrawnAsync(page)).Should().Equal("Rejoining the server...", "focus: panel");

            await SendAsync(page, new { state = "retrying", currentAttempt = 11, secondsToNextAttempt = 5 });
            (await DrawnAsync(page))[0].Should().StartWith("The server did not answer. Trying again in");

            await SendAsync(page, new { state = "retrying", currentAttempt = 11, secondsToNextAttempt = 0 });
            (await DrawnAsync(page)).Should().Equal("Rejoining the server...", "focus: panel");

            await SendAsync(page, new { state = "paused", remote = true });
            (await DrawnAsync(page)).Should().Equal("The server paused this session.", "Resume", "focus: Resume");

            await page.Locator(Dialog + " button", new PageLocatorOptions { HasTextString = "Resume" }).ClickAsync();
            await FocusAsync(page, "Resume");
            (await DrawnAsync(page)).Should().Equal("The session could not be resumed. Try again, or reload the page.", "Reload page", "Resume", "focus: Resume");

            await SendAsync(page, new { state = "failed" });
            (await DrawnAsync(page)).Should().Equal("The server did not answer. Retry, or reload the page.", "Reload page", "Retry", "focus: Retry");

            // Still away: the attempt is shown while it runs, and the button is back, with the focus, when it fails.
            await page.EvaluateAsync("() => { Blazor.reconnect = () => new Promise((_, reject) => { window.answer = reject; }); }");
            ILocator retry = page.Locator(Dialog + " button", new PageLocatorOptions { HasTextString = "Retry" });
            await retry.ClickAsync();
            await page.WaitForFunctionAsync("() => window.answer !== undefined", null, Wait);
            (await DrawnAsync(page)).Should().Equal("Rejoining the server...", "focus: panel");
            await page.EvaluateAsync("() => window.answer(new Error('away'))");
            await FocusAsync(page, "Retry");

            // Back, with the session.
            await page.EvaluateAsync("() => { Blazor.reconnect = async () => true; }");
            await retry.ClickAsync();
            await page.WaitForFunctionAsync("() => !document.querySelector('#components-reconnect-modal').open", null, Wait);

            // Back, without it: only a new page helps, and the page is loaded again without being asked.
            await page.EvaluateAsync("() => { Blazor.reconnect = Blazor.resumeCircuit = async () => false; window.before = true; }");
            await SendAsync(page, new { state = "failed" });
            await retry.ClickAsync();
            await page.WaitForFunctionAsync("() => window.before === undefined && window.Blazor !== undefined", null, Wait);
            await studio.WaitForInteractiveAsync();

            await page.EvaluateAsync("() => { window.before = true; }");
            await SendAsync(page, new { state = "rejected" });
            await page.WaitForFunctionAsync("() => window.before === undefined && window.Blazor !== undefined", null, Wait);
            await studio.WaitForInteractiveAsync();

            studio.AssertClean("sending the reconnect dialog through its states");
        });
    }

    private static async Task SendAsync(IPage page, object detail) =>
        await page.EvaluateAsync(
            "detail => { document.getElementById('components-reconnect-modal').dispatchEvent(new CustomEvent('components-reconnect-state-changed', { detail })); }",
            detail);

    private static async Task FocusAsync(IPage page, string button) =>
        await page.WaitForFunctionAsync("text => document.activeElement.closest('#components-reconnect-modal') !== null && document.activeElement.textContent === text", button, Wait);

    /// <summary>The sentences and buttons a visitor sees in the dialog, in order, and then where the focus is.</summary>
    private static Task<string[]> DrawnAsync(IPage page) =>
        page.EvaluateAsync<string[]>(
            """
            () => {
                const text = element => element.textContent.replace(/\s+/g, ' ').trim();
                const seen = [...document.querySelectorAll('#components-reconnect-modal p, #components-reconnect-modal button')].filter(e => e.checkVisibility()).map(text);
                const active = document.activeElement;
                return [...seen, 'focus: ' + (active.classList.contains('ms-reconnect') ? 'panel' : text(active))];
            }
            """);

    /// <summary>
    /// The page's connection to its circuit, which a scenario can cut and give back while the host keeps running for every other scenario. The socket is closed in the page:
    /// Playwright's own WebSocket routing ends the whole browser connection when a socket closes with no close code, as Blazor closes its own (1.62.0, playwright-dotnet#3333).
    /// </summary>
    private sealed class CircuitConnection(IPage page)
    {
        private volatile bool cut;

        public static async Task<CircuitConnection> InterceptAsync(IPage page)
        {
            CircuitConnection connection = new(page);

            await page.AddInitScriptAsync("window.sockets = []; window.WebSocket = class extends WebSocket { constructor(...args) { super(...args); window.sockets.push(this); } };");

            // Every attempt to connect starts with this request.
            await page.RouteAsync("**/_blazor/negotiate**", route => connection.cut ? route.AbortAsync() : route.ContinueAsync());

            return connection;
        }

        public async Task CutAsync()
        {
            cut = true;
            await page.EvaluateAsync("() => { for (const socket of window.sockets.splice(0)) { socket.close(); } }");
        }

        public void Restore() => cut = false;
    }
}
