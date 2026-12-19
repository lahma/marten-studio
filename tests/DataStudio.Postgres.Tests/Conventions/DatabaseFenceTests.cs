using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Postgres.Tests.Conventions;

/// <summary>
/// The fence around <c>DataStudio.Database</c>, the database kit under every database module (hard rule 16, in the shape of <see cref="DatabaseCoreFenceTests" />): it references the
/// shell, the database core and ASP.NET Core and nothing else - no database driver, no store library, no Kafka client and no other module - at its project file, at its restore
/// graph and at its built assembly's references, and its code binds no type of any of those. A host that takes one database module must never get another module's driver through
/// the kit, and a module added later (SQLite, Fisher) builds on it without it knowing it exists.
/// </summary>
/// <remarks>
/// <b>A missing restore record fails; it never skips</b> (D19's rule): this suite cannot have been built without restoring the kit, so an absent <c>project.assets.json</c> is a moved
/// file or a broken build. Each check has a synthetic theory proving it can fail, and the real checks each assert what they read is not nothing. Comments, and the sentences a page says,
/// may still name Postgres or Marten where they describe what a module does: the fence is about what the kit binds, which is what the compiler would not catch in a reference it
/// takes to a package it should not have (the third check) and in a name written as text (the fourth).
/// </remarks>
public class DatabaseFenceTests
{
    private const string Kit = "DataStudio.Database";

    /// <summary>The two projects of the family the kit may reference: the shell it draws into and the core under it.</summary>
    private static readonly string[] AllowedProjects = ["DataStudio", "DataStudio.Database.Core"];

    /// <summary>
    /// The prefixes of what the kit may never reference, as an assembly, a package or a project: every driver and store library, every Kafka client and every module of the family
    /// (<c>DataStudio.Postgres*</c>, <c>DataStudio.Marten</c>, <c>DataStudio.Kafka*</c>, <c>DataStudio.Sqlite</c>, <c>DataStudio.Fisher</c>).
    /// </summary>
    private static readonly string[] Forbidden =
    [
        "Npgsql", "Microsoft.Data.Sqlite", "SQLitePCLRaw",
        "Marten", "JasperFx", "Weasel",
        "Confluent", "Dekaf", "Wolverine", "librdkafka",
        "DataStudio.Postgres", "DataStudio.Marten", "DataStudio.Kafka", "DataStudio.Sqlite", "DataStudio.Fisher", "DataStudio.Wolverine", "DataStudio.JasperFx",
    ];

    /// <summary>A using directive of, or a qualified name in, a namespace the kit may not bind.</summary>
    private static readonly Regex ForeignName = new(
        @"(?<![\w.])(?:global::)?(?:Npgsql\w*|Microsoft\.Data\.Sqlite\w*|SQLitePCL\w*|JasperFx|Weasel|Confluent|Dekaf|Wolverine|DataStudio\.(?:Postgres|Marten|Kafka|Sqlite|Fisher|JasperFx|StoreKit))\b",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    /// <summary>
    /// A using directive of Marten. It begins with the line's own indentation and not with <c>\s*</c>, which would also take the blank lines
    /// that follow and walk a long run of them again from each of its lines (the scanner blanks a string to spaces and keeps its line breaks).
    /// </summary>
    private static readonly Regex ForeignMartenUsing = new(
        @"^[^\S\n]*@?(?:global\s+)?using\s+(?:static\s+)?(?:\w+\s*=\s*)?(?:global::)?Marten\b",
        RegexOptions.Multiline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    /// <summary>A Razor comment, a C# block comment or a whole line that is a C# line comment (a <c>@code</c> block's documentation): prose.</summary>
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
    public void The_project_file_references_the_shell_the_core_and_asp_net_core_and_nothing_else()
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", Kit, Kit + ".csproj"));

        // Not vacuous: the file is the real one.
        References(document, "ProjectReference").Should().Contain("DataStudio").And.Contain("DataStudio.Database.Core");

        ForbiddenInProject(document).Should().BeEmpty("the kit's project names no driver, no store library, no Kafka client and no module: " + string.Join(", ", ForbiddenInProject(document)));
        References(document, "ProjectReference").Should().BeEquivalentTo(AllowedProjects, "the kit is built on the shell and the core alone");
        References(document, "PackageReference").Should().BeEmpty("the kit takes no package: what it needs is in the framework reference and the two projects");
        References(document, "FrameworkReference").Should().Equal("Microsoft.AspNetCore.App");
    }

    [Fact]
    public void What_the_project_restores_holds_no_driver_store_library_or_other_module()
    {
        string assets = RepositoryRoot.Combine("src", Kit, "obj", "project.assets.json");

        File.Exists(assets).Should().BeTrue(
            $"src/{Kit} has been restored to build this suite, so {assets} must exist; if the restore output moved, move this check with it");

        string json = File.ReadAllText(assets);

        // Not vacuous: the graph is read, and holds the two projects.
        Libraries(json).Select(static x => x.Split('/')[0]).Should().Contain("DataStudio").And.Contain("DataStudio.Database.Core");

        ForbiddenInAssets(json).Should().BeEmpty("the kit's restore graph holds the shell and the core and what they bring: " + string.Join(", ", ForbiddenInAssets(json)));
    }

    [Fact]
    public void The_built_assembly_references_no_driver_store_library_or_other_module()
    {
        string[] references = [.. typeof(DataStudio.Database.Services.Settings.DatabaseKitRegistration).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        // Not vacuous: the list is the real one.
        references.Should().Contain("DataStudio").And.Contain("DataStudio.Database.Core");

        references.Where(IsForbidden).Should().BeEmpty(
            "DataStudio.Database.dll is the kit alone: " + string.Join(", ", references.Where(IsForbidden)));
    }

    /// <summary>
    /// No code of the kit binds a driver, a store library or a module: no using directive, no qualified name and no <c>@using</c> of one, in a C# file or in a Razor file's markup and
    /// code. Comments are prose and never fail it.
    /// </summary>
    [Fact]
    public void No_source_file_of_the_kit_binds_a_driver_a_store_library_or_a_module()
    {
        string[] files = SourceFiles();

        files.Should().HaveCountGreaterThan(80, "the kit is some hundred files, so a scan of a fraction of it passes for the wrong reason");
        files.Should().Contain(static x => x.EndsWith(".razor", StringComparison.Ordinal)).And.Contain(static x => x.EndsWith(".cs", StringComparison.Ordinal));

        string[] offenders =
        [
            .. files
                .SelectMany(static x => Binds(File.ReadAllText(x), x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)).Select(name => SourceScanner.Relative(x) + ": " + name))
                .Order(StringComparer.Ordinal),
        ];

        offenders.Should().BeEmpty("the kit binds none of a driver, a store library or a module: " + string.Join("; ", offenders));
    }

    /// <summary>The name test, on synthetic names: the drivers, the stores, the clients and the modules are found, and the shell, the core and the framework are not.</summary>
    [Theory]
    [InlineData("Npgsql", true)]
    [InlineData("npgsql.opentelemetry", true)]
    [InlineData("Microsoft.Data.Sqlite.Core", true)]
    [InlineData("SQLitePCLRaw.core", true)]
    [InlineData("Marten", true)]
    [InlineData("JasperFx.Events", true)]
    [InlineData("Weasel.Sqlite", true)]
    [InlineData("Confluent.Kafka", true)]
    [InlineData("Dekaf.Compression.Zstd", true)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("librdkafka.redist", true)]
    [InlineData("DataStudio.Postgres", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Marten", true)]
    [InlineData("DataStudio.Kafka.Core", true)]
    [InlineData("DataStudio.Sqlite", true)]
    [InlineData("DataStudio.Fisher", true)]
    [InlineData("DataStudio.JasperFx", true)]
    [InlineData("DataStudio", false)]
    [InlineData("DataStudio.Database.Core", false)]
    [InlineData("Microsoft.AspNetCore.Components", false)]
    [InlineData("Microsoft.Extensions.Logging.Abstractions", false)]
    [InlineData("System.Data.Common", false)]
    public void The_name_test_finds_what_the_kit_may_not_reference_and_nothing_else(string name, bool forbidden)
    {
        IsForbidden(name).Should().Be(forbidden);
    }

    /// <summary>The project-file half, on synthetic project text.</summary>
    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio/DataStudio.csproj\" /></ItemGroup></Project>", "")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Npgsql\" /></ItemGroup></Project>", "Npgsql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Microsoft.Data.Sqlite.Core\" /></ItemGroup></Project>", "Microsoft.Data.Sqlite.Core")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><PackageReference Include=\"Weasel.Postgresql\" /></ItemGroup></Project>", "Weasel.Postgresql")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Postgres.Diagnostics/DataStudio.Postgres.Diagnostics.csproj\" /></ItemGroup></Project>", "DataStudio.Postgres.Diagnostics")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><ItemGroup><ProjectReference Include=\"../DataStudio.Sqlite/DataStudio.Sqlite.csproj\" /></ItemGroup></Project>", "DataStudio.Sqlite")]
    public void A_forbidden_reference_is_found_in_a_project_file(string text, string expected)
    {
        ForbiddenInProject(XDocument.Parse(text)).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The assets half, on a synthetic assets file shaped as NuGet writes one.</summary>
    [Theory]
    [InlineData("""{ "libraries": { "DataStudio/3.0.0": { "type": "project" }, "DataStudio.Database.Core/3.0.0": { "type": "project" } } }""", "")]
    [InlineData("""{ "libraries": { "DataStudio/3.0.0": { "type": "project" }, "Npgsql/9.0.4": { "type": "package" } } }""", "Npgsql/9.0.4")]
    [InlineData("""{ "libraries": { "SQLitePCLRaw.core/2.1.10": { "type": "package" } } }""", "SQLitePCLRaw.core/2.1.10")]
    [InlineData("""{ "libraries": { "DataStudio.Postgres/3.0.0": { "type": "project", "path": "../DataStudio.Postgres/DataStudio.Postgres.csproj" } } }""", "DataStudio.Postgres/3.0.0")]
    public void A_forbidden_library_is_found_in_an_assets_file(string json, string expected)
    {
        ForbiddenInAssets(json).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The source half, on synthetic text: a bound name is found in code and in markup, and prose, a comment and a neighbouring word are not.</summary>
    [Theory]
    [InlineData("internal sealed class Scope { }", false, "")]
    [InlineData("using Npgsql;", false, "Npgsql")]
    [InlineData("using DataStudio.Postgres.Services;", false, "DataStudio.Postgres")]
    [InlineData("using Marten;", false, "using Marten")]
    [InlineData("// using Npgsql; the Postgres module reads it", false, "")]
    [InlineData("var x = new NpgsqlConnection();", false, "NpgsqlConnection")]
    [InlineData("string s = \"as Postgres prints it\";", false, "")]
    [InlineData("@using DataStudio.Marten.Services\n<p>None of these belong to Marten.</p>", true, "DataStudio.Marten")]
    [InlineData("@* @using Npgsql *@\n<p>What Postgres said</p>", true, "")]
    [InlineData("@using DataStudio.Database.Services\n<p>A database, a source, a tenant and a scope</p>", true, "")]
    public void A_bound_driver_store_library_or_module_is_found_in_source_text(string text, bool razor, string expected)
    {
        Binds(text, razor).Should().Equal(expected.Length == 0 ? Array.Empty<string>() : new[] { expected });
    }

    /// <summary>The names a file binds: matches in its code with comments and C# strings blanked (a C# file), or in its markup and code with Razor comments removed (a Razor file).</summary>
    private static IEnumerable<string> Binds(string text, bool razor)
    {
        string code = razor ? RazorComment.Replace(text, string.Empty) : SourceScanner.StripCommentsAndStrings(text);

        foreach (Match match in ForeignName.Matches(code))
        {
            // Razor prose may say "DataStudio.Postgres" never; markup that does is a bound name here. Prose in a Razor file is not asked for namespaces.
            yield return match.Value;
        }

        if (ForeignMartenUsing.IsMatch(code))
        {
            yield return "using Marten";
        }
    }

    /// <summary>What a project file names that the kit may not: a package, a project or a web SDK other than the Razor one.</summary>
    private static IEnumerable<string> ForbiddenInProject(XDocument project)
    {
        foreach (string reference in References(project, "PackageReference").Concat(References(project, "ProjectReference")).Where(IsForbidden))
        {
            yield return reference;
        }
    }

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
