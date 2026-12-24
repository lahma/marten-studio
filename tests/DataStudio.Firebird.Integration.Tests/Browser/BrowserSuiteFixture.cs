using Microsoft.Playwright;

namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// The xunit collection every browser scenario belongs to: one Chromium and one sample host, scenarios one after another. Kept out of the parallel run because the sample is stopped
/// with console calls that are process-wide.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FirebirdBrowserSuite : ICollectionFixture<BrowserSuiteFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Firebird browser";
}

/// <summary>
/// Chromium, and <c>samples/DataStudio.Sample.Firebird</c> on real Kestrel over the throwaway server it starts (the zero-config <c>dotnet run</c>, with no traffic).
/// </summary>
/// <remarks>
/// <b>The whole run is a walk of reads.</b> What the sample's database holds is read once before any page is opened, and compared when the run is over: a read never writes,
/// whatever pages were visited and whatever they refused. <b>Nothing is started when Chromium or Docker is missing</b>, locally; on CI either is a failure raised here (D19).
/// </remarks>
public sealed class BrowserSuiteFixture : BrowserFixture
{
    private SampleProcess? process;
    private string? before;

    /// <summary>The sample host.</summary>
    internal SampleSite Host { get; private set; } = null!;

    /// <summary>The sample's database, as the test reads it.</summary>
    internal SampleDatabase Database { get; private set; } = null!;

    /// <summary>Starts the sample, and reads what its database holds before any page is opened.</summary>
    protected override async ValueTask StartAsync()
    {
        process = await FirebirdSample.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
        Host = new SampleSite(process);
        Database = SampleDatabase.At(process.ServerAddress ?? throw new InvalidOperationException("The sample did not say its server's address. Log: " + process.Log));
        before = await Database.StateAsync();

        await WarmUpAsync(Browser, Host, Host.ModuleUrl(), then: static studio => studio.Page.Locator(".ms-content")
            .Filter(new LocatorFilterOptions { HasText = "ODS version" })
            .WaitForAsync(new LocatorWaitForOptions { Timeout = StudioPage.ContentTimeout }));
    }

    /// <summary>Once the browser is closed, compares the database with what it held at the start, and stops the host the way a person does, so that it removes its container.</summary>
    protected override async ValueTask StopAsync()
    {
        string? after = null;

        try
        {
            if (before is not null)
            {
                after = await Database.StateAsync();
            }
        }
        finally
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

        if (before is not null)
        {
            after.Should().Be(before, "nothing a page read may have written the sample's sequences, rows or structure during the browser run");
        }
    }
}
