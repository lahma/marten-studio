using DataStudio.Marten.Services.Health.Checks;
using DataStudio.Postgres.Services.Health;

using static DataStudio.Marten.Tests.Health.HighWaterPinnedCheckTests;

namespace DataStudio.Marten.Tests.Health;

/// <summary>D11's judgement (task x6sz): a warning for each projection with identities parked, nothing where nothing is.</summary>
public class ParkedIdentitiesCheckTests
{
    private static HealthVerdict Evaluate(ParkedIdentitiesFacts facts) =>
        new ParkedIdentitiesCheck().Evaluate(facts, HealthEvaluation.At(Now));

    [Fact]
    public void A_projection_with_parked_identities_is_a_warning_with_the_count_the_oldest_and_a_link_to_the_list()
    {
        DateTimeOffset oldest = new(2026, 12, 1, 8, 30, 0, TimeSpan.Zero);

        HealthFinding finding = Evaluate(new ParkedIdentitiesFacts([new ParkedProjectionFact("Orders", 3, oldest), new ParkedProjectionFact("Sales", 1, null)]))
            .Findings.Should().HaveCount(2).And.Subject.First();

        finding.Code.Should().Be("D11");
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Subject.Should().Be("Orders");
        finding.Title.Should().Be("3 identities parked for Orders");
        finding.Evidence.Should().Contain(x => x.Label == "Parked now" && x.Value == "3");
        finding.Evidence.Should().Contain(x => x.Label == "Oldest parked" && x.Value.Contains("2026-12-01", StringComparison.Ordinal));
        finding.Evidence.Select(static x => x.Label).Should().OnlyHaveUniqueItems();
        finding.Link!.Route.Should().Be("marten/projections/parked");
        finding.Link.Query.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, string?>("projection", "Orders"));
        finding.Remedy.Should().BeNull("the check changes nothing, and replaying an identity is Marten's");
    }

    [Fact]
    public void One_parked_identity_is_said_in_the_singular_and_a_missing_oldest_is_left_out()
    {
        HealthFinding finding = Evaluate(new ParkedIdentitiesFacts([new ParkedProjectionFact("Sales", 1, null)])).Findings.Single();

        finding.Title.Should().Be("1 identity parked for Sales");
        finding.Evidence.Select(static x => x.Label).Should().Equal("Parked now");
    }

    [Fact]
    public void Findings_come_in_name_order_and_carry_what_their_projection_writes_so_a_hidden_type_drops_them()
    {
        ParkedIdentitiesFacts facts = new([new ParkedProjectionFact("Zed", 1, null), new ParkedProjectionFact("Alpha", 2, null)])
        {
            PublishedTypes = new Dictionary<string, IReadOnlyList<Type>>(StringComparer.OrdinalIgnoreCase) { ["Alpha"] = [typeof(Uri)] },
        };

        IReadOnlyList<HealthFinding> findings = Evaluate(facts).Findings;

        findings.Select(static x => x.Subject).Should().Equal("Alpha", "Zed");
        findings[0].DocumentTypes.Should().Equal(typeof(Uri));
        findings[1].DocumentTypes.Should().BeEmpty();
    }

    [Fact]
    public void Nothing_parked_is_a_quiet_verdict_without_a_finding()
    {
        HealthVerdict verdict = Evaluate(new ParkedIdentitiesFacts([]));

        verdict.Findings.Should().BeEmpty();
    }

    [Fact]
    public void The_check_is_registered_as_a_daemon_warning_of_the_Marten_module()
    {
        var attribute = (HealthCheckAttribute) Attribute.GetCustomAttribute(typeof(ParkedIdentitiesCheck), typeof(HealthCheckAttribute))!;

        attribute.Code.Should().Be("D11");
        attribute.Area.Should().Be(HealthArea.Daemon);
        attribute.Title.Should().Be("Identities parked");
    }
}
