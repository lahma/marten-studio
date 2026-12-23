using JasperFx.Events;

using Marten;
using Marten.Events;

using DataStudio.Database.Services.Health;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Projections;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>One gap the high-water detector skipped.</summary>
/// <param name="Starting">The mark it moved from.</param>
/// <param name="Ending">The mark it moved to.</param>
/// <param name="At">When, in server time.</param>
/// <param name="TenantId">
/// Whose mark it was: the empty string for the store-global mark, a tenant's id for its own mark under per-tenant partitioned
/// events. Two marks' sequences are unrelated, so skips of different marks are never compared or spanned. A tenant's id is
/// only ever used to tell marks apart: no finding text names it (D29: a finding about one tenant is a gated one).
/// </param>
/// <param name="Reason">Why (<c>Proven</c>, <c>LiveTransaction</c>, <c>WallClock</c>, <c>Manual</c>), or <see langword="null" /> when none was recorded.</param>
/// <param name="Watched">
/// Whether the daemon still checks the skipped numbers for late events (<c>closed_at is null</c>), or <see langword="null" />
/// when the table has no <c>closed_at</c>.
/// </param>
/// <param name="Gaps">
/// <c>gaps</c>: the numbers in the skipped range with no committed event, as inclusive bounds in pairs, or <see langword="null" /> when the skip carries none.
/// </param>
internal sealed record SkippedGap(
    long Starting,
    long Ending,
    DateTimeOffset At,
    string TenantId = "",
    string? Reason = null,
    bool? Watched = null,
    IReadOnlyList<long>? Gaps = null)
{
    /// <summary>
    /// How many sequence numbers the move covers: the range <c>(Starting, Ending]</c> - the numbers after the old mark up to and including the new one (<c>HighWaterDetector.GapsSql</c>,
    /// <c>V10.0.0-rc.5</c>) - the missing ones and the committed ones between them.
    /// </summary>
    public long Spans => Math.Max(0, Ending - Starting);

    /// <summary>
    /// How many of those numbers were missing, summed from the recorded <see cref="Gaps" /> (inclusive pairs: 72 to 72 is one number), or <see langword="null" /> for a skip that recorded none.
    /// </summary>
    public long? Missing
    {
        get
        {
            if (Gaps is null)
            {
                return null;
            }

            long missing = 0;
            for (int i = 0; i + 1 < Gaps.Count; i += 2)
            {
                missing += Math.Max(0, Gaps[i + 1] - Gaps[i] + 1);
            }

            return missing;
        }
    }

    /// <summary>
    /// The skip as the evidence says it: <c>#71 to #73 (1 of the 2 sequence numbers after #71 was missing)</c> where the gaps are known, and what the move covers where they are not.
    /// </summary>
    public string Describe()
    {
        string range = "#" + EventHealth.Count(Starting) + " to #" + EventHealth.Count(Ending);

        if (Missing is not { } missing)
        {
            return range + " (covers " + EventHealth.Count(Spans) + (Spans == 1 ? " sequence number" : " sequence numbers") + ")";
        }

        string after = " after #" + EventHealth.Count(Starting);

        // One number covered: "the 1 sequence number after #71 was missing", never "1 of the 1".
        if (Spans == 1)
        {
            return range + " (the 1 sequence number" + after + (missing == 1 ? " was missing)" : " was not missing)");
        }

        return range + " (" + EventHealth.Count(missing) + " of the " + EventHealth.Count(Spans) + " sequence numbers" + after + (missing == 1 ? " was missing)" : " were missing)");
    }

    /// <summary>Whether this is a skip of the store-global mark.</summary>
    public bool IsStoreWide => TenantId.Length == 0;
}

/// <summary>What <c>mt_high_water_late_events</c> holds: events that committed inside a range already skipped.</summary>
/// <param name="Total">
/// How many were counted, at most <see cref="HealthEventQueries.MaxLateEventRows" /> + 1: one more than the cap means "the cap
/// or more", and then every other count is over the capped rows alone, so it is "at least" too.
/// </param>
/// <param name="Recent">Of them, how many were detected in the last day.</param>
/// <param name="Latest">The latest <c>detected_at</c>, or <see langword="null" /> when there are none.</param>
/// <param name="Proven">Of them, how many were skipped as <c>Proven</c>: Marten logs these as errors, a bug in its detection.</param>
/// <param name="Repaired">
/// Of them, how many have a non-empty <c>repaired_projections</c>: the async single-stream projections that have settled the
/// event, each by rebuilding its stream or because it does not handle the event.
/// </param>
internal sealed record LateEventsFacts(long Total, long Recent, DateTimeOffset? Latest, long Proven, long Repaired)
{
    /// <summary>Whether the count was cut at its cap, so <see cref="Total" /> is "at least".</summary>
    public bool Truncated => Total > HealthEventQueries.MaxLateEventRows;

    /// <summary>One of this read's counts as the finding prints it: never above the cap, and "or more" once the read was cut.</summary>
    /// <param name="value">The count.</param>
    public string Text(long value) =>
        EventHealth.Count(Math.Min(value, HealthEventQueries.MaxLateEventRows)) + (Truncated ? " or more" : string.Empty);

    /// <summary>Whether <paramref name="value" /> reads as exactly one.</summary>
    /// <param name="value">The count.</param>
    public bool IsOne(long value) => value == 1 && !Truncated;
}

/// <summary>What D07 read.</summary>
/// <param name="HasAsyncWork">Whether the store registers an async projection or a subscription.</param>
/// <param name="Skips">The newest skips, newest first - at most <see cref="HealthEventQueries.MaxSkipRows" />.</param>
/// <param name="ServerNow">The server's clock when they were read.</param>
/// <param name="TransactionEvidence"><c>Projections.UseTransactionEvidenceForGapSkipping</c> (on by default).</param>
/// <param name="SkipDespiteLiveAfter"><c>Projections.SkipStaleGapsDespiteLiveTransactionsAfter</c> (unset by default).</param>
/// <param name="AppendMode">The store's append mode.</param>
/// <param name="ExclusiveLockOnConcurrentAppends"><c>Events.UseExclusiveLockOnConcurrentAppends</c>.</param>
/// <param name="TenantPartitioned">
/// Whether events are partitioned by tenant, which gives each tenant a mark and a sequence of its own - and makes the skips
/// read a sort by time of the whole table, where it is otherwise a walk of the primary key.
/// </param>
internal sealed record SkippedGapsFacts(
    bool HasAsyncWork,
    IReadOnlyList<SkippedGap> Skips,
    DateTimeOffset ServerNow,
    bool TransactionEvidence,
    TimeSpan? SkipDespiteLiveAfter,
    EventAppendMode AppendMode,
    bool ExclusiveLockOnConcurrentAppends,
    bool TenantPartitioned)
{
    /// <summary>The late events, or <see langword="null" /> when the database has no table for them.</summary>
    public LateEventsFacts? LateEvents { get; init; }

    /// <summary>
    /// Whether <c>mt_high_water_skips</c> has <c>tenant_id</c>: a schema from before Marten 10 has not, and only the store-global
    /// mark recorded skips there, so there is nothing to tell marks apart by.
    /// </summary>
    public bool HasTenantColumn { get; init; } = true;

    /// <summary>Whether the read was cut at its limit, so a count is "at least".</summary>
    public bool Truncated => Skips.Count >= HealthEventQueries.MaxSkipRows;

    /// <summary>
    /// Whether this configuration lets the detector skip a gap whose reserving transaction may still be alive: the
    /// transaction evidence switched off, or the escape hatch set.
    /// </summary>
    public bool MaySkipLiveAppends => !TransactionEvidence || SkipDespiteLiveAfter is not null;
}

/// <summary>
/// D07: the async daemon's high-water detector skipped gaps in the event sequence, or an event committed inside one it
/// had skipped, recently.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a skip is</b>, at <c>V10.0.0-rc.5</c> (<c>HighWaterDetector</c> and <c>EventProgressionSkippingTable</c>): when
/// a mark has been held under a gap for <c>StaleSequenceThreshold</c> and the transaction evidence shows nobody alive who
/// could still fill it - or the <c>SkipStaleGapsDespiteLiveTransactionsAfter</c> cap has run out, or the evidence is
/// switched off - the detector moves the mark past it and, under <c>EnableAdvancedAsyncTracking</c>, records the move in
/// <c>mt_high_water_skips</c> with its <c>reason</c>. The store-global mark records its skips under the empty
/// <c>tenant_id</c>; under per-tenant partitioned events a tenant's own mark records its skips under the tenant's id, and
/// its sequence is its own - so skips of different marks are never compared or spanned here.
/// </para>
/// <para>
/// <b>What a late event is.</b> An event that commits inside a range already skipped. Marten 10 records it once in
/// <c>mt_high_water_late_events</c> and, in a daemon that runs the shard (any process, and eventually), rebuilds its stream in
/// every async <i>single-stream</i> projection that handles it; <c>repaired_projections</c> lists the projections that have
/// settled it - each rebuilt the stream, or does not handle the event. Every other async projection (multi-stream, event and
/// flat-table projections) and every subscription is not repaired and never sees it. One whose range was skipped as
/// <c>Proven</c> is a bug in the detector, which Marten logs as an error.
/// </para>
/// <para>
/// <b>Severity.</b> Under the defaults a skip is a range of numbers that rolled-back appends drew - lost numbers, not lost
/// events - and is an Info. A skip in the last hour is a Warning where the configuration may skip live appends, or where
/// the skip's own recorded reason is <c>LiveTransaction</c> or <c>WallClock</c> (the configuration may have changed since;
/// the reason is what happened). A late event in the last day is a Warning, whatever the skips.
/// </para>
/// <para>
/// <b>No tenant is named.</b> Evidence has no per-tenant gate and D29 makes a finding about one tenant a gated one (T18 sums
/// its tenants' partitions in SQL and never lists them), so marks are told apart and counted, never named: "the store-wide
/// mark" and "a tenant's own mark".
/// </para>
/// <para>
/// Tier 1: the newest <see cref="HealthEventQueries.MaxSkipRows" /> skips (a walk of the primary key; under per-tenant
/// partitioned events a sort by time of the whole table), and a bounded sum over the late events with the highest sequence
/// numbers. The tables exist only under advanced async tracking (and, for the late events, Marten 10), so their absence is
/// an expected state - K03 already suggests turning tracking on.
/// </para>
/// </remarks>
[HealthCheck("D07", HealthArea.Daemon, HealthCostTier.Catalog, "Gaps were skipped")]
internal sealed class SkippedGapsCheck : HealthCheck<SkippedGapsFacts>
{
    /// <summary>A skip this recent, under a configuration that may skip live appends, is a Warning.</summary>
    internal static readonly TimeSpan RecentWindow = TimeSpan.FromHours(1);

    /// <summary>A skip or a late event this recent is worth saying anything about.</summary>
    internal static readonly TimeSpan DayWindow = TimeSpan.FromDays(1);

    /// <summary>How many marks the "Skips by mark" line names before it says "and N more".</summary>
    internal const int MarksListed = 5;

    /// <summary>The projections screen, where D01's Explain sits beside a held mark.</summary>
    internal static string ProjectionsRoute => EventLinks.ProjectionsRoute;

    /// <inheritdoc />
    public override async Task<SkippedGapsFacts> GatherAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyEventStoreOptions events = context.StoreOptions.Events;

        (bool evidence, TimeSpan? cap) = context.Store.Options is StoreOptions concrete
            ? (concrete.Projections.UseTransactionEvidenceForGapSkipping, concrete.Projections.SkipStaleGapsDespiteLiveTransactionsAfter)
            : (true, null);

        bool exclusive = events is EventGraph graph && graph.UseExclusiveLockOnConcurrentAppends;

        SkippedGapsFacts facts = new(
            DaemonAccessor.HasAsyncWork(context.Store),
            [],
            context.Now,
            evidence,
            cap,
            events.AppendMode,
            exclusive,
            events.UseTenantPartitionedEvents);

        if (!facts.HasAsyncWork)
        {
            return facts;
        }

        if (!events.EnableAdvancedAsyncTracking)
        {
            throw new HealthCheckUnavailableException(
                "Advanced async tracking is off, so Marten keeps no record of the gaps the daemon skips (K03 says how to turn it on).");
        }

        EventStoreRelations shape = await EventHealth.ShapeAsync(context, cancellationToken).ConfigureAwait(false);
        if (shape.Skips is null)
        {
            throw new HealthCheckUnavailableException(
                "mt_high_water_skips does not exist in this database yet; Marten creates it with the event store's next schema apply.");
        }

        HighWaterSkipsShape skipsShape = HighWaterSkipsShape.Of(shape.Skips);

        IReadOnlyList<HighWaterSkipRow> rows = await context.Sql
            .QueryAsync(HealthEventQueries.HighWaterSkips(shape.Schema, skipsShape, facts.TenantPartitioned), HealthEventQueries.ReadSkip, cancellationToken)
            .ConfigureAwait(false);

        List<SkippedGap> skips = [];
        foreach (HighWaterSkipRow row in rows)
        {
            if (row is { Ending: { } ending, Starting: { } starting, At: { } at })
            {
                skips.Add(new SkippedGap(
                    starting,
                    ending,
                    at,
                    row.TenantId ?? string.Empty,
                    row.Reason,
                    skipsShape.HasClosedAt ? row.ClosedAt is null : null,
                    row.Gaps));
            }
        }

        LateEventsFacts? late = null;
        if (shape.LateEvents is { } lateTable && LateEventsShape.CanBeRead(lateTable))
        {
            IReadOnlyList<LateEventsRow> lateRows = await context.Sql
                .QueryAsync(
                    HealthEventQueries.LateEvents(shape.Schema, LateEventsShape.Of(lateTable), (int)DayWindow.TotalSeconds),
                    HealthEventQueries.ReadLateEvents,
                    cancellationToken)
                .ConfigureAwait(false);

            if (lateRows.Count > 0)
            {
                LateEventsRow row = lateRows[0];
                late = new LateEventsFacts(row.Total, row.Recent, row.Latest, row.Proven, row.Repaired);
            }
        }

        return facts with
        {
            Skips = skips,
            ServerNow = rows.Count > 0 ? rows[0].ServerNow : context.Now,
            LateEvents = late,
            HasTenantColumn = skipsShape.HasTenantId,
        };
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(SkippedGapsFacts facts, HealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        if (!facts.HasAsyncWork)
        {
            return HealthVerdict.Quiet("The store registers no async projection or subscription, so the daemon has no mark to move.");
        }

        LateEventsFacts? late = facts.LateEvents;
        long lateToday = late?.Recent ?? 0;
        string? lateNote = late is { Total: > 0 }
            ? late.Text(late.Total) + (late.IsOne(late.Total) ? " late event is" : " late events are") + " recorded in mt_high_water_late_events"
                + (late.Latest is { } lastLate ? ", the latest detected at " + EventHealth.Time(lastLate) : string.Empty) + "."
            : null;

        if (facts.Skips.Count == 0 && lateToday == 0)
        {
            return HealthVerdict.Quiet(lateNote is null
                ? "mt_high_water_skips is empty: the daemon has never skipped a gap here."
                : "mt_high_water_skips is empty, but " + lateNote);
        }

        List<SkippedGap> day = [.. facts.Skips.Where(x => facts.ServerNow - x.At <= DayWindow)];
        List<SkippedGap> hour = [.. day.Where(x => facts.ServerNow - x.At <= RecentWindow)];
        SkippedGap? latest = facts.Skips.MaxBy(static x => x.At);

        if (day.Count == 0 && lateToday == 0)
        {
            return HealthVerdict.Quiet(
                "The latest skip was at " + EventHealth.Time(latest!.At) + ", more than a day ago." + (lateNote is null ? string.Empty : " " + lateNote));
        }

        bool recent = hour.Count > 0;
        bool riskyConfiguration = facts.MaySkipLiveAppends;
        bool riskyReasonToday = day.Any(static x => LiveReason(x.Reason));
        bool riskyReasonRecent = hour.Any(static x => LiveReason(x.Reason));
        HealthSeverity severity = (recent && (riskyConfiguration || riskyReasonRecent)) || lateToday > 0
            ? HealthSeverity.Warning
            : HealthSeverity.Info;
        string more = facts.Truncated && day.Count == facts.Skips.Count ? " or more" : string.Empty;

        List<HealthEvidence> evidence =
        [
            new("Skips in the last hour", EventHealth.Count(hour.Count) + (hour.Count == facts.Skips.Count ? more : string.Empty)),
            new("Skips in the last day", EventHealth.Count(day.Count) + more),
        ];

        if (latest is not null)
        {
            evidence.Add(new("Latest skip", latest.Describe() + " at " + EventHealth.Time(latest.At) + ", " + Mark(latest.TenantId)));
        }

        if (day.Count > 0)
        {
            if (facts.HasTenantColumn)
            {
                evidence.Add(new("Skips by mark (last day)", ByMark(day)));
            }

            if (day.Any(static x => x.Reason is not null))
            {
                evidence.Add(new("Skips by reason (last day)", ByReason(day)));
            }
        }

        if (facts.Skips.Any(static x => x.Watched is not null))
        {
            int watched = facts.Skips.Count(static x => x.Watched == true);
            evidence.Add(new("Skips still watched for late events", EventHealth.Count(watched) + (facts.Truncated ? " of the newest " + EventHealth.Count(facts.Skips.Count) : string.Empty)));
        }

        if (late is { Total: > 0 })
        {
            evidence.Add(new(
                "Late events",
                late.Text(late.Total) + " in all, "
                + late.Text(late.Recent) + " in the last day"
                + (late.Latest is { } latestLate ? ", the latest at " + EventHealth.Time(latestLate) : string.Empty)
                + "; " + late.Text(late.Repaired) + " settled by at least one async single-stream projection (each rebuilt the stream, or does not handle the event)"));

            if (late.Proven > 0)
            {
                evidence.Add(new("Late events skipped as Proven", late.Text(late.Proven)));
            }
        }

        evidence.Add(new("Projections.UseTransactionEvidenceForGapSkipping", facts.TransactionEvidence ? "true" : "false"));
        evidence.Add(new("Projections.SkipStaleGapsDespiteLiveTransactionsAfter", facts.SkipDespiteLiveAfter is { } cap ? EventHealth.Duration(cap) : "not set"));
        evidence.Add(new("Append mode", facts.AppendMode.ToString()));

        string title;
        if (day.Count > 0)
        {
            string count = EventHealth.Count(recent ? hour.Count : day.Count) + (recent ? (hour.Count == facts.Skips.Count ? more : string.Empty) : more);
            string span = recent ? "hour" : "day";
            title = "The daemon skipped past gaps in the event sequence " + (count == "1" ? "once" : count + " times") + " in the last " + span;
        }
        else
        {
            title = late!.Text(lateToday) + (late.IsOne(lateToday) ? " event" : " events")
                + " committed inside a range of the event sequence the daemon had skipped, in the last day";
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "D07",
            Severity = severity,
            Title = title,
            WhyItMatters = WhyItMatters(facts, day.Count > 0, riskyReasonToday),
            Evidence = evidence,
            Caveat =
                "Read from mt_high_water_skips (the newest " + EventHealth.Count(HealthEventQueries.MaxSkipRows) + " rows), which records each move of a "
                + "high-water mark past a gap, in server time: the store-wide mark's, and under per-tenant partitioned events each "
                + "tenant's own, whose sequence is its own and never compared with another's; no tenant is named here. A skip covers "
                + "the numbers after the old mark up to and including the new one, the committed ones between them as well as the missing ones; "
                + "the gaps column says which were missing, and a skip recorded without it says only what it covers."
                + (late is null
                    ? string.Empty
                    : " Late events are read from mt_high_water_late_events, over the " + EventHealth.Count(HealthEventQueries.MaxLateEventRows)
                        + " late events with the highest sequence numbers (under per-tenant partitioned events, sequences of different tenants)."),
            Remedy = Remedy(facts, day.Count > 0),
            Link = new HealthLink("Open the projections screen (Explain, while the mark is held)", ProjectionsRoute),
        });
    }

    private static string WhyItMatters(SkippedGapsFacts facts, bool skippedToday, bool riskyReasonToday)
    {
        LateEventsFacts? late = facts.LateEvents;
        bool hasLate = late is { Total: > 0 };
        bool mayHaveLive = facts.MaySkipLiveAppends || riskyReasonToday;
        List<string> sentences = [];

        if (skippedToday)
        {
            string skipSentence = "A skip moves the high-water mark past sequence numbers that were handed out and not committed, so the async "
                + "projections can go on.";

            if (facts.MaySkipLiveAppends)
            {
                sentences.Add(skipSentence + " This store lets the detector do that while a transaction that could still fill the gap "
                    + "may be alive - " + (facts.TransactionEvidence
                        ? "the SkipStaleGapsDespiteLiveTransactionsAfter cap is set, and past it the evidence is overruled"
                        : "UseTransactionEvidenceForGapSkipping is off, so a gap is skipped on the clock alone")
                    + ".");
            }
            else if (riskyReasonToday)
            {
                sentences.Add(skipSentence + " This store skips a gap only once nothing alive could still fill it, but a skip recorded "
                    + "with the reason LiveTransaction or WallClock was made while a transaction that could fill the gap may have been alive "
                    + "(the configuration may have changed since; the reason is what happened).");
            }
            else
            {
                sentences.Add(skipSentence + " With the transaction evidence on and no cap, Marten skips a gap only once nothing alive "
                    + "could still fill it, so each of these is "
                    + (hasLate
                        ? "normally a range of numbers drawn by appends that rolled back, but the late events recorded here show that "
                            + "at least one range was not empty."
                        : "a range of numbers drawn by appends that rolled back - lost numbers, not lost events.")
                    + " Many of them mean many failed appends: "
                    + (facts.AppendMode == EventAppendMode.Rich
                        ? "under Rich appends a failed save normally leaves tombstones (E02) rather than a gap, so these are failures "
                            + "the tombstones did not cover."
                        : "under " + facts.AppendMode + " appends, an append that fails inside mt_quick_append_events after drawing "
                            + "its numbers - two appends racing past one version check, most often - leaves a gap rather than a "
                            + "tombstone."));
            }
        }

        if (hasLate)
        {
            sentences.Add("An event committed inside a range the daemon had already skipped (a late event): Marten recorded "
                + (late!.Recent > 0 ? late.Text(late.Recent) + " in the last day." : "such events earlier."));
        }
        else if (skippedToday && mayHaveLive)
        {
            sentences.Add("If such a transaction committed afterwards, its events would sit inside a range the daemon has already "
                + "passed (a late event).");
        }

        if (hasLate || (skippedToday && mayHaveLive))
        {
            sentences.Add(
                "On Marten 10 a late event is settled by the async single-stream projections - each rebuilds the stream, or does not "
                + "handle the event, and mt_high_water_late_events.repaired_projections lists them - but only while a daemon runs "
                + "the shard, in some process, and eventually. Every other async projection (multi-stream, event and flat-table "
                + "projections) and every subscription never sees it.");
        }

        if (late is { Proven: > 0 })
        {
            sentences.Add(
                "One or more of these late events were in a range skipped as Proven: the detector found nothing alive that could fill it, and an event "
                + "committed in it anyway. Marten logs that as an error - a bug in its high-water detection, not a configuration "
                + "problem - so it is worth reporting to Marten with the late event's row.");
        }

        if (skippedToday && mayHaveLive)
        {
            sentences.Add("Explain, on the projections screen while the mark is held, names the transactions that could be holding it.");
        }

        return string.Join(' ', sentences);
    }

    /// <summary>Whether a recorded skip reason says the detector skipped past something that could still have been alive.</summary>
    internal static bool LiveReason(string? reason) =>
        string.Equals(reason, "LiveTransaction", StringComparison.Ordinal) || string.Equals(reason, "WallClock", StringComparison.Ordinal);

    /// <summary>
    /// Names a mark: the store-wide one, or "a tenant's own". Never which tenant: evidence has no per-tenant gate, and D29 makes a
    /// finding that names a tenant a gated one.
    /// </summary>
    internal static string Mark(string tenantId)
    {
        ArgumentNullException.ThrowIfNull(tenantId);

        return tenantId.Length == 0 ? "the store-wide mark" : "a tenant's own mark";
    }

    /// <summary>
    /// How many skips each mark has, without naming a tenant: the store-wide mark's, then the tenants' own marks' counts
    /// (largest first, the first <see cref="MarksListed" /> of them, then "and N more").
    /// </summary>
    private static string ByMark(List<SkippedGap> skips)
    {
        List<string> parts = [];

        int storeWide = skips.Count(static x => x.IsStoreWide);
        if (storeWide > 0)
        {
            parts.Add("the store-wide mark: " + EventHealth.Count(storeWide));
        }

        List<int> tenants =
        [
            .. skips.Where(static x => !x.IsStoreWide)
                .GroupBy(static x => x.TenantId, StringComparer.Ordinal)
                .Select(static x => x.Count())
                .OrderByDescending(static x => x),
        ];

        if (tenants.Count > 0)
        {
            string counts = string.Join(", ", tenants.Take(MarksListed).Select(static x => EventHealth.Count(x)))
                + (tenants.Count > MarksListed ? " and " + EventHealth.Count(tenants.Count - MarksListed) + " more" : string.Empty);

            parts.Add(EventHealth.Count(tenants.Count) + (tenants.Count == 1 ? " tenant's own mark: " : " tenants' own marks: ") + counts);
        }

        return string.Join("; ", parts);
    }

    private static string ByReason(List<SkippedGap> skips) =>
        string.Join(
            ", ",
            skips.GroupBy(static x => x.Reason ?? "no reason recorded", StringComparer.Ordinal)
                .Select(static x => (Reason: x.Key, Count: x.Count()))
                .OrderByDescending(static x => x.Count)
                .ThenBy(static x => x.Reason, StringComparer.Ordinal)
                .Select(static x => x.Reason + ": " + EventHealth.Count(x.Count)));

    private static HealthRemedy? Remedy(SkippedGapsFacts facts, bool skippedToday)
    {
        if (!facts.TransactionEvidence)
        {
            return new HealthRemedy(
                "opts.Projections.UseTransactionEvidenceForGapSkipping = true;",
                "Marten's default: a gap is skipped only once nothing alive could still fill it, and a slow append is waited out "
                + "rather than passed. The cost is that a session left idle in transaction holds the mark until it ends - "
                + "PostgreSQL's idle_in_transaction_session_timeout is the backstop.");
        }

        if (facts.SkipDespiteLiveAfter is not null)
        {
            return new HealthRemedy(
                "opts.Projections.SkipStaleGapsDespiteLiveTransactionsAfter = null;",
                "Without the cap a gap a live transaction may still fill is never skipped, at the price of a mark that can stay "
                + "pinned behind a forgotten transaction (D01) - which the cap exists to bound. Keep it if that is the trade you "
                + "chose, and make it longer than your longest legitimate append.");
        }

        if (skippedToday && facts.AppendMode != EventAppendMode.Rich && !facts.ExclusiveLockOnConcurrentAppends)
        {
            return new HealthRemedy(
                "opts.Events.UseExclusiveLockOnConcurrentAppends = true;",
                "For appends with an expected version: the loser of a race waits at the version check and fails before it draws a "
                + "sequence number, so it leaves no gap. Appends without an expected version are unaffected; contended streams pay "
                + "for it in throughput.");
        }

        return null;
    }
}
