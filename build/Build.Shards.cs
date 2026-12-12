using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Fallout.Common;
using Fallout.Common.IO;
using Fallout.Solutions;

using Serilog;

using Project = Fallout.Solutions.Project;

/// <summary>
/// The shards: the one table that says which test projects, and which of a project's tests, one CI job runs.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> <c>Test</c> runs ten projects one after another, and three of them are most of the time (the Kafka, Marten
/// and Postgres integration suites). Each CI workflow therefore runs <c>dotnet fallout Test --shard &lt;name&gt;</c> as one
/// job per shard, side by side. Nothing about what a test does changes, and a run without <c>--shard</c> (<c>publish.yml</c>,
/// a local <c>.\build.ps1 Test</c>) runs all ten projects with no filter, exactly as before.
/// </para>
/// <para>
/// <b>One table, one function.</b> <see cref="TestShards"/> is the table and <see cref="ComputeTestPlan"/> the one pure
/// function that turns it into "what does this run execute": <c>ITest.TestProjects</c>, each project's filter,
/// <see cref="NpgsqlPass"/>, <see cref="Browsers"/>, <c>TestPlan</c> and the workflow generator
/// (<c>ShardedGitHubActionsAttribute</c>) all read it, and nothing else decides.
/// </para>
/// <para>
/// <b>The split is exhaustive by construction.</b> A namespace entry becomes the VSTest filter
/// <c>FullyQualifiedName~&lt;namespace&gt;.</c>; the entry of the same project without a namespace is its <em>rest</em>,
/// computed as the negation of every namespace entry the table has for that project, never written by hand. A new
/// namespace therefore lands in the rest shard until someone moves it. <see cref="ValidateShardTable"/> runs on every
/// run, shard or not, and a filter that selects nothing fails the run afterwards (<see cref="AssertPlanProducedResults"/>).
/// </para>
/// </remarks>
partial class Build
{
    /// <summary>A test project in a shard: all of it, or (with a namespace) one namespace of it, or (a split project's entry without one) the rest.</summary>
    internal sealed record ShardEntry(string Project, string Namespace = null);

    /// <summary>A shard: a name and the entries one job runs.</summary>
    internal sealed record TestShard(string Name, ShardEntry[] Entries);

    /// <summary>Which of the two test passes an entry belongs to.</summary>
    internal enum TestPass
    {
        /// <summary>The whole-solution pass: Restore, Compile and Test at the floors (and at whatever Marten was asked for).</summary>
        Solution,

        /// <summary>The Npgsql pass over <c>data-studio-postgres.slnf</c> (Build.Npgsql.cs).</summary>
        Npgsql,
    }

    /// <summary>One project a run executes: the shard it is for, its VSTest filter (<see langword="null"/> for all of it) and its pass.</summary>
    internal sealed record TestPlanEntry(string Shard, string Project, string Filter, TestPass Pass);

    /// <summary>
    /// The shard table. Moving it is a reviewed change: <c>WorkflowGenerationTests</c> compares its names with a list of its own and with
    /// <c>build.yml</c>'s jobs, and the generated workflows have one job per shard, in this order.
    /// </summary>
    /// <remarks>
    /// The Marten suite is three shards because CI measured (pull request 203) that <c>marten-rest</c> was the longest job: its <c>Browser</c> namespace
    /// disables parallelization, so it ran alone after everything else, for the last third of the job.
    /// </remarks>
    internal static readonly TestShard[] TestShards =
    [
        new("fast",
        [
            new("DataStudio.Tests"),
            new("DataStudio.Postgres.Tests"),
            new("DataStudio.Marten.Tests"),
            new("DataStudio.Sqlite.Tests"),
            new("DataStudio.Fisher.Tests"),
            new("DataStudio.Kafka.Tests"),
            new("DataStudio.Kafka.Wolverine.Tests"),
        ]),
        new("marten-health", [new("DataStudio.Marten.Integration.Tests", "DataStudio.Marten.Integration.Tests.Health")]),
        new("marten-browser", [new("DataStudio.Marten.Integration.Tests", "DataStudio.Marten.Integration.Tests.Browser")]),
        new("marten-rest", [new("DataStudio.Marten.Integration.Tests")]),
        new("postgres-query", [new("DataStudio.Postgres.Integration.Tests", "DataStudio.Postgres.Integration.Tests.Query")]),
        new("postgres-rest", [new("DataStudio.Postgres.Integration.Tests")]),
        new("kafka-wire", [new("DataStudio.Kafka.Integration.Tests", "DataStudio.Kafka.Integration.Tests.Wire")]),
        new("kafka-rest", [new("DataStudio.Kafka.Integration.Tests")]),
    ];

    static readonly Regex ShardName = new("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant);

    const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    [Parameter("Run only this shard of the test projects (see TestPlan for the table, build/Build.Shards.cs): its projects, " +
               "each with the shard's filter. Without it Test runs all ten projects with no filter. CI runs one job per shard.")]
    readonly string Shard;

    /// <summary>
    /// What a run executes, in table order: for a shard, its entries with their filters; for no shard (<see langword="null"/>), every
    /// project once with no filter. An entry is in the whole-solution pass (<see cref="WholePassNeeded"/>: always, unless
    /// <paramref name="skipFloorIdentical"/> and no moved switch reaches the project), and also in the Npgsql pass when that pass exists
    /// (<paramref name="npgsqlTestProjects"/> is not <see langword="null"/>) and the project is one of its test projects.
    /// </summary>
    /// <remarks>
    /// The one place that decides this, for a run and for the workflow generator. Pure: it reads the table and its arguments, and nothing else.
    /// With <paramref name="skipFloorIdentical"/> off it is what CI-SHARD-1 computed.
    /// </remarks>
    /// <param name="reach">The names of the switches (<see cref="VersionSwitches"/>) that reach a test project in the whole-solution pass.</param>
    /// <param name="moved">The names of the switches moved off their floor.</param>
    internal static IReadOnlyList<TestPlanEntry> ComputeTestPlan(
        IReadOnlyList<TestShard> table,
        string shard,
        IReadOnlyCollection<string> npgsqlTestProjects,
        bool skipFloorIdentical,
        Func<string, IReadOnlySet<string>> reach,
        IReadOnlySet<string> moved)
    {
        var selected = shard == null ? table : [table.Single(x => x.Name == shard)];
        var plan = new List<TestPlanEntry>();

        foreach (var candidate in selected)
        {
            foreach (var entry in candidate.Entries)
            {
                var filter = shard == null ? null : FilterOf(table, entry);

                // Without a shard a split project is in the table more than once, and a run is one entry of it.
                if (shard == null && plan.Any(x => x.Project == entry.Project))
                {
                    continue;
                }

                if (WholePassNeeded(entry.Project, skipFloorIdentical, reach, moved))
                {
                    plan.Add(new TestPlanEntry(shard, entry.Project, filter, TestPass.Solution));
                }

                if (npgsqlTestProjects?.Contains(entry.Project) == true)
                {
                    plan.Add(new TestPlanEntry(shard, entry.Project, filter, TestPass.Npgsql));
                }
            }
        }

        return plan;
    }

    /// <summary>
    /// Whether a test project's whole-solution pass is in the plan: always, unless the run skips what is floor-identical, at least one switch is moved
    /// and none of the switches that reach the project is (its packages are then the floor run's, which <c>build.yml</c> has run). A run that moves
    /// nothing is the floor run, and runs everything.
    /// </summary>
    internal static bool WholePassNeeded(string project, bool skipFloorIdentical, Func<string, IReadOnlySet<string>> reach, IReadOnlySet<string> moved) =>
        !skipFloorIdentical || moved.Count == 0 || reach(project).Any(moved.Contains);

    /// <summary>
    /// The VSTest filter of one entry: <see langword="null"/> for a project that is whole; <c>FullyQualifiedName~ns.</c> for a namespace
    /// entry; for the rest entry of a split project the negation of every namespace entry of that project.
    /// </summary>
    internal static string FilterOf(IReadOnlyList<TestShard> table, ShardEntry entry)
    {
        if (entry.Namespace != null)
        {
            return $"FullyQualifiedName~{entry.Namespace}.";
        }

        var namespaces = table.SelectMany(x => x.Entries)
            .Where(x => x.Project == entry.Project && x.Namespace != null)
            .Select(x => $"FullyQualifiedName!~{x.Namespace}.")
            .ToList();

        return namespaces.Count == 0 ? null : string.Join('&', namespaces);
    }

    /// <summary>What is wrong with the table, one sentence each; empty when it is sound. Pure.</summary>
    internal static IReadOnlyList<string> ValidateShardTable(IReadOnlyList<TestShard> table, IReadOnlyCollection<string> solutionTestProjects)
    {
        var problems = new List<string>();

        foreach (var name in table.Select(x => x.Name).GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key))
        {
            problems.Add($"the shard name '{name}' is used more than once");
        }

        foreach (var shard in table)
        {
            if (shard.Name is null || !ShardName.IsMatch(shard.Name))
            {
                problems.Add($"the shard name '{shard.Name}' does not match {ShardName}");
            }

            if (shard.Entries.Length == 0)
            {
                problems.Add($"shard '{shard.Name}' has no entry");
            }

            foreach (var duplicate in shard.Entries.GroupBy(x => x.Project).Where(x => x.Count() > 1))
            {
                problems.Add($"shard '{shard.Name}' lists project '{duplicate.Key}' more than once; a split project's entries are in shards of their own");
            }
        }

        var byProject = table
            .SelectMany(shard => shard.Entries.Select(entry => (Shard: shard.Name, Entry: entry)))
            .GroupBy(x => x.Entry.Project)
            .ToList();

        foreach (var project in byProject)
        {
            var entries = project.ToList();

            if (entries.Count == 1)
            {
                if (entries[0].Entry.Namespace != null)
                {
                    problems.Add($"project '{project.Key}' is in shard '{entries[0].Shard}' with a namespace, and nowhere else: " +
                                 "a project is either whole in one shard or split with exactly one rest entry (no namespace), so part of it would never run");
                }

                continue;
            }

            var rest = entries.Where(x => x.Entry.Namespace == null).ToList();

            if (rest.Count != 1)
            {
                problems.Add($"project '{project.Key}' is split over {entries.Count} entries and has {rest.Count} without a namespace; " +
                             "a split project has exactly one rest entry, which runs whatever the namespaces do not");
            }

            foreach (var entry in entries.Where(x => x.Entry.Namespace != null))
            {
                if (string.IsNullOrWhiteSpace(entry.Entry.Namespace))
                {
                    problems.Add($"project '{project.Key}' has an entry in shard '{entry.Shard}' with an empty namespace");
                }
            }

            var namespaces = entries.Where(x => !string.IsNullOrWhiteSpace(x.Entry.Namespace)).Select(x => x.Entry.Namespace).Distinct().ToList();

            foreach (var outer in namespaces)
            {
                foreach (var inner in namespaces.Where(x => x.StartsWith(outer + ".", StringComparison.Ordinal)))
                {
                    problems.Add($"project '{project.Key}' has the namespace '{inner}' inside the namespace '{outer}': both filters would select its tests, so they would run in two shards");
                }
            }

            foreach (var duplicate in entries.Where(x => x.Entry.Namespace != null).GroupBy(x => x.Entry.Namespace).Where(x => x.Count() > 1))
            {
                problems.Add($"project '{project.Key}' lists the namespace '{duplicate.Key}' more than once");
            }

            foreach (var duplicate in entries.GroupBy(x => x.Shard).Where(x => x.Count() > 1))
            {
                problems.Add($"project '{project.Key}' has {duplicate.Count()} entries in shard '{duplicate.Key}'; each entry of a split project is in a shard of its own");
            }
        }

        foreach (var project in solutionTestProjects.Where(x => byProject.All(y => y.Key != x)).Order(StringComparer.Ordinal))
        {
            problems.Add($"the solution's test project '{project}' is in no shard, so no CI job would run it");
        }

        foreach (var project in byProject.Select(x => x.Key).Where(x => !solutionTestProjects.Contains(x)).Order(StringComparer.Ordinal))
        {
            problems.Add($"the table names project '{project}', which the solution does not have as a test project");
        }

        return problems;
    }

    /// <summary>The shard table checked against the solution and <c>--shard</c> checked against the table: called from <c>OnBuildInitialized</c>, so it fails before anything is restored.</summary>
    void ValidateShards()
    {
        var problems = ValidateShardTable(TestShards, Solution.GetAllProjects("*.Tests").Select(x => x.Name).ToList());

        Assert.True(problems.Count == 0,
            "build/Build.Shards.cs is not sound:" + string.Concat(problems.Select(x => Environment.NewLine + "  - " + x)));

        if (Shard != null)
        {
            Assert.True(TestShards.Any(x => x.Name == Shard),
                $"--shard '{Shard}' is not a shard. The shards are: {string.Join(", ", TestShards.Select(x => x.Name))}.");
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

    /// <summary>What this run executes (<see cref="ComputeTestPlan"/> with this run's <c>--shard</c> and Npgsql pass), computed once.</summary>
    IReadOnlyList<TestPlanEntry> RunPlan => runPlan ??=
        ComputeTestPlan(TestShards, Shard, NpgsqlPassTestProjectNames(), SkipFloorIdentical, ReachOfProject, MovedSwitches);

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
            var names = Shard == null ? TestShards.Select(x => x.Name).ToList() : [Shard];

            foreach (var name in names)
            {
                var plan = ComputeTestPlan(TestShards, name, NpgsqlPassTestProjectNames(), SkipFloorIdentical, ReachOfProject, MovedSwitches);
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
