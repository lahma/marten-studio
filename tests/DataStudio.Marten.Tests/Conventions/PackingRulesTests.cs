using System.Xml.Linq;

using DataStudio.Ci;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The packing rules, held once for every package: <c>src/Directory.Build.targets</c> pins each family package a project references to the exact version, and refuses a
/// pack off a version switch's floor; the version switches of <c>build/VersionSwitches.cs</c> refuse the same from the build. Read as text, because these run only in a
/// build that packs. The pack itself is proved by <c>Pack</c>, whose nuspec assertions state what each nuspec must say.
/// </summary>
public class PackingRulesTests
{
    private static XElement Load(string project) => XDocument.Load(RepositoryRoot.Combine("src", project, project + ".csproj")).Root!;

    public static TheoryData<string> PackableProjects =>
    [
        .. Directory.EnumerateDirectories(RepositoryRoot.Combine("src"))
            .Select(static x => Path.GetFileName(x))
            .Where(static x => File.Exists(RepositoryRoot.Combine("src", x, x + ".csproj")))
            .Where(static x => Load(x).Descendants().Any(static y => y.Name.LocalName == "IsPackable" && y.Value == "true"))
            .Order(StringComparer.Ordinal),
    ];

    private static IEnumerable<XElement> Items(XElement project, string name) => project.Descendants().Where(x => x.Name.LocalName == name);

    private static string Include(XElement item) => (string?) item.Attribute("Include") ?? string.Empty;

    private static string ProjectName(XElement reference) => Path.GetFileNameWithoutExtension(Include(reference).Replace('\\', '/'));

    [Fact]
    public void Every_package_is_looked_at()
    {
        PackableProjects.Should().HaveCount(16, "the release's packages, by their project files");
    }

    [Theory]
    [MemberData(nameof(PackableProjects))]
    public void Every_family_package_a_project_references_is_pinned_exactly(string project)
    {
        XElement root = Load(project);

        string[] referenced = [.. Items(root, "ProjectReference").Select(ProjectName).Where(static x => x == "DataStudio" || x.StartsWith("DataStudio.", StringComparison.Ordinal))];

        Items(root, "DataStudioExactPin").Select(Include).Should().BeEquivalentTo(referenced,
            "a reference with no DataStudioExactPin item would be written as a minimum, and the packages are one program split in files; a pin with no reference fails the pack");
    }

    [Theory]
    [MemberData(nameof(PackableProjects))]
    public void Every_package_that_follows_a_version_switch_is_guarded_at_its_floor(string project)
    {
        XElement root = Load(project);
        XElement[] guards = [.. Items(root, "DataStudioFloorGuard")];
        string[] switched = [.. VersionSwitches.Table.Select(static x => x.Package)];

        Items(root, "PackageReference").Select(Include).Where(switched.Contains).Except(guards.Select(Include)).Should().BeEmpty(
            "a package whose dependency a switch can move is refused off the floor by a bare dotnet pack too");

        foreach (XElement guard in guards)
        {
            VersionSwitch moved = VersionSwitches.Table.Should().ContainSingle(x => x.Package == Include(guard), "a guard is a version switch's").Which;
            string property = "DataStudio" + moved.Name;

            ((string?) guard.Attribute("Property")).Should().Be(property);
            ((string?) guard.Attribute("Floor")).Should().Be($"$({moved.FloorProperty})").And.Be($"$({property}Floor)");
            ((string?) guard.Attribute("InUse")).Should().Be($"$({property}Version)");
            ((string?) guard.Attribute("NuspecWouldSay")).Should().Contain($"$({property}Version)");
        }
    }

    [Fact]
    public void No_project_writes_a_packing_target_of_its_own()
    {
        foreach (string project in PackableProjects.Select(static x => x.Data))
        {
            string text = File.ReadAllText(RepositoryRoot.Combine("src", project, project + ".csproj"));

            text.Should().NotContain("_ProjectReferencesWithVersions", $"{project} declares DataStudioExactPin items; the target is written once")
                .And.NotContain("GenerateNuspec", $"{project} declares DataStudioFloorGuard items; the target is written once");
        }
    }

    [Fact]
    public void The_shared_targets_pin_and_refuse_and_do_nothing_without_an_item()
    {
        XElement shared = XDocument.Load(RepositoryRoot.Combine("src", "Directory.Build.targets")).Root!;

        XElement pin = shared.Elements("Target").Should().ContainSingle(static x => (string?) x.Attribute("Name") == "DataStudioPinExactly").Which;

        ((string?) pin.Attribute("AfterTargets")).Should().Be("_GetProjectReferenceVersions");
        ((string?) pin.Attribute("Condition")).Should().Be("'@(DataStudioExactPin)' != ''");
        pin.ToString(SaveOptions.DisableFormatting).Should().Contain("<ProjectVersion>[%(ProjectVersion)]</ProjectVersion>");
        pin.Elements("Error").Should().ContainSingle("a pack that finds no reference to pin fails");

        XElement floor = shared.Elements("Target").Should().ContainSingle(static x => (string?) x.Attribute("Name") == "DataStudioPackOnlyAtTheFloor").Which;

        ((string?) floor.Attribute("BeforeTargets")).Should().Be("GenerateNuspec");
        ((string?) floor.Attribute("Condition")).Should().Be("'@(DataStudioFloorGuard)' != ''");
        ((string?) floor.Attribute("Outputs")).Should().Be("%(DataStudioFloorGuard.Identity)", "a project with two guarded packages has each checked");
        floor.Elements("Error").Should().HaveCount(3, "the property, a missing assets file and an assets file that resolved another version");
    }

    [Fact]
    public void The_build_resolves_and_asserts_every_switch()
    {
        string build = File.ReadAllText(RepositoryRoot.Combine("build", "Build.cs"));
        string publish = File.ReadAllText(RepositoryRoot.Combine("build", "Build.Publish.cs"));

        VersionSwitch[] shared = [.. VersionSwitches.Table.Where(static x => x.Pack is not null)];

        shared.Select(static x => x.Name).Should().BeEquivalentTo(
            VersionSwitches.Table.Where(static x => x.ReachedByProjectReferences).Select(static x => x.Name),
            "every switch but Npgsql's, whose pass is its own, says its refusal in the table");

        foreach (VersionSwitch moved in shared)
        {
            build.Should().Contain($"ResolveVersion(\"{moved.Name}\", {moved.Name}Version);");
            publish.Should().Contain($"AssertPackingAtTheFloor(\"{moved.Name}\");", $"Pack refuses a {moved.Says} that is not the floor before it packs anything");
        }
    }

    [Theory]
    [InlineData("Marten", "10.0.1", "10.0.0",
        "Refusing to pack against Marten 10.0.1: the Marten module is packed only at the Marten floor (10.0.0, DataStudioMartenFloor in Directory.Packages.props). The nuspec would say 'Marten [10.0.1, 11.0.0)' and raise every host's floor. Run Pack without --marten-version (and without MARTEN_VERSION in the environment), or raise the floor deliberately and record why in docs/maintainers/package-budget-changes.md.")]
    [InlineData("Confluent", "2.16.0", "2.14.0",
        "Refusing to pack with --confluent-version 2.16.0: DataStudio.Kafka.Confluent is packed only at the Confluent.Kafka floor (2.14.0, DataStudioConfluentFloor in Directory.Packages.props). The nuspec would say 'Confluent.Kafka [2.16.0, 3.0.0)' and raise every host's Confluent.Kafka (a Wolverine host pins the floor). Run Pack without --confluent-version (and without CONFLUENT_VERSION in the environment), or raise the floor deliberately and record why in docs/maintainers/package-budget-changes.md.")]
    [InlineData("Dekaf", "1.35.0", "1.34.0",
        "Refusing to pack with --dekaf-version 1.35.0: DataStudio.Kafka.Dekaf is packed only at the Dekaf floor (1.34.0, DataStudioDekafFloor in Directory.Packages.props). The nuspec would say 'Dekaf 1.35.0' (a minimum) and raise every host's Dekaf (a Wolverine host pins its own). Run Pack without --dekaf-version (and without DEKAF_VERSION in the environment), or raise the floor deliberately and record why in docs/maintainers/package-budget-changes.md.")]
    [InlineData("Sqlite", "10.0.15", "8.0.0",
        "Refusing to pack with --sqlite-version 10.0.15: DataStudio.Sqlite is packed only at the Microsoft.Data.Sqlite.Core floor (8.0.0, DataStudioSqliteFloor in Directory.Packages.props). The nuspec would say 'Microsoft.Data.Sqlite.Core 10.0.15' (a minimum) and raise every host's. Run Pack without --sqlite-version (and without SQLITE_VERSION in the environment), or raise the floor deliberately and record why in docs/maintainers/package-budget-changes.md.")]
    [InlineData("Firebird", "10.3.3", "10.3.4",
        "Refusing to pack with --firebird-version 10.3.3: DataStudio.Firebird is packed only at the FirebirdSql.Data.FirebirdClient floor (10.3.4, DataStudioFirebirdFloor in Directory.Packages.props). The nuspec would say 'FirebirdSql.Data.FirebirdClient 10.3.3' (a minimum) and raise every host's. Run Pack without --firebird-version (and without FIREBIRD_VERSION in the environment), or raise the floor deliberately and record why in docs/maintainers/package-budget-changes.md.")]
    [InlineData("Wolverine", "7.2.0", "7.0.0",
        "Refusing to pack with --wolverine-version 7.2.0: DataStudio.Wolverine is packed only at the Wolverine floor (7.0.0, DataStudioWolverineFloor in Directory.Packages.props). The nuspec would say 'WolverineFx [7.2.0, 8.0.0)' and raise every host's Wolverine. Run Pack without --wolverine-version (and without WOLVERINE_VERSION in the environment), or raise the floor deliberately and record why in docs/maintainers/package-budget-changes.md.")]
    public void A_switch_refuses_a_pack_off_the_floor_in_its_own_words(string name, string resolved, string floor, string sentence)
    {
        VersionSwitches.Named(name).RefusalToPack(resolved, floor).Should().Be(sentence);
    }

    [Theory]
    [InlineData("Confluent", "Confluent.Kafka")]
    [InlineData("Wolverine", "Wolverine")]
    public void A_switch_says_why_a_word_is_no_version(string name, string says)
    {
        VersionSwitches.Named(name).InvalidRequest("banana", "1.2.3").Should().Be(
            $"--{name.ToLowerInvariant()}-version 'banana' is neither 'floor', 'latest' nor an exact version such as 1.2.3. A range or a wildcard is not accepted: the point of " +
            $"the parameter is that a run says exactly which {says} it tested.");
    }

    [Theory]
    [InlineData("1.0.0", "the floor")]
    [InlineData("2.0.0", "the latest tested")]
    [InlineData("1.5.0", "an explicit version")]
    public void The_choice_is_logged_as_the_floor_the_latest_or_an_explicit_version(string resolved, string which)
    {
        VersionSwitch.Which(resolved, "1.0.0", "2.0.0").Should().Be(which);
    }
}
