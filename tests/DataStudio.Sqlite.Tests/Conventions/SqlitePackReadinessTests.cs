using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Sqlite.Tests.Conventions;

/// <summary>
/// What the SQLite module ships (plan step 2.1): the package carries its metadata and its readme, depends on exactly its own shell, database core and database kit, is packed at the
/// <c>Microsoft.Data.Sqlite.Core</c> floor and nowhere else, and the build packs, asserts and pushes it after the Marten module. Read as text, because nothing references the build project
/// and its pack only ever runs in a build of its own, so a package cannot drift unseen; the pack itself is proved by <c>Pack</c> (its nuspec assertions) and the refusal by
/// <c>dotnet fallout Pack --sqlite-version latest</c>.
/// </summary>
public class SqlitePackReadinessTests
{
    private const string Module = "DataStudio.Sqlite";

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
        Property("PackageTags").Should().Contain("sqlite");

        Project.Descendants().Where(static x => x.Name.LocalName == "None" && ((string?) x.Attribute("Include")) == "README.md")
            .Should().ContainSingle("the readme packs from the module's own folder").Which.Attribute("Pack")!.Value.Should().Be("true");

        File.Exists(RepositoryRoot.Combine("src", Module, "README.md")).Should().BeTrue();

        // The id has had a release (3.0.0-preview.6, its first), so the project inherits Directory.Build.props' baseline, the last release's, like every package.
        Project.Descendants().Where(static x => x.Name.LocalName == "PackageValidationBaselineVersion")
            .Should().BeEmpty("the baseline is Directory.Build.props' alone, the same for every package that has had a release");
    }

    [Theory]
    [InlineData("DataStudioSqlitePinsShellExactly", "DataStudio")]
    [InlineData("DataStudioSqlitePinsCoreExactly", "DataStudio.Database.Core")]
    [InlineData("DataStudioSqlitePinsDatabaseKitExactly", "DataStudio.Database")]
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
    public void The_floor_guard_refuses_a_pack_after_a_restore_at_another_version()
    {
        XElement guard = Project.Descendants().Where(static x => x.Name.LocalName == "Target")
            .Should().ContainSingle(static x => (string?) x.Attribute("Name") == "SqlitePackOnlyAtTheSqliteFloor").Which;

        ((string?) guard.Attribute("BeforeTargets")).Should().Be("GenerateNuspec");
        guard.Descendants().Count(static x => x.Name.LocalName == "Error").Should().Be(3, "the property, a missing assets file and an assets file that resolved another version");

        string text = guard.ToString(SaveOptions.DisableFormatting);

        text.Should().Contain("DataStudioSqliteVersion").And.Contain("DataStudioSqliteFloor").And.Contain("ProjectAssetsFile");
    }

    [Fact]
    public void The_module_references_no_bundle_and_its_one_package_is_the_core_one()
    {
        Project.Descendants().Where(static x => x.Name.LocalName == "PackageReference")
            .Select(static x => (string?) x.Attribute("Include"))
            .Should().Equal(["Microsoft.Data.Sqlite.Core"], "never Microsoft.Data.Sqlite or a SQLitePCLRaw bundle, whose native SQLite would replace the host's own");
    }

    [Fact]
    public void The_build_packs_the_module_after_Marten_at_the_floor_only_and_pushes_it_in_that_order()
    {
        string publish = BuildSource("Build.Publish.cs");

        Match list = Regex.Match(publish, @"AbsolutePath\[\] ReleasePackages =>\s*\[(?<items>[^\]]*)\]", RegexOptions.CultureInvariant);
        string[] items = [.. list.Groups["items"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];

        int sqlite = Array.FindIndex(items, static x => x.Contains("SqlitePackageId", StringComparison.Ordinal));

        sqlite.Should().BeGreaterThan(Array.FindIndex(items, static x => x.Contains("DatabaseKitPackageId", StringComparison.Ordinal)), "the kit it depends on exactly is pushed first");
        sqlite.Should().BeGreaterThan(Array.FindIndex(items, static x => x.Contains("DatabaseCorePackageId", StringComparison.Ordinal)));
        sqlite.Should().BeGreaterThan(Array.FindIndex(items, static x => x.Contains("ShellPackageId", StringComparison.Ordinal)));

        publish.Should().Contain("AssertPackingAtTheSqliteFloor();", "Pack refuses a Microsoft.Data.Sqlite.Core that is not the floor before it packs anything");
        publish.Should().Contain("DatabaseCoreProject, DiagnosticsProject, ShellProject, DatabaseKitProject, PostgresProject, StoreKitProject, MartenProject, SqliteProject, FisherProject,");
        publish.Should().Contain(".SetProperty(SqliteVersionProperty, SqliteFloor)", "said explicitly, so that an environment variable of that name cannot change what is packed");
    }

    [Fact]
    public void The_pack_asserts_the_modules_nuspec_exactly_with_the_floor_and_no_bundle()
    {
        string publish = BuildSource("Build.Publish.cs");
        int start = publish.IndexOf("AssertNuspecDependencies(PackagesDirectory / $\"{SqlitePackageId}.{Version}.nupkg\"", StringComparison.Ordinal);

        start.Should().BeGreaterThan(0, "Pack asserts the module's dependencies");

        string assertion = publish[start..publish.IndexOf("});", start, StringComparison.Ordinal)];

        assertion.Should().Contain("[ShellPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[DatabaseCorePackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[DatabaseKitPackageId] = $\"[{Version}]\"");
        assertion.Should().Contain("[\"Microsoft.Data.Sqlite.Core\"] = SqliteFloor");
        assertion.Should().NotContain("SQLitePCLRaw").And.NotContain("Npgsql").And.NotContain("Marten", "the exact set is the refusal of a bundle or any other dependency");

        // The shell and the Kafka family take none of it: a Kafka-only host restores no SQLite.
        publish.Should().Contain("SqlitePackageId, FisherPackageId, WolverinePackageId, \"Npgsql\", \"Marten\", \"JasperFx\", \"Weasel\", \"Microsoft.Data.Sqlite\", \"SQLitePCLRaw\", \"Fisher\"");
    }

    [Fact]
    public void The_build_refuses_any_microsoft_data_sqlite_core_but_the_floor_and_hands_the_version_to_restore_compile_and_test()
    {
        string sqlite = BuildSource("Build.Sqlite.cs");

        sqlite.Should().Contain("Assert.True(ResolvedSqliteVersion == SqliteFloor,");
        sqlite.Should().Contain("Refusing to pack with --sqlite-version");
        sqlite.Should().Contain("DataStudioSqliteFloor").And.Contain("DataStudioSqliteLatest");

        string build = BuildSource("Build.cs");

        build.Should().Contain("ResolveSqliteVersion();");
        Regex.Count(build, @"\.SetProperty\(SqliteVersionProperty, ResolvedSqliteVersion\)", RegexOptions.CultureInvariant)
            .Should().Be(3, "Restore, Compile and Test, the floor included, so that nothing else decides what the suite runs against");
    }
}
