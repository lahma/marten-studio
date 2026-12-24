using AngleSharp.Dom;

using Bunit;

using DataStudio.Marten.Tests.Components;
using DataStudio.Postgres.Components.Pages.Health;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// UX3-HEALTH (D55): every notice that changes how the Health page reads is on screen without opening anything. A notice inside a closed
/// <c>details</c> (a folded row, the muted list, the status table) or inside the About is read by nobody who did not already know to look.
/// </summary>
public class HealthNoticesStayTests
{
    private static HealthFinding K01 => FakeHealthService.Finding("K01", HealthSeverity.Warning, "AutoCreate in Production");

    private static HealthCheckStatus Check(string code, HealthCheckOutcome outcome, HealthUnavailableReason? reason = null) =>
        new(code, code + " check", HealthArea.Tables.AsInfo(), HealthCostTier.Catalog, outcome, 0, null, "It did not run.", null, "https://example.invalid/" + code, [])
        {
            UnavailableReason = reason,
        };

    /// <summary>The notices, each by name: how to bring it about and where to find it.</summary>
    public static TheoryData<string> Notices =>
    [
        "deeper-refusal",
        "statements-refusal",
        "withheld",
        "statistics-reset",
        "finding-gone",
        "finding-accepted",
        "action-error",
        "could-not-run",
        "empty-state",
    ];

    [Theory]
    [MemberData(nameof(Notices))]
    public async Task Each_notice_is_on_screen_outside_every_closed_panel_and_the_about(string notice)
    {
        StudioComponentContext context = new();
        await context.ReadyAsync();
        await using StudioComponentContext _ = context;

        HealthFinding[] findings = [K01];
        string selector;

        switch (notice)
        {
            case "deeper-refusal":
                context.Health.Report = context.Health.Report with
                {
                    DeeperChecksExist = true,
                    DeeperChecksAllowed = false,
                    DeeperChecksRefused = "needs the store policy to allow this database as a whole",
                };
                selector = ".ms-health-deeper-note";
                break;
            case "statements-refusal":
                context.Health.Report = context.Health.Report with
                {
                    StatementChecksExist = true,
                    StatementChecksAllowed = false,
                    StatementChecksRefused = "needs ViewDatabaseActivity",
                };
                selector = ".ms-health-statements-note";
                break;
            case "withheld":
                context.Health.Report = context.Health.Report with { WithheldCount = 2, WithheldReason = "needs the activity gate" };
                selector = ".ms-health-withheld";
                break;
            case "statistics-reset":
                context.Health.Report = context.Health.Report with { StatisticsReset = "The statistics look reset since the last check." };
                selector = ".ms-aur-reset";
                break;
            case "finding-gone":
                context.Navigate("studio/postgres/health#finding-c08-temp-files");
                selector = ".ms-health-finding-gone";
                break;
            case "finding-accepted":
                findings = [K01 with { Accepted = true, AcceptedReason = "Migrations run at deploy time." }];
                context.Navigate("studio/postgres/health#finding-k01");
                selector = ".ms-health-finding-accepted";
                break;
            case "action-error":
                context.JSInterop.SetupVoid("martenStudio.health.setMuted", _ => true).SetException(new NotSupportedException("storage blew up"));
                selector = ".ms-error-alert";
                break;
            case "could-not-run":
                context.Health.Report = context.Health.Report with { Checks = [Check("T07", HealthCheckOutcome.Failed)] };
                selector = ".ms-health-checks-failed";
                break;
            default:
                findings = [];
                selector = ".ms-health-empty";
                break;
        }

        context.Health.WithFindings(findings);

        var page = context.Render<HealthPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-health-checks").Should().ContainSingle(), TimeSpan.FromSeconds(5));

        if (notice == "action-error")
        {
            // The mute is the page's own action: its failure is said where the visitor is.
            await page.Find(".ms-health-mute").ClickAsync();
        }

        page.WaitForAssertion(() => page.FindAll(selector).Should().NotBeEmpty($"the {notice} notice is drawn"), TimeSpan.FromSeconds(5));

        foreach (IElement element in page.FindAll(selector))
        {
            element.Closest("details, .ms-about").Should().BeNull($"the {notice} notice is not inside a closed panel, a folded row or the About");
            element.HasAttribute("hidden").Should().BeFalse();
        }
    }

    [Fact]
    public async Task A_check_that_ran_out_of_time_or_of_the_sweeps_budget_could_not_run_and_the_hosts_own_choices_did_not_fail()
    {
        await using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.Health.WithFindings(K01);
        context.Health.Report = context.Health.Report with
        {
            Checks =
            [
                Check("T01", HealthCheckOutcome.Checked),
                Check("T02", HealthCheckOutcome.Failed),
                Check("T03", HealthCheckOutcome.Unavailable, HealthUnavailableReason.TimedOut),
                Check("T04", HealthCheckOutcome.Unavailable, HealthUnavailableReason.SweepBudget),
                Check("T05", HealthCheckOutcome.Unavailable, HealthUnavailableReason.HostChoice),
                Check("T06", HealthCheckOutcome.Unavailable, HealthUnavailableReason.StudioBusy),
                Check("T07", HealthCheckOutcome.NotApplicable),
            ],
        };

        var page = context.Render<HealthPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-health-checks").Should().ContainSingle(), TimeSpan.FromSeconds(5));

        IElement line = page.Find(".ms-health-checks-failed");
        line.TextContent.Should().Contain("3 checks could not run: T02, T03, T04");
        line.TextContent.Should().Contain("What was checked, below, says why");
        line.TextContent.Should().NotContain("T05").And.NotContain("T06").And.NotContain("T07");
    }

    [Fact]
    public async Task A_row_the_visitor_is_short_of_the_gate_of_is_not_named_even_when_it_failed()
    {
        await using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.Health.WithFindings(K01);
        context.Health.Report = context.Health.Report with
        {
            Checks = [Check("T02", HealthCheckOutcome.Failed) with { BelowGate = "needs ViewDatabaseActivity" }],
        };

        var page = context.Render<HealthPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-health-checks").Should().ContainSingle(), TimeSpan.FromSeconds(5));

        page.FindAll(".ms-health-checks-failed").Should().BeEmpty("what such a check did is not the visitor's to be told");
    }
}
