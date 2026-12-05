using Microsoft.Playwright;

using DataStudio.Sqlite.Tests.Sample;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another. Kept out of the parallel run because the sample is started and
/// stopped with console calls that are process-wide (see <see cref="SqliteSampleHostSerial" />), and a sign-in must never wait behind the rest of the suite.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqliteBrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "SQLite browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Sqlite</c> on real Kestrel over the throwaway folder it makes (no Docker, no configuration: the zero-config <c>dotnet run</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>A snapshot before anybody looks.</b> The sample writes its demo files before it listens, so once it answers they hold everything they will hold. <see cref="Before" /> is read
/// then, through connections of the test's own (<see cref="DatabaseFiles.Keeper" />) that stay open for the run, and the read-never-writes scenario and the fixture's own disposal
/// compare against it after the walk.
/// </para>
/// <para>
/// <b>Nothing is started when Chromium is missing</b>, locally; on CI a missing Chromium is a failure raised here (D19).
/// </para>
/// </remarks>
public sealed class BrowserSuiteFixture : IAsyncLifetime
{
    private IPlaywright? playwright;
    private IBrowser? browser;
    private SqliteSampleProcess? process;
    private DatabaseFiles.Keeper? keeper;

    /// <summary>The shared browser.</summary>
    public IBrowser Browser => browser
        ?? throw new InvalidOperationException("The browser was not started. A test that needs it must be a [BrowserFact] so that it skips instead of failing when Chromium is absent.");

    /// <summary>The sample host.</summary>
    internal SampleSite Host { get; private set; } = null!;

    /// <summary>What the sample's folder held once it was seeded, before any page was opened.</summary>
    internal DatabaseFiles Before { get; private set; } = null!;

    /// <summary>The test's own connections to the sample's databases.</summary>
    internal DatabaseFiles.Keeper Keeper => keeper ?? throw new InvalidOperationException("The sample's databases were not opened.");

    /// <summary>Reads the sample's folder as it is now.</summary>
    internal DatabaseFiles ReadNow() => DatabaseFiles.Read(Host.Folder, Keeper);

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

        process = await SqliteSampleProcess.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
        Host = new SampleSite(process);

        keeper = new DatabaseFiles.Keeper(Host.Folder);

        // The first PRAGMA data_version attaches the connections to their -wal and -shm, which the folder then lists for the rest of the run: the snapshot is taken after that.
        _ = keeper.DataVersions();
        Before = ReadNow();

        // The first sign-in and studio page of a fresh host pay for JIT, component discovery and the first circuit: paid here, outside any scenario's timeout.
        await using StudioPage studio = await StudioPage.SignInAsync(browser, Host, "admin", StudioPage.WarmUpTimeout);
        await studio.Page.GotoAsync(
            Host.ModuleUrl(),
            new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = (float) StudioPage.WarmUpTimeout.TotalMilliseconds });
    }

    /// <summary>
    /// Closes the browser, then compares the databases with what they held at the start (the whole run is the walk: a read never writes), closes the test's connections and stops the
    /// host the way a person does, so that it removes its folder.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (browser is not null)
        {
            await browser.CloseAsync();
        }

        playwright?.Dispose();

        Exception? failure = null;

        try
        {
            if (process is not null && keeper is not null)
            {
                ReadOnlyProof.AssertUnchanged(Before, ReadNow(), "the whole browser run");
            }
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        keeper?.Dispose();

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

        if (failure is not null)
        {
            throw new InvalidOperationException("The sample's databases changed during the browser run.", failure);
        }
    }
}

/// <summary>The comparison of two <see cref="DatabaseFiles" />: nothing a read could have changed has changed.</summary>
internal static class ReadOnlyProof
{
    /// <summary>Fails when <paramref name="after" /> differs from <paramref name="before" /> in any of its four parts.</summary>
    /// <param name="before">The snapshot taken before the walk.</param>
    /// <param name="after">The snapshot taken after it.</param>
    /// <param name="walk">What was done between the two, for the failure message.</param>
    public static void AssertUnchanged(DatabaseFiles before, DatabaseFiles after, string walk)
    {
        after.Files.Should().Equal(before.Files, "no file the sample names but has not created may appear, and none may go, during " + walk);
        after.Hashes.Should().BeEquivalentTo(before.Hashes, "every database file has the same bytes after " + walk);
        after.WalSizes.Should().BeEquivalentTo(before.WalSizes, "every -wal is as big as it was after " + walk);
        after.DataVersions.Should().BeEquivalentTo(before.DataVersions, "no other connection committed a write (PRAGMA data_version) during " + walk);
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
