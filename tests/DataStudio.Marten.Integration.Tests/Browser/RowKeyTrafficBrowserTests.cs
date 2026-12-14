using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// 920-R, in a real browser: a key pressed on a focused table row no longer draws the table again, and the four keys the script handles (ArrowUp, ArrowDown, Home
/// and End) no longer reach the circuit at all. Measured on the circuit's WebSocket (<see cref="CircuitTraffic" />) for the documents list and the database
/// browser's row grid.
/// </summary>
/// <remarks>
/// Each measurement presses a key <see cref="Presses" /> times on a freshly loaded page and ends with a sentinel that is certain to dispatch and to render (Space on the first
/// row opens its preview); the same gesture with no key pressed is the baseline that is taken away, so what is left is the keys' cost alone.
/// </remarks>
[Collection(BrowserSuite.Name)]
public class RowKeyTrafficBrowserTests(BrowserSuiteFixture fixture)
{
    private const int Presses = 30;

    private const string DocumentRows = ".ms-doc-table tbody tr.ms-doc-row";

    /// <summary>A page's own timers and interop calls put a stray frame into one gesture and not the other, so the differences of whole frames are asserted to within one.</summary>
    private const string NoiseNote = "a stray interop frame may fall in one of the two readings, but no key adds a frame";

    private const string GridRows = ".ms-row-grid tbody tr.ms-row-item";

    [BrowserFact]
    public async Task The_arrow_keys_on_a_document_row_send_the_circuit_nothing_and_an_ignored_letter_draws_nothing()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "row-keys-traffic-documents", fixture.Root, "admin", async studio =>
        {
            string url = fixture.Root.StudioUrl("marten/documents/customer");

            CircuitTraffic.Totals arrows = await MeasureAsync(studio, url, DocumentRows, "ArrowDown", "documents list, ArrowDown");
            arrows.DispatchesSent.Should().Be(0, "the script moves the focus itself, so the key is not a message to the server");
            arrows.BatchesReceived.Should().Be(0);
            arrows.AcknowledgementsSent.Should().Be(0);
            Math.Abs(arrows.FramesSent).Should().BeLessThanOrEqualTo(1, NoiseNote);
            Math.Abs(arrows.FramesReceived).Should().BeLessThanOrEqualTo(1, NoiseNote);

            CircuitTraffic.Totals letters = await MeasureAsync(studio, url, DocumentRows, "a", "documents list, an ignored letter");
            letters.DispatchesSent.Should().Be(Presses, "the row's handler still hears every letter");
            letters.BatchesReceived.Should().Be(0, "and draws the table no more for it");
            letters.FramesReceived.Should().BeLessThanOrEqualTo(Presses, "what comes back is the call's completion, one small frame a key, never a drawing");

            studio.AssertClean("pressing keys on a focused document row");
        });
    }

    [BrowserFact]
    public async Task The_arrow_keys_on_a_grid_row_send_the_circuit_nothing_and_an_ignored_letter_draws_nothing()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "row-keys-traffic-grid", fixture.Root, "admin", async studio =>
        {
            // legacy.audit_log: 300 rows and no key, so no row has a link and Enter has nothing to open either.
            string url = fixture.Root.StudioUrl("postgres/database/object?schema=legacy&name=audit_log&tab=rows");

            CircuitTraffic.Totals arrows = await MeasureAsync(studio, url, GridRows, "ArrowDown", "row grid, ArrowDown");
            arrows.DispatchesSent.Should().Be(0);
            arrows.BatchesReceived.Should().Be(0);
            arrows.AcknowledgementsSent.Should().Be(0);
            Math.Abs(arrows.FramesSent).Should().BeLessThanOrEqualTo(1, NoiseNote);
            Math.Abs(arrows.FramesReceived).Should().BeLessThanOrEqualTo(1, NoiseNote);

            CircuitTraffic.Totals letters = await MeasureAsync(studio, url, GridRows, "a", "row grid, an ignored letter");
            letters.DispatchesSent.Should().Be(Presses);
            letters.BatchesReceived.Should().Be(0);
            letters.FramesReceived.Should().BeLessThanOrEqualTo(Presses);

            studio.AssertClean("pressing keys on a focused grid row");
        });
    }

    /// <summary>What <see cref="Presses" /> presses of <paramref name="key" /> on the first row cost the circuit, beyond the sentinel that ends the gesture.</summary>
    private static async Task<CircuitTraffic.Totals> MeasureAsync(StudioPage studio, string url, string rowSelector, string key, string label)
    {
        CircuitTraffic.Totals baseline = await GestureAsync(studio, url, rowSelector, key, 0);
        CircuitTraffic.Totals withKeys = await GestureAsync(studio, url, rowSelector, key, Presses);
        CircuitTraffic.Totals cost = withKeys.Minus(baseline);

        // Written where the test run shows it, passing or not: the numbers are the point of the measurement.
        Console.Error.WriteLine($"920-R {label} x{Presses.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {cost}");
        TestContext.Current.SendDiagnosticMessage($"920-R {label}: {cost}");
        return cost;
    }

    private static async Task<CircuitTraffic.Totals> GestureAsync(StudioPage studio, string url, string rowSelector, string key, int presses)
    {
        IPage page = studio.Page;
        CircuitTraffic traffic = CircuitTraffic.Attach(page);

        await studio.GoAsync(url);

        ILocator rows = page.Locator(rowSelector);
        await rows.First.WaitForAsync();
        (await rows.CountAsync()).Should().BeGreaterThan(3);

        await rows.Nth(0).FocusAsync();
        traffic.Reset();

        for (int i = 0; i < presses; i++)
        {
            await page.Keyboard.PressAsync(key);
        }

        // The sentinel: Space on the first row opens its preview, which dispatches once and renders. The focus is put back there without a key, so the sentinel is the same
        // after ArrowDown as after nothing. Whatever the keys caused precedes it on the socket.
        await rows.Nth(0).FocusAsync();
        await page.Keyboard.PressAsync("Space");
        await Assertions.Expect(page.Locator(rowSelector + "[aria-expanded='true']")).ToHaveCountAsync(1);

        return await traffic.SettledAsync();
    }
}
