using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using JasperFx.Events;
using JasperFx.Events.Daemon;
using JasperFx.MultiTenancy;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace DataStudio.Marten.Integration.Tests.Health;

/// <summary>
/// A Postgres server of <see cref="DaemonEventChecksLiveTests" />' own, for the one condition the shared server cannot
/// hold: that no transaction anywhere on it began before a gap was seen and is still open. Never reused.
/// </summary>
public sealed class GapSkipServerFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithReuse(false)
        .Build();

    private bool started;

    /// <summary>The server's superuser connection string.</summary>
    public string ConnectionString => started
        ? container.GetConnectionString()
        : throw new InvalidOperationException("The gap-skip server is not running; a test that needs it must be a [PostgresFact].");

    public async ValueTask InitializeAsync()
    {
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        await container.StartAsync();
        started = true;
    }

    public async ValueTask DisposeAsync() => await container.DisposeAsync();
}

/// <summary>
/// D07 and D08 live: a real skip made by a real daemon, a configuration that turns it into a warning, a shard
/// position that falls between two sweeps, a progression row that says it is rebuilding - and the healthy sample
/// store, quiet.
/// </summary>
public class DaemonEventChecksLiveTests(PostgresFixture postgres, GapSkipServerFixture gapServer) : IClassFixture<GapSkipServerFixture>
{
    // ---------------------------------------------------------------------------------------------------
    // D07
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A number drawn from the event sequence and never used is a permanent gap; a daemon started over it holds the
    /// mark for <c>StaleSequenceThreshold</c>, sees nothing alive that could fill it, and skips it - which advanced
    /// async tracking records.
    /// </summary>
    /// <remarks>
    /// <b>On a server of this class's own.</b> "Nothing alive that could fill it" is Marten's
    /// <c>GapLivenessProbe</c>, and it is a question about the whole server: it holds the gap while any client
    /// transaction in the database began before the gap was first seen, or while any write transaction anywhere on the
    /// server - <c>pg_snapshot_xip(pg_current_snapshot())</c> - is older than the snapshot it took then. A daemon started
    /// over a gap it never saw open has no allocation fence, so neither clause excludes anyone. On the shared server, a
    /// full run always has some other class's long transaction open - a 300,000-row insert, a transaction held idle for a
    /// minute on purpose - and the detector rightly waited behind it, past this test's minute. Alone it skips in seconds.
    /// </remarks>
    [PostgresFact]
    [HealthFires("D07")]
    public async Task A_gap_the_daemon_skipped_is_D07_and_an_info_under_the_defaults()
    {
        string server = gapServer.ConnectionString;

        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            server,
            "health_d07_fires",
            store: static options => options.Projections.StaleSequenceThreshold = TimeSpan.FromSeconds(1));

        await EventHealthData.AppendAsync(host.Store, streams: 5, eventsPerStream: 2);
        await LiveWait.ScalarAsync<long>(server, $"select nextval('{SqlIdentifier.Qualify(host.EventSchema, "mt_events_sequence")}')");
        await EventHealthData.AppendAsync(host.Store, streams: 5, eventsPerStream: 2);

        // A daemon of the test's own - the studio never starts one (hard rule 11).
        using (IProjectionDaemon daemon = await host.Store.BuildProjectionDaemonAsync())
        {
            await daemon.StartAllAsync();

            string skips = $"select count(*) from {SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.HighWaterSkipsTable)}";
            await EventHealthData.WaitForAsync(
                async () => await LiveWait.ScalarAsync<long>(server, skips) > 0,
                "the high-water detector to skip the gap and record it");

            await daemon.StopAllAsync();
        }

        HealthReport report = await host.ReportAsync();

        HealthReportFinding finding = report.Findings.Should().ContainSingle(static x => x.Code == "D07").Subject;
        finding.Severity.Should().Be(HealthSeverity.Info, "with the transaction evidence on, the skipped number was one nobody alive could fill");
        finding.Evidence.Should().Contain(static x => x.Label == "Skips in the last hour" && x.Value != "0");
        finding.Evidence.Should().Contain(static x => x.Label == "Latest skip" && x.Value.Contains(" to #21 ", StringComparison.Ordinal),
            "the detector moved the mark past the drawn number 11 to the last committed event, #21");
    }

    /// <summary>A store that skips on the clock alone: the same recorded skip is a warning, with the line that stops it.</summary>
    [PostgresFact]
    [HealthFires("D07")]
    public async Task With_the_transaction_evidence_off_a_recent_skip_is_a_warning()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            postgres,
            "health_d07_clock",
            store: static options => options.Projections.UseTransactionEvidenceForGapSkipping = false);

        // The row the detector writes when it skips (ending, starting, transaction_timestamp()).
        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.HighWaterSkipsTable)} (ending_sequence, starting_sequence) values (40, 20)");

        HealthReport report = await host.ReportAsync();

        HealthReportFinding finding = report.Findings.Should().ContainSingle(static x => x.Code == "D07").Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Finding.Remedy!.Code.Should().Be("opts.Projections.UseTransactionEvidenceForGapSkipping = true;");
    }

    /// <summary>
    /// A conjoined store whose store-wide mark skipped past a live transaction: Marten 10's rows, written as Marten writes
    /// them (a real late event needs a race), are read per mark, with their reasons and the late events - and the check
    /// writes nothing.
    /// </summary>
    [PostgresFact]
    [HealthFires("D07")]
    public async Task A_conjoined_store_reads_its_skips_reasons_and_late_events()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            postgres,
            "health_d07_conjoined",
            store: static options =>
            {
                options.Events.TenancyStyle = TenancyStyle.Conjoined;

                // Marten refuses conjoined events over a single-tenanted aggregate document.
                options.Policies.AllDocumentsAreMultiTenanted();
            });

        string skips = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.HighWaterSkipsTable);
        string lateEvents = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.LateEventsTable);

        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {skips} (ending_sequence, tenant_id, starting_sequence, reason, closed_at) values "
            + "(40, '', 20, 'Proven', null), (90, '', 60, 'LiveTransaction', null), (130, '', 100, 'Manual', now())");
        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {lateEvents} (seq_id, tenant_id, stream_id, event_type, skip_starting_sequence, skip_ending_sequence, skip_reason, repaired_projections) values "
            + "(35, 'a', 'stream-1', 'order_placed', 20, 40, 'Proven', array['Orders:All']), "
            + "(85, 'a', 'stream-2', 'order_placed', 60, 90, 'LiveTransaction', null)");

        string before = await FingerprintAsync(host, skips, lateEvents);

        HealthReport report = await host.ReportAsync();

        HealthReportFinding finding = report.Findings.Should().ContainSingle(static x => x.Code == "D07").Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning, "a LiveTransaction skip in the last hour, and late events in the last day, under a safe configuration");
        Evidence(finding, "Skips in the last day").Should().Be("3");
        Evidence(finding, "Skips by mark (last day)").Should().Be("the store-wide mark: 3");
        Evidence(finding, "Skips by reason (last day)").Should().Be("LiveTransaction: 1, Manual: 1, Proven: 1");
        Evidence(finding, "Skips still watched for late events").Should().Be("2", "the Manual skip's closed_at is set");
        Evidence(finding, "Late events").Should().StartWith("2 in all, 2 in the last day, the latest at ").And.EndWith("; 1 settled by at least one async single-stream projection (each rebuilt the stream, or does not handle the event)");
        Evidence(finding, "Late events skipped as Proven").Should().Be("1");
        finding.Finding.WhyItMatters.Should().Contain("logs that as an error").And.Contain("every subscription never sees it");

        (await FingerprintAsync(host, skips, lateEvents)).Should().Be(before, "a health read writes nothing to either table");
    }

    /// <summary>
    /// A per-tenant-partitioned store: each tenant's mark has a sequence of its own, so two marks can skip to the same number and
    /// are counted apart, never spanned together; a late event with no skip in the day still makes D07 report.
    /// </summary>
    [PostgresFact]
    [HealthFires("D07")]
    public async Task A_tenant_partitioned_store_reads_each_marks_skips_apart()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            postgres,
            "health_d07_partitioned",
            store: static options =>
            {
                options.Events.TenancyStyle = TenancyStyle.Conjoined;
                options.Events.UseTenantPartitionedEvents = true;
                options.Events.AppendMode = EventAppendMode.QuickWithServerTimestamps;
                options.Policies.AllDocumentsAreMultiTenanted();
            });

        string skips = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.HighWaterSkipsTable);
        string lateEvents = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.LateEventsTable);

        // The store-wide mark and two tenants' own: red and the store-wide mark both skipped to 40 (a primary key of
        // (ending_sequence, tenant_id) allows it); blue's is the newest, and the sequence of each is its own.
        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {skips} (ending_sequence, tenant_id, starting_sequence, reason, gaps, timestamp) values "
            + "(40, '', 20, 'Proven', null, now() - interval '3 hours'), (40, 'redwood-inc', 5, 'Proven', '{6,8,20,20}', now() - interval '2 hours'), "
            + "(12, 'bluebird-ltd', 3, 'WallClock', null, now() - interval '5 hours')");

        // A hundred older skips of one tenant with high sequence numbers (its own): enough to fill the read's 100 rows if it
        // were ordered by ending_sequence, which would push the three recent skips of lower-numbered marks out of it. Ordered
        // by time - what a partitioned store needs, and what the gather's TenantPartitioned fact selects - they stay in.
        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {skips} (ending_sequence, tenant_id, starting_sequence, reason, timestamp) "
            + "select 1000 + g, 'redwood-inc', 900 + g, 'Proven', now() - interval '2 days' from generate_series(1, 100) as g");
        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {lateEvents} (seq_id, tenant_id, stream_id, event_type, skip_starting_sequence, skip_ending_sequence, skip_reason, detected_at) values "
            + "(8, 'bluebird-ltd', 'stream-9', 'order_placed', 3, 12, 'WallClock', now() - interval '10 minutes'), "
            + "(9, 'bluebird-ltd', 'stream-9', 'order_placed', 3, 12, 'WallClock', now() - interval '3 days')");

        string before = await FingerprintAsync(host, skips, lateEvents);

        HealthReport report = await host.ReportAsync();

        HealthReportFinding finding = report.Findings.Should().ContainSingle(static x => x.Code == "D07").Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning, "a late event in the last day");
        Evidence(finding, "Skips in the last day").Should().Be("3", "a partitioned store's skips are read newest by time, so the 100 old high-numbered rows do not crowd the recent ones out");
        Evidence(finding, "Skips by mark (last day)").Should().Be("the store-wide mark: 1; 2 tenants' own marks: 1, 1");
        Evidence(finding, "Latest skip").Should().StartWith("#5 to #40 (4 of the 35 sequence numbers after #5 were missing) at ").And.EndWith(", a tenant's own mark");
        Evidence(finding, "Skips by reason (last day)").Should().Be("Proven: 2, WallClock: 1");
        Evidence(finding, "Late events").Should().StartWith("2 in all, 1 in the last day");
        finding.Finding.Caveat.Should().NotContain("record no skips");

        // D29: no tenant is named in a finding only the database gate guards - not in its title, evidence, why-text, caveat or remedy.
        string everything = string.Join(
            "\n",
            [
                finding.Finding.Title,
                finding.Finding.WhyItMatters,
                finding.Finding.Caveat ?? string.Empty,
                finding.Finding.Remedy?.Code ?? string.Empty,
                .. finding.Evidence.Select(static x => x.Label + ": " + x.Value),
            ]);
        everything.Should().NotContain("redwood").And.NotContain("bluebird");

        (await FingerprintAsync(host, skips, lateEvents)).Should().Be(before, "a health read writes nothing to either table");
    }

    /// <summary>
    /// Without per-tenant partitioning every skip is the store-wide mark's and the read walks the primary key: the newest
    /// hundred by <c>ending_sequence</c>. Data of that shape cannot occur naturally - the sequence only grows, so it is time order -
    /// which is what makes it the pin for the gather's <c>TenantPartitioned</c> wiring: a hundred high-numbered old rows crowd
    /// out one recent low-numbered one only if the read is ordered by the sequence, as it must be here.
    /// </summary>
    [PostgresFact]
    [HealthQuiet("D07")]
    public async Task An_unpartitioned_store_reads_its_skips_by_the_primary_key_not_by_time()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(postgres, "health_d07_unpartitioned");

        string skips = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.HighWaterSkipsTable);

        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {skips} (ending_sequence, starting_sequence, reason, timestamp) "
            + "select 1000 + g, 900 + g, 'Proven', now() - interval '2 days' from generate_series(1, 100) as g");
        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {skips} (ending_sequence, starting_sequence, reason, timestamp) values (5, 1, 'Proven', now() - interval '10 minutes')");

        HealthReport report = await host.ReportAsync();

        report.Findings.Should().NotContain(static x => x.Code == "D07", "the read is the primary key's last hundred rows, all of them two days old");
        HealthCheckStatus status = EventHealthHost.Status(report, "D07");
        status.Outcome.Should().Be(HealthCheckOutcome.Checked, status.Problem);
        status.Note.Should().Contain("more than a day ago");
    }

    /// <summary>
    /// A schema from before Marten 10's migration: no <c>tenant_id</c> (and so a primary key of the sequence alone), no
    /// <c>reason</c> or <c>closed_at</c>, and no late-events table. The probed shape reaches the statement, so D07 reads the
    /// skips and reports them without the lines those columns feed - and without failing.
    /// </summary>
    [PostgresFact]
    [HealthFires("D07")]
    public async Task A_schema_from_before_marten_10_reads_without_the_new_columns_or_late_events()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(postgres, "health_d07_pre10");

        string skips = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.HighWaterSkipsTable);
        string lateEvents = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.LateEventsTable);

        await EventHealthData.ExecuteAsync(postgres, $"alter table {skips} drop constraint pkey_mt_high_water_skips_ending_sequence_tenant_id");
        await EventHealthData.ExecuteAsync(
            postgres,
            $"alter table {skips} drop column tenant_id, drop column reason, drop column gaps, drop column closed_at");
        await EventHealthData.ExecuteAsync(postgres, $"alter table {skips} add primary key (ending_sequence)");
        await EventHealthData.ExecuteAsync(postgres, $"drop table {lateEvents}");
        await EventHealthData.ExecuteAsync(postgres, $"insert into {skips} (ending_sequence, starting_sequence) values (40, 20), (90, 60)");

        HealthReport report = await host.ReportAsync();

        HealthCheckStatus status = EventHealthHost.Status(report, "D07");
        status.Outcome.Should().Be(HealthCheckOutcome.Checked, status.Problem);

        HealthReportFinding finding = report.Findings.Should().ContainSingle(static x => x.Code == "D07").Subject;
        finding.Severity.Should().Be(HealthSeverity.Info);
        Evidence(finding, "Skips in the last day").Should().Be("2");
        Evidence(finding, "Latest skip").Should().StartWith("#60 to #90 (covers 30 sequence numbers) at ").And.EndWith(", the store-wide mark");
        finding.Evidence.Select(static x => x.Label).Should().NotContain(
            ["Skips by mark (last day)", "Skips by reason (last day)", "Skips still watched for late events", "Late events", "Late events skipped as Proven"]);
        finding.Finding.Caveat.Should().NotContain("mt_high_water_late_events");
    }

    private static string Evidence(HealthReportFinding finding, string label) =>
        finding.Evidence.Should().ContainSingle(x => x.Label == label, label).Subject.Value;

    /// <summary>Every row of both tables, as text - what must be the same after a health read as before it.</summary>
    private async Task<string> FingerprintAsync(EventHealthHost host, string skips, string lateEvents) =>
        (await LiveWait.ScalarAsync<string>(
            postgres.ConnectionString,
            $"select coalesce((select md5(string_agg(t::text, '|' order by t::text)) from {skips} t), '') || '/' || "
            + $"coalesce((select md5(string_agg(t::text, '|' order by t::text)) from {lateEvents} t), '')"))!;

    /// <summary>
    /// The sample's data run through by a real daemon to its end: the detector moved the mark over every event and
    /// found no gap to skip, so the table it writes skips to is empty.
    /// </summary>
    [PostgresFact]
    [HealthQuiet("D07")]
    public async Task The_healthy_sample_store_has_skipped_nothing()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(postgres, "health_d07_quiet");
        await EventHealthData.GenerateSampleAsync(host.Store);

        using (IProjectionDaemon daemon = await host.Store.BuildProjectionDaemonAsync())
        {
            await daemon.StartAllAsync();
            await daemon.WaitForNonStaleData(TimeSpan.FromSeconds(60));
            await daemon.StopAllAsync();
        }

        (await EventHealthData.ScalarAsync(postgres, $"select last_seq_id from {SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.ProgressionTable)} where name = 'HighWaterMark'"))
            .Should().Be(
                await EventHealthData.ScalarAsync(postgres, $"select max(seq_id) from {SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.EventsTable)}"),
                "the precondition: the daemon ran, and its mark reached the last event");

        HealthReport report = await host.ReportAsync();

        report.Findings.Should().NotContain(static x => x.Code == "D07");
        HealthCheckStatus status = EventHealthHost.Status(report, "D07");
        status.Outcome.Should().Be(HealthCheckOutcome.Checked, status.Problem);
        status.Note.Should().Contain("never skipped");
    }

    [PostgresFact]
    public async Task Without_advanced_tracking_there_is_nothing_to_read_and_D07_says_so()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            postgres,
            "health_d07_untracked",
            store: static options => options.Events.EnableAdvancedAsyncTracking = false);

        HealthReport report = await host.ReportAsync();

        HealthCheckStatus status = EventHealthHost.Status(report, "D07");
        status.Outcome.Should().Be(HealthCheckOutcome.Unavailable);
        status.Problem.Should().Contain("K03");
        host.Logs.WarningsOrWorse.Should().NotContain(static x => x.Message.Contains("D07", StringComparison.Ordinal), "an expected state is a value");
    }

    // ---------------------------------------------------------------------------------------------------
    // D08
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A shard's progression row deleted between two sweeps - what a rebuild's teardown does - by something that is
    /// not this studio.
    /// </summary>
    [PostgresFact]
    [HealthFires("D08")]
    public async Task A_shard_that_goes_back_between_two_sweeps_with_nothing_here_doing_it_is_D08()
    {
        SteppedClock clock = new();
        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            postgres, "health_d08_fires", services: services => services.AddSingleton<TimeProvider>(clock));
        string progression = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.ProgressionTable);

        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {progression} (name, last_seq_id) values ('HighWaterMark', 500), ('DailySales:All', 500)");

        HealthSweep first = await host.SweepAsync();
        EventHealthHost.Result(first, "D08").Findings.Should().BeEmpty("one sample shows no fall");

        await EventHealthData.ExecuteAsync(postgres, $"delete from {progression} where name = 'DailySales:All'");

        clock.Advance(TimeSpan.FromMinutes(1));
        HealthSweep second = await host.SweepAsync();

        HealthFinding finding = EventHealthHost.Result(second, "D08").Findings.Should().ContainSingle().Subject;
        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Subject.Should().Be("DailySales:All");
        finding.Evidence.Should().Contain(new HealthEvidence("Position now", "no progression row"));
        finding.Evidence.Should().Contain(new HealthEvidence("High-water mark", "#500"));
    }

    /// <summary>
    /// The <c>mode</c> column exists at the floor and at the latest Marten (#5309), and no Marten writes it; a row
    /// whose mode a host's own tooling set to <c>rebuilding</c> is believed.
    /// </summary>
    [PostgresFact]
    [HealthFires("D08")]
    public async Task A_row_marked_rebuilding_with_nothing_here_rebuilding_it_is_D08()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(postgres, "health_d08_mode");
        string progression = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.ProgressionTable);

        await EventHealthData.ExecuteAsync(
            postgres,
            $"insert into {progression} (name, last_seq_id) values ('HighWaterMark', 500); "
            + $"insert into {progression} (name, last_seq_id, mode) values ('ShipmentTracker:All', 10, 'rebuilding')");

        HealthSweep sweep = await host.SweepAsync();

        HealthFinding finding = EventHealthHost.Result(sweep, "D08").Findings.Should().ContainSingle().Subject;
        finding.Title.Should().Contain("marked as rebuilding");
        finding.Evidence.Should().Contain(new HealthEvidence("mode", "rebuilding"));
    }

    [PostgresFact]
    public async Task Marten_creates_the_mode_column_with_none_as_its_default()
    {
        await using EventHealthHost host = await EventHealthHost.CreateAsync(postgres, "health_d08_default");
        string progression = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.ProgressionTable);

        await EventHealthData.ExecuteAsync(postgres, $"insert into {progression} (name, last_seq_id) values ('DailySales:All', 1)");

        (await EventHealthData.ScalarAsync(postgres, $"select count(*) from {progression} where mode = 'none'"))
            .Should().Be(1, "ShardMode.none is the column's default at every Marten since 9.31, which is all a reader ever sees");
    }

    /// <summary>
    /// The review's case: a shard seen to fall, rebuilt by a real daemon past where it stood, and then a little behind
    /// the mark again while appends go on - as every shard under steady appends sits. Back at or past its pre-fall
    /// position, whatever replayed it is done: quiet, though the shard is below the mark.
    /// </summary>
    [PostgresFact]
    [HealthQuiet("D08")]
    public async Task A_shard_rebuilt_past_where_it_stood_is_quiet_while_appends_keep_it_behind_the_mark()
    {
        const string Shard = "DailySales:All";
        SteppedClock clock = new();
        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            postgres, "health_d08_recovered", services: services => services.AddSingleton<TimeProvider>(clock));
        string progression = SqlIdentifier.Qualify(host.EventSchema, HealthEventQueries.ProgressionTable);
        string position = $"select coalesce((select last_seq_id from {progression} where name = '{Shard}'), 0)";
        string mark = $"select coalesce((select last_seq_id from {progression} where name = 'HighWaterMark'), 0)";

        await EventHealthData.GenerateSampleAsync(host.Store, streams: 100);

        // A daemon of the test's own, so nothing in the studio knows it is rebuilding (hard rule 11).
        using IProjectionDaemon daemon = await host.Store.BuildProjectionDaemonAsync();
        await daemon.StartAllAsync();
        await daemon.WaitForNonStaleData(TimeSpan.FromSeconds(60));

        await host.SweepAsync();
        long before = await EventHealthData.ScalarAsync(postgres, position);
        before.Should().BePositive("the precondition: the shard had a position to fall from");

        // The fall, seen by a sweep: the shard stopped and its row gone, which is what a rebuild's teardown leaves.
        await daemon.StopAgentAsync(Shard);
        await EventHealthData.ExecuteAsync(postgres, $"delete from {progression} where name = '{Shard}'");
        clock.Advance(TimeSpan.FromMinutes(1));
        HealthSweep fallen = await host.SweepAsync();
        EventHealthHost.Result(fallen, "D08").Findings.Should().ContainSingle("the precondition: the fall was seen, and nothing here explains it");

        // Rebuilt by the daemon, then held behind the mark while more is appended.
        await daemon.RebuildProjectionAsync("DailySales", TestContext.Current.CancellationToken);
        await daemon.StopAgentAsync(Shard);
        await EventHealthData.AppendAsync(host.Store, streams: 20, eventsPerStream: 3);
        await EventHealthData.WaitForAsync(
            async () => await EventHealthData.ScalarAsync(postgres, mark) > await EventHealthData.ScalarAsync(postgres, position),
            "the high-water mark to move past the held shard");

        long after = await EventHealthData.ScalarAsync(postgres, position);
        after.Should().BeGreaterThanOrEqualTo(before, "the precondition: the rebuild took the shard back to where it stood");

        clock.Advance(TimeSpan.FromMinutes(1));
        HealthSweep recovered = await host.SweepAsync();

        HealthCheckResult result = EventHealthHost.Result(recovered, "D08");
        result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);
        result.Findings.Should().BeEmpty("the shard is back past its pre-fall position; the mark alone would call it still replaying");

        await daemon.StopAllAsync();
    }

    [PostgresFact]
    [HealthQuiet("D08")]
    public async Task The_healthy_sample_store_is_quiet_across_two_sweeps()
    {
        SteppedClock clock = new();
        await using EventHealthHost host = await EventHealthHost.CreateAsync(
            postgres, "health_d08_quiet", services: services => services.AddSingleton<TimeProvider>(clock));
        await EventHealthData.GenerateSampleAsync(host.Store);

        await host.SweepAsync();
        clock.Advance(TimeSpan.FromMinutes(1));
        HealthSweep second = await host.SweepAsync();

        HealthCheckResult result = EventHealthHost.Result(second, "D08");
        result.Outcome.Should().Be(HealthCheckOutcome.Checked, result.Problem?.Reason);
        result.Findings.Should().BeEmpty();
    }
}
