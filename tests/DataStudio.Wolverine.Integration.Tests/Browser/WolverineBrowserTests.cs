using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using DataStudio.Wolverine.Services;

using Microsoft.Playwright;

namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>
/// The Wolverine module's seven pages in a real browser, on the Wolverine sample (WM-10), so that the final UI walk confirms rather than finds: at 1440x900 as <c>staff</c>, each page settles with exactly one visible main content that
/// starts within 300 px of the top (D55), draws no element in a browser default font once the studio's faces are loaded (D56), says nothing to the console, does not scroll the page sideways (D25), and has the Wolverine section on the rail beside
/// the Marten one; as the tenant user the shared store's pages say that the whole store is needed; as the operator one dead letter is replayed through the UI. A failure names the page, the element and the measurement.
/// </summary>
[Collection(WolverineBrowserSuite.Name)]
public sealed class WolverineBrowserTests(BrowserSuiteFixture fixture)
{
    /// <summary>D55's budget: the page's main content starts within this many pixels of the top of the window at 1440x900.</summary>
    private const double MainBudget = 300;

    /// <summary>A measurement within this many pixels of the budget is reported.</summary>
    private const double NearBudget = 20;

    /// <summary>The secret the sample puts in the address of its webhook queue (<c>local://webhooks?code=abc123</c>): no page may ever draw it.</summary>
    private const string Secret = "abc123";

    /// <summary>The tenant the <c>acme</c> user may read.</summary>
    private const string DataStudioTenant = "acme";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>Waits for both families the studio ships to be in use, so what a test measures is the face and not the fallback.</summary>
    private const string PlexLoadedScript =
        "() => document.fonts.status === 'loaded' && document.fonts.check('16px \"IBM Plex Sans\"') && document.fonts.check('16px \"IBM Plex Mono\"')";

    /// <summary>The page's visible main contents, and what a layout rule would measure.</summary>
    private const string MeasureScript =
        """
        () => {
            const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
            return {
                visibleMains: mains.length,
                mainTop: mains.length > 0 ? mains[0].getBoundingClientRect().top : -1,
                sideways: document.documentElement.scrollWidth > document.documentElement.clientWidth,
                sections: [...document.querySelectorAll('.ms-sidebar-section')].filter(e => e.checkVisibility()).map(e => e.textContent.trim()),
                railPaths: [...document.querySelectorAll('.ms-sidebar a[href]')].filter(e => e.checkVisibility()).map(e => new URL(e.href).pathname),
            };
        }
        """;

    /// <summary>
    /// The main content's top, and the rows of every standing notice above it that the page can draw: a notice that stays (the "every tenant" line) and a write's outcome sentence. A notice's rows are the distance from its top to the
    /// top of the element after it, which holds its own height and the gap that follows (D55 lets a notice that stays push the main content down by its own rows, so the budget is judged with them taken out). The selection bar is not
    /// one: it is a control the visitor summons and the quiet page has none, so its state is reported and not asserted.
    /// </summary>
    private const string StandingLinesScript =
        """
        () => {
            const main = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility())[0];
            const page = main.parentElement;
            const lines = [...page.querySelectorAll(':scope > .ms-line-disclosure, :scope > [role=status][aria-label]')].filter(e => e.checkVisibility() && e.nextElementSibling !== null);
            return {
                mainTop: main.getBoundingClientRect().top,
                standing: lines.reduce((sum, e) => sum + (e.nextElementSibling.getBoundingClientRect().top - e.getBoundingClientRect().top), 0),
                lines: lines.map(e => (e.getAttribute('aria-label') || e.className || e.tagName).toString()),
            };
        }
        """;

    /// <summary>Every visible element that draws text, and every form control and code element, with a first family that is not one of the studio's two.</summary>
    private const string FontOffendersScript =
        """
        () => {
            const allowed = new Set(['IBM Plex Sans', 'IBM Plex Mono']);
            const always = new Set(['BUTTON', 'INPUT', 'SELECT', 'TEXTAREA', 'CODE', 'KBD', 'SAMP', 'PRE']);
            const skip = new Set(['SCRIPT', 'STYLE', 'OPTION', 'HEAD', 'TITLE', 'NOSCRIPT']);
            const out = new Map();
            for (const e of document.body.querySelectorAll('*')) {
                if (skip.has(e.tagName) || !e.checkVisibility()) continue;
                const ownText = [...e.childNodes].some(n => n.nodeType === 3 && n.textContent.trim().length > 0);
                if (!ownText && !always.has(e.tagName)) continue;
                const first = getComputedStyle(e).fontFamily.split(',')[0].trim().replace(/^["']|["']$/g, '');
                if (!allowed.has(first)) {
                    const key = e.tagName.toLowerCase() + (typeof e.className === 'string' && e.className ? '.' + e.className.trim().split(/\s+/).join('.') : '') + ' [' + first + ']';
                    out.set(key, (out.get(key) || 0) + 1);
                }
            }
            return [...out].map(([k, n]) => k + ' x' + n);
        }
        """;

    /// <summary>The height of the page's header.</summary>
    private const string HeaderHeightScript = "() => { const h = document.querySelector('header.ms-header'); return h === null ? -1 : h.getBoundingClientRect().height; }";

    /// <summary>Every visible scroll region of a table that holds more than it shows: a table that is cut at 1440 px.</summary>
    private const string CutTablesScript =
        """
        () => [...document.querySelectorAll('.ms-table-scroll')].filter(e => e.checkVisibility() && e.scrollWidth > e.clientWidth + 1)
            .map(e => (e.getAttribute('aria-label') || 'a table') + ': holds ' + e.scrollWidth + ' px, shows ' + e.clientWidth + ' px')
        """;

    /// <summary>Every visible body row of a data table that is taller than the table's row height allows with a chip or a link in it: a cell that wraps.</summary>
    private const string TallRowsScript =
        """
        () => [...document.querySelectorAll('table.ms-table tbody tr')].filter(e => e.checkVisibility() && e.closest('.ms-doc-meta') === null && ![...e.cells].some(c => c.colSpan > 1) && e.getBoundingClientRect().height > 40)
            .map(e => Math.round(e.getBoundingClientRect().height) + ' px: ' + e.innerText.replace(/\s+/g, ' ').slice(0, 80))
        """;

    /// <summary>Every visible sentence, label or chip that is drawn in the code font: only identifiers, addresses, type names, versions and numbers are.</summary>
    private const string CodeFontWordsScript =
        """
        () => {
            const words = '.ms-chip, .ms-finding-summary, .ms-finding-trailing, .ms-finding-severity, .ms-fact-label, .ms-line-disclosure-notice, .ms-empty-description, .ms-muted, .ms-page > h1, .ms-section > h2, .ms-page-identity, th';
            return [...document.querySelectorAll(words)].filter(e => e.checkVisibility() && getComputedStyle(e).fontFamily.split(',')[0].includes('Mono'))
                .map(e => e.tagName.toLowerCase() + '.' + String(e.className).trim().split(/\s+/).join('.') + ': ' + e.innerText.replace(/\s+/g, ' ').slice(0, 60));
        }
        """;

    /// <summary>
    /// The queue filtered to <c>NotifyPartner</c>. The sample sends one, and its handler fails: the dead letter carries an <c>exception-stack</c> header and a credential. Every scenario that only reads the "One dead letter" page opens
    /// it, so that the page is the same on every run, and none replays it: a replayed dead letter is off the list until its handler has failed again, and a list that is opened meanwhile never loads again by itself.
    /// </summary>
    internal const string FailedHandlerFilter = "?type=DataStudio.Sample.Wolverine.Messaging.NotifyPartner";

    /// <summary>The orders whose card was declined, of which the sample has several: the ones the scenario that replays from the list takes, and no other scenario opens.</summary>
    internal const string ReplayedFromListFilter = "?exception=DataStudio.Sample.Wolverine.Messaging.PaymentDeclinedException";

    /// <summary>The orders with no stock, of which the sample has several: the ones the scenario that replays from the "One dead letter" page takes, and no other scenario opens.</summary>
    internal const string ReplayedFromPageFilter = "?exception=DataStudio.Sample.Wolverine.Messaging.StockUnavailableException";

    private static readonly (string Name, string Path)[] Pages =
    [
        ("Message stores", ""),
        ("Dead letter queue", "dead-letters"),
        ("One dead letter", "dead-letter"),
        ("Stuck messages", "stuck"),
        ("Scheduled messages", "scheduled"),
        ("Message handlers", "handlers"),
    ];

    internal static async Task SettledAsync(StudioPage studio, string what)
    {
        // Exactly one visible main content: the loading line carries none (D55), so this is also "the read finished".
        await studio.Page.WaitForFunctionAsync(
            "() => [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()).length === 1",
            null,
            new PageWaitForFunctionOptions { Timeout = (float) Patience.TotalMilliseconds });
        await studio.Page.WaitForFunctionAsync(PlexLoadedScript, null, new PageWaitForFunctionOptions { Timeout = StudioPage.ContentTimeout });
        _ = what;
    }

    /// <summary>The address of the first dead letter of the list under one of the filters above, which the "one dead letter" page is opened at.</summary>
    internal static async Task<string> FirstDeadLetterAddressAsync(StudioPage studio, SampleSite host, string filter)
    {
        await studio.GoAsync(host.WolverineUrl("dead-letters" + filter));
        ILocator link = studio.Page.Locator("[data-ms-main] table.ms-table tbody tr td a[href*='dead-letters/message?']").First;
        await link.WaitForAsync(new LocatorWaitForOptions { Timeout = (float) Patience.TotalMilliseconds });

        // The property, not the attribute: the studio's links are relative to its base address.
        return await link.EvaluateAsync<string>("e => e.href");
    }

    [BrowserFact]
    public async Task Every_page_as_staff_has_one_main_within_the_budget_the_studios_fonts_no_console_error_no_sideways_scroll_and_both_modules_on_the_rail()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-pages", fixture.Host, "staff", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);

            List<string> problems = [];
            List<string> measurements = [];

            foreach ((string name, string path) in Pages)
            {
                string address = path == "dead-letter" ? await FirstDeadLetterAddressAsync(studio, fixture.Host, FailedHandlerFilter) : fixture.Host.WolverineUrl(path);
                await studio.GoAsync(address);
                await SettledAsync(studio, name);

                JsonElement m = await studio.Page.EvaluateAsync<JsonElement>(MeasureScript);
                double top = m.GetProperty("mainTop").GetDouble();
                measurements.Add(string.Format(CultureInfo.InvariantCulture, "{0} ({1}, {2}x{3}): main content top {4:0.#} px of {5:0} px", name, path.Length == 0 ? "/" : path, StudioPage.ViewportWidth, StudioPage.ViewportHeight, top, MainBudget));

                // D55: one visible main content, starting within the budget.
                if (m.GetProperty("visibleMains").GetInt32() != 1)
                {
                    problems.Add($"{name}: {m.GetProperty("visibleMains").GetInt32()} visible [data-ms-main] elements, expected exactly one");
                }

                if (top is < 0 or > MainBudget)
                {
                    problems.Add($"{name}: the main content starts {top:0.#} px from the top, over the {MainBudget:0} px budget (D55)");
                }

                // D25: the page never scrolls sideways.
                if (m.GetProperty("sideways").GetBoolean())
                {
                    problems.Add($"{name}: the page scrolls sideways (document scrollWidth over clientWidth, D25)");
                }

                // The rail: the Wolverine section beside the Marten module's entries (the Marten module's sections are its own: Data, Events, Operations).
                string[] sections = [.. m.GetProperty("sections").EnumerateArray().Select(static x => x.GetString() ?? string.Empty)];
                string[] railPaths = [.. m.GetProperty("railPaths").EnumerateArray().Select(static x => x.GetString() ?? string.Empty)];

                if (!sections.Contains("Wolverine") || !railPaths.Any(static x => x.StartsWith("/studio/marten", StringComparison.Ordinal)) || !railPaths.Any(static x => x.StartsWith("/studio/wolverine", StringComparison.Ordinal)))
                {
                    problems.Add($"{name}: the rail shows the sections [{string.Join(", ", sections)}] and {railPaths.Length} entries, expected the Wolverine section beside the Marten module's entries");
                }

                // The sample's queue that pauses itself leaves incoming rows no node handles: Wolverine's own recoverable-incoming read counts them, and the page shows the finding.
                if (path == "stuck")
                {
                    int findings = await studio.Page.Locator("[data-ms-main] details.ms-finding-row#stuck-IncomingNotHandled").CountAsync();

                    if (findings != 1)
                    {
                        problems.Add($"{name}: shows {findings} 'Incoming messages no node is handling' findings, expected one (the SyncInventory messages of the queue that paused itself)");
                    }
                }

                // The sample has two message stores (the main Marten store and the billing store): the Message stores page lists both.
                if (path.Length == 0)
                {
                    int stores = await studio.Page.Locator("[data-ms-main] table.ms-table tbody tr").CountAsync();

                    if (stores != 2)
                    {
                        problems.Add($"{name}: lists {stores} message stores, expected the main store and the billing store");
                    }
                }

                // D56: no element in a browser default font.
                foreach (string offender in await studio.Page.EvaluateAsync<string[]>(FontOffendersScript))
                {
                    problems.Add($"{name}: draws in a browser default font (D56): {offender}");
                }

                // An address that carries a secret is never drawn with it.
                string html = await studio.Page.ContentAsync();

                if (html.Contains(Secret, StringComparison.Ordinal))
                {
                    problems.Add($"{name}: the markup holds the secret of the webhook queue's address");
                }
            }

            string directory = Path.Combine(AppContext.BaseDirectory, "browser-measurements");
            Directory.CreateDirectory(directory);
            await File.AppendAllLinesAsync(Path.Combine(directory, "wolverine-page-anatomy.txt"), measurements, TestContext.Current.CancellationToken);

            foreach (string line in measurements)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(line);
            }

            problems.Should().BeEmpty("every page holds D55, D56 and D25: {0}", string.Join("; ", problems));
            studio.AssertClean("walking the seven pages");
        });
    }

    /// <summary>
    /// The pages that can carry standing notices are measured with every one of them present at once, as D55 measures a page: the main content's top minus the rows of the notices that stay is within 300 px. The raw top is reported too.
    /// The Scheduled messages page draws one (the "every tenant" notice, which this sample's shared store always has); the Dead letter queue draws that notice and a write's outcome sentence. With a row selected the Dead letter queue
    /// also draws its selection bar, which the visitor summons: that top is written to the output and not asserted.
    /// </summary>
    [BrowserFact]
    public async Task The_dead_letter_queue_and_scheduled_messages_start_within_the_budget_with_every_standing_line_present()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-standing-lines", fixture.Host, "operator", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            List<string> measurements = [];

            // A measurement of the quiet page would pass the budget too: what it measured is asserted to have been there (the tenant in the address is what makes the notice stand).
            List<string> missing = [];

            async Task<double> MeasureAsync(string name, params string[] expected)
            {
                JsonElement m = await studio.Page.EvaluateAsync<JsonElement>(StandingLinesScript);
                double top = m.GetProperty("mainTop").GetDouble();
                double standing = m.GetProperty("standing").GetDouble();
                string lines = string.Join(", ", m.GetProperty("lines").EnumerateArray().Select(static x => x.GetString()));

                foreach (string line in expected.Where(x => !lines.Contains(x, StringComparison.Ordinal)))
                {
                    missing.Add($"{name}: the standing line '{line}' was not on the page (the lines were: {lines})");
                }

                measurements.Add(string.Format(CultureInfo.InvariantCulture, "{0}: main content top {1:0.#} px with the standing lines present ({2}), the rows of those lines {3:0.#} px, so {4:0.#} px of {5:0} px", name, top, lines, standing, top - standing, MainBudget));

                return top - standing;
            }

            // Scheduled messages: the notice that stays is on the page. It stands only while a tenant is chosen (D55 rule 4: it changes how to read the list only then), so the address chooses one.
            await studio.GoAsync(fixture.Host.WolverineUrl("scheduled") + "?mtenant=" + DataStudioTenant);
            await SettledAsync(studio, "scheduled");
            double scheduled = await MeasureAsync("Scheduled messages (notice)", "ms-line-disclosure-notice");

            // The Dead letter queue: the notice, then a write's outcome sentence (one row selected and replayed), then, reported only, the selection bar with another row selected.
            await studio.GoAsync(fixture.Host.WolverineUrl("dead-letters" + ReplayedFromListFilter) + "&mtenant=" + DataStudioTenant);
            await SettledAsync(studio, "dead letters");
            ILocator boxes = studio.Page.Locator("[data-ms-main] table.ms-table tbody tr input[type=checkbox]");
            await boxes.First.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
            double notice = await MeasureAsync("Dead letter queue (notice)", "ms-wdl-shared");

            await boxes.First.CheckAsync();
            await studio.Page.Locator("[role=group] button", new PageLocatorOptions { HasTextString = "Replay selected" }).First.ClickAsync();
            ILocator dialog = studio.Page.GetByRole(AriaRole.Dialog);
            await dialog.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });
            await dialog.Locator("button.ms-btn-primary").ClickAsync();
            await studio.Page.Locator("[role=status][aria-label='" + WolverineText.OutcomeLabel + "']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });
            await SettledAsync(studio, "dead letters after a write");
            double outcome = await MeasureAsync("Dead letter queue (notice, outcome)", "ms-wdl-shared", WolverineText.OutcomeLabel);

            await studio.Page.Locator("[data-ms-main] table.ms-table tbody tr input[type=checkbox]").Nth(1).CheckAsync();
            await studio.Page.Locator("[role=group][aria-label='" + WolverineText.SelectionBarLabel + "']").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });
            _ = await MeasureAsync("Dead letter queue (notice, outcome, selection bar; reported, not asserted)");

            string directory = Path.Combine(AppContext.BaseDirectory, "browser-measurements");
            Directory.CreateDirectory(directory);
            await File.AppendAllLinesAsync(Path.Combine(directory, "wolverine-standing-lines.txt"), measurements, TestContext.Current.CancellationToken);

            foreach (string line in measurements)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(line);
            }

            missing.Should().BeEmpty("every standing line the measurement names was on the page");

            foreach ((string name, double top) in new[] { ("Scheduled messages", scheduled), ("Dead letter queue, notice", notice), ("Dead letter queue, notice and outcome", outcome) })
            {
                top.Should().BeLessThanOrEqualTo(MainBudget, $"{name}: the main content starts within the budget once the rows of the notices that stay are taken out (D55); measurements: {string.Join(" | ", measurements)}");
            }

            studio.AssertClean("measuring the standing lines");
        });
    }

    /// <summary>
    /// WM-14: the header is one row, as tall as the Marten pages' in the same host; no sentence, label or chip is in the code font; a row of a list or an opened finding is at the table's row height (an id, an address and an exception
    /// are one line each); and no table is cut at 1440 px.
    /// </summary>
    [BrowserFact]
    public async Task The_header_is_one_row_as_tall_as_the_martens_and_no_row_wraps_no_table_is_cut_and_no_sentence_is_in_the_code_font()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-ux", fixture.Host, "staff", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            List<string> problems = [];
            List<string> measurements = [];

            await studio.GoAsync(fixture.Host.StudioUrl("marten"));
            await studio.Page.WaitForFunctionAsync("() => document.querySelector('header.ms-header .ms-scope-selector') !== null", null, new PageWaitForFunctionOptions { Timeout = StudioPage.ContentTimeout });
            double marten = await studio.Page.EvaluateAsync<double>(HeaderHeightScript);
            measurements.Add(string.Format(CultureInfo.InvariantCulture, "Marten pages: header {0:0.#} px", marten));

            foreach ((string name, string path) in Pages)
            {
                string address = path == "dead-letter" ? await FirstDeadLetterAddressAsync(studio, fixture.Host, FailedHandlerFilter) : fixture.Host.WolverineUrl(path);
                await studio.GoAsync(address);
                await SettledAsync(studio, name);

                if (path == "stuck")
                {
                    await studio.Page.Locator("details.ms-finding-row#stuck-IncomingNotHandled > summary").ClickAsync();
                    await studio.Page.Locator("details.ms-finding-row#stuck-IncomingNotHandled table.ms-table tbody tr").First.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
                }

                double header = await studio.Page.EvaluateAsync<double>(HeaderHeightScript);
                measurements.Add(string.Format(CultureInfo.InvariantCulture, "{0}: header {1:0.#} px (the Marten pages' {2:0.#} px)", name, header, marten));

                if (Math.Abs(header - marten) > 1)
                {
                    problems.Add($"{name}: the header is {header:0.#} px, the Marten pages' is {marten:0.#} px");
                }

                // The header is one row: the selector's controls stand side by side, none under another.
                double[] tops = await studio.Page.EvaluateAsync<double[]>("() => [...document.querySelectorAll('header.ms-header .ms-scope-selector > .ms-header-control')].map(e => Math.round(e.getBoundingClientRect().top))");

                if (tops.Distinct().Count() > 1)
                {
                    problems.Add($"{name}: the selector's controls stand on {tops.Distinct().Count()} rows ({string.Join(", ", tops)})");
                }

                foreach (string cut in await studio.Page.EvaluateAsync<string[]>(CutTablesScript))
                {
                    problems.Add($"{name}: a table is cut at 1440 px: {cut}");
                }

                foreach (string tall in await studio.Page.EvaluateAsync<string[]>(TallRowsScript))
                {
                    problems.Add($"{name}: a row is over the row height: {tall}");
                }

                foreach (string mono in await studio.Page.EvaluateAsync<string[]>(CodeFontWordsScript))
                {
                    problems.Add($"{name}: words in the code font: {mono}");
                }
            }

            foreach (string line in measurements)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(line);
            }

            problems.Should().BeEmpty("the Wolverine pages read as the Marten pages do: {0}", string.Join("; ", problems));
            studio.AssertClean("measuring the header, the rows and the tables");
        });
    }

    /// <summary>Every visible rail entry the shell lights: the page's own is the only one.</summary>
    private const string ActiveRailScript = "() => [...document.querySelectorAll('.ms-sidebar .ms-nav-active')].filter(e => e.checkVisibility()).map(e => e.textContent.trim())";

    /// <summary>WM-15 item 4: on every Wolverine page, the detail included, the rail lights the page's own entry and no other.</summary>
    [BrowserFact]
    public async Task Every_wolverine_page_lights_its_own_rail_entry_and_the_one_dead_letter_lights_the_queue()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-rail", fixture.Host, "staff", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            List<string> problems = [];

            foreach ((string name, string path, string entry) in new[]
            {
                ("Message stores", "", "Message stores"),
                ("Dead letter queue", "dead-letters", "Dead letter queue"),
                ("One dead letter", "dead-letter", "Dead letter queue"),
                ("Stuck messages", "stuck", "Stuck messages"),
                ("Scheduled messages", "scheduled", "Scheduled messages"),
                ("Message handlers", "handlers", "Message handlers"),
            })
            {
                string address = path == "dead-letter" ? await FirstDeadLetterAddressAsync(studio, fixture.Host, FailedHandlerFilter) : fixture.Host.WolverineUrl(path);
                await studio.GoAsync(address);
                await SettledAsync(studio, name);

                string[] active = await studio.Page.EvaluateAsync<string[]>(ActiveRailScript);

                if (active.Length != 1 || active[0] != entry)
                {
                    problems.Add($"{name} ({new Uri(studio.Page.Url).AbsolutePath}): the rail lights [{string.Join(", ", active)}], expected only '{entry}'");
                }
            }

            problems.Should().BeEmpty("the rail lights the page's own entry: {0}", string.Join("; ", problems));
            studio.AssertClean("walking the rail");
        });
    }

    /// <summary>WM-15 item 3: with "Other…" open the header is still one 56 px row, on a Wolverine page and on a Marten page, at 1440 px.</summary>
    [BrowserFact]
    public async Task The_header_stays_one_row_with_other_open_on_a_wolverine_page_and_on_a_marten_page()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-other-open", fixture.Host, "staff", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            List<string> problems = [];
            List<string> measurements = [];

            foreach ((string name, string address, string select, string box) in new[]
            {
                ("Wolverine dead letter queue", fixture.Host.WolverineUrl("dead-letters"), "#ms-wolverine-tenant", "#ms-wolverine-tenant-other"),
                ("Marten overview", fixture.Host.StudioUrl("marten"), "#ms-tenant-select", "#ms-tenant-other"),
            })
            {
                await studio.GoAsync(address);
                await studio.Page.Locator("header.ms-header " + select).WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
                await studio.WaitForInteractiveAsync();

                double closed = await studio.Page.EvaluateAsync<double>(HeaderHeightScript);

                await studio.Page.SelectOptionAsync(select, " (other)");
                await studio.Page.Locator("header.ms-header " + box).WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });

                double open = await studio.Page.EvaluateAsync<double>(HeaderHeightScript);
                double[] tops = await studio.Page.EvaluateAsync<double[]>("() => [...document.querySelectorAll('header.ms-header .ms-scope-selector > .ms-header-control')].map(e => Math.round(e.getBoundingClientRect().top))");
                double find = await studio.Page.EvaluateAsync<double>("() => { const f = document.querySelector('header.ms-header .ms-header-find'); return f === null ? -1 : f.getBoundingClientRect().width; }");
                string parts = await studio.Page.EvaluateAsync<string>("() => [...document.querySelectorAll('header.ms-header, header.ms-header > *, header.ms-header .ms-scope-selector > *, header.ms-header .ms-header-right > *')].map(e => (e.className.toString().split(' ')[0] || e.tagName) + ' ' + Math.round(e.getBoundingClientRect().width) + 'x' + Math.round(e.getBoundingClientRect().height)).join('; ')");
                measurements.Add(string.Format(CultureInfo.InvariantCulture, "{0}: header {1:0.#} px closed, {2:0.#} px with Other… open (Find box {3:0.#} px wide) [{4}]", name, closed, open, find, parts));

                if (Math.Abs(open - closed) > 1 || open > 57)
                {
                    problems.Add($"{name}: the header is {open:0.#} px with Other… open ({closed:0.#} px closed), expected one 56 px row");
                }

                if (tops.Distinct().Count() > 1)
                {
                    problems.Add($"{name}: the selector's controls stand on {tops.Distinct().Count()} rows ({string.Join(", ", tops)}) with Other… open");
                }
            }

            foreach (string line in measurements)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(line);
            }

            problems.Should().BeEmpty("the header is one row with Other… open: {0}; {1}", string.Join("; ", problems), string.Join(" | ", measurements));
            studio.AssertClean("opening Other… in the header");
        });
    }

    /// <summary>The free space left of the Find box and the free space right of it in the header's row: they are equal while the Find box has not grown to its largest and nothing wraps.</summary>
    private const string FindSpaceScript =
        """
        () => {
            const h = document.querySelector('header.ms-header');
            const left = h.querySelector('.ms-header-left').getBoundingClientRect();
            const find = h.querySelector('.ms-header-find').getBoundingClientRect();
            const right = h.querySelector('.ms-header-right').getBoundingClientRect();
            const margin = parseFloat(getComputedStyle(h.querySelector('.ms-header-find')).marginLeft) || 0;
            return { before: find.left - margin - left.right, after: right.left - (find.right + margin), find: find.width, height: h.getBoundingClientRect().height };
        }
        """;

    /// <summary>
    /// WM-16 item 1: with "Other…" closed the Find box stands midway between the scope and the actions, as it did before the header could wrap: the free space on its two sides is the same, on a Marten page and on a Wolverine page. At 1440 px
    /// the Find box fills all the free space (it is narrower than its largest), so the check is also made at 1920 px, where it has reached its largest and the rest is shared by the margins.
    /// </summary>
    [BrowserFact]
    public async Task The_find_box_stands_midway_between_the_scope_and_the_actions_on_a_marten_page_and_on_a_wolverine_page()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-find-midway", fixture.Host, "staff", async studio =>
        {
            List<string> problems = [];

            foreach ((int width, string name, string address) in new[]
            {
                (1440, "Marten overview", fixture.Host.StudioUrl("marten")),
                (1440, "Wolverine dead letter queue", fixture.Host.WolverineUrl("dead-letters")),
                (1920, "Marten overview", fixture.Host.StudioUrl("marten")),
                (1920, "Wolverine dead letter queue", fixture.Host.WolverineUrl("dead-letters")),
                (1920, "Wolverine message stores", fixture.Host.WolverineUrl()),
            })
            {
                await studio.Page.SetViewportSizeAsync(width, StudioPage.ViewportHeight);
                await studio.GoAsync(address);
                await studio.Page.Locator("header.ms-header .ms-header-find").WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
                await studio.WaitForInteractiveAsync();

                JsonElement m = await studio.Page.EvaluateAsync<JsonElement>(FindSpaceScript);
                double before = m.GetProperty("before").GetDouble();
                double after = m.GetProperty("after").GetDouble();
                TestContext.Current.TestOutputHelper?.WriteLine(string.Format(CultureInfo.InvariantCulture, "{5} px, {0}: free space left of Find {1:0.#} px, right of it {2:0.#} px (Find {3:0.#} px wide, header {4:0.#} px)", name, before, after, m.GetProperty("find").GetDouble(), m.GetProperty("height").GetDouble(), width));

                if (Math.Abs(before - after) > 2)
                {
                    problems.Add($"{name} at {width} px: the free space is {before:0.#} px left of the Find box and {after:0.#} px right of it, expected the same within 2 px");
                }

                if (m.GetProperty("height").GetDouble() > 57)
                {
                    problems.Add($"{name}: the header is {m.GetProperty("height").GetDouble():0.#} px, expected one row");
                }
            }

            problems.Should().BeEmpty("the Find box stands where it did: {0}", string.Join("; ", problems));
            studio.AssertClean("measuring the header's free space");
        });
    }

    /// <summary>
    /// WM-16 items 4 and 5: in a detail page's side panel, on the Wolverine dead letter and on the Marten document, every key is one line and fits its column (7rem), and the headers table's body cells are padded as its headings are.
    /// </summary>
    [BrowserFact]
    public async Task A_side_panels_keys_are_one_line_and_the_headers_table_lines_up_with_its_headings()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-side-panel", fixture.Host, "staff", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);
            List<string> problems = [];
            const string KeysScript =
                """
                () => [...document.querySelectorAll('.ms-doc-meta-section .ms-kv-row')].map(r => {
                    const k = r.querySelector('.ms-kv-key');
                    const v = r.querySelector('.ms-kv-value');
                    const lh = parseFloat(getComputedStyle(k).lineHeight) || 20;
                    const range = document.createRange();
                    range.selectNodeContents(k);
                    return { key: k.textContent.trim(), keyWidth: Math.round(k.getBoundingClientRect().width), keyLines: Math.round(range.getBoundingClientRect().height / lh), valueWidth: Math.round(v.getBoundingClientRect().width), valueLines: Math.round(v.getBoundingClientRect().height / (parseFloat(getComputedStyle(v).lineHeight) || 20)) };
                })
                """;

            async Task CheckKeysAsync(string name)
            {
                JsonElement rows = await studio.Page.EvaluateAsync<JsonElement>(KeysScript);
                List<string> lines = [];

                foreach (JsonElement row in rows.EnumerateArray())
                {
                    string key = row.GetProperty("key").GetString() ?? string.Empty;
                    lines.Add($"{key}: key {row.GetProperty("keyWidth").GetInt32()}px/{row.GetProperty("keyLines").GetInt32()} line(s), value {row.GetProperty("valueWidth").GetInt32()}px/{row.GetProperty("valueLines").GetInt32()} line(s)");

                    if (row.GetProperty("keyLines").GetInt32() != 1 || row.GetProperty("keyWidth").GetInt32() > 112)
                    {
                        problems.Add($"{name}: the key '{key}' is {row.GetProperty("keyWidth").GetInt32()} px wide over {row.GetProperty("keyLines").GetInt32()} lines, expected one line in 7rem");
                    }
                }

                TestContext.Current.TestOutputHelper?.WriteLine(name + ": " + string.Join("; ", lines));
            }

            await studio.GoAsync(await FirstDeadLetterAddressAsync(studio, fixture.Host, FailedHandlerFilter));
            await SettledAsync(studio, "one dead letter");
            await CheckKeysAsync("Wolverine dead letter");

            // The headers table: a body cell and a heading of one column start their text at the same inline offset.
            string[] paddings = await studio.Page.EvaluateAsync<string[]>("() => ['table.ms-wm-headers thead th', 'table.ms-wm-headers tbody td'].map(q => [...document.querySelectorAll(q)].map(e => getComputedStyle(e).paddingLeft + '/' + getComputedStyle(e).paddingRight).join(',')).map(x => [...new Set(x.split(','))].join('|'))");
            paddings.Distinct().Count().Should().Be(1, $"the headings and the cells of the headers table are padded alike: headings {paddings[0]}, cells {paddings[1]}");

            await studio.GoAsync(fixture.Host.StudioUrl("marten/documents"));
            ILocator collection = studio.Page.Locator("a[href*='documents/order']").First;
            await collection.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
            await studio.GoAsync(await collection.EvaluateAsync<string>("e => e.href"));
            ILocator row = studio.Page.Locator("a[href*='/doc?']").First;
            await row.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
            await studio.GoAsync(await row.EvaluateAsync<string>("e => e.href"));
            await SettledAsync(studio, "document detail");
            await CheckKeysAsync("Marten document");

            problems.Should().BeEmpty("a side panel's keys fit their column: {0}", string.Join("; ", problems));
            studio.AssertClean("measuring the side panels");
        });
    }

    /// <summary>WM-15 item 5: the one dead letter's main content starts where the Marten document detail's does on the same host.</summary>
    [BrowserFact]
    public async Task The_one_dead_letters_main_starts_where_the_marten_document_detail_does()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-detail-top", fixture.Host, "staff", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);

            await studio.GoAsync(await FirstDeadLetterAddressAsync(studio, fixture.Host, FailedHandlerFilter));
            await SettledAsync(studio, "one dead letter");
            double dead = (await studio.Page.EvaluateAsync<JsonElement>(MeasureScript)).GetProperty("mainTop").GetDouble();

            // A Marten document of the sample's store: its order collection (seven documents), and the first row. The studio's links are relative to its base, so they are read as the property.
            await studio.GoAsync(fixture.Host.StudioUrl("marten/documents"));
            ILocator collection = studio.Page.Locator("a[href*='documents/order']").First;
            await collection.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
            await studio.GoAsync(await collection.EvaluateAsync<string>("e => e.href"));
            ILocator row = studio.Page.Locator("a[href*='/doc?']").First;
            await row.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });
            await studio.GoAsync(await row.EvaluateAsync<string>("e => e.href"));
            await SettledAsync(studio, "document detail");
            double document = (await studio.Page.EvaluateAsync<JsonElement>(MeasureScript)).GetProperty("mainTop").GetDouble();

            TestContext.Current.TestOutputHelper?.WriteLine(string.Format(CultureInfo.InvariantCulture, "One dead letter: main content top {0:0.#} px; Marten document detail: {1:0.#} px", dead, document));
            Math.Abs(dead - document).Should().BeLessThanOrEqualTo(2, $"the dead letter's main starts at {dead:0.#} px and the Marten document detail's at {document:0.#} px (D55, the detail shape)");
            studio.AssertClean("measuring the detail pages");
        });
    }

    [BrowserFact]
    public async Task The_handlers_page_draws_the_webhook_queues_address_with_its_query_masked()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-handlers-address", fixture.Host, "staff", async studio =>
        {
            await studio.GoAsync(fixture.Host.WolverineUrl("handlers"));
            await SettledAsync(studio, "handlers");

            // The endpoints are folded below the table of message types: opened, the address is what the visitor reads.
            // The panel opens by itself on arrival when something on this node needs attention, and is closed when nothing does: it is clicked only when it is closed.
            ILocator endpoints = studio.Page.Locator("details.ms-collapsible").Filter(new LocatorFilterOptions { HasText = "Endpoints" }).First;

            if (!await endpoints.EvaluateAsync<bool>("e => e.open"))
            {
                await endpoints.Locator("summary").ClickAsync();
            }

            ILocator cell = studio.Page.Locator("table.ms-table td").Filter(new LocatorFilterOptions { HasText = "webhooks/?code=" + WolverineText.MaskedQueryValue }).First;
            await cell.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });

            (await studio.Page.ContentAsync()).Should().NotContain(Secret, "the address of the webhook queue carries ?code=" + Secret + " and the module masks it");
            studio.AssertClean("reading the endpoints");
        });
    }

    [BrowserFact]
    public async Task The_endpoints_panel_draws_this_nodes_sending_and_listening_columns_and_says_whose_view_they_are()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-handlers-agents", fixture.Host, "staff", async studio =>
        {
            await studio.GoAsync(fixture.Host.WolverineUrl("handlers"));
            await SettledAsync(studio, "handlers");

            // A node with nothing that needs attention leaves the panel folded, and one that has a latched sender, a too busy or latched listener or a faulted receiver opens it by itself: the visitor opens it here either way.
            ILocator panel = studio.Page.Locator("details.ms-collapsible").Filter(new LocatorFilterOptions { HasText = "Endpoints" }).First;
            ILocator summary = panel.Locator("summary");

            if (!await panel.EvaluateAsync<bool>("e => e.open"))
            {
                await summary.ClickAsync();
            }

            await panel.Locator("th").Filter(new LocatorFilterOptions { HasText = "Listening" }).First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });

            (await panel.Locator("th").AllTextContentsAsync()).Should().Contain(["Sending", "Listening"]);
            (await panel.InnerTextAsync()).Should().Contain(WolverineText.AgentsNote);

            // The sample's SyncInventory queue is a durable local queue that an error policy pauses: Wolverine lists it among its sending agents, and it is a listener. It reads as a paused listener (its words, muted) and never as a latched sender.
            ILocator queue = panel.Locator("tbody tr").Filter(new LocatorFilterOptions { HasText = "syncinventory" });
            await queue.First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = StudioPage.ContentTimeout });
            (await queue.First.Locator("td").AllTextContentsAsync()).Should().NotContain("latched", "a local queue's latch is its receiving side's: no sender of the sample is latched");
            (await panel.Locator("td .ms-chip-warning").CountAsync()).Should().Be(0, "a paused queue is shown in its words, muted, and nothing of the sample needs attention");
            (await panel.Locator("summary .ms-collapsible-summary").InnerTextAsync()).Should().NotContain("latched");
            studio.AssertClean("reading this node's agents");
        });
    }

    [BrowserFact]
    public async Task The_link_to_the_endpoints_panel_lands_on_it_open_and_in_view_once_the_panel_is_drawn()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-endpoints-link", fixture.Host, "staff", async studio =>
        {
            // A short window, so that landing on the panel needs a scroll: the panel is the last thing of a page taller than this.
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, 600);
            await studio.GoAsync(fixture.Host.WolverineUrl());
            await SettledAsync(studio, "stores");

            // The stores page links to the panel from its latched-senders fact, which the sample draws only while one of its durable senders is latched (it has a paused local queue, which is a listener and counts for none).
            // Without that fact, the address the link would have is opened directly.
            ILocator link = studio.Page.Locator(".ms-fact-line li.ms-fact").Filter(new LocatorFilterOptions { HasText = "latched sender" }).Locator("a.ms-fact-link");

            if (await link.CountAsync() > 0)
            {
                await link.First.ClickAsync();
            }
            else
            {
                await studio.GoAsync(fixture.Host.WolverineUrl("handlers") + "#" + WolverineAddress.EndpointsPanelId);
            }

            // The panel is drawn only after the page reads, so the address's fragment finds nothing when the document arrives: the page opens the panel and scrolls it to the top once it is drawn.
            await studio.Page.WaitForFunctionAsync(
                "id => { const e = document.getElementById(id); return e !== null && e.open === true && e.getBoundingClientRect().top >= -1 && e.getBoundingClientRect().top < 150; }",
                WolverineAddress.EndpointsPanelId,
                new PageWaitForFunctionOptions { Timeout = StudioPage.ContentTimeout });

            (await studio.Page.EvaluateAsync<double>("() => window.scrollY")).Should().BeGreaterThan(0, "the page was scrolled to the panel");
            studio.AssertClean("following the link to the endpoints panel");
        });
    }

    [BrowserFact]
    public async Task A_dead_letters_credential_header_is_masked_and_its_value_is_never_in_the_page()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-masked-header", fixture.Host, "staff", async studio =>
        {
            string address = await FirstDeadLetterAddressAsync(studio, fixture.Host, FailedHandlerFilter);
            await studio.GoAsync(address);
            await SettledAsync(studio, "one dead letter");

            ILocator row = studio.Page.Locator("table.ms-table tbody tr").Filter(new LocatorFilterOptions { HasText = "authorization" });
            await row.First.WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout });

            (await row.First.InnerTextAsync()).Should().Contain(WolverineText.MaskedHeader);
            (await studio.Page.ContentAsync()).Should().NotContain("sample-token-not-a-real-secret");
            studio.AssertClean("reading a dead letter's headers");
        });
    }

    [BrowserFact]
    public async Task A_tenant_user_is_told_the_shared_stores_pages_need_the_whole_store()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-tenant-user", fixture.Host, "acme", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);

            foreach ((string path, string sentence) in new[]
            {
                ("", WolverineText.WholeStoreNeeded),
                ("dead-letters", WolverineText.WholeStoreNeededForList),
            })
            {
                // This user is refused the store as a whole, so no store is listed for them: the address names the store and the tenant they may read, as the header's tenant box does.
                await studio.GoAsync(fixture.Host.WolverineUrl(path) + "?mstore=" + Uri.EscapeDataString(fixture.MainStore) + "&mtenant=" + DataStudioTenant);
                await SettledAsync(studio, path);

                string main = Regex.Replace(await studio.Page.Locator("[data-ms-main]").First.InnerTextAsync(), @"\s+", " ");
                main.Should().Contain(sentence, $"the page '{(path.Length == 0 ? "/" : path)}' of a tenant-only user on the shared store says that the whole store is needed");
            }

            studio.AssertClean("reading as a tenant user");
        });
    }

    [BrowserFact]
    public async Task A_visitor_the_samples_write_policy_refuses_reads_why_replay_and_discard_are_not_theirs_on_both_pages()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-staff-refused", fixture.Host, "staff", async studio =>
        {
            async Task CheckAsync(string scope, string action, string reason)
            {
                ILocator button = studio.Page.Locator(scope + " button.ms-btn", new PageLocatorOptions { HasTextString = action });
                (await button.IsDisabledAsync()).Should().BeTrue($"'{action}' is not the staff visitor's");
                (await button.GetAttributeAsync("title")).Should().Be(reason);
            }

            await studio.GoAsync(await FirstDeadLetterAddressAsync(studio, fixture.Host, FailedHandlerFilter));
            await SettledAsync(studio, "one dead letter");
            await CheckAsync(".ms-page-head-actions", WolverineText.ReplayButton, WolverineText.ReplayRefusedByPolicy);
            await CheckAsync(".ms-page-head-actions", WolverineText.DiscardButton, WolverineText.DiscardRefusedByPolicy);

            // A keyboard reaches the reason: the note beside the button opens with it.
            await studio.Page.Locator(".ms-page-head-actions .ms-hint-button[aria-label='" + WolverineText.ActionHintLabel(WolverineText.ReplayButton) + "']").PressAsync("Enter");
            await studio.Page.Locator(".ms-hint-popover:popover-open").Filter(new LocatorFilterOptions { HasText = WolverineText.ReplayRefusedByPolicy }).WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });

            await studio.GoAsync(fixture.Host.WolverineUrl("dead-letters"));
            await SettledAsync(studio, "dead letters");
            await studio.Page.Locator("[data-ms-main] table.ms-table tbody tr input[type=checkbox]").First.CheckAsync();
            string bar = "[role=group][aria-label='" + WolverineText.SelectionBarLabel + "']";
            await studio.Page.Locator(bar).WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });
            await CheckAsync(bar, WolverineText.ReplaySelected("1"), WolverineText.ReplayRefusedByPolicy);
            await CheckAsync(bar, WolverineText.DiscardSelected("1"), WolverineText.DiscardRefusedByPolicy);

            studio.AssertClean("reading as a visitor who may not write");
        });
    }

    [BrowserFact]
    public async Task The_operator_replays_one_dead_letter_through_the_page_and_reads_the_outcome()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "wolverine-operator-replay", fixture.Host, "operator", async studio =>
        {
            string address = await FirstDeadLetterAddressAsync(studio, fixture.Host, ReplayedFromPageFilter);
            await studio.GoAsync(address);
            await SettledAsync(studio, "one dead letter");

            await studio.Page.Locator(".ms-page-head-actions button", new PageLocatorOptions { HasTextString = WolverineText.ReplayButton }).First.ClickAsync();

            // The shell's confirmation: its confirming button is the one primary of the view, and it carries the same word.
            ILocator dialog = studio.Page.GetByRole(AriaRole.Dialog);
            await dialog.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });
            await dialog.Locator("button.ms-btn-primary").ClickAsync();

            ILocator outcome = studio.Page.Locator("[role=status]").Filter(new LocatorFilterOptions { HasText = "for replay" });
            await outcome.First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = StudioPage.ContentTimeout });

            Regex.Replace(await outcome.First.InnerTextAsync(), @"\s+", " ").Should().Match("*Marked 1 * for replay.*");
            studio.AssertClean("replaying one dead letter");
        });
    }
}
