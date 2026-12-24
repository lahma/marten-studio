#nullable enable

using System.Text.RegularExpressions;

// This file and VersionSwitches.cs are the pure part of the CI plan: what a test run, and so a CI job, executes. They use nothing of Fallout
// or Serilog, so that the build project (build/_build.csproj) and tests/DataStudio.Marten.Tests both compile them from here, and
// TestShardPlanTests can call them. The usings System, System.Collections.Generic, System.IO and System.Linq are not written: the test
// project has them as implicit usings (and an unnecessary one is an error there), the build project through build/GlobalUsings.cs.
namespace DataStudio.Ci;

/// <summary>A test project in a shard: all of it, or (with a namespace) one namespace of it, or (a split project's entry without one) the rest.</summary>
internal sealed record ShardEntry(string Project, string? Namespace = null);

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
internal sealed record TestPlanEntry(string? Shard, string Project, string? Filter, TestPass Pass);

/// <summary>
/// The shards: the one table that says which test projects, and which of a project's tests, one CI job runs.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> <c>Test</c> runs fourteen projects one after another, and three of them are most of the time (the Kafka, Marten
/// and Postgres integration suites). Each CI workflow therefore runs <c>dotnet fallout Test --shard &lt;name&gt;</c> as one
/// job per shard, side by side. Nothing about what a test does changes, and a run without <c>--shard</c> (<c>publish.yml</c>,
/// a local <c>.\build.ps1 Test</c>) runs all fourteen projects with no filter, exactly as before.
/// </para>
/// <para>
/// <b>One table, one function.</b> <see cref="Table"/> is the table and <see cref="ComputeTestPlan"/> the one pure
/// function that turns it into "what does this run execute": <c>ITest.TestProjects</c>, each project's filter, <c>NpgsqlPass</c>, <c>Browsers</c>, <c>TestPlan</c>
/// (all in the <c>Build.*.cs</c> files) and the workflow generator (<c>ShardedGitHubActionsAttribute</c>) all read it, and nothing else decides.
/// </para>
/// <para>
/// <b>The split is exhaustive by construction.</b> A namespace entry becomes the VSTest filter
/// <c>FullyQualifiedName~&lt;namespace&gt;.</c>; the entry of the same project without a namespace is its <em>rest</em>,
/// computed as the negation of every namespace entry the table has for that project, never written by hand. A new
/// namespace therefore lands in the rest shard until someone moves it. <see cref="Validate"/> runs on every
/// run, shard or not, and a filter that selects nothing fails the run afterwards (<c>AssertPlanProducedResults</c>).
/// </para>
/// </remarks>
internal static class TestShards
{
    /// <summary>
    /// The shard table. Moving it is a reviewed change: <c>WorkflowGenerationTests</c> compares its names with a list of its own and with
    /// <c>build.yml</c>'s jobs, and the generated workflows have one job per shard, in this order.
    /// </summary>
    /// <remarks>
    /// The Marten suite is three shards because CI measured (pull request 203) that <c>marten-rest</c> was the longest job: its <c>Browser</c> namespace
    /// disables parallelization, so it ran alone after everything else, for the last third of the job.
    /// </remarks>
    internal static readonly TestShard[] Table =
    [
        new("fast",
        [
            new("DataStudio.Tests"),
            new("DataStudio.Postgres.Tests"),
            new("DataStudio.Marten.Tests"),
            new("DataStudio.Sqlite.Tests"),
            new("DataStudio.Fisher.Tests"),
            new("DataStudio.Firebird.Tests"),
            new("DataStudio.Kafka.Tests"),
            new("DataStudio.Kafka.Wolverine.Tests"),
            new("DataStudio.Wolverine.Tests"),
        ]),
        new("marten-health", [new("DataStudio.Marten.Integration.Tests", "DataStudio.Marten.Integration.Tests.Health")]),
        new("marten-browser", [new("DataStudio.Marten.Integration.Tests", "DataStudio.Marten.Integration.Tests.Browser")]),
        new("marten-rest", [new("DataStudio.Marten.Integration.Tests")]),
        new("postgres-query", [new("DataStudio.Postgres.Integration.Tests", "DataStudio.Postgres.Integration.Tests.Query")]),
        new("postgres-rest", [new("DataStudio.Postgres.Integration.Tests")]),
        new("kafka-wire", [new("DataStudio.Kafka.Integration.Tests", "DataStudio.Kafka.Integration.Tests.Wire")]),
        new("kafka-rest", [new("DataStudio.Kafka.Integration.Tests")]),
        new("wolverine", [new("DataStudio.Wolverine.Integration.Tests")]),
        new("firebird", [new("DataStudio.Firebird.Integration.Tests")]),
    ];

    private static readonly Regex ShardName = new("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant);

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
    /// <param name="table">The shard table.</param>
    /// <param name="shard">The shard to plan, or <see langword="null"/> for the unsharded run.</param>
    /// <param name="npgsqlTestProjects">The test projects of the Npgsql pass, or <see langword="null"/> when the run has no such pass.</param>
    /// <param name="skipFloorIdentical">Whether to leave out what the floor run has run.</param>
    /// <param name="reach">The names of the switches (<see cref="VersionSwitches"/>) that reach a test project in the whole-solution pass.</param>
    /// <param name="moved">The names of the switches moved off their floor.</param>
    internal static IReadOnlyList<TestPlanEntry> ComputeTestPlan(
        IReadOnlyList<TestShard> table,
        string? shard,
        IReadOnlyCollection<string>? npgsqlTestProjects,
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
    internal static string? FilterOf(IReadOnlyList<TestShard> table, ShardEntry entry)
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
    internal static IReadOnlyList<string> Validate(IReadOnlyList<TestShard> table, IReadOnlyCollection<string> solutionTestProjects)
    {
        var problems = new List<string>();

        foreach (var name in table.Select(x => x.Name).GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key))
        {
            problems.Add($"the shard name '{name}' is used more than once");
        }

        foreach (var shard in table)
        {
            if (!ShardName.IsMatch(shard.Name))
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

            var namespaces = entries
                .Select(x => x.Entry.Namespace)
                .OfType<string>()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .ToList();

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
}
