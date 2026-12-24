using System.Runtime.CompilerServices;

using Microsoft.Playwright;

namespace DataStudio.Tests.Browser;

/// <summary>What the browser suite does when Chromium is not installed.</summary>
public enum BrowserGate
{
    /// <summary>Chromium is there; the scenarios run.</summary>
    Run,

    /// <summary>It is not, and this is a developer's machine: skip, and say how to install it.</summary>
    Skip,

    /// <summary>It is not, and this is CI: fail, because a green run that did not run is a lie.</summary>
    Throw,
}

/// <summary>What a suite says about itself to the shared gate: one line per suite, in its <c>Browser/</c> folder.</summary>
/// <param name="Name">What the skip and failure messages call the suite, such as <c>SQLite</c>.</param>
/// <param name="Project">The test project's folder under <c>tests/</c>, where the install script lands.</param>
internal sealed record BrowserSuiteDescription(string Name, string Project)
{
    /// <summary>The Docker daemon the suite's sample needs, or <see langword="null" /> for a suite that needs none.</summary>
    public DockerGate? Docker { get; init; }
}

/// <summary>The project's <c>DockerAvailability</c>, as the shared gate asks it.</summary>
/// <param name="IsAvailable">Whether the Docker-backed tests should run: always true on CI, where a missing daemon fails instead.</param>
/// <param name="ThrowIfMissingOnContinuousIntegration">Fails loudly when CI has no Docker.</param>
internal sealed record DockerGate(Func<bool> IsAvailable, Action ThrowIfMissingOnContinuousIntegration);

/// <summary>
/// Whether there is a Playwright Chromium to drive — and what to do when there is not (D19).
/// </summary>
/// <remarks>
/// <para>
/// The rule is asymmetric, and it is deliberately the same one <c>DockerAvailability</c> states
/// for a container. <b>Locally</b> a missing browser is a skip whose reason carries the exact
/// command that installs it: a developer must not pay a 150 MB Chromium download for
/// <c>dotnet fallout Test</c>, and failing their run for a tool they were never asked to install is
/// hostile. <b>On CI</b> a missing browser is a failure, because the whole value of these suites is that they
/// run — a run that silently skipped its browser tests and reported green is worse than a red one.
/// </para>
/// <para>
/// <b>The command in the reason is the one that works.</b> <c>Browsers</c> is
/// <c>OnlyWhenDynamic(() =&gt; ShouldInstallBrowsers)</c>, and <c>Build.Browsers.cs</c> also runs the target
/// when it is the one that was asked for by name, so both <c>dotnet fallout Browsers</c> and
/// <c>dotnet fallout Test --playwright</c> install; the switch is still what turns the install on when
/// <c>Test</c> is the invoked target.
/// </para>
/// <para>
/// <b>The probe is the bundled executable's path, not a launch.</b> <c>Playwright.CreateAsync()</c> only
/// starts the node driver that ships in the package and is therefore always present after a build;
/// <see cref="IBrowserType.ExecutablePath" /> is then where Playwright expects this exact version's
/// Chromium, and <c>File.Exists</c> answers the real question without paying for a browser start. It
/// runs once per process and the answer is cached.
/// </para>
/// <para>
/// <b>One gate, compiled into every suite.</b> Each suite's <c>Browser/</c> folder completes this class with its
/// <c>Suite</c>: its name, its folder and whether its sample needs Docker.
/// </para>
/// </remarks>
public static partial class BrowserAvailability
{
    /// <summary>The command that installs the browser the suites drive.</summary>
    public const string InstallCommand = "dotnet fallout Browsers";

    private static readonly Lazy<bool> Probe = new(ChromiumIsInstalled, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The same install without the orchestrator, for a machine that has only the SDK.</summary>
    public static string RawInstallCommand =>
        "pwsh -NoProfile -File tests/" + Suite.Project + "/bin/Debug/net10.0/playwright.ps1 install chromium";

    /// <summary>
    /// Why a browser scenario skipped. It names everything a scenario needs, because one skip reason has to cover every gate: a suite whose sample runs on Docker is skipped for either.
    /// </summary>
    public static string SkipReason =>
        (Suite.Docker is null
            ? "The " + Suite.Name + " browser suite needs Playwright's Chromium. Install it with `"
            : "The " + Suite.Name + " browser suite needs Docker and Playwright's Chromium. Start Docker Desktop (or the daemon) so that `docker info` succeeds, and install the browser with `")
        + InstallCommand + "` (or `dotnet fallout Test --playwright`, which installs it and then runs everything). Without the orchestrator: `" + RawInstallCommand + "`.";

    /// <summary>Whether this run is on GitHub Actions.</summary>
    public static bool OnContinuousIntegration =>
        string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether this version's Chromium is on disk.</summary>
    public static bool ChromiumInstalled => Probe.Value;

    /// <summary>
    /// Whether the browser scenarios run at all: every gate of this suite, so that a machine without Docker skips for
    /// the reason it actually has rather than failing inside a fixture.
    /// </summary>
    public static bool CanRun =>
        (Suite.Docker is null || Suite.Docker.IsAvailable())
        && Decide(ChromiumInstalled, OnContinuousIntegration) is not BrowserGate.Skip;

    /// <summary>The decision, as a function of the two facts it is made from.</summary>
    /// <param name="chromiumInstalled">Whether this version's Chromium is on disk.</param>
    /// <param name="onContinuousIntegration">Whether this run is on GitHub Actions.</param>
    /// <remarks>
    /// Separated from the environment so that both branches can be asserted by a test that changes
    /// nothing about the machine it runs on. A gate whose CI branch is only ever exercised on CI is a
    /// gate nobody has checked.
    /// </remarks>
    public static BrowserGate Decide(bool chromiumInstalled, bool onContinuousIntegration) =>
        chromiumInstalled ? BrowserGate.Run
        : onContinuousIntegration ? BrowserGate.Throw
        : BrowserGate.Skip;

    /// <summary>Fails loudly when CI has no browser, or no Docker the suite needs, so that no run can be green without having run.</summary>
    public static void ThrowIfMissingOnContinuousIntegration()
    {
        Suite.Docker?.ThrowIfMissingOnContinuousIntegration();
        ThrowIfMissing(ChromiumInstalled, OnContinuousIntegration);
    }

    /// <summary>
    /// The same rule against two facts rather than against the machine, so the CI branch — the one that
    /// by definition never runs on a developer's box — is assertable without setting a process-wide
    /// environment variable that every other test in the run shares.
    /// </summary>
    /// <param name="chromiumInstalled">Whether this version's Chromium is on disk.</param>
    /// <param name="onContinuousIntegration">Whether this run is on GitHub Actions.</param>
    internal static void ThrowIfMissing(bool chromiumInstalled, bool onContinuousIntegration)
    {
        if (Decide(chromiumInstalled, onContinuousIntegration) is BrowserGate.Throw)
        {
            throw new InvalidOperationException(
                "This run is on GitHub Actions and Playwright's Chromium is not installed, so the " + Suite.Name + " browser "
                + "suite cannot start. A skipped browser suite reported as a pass is worse than a failure, "
                + "so this is a failure. CI installs the browser through the build's Browsers target, "
                + "which Test depends on — check that step rather than this one.");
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
            // The driver itself would not start. Treated as "no browser", which routes to the same skip
            // locally and the same failure on CI.
            return false;
        }
    }
}

/// <summary>
/// A fact that drives a real browser against a real sample host, and skips with a reason when Chromium, or the Docker daemon the suite needs, is missing. Never skips on CI —
/// see <see cref="BrowserAvailability" />.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class BrowserFactAttribute : FactAttribute
{
    /// <summary>Wires up xunit's conditional skip against the probes.</summary>
    /// <param name="sourceFilePath">Supplied by the compiler; xunit uses it to locate the test.</param>
    /// <param name="sourceLineNumber">Supplied by the compiler; xunit uses it to locate the test.</param>
    public BrowserFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = BrowserAvailability.SkipReason;
        SkipType = typeof(BrowserAvailability);
        SkipUnless = nameof(BrowserAvailability.CanRun);
    }
}
