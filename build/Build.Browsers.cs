using System.Linq;

using DataStudio.Ci;

using Fallout.Common;
using Fallout.Common.CI.GitHubActions;
using Fallout.Common.IO;
using Fallout.Common.Tooling;
using Fallout.Components;

using Serilog;

/// <summary>
/// The Playwright browser install (D19). Kept in its own partial so <c>Build.cs</c> stays the
/// version-and-release file and this stays the one place that knows how the browser suite is provisioned.
/// </summary>
partial class Build
{
    [Parameter("Install the Playwright browsers before Test. Implied on GitHub Actions.")]
    readonly bool Playwright;

    /// <summary>
    /// Local runs install browsers only when asked; CI always does; and asking for this target by name is
    /// asking for it.
    /// </summary>
    /// <remarks>
    /// This is the build-side half of D19. The test-side half is the opposite rule: locally the browser
    /// suite <em>skips with a reason</em> when Chromium is missing, on CI it <em>throws</em>. Together they
    /// mean a developer never pays a 150 MB download for `dotnet fallout Test`, and CI can never report a
    /// green run whose browser tests silently did not happen.
    ///
    /// The third clause is why `dotnet fallout Browsers` does what it says. Without it the condition was
    /// only `Playwright || CI`, so the command AGENTS.md documents as "just the Chromium install" - and
    /// the command the test suite's skip reason has to name - printed
    /// `Skipped // OnlyWhen: ShouldInstallBrowsers` and installed nothing. A documented command that
    /// silently does nothing is the same failure the skip/throw rule above exists to prevent, one layer
    /// up. `--playwright` is still what turns the install on when the invoked target is `Test`.
    ///
    /// A fourth condition, from CI-SHARD-1: only a run whose plan (TestShards.cs) holds a project that references
    /// Microsoft.Playwright installs Chromium. Without `--shard` the plan is every test project, so that is always true; a Kafka
    /// shard has no browser test and does not pay for the install. Asking for `Browsers` by name with a shard that has no such
    /// project therefore installs nothing, and says so as a skipped target.
    /// </remarks>
    bool ShouldInstallBrowsers =>
        (Playwright
         || GitHubActions.Instance != null
         || InvokedTargets.Any(x => x.Name == nameof(Browsers)))
        && PlaywrightProjectOf(RunPlan) != null;

    /// <summary>
    /// Where the Playwright CLI bootstrapper lands. Microsoft.Playwright emits <c>playwright.ps1</c> into
    /// the referencing project's output directory at build time, so this path only exists after Compile. It is
    /// the script of <c>DataStudio.Marten.Integration.Tests</c> when the plan holds it, otherwise of the first project of the plan
    /// that references Microsoft.Playwright (<see cref="PlaywrightProjectOf"/>): a shard has only some of the projects.
    /// </summary>
    AbsolutePath PlaywrightScript =>
        TestsDirectory / PlaywrightProjectOf(RunPlan).Name / "bin" /
        ((IHasConfiguration)this).Configuration / "net10.0" / "playwright.ps1";

    Target Browsers => _ => _
        .Description("Installs the Chromium build the browser test suite drives")
        .DependsOn<ICompile>()
        .OnlyWhenDynamic(() => ShouldInstallBrowsers)
        .Executes(() =>
        {
            Assert.True(PlaywrightScript.FileExists(),
                $"'{PlaywrightScript}' does not exist. Microsoft.Playwright writes it into the test " +
                "project's output directory during build, so Compile has to run before Browsers - run " +
                "`dotnet fallout Test --playwright` (or Browsers on its own, which depends on Compile) " +
                "rather than invoking this target against a clean tree.");

            // pwsh, not powershell: playwright.ps1 is a PowerShell 7 script and Windows PowerShell 5.1
            // cannot run it. pwsh is on the GitHub runners and on this project's development machines.
            //
            // The command line is written out in full rather than composed from an `arguments`
            // variable, because Fallout's argument handling quotes every interpolation hole that contains
            // a space: `$"... {arguments}"` with arguments = "install chromium" reaches pwsh as the single
            // token "install chromium" and the Playwright CLI answers `unknown command 'install chromium'`.
            // Literal text in the format string is passed through word by word, which is what is wanted.
            //
            // No --with-deps, on CI as anywhere. It installs the Linux packages headless Chromium needs through apt, and on the
            // GitHub runner image every shared library Chromium loads is already there: it adds fonts, nothing else, while apt
            // stalls now and then (in 4 of 23 sampled runs: 31 s, 1:37, 2:27 and 8:50, once a Chromium install of 9:09 in a
            // 56-minute run). A runner image that loses a library shows as a failed browser suite, since on CI a missing
            // browser throws (D19) - and then --with-deps comes back. Chromium only: the suite drives one browser, and pulling
            // Firefox and WebKit as well would triple the download for nothing.
            Log.Information("Installing Playwright browsers from {Script}", PlaywrightScript);

            var process = ProcessTasks.StartProcess("pwsh", $"-NoProfile -File \"{PlaywrightScript}\" install chromium");

            process.AssertWaitForExit().AssertZeroExitCode();
        });

    /// <summary>
    /// Test depends on Browsers so that the one command anybody runs is enough.
    /// </summary>
    /// <remarks>
    /// <c>Inherit&lt;ITest&gt;()</c> keeps every bit of the component's own definition - the TRX and
    /// GitHub Actions loggers, the results directory, the produced artifacts - and only adds the
    /// dependency. Writing the target out by hand instead would silently drop the reporting.
    ///
    /// The two actions around it are CI-SHARD-1's. Before: the TRX files this run will write are deleted, so a file an earlier run
    /// left cannot pass for this run's. After: every project of the whole-solution pass must have written a TRX with a result in it,
    /// because `dotnet test --filter` exits 0 when no test matches (the guard is in Build.Shards.cs). A run that failed never reaches the second.
    /// </remarks>
    Target ITest.Test => _ => _
        .DependsOn(Browsers)
        .Executes(() => DeleteStaleResults(RunPlan.Where(x => x.Pass == TestPass.Solution)))
        .Inherit<ITest>()
        .Executes(() => AssertPlanProducedResults(RunPlan.Where(x => x.Pass == TestPass.Solution)));
}
