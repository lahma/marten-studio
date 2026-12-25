using Microsoft.Playwright;

namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another. A scenario that replays a dead letter changes what the next one reads, and a sign-in
/// must never wait behind the rest of the suite.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WolverineBrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Wolverine browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Wolverine</c> on real Kestrel over the throwaway PostgreSQL it starts (no configuration: the zero-config <c>dotnet run</c>), with Wolverine sending its traffic.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host is warm, and has data, before the first scenario.</b> The first sign-in and studio page of a fresh host pay for JIT, component discovery and the first circuit, and the sample's traffic takes a few seconds to
/// reach every page's data: the fixture waits (on conditions, never on a delay) for the dead letters the scenarios open and for a scheduled message to be on their pages.
/// </para>
/// </remarks>
public sealed class BrowserSuiteFixture : BrowserFixture
{
    private SampleProcess? process;

    /// <summary>The sample host.</summary>
    internal SampleSite Host { get; private set; } = null!;

    /// <summary>The address Wolverine gives the main message store (<c>wolverinedb://postgresql/{server}/{database}/{schema}</c>), as the Message stores page shows it to staff: a tenant-only visitor reaches the store by naming it.</summary>
    public string MainStore { get; private set; } = string.Empty;

    /// <summary>Starts the sample and waits until its pages have data.</summary>
    protected override async ValueTask StartAsync()
    {
        process = await SampleProcess.StartAsync(SampleSite.Start, cancellationToken: TestContext.Current.CancellationToken);
        Host = new SampleSite(process);

        // Paid here, outside any scenario's timeout: the pages whose data the scenarios measure.
        await using StudioPage studio = await StudioPage.SignInAsync(Browser, Host, "staff", StudioPage.WarmUpTimeout);
        float timeout = (float) StudioPage.WarmUpTimeout.TotalMilliseconds;

        await studio.Page.GotoAsync(Host.WolverineUrl(), new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = timeout });
        ILocator store = studio.Page.Locator("[data-ms-main] table.ms-table tbody tr td[title^='wolverinedb://']").First;
        await store.WaitForAsync(new LocatorWaitForOptions { Timeout = timeout });
        MainStore = await store.GetAttributeAsync("title") ?? string.Empty;

        foreach ((string path, string row) in new[]
        {
            ("dead-letters" + WolverineBrowserTests.FailedHandlerFilter, "[data-ms-main] table.ms-table tbody tr"),
            ("dead-letters" + WolverineBrowserTests.ReplayedFromListFilter, "[data-ms-main] table.ms-table tbody tr"),
            ("dead-letters" + WolverineBrowserTests.ReplayedFromPageFilter, "[data-ms-main] table.ms-table tbody tr"),
            ("scheduled", "[data-ms-main] table.ms-table tbody tr"),
            // The rows of the queue that paused itself are released to no owner, which Wolverine's own read of recoverable incoming messages counts at once, at any stale time.
            ("stuck", "[data-ms-main] details.ms-finding-row"),
        })
        {
            // A page whose data is not there yet is read again: the queue pauses on its first failure, a moment after the burst.
            DateTime until = DateTime.UtcNow + StudioPage.WarmUpTimeout;

            while (true)
            {
                await studio.Page.GotoAsync(Host.WolverineUrl(path), new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle, Timeout = timeout });

                try
                {
                    await studio.Page.Locator(row).First.WaitForAsync(new LocatorWaitForOptions { Timeout = 10_000 });
                    break;
                }
                catch (TimeoutException) when (DateTime.UtcNow < until)
                {
                    // Not yet: ask the page again.
                }
            }
        }
    }

    /// <summary>Stops the host.</summary>
    protected override async ValueTask StopAsync()
    {
        if (process is not null)
        {
            await process.DisposeAsync();
        }
    }
}
