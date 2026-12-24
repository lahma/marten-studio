using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Firebird.Tests.Conventions;

/// <summary>
/// What the Firebird module ships: the package carries its metadata and its readme, depends on exactly its own shell, database core and database kit, is packed at the
/// <c>FirebirdSql.Data.FirebirdClient</c> floor and nowhere else, and the build packs, asserts and pushes it after the Fisher module. Read as text, because nothing references the build project
/// and its pack only ever runs in a build of its own, so a package cannot drift unseen; the pack itself is proved by <c>Pack</c> (its nuspec assertions) and the refusal by
/// <c>dotnet fallout Pack --firebird-version 10.3.3</c>. The exact pins and the floor guard are every package's, and <c>PackingRulesTests</c> (<c>DataStudio.Marten.Tests</c>) holds them.
/// </summary>
public class FirebirdPackReadinessTests
{
    private const string Module = "DataStudio.Firebird";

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
        Property("PackageTags").Should().Contain("firebird");

        Project.Descendants().Where(static x => x.Name.LocalName == "None" && ((string?) x.Attribute("Include")) == "README.md")
            .Should().ContainSingle("the readme packs from the module's own folder").Which.Attribute("Pack")!.Value.Should().Be("true");

        File.Exists(RepositoryRoot.Combine("src", Module, "README.md")).Should().BeTrue();
    }

    [Fact]
    public void The_build_packs_the_module_after_the_Fisher_module_at_the_floor_only_and_pushes_it_in_that_order()
    {
        string publish = BuildSource("Build.Publish.cs");

        Match list = Regex.Match(publish, @"AbsolutePath\[\] ReleasePackages =>\s*\[(?<items>[^\]]*)\]", RegexOptions.CultureInvariant);
        string[] items = [.. list.Groups["items"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];

        int firebird = Array.FindIndex(items, static x => x.Contains("FirebirdPackageId", StringComparison.Ordinal));

        firebird.Should().BeGreaterThan(Array.FindIndex(items, static x => x.Contains("FisherPackageId", StringComparison.Ordinal)));

        foreach (string below in new[] { "ShellPackageId", "DatabaseCorePackageId", "DatabaseKitPackageId" })
        {
            firebird.Should().BeGreaterThan(Array.FindIndex(items, x => x.Contains(below, StringComparison.Ordinal)), $"the {below} it depends on exactly is pushed first");
        }

        publish.Should().Contain("const string FirebirdPackageId = \"DataStudio.Firebird\";");
        publish.Should().Contain("AssertPackingAtTheFloor(\"Firebird\");", "Pack refuses a FirebirdSql.Data.FirebirdClient that is not the floor before it packs anything");
        publish.Should().Contain("FisherProject, FirebirdProject,", "Pack packs the module right after the Fisher module");
        publish.Should().Contain(".SetProperty(FirebirdVersionProperty, FirebirdFloor)", "said explicitly, so that an environment variable of that name cannot change what is packed");
    }

    [Fact]
    public void The_pack_asserts_the_modules_nuspec_exactly_with_the_floor_and_no_other_driver()
    {
        string publish = BuildSource("Build.Publish.cs");
        int start = publish.IndexOf("AssertNuspecDependencies(PackagesDirectory / $\"{FirebirdPackageId}.{Version}.nupkg\"", StringComparison.Ordinal);

        start.Should().BeGreaterThan(0, "Pack asserts the module's dependencies");

        string assertion = publish[start..publish.IndexOf("});", start, StringComparison.Ordinal)];

        assertion.Should().Contain("[ShellPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[DatabaseCorePackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[DatabaseKitPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[\"FirebirdSql.Data.FirebirdClient\"] = FirebirdFloor");
        assertion.Should().NotContain("SQLite").And.NotContain("Npgsql").And.NotContain("Marten", "the exact set is the refusal of any other dependency");

        // The shell and the Kafka family take none of it: a Kafka-only host restores no Firebird provider.
        publish.Should().Contain("MartenPackageId, FirebirdPackageId,").And.Contain("\"Fisher\", \"FirebirdSql\");");
    }

    [Fact]
    public void The_build_resolves_the_provider_version_and_hands_it_to_restore_compile_and_test()
    {
        string build = BuildSource("Build.cs");

        build.Should().Contain("ResolveVersion(\"Firebird\", FirebirdVersion);");
        Regex.Count(build, @"\.SetProperty\(FirebirdVersionProperty, ResolvedFirebirdVersion\)", RegexOptions.CultureInvariant)
            .Should().Be(3, "Restore, Compile and Test, the floor included, so that nothing else decides what the suite runs against");
    }
}
