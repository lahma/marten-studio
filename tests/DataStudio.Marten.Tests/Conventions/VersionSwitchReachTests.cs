using System.Text.Json;
using System.Xml.Linq;

using DataStudio.Ci;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Guards the blind spot of the build's reach rule. <c>marten-latest.yml</c> runs a test project only where a version it moved reaches
/// it (<c>--skip-floor-identical</c>), and <c>build/VersionSwitches.cs</c> derives that reach from the <c>.csproj</c> files alone: the
/// transitive <c>ProjectReference</c> closure of a test project, and the direct <c>PackageReference</c> of each project in it. A reference
/// added by a <c>.props</c> or <c>.targets</c> file would reach projects that rule cannot see, and the latest leg would skip a suite that runs at
/// other packages there.
/// </summary>
/// <remarks>
/// So no props or targets file may reference one of the six switch packages, and the only <c>ProjectReference</c> they may declare is the
/// analyzer's (<c>src/Directory.Build.props</c>), a build-time project that references no switch package and no project. The package ids are
/// also compared with the switch table (<c>VersionSwitches.Table</c>), so a rename there fails here. <c>PackageVersion</c> rows in <c>Directory.Packages.props</c> are not references.
/// <para>
/// The same class pins the reach itself and checks it against what NuGet resolved: a reference that changes the reach is a reviewed change, because it changes
/// what the latest leg runs, and a package a test project resolves without the derived reach naming its switch is a suite the latest leg would skip at other packages.
/// </para>
/// </remarks>
public class VersionSwitchReachTests
{
    private static readonly string[] SwitchPackages = ["Marten", "Confluent.Kafka", "Dekaf", "Microsoft.Data.Sqlite.Core", "FirebirdSql.Data.FirebirdClient", "WolverineFx"];

    private static readonly string[] SkippedDirectories = ["bin", "obj", "artifacts", ".alta", ".git", "node_modules"];

    /// <summary>
    /// The reach of the fourteen test projects, written out: which of the six switches that reach by project references a change of its version would move in
    /// that project's packages. The build derives it from the project files (<c>VersionSwitches.ReachOf</c>); this is the independent statement, so a reference
    /// that changes it is a reviewed change to this table, because it changes what <c>marten-latest.yml</c> runs.
    /// </summary>
    private static readonly Dictionary<string, string[]> PinnedReach = new()
    {
        ["DataStudio.Tests"] = ["Confluent"],
        ["DataStudio.Postgres.Tests"] = [],
        ["DataStudio.Marten.Tests"] = ["Marten"],
        ["DataStudio.Sqlite.Tests"] = ["Sqlite"],
        ["DataStudio.Fisher.Tests"] = ["Sqlite"],
        ["DataStudio.Firebird.Tests"] = ["Firebird"],
        ["DataStudio.Kafka.Tests"] = ["Confluent", "Dekaf"],
        ["DataStudio.Kafka.Wolverine.Tests"] = [],
        ["DataStudio.Wolverine.Tests"] = ["Wolverine"],
        ["DataStudio.Marten.Integration.Tests"] = ["Marten"],
        ["DataStudio.Postgres.Integration.Tests"] = [],
        ["DataStudio.Kafka.Integration.Tests"] = ["Marten", "Confluent", "Dekaf"],
        ["DataStudio.Wolverine.Integration.Tests"] = ["Marten", "Wolverine"],
        ["DataStudio.Firebird.Integration.Tests"] = ["Firebird"],
    };

    /// <summary>
    /// The packages a test project resolves that the derived reach does not name its switch for, and why: <c>DataStudio.Kafka.Wolverine.Tests</c> gets
    /// <c>Dekaf</c> and <c>WolverineFx</c> through <c>WolverineFx.Kafka</c> (and <c>DataStudio.Kafka.Integration.Tests</c> <c>WolverineFx</c>, through its sample), at Wolverine's version, and neither switch moves them (the Dekaf rows are seen by the driver project only, which
    /// that project does not reference, and the <c>WolverineFx</c> row by the projects that set <c>DataStudioWolverinePinsWolverine</c>, which it is not). The check below fails when an exception is no longer needed, so this list cannot outlive its reason.
    /// </summary>
    private static readonly (string Project, string Switch)[] ResolvedButNotMoved = [("DataStudio.Kafka.Wolverine.Tests", "Dekaf"), ("DataStudio.Kafka.Wolverine.Tests", "Wolverine"), ("DataStudio.Kafka.Integration.Tests", "Wolverine")];

    [Fact]
    public void The_reach_of_the_test_projects_is_the_pinned_table()
    {
        var root = RepositoryRoot.FullPath;
        var projects = TestShards.Table.SelectMany(x => x.Entries).Select(x => x.Project).Distinct().ToList();

        PinnedReach.Keys.Should().BeEquivalentTo(projects, "every test project of the shard table has a line in the pinned table, and no line names another");

        foreach (var project in projects)
        {
            VersionSwitches.ReachOf(root, project).Should().BeEquivalentTo(PinnedReach[project],
                $"{project}'s derived reach moved: a reference changes what marten-latest.yml runs, so this is a reviewed change to the pinned table");
        }
    }

    /// <summary>
    /// The derived reach covers what NuGet resolved. For every test project whose <c>obj/project.assets.json</c> exists, every switch package (of the six that reach by
    /// project references) it resolves must be named by the derived reach, or be the one written-out exception, which must itself still hold. Not every project is restored
    /// by a bare <c>dotnet test tests/DataStudio.Marten.Tests</c> on a clean clone (that restores this project and what it references), so the others are checked when
    /// their record exists, and must exist on GitHub Actions, where the build restores the whole solution; this project's own must always be there, and at least one
    /// project must have been checked, so the test cannot pass on nothing.
    /// </summary>
    [Fact]
    public void The_reach_covers_every_switch_package_the_restore_resolved()
    {
        var root = RepositoryRoot.FullPath;
        var problems = new List<string>();
        var missing = new List<string>();
        var checkedProjects = 0;

        foreach (var project in PinnedReach.Keys)
        {
            var assets = Path.Combine(root, "tests", project, "obj", "project.assets.json");

            if (!File.Exists(assets))
            {
                missing.Add(project);
                continue;
            }

            checkedProjects++;
            problems.AddRange(ReachProblems(project, LibraryIds(File.ReadAllText(assets)), VersionSwitches.ReachOf(root, project), ResolvedButNotMoved));
        }

        missing.Should().NotContain("DataStudio.Marten.Tests", "this suite was restored to be built, so its own record must exist; if the restore output moved, move this check with it");
        checkedProjects.Should().BeGreaterThan(0, "the check must have looked at something");
        problems.Should().BeEmpty();

        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
        {
            missing.Should().BeEmpty("on GitHub Actions the build restores the whole solution, so every test project has a restore record (D19's rule: CI never skips quietly)");
        }
    }

    /// <summary>
    /// Anti-vacuity: given the libraries of a project that resolves a switch's package and a reach that lacks it, the check reports it; it is quiet when the reach names it, when
    /// the package is not resolved, and when the written exception is needed; and it reports an exception that is no longer needed.
    /// </summary>
    [Fact]
    public void The_restore_check_reports_a_package_the_reach_misses_and_an_exception_nothing_needs()
    {
        string[] libraries = ["Marten", "Dekaf", "Dekaf.Abstractions", "Npgsql", "xunit.v3"];
        (string, string)[] noExceptions = [];

        ReachProblems("P", libraries, new HashSet<string>(), noExceptions).Should().HaveCount(2).And.Contain(x => x.Contains("Marten") && x.Contains("'P'"));
        ReachProblems("P", libraries, new HashSet<string> { "Marten", "Dekaf" }, noExceptions).Should().BeEmpty();
        ReachProblems("P", ["xunit.v3", "Npgsql"], new HashSet<string>(), noExceptions).Should().BeEmpty("Npgsql reaches in its own pass, and Dekaf.Abstractions is not Dekaf");
        ReachProblems("P", ["Dekaf"], new HashSet<string>(), [("P", "Dekaf")]).Should().BeEmpty("the exception is needed: the package is resolved and the reach lacks it");
        ReachProblems("P", ["Dekaf"], new HashSet<string> { "Dekaf" }, [("P", "Dekaf")]).Should().ContainSingle().Which.Should().Contain("no longer needed");
        ReachProblems("P", ["xunit.v3"], new HashSet<string>(), [("P", "Dekaf")]).Should().ContainSingle().Which.Should().Contain("no longer needed");
    }

    /// <summary>The package ids (without versions) of the <c>libraries</c> of a <c>project.assets.json</c>.</summary>
    private static List<string> LibraryIds(string assetsJson)
    {
        using var document = JsonDocument.Parse(assetsJson);

        return document.RootElement.GetProperty("libraries").EnumerateObject().Select(x => x.Name.Split('/')[0]).ToList();
    }

    /// <summary>What is wrong with a project's derived reach against the package ids it resolved, one sentence each.</summary>
    private static List<string> ReachProblems(string project, IReadOnlyCollection<string> libraries, IReadOnlySet<string> reach, IReadOnlyCollection<(string Project, string Switch)> exceptions)
    {
        var problems = new List<string>();

        foreach (var version in VersionSwitches.Table.Where(x => x.ReachedByProjectReferences))
        {
            var resolved = libraries.Contains(version.Package, StringComparer.OrdinalIgnoreCase);
            var named = reach.Contains(version.Name);
            var excepted = exceptions.Contains((project, version.Name));

            if (resolved && !named && !excepted)
            {
                problems.Add($"'{project}' resolves {version.Package} but the derived reach does not name the {version.Name} switch: marten-latest.yml would skip it at other packages");
            }

            if (excepted && !(resolved && !named))
            {
                problems.Add($"the exception for '{project}' and the {version.Name} switch is no longer needed (the package is {(resolved ? "named by the reach" : "not resolved")}): remove it");
            }
        }

        return problems;
    }

    [Fact]
    public void The_switch_packages_are_the_ones_the_build_derives_reach_for()
    {
        VersionSwitches.Table.Where(x => x.ReachedByProjectReferences).Select(x => x.Package).Should().BeEquivalentTo(SwitchPackages,
            "a package renamed in build/VersionSwitches.cs must be renamed in the scan below too, or the scan would look for the wrong id");
    }

    [Fact]
    public void No_props_or_targets_file_references_a_switch_package()
    {
        var files = PropsAndTargets(RepositoryRoot.FullPath);

        files.Should().Contain(x => x.EndsWith("Directory.Packages.props", StringComparison.Ordinal),
            "the scan has to be able to see the repository's own props files");

        PackageReferencesToSwitchPackages(files).Should().BeEmpty(
            "the reach of a version switch is derived from .csproj files only (build/VersionSwitches.cs): a reference from a props or targets file " +
            "would reach projects the rule cannot see, and marten-latest.yml would skip a suite that runs at other packages there");
    }

    [Fact]
    public void The_only_project_a_props_or_targets_file_references_is_the_analyzer_and_it_references_nothing_of_the_switches()
    {
        var references = ProjectReferencesOf(PropsAndTargets(RepositoryRoot.FullPath)).ToList();

        references.Should().NotBeEmpty("src/Directory.Build.props references the analyzer");
        references.Select(x => x.Target).Should().OnlyContain(
            x => x.EndsWith("analyzers/DataStudio.Analyzers/DataStudio.Analyzers.csproj", StringComparison.Ordinal),
            "a project referenced from a props or targets file reaches every project under it, which the reach rule does not follow");

        var analyzer = XDocument.Load(RepositoryRoot.Combine("analyzers", "DataStudio.Analyzers", "DataStudio.Analyzers.csproj"));

        analyzer.Descendants().Where(x => x.Name.LocalName == "ProjectReference").Should().BeEmpty();
        analyzer.Descendants().Where(x => x.Name.LocalName == "PackageReference")
            .Select(x => x.Attribute("Include")?.Value)
            .Should().NotContain(SwitchPackages);
    }

    /// <summary>Anti-vacuity: the scan finds a planted switch-package reference and a planted project reference in a scratch folder, and ignores a <c>PackageVersion</c> and the skipped directories.</summary>
    [Fact]
    public void The_scan_finds_a_planted_reference()
    {
        var directory = Path.Combine(Path.GetTempPath(), "marten-studio-reach-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "obj"));

        try
        {
            File.WriteAllText(Path.Combine(directory, "Directory.Build.props"),
                "<Project><ItemGroup><PackageReference Include=\"Marten\" /><ProjectReference Include=\"..\\Other\\Other.csproj\" /></ItemGroup></Project>");
            File.WriteAllText(Path.Combine(directory, "Directory.Packages.props"),
                "<Project><ItemGroup><PackageVersion Include=\"Dekaf\" Version=\"1.0.0\" /></ItemGroup></Project>");
            File.WriteAllText(Path.Combine(directory, "obj", "Ignored.targets"),
                "<Project><ItemGroup><PackageReference Include=\"Dekaf\" /></ItemGroup></Project>");

            var files = PropsAndTargets(directory);

            files.Select(x => Path.GetFileName(x)).Should().BeEquivalentTo("Directory.Build.props", "Directory.Packages.props");
            PackageReferencesToSwitchPackages(files).Should().ContainSingle().Which.Should().Contain("Marten");
            ProjectReferencesOf(files).Select(x => x.Target).Should().ContainSingle().Which.Should().EndWith("Other.csproj");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Every <c>.props</c> and <c>.targets</c> file under <paramref name="root"/>, skipping build output, artifacts and tool folders.</summary>
    private static List<string> PropsAndTargets(string root)
    {
        var files = new List<string>();
        var pending = new Stack<string>([root]);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (!SkippedDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                {
                    pending.Push(child);
                }
            }

            files.AddRange(Directory.EnumerateFiles(directory)
                .Where(x => x.EndsWith(".props", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)));
        }

        return files;
    }

    private static List<string> PackageReferencesToSwitchPackages(IEnumerable<string> files) =>
        files.SelectMany(file => XDocument.Load(file).Descendants()
                .Where(x => x.Name.LocalName == "PackageReference")
                .Select(x => x.Attribute("Include")?.Value)
                .Where(x => x != null && SwitchPackages.Contains(x, StringComparer.OrdinalIgnoreCase))
                .Select(x => $"{Path.GetFileName(file)}: PackageReference {x}"))
            .ToList();

    private static IEnumerable<(string File, string Target)> ProjectReferencesOf(IEnumerable<string> files) =>
        files.SelectMany(file => XDocument.Load(file).Descendants()
            .Where(x => x.Name.LocalName == "ProjectReference")
            .Select(x => x.Attribute("Include")?.Value)
            .Where(x => x != null)
            .Select(x => (file, x!.Replace('\\', '/'))));
}
