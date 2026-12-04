using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Postgres.Tests.Conventions;

/// <summary>
/// The fence around <c>DataStudio.Database.Core</c>, the neutral core under every database module (hard rule 16, in the shape of the engine's checks in
/// <see cref="PostgresFenceTests" />): it has no ASP.NET Core, no database driver, no store library, no Kafka client and no reference to any other
/// <c>DataStudio.*</c> project - at its project file, at its restore graph and at its built assembly's references - and its source text names no database,
/// no store and no module. A host that takes one database module must never get another module's driver through it, and a module added later (SQLite, Fisher) builds on it
/// without it knowing it exists.
/// </summary>
/// <remarks>
/// <b>A missing restore record fails; it never skips</b> (D19's rule): this suite cannot have been built without restoring the core, so an absent
/// <c>project.assets.json</c> is a moved file or a broken build, and a check that skipped quietly would pass a run that checked nothing. Each check has a synthetic
/// theory proving it can fail, and the real checks each assert what they read is not nothing.
/// </remarks>
public class DatabaseCoreFenceTests
{
    private const string Core = "DataStudio.Database.Core";

    /// <summary>
    /// The prefixes of what the core may never reference, as an assembly, a package or a project: the web stack, every driver and store library, every Kafka client
    /// and, by the last, every project of the family - the core is the bottom of the references and takes nothing of them.
    /// </summary>
    private static readonly string[] Forbidden =
    [
        "Microsoft.AspNetCore", "Microsoft.JSInterop",
        "Npgsql", "Microsoft.Data.Sqlite", "SQLitePCLRaw",
        "Marten", "JasperFx", "Weasel",
        "Confluent", "Dekaf", "Wolverine", "librdkafka",
        "DataStudio",
    ];

    /// <summary>The words the core's source may never say, in code, in a comment or in a string: a driver, a module or a store, which are the layers above it.</summary>
    private static readonly string[] ForbiddenWords = ["Npgsql", "Postgres", "Marten", "Kafka", "Sqlite", "Fisher"];

    private static bool IsForbidden(string name) =>
        Forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static string[] SourceFiles() =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", Core), "*.*", SearchOption.AllDirectories)
            .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
    ];

    [Fact]
    public void The_project_file_references_nothing_but_the_logging_abstractions_and_is_no_web_project()
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", Core, Core + ".csproj"));

        // Not vacuous: the file is the real one.
        References(document, "PackageReference").Should().Contain("Microsoft.Extensions.Logging.Abstractions");

        ForbiddenInProject(document).Should().BeEmpty("the core's project names nothing of a web stack, a driver or the family: " + string.Join(", ", ForbiddenInProject(document)));
        References(document, "PackageReference").Should().Equal("Microsoft.Extensions.Logging.Abstractions");
        References(document, "ProjectReference").Should().BeEmpty("the core is the bottom of the references");

        Directory.EnumerateFiles(RepositoryRoot.Combine("src", Core), "*.razor", SearchOption.AllDirectories)
            .Where(static x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Should().BeEmpty("the core has no Razor component");
    }

    [Fact]
    public void What_the_project_restores_holds_no_web_stack_driver_store_library_or_other_project_of_the_family()
    {
        string assets = RepositoryRoot.Combine("src", Core, "obj", "project.assets.json");

        File.Exists(assets).Should().BeTrue(
            $"src/{Core} has been restored to build this suite, so {assets} must exist; if the restore output moved, move this check with it");

        string json = File.ReadAllText(assets);

        // Not vacuous: the graph is read.
        Libraries(json).Select(static x => x.Split('/')[0]).Should().Contain("Microsoft.Extensions.Logging.Abstractions");

        ForbiddenInAssets(json).Should().BeEmpty("the core's restore graph holds only the logging abstractions' own closure: " + string.Join(", ", ForbiddenInAssets(json)));
    }

    [Fact]
    public void The_built_assembly_references_no_web_stack_driver_store_library_or_other_project_of_the_family()
    {
        string[] references = [.. typeof(DataStudio.Database.Services.StudioScope).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        // Not vacuous: the list is the real one.
        references.Should().Contain("Microsoft.Extensions.Logging.Abstractions", "the core logs through the abstractions");

        references.Where(IsForbidden).Should().BeEmpty(
            "DataStudio.Database.Core.dll is the neutral core alone: " + string.Join(", ", references.Where(IsForbidden)));
    }

    /// <summary>
    /// No source file of the core names a database, a store or a module - not in code, not in a comment, not in a string - so what the layers above it say stays above it.
    /// </summary>
    [Fact]
    public void No_source_file_of_the_core_names_a_driver_a_module_or_a_store()
    {
        string[] files = SourceFiles();

        files.Should().HaveCountGreaterThan(5, "scanning nothing would pass for the wrong reason");

        string[] offenders =
        [
            .. files
                .SelectMany(static x => NamedWords(File.ReadAllText(x)).Select(word => SourceScanner.Relative(x) + ": " + word))
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty("the neutral core names none of " + string.Join(", ", ForbiddenWords) + ": " + string.Join("; ", offenders));
    }

    /// <summary>The name test, on synthetic names: the web stack, the drivers, the stores, the clients and the family are found, and the framework's abstractions are not.</summary>
    [Theory]
    [InlineData("Microsoft.AspNetCore.Components", true)]
    [InlineData("Microsoft.JSInterop", true)]
    [InlineData("Npgsql", true)]
    [InlineData("npgsql.opentelemetry", true)]
    [InlineData("Microsoft.Data.Sqlite", true)]
    [InlineData("Microsoft.Data.Sqlite.Core", true)]
    [InlineData("SQLitePCLRaw.core", true)]
    [InlineData("Marten", true)]
    [InlineData("JasperFx.Events", true)]
    [InlineData("Weasel.Sqlite", true)]
    [InlineData("Confluent.Kafka", true)]
    [InlineData("Dekaf.Compression.Zstd", true)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("librdkafka.redist", true)]
    [InlineData("DataStudio", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Sqlite", true)]
    [InlineData("Microsoft.Extensions.Logging.Abstractions", false)]
    [InlineData("Microsoft.Extensions.DependencyInjection.Abstractions", false)]
    [InlineData("System.Data.Common", false)]
    [InlineData("System.Runtime", false)]
    public void The_name_test_finds_what_the_core_may_not_reference_and_nothing_else(string name, bool forbidden)
    {
        IsForbidden(name).Should().Be(forbidden);
    }

    /// <summary>The project-file half, on synthetic project text: a reference to Npgsql - or to anything else the core may not take - is found.</summary>
    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.Extensions.Logging.Abstractions\" /></ItemGroup></Project>", "")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Npgsql\" /></ItemGroup></Project>", "Npgsql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.Data.Sqlite\" /></ItemGroup></Project>", "Microsoft.Data.Sqlite")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Weasel.Postgresql\" /></ItemGroup></Project>", "Weasel.Postgresql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"../DataStudio.Postgres.Diagnostics/DataStudio.Postgres.Diagnostics.csproj\" /></ItemGroup></Project>", "DataStudio.Postgres.Diagnostics")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><FrameworkReference Include=\"Microsoft.AspNetCore.App\" /></ItemGroup></Project>", "FrameworkReference Microsoft.AspNetCore.App")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Microsoft.Extensions.Logging.Abstractions\" /></ItemGroup></Project>", "Sdk Microsoft.NET.Sdk.Razor")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Web\" />", "Sdk Microsoft.NET.Sdk.Web")]
    public void A_forbidden_reference_is_found_in_a_project_file(string text, string expected)
    {
        ForbiddenInProject(XDocument.Parse(text)).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The assets half, on a synthetic assets file shaped as NuGet writes one.</summary>
    [Theory]
    [InlineData("""{ "libraries": { "Microsoft.Extensions.Logging.Abstractions/10.0.0": { "type": "package" } } }""", "")]
    [InlineData("""{ "libraries": { "Microsoft.Extensions.Logging.Abstractions/10.0.0": { "type": "package" }, "Npgsql/9.0.4": { "type": "package" } } }""", "Npgsql/9.0.4")]
    [InlineData("""{ "libraries": { "SQLitePCLRaw.core/2.1.10": { "type": "package" } } }""", "SQLitePCLRaw.core/2.1.10")]
    [InlineData("""{ "libraries": { "DataStudio.Postgres.Diagnostics/3.0.0": { "type": "project", "path": "../DataStudio.Postgres.Diagnostics/DataStudio.Postgres.Diagnostics.csproj" } } }""", "DataStudio.Postgres.Diagnostics/3.0.0")]
    [InlineData("""{ "libraries": { "Microsoft.Extensions.Logging.Abstractions/10.0.0": { "type": "package" } }, "project": { "frameworks": { "net10.0": { "frameworkReferences": { "Microsoft.AspNetCore.App": { "privateAssets": "none" } } } } } }""", "framework Microsoft.AspNetCore.App")]
    public void A_forbidden_library_is_found_in_an_assets_file(string json, string expected)
    {
        ForbiddenInAssets(json).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The source half, on synthetic text: a word of a driver, a module or a store is found wherever it is written, and a neighbouring word is not.</summary>
    [Theory]
    [InlineData("internal sealed class Scope { }", "")]
    [InlineData("using Npgsql;", "Npgsql")]
    [InlineData("// the Postgres module reads it", "Postgres")]
    [InlineData("string s = \"a Marten store\";", "Marten")]
    [InlineData("/// <see cref=\"Kafka.X\" />", "Kafka")]
    [InlineData("var x = new SqliteConnection();", "Sqlite")]
    [InlineData("class FisherModule { }", "Fisher")]
    [InlineData("a MARTEN word in capitals", "Marten")]
    [InlineData("A database, a source, a tenant and a scope", "")]
    public void A_driver_a_module_or_a_store_is_found_in_source_text(string text, string expected)
    {
        NamedWords(text).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The words of <see cref="ForbiddenWords" /> a text says, case-insensitively, each once, in the list's order.</summary>
    private static IEnumerable<string> NamedWords(string text) =>
        ForbiddenWords.Where(word => Regex.IsMatch(text, Regex.Escape(word), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5)));

    /// <summary>What a project file names that the core may not: a package, a project, a framework reference or a web SDK.</summary>
    private static IEnumerable<string> ForbiddenInProject(XDocument project)
    {
        foreach (string reference in References(project, "PackageReference").Concat(References(project, "ProjectReference")).Where(IsForbidden))
        {
            yield return reference;
        }

        foreach (string framework in References(project, "FrameworkReference"))
        {
            yield return "FrameworkReference " + framework;
        }

        if ((string?) project.Root?.Attribute("Sdk") is { } sdk && !string.Equals(sdk, "Microsoft.NET.Sdk", StringComparison.Ordinal))
        {
            yield return "Sdk " + sdk;
        }
    }

    /// <summary>What an assets file holds that the core may not: a library, or a framework reference the project declared.</summary>
    private static IEnumerable<string> ForbiddenInAssets(string json)
    {
        foreach (string library in Libraries(json).Where(static x => IsForbidden(x.Split('/')[0])))
        {
            yield return library;
        }

        using JsonDocument document = JsonDocument.Parse(json);

        if (document.RootElement.TryGetProperty("project", out JsonElement project)
            && project.TryGetProperty("frameworks", out JsonElement frameworks))
        {
            foreach (JsonProperty framework in frameworks.EnumerateObject())
            {
                if (framework.Value.TryGetProperty("frameworkReferences", out JsonElement references))
                {
                    foreach (JsonProperty reference in references.EnumerateObject().Where(static x => !x.Name.Equals("Microsoft.NETCore.App", StringComparison.Ordinal)))
                    {
                        yield return "framework " + reference.Name;
                    }
                }
            }
        }
    }

    /// <summary>The <c>Include</c> or <c>Update</c> of every item of <paramref name="kind" />, as a package id or a project name.</summary>
    private static IEnumerable<string> References(XDocument project, string kind) =>
        project.Descendants()
            .Where(x => x.Name.LocalName == kind)
            .Select(static x => (string?) x.Attribute("Include") ?? (string?) x.Attribute("Update") ?? string.Empty)
            .Select(x => kind == "ProjectReference" ? Path.GetFileNameWithoutExtension(x.Replace('\\', '/')) : x);

    /// <summary>The keys of an assets file's <c>libraries</c>: <c>Id/Version</c>, packages and projects alike.</summary>
    private static IEnumerable<string> Libraries(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(static x => x.Name)];
    }
}
