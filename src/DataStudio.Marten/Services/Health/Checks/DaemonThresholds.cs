using DataStudio.Database.Services.Health;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>The daemon checks' thresholds: first values, written down, calibrated by the live tests.</summary>
/// <remarks>These are times and multiples of the store's own polling settings, read off the store each sweep.</remarks>
internal static class DaemonThresholds
{
    /// <summary>D01: a mark pinned behind a gap this long is a Warning. Marten itself holds a gap for <c>StaleSequenceThreshold</c> (3 s) before it even asks whether it is dead.</summary>
    public static readonly TimeSpan PinnedWarning = TimeSpan.FromMinutes(1);

    /// <summary>D01: ... and this long, Critical.</summary>
    public static readonly TimeSpan PinnedCritical = TimeSpan.FromMinutes(10);

    /// <summary>D02's floor: the least "nothing has been written for" window a running daemon is given.</summary>
    public static readonly TimeSpan MinimumQuiet = TimeSpan.FromMinutes(1);

    /// <summary>D02: no progression write for more than this many <c>SlowPollingTime</c>s, plus <see cref="MinimumQuiet" />.</summary>
    public const int DaemonQuietPolls = 2;

    /// <summary>D05: the least time a failure a sweep saw is remembered.</summary>
    public static readonly TimeSpan MinimumRestartMemory = TimeSpan.FromMinutes(10);

    /// <summary>
    /// D02's window for a store: a poll is <c>SlowPollingTime</c> while idle, so two of them and a minute is a daemon that is
    /// not writing.
    /// </summary>
    public static TimeSpan DaemonQuiet(TimeSpan slowPollingTime) => slowPollingTime * DaemonQuietPolls + MinimumQuiet;

    /// <summary>
    /// How long a failure a sweep saw keeps a restarted shard reported while its agent reads Running where it failed:
    /// <see cref="MinimumRestartMemory" />, or three of the advisor's sampling intervals where that is longer - so a host that
    /// samples every hour still holds the sample that saw the failure when the next one comes.
    /// </summary>
    /// <param name="healthInterval">The advisor's effective sampling interval.</param>
    public static TimeSpan RestartMemoryFor(TimeSpan healthInterval)
    {
        TimeSpan threeIntervals = healthInterval * 3;
        return threeIntervals > MinimumRestartMemory ? threeIntervals : MinimumRestartMemory;
    }
}

/// <summary>The history series the daemon checks write and read (<c>HealthHistory</c>).</summary>
/// <remarks>
/// One writer per series, as the sweep requires: D01 writes whether a committed event waits behind the mark; D05 where each
/// shard it saw failed or paused stood and how it failed - and, for those shards, where they stand since. Both are
/// <see cref="HealthGate.Database" /> checks, so every series here is read at that gate.
/// </remarks>
internal static class DaemonSeries
{
    /// <summary>
    /// The mark a committed event was waiting behind, pinned by a gap, when this sample was taken - or
    /// <see cref="NotWaiting" />. Written every time D01 reads, so "no value" means "not read", never "not waiting".
    /// </summary>
    public const string WaitingMark = "daemon.waiting-mark";

    /// <summary><see cref="WaitingMark" />'s value when nothing committed waits behind a gap.</summary>
    public const double NotWaiting = -1;

    /// <summary>
    /// D05: where a shard's progression row stood, sampled only for a shard an earlier sample saw failed or paused: what says,
    /// with <see cref="AgentPosition" />, that it got past its failure or still stands where it failed. The row is there
    /// whichever process runs the daemon.
    /// </summary>
    public static string ShardPosition(string shard) => "daemon.shard-position:" + shard;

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
    /// D05: where the agent the daemon in this process runs for a shard stood (<c>ISubscriptionAgent.Position</c>, its last
    /// committed sequence), sampled for the same shards as <see cref="ShardPosition" />. The only one of the two on a store
    /// that partitions its events by tenant, whose shards have a progression row for each tenant.
    /// </summary>
    public static string AgentPosition(string shard) => "daemon.agent-position:" + shard;

    /// <summary>The prefix every <see cref="ShardFailedAt" /> series shares.</summary>
    public const string ShardFailedAtPrefix = "daemon.shard-failed-at:";
}
