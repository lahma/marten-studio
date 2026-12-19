using System.Text.Json;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// The Dekaf driver's fence (AGENTS.md hard rule 16, D36): DataStudio.Kafka.Dekaf references DataStudio.Kafka.Core and Dekaf (with its three codec packages) and what they bring only - no
/// shell, no Kafka module, no Confluent, no Wolverine, no database package, no Marten family and no ASP.NET Core - by project file, restore graph and built references. The other Kafka packages
/// hold the opposite fence: none of them references a Dekaf package of its own (Wolverine's Dekaf comes through WolverineFx.Kafka and is Wolverine's, as it is in a Wolverine host), nor this driver.
/// </summary>
public class KafkaDekafFenceTests
{
    /// <summary>What the driver may never reference, as the third-party families' name prefixes.</summary>
    private static readonly string[] ForbiddenFamilies = ["Marten", "JasperFx", "Weasel", "Npgsql", "Wolverine", "Confluent", "librdkafka", "Microsoft.AspNetCore", "Microsoft.JSInterop"];

    /// <summary>The projects it may never reference, exactly or below: the database modules, the Marten module, the Kafka module's adapter, the Confluent driver and the samples.</summary>
    private static readonly string[] ForbiddenDotted = ["DataStudio.Postgres", "DataStudio.Database", "DataStudio.StoreKit", "DataStudio.JasperFx", "DataStudio.Marten", "DataStudio.Kafka.Wolverine", "DataStudio.Wolverine", "DataStudio.Kafka.Confluent", "DataStudio.Sample"];

    /// <summary>The projects it may never reference, exactly: the shell, and the Kafka module that sits above the engine and the driver.</summary>
    private static readonly string[] ForbiddenExact = ["DataStudio", "DataStudio.Kafka"];

    private static bool IsForbidden(string name) =>
        ForbiddenExact.Any(forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase))
        || ForbiddenDotted.Any(forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase) || name.StartsWith(forbidden + ".", StringComparison.OrdinalIgnoreCase))
        || ForbiddenFamilies.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>One case per name the fence must catch, and the ones the driver is built on or is itself.</summary>
    [Theory]
    [InlineData("DataStudio", true)]
    [InlineData("DataStudio.Kafka", true)]
    [InlineData("DataStudio.Kafka.Wolverine", true)]
    [InlineData("DataStudio.Kafka.Confluent", true)]
    [InlineData("DataStudio.Marten", true)]
    [InlineData("DataStudio.Postgres", true)]
    [InlineData("DataStudio.Postgres.Diagnostics", true)]
    [InlineData("DataStudio.Database.Core", true)]
    [InlineData("DataStudio.Sample.Kafka", true)]
    [InlineData("Npgsql", true)]
    [InlineData("WolverineFx.Kafka", true)]
    [InlineData("Confluent.Kafka", true)]
    [InlineData("Microsoft.AspNetCore.Components", true)]
    [InlineData("DataStudio.Kafka.Core", false)]
    [InlineData("DataStudio.Kafka.Dekaf", false)]
    [InlineData("Dekaf", false)]
    [InlineData("Dekaf.Compression.Zstd", false)]
    public void The_fence_catches_each_name_it_forbids_and_no_other(string name, bool forbidden)
    {
        IsForbidden(name).Should().Be(forbidden);
    }

    [Fact]
    public void The_project_file_references_Kafka_Core_and_Dekaf_only()
    {
        XDocument project = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Kafka.Dekaf", "DataStudio.Kafka.Dekaf.csproj"));
        string[] references = [.. project.Descendants()
            .Where(static x => x.Name.LocalName is "PackageReference" or "ProjectReference")
            .Select(static x => x.Name.LocalName == "ProjectReference"
                ? Path.GetFileNameWithoutExtension(((string?) x.Attribute("Include") ?? string.Empty).Replace('\\', '/'))
                : (string?) x.Attribute("Include") ?? string.Empty)];

        references.Should().BeEquivalentTo("DataStudio.Kafka.Core", "Dekaf", "Dekaf.Compression.Lz4", "Dekaf.Compression.Zstd", "Dekaf.Compression.Snappy");
        references.Where(IsForbidden).Should().BeEmpty();
        project.Descendants().Where(static x => x.Name.LocalName == "FrameworkReference").Should().BeEmpty("the driver has no ASP.NET Core");
        ((string?) project.Root?.Attribute("Sdk")).Should().Be("Microsoft.NET.Sdk", "a Web or Razor SDK brings ASP.NET Core without a FrameworkReference line");
    }

    [Fact]
    public void What_the_driver_restores_holds_no_studio_no_Marten_family_no_Wolverine_and_no_Confluent()
    {
        string assets = RepositoryRoot.Combine("src", "DataStudio.Kafka.Dekaf", "obj", "project.assets.json");
        File.Exists(assets).Should().BeTrue($"src/DataStudio.Kafka.Dekaf has been restored to build this suite, so {assets} must exist");

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assets));
        string[] libraries = [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(static x => x.Name.Split('/')[0])];

        libraries.Should().Contain("Dekaf").And.Contain("DataStudio.Kafka.Core", "the restore graph read is the real one");
        libraries.Where(IsForbidden).Should().BeEmpty("the driver reaches only the engine and the client it drives");
    }

    [Fact]
    public void The_built_assembly_references_the_engine_and_the_client_only()
    {
        string[] references = [.. typeof(KafkaDekafExtensions).Assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

        references.Should().Contain("DataStudio.Kafka.Core").And.Contain("Dekaf");
        references.Where(IsForbidden).Should().BeEmpty("DataStudio.Kafka.Dekaf talks to DataStudio.Kafka.Core and Dekaf only");
    }

    [Fact]
    public void The_engine_grants_its_internals_to_the_driver_and_the_driver_grants_them_to_the_suites_only()
    {
        XDocument core = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Kafka.Core", "DataStudio.Kafka.Core.csproj"));
        XDocument driver = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Kafka.Dekaf", "DataStudio.Kafka.Dekaf.csproj"));

        Grants(core).Should().Contain("DataStudio.Kafka.Dekaf");
        Grants(driver).Should().BeEquivalentTo("DataStudio.Kafka.Tests", "DataStudio.Kafka.Integration.Tests");
    }

    [Fact]
    public void The_modules_engine_Confluent_driver_and_adapter_reference_neither_this_driver_nor_a_Dekaf_package_of_their_own()
    {
        foreach (string project in new[]
        {
            "src/DataStudio.Kafka/DataStudio.Kafka.csproj",
            "src/DataStudio.Kafka.Core/DataStudio.Kafka.Core.csproj",
            "src/DataStudio.Kafka.Confluent/DataStudio.Kafka.Confluent.csproj",
            "src/DataStudio.Kafka.Wolverine/DataStudio.Kafka.Wolverine.csproj",
            "tests/DataStudio.Kafka.Wolverine.Tests/DataStudio.Kafka.Wolverine.Tests.csproj",
        })
        {
            XDocument file = XDocument.Load(RepositoryRoot.Combine(project.Split('/')));
            string[] includes = [.. file.Descendants()
                .Where(static x => x.Name.LocalName is "PackageReference" or "ProjectReference")
                .Select(static x => (string?) x.Attribute("Include") ?? string.Empty)];

            includes.Should().NotContain(static x => x.Contains("DataStudio.Kafka.Dekaf", StringComparison.Ordinal), project + " references no Dekaf driver");
            includes.Should().NotContain(static x => x.StartsWith("Dekaf", StringComparison.Ordinal), project + " references no Dekaf package of its own");
        }
    }

    private static string[] Grants(XDocument project) =>
        [.. project.Descendants().Where(static x => x.Name.LocalName == "InternalsVisibleTo").Select(static x => (string?) x.Attribute("Include") ?? string.Empty)];
}
