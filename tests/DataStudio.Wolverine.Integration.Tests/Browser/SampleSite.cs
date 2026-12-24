namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>
/// The Wolverine sample a scenario drives, with no connection string: it starts a throwaway PostgreSQL of its own (D18), and Wolverine sends its demo traffic through it. Its
/// container goes with a killed host (Testcontainers' reaper).
/// </summary>
/// <param name="process">The running sample host.</param>
internal sealed class SampleSite(SampleProcess process) : SampleSiteBase(process)
{
    /// <summary>The sample, as the harness starts it: a cold machine pulls an image and compiles the handlers, and whatever the shell exported is not its database.</summary>
    public static SampleStart Start { get; } = new("DataStudio.Sample.Wolverine")
    {
        StartTimeout = TimeSpan.FromMinutes(4),
        Environment = new Dictionary<string, string?> { ["ConnectionStrings__Postgres"] = null },
    };

    /// <summary>This sample says who is signed in and nothing else, and its Marten and Wolverine pages are walked without waiting for a scope in the address.</summary>
    public override SampleConventions Conventions { get; } = new() { ScopeInUrl = false, LandingNamesScopes = false };

    /// <summary>An absolute URL under the Wolverine module: <c>studio/wolverine</c> and <paramref name="relative" />.</summary>
    /// <param name="relative">A module-relative path such as <c>dead-letters</c>; empty for the Message stores page.</param>
    public string WolverineUrl(string relative = "") => Under("wolverine", relative);
}
