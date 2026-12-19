using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// What the Fisher module ships (P404, the SQLite module's <c>SqlitePackReadinessTests</c> in this shape): the package carries its metadata and its readme, depends on exactly its own shell,
/// database core, database kit, SQLite module and store kit, takes Fisher at its range and adds no native bundle of its own, and the build packs, asserts and pushes it after the SQLite module.
/// Read as text, because nothing references the build project and its pack only ever runs in a build of its own, so a package cannot drift unseen; the pack itself is proved by <c>Pack</c>
/// (its nuspec assertions).
/// </summary>
public class FisherPackReadinessTests
{
    private const string Module = "DataStudio.Fisher";

    private static XElement Project => XDocument.Load(RepositoryRoot.Combine("src", Module, Module + ".csproj")).Root!;

    private static string BuildSource(string file) => File.ReadAllText(RepositoryRoot.Combine("build", file));

    private static string? Property(string name) =>
        Project.Descendants().FirstOrDefault(x => x.Name.LocalName == name && x.Parent?.Name.LocalName == "PropertyGroup")?.Value;

    [Fact]
    public void The_project_has_its_package_metadata_and_is_packable()
    {
        Property("PackageId").Should().Be(Module, "the package id is the assembly name");
        Property("AssemblyName").Should().Be(Module);
        Property("IsPackable").Should().Be("true");
        Property("PackageReadmeFile").Should().Be("README.md");
        Property("EnablePackageValidation").Should().Be("true");
        Property("PackageTags").Should().Contain("fisher");

        Project.Descendants().Where(static x => x.Name.LocalName == "None" && ((string?) x.Attribute("Include")) == "README.md")
            .Should().ContainSingle("the readme packs from the module's own folder").Which.Attribute("Pack")!.Value.Should().Be("true");

        File.Exists(RepositoryRoot.Combine("src", Module, "README.md")).Should().BeTrue();

        // The id has had a release (3.0.0-preview.6, its first), so the project inherits Directory.Build.props' baseline, the last release's, like every package.
        Project.Descendants().Where(static x => x.Name.LocalName == "PackageValidationBaselineVersion")
            .Should().BeEmpty("the baseline is Directory.Build.props' alone, the same for every package that has had a release");
    }

    [Theory]
    [InlineData("DataStudioFisherPinsShellExactly", "DataStudio")]
    [InlineData("DataStudioFisherPinsCoreExactly", "DataStudio.Database.Core")]
    [InlineData("DataStudioFisherPinsDatabaseKitExactly", "DataStudio.Database")]
    [InlineData("DataStudioFisherPinsSqliteModuleExactly", "DataStudio.Sqlite")]
    [InlineData("DataStudioFisherPinsStoreKitExactly", "DataStudio.JasperFx")]
    public void Each_project_below_is_pinned_exactly_and_a_pack_that_finds_none_to_pin_fails(string target, string pinned)
    {
        XElement pin = Project.Descendants().Where(static x => x.Name.LocalName == "Target")
            .Should().ContainSingle(x => (string?) x.Attribute("Name") == target).Which;

        ((string?) pin.Attribute("AfterTargets")).Should().Be("_GetProjectReferenceVersions");

        string text = pin.ToString(SaveOptions.DisableFormatting);

        text.Should().Contain($"'%(Filename)' == '{pinned}'");
        text.Should().Contain("<ProjectVersion>[%(ProjectVersion)]</ProjectVersion>");

        pin.Descendants().Single(static x => x.Name.LocalName == "Error").Attribute("Condition")!.Value
            .Should().Be($"'@(_ProjectReferencesWithVersions->WithMetadataValue('Filename', '{pinned}'))' == ''");
    }

    [Fact]
    public void Every_project_reference_is_pinned_and_the_modules_one_package_is_Fisher()
    {
        string[] referenced = [.. Project.Descendants().Where(static x => x.Name.LocalName == "ProjectReference")
            .Select(static x => Path.GetFileNameWithoutExtension((string) x.Attribute("Include")!))];

        referenced.Should().BeEquivalentTo("DataStudio", "DataStudio.Database.Core", "DataStudio.Database", "DataStudio.Sqlite", "DataStudio.JasperFx");

        string[] pinned = [.. Project.Descendants().Where(static x => x.Name.LocalName == "Target" && ((string?) x.Attribute("Name"))?.StartsWith("DataStudioFisherPins", StringComparison.Ordinal) == true)
            .Select(static x => Regex.Match(x.ToString(SaveOptions.DisableFormatting), @"'%\(Filename\)' == '(?<id>[^']+)'").Groups["id"].Value)];

        pinned.Should().BeEquivalentTo(referenced, "a project reference that is not pinned would be written as a minimum, and the five are one program split in files");

        Project.Descendants().Where(static x => x.Name.LocalName == "PackageReference")
            .Select(static x => (string?) x.Attribute("Include"))
            .Should().Equal(["Fisher"], "Fisher brings Microsoft.Data.Sqlite and its native bundle; the module adds no bundle and no other package of its own");
    }

    [Fact]
    public void The_build_packs_the_module_after_the_SQLite_module_and_pushes_it_in_that_order()
    {
        string publish = BuildSource("Build.Publish.cs");

        Match list = Regex.Match(publish, @"AbsolutePath\[\] ReleasePackages =>\s*\[(?<items>[^\]]*)\]", RegexOptions.CultureInvariant);
        string[] items = [.. list.Groups["items"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];

        int fisher = Array.FindIndex(items, static x => x.Contains("FisherPackageId", StringComparison.Ordinal));

        fisher.Should().BeGreaterThan(0, "the module is in the release list");

        foreach (string below in new[] { "ShellPackageId", "DatabaseCorePackageId", "DatabaseKitPackageId", "SqlitePackageId", "StoreKitPackageId" })
        {
            fisher.Should().BeGreaterThan(Array.FindIndex(items, x => x.Contains(below, StringComparison.Ordinal)), $"the {below} it depends on exactly is pushed first");
        }

        publish.Should().Contain("const string FisherPackageId = \"DataStudio.Fisher\";");
        publish.Should().Contain("SqliteProject, FisherProject,", "Pack packs the module right after the SQLite module");
    }

    [Fact]
    public void The_pack_asserts_the_modules_nuspec_exactly_with_the_Fisher_range_and_no_bundle()
    {
        string publish = BuildSource("Build.Publish.cs");
        int start = publish.IndexOf("AssertNuspecDependencies(PackagesDirectory / $\"{FisherPackageId}.{Version}.nupkg\"", StringComparison.Ordinal);

        start.Should().BeGreaterThan(0, "Pack asserts the module's dependencies");

        string assertion = publish[start..publish.IndexOf("});", start, StringComparison.Ordinal)];

        assertion.Should().Contain("[ShellPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[DatabaseCorePackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[DatabaseKitPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[SqlitePackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[StoreKitPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[\"Fisher\"] = $\"[{FisherFloor}, 3.0.0)\"");
        assertion.Should().NotContain("SQLitePCLRaw").And.NotContain("Microsoft.Data.Sqlite").And.NotContain("Npgsql").And.NotContain("Marten", "the exact set is the refusal of a bundle or any other dependency");

        // The shell and the Kafka family take none of it: a Kafka-only host restores no Fisher.
        publish.Should().Contain("SqlitePackageId, FisherPackageId, WolverinePackageId, \"Npgsql\", \"Marten\", \"JasperFx\", \"Weasel\", \"Microsoft.Data.Sqlite\", \"SQLitePCLRaw\", \"Fisher\"");
    }

    [Fact]
    public void The_Fisher_row_is_a_range_that_excludes_Fisher_3()
    {
        XElement row = XDocument.Load(RepositoryRoot.Combine("Directory.Packages.props")).Descendants()
            .Single(static x => x.Name.LocalName == "PackageVersion" && (string?) x.Attribute("Include") == "Fisher");

        ((string?) row.Attribute("Version")).Should().Be("[$(DataStudioFisherVersion), 3.0.0)", "one build of the module cannot run on two majors, and the nuspec carries the range");
    }
}
