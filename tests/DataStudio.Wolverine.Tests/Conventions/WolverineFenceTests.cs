using System.Text.Json;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Wolverine.Tests.Conventions;

/// <summary>
/// The Wolverine module's fence (AGENTS.md hard rule 16, D57): DataStudio.Wolverine references the shell and WolverineFx only - no driver, no database package, no kit, no other module, no
/// <c>WolverineFx.*</c> package - by project file, restore graph, built references and this suite's output folder. JasperFx arrives through WolverineFx, so it is allowed here; the other fences
/// forbid it where they must.
/// </summary>
public class WolverineFenceTests
{
    private const string Module = "DataStudio.Wolverine";

    /// <summary>What the module may never reference, as the third-party families' name prefixes: the database drivers and stores, the Kafka clients, and Wolverine's own add-on packages.</summary>
    private static readonly string[] ForbiddenFamilies =
    [
        "Npgsql", "Marten", "Weasel", "Fisher", "Polecat",
        "Microsoft.Data.Sqlite", "SQLitePCLRaw", "Microsoft.Data.SqlClient", "MySql", "Oracle",
        "Confluent", "Dekaf", "librdkafka",
        "WolverineFx.",
    ];

    /// <summary>The studio projects it may never reference, exactly or below: every module, kit, engine and sample but the shell.</summary>
    private static readonly string[] ForbiddenDotted =
    [
        "DataStudio.Postgres", "DataStudio.Database", "DataStudio.StoreKit", "DataStudio.JasperFx", "DataStudio.Marten", "DataStudio.Sqlite", "DataStudio.Fisher",
        "DataStudio.Kafka", "DataStudio.Sample",
    ];

    private static bool IsForbidden(string name) =>
        ForbiddenDotted.Any(forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase) || name.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase))
        || ForbiddenFamilies.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        || (name.StartsWith("DataStudio.", StringComparison.OrdinalIgnoreCase) && !name.Equals(Module, StringComparison.OrdinalIgnoreCase) && !name.Equals(Module + ".Tests", StringComparison.OrdinalIgnoreCase));

    /// <summary>What WolverineFx itself brings and is no add-on: its Roslyn analyzers, which run at build time and are no assembly of the module's output.</summary>
    private static readonly string[] BroughtByWolverineFx = ["WolverineFx.Analyzers"];

    /// <summary>The names an assembly the module's compiled code references may have: the shell, Wolverine and JasperFx (which it brings), and the framework's.</summary>
    private static bool IsAllowedReference(string name) =>
        name is "DataStudio" or "Wolverine" or "netstandard" or "mscorlib" or "System"
        || name.StartsWith("JasperFx", StringComparison.Ordinal)
        || name.StartsWith("System.", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.", StringComparison.Ordinal);

    /// <summary>One case per name the fence must catch, and the three the module is built on or is itself.</summary>
    [Theory]
    [InlineData("DataStudio", false)]
    [InlineData("DataStudio.Wolverine", false)]
    [InlineData("WolverineFx", false)]
    [InlineData("JasperFx", false)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("WolverineFx.Postgresql", true)]
    [InlineData("WolverineFx.Marten", true)]
    [InlineData("DataStudio.Kafka", true)]
    [InlineData("DataStudio.Kafka.Wolverine", true)]
    [InlineData("DataStudio.Marten", true)]
    [InlineData("DataStudio.Postgres", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Database", true)]
    [InlineData("DataStudio.Database.Core", true)]
    [InlineData("DataStudio.JasperFx", true)]
    [InlineData("DataStudio.Sqlite", true)]
    [InlineData("DataStudio.Fisher", true)]
    [InlineData("DataStudio.Sample.Kafka", true)]
    [InlineData("DataStudio.SomethingNew", true)]
    [InlineData("Npgsql", true)]
    [InlineData("Weasel.Postgresql", true)]
    [InlineData("Marten", true)]
    [InlineData("Fisher", true)]
    [InlineData("Microsoft.Data.Sqlite", true)]
    [InlineData("Confluent.Kafka", true)]
    [InlineData("Dekaf", true)]
    [InlineData("librdkafka.redist", true)]
    public void The_fence_catches_each_name_it_forbids_and_no_other(string name, bool forbidden)
    {
        IsForbidden(name).Should().Be(forbidden);
    }

    [Fact]
    public void The_project_file_references_the_shell_and_WolverineFx_only()
    {
        XDocument project = XDocument.Load(RepositoryRoot.Combine("src", Module, Module + ".csproj"));
        string[] references = [.. project.Descendants()
            .Where(static x => x.Name.LocalName is "PackageReference" or "ProjectReference")
            .Select(static x => x.Name.LocalName == "ProjectReference"
                ? Path.GetFileNameWithoutExtension(((string?) x.Attribute("Include") ?? string.Empty).Replace('\\', '/'))
                : (string?) x.Attribute("Include") ?? string.Empty)];

        references.Should().BeEquivalentTo("DataStudio", "WolverineFx");
        references.Where(IsForbidden).Should().BeEmpty();
        project.Descendants().Where(static x => x.Name.LocalName == "FrameworkReference").Select(static x => (string?) x.Attribute("Include")).Should().Equal("Microsoft.AspNetCore.App");
    }

    [Fact]
    public void What_the_module_restores_holds_no_driver_no_store_no_Kafka_client_no_other_Wolverine_package_and_no_other_studio_project()
    {
        string assets = RepositoryRoot.Combine("src", Module, "obj", "project.assets.json");
        File.Exists(assets).Should().BeTrue($"src/{Module} has been restored to build this suite, so {assets} must exist");

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assets));
        string[] libraries = [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(static x => x.Name.Split('/')[0])];

        libraries.Should().Contain("WolverineFx").And.Contain("DataStudio").And.Contain("JasperFx", "WolverineFx brings JasperFx, and the graph read is the real one");
        libraries.Where(static x => IsForbidden(x) && !BroughtByWolverineFx.Contains(x, StringComparer.OrdinalIgnoreCase)).Should().BeEmpty(
            "WolverineFx brings JasperFx and the Microsoft.Extensions family, and none of a database driver, a store, a Kafka client, a WolverineFx add-on or another studio package");
    }

    [Fact]
    public void The_built_assembly_references_the_shell_Wolverine_JasperFx_and_the_framework_only()
    {
        string[] references = [.. typeof(WolverineModuleOptions).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        references.Should().Contain("DataStudio");
        references.Should().Contain("Wolverine");
        references.Where(static x => !IsAllowedReference(x)).Should().BeEmpty("DataStudio.Wolverine talks to the shell and Wolverine, and the framework");
        references.Where(IsForbidden).Should().BeEmpty();
    }

    [Fact]
    public void The_JasperFx_source_generator_does_not_run_over_the_module()
    {
        // WolverineFx references the generator with PrivateAssets="none"; its marker attribute would put a JasperFx type on a shipped assembly.
        typeof(WolverineModuleOptions).Assembly.GetCustomAttributes(inherit: false)
            .Select(static x => x.GetType().FullName ?? string.Empty)
            .Should().NotContain(static x => x.Contains("JasperFx", StringComparison.Ordinal));
        File.ReadAllText(RepositoryRoot.Combine("src", Module, Module + ".csproj")).Should().Contain("WolverineModuleWithoutTheJasperFxSourceGenerator");
    }

    [Fact]
    public void This_suites_output_folder_holds_the_shell_and_Wolverine_and_no_other_studio_package_no_driver_and_no_store()
    {
        string[] files = [.. Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll").Select(static x => Path.GetFileNameWithoutExtension(x))];

        files.Should().Contain("DataStudio").And.Contain(Module).And.Contain("Wolverine").And.Contain("JasperFx");
        files.Where(IsForbidden).Should().BeEmpty("the output folder is the proof, at the file level, that the module brings no driver, no store and no other module");
    }

    [Fact]
    public void The_module_grants_nothing_to_another_package_and_nothing_references_it_but_its_tests()
    {
        // The shell grants the module its internals; the module grants only its own two test projects.
        XDocument project = XDocument.Load(RepositoryRoot.Combine("src", Module, Module + ".csproj"));
        string[] grants = [.. project.Descendants().Where(static x => x.Name.LocalName == "InternalsVisibleTo").Select(static x => (string?) x.Attribute("Include") ?? string.Empty)];

        grants.Should().BeEquivalentTo("DataStudio.Wolverine.Tests", "DataStudio.Wolverine.Integration.Tests");

        foreach (string other in Directory.EnumerateFiles(RepositoryRoot.Combine("src"), "*.csproj", SearchOption.AllDirectories)
                     .Where(static x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !x.Contains(Module + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            File.ReadAllText(other).Should().NotContain(Module + ".csproj", $"{Path.GetFileName(other)} must not reference the Wolverine module: a module is above every package it does not bring");
        }
    }
}
