using System.Globalization;
using DataStudio.Database.Services.Health;

namespace DataStudio.StoreKit.Services.Projections;

/// <summary>The daemon checks' thresholds: first values, written down, calibrated by the live tests.</summary>
/// <remarks>
/// A threshold becomes configurable only once its unit is honest (the <see cref="ProjectionLagThresholds" />
/// rule). These are times and multiples of the store's own polling settings, read off the store each sweep.
/// </remarks>
internal static class DaemonThresholds
{
    /// <summary>
    /// How many samples the advisor's history keeps per series (the health history's capacity): the number a window of samples is counted in. The kit cannot name the engine's
    /// <c>HealthHistory.Capacity</c>, so a test holds the two equal.
    /// </summary>
    public const int HistorySamples = 60;

    /// <summary>
    /// How long a failure a sweep saw keeps a restarted shard reported while its agent reads Running where it failed: the
    /// daemon checks' trailing window (<see cref="TrendWindow" />, 10 min), or three of the advisor's sampling intervals
    /// where that is longer - so a host that samples every hour still holds the sample that saw the failure when the next
    /// one comes.
    /// </summary>
    /// <param name="healthInterval">The advisor's effective sampling interval.</param>
    public static TimeSpan RestartMemoryFor(TimeSpan healthInterval)
    {
        TimeSpan threeIntervals = healthInterval * 3;
        return threeIntervals > TrendWindow ? threeIntervals : TrendWindow;
    }

    /// <summary>D01: a mark pinned behind a gap this long is a Warning. Marten itself holds a gap for <c>StaleSequenceThreshold</c> (3 s) before it even asks whether it is dead.</summary>
    public static readonly TimeSpan PinnedWarning = TimeSpan.FromMinutes(1);

    /// <summary>D01: ... and this long, Critical.</summary>
    public static readonly TimeSpan PinnedCritical = TimeSpan.FromMinutes(10);

    /// <summary>D02's floor: the least "nothing has been written for" window a running daemon is given.</summary>
    public static readonly TimeSpan MinimumQuiet = TimeSpan.FromMinutes(1);

    /// <summary>D02: no progression write for more than this many <c>SlowPollingTime</c>s, plus <see cref="MinimumQuiet" />.</summary>
    public const int DaemonQuietPolls = 2;

    /// <summary>D03: a shard that has not moved for this many <c>SlowPollingTime</c>s (and at least <see cref="ShardQuietFloor" />).</summary>
    public const int ShardQuietPolls = 5;

    /// <summary>
    /// D03's floor. A healthy shard is still for as long as one page takes, and a page of a slow projection - a
    /// handler that calls out, a large <c>BatchSize</c> - can take minutes, so a minute was a slow shard's false alarm.
    /// </summary>
    public static readonly TimeSpan ShardQuietFloor = TimeSpan.FromMinutes(5);

    /// <summary>D03: the window is at least this many times the shard's typical page, as the advisor saw it.</summary>
    public const int PageCalibrationMultiple = 3;

    /// <summary>
    /// D03's ceiling: however slow the shard's pages, the window is never longer than this - nor than half of what the
    /// advisor's history holds, or "ahead of the shard for the whole window" could never be seen and D03 would go blind.
    /// </summary>
    public static readonly TimeSpan ShardQuietCeiling = TimeSpan.FromMinutes(20);

    /// <summary>D04 and D06: the trailing window a trend is read over.</summary>
    public static readonly TimeSpan TrendWindow = TimeSpan.FromMinutes(10);

    /// <summary>D04 and D06: the shortest span two samples must cover before a trend is believed.</summary>
    public static readonly TimeSpan MinimumWatch = TimeSpan.FromMinutes(1);

    /// <summary>
    /// D02's window for a store - and the window every daemon check gives a running high-water agent to write: a
    /// poll is <c>SlowPollingTime</c> while idle, so two of them and a minute is a daemon that is not writing.
    /// </summary>
    public static TimeSpan DaemonQuiet(TimeSpan slowPollingTime) => slowPollingTime * DaemonQuietPolls + MinimumQuiet;

    /// <summary>
    /// D03's window for a shard: <c>max(5 x SlowPollingTime, 5 min, 3 x its typical page)</c>, and never more than
    /// <c>min(20 min, half the history's span)</c> - calibrated by the shard's own cadence where the history has one,
    /// floored where it has not, and capped so that the window can always be watched whole.
    /// </summary>
    /// <param name="slowPollingTime">The store's <c>SlowPollingTime</c>.</param>
    /// <param name="healthInterval">The advisor's sampling interval (<c>EffectiveHealthInterval</c>), which sets how long its history spans.</param>
    /// <param name="typicalPage">The median page the advisor saw this shard take (<see cref="ProjectionTrend.TypicalPage" />), if it saw one.</param>
    public static TimeSpan ShardQuiet(TimeSpan slowPollingTime, TimeSpan healthInterval, TimeSpan? typicalPage = null)
    {
        TimeSpan window = slowPollingTime * ShardQuietPolls;

        if (window < ShardQuietFloor)
        {
            window = ShardQuietFloor;
        }

        if (typicalPage is { } page && page * PageCalibrationMultiple > window)
        {
            window = page * PageCalibrationMultiple;
        }

        TimeSpan ceiling = ShardQuietCeilingFor(healthInterval);
        return window > ceiling ? ceiling : window;
    }

    /// <summary>The most D03's window may be for a history sampled every <paramref name="healthInterval" />.</summary>
    public static TimeSpan ShardQuietCeilingFor(TimeSpan healthInterval)
    {
        TimeSpan half = healthInterval * HistorySamples / 2;
        return half < ShardQuietCeiling ? half : ShardQuietCeiling;
    }
}

/// <summary>The history series the daemon checks write and read (<c>HealthHistory</c>).</summary>
/// <remarks>
/// One writer per series, as the sweep requires: D01 writes the sequence, the mark and whether a committed event
/// waits behind it, D03 the shard positions and per-row thresholds, D05 where each shard it saw failed or paused stood
/// and how - and, for those shards, where their agents here stand since - D06 the dead-letter counts. D04 and the
/// projections screen only read (the screen's own chart keeps samples of its own, <c>ProjectionLagHistory</c>). Every writer is a
/// <see cref="HealthGate.Database" /> check, so every series here is read at that gate.
/// </remarks>
internal static class DaemonSeries
{
    /// <summary>The event sequence's handed-out ceiling - the number the projections screen measures lag against.</summary>
    public const string HighestSequence = "daemon.highest-sequence";

    /// <summary>The store-global high-water mark.</summary>
    public const string HighWaterMark = "daemon.high-water-mark";

    /// <summary>
    /// The mark a committed event was waiting behind, pinned by a gap, when this sample was taken - or
    /// <see cref="NotWaiting" />. Written every time D01 reads, so "no value" means "not read", never "not waiting".
    /// </summary>
    public const string WaitingMark = "daemon.waiting-mark";

    /// <summary><see cref="WaitingMark" />'s value when nothing committed waits behind a gap.</summary>
    public const double NotWaiting = -1;

    /// <summary>A shard's position, by identity.</summary>
    public static string ShardPosition(string shard) => "daemon.shard-position:" + shard;

    /// <summary>A shard's per-row warning threshold, when its progression row carries one.</summary>
    public static string ShardWarningThreshold(string shard) => "daemon.shard-warning-threshold:" + shard;

    /// <summary>A shard's per-row critical threshold, when its progression row carries one.</summary>
    public static string ShardCriticalThreshold(string shard) => "daemon.shard-critical-threshold:" + shard;

    /// <summary>A projection's dead-letter count.</summary>
    public static string DeadLetters(string projection) => "daemon.dead-letters:" + projection;

    /// <summary>The prefix every dead-letter series shares.</summary>
    public const string DeadLettersPrefix = "daemon.dead-letters:";

    /// <summary>
    /// D05: the position a shard stood at when a sweep saw it failed or paused - what a later sweep, which may land after
    /// the coordinator has restarted it and before it fails again, when its agent reads Running, judges its progress by.
    /// </summary>
    public static string ShardFailedAt(string shard) => ShardFailedAtPrefix + shard;

    /// <summary>D05: when that pause began, in Unix milliseconds of the daemon's own clock - a later pause is a later attempt.</summary>
    public static string ShardPausedAt(string shard) => "daemon.shard-paused-at:" + shard;

    /// <summary>D05: how it failed, as the number of its <c>ShardFailureCategory</c>, so that a finding made from memory names its remedy.</summary>
    public static string ShardFailureCategory(string shard) => "daemon.shard-failure-category:" + shard;

    /// <summary>
    /// D05's own position series: where the agent the daemon in this process runs for a shard stood
    /// (<c>ISubscriptionAgent.Position</c>, its last committed sequence), sampled only for a shard an earlier sample saw
    /// failed or paused. What D05's progress rule reads besides <see cref="ShardPosition" />, so that a store D03 does not
    /// judge - one that partitions its events by tenant - still ends a failure the shard got past.
    /// </summary>
    public static string AgentPosition(string shard) => "daemon.agent-position:" + shard;

    /// <summary>The prefix every <see cref="ShardFailedAt" /> series shares.</summary>
    public const string ShardFailedAtPrefix = "daemon.shard-failed-at:";
}

/// <summary>The high-water reading: one snapshot of the mark, its bookkeeping and the sequence.</summary>
/// <param name="ServerNow">The server's <c>transaction_timestamp()</c> - every age below is measured against it.</param>
/// <param name="HighestSequence">The sequence's handed-out ceiling (0 for a sequence nothing drew from).</param>
/// <param name="Mark">The store-global high-water mark, or <see langword="null" /> before the daemon ever wrote one.</param>
/// <param name="MarkUpdated">The mark row's <c>last_updated</c>.</param>
/// <param name="StuckMark">The stuck-gap row's mark.</param>
/// <param name="StuckSince">When the daemon first saw that mark pinned.</param>
/// <param name="FenceMark">The allocation fence's sequence.</param>
/// <param name="FenceUpdated">When the fence was last restamped - while caught up, every high-water poll.</param>
/// <param name="LatestWrite">The newest <c>last_updated</c> of any progression row.</param>
/// <param name="NextCommitted">The first committed sequence above the mark, or <see langword="null" /> for none.</param>
internal sealed record HighWaterReading(
    DateTimeOffset ServerNow,
    long HighestSequence,
    long? Mark,
    DateTimeOffset? MarkUpdated,
    long? StuckMark,
    DateTimeOffset? StuckSince,
    long? FenceMark,
    DateTimeOffset? FenceUpdated,
    DateTimeOffset? LatestWrite,
    long? NextCommitted)
{
    /// <summary>
    /// The highest number the sequence has handed out, as Marten itself reads it (#5091's <c>AllocatedSequenceHigh</c>):
    /// <c>last_value</c> once called, <c>last_value - 1</c> before - so a sequence restarted at <c>n</c> reads
    /// <c>n - 1</c>, and the next append takes <c>AllocatedHigh + 1</c>. <see langword="null" /> for a reading that
    /// predates it. D09's.
    /// </summary>
    public long? AllocatedHigh { get; init; }

    /// <summary>
    /// The highest committed <c>seq_id</c> in <c>mt_events</c>, or <see langword="null" /> for an empty table (or a reading
    /// that predates it). D09's.
    /// </summary>
    public long? HighestCommitted { get; init; }

    /// <summary>
    /// The sequence's raw <c>last_value</c> - Marten's <c>HighestSequence</c>, which <c>TryCorrectProgressInDatabaseAsync</c>
    /// compares the mark with and moves progression to - or <see langword="null" /> for a reading that predates it. D09's.
    /// </summary>
    public long? SequenceLastValue { get; init; }

    /// <summary>
    /// Whether the stuck-gap row describes the mark as it is now. Marten upserts it only when the mark differs and
    /// never deletes it (V9.39.0, V9.50.2), so a row whose mark is behind the mark's own row is an old pin, long gone.
    /// </summary>
    public bool StuckRowIsCurrent => Mark is { } mark && StuckMark == mark && StuckSince is not null;

    /// <summary>
    /// Whether the numbers just above the mark were handed out and are not committed: the next committed event is
    /// further on, or there is none and the sequence has handed out more.
    /// </summary>
    public bool GapAboveMark => Mark is { } mark
        && HighestSequence > mark
        && (NextCommitted is null || NextCommitted > mark + 1);

    /// <summary>
    /// The mark is pinned behind a gap, as Marten itself recorded it - whether or not anything committed waits above
    /// it. What D02 stands down on and what the Explain asks about; D01 asks the narrower
    /// <see cref="IsHoldingCommittedEvents" />.
    /// </summary>
    public bool IsPinnedBehindGap => StuckRowIsCurrent && GapAboveMark;

    /// <summary>
    /// The pin is holding something back: a committed event is waiting above the gap. With nothing committed above it,
    /// the numbers are handed out and not committed - a long append on an idle store, a rolled-back append, a tail gap
    /// Marten's legacy skipping never skips - and nothing is late because of it. Marten records that pin too
    /// (<c>GapDetector</c> returns the mark itself and <c>trackStuckGap</c> upserts <c>HighWaterStuckGap</c>, V9.39.0
    /// and V9.50.2), so the stuck-gap row alone is not a delay.
    /// </summary>
    public bool IsHoldingCommittedEvents => IsPinnedBehindGap && NextCommitted is not null;

    /// <summary>How long the mark has been pinned, in server time, when it is.</summary>
    public TimeSpan? PinnedFor => IsPinnedBehindGap && StuckSince is { } since ? ServerNow - since : null;

    /// <summary>The gap's range: from just above the mark to just below the next committed event (or the ceiling).</summary>
    public (long From, long To)? GapRange => IsPinnedBehindGap && Mark is { } mark
        ? (mark + 1, NextCommitted is { } next ? next - 1 : HighestSequence)
        : null;

    /// <summary>How long ago anything at all was written to the progression table, in server time.</summary>
    public TimeSpan? SinceLatestWrite => LatestWrite is { } latest ? ServerNow - latest : null;

    /// <summary>How long ago the mark's row was written.</summary>
    public TimeSpan? SinceMarkUpdated => MarkUpdated is { } updated ? ServerNow - updated : null;

    /// <summary>How long ago the allocation fence was restamped.</summary>
    public TimeSpan? SinceFenceUpdated => FenceUpdated is { } updated ? ServerNow - updated : null;
}

/// <summary>A time span and a count, as the daemon screens and checks write them.</summary>
internal static class DaemonFigures
{
    /// <summary>A time span for a person: "45 s", "12 min", "3 h 5 min".</summary>
    public static string Format(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span < TimeSpan.FromSeconds(1))
        {
            return span.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms";
        }

        if (span < TimeSpan.FromMinutes(1))
        {
            return span.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
        }

        if (span < TimeSpan.FromHours(1))
        {
            return ((int) span.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min";
        }

        if (span < TimeSpan.FromDays(2))
        {
            return ((int) span.TotalHours).ToString(CultureInfo.InvariantCulture) + " h "
                + span.Minutes.ToString(CultureInfo.InvariantCulture) + " min";
        }

        return ((int) span.TotalDays).ToString(CultureInfo.InvariantCulture) + " days";
    }

    /// <summary>A count for a person.</summary>
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
