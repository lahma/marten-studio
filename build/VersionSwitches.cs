#nullable enable

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// The usings System, System.Collections.Generic, System.IO and System.Linq are not written: see TestShards.cs.
namespace DataStudio.Ci;

/// <summary>
/// One version switch: its name, the variable Fallout binds, the two <c>Directory.Packages.props</c> properties and the package it moves - and the sentences the
/// build says about it, which differ between switches only in what this row holds.
/// </summary>
internal sealed record VersionSwitch(string Name, string EnvVariable, string FloorProperty, string LatestProperty, string Package, bool ReachedByProjectReferences)
{
    /// <summary>The command-line argument, <c>--marten-version</c>.</summary>
    internal string Argument => $"--{Name.ToLowerInvariant()}-version";

    /// <summary>The package as a sentence names it, where that is not its id.</summary>
    internal string? SaidAs { get; init; }

    /// <summary>The package as a sentence names it.</summary>
    internal string Says => SaidAs ?? Package;

    /// <summary>What a pack off the floor is refused with; <see langword="null"/> where the switch's own file says it (Build.Npgsql.cs).</summary>
    internal PackRefusal? Pack { get; init; }

    /// <summary>Why <paramref name="requested"/> is not a version this switch accepts.</summary>
    internal string InvalidRequest(string? requested, string latest) =>
        $"{Argument} '{requested}' is neither 'floor', 'latest' nor an exact version such as " +
        $"{latest}. A range or a wildcard is not accepted: the point of the parameter is that a run " +
        $"says exactly which {Says} it tested.";

    /// <summary>Which of the two versions of <c>Directory.Packages.props</c> <paramref name="resolved"/> is, in words.</summary>
    internal static string Which(string resolved, string floor, string latest) =>
        resolved == floor ? "the floor"
        : resolved == latest ? "the latest tested"
        : "an explicit version";

    /// <summary>Why <c>Pack</c> does not pack at <paramref name="resolved"/>.</summary>
    internal string RefusalToPack(string resolved, string floor)
    {
        var pack = Pack ?? throw new InvalidOperationException($"The {Name} switch has no refusal in VersionSwitches.Table");

        return $"Refusing to pack {pack.Against ?? "with " + Argument} {resolved}: {pack.Module} is packed only at the {Says} floor " +
            $"({floor}, {FloorProperty} in Directory.Packages.props). The nuspec would say {pack.NuspecWouldSay.Replace("{0}", resolved, StringComparison.Ordinal)} " +
            $"and raise {pack.Raises}. Run Pack without {Argument} (and without {EnvVariable} in the environment), or raise the floor deliberately " +
            "and record why in docs/maintainers/package-budget-changes.md.";
    }
}

/// <summary>The parts of a switch's refusal to pack that are its own: the package built at the floor, what its nuspec would say (<c>{0}</c> is the version) and whom that raises.</summary>
internal sealed record PackRefusal(string Module, string NuspecWouldSay, string Raises)
{
    /// <summary>How the refusal names what was asked for, where it is not <c>with --name-version</c>.</summary>
    internal string? Against { get; init; }
}

/// <summary>
/// The version switches (<c>--marten-version</c> and its six siblings) as one table, and which test projects each one reaches.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> <c>marten-latest.yml</c> runs the suites at the newest versions CI knows, but a test project sees other packages there only
/// if one of the switches that run moved reaches it. A project no moved switch reaches would run at the very packages <c>build.yml</c> ran it at,
/// so with <c>--skip-floor-identical</c> (<c>SkipFloorIdentical</c> in <c>build/Build.Switches.cs</c>, which applies only when some switch is moved: a run that moves nothing is the floor run)
/// the plan leaves it out (<see cref="TestShards.ComputeTestPlan"/>: the one function the run and the workflow generator share).
/// </para>
/// <para>
/// <b>Reach is derived, never written.</b> A switch of the first six rows <b>reaches</b> a test project when the project's transitive
/// <c>ProjectReference</c> closure, the project itself included, holds a project file with a direct <c>PackageReference</c> to the switch's
/// package (<see cref="ReachOf"/>). The Npgsql switch reaches the test projects of <c>data-studio-postgres.slnf</c> in the Npgsql pass only, as
/// before. A switch is <em>moved</em> when the version a run resolved for it is not its floor.
/// </para>
/// <para>
/// Pure and free of Fallout: paths are strings, and a broken invariant throws a plain exception. Compiled into the build project and into
/// <c>DataStudio.Marten.Tests</c> (see <c>TestShards.cs</c>), which tests it.
/// </para>
/// </remarks>
internal static class VersionSwitches
{
    /// <summary>The switches the build has. Marten, Confluent, Dekaf, Sqlite, Firebird and Wolverine reach by project references in the whole-solution pass; Npgsql in its own pass.</summary>
    internal static readonly VersionSwitch[] Table =
    [
        new("Marten", "MARTEN_VERSION", "DataStudioMartenFloor", "DataStudioMartenLatest", "Marten", true)
        {
            Pack = new("the Marten module", "'Marten [{0}, 11.0.0)'", "every host's floor") { Against = "against Marten" },
        },
        new("Confluent", "CONFLUENT_VERSION", "DataStudioConfluentFloor", "DataStudioConfluentLatest", "Confluent.Kafka", true)
        {
            Pack = new("DataStudio.Kafka.Confluent", "'Confluent.Kafka [{0}, 3.0.0)'", "every host's Confluent.Kafka (a Wolverine host pins the floor)"),
        },
        new("Dekaf", "DEKAF_VERSION", "DataStudioDekafFloor", "DataStudioDekafLatest", "Dekaf", true)
        {
            Pack = new("DataStudio.Kafka.Dekaf", "'Dekaf {0}' (a minimum)", "every host's Dekaf (a Wolverine host pins its own)"),
        },
        new("Sqlite", "SQLITE_VERSION", "DataStudioSqliteFloor", "DataStudioSqliteLatest", "Microsoft.Data.Sqlite.Core", true)
        {
            Pack = new("DataStudio.Sqlite", "'Microsoft.Data.Sqlite.Core {0}' (a minimum)", "every host's"),
        },
        new("Firebird", "FIREBIRD_VERSION", "DataStudioFirebirdFloor", "DataStudioFirebirdLatest", "FirebirdSql.Data.FirebirdClient", true)
        {
            Pack = new("DataStudio.Firebird", "'FirebirdSql.Data.FirebirdClient {0}' (a minimum)", "every host's"),
        },
        new("Wolverine", "WOLVERINE_VERSION", "DataStudioWolverineFloor", "DataStudioWolverineLatest", "WolverineFx", true)
        {
            SaidAs = "Wolverine",
            Pack = new("DataStudio.Wolverine", "'WolverineFx [{0}, 8.0.0)'", "every host's Wolverine"),
        },
        new("Npgsql", "NPGSQL_VERSION", "DataStudioNpgsqlFloor", "DataStudioNpgsqlLatest", "Npgsql", false),
    ];

    /// <summary>The row of <see cref="Table"/> named <paramref name="name"/>.</summary>
    internal static VersionSwitch Named(string name) => Table.Single(x => x.Name == name);

    /// <summary>The environment variable that turns the floor-identical skip on (Fallout binds it to the <c>SkipFloorIdentical</c> parameter).</summary>
    internal const string SkipFloorIdenticalVariable = "SKIP_FLOOR_IDENTICAL";

    /// <summary>A NuGet version without ranges or wildcards: <c>9.54.2</c>, <c>9.52.0-rc.1</c>.</summary>
    internal static readonly Regex ExactVersion = new(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant);

    private static readonly ConcurrentDictionary<(string Root, string Project), IReadOnlySet<string>> ReachCache = new();

    /// <summary>
    /// The names of the switches of <see cref="Table"/> (first six rows) whose package is referenced directly by a project in the
    /// transitive <c>ProjectReference</c> closure of <c>tests/&lt;project&gt;/&lt;project&gt;.csproj</c>, the project included. Pure over the project files, which
    /// are read as text whatever the <c>Condition</c> of an item group (counting too much is safe, too little is not), and memoised per root.
    /// </summary>
    internal static IReadOnlySet<string> ReachOf(string root, string testProject) =>
        ReachCache.GetOrAdd((root, testProject), key => ComputeReach(key.Root, key.Project));

    private static HashSet<string> ComputeReach(string root, string testProject)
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

        return Table
            .Where(x => x.ReachedByProjectReferences && packages.Contains(x.Package))
            .Select(x => x.Name)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The one place that turns what a switch was asked for into a version: its floor when nothing is asked (or <c>floor</c>), the latest property for
    /// <c>latest</c>, an exact version as itself, and <see langword="null"/> for anything else (a range, a wildcard, a misspelling). It chooses no words: each
    /// caller says what was invalid in its own message (<c>--marten-version</c> and its siblings, and the workflow generator, which names the <c>Env</c> entry). Pure.
    /// </summary>
    internal static string? TryResolveRequestedVersion(string? requested, string floor, string latest)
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

    /// <summary>The value of a property <c>Directory.Packages.props</c> defines exactly once, which has to be an exact version.</summary>
    internal static string ReadPackagesProperty(XDocument props, string name)
    {
        // Directory.Packages.props declares no xmlns, but match on the local name so that adding the
        // legacy MSBuild namespace one day does not make every property "missing".
        var values = props.Descendants()
            .Where(x => x.Name.LocalName == name)
            .Select(x => x.Value.Trim())
            .ToList();

        if (values.Count != 1)
        {
            throw new ArgumentException($"Directory.Packages.props must define {name} exactly once; found {values.Count}");
        }

        var value = values[0];

        if (!ExactVersion.IsMatch(value))
        {
            throw new ArgumentException(
                $"{name} in Directory.Packages.props is '{value}', which is not an exact version. The Marten and the " +
                "Npgsql versions are all pinned exactly, never floating: a red main caused by an upstream release would " +
                "be nobody's pull request's fault.");
        }

        return value;
    }

    /// <summary>
    /// The test projects of <c>data-studio-postgres.slnf</c>, by name, read as text: what the Npgsql pass tests. A file that is not there or lists none fails.
    /// </summary>
    internal static IReadOnlyList<string> PostgresFilterTestProjectNames(string root)
    {
        var file = Path.Combine(root, "data-studio-postgres.slnf");

        using var filter = JsonDocument.Parse(File.ReadAllText(file));

        return filter.RootElement.GetProperty("solution").GetProperty("projects").EnumerateArray()
            .Select(x => Path.GetFileNameWithoutExtension(x.GetString()!.Replace('\\', '/')))
            .Where(x => x.EndsWith(".Tests", StringComparison.Ordinal))
            .ToList();
    }

    /// <summary>
    /// The shards that have something to run in a workflow whose <c>Env</c> is <paramref name="env"/> (<c>KEY: value</c> entries): the generator's
    /// answer, from the same <see cref="TestShards.ComputeTestPlan"/> a run uses, the workflow's own variables and the files, never from what <c>OnBuildInitialized</c> set.
    /// </summary>
    internal static IReadOnlyList<TestShard> ShardsWithWork(string root, IEnumerable<string> env)
    {
        var variables = env
            .Select(x => x.Split(':', 2))
            .ToDictionary(x => x[0].Trim(), x => x.Length > 1 ? x[1].Trim() : string.Empty, StringComparer.Ordinal);

        var skip = variables.TryGetValue(SkipFloorIdenticalVariable, out var flag) && flag.Equals("true", StringComparison.OrdinalIgnoreCase);
        var props = XDocument.Load(Path.Combine(root, "Directory.Packages.props"));
        var moved = new HashSet<string>(StringComparer.Ordinal);

        foreach (var version in Table)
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

        return TestShards.Table
            .Where(x => TestShards.ComputeTestPlan(TestShards.Table, x.Name, npgsqlProjects, skip, project => ReachOf(root, project), moved).Count > 0)
            .ToList();
    }
}
