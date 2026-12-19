using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Wolverine.Tests.Conventions;

/// <summary>
/// What the Wolverine module ships (step 11 of its plan; the Fisher module's <c>FisherPackReadinessTests</c> in this shape): the package carries its metadata and its readme, depends on exactly its own
/// shell, takes WolverineFx at its range and nothing else of Wolverine's, is packed at the WolverineFx floor only, and the build packs, asserts and pushes it after the shell. Read as text, because
/// nothing references the build project and its pack only ever runs in a build of its own, so a package cannot drift unseen; the pack itself is proved by <c>Pack</c> (its nuspec assertions).
/// </summary>
public class WolverinePackReadinessTests
{
    private const string Module = "DataStudio.Wolverine";

    private static XElement Project => XDocument.Load(RepositoryRoot.Combine("src", Module, Module + ".csproj")).Root!;

    private static XElement Props => XDocument.Load(RepositoryRoot.Combine("Directory.Packages.props")).Root!;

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
        Property("PackageTags").Should().Be("wolverine;messaging;dead-letters;admin;dashboard;ui;blazor;aspnetcore");

        Project.Descendants().Where(static x => x.Name.LocalName == "None" && ((string?) x.Attribute("Include")) == "README.md")
            .Should().ContainSingle("the readme packs from the module's own folder").Which.Attribute("Pack")!.Value.Should().Be("true");

        Project.Descendants().Should().Contain(static x => x.Name.LocalName == "None" && ((string?) x.Attribute("Include")) == "../../icon.png" && ((string?) x.Attribute("Pack")) == "true", "the icon packs");

        File.Exists(RepositoryRoot.Combine("src", Module, "README.md")).Should().BeTrue();
        File.ReadAllText(RepositoryRoot.Combine("src", Module, "README.md")).Should().Contain("AddWolverine()").And.Contain("docs/wolverine.md");
    }

    /// <summary>
    /// The id has had no release (3.1.0 is its first), so there is nothing on nuget.org to compare it with: the project sets an empty baseline, and the pull request that lands the release's
    /// CHANGELOG section removes it, so that the package is compared with that release from then on, like every other.
    /// </summary>
    [Fact]
    public void A_new_id_has_no_baseline_release_to_validate_against_until_it_has_one()
    {
        Project.Descendants().Where(static x => x.Name.LocalName == "PackageValidationBaselineVersion")
            .Should().ContainSingle("a package with no release must not inherit the baseline of Directory.Build.props, which does not exist for this id")
            .Which.Value.Should().BeEmpty();
    }

    [Fact]
    public void The_shell_is_pinned_exactly_and_a_pack_that_finds_none_to_pin_fails()
    {
        XElement pin = Project.Descendants().Where(static x => x.Name.LocalName == "Target")
            .Should().ContainSingle(x => (string?) x.Attribute("Name") == "DataStudioWolverinePinsShellExactly").Which;

        ((string?) pin.Attribute("AfterTargets")).Should().Be("_GetProjectReferenceVersions");

        string text = pin.ToString(SaveOptions.DisableFormatting);

        text.Should().Contain("'%(Filename)' == 'DataStudio'");
        text.Should().Contain("<ProjectVersion>[%(ProjectVersion)]</ProjectVersion>");

        pin.Descendants().Single(static x => x.Name.LocalName == "Error").Attribute("Condition")!.Value
            .Should().Be("'@(_ProjectReferencesWithVersions->WithMetadataValue('Filename', 'DataStudio'))' == ''");
    }

    [Fact]
    public void The_only_project_reference_is_the_shell_and_the_modules_one_package_is_WolverineFx()
    {
        Project.Descendants().Where(static x => x.Name.LocalName == "ProjectReference")
            .Select(static x => Path.GetFileNameWithoutExtension((string) x.Attribute("Include")!))
            .Should().Equal(["DataStudio"], "the one pin is the shell's");

        Project.Descendants().Where(static x => x.Name.LocalName == "PackageReference")
            .Select(static x => (string?) x.Attribute("Include"))
            .Should().Equal(["WolverineFx"], "no WolverineFx.* package, no JasperFx and no Microsoft.Extensions.* package of its own");
    }

    [Fact]
    public void The_package_is_packed_at_the_WolverineFx_floor_only()
    {
        Project.Descendants().Should().ContainSingle(static x => x.Name.LocalName == "Target" && ((string?) x.Attribute("Name")) == "WolverinePackOnlyAtTheWolverineFloor"
            && ((string?) x.Attribute("BeforeTargets")) == "GenerateNuspec", "a bare dotnet pack is refused at any other WolverineFx");

        string publish = BuildSource("Build.Publish.cs");

        publish.Should().Contain("AssertPackingAtTheWolverineFloor();", "Pack refuses a WolverineFx that is not the floor before it packs anything");
        publish.Should().Contain(".SetProperty(WolverineVersionProperty, WolverineFloor)", "said explicitly, so that an environment variable of that name cannot change what is packed");
        BuildSource("Build.Wolverine.cs").Should().Contain("void AssertPackingAtTheWolverineFloor()");
    }

    [Fact]
    public void The_build_packs_the_module_after_the_shell_and_pushes_it_last()
    {
        string publish = BuildSource("Build.Publish.cs");

        Match list = Regex.Match(publish, @"AbsolutePath\[\] ReleasePackages =>\s*\[(?<items>[^\]]*)\]", RegexOptions.CultureInvariant);
        string[] items = [.. list.Groups["items"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];

        int wolverine = Array.FindIndex(items, static x => x.Contains("{WolverinePackageId}", StringComparison.Ordinal));

        wolverine.Should().BeGreaterThan(Array.FindIndex(items, static x => x.Contains("ShellPackageId", StringComparison.Ordinal)), "the shell it depends on exactly is pushed first");
        items.Should().HaveCount(15);

        publish.Should().Contain("const string WolverinePackageId = \"DataStudio.Wolverine\";");
        publish.Should().Contain("KafkaWolverineProject, WolverineProject,", "Pack packs the module after the Kafka packages, where nothing depends on it");
    }

    [Fact]
    public void The_pack_asserts_the_modules_nuspec_exactly_with_the_WolverineFx_range_and_nothing_else()
    {
        string publish = BuildSource("Build.Publish.cs");
        int start = publish.IndexOf("AssertNuspecDependencies(PackagesDirectory / $\"{WolverinePackageId}.{Version}.nupkg\"", StringComparison.Ordinal);

        start.Should().BeGreaterThan(0, "Pack asserts the module's dependencies");

        string assertion = publish[start..publish.IndexOf("});", start, StringComparison.Ordinal)];

        assertion.Should().Contain("[ShellPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[\"WolverineFx\"] = $\"[{WolverineFloor}, 8.0.0)\"");
        assertion.Should().Contain("[\"Microsoft.AspNetCore.App.Internal.Assets\"] = assetsPack");
        assertion.Should().NotContain("WolverineFx.").And.NotContain("JasperFx").And.NotContain("Microsoft.Extensions").And.NotContain("Marten", "the exact set is the refusal of any other dependency");

        // The shell and the Kafka family take none of it.
        publish.Should().Contain("FisherPackageId, WolverinePackageId, \"Npgsql\"");
    }

    [Fact]
    public void The_WolverineFx_row_is_a_range_that_excludes_Wolverine_8_and_only_the_flagged_projects_see_it()
    {
        XElement row = Props.Descendants()
            .Single(static x => x.Name.LocalName == "PackageVersion" && (string?) x.Attribute("Include") == "WolverineFx");

        ((string?) row.Attribute("Version")).Should().Be("[$(DataStudioWolverineVersion), 8.0.0)", "one build of the module cannot run on two majors, and the nuspec carries the range");
        ((string?) row.Parent!.Attribute("Condition")).Should().Be("'$(DataStudioWolverinePinsWolverine)' == 'true'", "an unconditional row would pin the WolverineFx the Kafka adapter takes through WolverineFx.Kafka");
    }

    /// <summary>
    /// The latest-tested switch: <c>DataStudioWolverineLatest</c> is an exact version above the floor's major line, the four Wolverine packages follow the version restored in the projects that set the flag, and
    /// the Marten that WolverineFx.Marten asks for follows it there too.
    /// </summary>
    [Fact]
    public void The_Wolverine_packages_move_together_with_the_version_restored_and_the_Marten_minimum_follows()
    {
        string Value(string name) => Props.Descendants().Single(x => x.Name.LocalName == name).Value;

        Value("DataStudioWolverineFloor").Should().Be("7.0.0");
        Value("DataStudioWolverineLatest").Should().MatchRegex(@"^7\.\d+\.\d+$", "the latest tested stays below 8.0.0, which the range excludes");
        Value("DataStudioWolverineMartenFloor").Should().Be("10.0.1");

        foreach (string id in new[] { "WolverineFx", "WolverineFx.Postgresql", "WolverineFx.Marten", "WolverineFx.RuntimeCompilation" })
        {
            XElement[] rows = [.. Props.Descendants().Where(x => x.Name.LocalName == "PackageVersion" && (string?) x.Attribute("Include") == id
                && ((string?) x.Parent!.Attribute("Condition") ?? string.Empty).Contains("DataStudioWolverinePinsWolverine)' == 'true'", StringComparison.Ordinal))];

            rows.Should().ContainSingle($"{id} has one row for the Wolverine projects").Which.Attribute("Version")!.Value.Should().Be("[$(DataStudioWolverineVersion), 8.0.0)");
        }

        foreach (string project in new[] { Path.Combine("tests", "DataStudio.Wolverine.Integration.Tests", "DataStudio.Wolverine.Integration.Tests.csproj"), Path.Combine("samples", "DataStudio.Sample.Wolverine", "DataStudio.Sample.Wolverine.csproj") })
        {
            File.ReadAllText(RepositoryRoot.Combine(project)).Should().Contain("$(DataStudioWolverineMartenMinimum)", $"{project} raises the Marten it restores to the one the Wolverine restored asks for");
        }
    }
}
