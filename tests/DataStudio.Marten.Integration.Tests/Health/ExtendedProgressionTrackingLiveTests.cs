using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Integration.Tests.Health;

/// <summary>
/// K02 live: a store with async projections that turned extended progression tracking off, itself or through
/// <c>RestoreV9Defaults()</c>, is a K02 Info; the sample store, which keeps Marten's default, and one with nothing for the
/// daemon to run, are quiet.
/// </summary>
public class ExtendedProgressionTrackingLiveTests(PostgresFixture postgres)
{
    [PostgresTheory]
    [HealthFires("K02")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_store_that_turned_the_tracking_off_is_a_K02_suggestion(bool restoresV9Defaults)
    {
        await using HealthLiveHost host = await HealthLiveHost.CreateAsync(
            postgres,
            restoresV9Defaults ? "health_k02_fires_v9" : "health_k02_fires",
            store: options =>
            {
                if (restoresV9Defaults)
                {
                    options.RestoreV9Defaults();
                }
                else
                {
                    options.Events.EnableExtendedProgressionTracking = false;
                }
            });

        HealthReport report = await host.ReportAsync();

        HealthReportFinding finding = report.Findings.Should().ContainSingle(static x => x.Code == "K02").Subject;
        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Evidence.Should().Contain(new HealthEvidence("Events.EnableExtendedProgressionTracking", "false"));
        finding.Evidence.Should().Contain(static x => x.Label == "Async projections and subscriptions" && x.Value.EndsWith("shards", StringComparison.Ordinal),
            "the sample domain registers two async projections, each with at least one shard");
    }

    [PostgresFact]
    [HealthQuiet("K02")]
    public async Task The_sample_store_as_it_ships_is_quiet()
    {
        await using HealthLiveHost host = await HealthLiveHost.CreateAsync(postgres, "health_k02_quiet");

        host.Store.Options.Events.EnableExtendedProgressionTracking.Should().BeTrue("Marten 10 has it on by default, and the sample leaves it");

        HealthReport report = await host.ReportAsync();

        report.Findings.Should().NotContain(static x => x.Code == "K02");
        HealthLiveHost.Status(report, "K02").Outcome.Should().Be(HealthCheckOutcome.Checked);
    }

    [PostgresFact]
    [HealthQuiet("K02")]
    public async Task A_store_with_no_async_work_is_quiet()
    {
        await using HealthLiveHost host = await HealthLiveHost.CreateAsync(
            postgres,
            "health_k02_quiet_noasync",
            store: static options =>
            {
                options.Events.EnableExtendedProgressionTracking = false;
                options.Projections.All.Clear();
            });

        HealthReport report = await host.ReportAsync();

        report.Findings.Should().NotContain(static x => x.Code == "K02");
        HealthLiveHost.Status(report, "K02").Note.Should().Contain("no async projection");
    }
}
