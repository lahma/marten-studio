using System.Globalization;
using DataStudio.Database.Services;

namespace DataStudio.StoreKit.Services.Projections;

/// <summary>Which coordinator runs the daemon this process hosts (M7) - what a <see cref="DaemonHostingState.Hosted" /> answer adds.</summary>
/// <remarks>
/// Read at Marten <c>V9.39.0</c> and <c>v9.54.2</c> with JasperFx <c>V2.74.0</c> and <c>V2.95.1</c>, where the
/// coordinators, the distributors and <c>IProjectionSet</c> are byte-identical.
/// </remarks>
internal enum DaemonCoordination
{
    /// <summary>No coordinator was asked: no daemon is hosted here, or an external system runs the projections.</summary>
    None = 0,

    /// <summary>
    /// A coordinator with a leadership loop (<c>ProjectionCoordinatorBase</c>: Marten's <c>ProjectionCoordinator</c>,
    /// which <c>AddAsyncDaemon(Solo | HotCold)</c> registers). Every <c>LeadershipPollingTime</c> - <c>AgentPauseTime</c>
    /// while a shard is paused - it starts every agent of every set it holds the lock for that is not running, and stops
    /// the agents of a set it does not hold. Solo holds every set and takes no lock; HotCold holds a set only while it holds
    /// that set's advisory lock: one per shard on a single database, one per database on several.
    /// </summary>
    LeadershipLoop = 1,

    /// <summary>
    /// <c>ExplicitProjectionCoordinator</c>, which <c>MartenDaemonModeIsSolo()</c> registers when no coordinator is registered yet
    /// (since Marten 10.0.0-rc.4 it keeps one <c>AddAsyncDaemon()</c> registered first): no leadership loop. An agent
    /// runs once something starts it, nothing restarts one that stops, and its pause is its <c>StopAsync</c>.
    /// </summary>
    Explicit = 2,

    /// <summary>A coordinator that is neither, which hands out daemons: how it distributes agents is its own.</summary>
    Other = 3,
}

/// <summary>How the leadership loop's distributor divides the shards between nodes.</summary>
internal enum DaemonDistribution
{
    /// <summary>Not known: no leadership loop, or a distributor of another kind.</summary>
    Unknown = 0,

    /// <summary><c>SoloProjectionDistributor</c>: this node holds every set, with no lock.</summary>
    Solo = 1,

    /// <summary><c>SingleTenantProjectionDistributor</c> (HotCold over one database): one advisory lock per store-global shard.</summary>
    PerShard = 2,

    /// <summary><c>MultiTenantedProjectionDistributor</c> (HotCold over several): one advisory lock per database, <c>DaemonLockId</c>.</summary>
    PerDatabase = 3,
}

/// <summary>
/// What the projections screen and the dead-letter page say about the daemon topology - which agents this node runs, under
/// what mode, and why a Start, a Stop or a Rewind does nothing here or is refused (M7). Pure text over a
/// <see cref="DaemonStatus" />, so each sentence is a unit test.
/// </summary>
internal static class DaemonTopologyWording
{
    /// <summary>The card's "This node" sentence, or <see langword="null" /> where the card's explanation already says it.</summary>
    /// <param name="text">The module's words for how its coordinator runs the daemon.</param>
    /// <param name="daemon">The daemon card's state.</param>
    public static string? Describe(StoreText text, DaemonStatus daemon)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(daemon);

        if (daemon.IsExternallyManaged)
        {
            return "An external system - Wolverine's managed distribution, typically - decides which node runs each agent, and "
                + "Data Studio does not ask it, so it cannot say which run on this node. Their progress below is read from the "
                + "database either way.";
        }

        if (!daemon.IsHostedHere)
        {
            return null;
        }

        string running = Agents(daemon.Agents.Count(static x => string.Equals(x.Status, "Running", StringComparison.OrdinalIgnoreCase)));

        return daemon.Coordination switch
        {
            DaemonCoordination.LeadershipLoop when daemon.IsHotCold => HotCold(daemon, running),
            DaemonCoordination.LeadershipLoop =>
                "Solo: this process runs every async shard of this database itself and takes no leadership lock, and while "
                + "its coordinator's loop runs it starts any agent that is not running within "
                + Seconds(daemon.LeadershipPollingTime) + ". It runs " + running + " now.",
            DaemonCoordination.Explicit => text.ExplicitCoordination(running),
            _ => text.ForeignCoordination(running),
        };
    }

    /// <summary>Why Start on <paramref name="shard" /> would do nothing here, or be refused - <see langword="null" /> when neither.</summary>
    /// <param name="daemon">The daemon card's state.</param>
    /// <param name="shard">The shard's identity.</param>
    public static string? StartRefusal(DaemonStatus daemon, string shard)
    {
        ArgumentNullException.ThrowIfNull(daemon);

        if (daemon.IsRunningHere(shard))
        {
            return AlreadyRunning(shard);
        }

        return daemon.LeadsHere(shard) == false ? LedElsewhere(shard) : null;
    }

    /// <summary>Why Stop on <paramref name="shard" /> would do nothing here - <see langword="null" /> when it would stop something.</summary>
    /// <param name="daemon">The daemon card's state.</param>
    /// <param name="shard">The shard's identity.</param>
    public static string? StopRefusal(DaemonStatus daemon, string shard)
    {
        ArgumentNullException.ThrowIfNull(daemon);

        return daemon.RunsHere(shard) ? null : NothingToStop(shard, daemon.IsHotCold);
    }

    // The shard and projection below are what the circuit named - a visitor's text until the daemon has looked it up, and a
    // Stop of a shard no agent runs for never does - so each refusal carries it escaped and bounded, as H1 has every
    // refusal carry a projection or shard name and 9209 log its target (INT-W1).

    /// <summary>Start of a shard whose agent already runs here: the daemon's start is idempotent, and starts nothing.</summary>
    public static string AlreadyRunning(string shard) =>
        StudioLogValue.Cap(shard) + " is already running on this node, so Start would do nothing: nothing was started.";

    /// <summary>Stop of a shard no agent runs for here.</summary>
    /// <param name="shard">The shard.</param>
    /// <param name="hotCold">Whether the daemon runs HotCold, where the shard may run on another node.</param>
    public static string NothingToStop(string shard, bool hotCold) =>
        "No agent for " + StudioLogValue.Cap(shard) + " runs on this node, so Stop would do nothing: nothing was stopped."
        + (hotCold ? " Under HotCold it runs on whichever node holds its leadership lock." : string.Empty);

    /// <summary>Start, under HotCold, of a shard whose leadership lock this node does not hold.</summary>
    public static string LedElsewhere(string shard) =>
        "Under HotCold, " + StudioLogValue.Cap(shard) + " runs on the node that holds its leadership lock, and this node does not hold it: an "
        + "agent started here would run beside that node's, and the two would write the same progression row. Nothing was "
        + "started. Resume the daemon here, and the coordinators start it wherever the lock is held.";

    /// <summary>A rewind, under HotCold, of a projection whose leadership lock this node does not hold.</summary>
    public static string RewindLedElsewhere(string projection) =>
        "Under HotCold, " + StudioLogValue.Cap(projection) + " runs on the node that holds its leadership lock, and this node does not hold it: a "
        + "rewind here would restart its agents on this node, beside that node's. Rewind it from the node that runs it - its "
        + "projections screen says it leads the shards.";

    /// <summary>What a rewind does while Data Studio's pause is in effect, said in its confirm dialog.</summary>
    public const string RewindWhilePaused =
        " Data Studio's pause of this store's daemon is in effect, and a rewind restarts this projection's agents on this "
        + "node now: they run while the rest stay paused.";

    private static string HotCold(DaemonStatus daemon, string running)
    {
        int shards = daemon.Leadership.Count;
        int led = daemon.Leadership.Count(static x => x.Value);

        string held = shards == 0
            ? "Data Studio cannot tell which of this database's shards it leads."
            : led == 0
                ? "This node holds the lock for none of this database's " + Count(shards, "shard") + ": another node runs them, or none has started yet."
                : "This node holds the lock for " + led.ToString(CultureInfo.InvariantCulture) + " of this database's "
                  + Count(shards, "shard") + ".";

        return "HotCold: each shard runs on the one node that holds its leadership lock, and a coordinator starts agents only "
            + "for the locks it holds. " + held + " It runs " + running + " now.";
    }

    private static string Agents(int count) => Count(count, "agent");

    private static string Count(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
}
