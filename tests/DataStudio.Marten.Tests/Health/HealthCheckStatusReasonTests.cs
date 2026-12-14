using DataStudio.Postgres.Components.Pages.Health;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// The status row says which kind of "could not run" it is (UX3-HEALTH): the Health page's one visible line counts a check that ran out of time or
/// of the sweep's budget, and not a state the host chose. The page tests build their rows by hand, so what proves the service copies the sweep's reason
/// onto the row, and only for a visitor who passes the check's gate, is here.
/// </summary>
public class HealthCheckStatusReasonTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_row_carries_the_reason_the_sweep_recorded_for_it()
    {
        await using HealthHarness harness = HealthHarness.Create(studio: static options => options.Capabilities = MartenCapabilities.All(), policies: true);

        // K90 is the host's choice, K91 runs out of its own time; T90 ends the sweep's budget by moving the sweeper's clock past it, once K90 and K91 have
        // run, so C90 - whose turn comes after it - is never started.
        harness.Script.Gather["K90"] = static (_, _) => Task.FromException<ScriptedFacts>(new HealthCheckUnavailableException("No extension here."));
        harness.Script.Gather["K91"] = static (_, _) => Task.FromException<ScriptedFacts>(new TimeoutException("The statement timed out."));
        harness.Script.Gather["T90"] = async (_, token) =>
        {
            harness.Clock.Advance(TimeSpan.FromMinutes(1));
            await Task.Delay(Timeout.Infinite, token);
            return new ScriptedFacts("T90", [], null);
        };

        HealthReport report = await harness.Health.GetReportAsync(harness.Scope, HealthReportRequest.Regular, Token);

        HealthCheckStatus Row(string code) => report.Checks.Single(x => x.Code == code);

        Row("K90").Outcome.Should().Be(HealthCheckOutcome.Unavailable);
        Row("K90").UnavailableReason.Should().Be(HealthUnavailableReason.HostChoice);
        Row("K91").Outcome.Should().Be(HealthCheckOutcome.Unavailable);
        Row("K91").UnavailableReason.Should().Be(HealthUnavailableReason.TimedOut);
        Row("T90").Outcome.Should().Be(HealthCheckOutcome.Unavailable);
        Row("T90").UnavailableReason.Should().Be(HealthUnavailableReason.TimedOut, "the check was stopped by the budget");
        Row("C90").Outcome.Should().Be(HealthCheckOutcome.Unavailable);
        Row("C90").UnavailableReason.Should().Be(HealthUnavailableReason.SweepBudget, "its turn came after the sweep's budget had run out");

        // What the page counts of these (HealthPresentation.CouldNotRun) is the two kinds that ran out of time, never the host's own choice.
        report.Checks.Where(HealthPresentation.CouldNotRun).Select(static x => x.Code).Should().BeEquivalentTo(["K91", "T90", "C90"]);
    }

    [Fact]
    public async Task A_row_the_visitor_is_short_of_the_gate_of_carries_no_reason_and_is_not_counted()
    {
        await using HealthHarness harness = HealthHarness.Create(studio: static options => options.KnownTenantIds.Add("acme"), policies: true);

        harness.Script.Gather["T90"] = async (_, token) =>
        {
            harness.Clock.Advance(TimeSpan.FromMinutes(1));
            await Task.Delay(Timeout.Infinite, token);
            return new ScriptedFacts("T90", [], null);
        };

        // The operator: allowed tenant acme, and not the database as a whole - T90 is a database-wide check.
        harness.Policies.Allow(static resource => resource.Capability is null && resource.TenantId == "acme");

        HealthReport report = await harness.Health.GetReportAsync(harness.Scope with { TenantId = "acme" }, HealthReportRequest.Regular, Token);

        report.Checks.Single(static x => x.Code == "K90").Outcome.Should().Be(HealthCheckOutcome.Checked);
        report.Checks.Single(static x => x.Code == "K90").UnavailableReason.Should().BeNull("a check that ran has no reason for not running");

        HealthCheckStatus row = report.Checks.Single(static x => x.Code == "T90");
        row.BelowGate.Should().NotBeNull("T90 is behind a gate this visitor is short of");
        row.UnavailableReason.Should().BeNull("what such a check did is not theirs to be told");
        HealthPresentation.CouldNotRun(row).Should().BeFalse();
    }
}
