using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>
/// The fence around <c>DataStudio.Fisher</c> (hard rule 16, in the shape of <c>SqliteFenceTests</c>): the module references the shell, <c>DataStudio.Database.Core</c>, the database kit
/// <c>DataStudio.Database</c>, the store kit <c>DataStudio.JasperFx</c>, the SQLite module <c>DataStudio.Sqlite</c> and <c>Fisher</c> - and what Fisher brings, which is allowed through Fisher only (Weasel.Sqlite, Weasel.Storage,
/// JasperFx, JasperFx.Events, Microsoft.Data.Sqlite and its native bundle) - and nothing else: no Npgsql, Marten, Weasel.Postgresql, Kafka client, Wolverine, or other module, at its project
/// file, its restore graph and its built references; and its source names no Npgsql, Postgres, Marten or Kafka. The SQLite module beneath it still takes no bundle of its own.
/// </summary>
/// <remarks>
/// <b>A missing restore record fails; it never skips</b> (D19's rule). Each check has a synthetic theory proving it can fail, and the real checks each assert what they read is not nothing.
/// </remarks>
public class FisherFenceTests
{
    private const string Module = "DataStudio.Fisher";

    private static readonly string[] AllowedProjects = ["DataStudio", "DataStudio.Database.Core", "DataStudio.Database", "DataStudio.Sqlite", "DataStudio.JasperFx"];

    /// <summary>What the module may never reference, as a package, a project or an assembly, by prefix. Weasel.Postgresql, not Weasel: Fisher's own Weasel packages are SQLite's.</summary>
    private static readonly string[] Forbidden =
    [
        "Npgsql", "Marten", "Weasel.Postgresql",
        "Confluent", "Dekaf", "Wolverine", "librdkafka",
        "DataStudio.Postgres", "DataStudio.Marten", "DataStudio.Kafka", "DataStudio.Wolverine",
    ];

    /// <summary>What the module may not reference <em>itself</em>, in its project file: what Fisher brings is Fisher's, so a native bundle, a Microsoft.Data.Sqlite or a Weasel or JasperFx package is not named here.</summary>
    private static readonly string[] ForbiddenDirect =
    [
        "Microsoft.Data.Sqlite", "SQLitePCLRaw", "Weasel", "JasperFx",
    ];

    private static readonly string[] ForbiddenWords = ["Npgsql", "Postgres", "Marten", "Kafka"];

    private static bool IsForbidden(string name) =>
        Forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool IsForbiddenDirect(string name) =>
        IsForbidden(name) || ForbiddenDirect.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static string[] SourceFiles() =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", Module), "*.*", SearchOption.AllDirectories)
            .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
    ];

    [Fact]
    public void The_project_file_references_the_shell_the_database_core_the_database_kit_the_store_kit_the_sqlite_module_and_fisher_and_nothing_else()
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", Module, Module + ".csproj"));

        References(document, "PackageReference").Should().Equal(["Fisher"], "the module takes Fisher and no store, driver or bundle of its own");
        References(document, "ProjectReference").Should().BeEquivalentTo(AllowedProjects);
        ForbiddenInProject(document).Should().BeEmpty(string.Join(", ", ForbiddenInProject(document)));
    }

    /// <summary>
    /// Fisher 2.0.0 bundles JasperFx's source generator, which stamps a JasperFx attribute on the assembly it processes (a marker the Marten module, the store kit and the Kafka adapter keep off
    /// theirs, and the public API baseline with it). The project takes the generator out of its own compilation, and the shipped assembly carries no marker.
    /// </summary>
    [Fact]
    public void The_project_takes_the_jasperfx_source_generator_out_of_its_compilation_and_the_assembly_carries_no_marker()
    {
        string project = File.ReadAllText(RepositoryRoot.Combine("src", Module, Module + ".csproj"));

        project.Should().Contain("FisherWithoutTheJasperFxSourceGenerator").And.Contain("JasperFx.Events.SourceGenerator.dll");

        typeof(FisherOptions).Assembly.GetCustomAttributes().Select(static x => x.GetType().FullName)
            .Should().NotContain("JasperFx.Events.Aggregation.JasperFxSourceGeneratorAppliedAttribute", "the generator did not run over this assembly");
    }

    [Fact]
    public void The_sqlite_module_beneath_it_still_references_microsoft_data_sqlite_core_and_no_bundle()
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Sqlite", "DataStudio.Sqlite.csproj"));

        References(document, "PackageReference").Should().Equal(["Microsoft.Data.Sqlite.Core"], "a native bundle would replace the host's own SQLite; it arrives through Fisher or the host, never the SQLite module");
    }

    [Fact]
    public void What_the_project_restores_holds_fisher_and_what_it_brings_and_no_other_store_driver_or_module()
    {
        string assets = RepositoryRoot.Combine("src", Module, "obj", "project.assets.json");

        File.Exists(assets).Should().BeTrue($"src/{Module} has been restored to build this suite, so {assets} must exist; if the restore output moved, move this check with it");

        string json = File.ReadAllText(assets);

        // Not vacuous: the graph is the real one, and Fisher's own packages are in it.
        Libraries(json).Select(static x => x.Split('/')[0]).Should().Contain(
            ["Fisher", "Weasel.Sqlite", "Weasel.Storage", "JasperFx", "JasperFx.Events", "Microsoft.Data.Sqlite", "SQLitePCLRaw.bundle_e_sqlite3", "DataStudio.Sqlite", "DataStudio.Database.Core", "DataStudio.Database", "DataStudio.JasperFx"]);

        ForbiddenInAssets(json).Should().BeEmpty(string.Join(", ", ForbiddenInAssets(json)));
    }

    [Fact]
    public void The_built_assembly_references_no_other_store_driver_or_module()
    {
        string[] references = [.. typeof(FisherOptions).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        references.Should().Contain(["DataStudio", "DataStudio.Sqlite", "DataStudio.Database.Core", "DataStudio.Database", "DataStudio.JasperFx"]);

        references.Where(IsForbidden).Should().BeEmpty(string.Join(", ", references.Where(IsForbidden)));
    }

    [Fact]
    public void No_source_file_of_the_module_names_npgsql_postgres_marten_or_kafka()
    {
        string[] files = SourceFiles();

        files.Should().HaveCountGreaterThan(5, "scanning nothing would pass for the wrong reason");

        string[] offenders =
        [
            .. files
                .SelectMany(static x => NamedWords(File.ReadAllText(x)).Select(word => Path.GetRelativePath(RepositoryRoot.FullPath, x).Replace('\\', '/') + ": " + word))
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty(string.Join("; ", offenders));
    }

    [Theory]
    [InlineData("Fisher", false)]
    [InlineData("Weasel.Sqlite", false)]
    [InlineData("Weasel.Storage", false)]
    [InlineData("Weasel.Core", false)]
    [InlineData("JasperFx.Events", false)]
    [InlineData("Microsoft.Data.Sqlite", false)]
    [InlineData("SQLitePCLRaw.bundle_e_sqlite3", false)]
    [InlineData("DataStudio.Sqlite", false)]
    [InlineData("DataStudio", false)]
    [InlineData("DataStudio.Database.Core", false)]
    [InlineData("Npgsql", true)]
    [InlineData("Marten", true)]
    [InlineData("Weasel.Postgresql", true)]
    [InlineData("Confluent.Kafka", true)]
    [InlineData("Dekaf", true)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("DataStudio.Postgres", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Marten", true)]
    [InlineData("DataStudio.Kafka.Core", true)]
    public void The_name_test_finds_what_the_module_may_not_reference_and_nothing_else(string name, bool forbidden) =>
        IsForbidden(name).Should().Be(forbidden);

    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Fisher\" /></ItemGroup></Project>", "")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Microsoft.Data.Sqlite\" /></ItemGroup></Project>", "Microsoft.Data.Sqlite")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"SQLitePCLRaw.bundle_e_sqlite3\" /></ItemGroup></Project>", "SQLitePCLRaw.bundle_e_sqlite3")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Weasel.Sqlite\" /></ItemGroup></Project>", "Weasel.Sqlite")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Npgsql\" /></ItemGroup></Project>", "Npgsql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Postgres/DataStudio.Postgres.csproj\" /></ItemGroup></Project>", "DataStudio.Postgres")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Kafka/DataStudio.Kafka.csproj\" /></ItemGroup></Project>", "DataStudio.Kafka")]
    public void A_forbidden_reference_is_found_in_a_project_file(string text, string expected) =>
        ForbiddenInProject(XDocument.Parse(text)).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);

    [Theory]
    [InlineData("""{ "libraries": { "Fisher/2.0.0-rc.4": { "type": "package" }, "Weasel.Sqlite/10.0.0": { "type": "package" } } }""", "")]
    [InlineData("""{ "libraries": { "Npgsql/9.0.4": { "type": "package" } } }""", "Npgsql/9.0.4")]
    [InlineData("""{ "libraries": { "Marten/10.0.0": { "type": "package" } } }""", "Marten/10.0.0")]
    [InlineData("""{ "libraries": { "Weasel.Postgresql/10.0.0": { "type": "package" } } }""", "Weasel.Postgresql/10.0.0")]
    [InlineData("""{ "libraries": { "Dekaf/1.31.0": { "type": "package" } } }""", "Dekaf/1.31.0")]
    [InlineData("""{ "libraries": { "WolverineFx/7.0.0": { "type": "package" } } }""", "WolverineFx/7.0.0")]
    public void A_forbidden_library_is_found_in_an_assets_file(string json, string expected) =>
        ForbiddenInAssets(json).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);

    [Theory]
    [InlineData("internal sealed class Scope { }", "")]
    [InlineData("using Npgsql;", "Npgsql")]
    [InlineData("// the Postgres module reads it", "Postgres")]
    [InlineData("string s = \"a Marten store\";", "Marten")]
    [InlineData("/// <see cref=\"Kafka.X\" />", "Kafka")]
    [InlineData("A database, a source, a store, a tenant and a scope, and Fisher, and SQLite", "")]
    public void A_driver_a_module_or_a_store_is_found_in_source_text(string text, string expected) =>
        NamedWords(text).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);

    private static IEnumerable<string> NamedWords(string text) =>
        ForbiddenWords.Where(word => Regex.IsMatch(text, Regex.Escape(word), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5)));

    private static IEnumerable<string> ForbiddenInProject(XDocument project) =>
        References(project, "PackageReference").Concat(References(project, "ProjectReference")).Where(IsForbiddenDirect);

    private static IEnumerable<string> ForbiddenInAssets(string json) =>
        Libraries(json).Where(static x => IsForbidden(x.Split('/')[0]));

    private static IEnumerable<string> References(XDocument project, string kind) =>
        project.Descendants()
            .Where(x => x.Name.LocalName == kind)
            .Select(static x => (string?) x.Attribute("Include") ?? (string?) x.Attribute("Update") ?? string.Empty)
            .Select(x => kind == "ProjectReference" ? Path.GetFileNameWithoutExtension(x.Replace('\\', '/')) : x);

    private static IEnumerable<string> Libraries(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(static x => x.Name)];
    }
}
