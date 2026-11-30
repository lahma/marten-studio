using System.Xml.Linq;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// The Dekaf driver is built and tested but not packed or published until Dekaf has a switch for KIP-714 client telemetry (owner decision 2026-11-28, D37: "no metrics push"; thomhurst/Dekaf#4210).
/// Every Dekaf client starts a telemetry manager and the driver cannot turn it off, so the project says <c>IsPackable=false</c> and <c>Pack</c> names no Dekaf project. The pin below is
/// unconditional: it is not lifted by anything this class could read from the driver. Before <c>IsPackable</c> may change, all three must be true, and this class changes in the same
/// pull request: a Dekaf release with a switch for client telemetry, the driver calling it for every client it builds, and a test proving that no <c>GetTelemetrySubscriptions</c> request is sent.
/// </summary>
public class KafkaDekafNotPackedTests
{
    private static readonly string ProjectPath = RepositoryRoot.Combine("src", "DataStudio.Kafka.Dekaf", "DataStudio.Kafka.Dekaf.csproj");

    [Fact]
    public void The_project_is_not_packable_whatever_the_driver_does_and_names_the_issue_and_what_must_be_true_first()
    {
        XDocument project = XDocument.Load(ProjectPath);
        string text = File.ReadAllText(ProjectPath);

        project.Descendants().Where(static x => x.Name.LocalName == "IsPackable").Select(static x => x.Value).Should().Equal(["false"], "every IsPackable of the project says false (D37, thomhurst/Dekaf#4210)");
        text.Should().Contain("thomhurst/Dekaf#4210", "the project names the issue that blocks it");
        text.Should().Contain("D37");
        text.Should().Contain("GetTelemetrySubscriptions", "and what has to be proven before it is lifted");
    }

    [Fact]
    public void Pack_names_no_Dekaf_driver_project_so_it_still_packs_eight_packages()
    {
        string publish = File.ReadAllText(RepositoryRoot.Combine("build", "Build.Publish.cs"));

        publish.Should().NotContain("DataStudio.Kafka.Dekaf", "the driver is not one of the packed packages while it cannot turn client telemetry off");
        publish.Should().Contain("DataStudio.Kafka.Confluent");
    }
}
