using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using DataStudio.Ci;

using Fallout.Common;
using Fallout.Common.IO;
using Fallout.Solutions;

using Serilog;

using Project = Fallout.Solutions.Project;

/// <summary>
/// The shards, as the build runs them: <c>--shard</c>, the start-up checks, the plan of this run, the TRX guard and the <c>TestPlan</c> target.
/// </summary>
/// <remarks>
/// The table and the pure functions over it (<c>ComputeTestPlan</c>, the filters, <c>Validate</c>) are in <c>TestShards.cs</c>, which uses nothing of Fallout and is
/// compiled into <c>DataStudio.Marten.Tests</c> too; this file is what needs the build. <c>Test</c> runs ten projects one after another and three of them are most of the
/// time, so each CI workflow runs <c>dotnet fallout Test --shard &lt;name&gt;</c> as one job per shard; a run without <c>--shard</c> (<c>publish.yml</c>, a local
/// <c>.\build.ps1 Test</c>) runs all ten projects with no filter. A filter that selects nothing fails the run afterwards (<see cref="AssertPlanProducedResults"/>).
/// </remarks>
partial class Build
{
    const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    [Parameter("Run only this shard of the test projects (see TestPlan for the table, build/TestShards.cs): its projects, " +
               "each with the shard's filter. Without it Test runs all ten projects with no filter. CI runs one job per shard.")]
    readonly string Shard;

    /// <summary>The shard table checked against the solution and <c>--shard</c> checked against the table: called from <c>OnBuildInitialized</c>, so it fails before anything is restored.</summary>
    void ValidateShards()
    {
        var problems = TestShards.Validate(TestShards.Table, Solution.GetAllProjects("*.Tests").Select(x => x.Name).ToList());

        Assert.True(problems.Count == 0,
            "build/TestShards.cs is not sound:" + string.Concat(problems.Select(x => Environment.NewLine + "  - " + x)));

        if (Shard != null)
        {
            Assert.True(TestShards.Table.Any(x => x.Name == Shard),
                $"--shard '{Shard}' is not a shard. The shards are: {string.Join(", ", TestShards.Table.Select(x => x.Name))}.");
        }

        // Never a green run that ran nothing: with --skip-floor-identical, a plan with nothing in it is refused here, before anything is restored.
        // A run that moves no version is the floor run, and the flag changes nothing: it is said, and everything runs.
        if (SkipFloorIdentical && MovedSwitches.Count == 0)
        {
            Log.Warning("--skip-floor-identical with every version at its floor: nothing is moved, so this is the floor run and every test project runs");
        }
        else if (SkipFloorIdentical)
        {
            Assert.True(RunPlan.Count > 0,
                $"--skip-floor-identical leaves nothing to run for {(Shard == null ? "this run (every shard)" : $"shard '{Shard}'")}: nothing differs from the floor run " +
                $"(build.yml) at the versions asked for ({string.Join(", ", ResolvedSwitchVersions.Select(x => $"{x.Key} {x.Value.Resolved}{(x.Value.Resolved == x.Value.Floor ? " = floor" : " moved")}"))}). " +
                "The workflow generator emits no job for such a shard; drop the flag, or ask for a version off its floor.");

            foreach (var (project, reason) in FloorIdenticalSkips(Shard))
            {
                Log.Information("Skipped {Project}: {Reason}", project, reason);
            }
        }

        Log.Information("Shard {Shard}: {Projects}", Shard ?? "(none: every test project, no filter)",
            string.Join(", ", RunPlan.Where(x => x.Pass == TestPass.Solution).Select(x => x.Project)));
    }

    IReadOnlyList<TestPlanEntry> runPlan;

    /// <summary>What this run executes (<see cref="TestShards.ComputeTestPlan"/> with this run's <c>--shard</c> and Npgsql pass), computed once.</summary>
    IReadOnlyList<TestPlanEntry> RunPlan => runPlan ??=
        TestShards.ComputeTestPlan(TestShards.Table, Shard, NpgsqlPassTestProjectNames(), SkipFloorIdentical, ReachOfProject, MovedSwitches);

    /// <summary>The whole-solution pass's entry for <paramref name="project"/>, or <see langword="null"/> when this run does not run it.</summary>
    TestPlanEntry SolutionEntryOf(string project) =>
        RunPlan.FirstOrDefault(x => x.Pass == TestPass.Solution && x.Project == project);

    /// <summary>
    /// The first project of <paramref name="plan"/>, in either pass, that references Microsoft.Playwright, <c>DataStudio.Marten.Integration.Tests</c> first when the plan holds it.
    /// Either pass: a Postgres shard of the latest leg has only Npgsql-pass entries, and its browser tests still need Chromium.
    /// </summary>
    Project PlaywrightProjectOf(IEnumerable<TestPlanEntry> plan)
    {
        var names = plan.Select(x => x.Project).Distinct().ToList();
        var projects = names
            .Select(name => Solution.GetAllProjects(name).FirstOrDefault(x => x.Name == name))
            .Where(x => x != null && x.HasPackageReference("Microsoft.Playwright"))
            .ToList();

        return projects.FirstOrDefault(x => x.Name == "DataStudio.Marten.Integration.Tests") ?? projects.FirstOrDefault();
    }

    string TrxNameOf(TestPlanEntry entry) =>
        entry.Pass == TestPass.Solution ? $"{entry.Project}.trx" : $"{entry.Project}.npgsql-{ResolvedNpgsqlVersion}.trx";

    /// <summary>Deletes the TRX files <paramref name="entries"/> will write, so a file left by an earlier run cannot satisfy <see cref="AssertPlanProducedResults"/>.</summary>
    void DeleteStaleResults(IEnumerable<TestPlanEntry> entries)
    {
        foreach (var entry in entries)
        {
            var file = ((Fallout.Components.ITest)this).TestResultDirectory / TrxNameOf(entry);

            if (file.FileExists())
            {
                file.DeleteFile();
            }
        }
    }

    /// <summary>
    /// <c>dotnet test --filter</c> exits 0 when no test matches, so a filter that selects nothing (a renamed namespace, a typo) would be a
    /// green shard that tested nothing. After the run, every entry's TRX must exist and hold at least one result of any outcome: a test
    /// skipped for want of Docker still counts, because it was selected. A run that already failed never gets here and keeps its own failure.
    /// </summary>
    void AssertPlanProducedResults(IEnumerable<TestPlanEntry> entries)
    {
        var results = ((Fallout.Components.ITest)this).TestResultDirectory;
        var problems = new List<string>();

        foreach (var entry in entries)
        {
            var file = results / TrxNameOf(entry);
            var what = $"shard '{entry.Shard ?? "(none)"}', project '{entry.Project}', filter '{entry.Filter ?? "all"}'";

            if (!file.FileExists())
            {
                problems.Add($"{what}: {file.Name} was not written, so the project ran no test");
            }
            else if (CountTrxResults(file) == 0)
            {
                problems.Add($"{what}: {file.Name} holds no test result, so the filter selected nothing");
            }
        }

        Assert.True(problems.Count == 0,
            "A test run selected no test, which dotnet test reports as success:" + string.Concat(problems.Select(x => Environment.NewLine + "  - " + x)));
    }

    /// <summary>The number of <c>UnitTestResult</c> elements in a TRX file, of any outcome.</summary>
    static int CountTrxResults(AbsolutePath file) =>
        XDocument.Load(file).Descendants(XName.Get("UnitTestResult", TrxNamespace)).Count();

    Target TestPlan => _ => _
        .Description("Prints what each shard runs (the project, its filter, its pass, and whether it installs Chromium) and runs nothing; --shard limits it to one")
        .Executes(() =>
        {
            var names = Shard == null ? TestShards.Table.Select(x => x.Name).ToList() : [Shard];

            foreach (var name in names)
            {
                var plan = TestShards.ComputeTestPlan(TestShards.Table, name, NpgsqlPassTestProjectNames(), SkipFloorIdentical, ReachOfProject, MovedSwitches);
                var chromium = PlaywrightProjectOf(plan) != null ? "chromium" : "no chromium";

                foreach (var entry in plan)
                {
                    Log.Information("{Shard,-15} {Project,-42} {Filter} | {Pass} | {Chromium}",
                        entry.Shard, entry.Project, entry.Filter ?? "all", entry.Pass == TestPass.Solution ? "solution" : $"npgsql {ResolvedNpgsqlVersion}", chromium);
                }

                foreach (var (project, reason) in FloorIdenticalSkips(name))
                {
                    Log.Information("{Shard,-15} {Project,-42} SKIPPED | {Reason}", name, project, reason);
                }
            }
        });
}
