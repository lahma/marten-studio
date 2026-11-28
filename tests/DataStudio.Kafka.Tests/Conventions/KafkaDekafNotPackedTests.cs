using System.Reflection;
using System.Xml.Linq;

using DataStudio.Kafka.Dekaf;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// The Dekaf driver is built and tested but not packed or published until Dekaf has a switch for KIP-714 client telemetry (owner decision 2026-11-28, D37: "no metrics push"; thomhurst/Dekaf#4210).
/// Every Dekaf client starts a telemetry manager and the driver cannot turn it off, so the project says <c>IsPackable=false</c> with the reason beside it, <c>Pack</c> names no Dekaf project, and
/// this class fails the day the project is made packable while the driver builds a client without turning telemetry off.
/// </summary>
public class KafkaDekafNotPackedTests
{
    private static readonly XDocument Project = XDocument.Load(RepositoryRoot.Combine("src", "DataStudio.Kafka.Dekaf", "DataStudio.Kafka.Dekaf.csproj"));

    [Fact]
    public void The_project_is_not_packable_and_says_why()
    {
        string? packable = Project.Descendants().FirstOrDefault(static x => x.Name.LocalName == "IsPackable")?.Value;
        string text = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Kafka.Dekaf", "DataStudio.Kafka.Dekaf.csproj"));

        if (packable == "true")
        {
            DriverTurnsTelemetryOff().Should().BeTrue("the driver may be packed only once it builds every client with Dekaf's client telemetry turned off (D37, thomhurst/Dekaf#4210)");
            return;
        }

        packable.Should().Be("false");
        text.Should().Contain("thomhurst/Dekaf#4210", "the project names the issue that blocks it");
        text.Should().Contain("D37");
    }

    [Fact]
    public void Pack_names_no_Dekaf_driver_project_so_it_still_packs_eight_packages()
    {
        string publish = File.ReadAllText(RepositoryRoot.Combine("build", "Build.Publish.cs"));

        publish.Should().NotContain("DataStudio.Kafka.Dekaf", "the driver is not one of the packed packages while it cannot turn client telemetry off");
        publish.Should().Contain("DataStudio.Kafka.Confluent");
    }

    [Fact]
    public void Today_the_driver_builds_no_client_with_telemetry_turned_off()
    {
        // The pin of "today it cannot": if a Dekaf release gains the switch and the driver starts using it, this test is the one to change with IsPackable.
        DriverTurnsTelemetryOff().Should().BeFalse("Dekaf 1.25 has no switch (thomhurst/Dekaf#4210); when one exists the driver calls it, this test changes and the project may be packed");
    }

    /// <summary>Whether the driver names a member of Dekaf about client telemetry other than the metric registration it never makes.</summary>
    private static bool DriverTurnsTelemetryOff() =>
        typeof(DekafDriver).Assembly.GetTypes()
            .SelectMany(static type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Any(static method => method.Name.Contains("Telemetry", StringComparison.OrdinalIgnoreCase) && method.Name.Contains("Disable", StringComparison.OrdinalIgnoreCase));
}
