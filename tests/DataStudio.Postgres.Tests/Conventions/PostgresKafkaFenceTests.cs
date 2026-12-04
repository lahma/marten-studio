using System.Text.Json;
using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Postgres.Tests.Conventions;

/// <summary>
/// The other half of hard rule 16, for the Kafka module (D34): The Postgres module, DataStudio.Postgres.Diagnostics and DataStudio.Database.Core reference no <c>Confluent.*</c>,
/// <c>librdkafka</c>, <c>Wolverine*</c> or <c>DataStudio.Kafka*</c> assembly, package or project - at their project files, restore graphs, built references
/// and this suite's output folder - so a host with no Kafka never gets a Kafka client through the shell. (<c>InternalsVisibleTo</c> is an attribute,
/// not a reference, and grants the module its seams without either assembly knowing it exists.)
/// </summary>
public class PostgresKafkaFenceTests
{
    private static readonly string[] KafkaFamily = ["Confluent", "librdkafka", "Wolverine", "DataStudio.Kafka"];

    private static bool IsKafkaFamily(string name) =>
        KafkaFamily.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>What a project's references must be seen to hold, so a read that found nothing fails rather than passing over an empty list.</summary>
    private static string Known(string project) => project switch
    {
        "DataStudio.Postgres" => "DataStudio.Postgres.Diagnostics",
        "DataStudio.Database.Core" => "Microsoft.Extensions.Logging", // the package id with its last segment read as an extension, as every reference here is
        _ => "Npgsql",
    };

    [Theory]
    [InlineData("DataStudio.Postgres.Diagnostics")]
    [InlineData("DataStudio.Postgres")]
    [InlineData("DataStudio.Database.Core")]
    public void The_project_file_references_no_Kafka_client_no_Wolverine_and_no_Kafka(string project)
    {
        XDocument document = XDocument.Load(RepositoryRoot.Combine("src", project, project + ".csproj"));
        string[] references =
        [
            .. document.Descendants()
                .Where(static x => x.Name.LocalName is "PackageReference" or "ProjectReference")
                .Select(static x => Path.GetFileNameWithoutExtension(((string?) x.Attribute("Include") ?? string.Empty).Replace('\\', '/'))),
        ];

        references.Should().Contain(Known(project), "the project file read is the real one");
        references.Where(IsKafkaFamily).Should().BeEmpty();
    }

    [Theory]
    [InlineData("DataStudio.Postgres.Diagnostics")]
    [InlineData("DataStudio.Postgres")]
    [InlineData("DataStudio.Database.Core")]
    public void What_the_project_restores_holds_no_Kafka_client_no_Wolverine_and_no_Kafka(string project)
    {
        string assets = RepositoryRoot.Combine("src", project, "obj", "project.assets.json");
        File.Exists(assets).Should().BeTrue($"{assets} is written by the restore that built this suite");

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assets));
        string[] libraries = [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(static x => x.Name.Split('/')[0])];

        libraries.Should().Contain(project == "DataStudio.Database.Core" ? "Microsoft.Extensions.Logging.Abstractions" : "Npgsql", "the graph read is the real one");
        libraries.Where(IsKafkaFamily).Should().BeEmpty();
    }

    [Fact]
    public void The_built_assemblies_reference_no_Kafka_client_no_Wolverine_and_no_Kafka()
    {
        foreach (System.Reflection.Assembly assembly in new[] { typeof(PostgresOptions).Assembly, typeof(PostgresDiagnosticsOptions).Assembly, typeof(DataStudio.Database.Services.StudioScope).Assembly })
        {
            string[] references = [.. assembly.GetReferencedAssemblies().Select(static x => x.Name!)];

            references.Should().Contain(assembly == typeof(DataStudio.Database.Services.StudioScope).Assembly ? "Microsoft.Extensions.Logging.Abstractions" : "Npgsql");
            references.Where(IsKafkaFamily).Should().BeEmpty(assembly.GetName().Name + " runs in a host with no Kafka at all");
        }
    }

    [Fact]
    public void The_test_output_folder_holds_no_Kafka_client_no_Wolverine_and_no_Kafka()
    {
        string[] assemblies = [.. Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll").Select(Path.GetFileNameWithoutExtension).OfType<string>()];

        assemblies.Should().Contain("DataStudio.Postgres").And.Contain("Npgsql");
        assemblies.Where(IsKafkaFamily).Should().BeEmpty("nothing this suite references may bring a Kafka client with it");
    }
}
