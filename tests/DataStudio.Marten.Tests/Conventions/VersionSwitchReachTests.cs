using System.Xml.Linq;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Guards the blind spot of the build's reach rule. <c>marten-latest.yml</c> runs a test project only where a version it moved reaches
/// it (<c>--skip-floor-identical</c>), and <c>build/Build.Switches.cs</c> derives that reach from the <c>.csproj</c> files alone: the
/// transitive <c>ProjectReference</c> closure of a test project, and the direct <c>PackageReference</c> of each project in it. A reference
/// added by a <c>.props</c> or <c>.targets</c> file would reach projects that rule cannot see, and the latest leg would skip a suite that runs at
/// other packages there.
/// </summary>
/// <remarks>
/// So no props or targets file may reference one of the four switch packages, and the only <c>ProjectReference</c> they may declare is the
/// analyzer's (<c>src/Directory.Build.props</c>), a build-time project that references no switch package and no project. The package ids are
/// also read from <c>Build.Switches.cs</c>, so a rename there fails here. <c>PackageVersion</c> rows in <c>Directory.Packages.props</c> are not references.
/// </remarks>
public class VersionSwitchReachTests
{
    private static readonly string[] SwitchPackages = ["Marten", "Confluent.Kafka", "Dekaf", "Microsoft.Data.Sqlite.Core"];

    private static readonly string[] SkippedDirectories = ["bin", "obj", "artifacts", ".alta", ".git", "node_modules"];

    [Fact]
    public void The_switch_packages_are_the_ones_the_build_derives_reach_for()
    {
        var source = File.ReadAllText(RepositoryRoot.Combine("build", "Build.Switches.cs"));

        foreach (var package in SwitchPackages)
        {
            source.Should().Contain($"\"{package}\", true)",
                $"build/Build.Switches.cs must still name {package} as a package whose switch reaches by project references: rename it here and in the build together");
        }
    }

    [Fact]
    public void No_props_or_targets_file_references_a_switch_package()
    {
        var files = PropsAndTargets(RepositoryRoot.FullPath);

        files.Should().Contain(x => x.EndsWith("Directory.Packages.props", StringComparison.Ordinal),
            "the scan has to be able to see the repository's own props files");

        PackageReferencesToSwitchPackages(files).Should().BeEmpty(
            "the reach of a version switch is derived from .csproj files only (build/Build.Switches.cs): a reference from a props or targets file " +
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
