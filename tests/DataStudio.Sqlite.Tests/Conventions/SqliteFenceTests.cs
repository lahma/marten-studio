using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Sqlite.Tests.Conventions;

/// <summary>
/// The fence around <c>DataStudio.Sqlite</c> (hard rule 16, in the shape of <c>DatabaseCoreFenceTests</c>): the module references the shell, <c>DataStudio.Database.Core</c>, the database kit <c>DataStudio.Database</c> and
/// <c>Microsoft.Data.Sqlite.Core</c> (and what that brings, <c>SQLitePCLRaw.core</c>) and nothing else - never the <c>Microsoft.Data.Sqlite</c> meta package or a
/// <c>SQLitePCLRaw</c> bundle or provider, whose native SQLite would replace the host's own, and no Npgsql, Marten, JasperFx, Weasel, Kafka client, Wolverine or other module - at its
/// project file, its restore graph and its built references; and its source names no Npgsql, Postgres, Marten or Kafka.
/// </summary>
/// <remarks>
/// <b>A missing restore record fails; it never skips</b> (D19's rule). Each check has a synthetic theory proving it can fail, and the real checks each assert what they read is not nothing.
/// </remarks>
public class SqliteFenceTests
{
    private const string Module = "DataStudio.Sqlite";

    private static readonly string[] AllowedProjects = ["DataStudio", "DataStudio.Database.Core", "DataStudio.Database"];

    /// <summary>What the module may never reference, as a package, a project or an assembly, by prefix.</summary>
    private static readonly string[] Forbidden =
    [
        "Npgsql", "Marten", "JasperFx", "Weasel",
        "Confluent", "Dekaf", "Wolverine", "librdkafka",
        "DataStudio.Postgres", "DataStudio.Marten", "DataStudio.Kafka", "DataStudio.Wolverine", "DataStudio.JasperFx",
    ];

    private static readonly string[] ForbiddenWords = ["Npgsql", "Postgres", "Marten", "Kafka"];

    private static bool IsForbidden(string name) =>
        Forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        || IsBundleOrMetaPackage(name);

    /// <summary>
    /// An assembly the module may not reference. <c>Microsoft.Data.Sqlite</c> is the <em>assembly</em> of the package <c>Microsoft.Data.Sqlite.Core</c> (the meta package <c>Microsoft.Data.Sqlite</c>
    /// holds no assembly of its own), so the name that is forbidden as a package is the one the module must reference as an assembly.
    /// </summary>
    private static bool IsForbiddenAssembly(string name) =>
        !string.Equals(name, "Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase) && IsForbidden(name);

    /// <summary>The <c>Microsoft.Data.Sqlite</c> meta package (not <c>.Core</c>) and the <c>SQLitePCLRaw</c> bundles and providers, which bring a native SQLite.</summary>
    private static bool IsBundleOrMetaPackage(string name) =>
        string.Equals(name, "Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("SQLitePCLRaw.bundle_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("SQLitePCLRaw.provider.", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("SQLitePCLRaw.lib.", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("SQLitePCLRaw.config.", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("SQLitePCLRaw.batteries", StringComparison.OrdinalIgnoreCase);

    private static string[] SourceFiles() =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", Module), "*.*", SearchOption.AllDirectories)
            .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
    ];

    [Fact]
    public void The_project_file_references_the_shell_the_database_core_the_database_kit_and_microsoft_data_sqlite_core_and_nothing_else()
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", Module, Module + ".csproj"));

        References(document, "PackageReference").Should().Equal(["Microsoft.Data.Sqlite.Core"], "the module takes the core of Microsoft.Data.Sqlite and no bundle");
        References(document, "ProjectReference").Should().BeEquivalentTo(AllowedProjects);
        ForbiddenInProject(document).Should().BeEmpty(string.Join(", ", ForbiddenInProject(document)));
    }

    [Fact]
    public void What_the_project_restores_holds_the_sqlite_core_and_no_bundle_provider_driver_store_or_other_module()
    {
        string assets = RepositoryRoot.Combine("src", Module, "obj", "project.assets.json");

        File.Exists(assets).Should().BeTrue($"src/{Module} has been restored to build this suite, so {assets} must exist; if the restore output moved, move this check with it");

        string json = File.ReadAllText(assets);

        // Not vacuous: the graph is the real one.
        Libraries(json).Select(static x => x.Split('/')[0]).Should().Contain(["Microsoft.Data.Sqlite.Core", "SQLitePCLRaw.core", "DataStudio.Database.Core", "DataStudio.Database"]);

        ForbiddenInAssets(json).Should().BeEmpty(string.Join(", ", ForbiddenInAssets(json)));
    }

    [Fact]
    public void The_built_assembly_references_no_bundle_provider_driver_store_or_other_module()
    {
        string[] references = [.. typeof(SqliteOptions).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        references.Should().Contain(["Microsoft.Data.Sqlite", "SQLitePCLRaw.core", "DataStudio.Database.Core", "DataStudio.Database"], "the module reads through Microsoft.Data.Sqlite.Core and calls SQLitePCL.raw");

        references.Where(IsForbiddenAssembly).Should().BeEmpty(string.Join(", ", references.Where(IsForbiddenAssembly)));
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
    [InlineData("Microsoft.Data.Sqlite.Core", false)]
    [InlineData("SQLitePCLRaw.core", false)]
    [InlineData("Microsoft.Data.Sqlite", true)]
    [InlineData("SQLitePCLRaw.bundle_e_sqlite3", true)]
    [InlineData("SQLitePCLRaw.bundle_green", true)]
    [InlineData("SQLitePCLRaw.provider.e_sqlite3", true)]
    [InlineData("SQLitePCLRaw.lib.e_sqlite3", true)]
    [InlineData("SQLitePCLRaw.config.e_sqlite3", true)]
    [InlineData("SQLitePCLRaw.batteries_v2", true)]
    [InlineData("Npgsql", true)]
    [InlineData("Marten", true)]
    [InlineData("Weasel.Sqlite", true)]
    [InlineData("JasperFx.Events", true)]
    [InlineData("Confluent.Kafka", true)]
    [InlineData("Dekaf", true)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("DataStudio.Postgres", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Marten", true)]
    [InlineData("DataStudio.JasperFx", true)]
    [InlineData("DataStudio.Kafka.Core", true)]
    [InlineData("DataStudio", false)]
    [InlineData("DataStudio.Database.Core", false)]
    [InlineData("Microsoft.AspNetCore.Components", false)]
    [InlineData("System.Data.Common", false)]
    public void The_name_test_finds_what_the_module_may_not_reference_and_nothing_else(string name, bool forbidden) =>
        IsForbidden(name).Should().Be(forbidden);

    [Theory]
    [InlineData("Microsoft.Data.Sqlite", false)]
    [InlineData("SQLitePCLRaw.core", false)]
    [InlineData("SQLitePCLRaw.batteries_v2", true)]
    [InlineData("SQLitePCLRaw.provider.e_sqlite3", true)]
    [InlineData("Npgsql", true)]
    [InlineData("DataStudio.Postgres", true)]
    public void The_assembly_test_lets_the_core_assembly_of_microsoft_data_sqlite_through(string name, bool forbidden) =>
        IsForbiddenAssembly(name).Should().Be(forbidden);

    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Microsoft.Data.Sqlite.Core\" /></ItemGroup></Project>", "")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Microsoft.Data.Sqlite\" /></ItemGroup></Project>", "Microsoft.Data.Sqlite")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"SQLitePCLRaw.bundle_e_sqlite3\" /></ItemGroup></Project>", "SQLitePCLRaw.bundle_e_sqlite3")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Npgsql\" /></ItemGroup></Project>", "Npgsql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Postgres/DataStudio.Postgres.csproj\" /></ItemGroup></Project>", "DataStudio.Postgres")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Kafka/DataStudio.Kafka.csproj\" /></ItemGroup></Project>", "DataStudio.Kafka")]
    public void A_forbidden_reference_is_found_in_a_project_file(string text, string expected) =>
        ForbiddenInProject(XDocument.Parse(text)).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);

    [Theory]
    [InlineData("""{ "libraries": { "Microsoft.Data.Sqlite.Core/8.0.0": { "type": "package" }, "SQLitePCLRaw.core/2.1.6": { "type": "package" } } }""", "")]
    [InlineData("""{ "libraries": { "Microsoft.Data.Sqlite/8.0.0": { "type": "package" } } }""", "Microsoft.Data.Sqlite/8.0.0")]
    [InlineData("""{ "libraries": { "SQLitePCLRaw.bundle_e_sqlite3/2.1.6": { "type": "package" } } }""", "SQLitePCLRaw.bundle_e_sqlite3/2.1.6")]
    [InlineData("""{ "libraries": { "SQLitePCLRaw.provider.e_sqlite3/2.1.6": { "type": "package" } } }""", "SQLitePCLRaw.provider.e_sqlite3/2.1.6")]
    [InlineData("""{ "libraries": { "Npgsql/9.0.4": { "type": "package" } } }""", "Npgsql/9.0.4")]
    [InlineData("""{ "libraries": { "Weasel.Sqlite/10.0.0": { "type": "package" } } }""", "Weasel.Sqlite/10.0.0")]
    public void A_forbidden_library_is_found_in_an_assets_file(string json, string expected) =>
        ForbiddenInAssets(json).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);

    [Theory]
    [InlineData("internal sealed class Scope { }", "")]
    [InlineData("using Npgsql;", "Npgsql")]
    [InlineData("// the Postgres module reads it", "Postgres")]
    [InlineData("string s = \"a Marten store\";", "Marten")]
    [InlineData("/// <see cref=\"Kafka.X\" />", "Kafka")]
    [InlineData("A database, a source, a tenant and a scope, and SQLite", "")]
    public void A_driver_a_module_or_a_store_is_found_in_source_text(string text, string expected) =>
        NamedWords(text).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);

    private static IEnumerable<string> NamedWords(string text) =>
        ForbiddenWords.Where(word => Regex.IsMatch(text, Regex.Escape(word), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5)));

    private static IEnumerable<string> ForbiddenInProject(XDocument project) =>
        References(project, "PackageReference").Concat(References(project, "ProjectReference")).Where(IsForbidden);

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
