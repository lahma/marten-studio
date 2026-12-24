using DataStudio.Fisher.Tests.Sample;

using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another. Kept out of the parallel run for the reason
/// <see cref="FisherSampleHostSerial" /> is: the sample is started and stopped with console calls that are process-wide, and a sign-in must never wait behind the rest of the suite.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FisherBrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Fisher browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Fisher</c> on real Kestrel over the throwaway folder it makes (no Docker, no configuration: the zero-config <c>dotnet run</c>), with its
/// daemon running in Solo mode.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host is warm before the first scenario.</b> The first sign-in and studio page of a fresh host pay for JIT, component discovery and the first circuit, and the async daemon needs
/// a moment to read the demo events and park the poison one as a dead letter: the fixture waits for the first and the scenario that needs the second waits for it on a condition.
/// </para>
/// </remarks>
public sealed class BrowserSuiteFixture : BrowserFixture
{
    private FisherSampleProcess? process;

    /// <summary>The sample host.</summary>
    internal SampleSite Host { get; private set; } = null!;

    /// <summary>Starts the sample.</summary>
    protected override async ValueTask StartAsync()
    {
        process = await FisherSampleProcess.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
        Host = new SampleSite(process);

        await WarmUpAsync(Browser, Host, Host.ModuleUrl(), then: static studio => studio.Page.Locator(".ms-content")
            .Filter(new LocatorFilterOptions { HasText = "Overview" })
            .WaitForAsync(new LocatorWaitForOptions { Timeout = (float) StudioPage.WarmUpTimeout.TotalMilliseconds }));
    }

    /// <summary>Stops the host the way a person does, so that it removes its folder.</summary>
    protected override async ValueTask StopAsync()
    {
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
    }
}
