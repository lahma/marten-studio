using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The fence around <c>DataStudio.JasperFx</c>, the store kit under every event-store module (hard rule 16, in the shape of the database kit's): it references the shell, the database core,
/// the database kit, ASP.NET Core and <c>JasperFx.Events</c> with what it brings, and nothing else - no store library (Marten, Fisher), no Weasel, no database driver, no Kafka client and no
/// module - at its project file, at its restore graph and at its built assembly's references, and its code names none of Marten, Npgsql, Postgres or Fisher. A host that takes one store
/// module must never get another's library through the kit, and Fisher builds on it without it knowing the module exists.
/// </summary>
/// <remarks>
/// <b>A missing restore record fails; it never skips</b> (D19's rule): this suite cannot have been built without restoring the kit, so an absent <c>project.assets.json</c> is a moved file or a
/// broken build. Each check has a synthetic theory proving it can fail, and the real checks each assert what they read is not nothing. The kit holds one anchor type until the first page moves in, so
/// the built-references check reads that assembly's references as they are: the check is meant to stay, and to start proving the shell and the core are referenced when code does.
/// </remarks>
public class StoreKitFenceTests
{
    private const string Kit = "DataStudio.JasperFx";

    /// <summary>The three projects of the family the kit may reference: the shell it draws into, the database core and the database kit.</summary>
    private static readonly string[] AllowedProjects = ["DataStudio", "DataStudio.Database.Core", "DataStudio.Database"];

    /// <summary>
    /// The prefixes of what the kit may never reference, as an assembly, a package or a project: every store library and driver, every Kafka client and every module of the family. <c>JasperFx</c>
    /// is not among them: <c>JasperFx.Events</c> is the kit's one package. <c>DataStudio.JasperFx</c> itself is the kit.
    /// </summary>
    private static readonly string[] Forbidden =
    [
        "Npgsql", "Microsoft.Data.Sqlite", "SQLitePCLRaw",
        "Marten", "Fisher", "Weasel", "Polecat",
        "Confluent", "Dekaf", "Wolverine", "librdkafka",
        "DataStudio.Postgres", "DataStudio.Marten", "DataStudio.Kafka", "DataStudio.Sqlite", "DataStudio.Fisher",
    ];

    /// <summary>A name the kit's code may not bind: a store, a driver or a module, as a word or the head of a qualified name.</summary>
    private static readonly Regex ForeignName = new(
        @"(?<![A-Za-z0-9_])(?:Marten|Npgsql|Postgres|Fisher)",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    /// <summary>A Razor comment, a C# block comment or a whole line that is a C# line comment: prose.</summary>
    private static readonly Regex RazorComment = new(@"@\*[\s\S]*?\*@|/\*[\s\S]*?\*/|^[ \t]*//[^\n]*", RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    private static bool IsForbidden(string name) =>
        Forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static string[] SourceFiles() =>
    [
        .. Directory.EnumerateFiles(RepositoryRoot.Combine("src", Kit), "*.*", SearchOption.AllDirectories)
            .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
    ];

    [Fact]
    public void The_project_file_references_the_shell_the_core_the_database_kit_asp_net_core_and_JasperFx_Events_and_nothing_else()
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", Kit, Kit + ".csproj"));

        // Not vacuous: the file is the real one.
        References(document, "ProjectReference").Should().Contain("DataStudio").And.Contain("DataStudio.Database.Core").And.Contain("DataStudio.Database");

        ForbiddenInProject(document).Should().BeEmpty("the kit's project names no store library, no driver, no Kafka client and no module: " + string.Join(", ", ForbiddenInProject(document)));
        References(document, "ProjectReference").Should().BeEquivalentTo(AllowedProjects, "the kit is built on the shell, the core and the database kit alone");
        References(document, "PackageReference").Should().Equal(["JasperFx.Events"], "the kit takes the event-store vocabulary and no other package");
        References(document, "FrameworkReference").Should().Equal("Microsoft.AspNetCore.App");
    }

    [Fact]
    public void What_the_project_restores_holds_no_store_library_driver_or_other_module()
    {
        string assets = RepositoryRoot.Combine("src", Kit, "obj", "project.assets.json");

        File.Exists(assets).Should().BeTrue(
            $"src/{Kit} has been restored to build this suite, so {assets} must exist; if the restore output moved, move this check with it");

        string json = File.ReadAllText(assets);
        string[] libraries = [.. Libraries(json).Select(static x => x.Split('/')[0])];

        // Not vacuous: the graph is read, and holds the three projects and the one package with what it brings.
        libraries.Should().Contain("DataStudio").And.Contain("DataStudio.Database.Core").And.Contain("DataStudio.Database").And.Contain("JasperFx.Events").And.Contain("JasperFx");

        ForbiddenInAssets(json).Should().BeEmpty("the kit's restore graph holds the shell, the cores and JasperFx.Events and what they bring: " + string.Join(", ", ForbiddenInAssets(json)));
    }

    [Fact]
    public void The_built_assembly_references_no_store_library_driver_or_other_module()
    {
        string[] references = [.. typeof(DataStudio.StoreKit.StoreKitAssembly).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        // Not vacuous: the list is the real one (the framework's, at the least).
        references.Should().NotBeEmpty().And.Contain("System.Runtime");

        references.Where(IsForbidden).Should().BeEmpty(
            "DataStudio.JasperFx.dll is the kit alone: " + string.Join(", ", references.Where(IsForbidden)));
    }

    /// <summary>The kit's code names none of Marten, Npgsql, Postgres or Fisher: not a using, not a qualified name, not a type. Comments and strings are prose and never fail it.</summary>
    [Fact]
    public void No_source_file_of_the_kit_names_Marten_Npgsql_Postgres_or_Fisher()
    {
        string[] files = SourceFiles();

        files.Should().NotBeEmpty("a scan of nothing passes for the wrong reason");
        files.Should().Contain(static x => x.EndsWith(".cs", StringComparison.Ordinal));

        string[] offenders =
        [
            .. files
                .SelectMany(static x => Names(File.ReadAllText(x), x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)).Select(name => SourceScanner.Relative(x) + ": " + name))
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty("the kit binds none of a store library, a driver or a module: " + string.Join("; ", offenders));
    }

    /// <summary>The name test, on synthetic names: the stores, the drivers, the clients and the modules are found, and the shell, the cores, JasperFx and the framework are not.</summary>
    [Theory]
    [InlineData("Npgsql", true)]
    [InlineData("Microsoft.Data.Sqlite.Core", true)]
    [InlineData("SQLitePCLRaw.core", true)]
    [InlineData("Marten", true)]
    [InlineData("Marten.AspNetCore", true)]
    [InlineData("Fisher", true)]
    [InlineData("Weasel.Sqlite", true)]
    [InlineData("Polecat", true)]
    [InlineData("Confluent.Kafka", true)]
    [InlineData("Dekaf.Compression.Zstd", true)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("librdkafka.redist", true)]
    [InlineData("DataStudio.Postgres", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Marten", true)]
    [InlineData("DataStudio.Fisher", true)]
    [InlineData("DataStudio.Sqlite", true)]
    [InlineData("DataStudio.Kafka.Core", true)]
    [InlineData("JasperFx.Events", false)]
    [InlineData("JasperFx", false)]
    [InlineData("DataStudio", false)]
    [InlineData("DataStudio.Database", false)]
    [InlineData("DataStudio.Database.Core", false)]
    [InlineData("Microsoft.AspNetCore.Components", false)]
    [InlineData("Microsoft.Extensions.Hosting", false)]
    [InlineData("System.Linq.Dynamic.Core", false)]
    public void The_name_test_finds_what_the_kit_may_not_reference_and_nothing_else(string name, bool forbidden)
    {
        IsForbidden(name).Should().Be(forbidden);
    }

    /// <summary>The project-file half, on synthetic project text.</summary>
    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"JasperFx.Events\" /></ItemGroup></Project>", "")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Marten\" /></ItemGroup></Project>", "Marten")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Npgsql\" /></ItemGroup></Project>", "Npgsql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Weasel.Postgresql\" /></ItemGroup></Project>", "Weasel.Postgresql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Microsoft.Data.Sqlite.Core\" /></ItemGroup></Project>", "Microsoft.Data.Sqlite.Core")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Postgres/DataStudio.Postgres.csproj\" /></ItemGroup></Project>", "DataStudio.Postgres")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Sqlite/DataStudio.Sqlite.csproj\" /></ItemGroup></Project>", "DataStudio.Sqlite")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Kafka.Core/DataStudio.Kafka.Core.csproj\" /></ItemGroup></Project>", "DataStudio.Kafka.Core")]
    public void A_forbidden_reference_is_found_in_a_project_file(string text, string expected)
    {
        ForbiddenInProject(XDocument.Parse(text)).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The assets half, on a synthetic assets file shaped as NuGet writes one.</summary>
    [Theory]
    [InlineData("""{ "libraries": { "DataStudio/3.0.0": { "type": "project" }, "JasperFx.Events/3.20.0": { "type": "package" } } }""", "")]
    [InlineData("""{ "libraries": { "DataStudio/3.0.0": { "type": "project" }, "Marten/10.0.0-rc.4": { "type": "package" } } }""", "Marten/10.0.0-rc.4")]
    [InlineData("""{ "libraries": { "Weasel.Core/10.0.0": { "type": "package" } } }""", "Weasel.Core/10.0.0")]
    [InlineData("""{ "libraries": { "Npgsql/11.0.0": { "type": "package" } } }""", "Npgsql/11.0.0")]
    [InlineData("""{ "libraries": { "DataStudio.Postgres/3.0.0": { "type": "project", "path": "../DataStudio.Postgres/DataStudio.Postgres.csproj" } } }""", "DataStudio.Postgres/3.0.0")]
    public void A_forbidden_library_is_found_in_an_assets_file(string json, string expected)
    {
        ForbiddenInAssets(json).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The source half, on synthetic text: a name is found in code and in markup, and prose, a comment, a string and a neighbouring word are not.</summary>
    [Theory]
    [InlineData("internal sealed class Anchor { }", false, "")]
    [InlineData("using Marten;", false, "Marten")]
    [InlineData("using Npgsql;", false, "Npgsql")]
    [InlineData("var x = new NpgsqlConnection();", false, "Npgsql")]
    [InlineData("using DataStudio.Postgres.Services;", false, "Postgres")]
    [InlineData("using DataStudio.Fisher;", false, "Fisher")]
    [InlineData("// the Marten module draws it; Npgsql, Postgres and Fisher are not named here", false, "")]
    [InlineData("string s = \"as Postgres prints it\";", false, "")]
    [InlineData("var y = ReMartenize; var z = NotMarten;", false, "")]
    [InlineData("@using DataStudio.Marten.Services\n<p>None of these belong to anyone.</p>", true, "Marten")]
    [InlineData("@* @using Npgsql *@\n<p>What the store said</p>", true, "")]
    [InlineData("@using DataStudio.StoreKit\n<p>A store, a stream, a tenant and a projection</p>", true, "")]
    public void A_store_library_driver_or_module_name_is_found_in_source_text(string text, bool razor, string expected)
    {
        Names(text, razor).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The names a file binds: matches in its code with comments and C# strings blanked (a C# file), or in its markup and code with Razor comments removed (a Razor file).</summary>
    private static IEnumerable<string> Names(string text, bool razor)
    {
        string code = razor ? RazorComment.Replace(text, string.Empty) : SourceScanner.StripCommentsAndStrings(text);

        foreach (Match match in ForeignName.Matches(code))
        {
            yield return match.Value;
        }
    }

    /// <summary>What a project file names that the kit may not: a package or a project.</summary>
    private static IEnumerable<string> ForbiddenInProject(XDocument project) =>
        References(project, "PackageReference").Concat(References(project, "ProjectReference")).Where(IsForbidden);

    /// <summary>What an assets file holds that the kit may not: a library.</summary>
    private static IEnumerable<string> ForbiddenInAssets(string json) =>
        Libraries(json).Where(static x => IsForbidden(x.Split('/')[0]));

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
