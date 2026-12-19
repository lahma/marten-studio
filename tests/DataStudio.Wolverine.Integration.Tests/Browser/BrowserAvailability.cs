using System.Runtime.CompilerServices;

using Microsoft.Playwright;

namespace DataStudio.Wolverine.Integration.Tests.Browser;

/// <summary>What the browser suite does when it cannot run.</summary>
public enum BrowserGate
{
    /// <summary>Chromium and Docker are there; the scenarios run.</summary>
    Run,

    /// <summary>One of them is not, and this is a developer's machine: skip, and say what to do.</summary>
    Skip,

    /// <summary>One of them is not, and this is CI: fail, because a green run that did not run is a lie.</summary>
    Throw,
}

/// <summary>
/// Whether there is a Playwright Chromium to drive, and what to do when there is not (D19): locally a skip whose reason names the install command, on CI a failure. The sample this suite walks starts a throwaway PostgreSQL of
/// its own (D18), so Docker is the other gate; it is judged by <see cref="DockerAvailability" />, which holds the same rule.
/// </summary>
public static class BrowserAvailability
{
    /// <summary>The command that installs the browser this suite drives.</summary>
    public const string InstallCommand = "dotnet fallout Browsers";

    /// <summary>The same install without the orchestrator, for a machine that has only the SDK.</summary>
    public const string RawInstallCommand =
        "pwsh -NoProfile -File tests/DataStudio.Wolverine.Integration.Tests/bin/Debug/net10.0/playwright.ps1 install chromium";

    /// <summary>Why a browser scenario skipped.</summary>
    public const string SkipReason =
        "The Wolverine browser suite needs Playwright's Chromium and Docker (the sample starts a throwaway PostgreSQL). Install the browser with `" + InstallCommand + "` (or `dotnet fallout Test --playwright`, which installs it and "
        + "then runs everything); without the orchestrator: `" + RawInstallCommand + "`. Start Docker so that `docker info` succeeds.";

    private static readonly Lazy<bool> Probe = new(ChromiumIsInstalled, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The decision, as a function of the facts it is made from.</summary>
    /// <param name="chromiumInstalled">Whether this version's Chromium is on disk.</param>
    /// <param name="dockerAvailable">Whether a Docker daemon answers.</param>
    /// <param name="onContinuousIntegration">Whether this run is on GitHub Actions.</param>
    public static BrowserGate Decide(bool chromiumInstalled, bool dockerAvailable, bool onContinuousIntegration) =>
        chromiumInstalled && dockerAvailable ? BrowserGate.Run
        : onContinuousIntegration ? BrowserGate.Throw
        : BrowserGate.Skip;

    /// <summary>Whether this version's Chromium is on disk.</summary>
    public static bool ChromiumInstalled => Probe.Value;

    /// <summary>Whether the browser scenarios run at all: both are there, or this is CI, where the fixture fails instead.</summary>
    public static bool CanRun => Decide(ChromiumInstalled, DockerAvailability.IsAvailable, DockerAvailability.OnContinuousIntegration) is not BrowserGate.Skip;

    /// <summary>Fails loudly when CI has no browser or no Docker, so that no run can be green without having run.</summary>
    public static void ThrowIfMissingOnContinuousIntegration() =>
        ThrowIfMissing(ChromiumInstalled, DockerAvailability.IsAvailable, DockerAvailability.OnContinuousIntegration);

    /// <summary>The same rule against the facts rather than against the machine, so the CI branch is assertable without being on CI.</summary>
    /// <param name="chromiumInstalled">Whether this version's Chromium is on disk.</param>
    /// <param name="dockerAvailable">Whether a Docker daemon answers.</param>
    /// <param name="onContinuousIntegration">Whether this run is on GitHub Actions.</param>
    internal static void ThrowIfMissing(bool chromiumInstalled, bool dockerAvailable, bool onContinuousIntegration)
    {
        if (Decide(chromiumInstalled, dockerAvailable, onContinuousIntegration) is BrowserGate.Throw)
        {
            throw new InvalidOperationException(
                "This run is on GitHub Actions and " + (chromiumInstalled ? "Docker is not available" : "Playwright's Chromium is not installed") + ", so the Wolverine browser suite cannot start. A skipped browser suite reported as a pass is worse "
                + "than a failure, so this is a failure. CI installs the browser through the build's Browsers target, which Test depends on: check that step rather than this one.");
        }
    }

    private static bool ChromiumIsInstalled()
    {
        try
        {
            using IPlaywright playwright = Playwright.CreateAsync().GetAwaiter().GetResult();

            string path = playwright.Chromium.ExecutablePath;

            return path.Length > 0 && File.Exists(path);
        }
        catch (PlaywrightException)
        {
            // The driver itself would not start: "no browser", which is the same skip locally and the same failure on CI.
            return false;
        }
    }
}

/// <summary>A fact that drives a real browser against the Wolverine sample, and skips with a reason when Chromium or Docker is missing. Never skips on CI: see <see cref="BrowserAvailability" />.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class BrowserFactAttribute : FactAttribute
{
    /// <summary>Wires up xunit's conditional skip against the probe.</summary>
    /// <param name="sourceFilePath">Supplied by the compiler; xunit uses it to locate the test.</param>
    /// <param name="sourceLineNumber">Supplied by the compiler; xunit uses it to locate the test.</param>
    public BrowserFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = BrowserAvailability.SkipReason;
        SkipType = typeof(BrowserAvailability);
        SkipUnless = nameof(BrowserAvailability.CanRun);
    }
}
