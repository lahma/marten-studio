using System.Text.Json;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// The Confluent driver's fence (AGENTS.md hard rule 16, D36): DataStudio.Kafka.Confluent references DataStudio.Kafka.Core and Confluent.Kafka only - no shell, no Kafka module, no
/// Wolverine, no database package, no Marten family, no Dekaf and no ASP.NET Core - by project file, restore graph and built references. The other Kafka packages hold the opposite
/// fence: none of them names a driver or a client (<c>KafkaCoreFenceTests</c>, <c>KafkaFenceTests</c> and <c>KafkaWolverineFenceTests</c>).
/// </summary>
public class KafkaConfluentFenceTests
{
    /// <summary>What the driver may never reference, as the third-party families' name prefixes.</summary>
    private static readonly string[] ForbiddenFamilies = ["Marten", "JasperFx", "Weasel", "Npgsql", "Wolverine", "Dekaf", "Microsoft.AspNetCore", "Microsoft.JSInterop"];

    /// <summary>The projects it may never reference, exactly or below: the database modules, the Marten module, the Kafka module's adapter and the samples.</summary>
    private static readonly string[] ForbiddenDotted = ["DataStudio.Postgres", "DataStudio.Database", "DataStudio.StoreKit", "DataStudio.JasperFx", "DataStudio.Marten", "DataStudio.Kafka.Wolverine", "DataStudio.Wolverine", "DataStudio.Sample"];

    /// <summary>The projects it may never reference, exactly: the shell, and the Kafka module that sits above the engine and the driver.</summary>
    private static readonly string[] ForbiddenExact = ["DataStudio", "DataStudio.Kafka"];

    private static bool IsForbidden(string name) =>
        ForbiddenExact.Any(forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase))
        || ForbiddenDotted.Any(forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase) || name.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase))
        || ForbiddenFamilies.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>One case per name the fence must catch, and the three the driver is built on or is itself.</summary>
    [Theory]
    [InlineData("DataStudio", true)]
    [InlineData("DataStudio.Kafka", true)]
    [InlineData("DataStudio.Kafka.Wolverine", true)]
    [InlineData("DataStudio.Marten", true)]
    [InlineData("DataStudio.Postgres", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Database.Core", true)]
    [InlineData("DataStudio.Sample.Kafka", true)]
    [InlineData("Npgsql", true)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("Dekaf", true)]
    [InlineData("Microsoft.AspNetCore.Components", true)]
    [InlineData("DataStudio.Kafka.Core", false)]
    [InlineData("DataStudio.Kafka.Confluent", false)]
    [InlineData("Confluent.Kafka", false)]
    public void The_fence_catches_each_name_it_forbids_and_no_other(string name, bool forbidden)
    {
        IsForbidden(name).Should().Be(forbidden);
    }

    [Fact]
    public void The_project_file_references_Kafka_Core_and_Confluent_Kafka_only()
    {
        XDocument project = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Kafka.Confluent", "DataStudio.Kafka.Confluent.csproj"));
        string[] references = [.. project.Descendants()
            .Where(static x => x.Name.LocalName is "PackageReference" or "ProjectReference")
            .Select(static x => x.Name.LocalName == "ProjectReference"
                ? Path.GetFileNameWithoutExtension(((string?) x.Attribute("Include") ?? string.Empty).Replace('\\', '/'))
                : (string?) x.Attribute("Include") ?? string.Empty)];

        references.Should().BeEquivalentTo("DataStudio.Kafka.Core", "Confluent.Kafka");
        references.Where(IsForbidden).Should().BeEmpty();
        project.Descendants().Where(static x => x.Name.LocalName == "FrameworkReference").Should().BeEmpty("the driver has no ASP.NET Core");
        ((string?) project.Root?.Attribute("Sdk")).Should().Be("Microsoft.NET.Sdk", "a Web or Razor SDK brings ASP.NET Core without a FrameworkReference line");
    }

    [Fact]
    public void What_the_driver_restores_holds_no_studio_no_Marten_family_no_Wolverine_and_no_Dekaf()
    {
        string assets = RepositoryRoot.Combine("src", "DataStudio.Kafka.Confluent", "obj", "project.assets.json");
        File.Exists(assets).Should().BeTrue($"src/DataStudio.Kafka.Confluent has been restored to build this suite, so {assets} must exist");

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assets));
        string[] libraries = [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(static x => x.Name.Split('/')[0])];

        libraries.Should().Contain("Confluent.Kafka").And.Contain("DataStudio.Kafka.Core", "the restore graph read is the real one");
        libraries.Where(IsForbidden).Should().BeEmpty("the driver reaches only the engine and the client it drives");
    }

    [Fact]
    public void The_built_assembly_references_the_engine_and_the_client_only()
    {
        string[] references = [.. typeof(KafkaConfluentExtensions).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        references.Should().Contain("DataStudio.Kafka.Core").And.Contain("Confluent.Kafka");
        references.Where(IsForbidden).Should().BeEmpty("DataStudio.Kafka.Confluent talks to DataStudio.Kafka.Core and Confluent.Kafka only");
    }

    [Fact]
    public void The_engine_grants_its_internals_to_the_driver_and_the_driver_grants_them_to_the_suites_only()
    {
        XDocument core = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Kafka.Core", "DataStudio.Kafka.Core.csproj"));
        XDocument driver = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Kafka.Confluent", "DataStudio.Kafka.Confluent.csproj"));

        Grants(core).Should().Contain("DataStudio.Kafka.Confluent");
        Grants(driver).Should().BeEquivalentTo("DataStudio.Kafka.Tests", "DataStudio.Kafka.Integration.Tests");
    }

    [Fact]
    public void The_modules_adapters_and_the_Wolverine_suite_do_not_reference_the_driver()
    {
        foreach (string project in new[]
        {
            "src/DataStudio.Kafka/DataStudio.Kafka.csproj",
            "src/DataStudio.Kafka.Core/DataStudio.Kafka.Core.csproj",
            "src/DataStudio.Kafka.Wolverine/DataStudio.Kafka.Wolverine.csproj",
            "tests/DataStudio.Kafka.Wolverine.Tests/DataStudio.Kafka.Wolverine.Tests.csproj",
        })
        {
            File.ReadAllText(RepositoryRoot.Combine(project.Split('/'))).Should().NotContain("DataStudio.Kafka.Confluent.csproj", project + " references no driver");
        }
    }

    private static string[] Grants(XDocument project) =>
        [.. project.Descendants().Where(static x => x.Name.LocalName == "InternalsVisibleTo").Select(static x => (string?) x.Attribute("Include") ?? string.Empty)];
}
