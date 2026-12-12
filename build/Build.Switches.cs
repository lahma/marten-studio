using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

using Fallout.Common;
using Fallout.Common.IO;

/// <summary>
/// The version switches (<c>--marten-version</c> and its four siblings) as one table, and which test projects each one reaches.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> <c>marten-latest.yml</c> runs the suites at the newest versions CI knows, but a test project sees other packages there only
/// if one of the switches that run moved reaches it. A project no moved switch reaches would run at the very packages <c>build.yml</c> ran it at,
/// so with <c>--skip-floor-identical</c> (<see cref="SkipFloorIdentical"/>, which applies only when some switch is moved: a run that moves nothing is the floor run) the plan leaves it out (<see cref="ComputeTestPlan"/>, in
/// Build.Shards.cs: the one function the run and the workflow generator share).
/// </para>
/// <para>
/// <b>Reach is derived, never written.</b> A switch of the first four rows reaches a test project when the project's transitive
/// <c>ProjectReference</c> closure, the project itself included, holds a project file with a direct <c>PackageReference</c> to the switch's
/// package (<see cref="ReachOf"/>). The Npgsql switch reaches the test projects of <c>data-studio-postgres.slnf</c> in the Npgsql pass only, as
/// before. A switch is <em>moved</em> when the version a run resolved for it is not its floor.
/// </para>
/// </remarks>
partial class Build
{
    /// <summary>One version switch: its name, the variable Fallout binds, the two <c>Directory.Packages.props</c> properties and the package it moves.</summary>
    internal sealed record VersionSwitch(string Name, string EnvVariable, string FloorProperty, string LatestProperty, string Package, bool ReachedByProjectReferences);

    /// <summary>The switches the build has. Marten, Confluent, Dekaf and Sqlite reach by project references in the whole-solution pass; Npgsql in its own pass.</summary>
    internal static readonly VersionSwitch[] VersionSwitches =
    [
        new("Marten", "MARTEN_VERSION", "DataStudioMartenFloor", "DataStudioMartenLatest", "Marten", true),
        new("Confluent", "CONFLUENT_VERSION", "DataStudioConfluentFloor", "DataStudioConfluentLatest", "Confluent.Kafka", true),
        new("Dekaf", "DEKAF_VERSION", "DataStudioDekafFloor", "DataStudioDekafLatest", "Dekaf", true),
        new("Sqlite", "SQLITE_VERSION", "DataStudioSqliteFloor", "DataStudioSqliteLatest", "Microsoft.Data.Sqlite.Core", true),
        new("Npgsql", "NPGSQL_VERSION", "DataStudioNpgsqlFloor", "DataStudioNpgsqlLatest", "Npgsql", false),
    ];

    /// <summary>The environment variable that turns the floor-identical skip on (Fallout binds it to <see cref="SkipFloorIdentical"/>).</summary>
    internal const string SkipFloorIdenticalVariable = "SKIP_FLOOR_IDENTICAL";

    [Parameter("Skip every test project whose packages are, at the versions this run asked for, the floor run's, because build.yml has run it: " +
               "a project is run only where a version moved off its floor reaches it (build/Build.Switches.cs). Fails when that leaves nothing to run; ignored, with a warning, when no version is moved. " +
               "(env: SKIP_FLOOR_IDENTICAL)")]
    readonly bool SkipFloorIdentical;

    static readonly ConcurrentDictionary<(string Root, string Project), IReadOnlySet<string>> ReachCache = new();

    /// <summary>
    /// The names of the switches of <see cref="VersionSwitches"/> (first four rows) whose package is referenced directly by a project in the
    /// transitive <c>ProjectReference</c> closure of <c>tests/&lt;project&gt;/&lt;project&gt;.csproj</c>, the project included. Pure over the project files, which
    /// are read as text whatever the <c>Condition</c> of an item group (counting too much is safe, too little is not), and memoised per root.
    /// </summary>
    internal static IReadOnlySet<string> ReachOf(AbsolutePath root, string testProject) =>
        ReachCache.GetOrAdd((root.ToString(), testProject), key => ComputeReach(key.Root, key.Project));

    static IReadOnlySet<string> ComputeReach(string root, string testProject)
    {
        var start = Path.GetFullPath(Path.Combine(root, "tests", testProject, testProject + ".csproj"));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>([start]);
        var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (pending.Count > 0)
        {
            var file = pending.Pop();

            if (!seen.Add(file))
            {
                continue;
            }

            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"'{file}' is a project of the reach of test project '{testProject}' and does not exist", file);
            }

            foreach (var item in XDocument.Load(file).Descendants())
            {
                var include = item.Attribute("Include")?.Value;

                if (include == null)
                {
                    continue;
                }

                switch (item.Name.LocalName)
                {
                    case "PackageReference":
                        packages.Add(include);
                        break;
                    case "ProjectReference":
                        pending.Push(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, include.Replace('\\', Path.DirectorySeparatorChar))));
                        break;
                }
            }
        }

        return VersionSwitches
            .Where(x => x.ReachedByProjectReferences && packages.Contains(x.Package))
            .Select(x => x.Name)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The one place that turns what a switch was asked for into a version: its floor when nothing is asked (or <c>floor</c>), the latest property for
    /// <c>latest</c>, an exact version as itself, and <see langword="null"/> for anything else (a range, a wildcard, a misspelling). It chooses no words: each
    /// caller says what was invalid in its own message (<c>--marten-version</c> and its siblings, and the workflow generator, which names the <c>Env</c> entry). Pure.
    /// </summary>
    internal static string TryResolveRequestedVersion(string requested, string floor, string latest)
    {
        requested = requested?.Trim();

        return requested switch
        {
            null or "" => floor,
            _ when requested.Equals("floor", StringComparison.OrdinalIgnoreCase) => floor,
            _ when requested.Equals("latest", StringComparison.OrdinalIgnoreCase) => latest,
            _ when ExactVersion.IsMatch(requested) => requested,
            _ => null,
        };
    }

    /// <summary>
    /// The test projects of <c>data-studio-postgres.slnf</c>, by name, read as text: what the Npgsql pass tests. A file that is not there or lists none fails.
    /// </summary>
    internal static IReadOnlyList<string> PostgresFilterTestProjectNames(AbsolutePath root)
    {
        var file = root / "data-studio-postgres.slnf";

        using var filter = JsonDocument.Parse(File.ReadAllText(file));

        return filter.RootElement.GetProperty("solution").GetProperty("projects").EnumerateArray()
            .Select(x => Path.GetFileNameWithoutExtension(x.GetString()!.Replace('\\', '/')))
            .Where(x => x.EndsWith(".Tests", StringComparison.Ordinal))
            .ToList();
    }

    /// <summary>
    /// The shards that have something to run in a workflow whose <c>Env</c> is <paramref name="env"/> (<c>KEY: value</c> entries): the generator's
    /// answer, from the same <see cref="ComputeTestPlan"/> a run uses, the workflow's own variables and the files, never from what <c>OnBuildInitialized</c> set.
    /// </summary>
    internal static IReadOnlyList<TestShard> ShardsWithWork(AbsolutePath root, IEnumerable<string> env)
    {
        var variables = env
            .Select(x => x.Split(':', 2))
            .ToDictionary(x => x[0].Trim(), x => x.Length > 1 ? x[1].Trim() : string.Empty, StringComparer.Ordinal);

        var skip = variables.TryGetValue(SkipFloorIdenticalVariable, out var flag) && flag.Equals("true", StringComparison.OrdinalIgnoreCase);
        var props = XDocument.Load(root / "Directory.Packages.props");
        var moved = new HashSet<string>(StringComparer.Ordinal);

        foreach (var version in VersionSwitches)
        {
            var floor = ReadPackagesProperty(props, version.FloorProperty);
            var latest = ReadPackagesProperty(props, version.LatestProperty);
            variables.TryGetValue(version.EnvVariable, out var requested);

            var resolved = TryResolveRequestedVersion(requested, floor, latest)
                ?? throw new ArgumentException(
                    $"The Env entry '{version.EnvVariable}: {requested}' of this workflow is neither 'floor', 'latest' nor an exact version such as {latest}.");

            if (resolved != floor)
            {
                moved.Add(version.Name);
            }
        }

        var npgsqlProjects = moved.Contains("Npgsql") ? PostgresFilterTestProjectNames(root) : null;

        return TestShards
            .Where(x => ComputeTestPlan(TestShards, x.Name, npgsqlProjects, skip, project => ReachOf(root, project), moved).Count > 0)
            .ToList();
    }

    /// <summary>The names of the switches this run moved off their floor.</summary>
    IReadOnlySet<string> MovedSwitches =>
        ResolvedSwitchVersions.Where(x => x.Value.Resolved != x.Value.Floor).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>Each switch's resolved version and floor, as this run settled them (<c>OnBuildInitialized</c>).</summary>
    IReadOnlyDictionary<string, (string Resolved, string Floor)> ResolvedSwitchVersions => new Dictionary<string, (string, string)>
    {
        ["Marten"] = (ResolvedMartenVersion, MartenFloor),
        ["Confluent"] = (ResolvedConfluentVersion, ConfluentFloor),
        ["Dekaf"] = (ResolvedDekafVersion, DekafFloor),
        ["Sqlite"] = (ResolvedSqliteVersion, SqliteFloor),
        ["Npgsql"] = (ResolvedNpgsqlVersion, NpgsqlFloor),
    };

    /// <summary>The whole-solution pass's reach of a test project, from this repository's project files.</summary>
    IReadOnlySet<string> ReachOfProject(string project) => ReachOf(RootDirectory, project);

    /// <summary>
    /// One sentence per test project the floor rule left out of the plan of <paramref name="shard"/> (every shard when <see langword="null"/>), saying
    /// which versions reach it and that each is its floor. Empty without <c>--skip-floor-identical</c>.
    /// </summary>
    IReadOnlyList<(string Project, string Reason)> FloorIdenticalSkips(string shard)
    {
        if (!SkipFloorIdentical)
        {
            return [];
        }

        var moved = MovedSwitches;
        var versions = ResolvedSwitchVersions;
        var selected = shard == null ? TestShards : [TestShards.Single(x => x.Name == shard)];

        return selected.SelectMany(x => x.Entries)
            .Select(x => x.Project)
            .Distinct()
            .Where(x => !WholePassNeeded(x, true, ReachOfProject, moved))
            .Select(project =>
            {
                var reach = ReachOfProject(project);
                var reason = reach.Count == 0
                    ? "no version this run can move reaches it"
                    : "reached only by " + string.Join(", ", reach.Order(StringComparer.Ordinal).Select(x => $"{x} {versions[x].Resolved}")) + " (each at its floor)";

                return (project, $"{reason}: build.yml has run its whole-solution pass at these packages");
            })
            .ToList();
    }
}
