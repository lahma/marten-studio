using System.Globalization;
using JasperFx.Events.Projections;

namespace DataStudio.StoreKit.Services.Projections;

/// <summary>
/// One projection as the store was <em>configured</em>, before anything is known about what it has
/// actually done.
/// </summary>
/// <remarks>
/// Read from <c>store.Options.Events.Projections()</c>, which answers
/// <c>JasperFx.Events.Subscriptions.ISubscriptionSource</c>. The static model is the list: a projection
/// that has never run still has a row, and a row with no progress behind it is a fact about the store
/// rather than an empty result.
/// </remarks>
/// <param name="Name">The projection's name, which is also what a rebuild is asked for by.</param>
/// <param name="Lifecycle">Inline, Async or Live - the property of the registration, not of the type.</param>
/// <param name="SubscriptionType">Projection, Subscription, or whatever else JasperFx calls it.</param>
/// <param name="Version">The projection version, bumped by a host to force a rebuild.</param>
/// <param name="ImplementationTypeName">
/// The CLR type the host registered, for the person reading the row: its simple name, a closed generic with its type arguments
/// (<c>SingleStreamProjection&lt;Booking, Guid&gt;</c>, which is what <c>Snapshot&lt;T&gt;()</c> registers).
/// </param>
/// <param name="ShardNames">
/// Every shard this projection runs as, by <c>ShardName.Identity</c> (<c>{Projection}:{Key}</c>). A
/// projection that is not sharded has exactly one, called <c>All</c>; a composite projection bundles its
/// stages and reports one.
/// </param>
internal sealed record ProjectionInfo(
    string Name,
    ProjectionLifecycle Lifecycle,
    string SubscriptionType,
    uint Version,
    string ImplementationTypeName,
    IReadOnlyList<string> ShardNames)
{
    /// <summary>Whether the async daemon is the thing that runs this projection.</summary>
    public bool IsAsync => Lifecycle == ProjectionLifecycle.Async;

    /// <summary>
    /// A composite projection's members, by the shard identity each records its progress under
    /// (<c>{Member}:All</c>) - empty for every other projection.
    /// </summary>
    /// <remarks>
    /// A composite runs as one agent, on its own shard, and each member records a progression row of its own in the same
    /// batch (<c>ExecutionStage.ExecuteDownstreamAsync</c>, JasperFx 2.74.0 and 2.95.1): rows the composite's
    /// <c>ShardNames()</c> does not list. They are the composite's, so they are drawn under it - not as "Unregistered
    /// shards" that nothing advances - and they are not agents: nothing starts or stops one alone.
    /// </remarks>
    public IReadOnlyList<string> MemberShardNames { get; init; } = [];

    /// <summary>
    /// Whether this is a subscription registered with <c>Events.Subscribe(...)</c>, which <c>Projections()</c> does not
    /// list and the daemon's own <c>AllShards()</c> does (<c>SubscriptionsOf</c>). Its
    /// shards are started and stopped like any other; it has no projection to rebuild, and the studio does not rewind it.
    /// </summary>
    public bool IsSubscription { get; init; }
}

/// <summary>How far behind a shard is, as the table colours it.</summary>
internal enum LagSeverity
{
    /// <summary>Keeping up, or close enough.</summary>
    Ok,

    /// <summary>Behind by more than <see cref="ProjectionLagThresholds.Amber" /> events.</summary>
    Warning,

    /// <summary>Behind by more than <see cref="ProjectionLagThresholds.Red" /> events.</summary>
    Critical
}

/// <summary>
/// Where the two lag colours change.
/// </summary>
/// <remarks>
/// The studio's defaults, which a shard's own thresholds replace: a host's <c>MartenOptions.ProjectionThresholds</c> for
/// the shard's projection name first, then numbers it wrote into the progression row (<see cref="LagThresholdResolver" />). A
/// threshold is in events - the one unit the studio can compute honestly, not seconds behind. These two numbers are the ones an
/// operator recognises: a thousand events behind is worth looking at, a hundred thousand is worth acting on.
/// </remarks>
internal static class ProjectionLagThresholds
{
    /// <summary>Above this many events behind, the row is amber.</summary>
    public const long Amber = 1_000;

    /// <summary>Above this many events behind, the row is red.</summary>
    public const long Red = 100_000;

    /// <summary>The severity of one lag.</summary>
    public static LagSeverity Severity(long lag) => lag switch
    {
        > Red => LagSeverity.Critical,
        > Amber => LagSeverity.Warning,
        _ => LagSeverity.Ok
    };

    /// <summary>The severity of one lag against a shard's own thresholds, where its progression row carries them.</summary>
    public static LagSeverity Severity(long lag, long? warning, long? critical) =>
        lag > (critical ?? Red) ? LagSeverity.Critical
        : lag > (warning ?? Amber) ? LagSeverity.Warning
        : LagSeverity.Ok;
}

/// <summary>
/// One shard's progress, as the database records it and the tracker refines it.
/// </summary>
/// <param name="ShardName">The shard identity, <c>{Projection}:{Key}</c>.</param>
/// <param name="ProjectionName">The projection the shard belongs to.</param>
/// <param name="Sequence">The event sequence this shard has processed up to, or zero when it has never run.</param>
/// <param name="HighWater">The store's high-water mark, which is what the lag is measured against.</param>
/// <param name="AgentStatus">What the daemon says the agent is doing, or <see langword="null" /> when nothing said.</param>
/// <param name="PauseReason">Why it is paused, when it is.</param>
/// <param name="Failure">The failure that stopped it, flattened to a sentence.</param>
/// <param name="LastAdvanced">When this shard last moved.</param>
/// <param name="SkippedCount">How many events were skipped, which is how many dead letters this shard wrote.</param>
/// <param name="TenantId">The tenant the row is for, under tenant-partitioned progression.</param>
/// <param name="HasProgressRow">
/// Whether the database has a progression row for this shard at all. <see langword="false" /> is not the
/// same as sequence zero: one means "never started", the other means "started and has processed nothing",
/// and an operations screen that draws them the same way is lying (plan section 4.8).
/// </param>
/// <param name="IsLive">Whether the numbers came from the in-process tracker rather than the database.</param>
/// <param name="IsRegistered">
/// Whether a projection this store currently registers claims this shard. <see langword="false" /> is a
/// progression row left behind by a projection that has been removed from the host's registration or
/// renamed: it still explains why a table is stale, so it is rendered in its own section rather than
/// hidden (plan section 4.8 - "cannot report" and "nobody owns this" are values, not empty results).
/// </param>
/// <param name="LastProgress">When the shard last advanced, from its row's <c>last_updated</c> (server time).</param>
/// <param name="SinceLastProgress">How long ago that was, in server time, at the moment of the read.</param>
/// <param name="WarningThreshold">The row's own <c>warning_behind_threshold</c>, when one is written.</param>
/// <param name="CriticalThreshold">The row's own <c>critical_behind_threshold</c>, when one is written.</param>
internal sealed record ShardProgress(
    string ShardName,
    string ProjectionName,
    long Sequence,
    long HighWater,
    string? AgentStatus,
    string? PauseReason,
    string? Failure,
    DateTimeOffset? LastAdvanced,
    long? SkippedCount,
    string? TenantId,
    bool HasProgressRow,
    bool IsLive,
    bool IsRegistered = true,
    DateTimeOffset? LastProgress = null,
    TimeSpan? SinceLastProgress = null,
    long? WarningThreshold = null,
    long? CriticalThreshold = null)
{
    /// <summary>How many events this shard has still to process. Never negative.</summary>
    public long Lag => Math.Max(0, HighWater - Sequence);

    /// <summary>The colour this row wears: against the row's own thresholds when it carries them, the studio's otherwise.</summary>
    public LagSeverity Severity => ProjectionLagThresholds.Severity(Lag, WarningThreshold, CriticalThreshold);

    /// <summary>
    /// Whether <see cref="WarningThreshold" /> and <see cref="CriticalThreshold" /> are the host's
    /// <c>MartenOptions.ProjectionThresholds</c> for this shard's projection rather than the progression row's
    /// (<see cref="LagThresholdResolver" />).
    /// </summary>
    public bool ThresholdsFromOption { get; init; }

    /// <summary>The amber threshold that applies to this row.</summary>
    public long EffectiveWarningThreshold => WarningThreshold ?? ProjectionLagThresholds.Amber;

    /// <summary>The red threshold that applies to this row.</summary>
    public long EffectiveCriticalThreshold => CriticalThreshold ?? ProjectionLagThresholds.Red;

    /// <summary>Whether the shard is paused, by whatever name the daemon gave it.</summary>
    public bool IsPaused =>
        PauseReason is { Length: > 0 }
        || (AgentStatus is { Length: > 0 } status
            && status.Contains("pause", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the shard reported a failure.</summary>
    public bool HasFailed => Failure is { Length: > 0 };

    /// <summary>
    /// Whether this row is a composite projection's member (<see cref="ProjectionInfo.MemberShardNames" />): advanced by
    /// the composite's own agent, with no agent of its own to start or stop.
    /// </summary>
    public bool IsCompositeMember { get; init; }

    /// <summary>
    /// What the store's configuration says the row is (<c>ProgressionRowClassifier</c>), for a tenant's row and for
    /// a row nothing registered claims - <see langword="null" /> for a projection's own shard, and where no classifier was asked.
    /// </summary>
    public ProgressionRowClass? Classification { get; init; }
}

/// <summary>Whether the async daemon is running in this process at all.</summary>
internal enum DaemonHostingState
{
    /// <summary>A coordinator is registered here and answered for this database.</summary>
    Hosted,

    /// <summary>
    /// No coordinator is registered for this store, so the daemon - if there is one - is somewhere else.
    /// </summary>
    /// <remarks>
    /// A value, not an error (AGENTS.md hard rule 11). The alternative is
    /// <c>store.BuildProjectionDaemonAsync()</c>, which starts a second daemon beside the host's own and
    /// the two then fight over the same advisory locks until one hangs.
    /// </remarks>
    NotHostedInThisProcess,

    /// <summary>
    /// The store's <c>Projections.AsyncMode</c> is <c>DaemonMode.ExternallyManaged</c>: an external
    /// system - Wolverine's managed event-subscription distribution, typically - runs its async
    /// projections, and the studio never asks that system's coordinator anything.
    /// </summary>
    /// <remarks>
    /// Its own state rather than a flavour of <see cref="NotHostedInThisProcess" />, because the card says
    /// something different: "External", and that which node runs each agent is that system's to say.
    /// </remarks>
    ExternallyManaged
}

/// <summary>One running agent, as the daemon reports it.</summary>
/// <param name="ShardName">The shard identity the agent runs.</param>
/// <param name="Status">The agent's own status.</param>
/// <param name="Position">The sequence the agent has reached.</param>
/// <param name="HighWaterMark">The high-water mark the agent last saw.</param>
internal sealed record DaemonAgentInfo(string ShardName, string Status, long Position, long HighWaterMark);

/// <summary>
/// JasperFx's own daemon defaults, used only where a store's real setting could not be read.
/// </summary>
/// <remarks>
/// Its own type rather than a constant on <see cref="DaemonStatus" />, because a record's primary
/// constructor cannot use a constant declared in its own body as a parameter default (CS0103).
/// </remarks>
internal static class DaemonDefaults
{
    /// <summary>
    /// <c>DaemonSettings.LeadershipPollingTime</c>'s default: an <c>int</c> of milliseconds, 5000.
    /// Verified against JasperFx.Events 2.69.3.
    /// </summary>
    public const int LeadershipPollingMilliseconds = 5_000;
}

/// <summary>
/// What the daemon card draws.
/// </summary>
/// <param name="Hosting">Whether a daemon is reachable from this process.</param>
/// <param name="IsRunning">Whether that daemon is running. Meaningless when it is not hosted here.</param>
/// <param name="Mode">The configured <c>DaemonMode</c> - Disabled, Solo, HotCold or ExternallyManaged.</param>
/// <param name="Agents">The agents the daemon currently has, when it could be asked.</param>
/// <param name="HasAnyPaused">Whether the daemon reports any paused shard.</param>
/// <param name="HighWaterLastPolledAt">When the high-water agent last polled, when the daemon says.</param>
/// <param name="Explanation">Plain words for whoever is reading the card, especially when it is not hosted here.</param>
/// <param name="LeadershipPollingMilliseconds">
/// The store's own <c>LeadershipPollingTime</c>, which is how often the coordinator restarts every agent it finds missing:
/// the card's topology sentence quotes it, so the sentence is about this store rather than about the default.
/// </param>
/// <param name="RebuildingProjections">The projections the daemon here says it is rebuilding right now (JasperFx 2.86+).</param>
internal sealed record DaemonStatus(
    DaemonHostingState Hosting,
    bool IsRunning,
    string Mode,
    IReadOnlyList<DaemonAgentInfo> Agents,
    bool HasAnyPaused,
    DateTimeOffset? HighWaterLastPolledAt,
    string Explanation,
    int LeadershipPollingMilliseconds = DaemonDefaults.LeadershipPollingMilliseconds,
    IReadOnlyList<string>? RebuildingProjections = null)
{
    /// <summary>
    /// Whether the daemon here says it is rebuilding <paramref name="projection" /> (JasperFx 2.86+). A no proves nothing:
    /// below 2.86, and for a daemon that does not track it, the list is empty.
    /// </summary>
    public bool IsRebuildingHere(string projection) =>
        (RebuildingProjections ?? []).Contains(projection, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, bool> NoLeadership =
        new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Which coordinator runs the daemon here (M7), or <see cref="DaemonCoordination.None" /> when none is hosted here.</summary>
    public DaemonCoordination Coordination { get; init; }

    /// <summary>How its leadership loop divides the shards between nodes, where it has one.</summary>
    public DaemonDistribution Distribution { get; init; }

    /// <summary>
    /// For each registered async shard of this database, by store-global identity, whether this node holds the leadership
    /// lock it runs under (<c>DaemonLeadership</c>) - under HotCold only; empty otherwise, and where it could not be told.
    /// </summary>
    public IReadOnlyDictionary<string, bool> Leadership { get; init; } = NoLeadership;

    /// <summary>Whether shards run on whichever node holds their lock: Marten's coordinator under HotCold.</summary>
    public bool IsHotCold =>
        Coordination == DaemonCoordination.LeadershipLoop && Distribution is DaemonDistribution.PerShard or DaemonDistribution.PerDatabase;

    /// <summary>
    /// Whether this node holds the leadership lock <paramref name="shardName" /> runs under - always, under Solo; per lock,
    /// under HotCold - or <see langword="null" /> where there is no such lock to hold or it could not be told.
    /// </summary>
    public bool? LeadsHere(string shardName)
    {
        if (Coordination != DaemonCoordination.LeadershipLoop)
        {
            return null;
        }

        if (Distribution == DaemonDistribution.Solo)
        {
            return true;
        }

        if (!IsHotCold || !ShardName.TryParse(shardName, out ShardName? shard) || shard is null)
        {
            return null;
        }

        string neutral = shard.TenantId is null ? shard.Identity : ShardName.Compose(shard.Name, shard.ShardKey, null, shard.Version).Identity;
        return Leadership.TryGetValue(neutral, out bool leads) ? leads : null;
    }

    /// <summary>Whether a daemon of this process answers for this database.</summary>
    public bool IsHostedHere => Hosting == DaemonHostingState.Hosted;

    /// <summary>Whether an external system runs this store's async projections.</summary>
    public bool IsExternallyManaged => Hosting == DaemonHostingState.ExternallyManaged;

    /// <summary>How often the coordinator restarts agents it finds missing.</summary>
    public TimeSpan LeadershipPollingTime => TimeSpan.FromMilliseconds(LeadershipPollingMilliseconds);

    /// <summary>How long ago the high-water mark was polled, against <paramref name="now" />.</summary>
    public TimeSpan? HighWaterAge(DateTimeOffset now) =>
        HighWaterLastPolledAt is { } polled && polled <= now ? now - polled : null;
}

/// <summary>
/// Everything the projections page renders for one scope.
/// </summary>
/// <param name="Projections">The static model, one row per registered projection.</param>
/// <param name="Progress">Shard progress, sorted by lag descending.</param>
/// <param name="Daemon">The daemon card.</param>
/// <param name="HighWaterMark">The store's highest event sequence, which every lag is measured against.</param>
/// <param name="ReadAt">When this was read, so a stale poll can be told apart from a stalled shard.</param>
/// <param name="HasEventStore">
/// Whether this database has an event store at all.
/// <para>
/// A third state beside "nothing has happened" and "could not read": the tables are simply not there, so
/// there is no progression to report and no high-water mark to measure against, and every number on this
/// record is zero for that reason rather than because a projection has stalled. The studio answers it
/// from <c>information_schema</c> and never by asking Marten, whose own progress reads would create the
/// event store to answer (hard rule 14) - so a page that draws this as "no event store in this database"
/// is drawing the fact, not a failure.
/// </para>
/// </param>
/// <param name="DatabaseId">The resolved database's identity, which the health advisor's history is keyed by.</param>
internal sealed record ProjectionsView(
    IReadOnlyList<ProjectionInfo> Projections,
    IReadOnlyList<ShardProgress> Progress,
    DaemonStatus Daemon,
    long HighWaterMark,
    DateTimeOffset ReadAt,
    bool HasEventStore = true,
    string? DatabaseId = null)
{
    /// <summary>An empty view, for a scope that could not be read.</summary>
    public static ProjectionsView Empty { get; } = new(
        [],
        [],
        new DaemonStatus(DaemonHostingState.NotHostedInThisProcess, false, "Unknown", [], false, null, "Nothing has been read yet."),
        0,
        DateTimeOffset.MinValue);

    private static readonly IReadOnlyDictionary<string, ShardTrend> NoTrends =
        new Dictionary<string, ShardTrend>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each shard's lag trend from the health advisor's samples, judged as D04 judges it (a pause, a rebuild, an agent
    /// that is not running, a shard or a mark that has not moved withhold it) - only for a visitor the store policy
    /// passes for the database as a whole, because the samples are database-wide numbers the advisor reads at that
    /// gate, and only while the samples are recent. Empty otherwise: no arrow is drawn.
    /// </summary>
    public IReadOnlyDictionary<string, ShardTrend> Trends { get; init; } = NoTrends;

    private static readonly IReadOnlyDictionary<string, ShardLagHistory> NoLagHistories =
        new Dictionary<string, ShardLagHistory>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each registered shard's history from this screen's own samples (<see cref="ProjectionLagHistory" />): its lag chart,
    /// its arrow and a running rebuild's estimate - for the shards this visitor's read returned that have samples, and
    /// for no other. The arrow here wins over <see cref="Trends" />, which the screen falls back to while its own samples
    /// are too few to say anything.
    /// </summary>
    public IReadOnlyDictionary<string, ShardLagHistory> LagHistories { get; init; } = NoLagHistories;

    /// <summary>The studio's own thresholds that apply to this store's shards, or <see langword="null" /> when not read.</summary>
    public ProjectionThresholds? Thresholds { get; init; }

    /// <summary>
    /// Whether to warn that nothing anywhere appears to be running these projections.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Four things have to be true at once: the store has async projections, no daemon is hosted in this
    /// process, no shard has ever advanced - and there is something to have advanced over. Any one of
    /// them alone is ordinary - a host that runs its daemon in another process is a supported deployment,
    /// and the studio must not call it broken.
    /// </para>
    /// <para>
    /// The last one is <see cref="HighWaterMark" /> above zero. A store that has never appended an event
    /// has projections that have never advanced because there has been nothing to project, and a banner
    /// with <c>role="alert"</c> saying nothing appears to be running them - or, for an externally managed
    /// store, that the external system "has not processed anything yet" - was an alarm about a fresh
    /// install. The page has the progress rows and the high-water tile to say the rest.
    /// </para>
    /// </remarks>
    public bool NoDaemonAnywhere =>
        !Daemon.IsHostedHere
        && HighWaterMark > 0
        && Projections.Any(static x => x.IsAsync)
        && !Progress.Any(static x => x.HasProgressRow && x.Sequence > 0);

    /// <summary>
    /// The progression rows nothing this store registers advances (M4) - counted for everyone the scope admits, named only
    /// for a visitor the store policy allows for the database as a whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A projection removed from <c>StoreOptions</c>, renamed, or bumped to a version whose shard names differ, and a
    /// subscription that was removed, leave their rows in <c>mt_event_progression</c>. They are not noise: they are the
    /// reason a shard name in a log does not appear in the table above, and a projection registered again under the same
    /// name and version resumes from them.
    /// </para>
    /// <para>
    /// They replace 0.5's "Unregistered shards", which was every row no projection's <c>ShardNames()</c> listed - and so
    /// also every row of a subscription registered with <c>Events.Subscribe(...)</c> and, under
    /// <c>UseTenantPartitionedEvents</c>, every tenant's row of a registered shard. Those are registered, and are drawn
    /// under their projection or subscription (<c>ProgressionRowClassifier</c>). They are not in
    /// <see cref="Progress" />, so an orphan's lag - which only grows - is never the worst lag on the screen or the Overview.
    /// </para>
    /// </remarks>
    public OrphanedProgression Orphans { get; init; } = OrphanedProgression.None;
}

/// <summary>The orphaned progression rows of one database, as one visitor may see them.</summary>
/// <param name="Count">How many there are - shown to everyone the scope admits.</param>
/// <param name="Rows">The rows, oldest name first - empty when <paramref name="Withheld" /> is set.</param>
/// <param name="Withheld">Why the names are not shown to this visitor, or <see langword="null" /> when they are.</param>
internal sealed record OrphanedProgression(int Count, IReadOnlyList<OrphanedProgressionRow> Rows, string? Withheld = null)
{
    /// <summary>None at all.</summary>
    public static OrphanedProgression None { get; } = new(0, []);

    /// <summary>Whether this visitor is shown the rows' names.</summary>
    public bool NamesShown => Withheld is null;

    /// <summary>The statements that would remove the rows that may be removed - for the host's own migrations.</summary>
    public IReadOnlyList<string> RemovalStatements => [.. Rows.Select(static x => x.RemovalSql).OfType<string>()];

    /// <summary>Marten's own calls that would remove the same rows - for the host's own code.</summary>
    public IReadOnlyList<string> RemovalCalls => [.. Rows.Select(static x => x.RemovalCall).OfType<string>()];
}

/// <summary>One progression row nothing this store registers advances.</summary>
/// <param name="Name">The row's <c>name</c>.</param>
/// <param name="Sequence">Its <c>last_seq_id</c>: how far it had got when something last advanced it.</param>
/// <param name="LastUpdated">When it was last written (<c>last_updated</c>, server time), when the table has the column.</param>
/// <param name="Reason">Why nothing advances it.</param>
/// <param name="Explanation">The same, as a sentence for the page (<see cref="OrphanWording.Explain" />).</param>
/// <param name="TenantId">The tenant its name carries, or <see langword="null" />.</param>
/// <param name="ReadByDaemon">Whether the daemon may still read it (<see cref="ProgressionRowClass.ReadByDaemon" />).</param>
/// <param name="RemovalSql">
/// The statement that removes it, for the host's own migrations - <see langword="null" /> for a row the daemon may still
/// read, and for a name or schema no statement can print honestly (<c>MigrationSqlText.DeleteRowWhereEquals</c>).
/// </param>
/// <param name="RemovalCall">
/// Marten's own call that removes it, for the host's own code (<c>StoreText.OrphanRemovalCall</c>) - <see langword="null" />
/// where <paramref name="RemovalSql" /> is.
/// </param>
internal sealed record OrphanedProgressionRow(
    string Name,
    long Sequence,
    DateTimeOffset? LastUpdated,
    OrphanReason Reason,
    string Explanation,
    string? TenantId,
    bool ReadByDaemon,
    string? RemovalSql,
    string? RemovalCall = null);

/// <summary>
/// What the projections screen and D10 say about orphaned progression rows - pure text, so each sentence is a unit test.
/// </summary>
internal static class OrphanWording
{
    /// <summary>The section's heading.</summary>
    public const string Heading = "Orphaned progression rows";

    /// <summary>What introduces the SQL in the hand-over block.</summary>
    public const string SqlLead = "Or as SQL, in a migration:";

    /// <summary>Why the names are not shown to a visitor the store policy refuses the database as a whole.</summary>
    public const string NamesWithheld =
        "Their names are shown only to a visitor the store policy allows for this database as a whole, with no tenant "
        + "selected in the policy's resource: they are the database's, not one tenant's.";

    /// <summary>
    /// The heading the removal <em>statements</em> alone are drawn under - the health advisor's own
    /// (<c>HealthRemedy.MigrationHeading</c>). The store's call is not under it: it is for the host's own code.
    /// </summary>
    public const string SqlHeading = "For your own migrations - the studio never runs this";

    /// <summary>"1 row" or "3 rows".</summary>
    public static string Count(int count) =>
        count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " orphaned progression row" : " orphaned progression rows");

    /// <summary>Why nothing advances one row, in a sentence.</summary>
    /// <param name="text">The module's words for the shard names its store writes.</param>
    /// <param name="name">The row's name.</param>
    /// <param name="row">What the classifier said of it.</param>
    public static string Explain(StoreText text, string name, ProgressionRowClass row)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(row);

        string projection = row.Projection ?? ProjectionPart(name);

        return row.Reason switch
        {
            OrphanReason.NoSuchProjection =>
                "No projection or subscription named " + ProjectionPart(name) + " is registered: it was renamed or removed.",
            OrphanReason.OtherVersion when row.RowVersion < row.RegisteredVersion =>
                projection + " is registered at version " + Version(row.RegisteredVersion) + ", and this row is version "
                + Version(row.RowVersion) + "'s, which nothing advances any more."
                + (row.ReadByDaemon
                    ? " Version " + Version(row.RegisteredVersion) + " gates its side effects behind the prior version "
                      + "(GateSideEffectsBehindPriorVersion): the daemon reads this row each time that version starts, and "
                      + "suppresses side effects for events up to its position, so no removal call is shown for it."
                    : string.Empty),
            OrphanReason.OtherVersion =>
                projection + " is registered at version " + Version(row.RegisteredVersion) + ", and this row is version "
                + Version(row.RowVersion) + "'s - a later version this deployment does not run.",
            OrphanReason.ShardNotRegistered =>
                projection + " is registered, and no longer runs this shard.",
            OrphanReason.NotAsync =>
                projection + " is registered inline or live: the async daemon does not run it, so nothing advances this row.",
            OrphanReason.TenantRowWithoutPartitioning => text.TenantRowWithoutPartitioning(projection),
            _ => text.UnclaimedShardName,
        };
    }

    /// <summary>A name's first segment - the projection or subscription it was written by.</summary>
    private static string ProjectionPart(string name)
    {
        int separator = name.IndexOf(':', StringComparison.Ordinal);
        return separator > 0 ? name[..separator] : name;
    }

    private static string Version(uint? version) => (version ?? 1).ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The projection facts the Overview page's tiles need, without the whole table.
/// </summary>
/// <param name="ProjectionCount">How many projections are registered.</param>
/// <param name="AsyncProjectionCount">How many of them the daemon is responsible for.</param>
/// <param name="MaxLag">The worst lag of any shard.</param>
/// <param name="WorstShardName">The shard that lag belongs to, or <see langword="null" /> when nothing lags.</param>
/// <param name="PausedCount">How many shards are paused.</param>
/// <param name="FailedCount">How many shards reported a failure.</param>
/// <param name="Daemon">The daemon card's state, so the tile can say "not hosted in this process".</param>
/// <param name="Error">What went wrong reading this, or <see langword="null" />. "Cannot report" is a value.</param>
/// <param name="HighWaterMark">
/// The store's highest event sequence, which every lag on this record is measured against. Its own tile
/// on the Overview, because a high-water mark that is not moving is the first thing to look at when a
/// projection is not either.
/// </param>
/// <param name="Shards">
/// Every shard's progress, worst lag first - the same list and the same order the projections page draws,
/// so the Overview's health table is a prefix of that page rather than a second opinion about it.
/// </param>
internal sealed record ProjectionSummary(
    int ProjectionCount,
    int AsyncProjectionCount,
    long MaxLag,
    string? WorstShardName,
    int PausedCount,
    int FailedCount,
    DaemonStatus Daemon,
    string? Error,
    long HighWaterMark = 0,
    IReadOnlyList<ShardProgress>? Shards = null)
{
    /// <summary>
    /// The colour the Overview tile wears: the worst of the shards' own colours, which are judged against the thresholds that
    /// apply to each (<c>MartenOptions.ProjectionThresholds</c>, a row's columns, the studio's defaults) - or, where no
    /// shard list was read, the worst lag against the studio's defaults.
    /// </summary>
    public LagSeverity Severity => Shards is { Count: > 0 } shards
        ? shards.Max(static x => x.Severity)
        : ProjectionLagThresholds.Severity(MaxLag);

    /// <summary>
    /// The shard furthest behind that is past its own warning threshold, or <see langword="null" /> when none is (or no shard
    /// list was read).
    /// </summary>
    public ShardProgress? WorstOverThreshold => Shards?.FirstOrDefault(static x => x.Severity != LagSeverity.Ok);

    /// <summary>
    /// Whether a shard is behind by more than its threshold: against each shard's own thresholds where the list was read,
    /// the studio's default for the worst lag where it was not.
    /// </summary>
    public bool IsBehind => Shards is { Count: > 0 } ? WorstOverThreshold is not null : MaxLag > ProjectionLagThresholds.Amber;

    /// <summary>The shards, worst lag first, or an empty list when nothing could be read.</summary>
    public IReadOnlyList<ShardProgress> Progress => Shards ?? [];

    /// <summary>Whether anything about the projections is worth an amber dot in the navigation.</summary>
    /// <remarks>
    /// Three things, and each of them alone is enough: a shard lagging past the amber threshold, a shard
    /// that is paused, and a shard that reported a failure. Deliberately not "the daemon is not hosted
    /// here" - a host that runs its daemon in another process is a supported deployment and the studio
    /// must not decorate it as a fault.
    /// </remarks>
    public bool NeedsAttention =>
        IsBehind || PausedCount > 0 || FailedCount > 0;
}

/// <summary>
/// What replaying a projection touches, for the dead letters' rewind dialog.
/// </summary>
/// <param name="ProjectionName">The projection.</param>
/// <param name="EventsToReplay">
/// The events a replay from its start reaches: the high-water mark - every event up to it - below Marten 9.52, and from 9.52
/// the high-water mark less the projection's stored start floor, where one is stored (<see cref="RebuildFloor" />). A floor
/// configured in code is invisible to the studio and is not taken off.
/// </param>
/// <param name="ShardNames">The shards that would restart.</param>
/// <param name="TablesAffected">The tables the projection writes, by name.</param>
/// <param name="Lifecycle">The projection's lifecycle.</param>
internal sealed record RebuildScope(
    string ProjectionName,
    long EventsToReplay,
    IReadOnlyList<string> ShardNames,
    IReadOnlyList<string> TablesAffected,
    ProjectionLifecycle Lifecycle);

/// <summary>
/// The start floor a replay from a projection's start begins at, from Marten 9.52 (JasperFx.Events 2.93's
/// <c>DetermineRebuildFloorAsync</c>): the store-global floor stored for it, where one is stored. A floor the projection's code
/// configures (<c>SubscribeFromSequence</c>, <c>SubscribeFromTime</c>) is invisible to the studio, and a store that numbers its
/// events per tenant reads each tenant's own floor, which no one number stands for.
/// </summary>
/// <param name="Stored">
/// The store-global floor stored for the projection (<c>tenant_id</c> the empty string), or <see langword="null" /> when
/// none is stored, or the store numbers its events per tenant.
/// </param>
internal sealed record RebuildFloor(long? Stored)
{
    /// <summary>The floor read from the start-floor table's rows for one projection.</summary>
    /// <param name="rows">The rows for one projection, every tenant's, or <see langword="null" /> when the table does not exist.</param>
    /// <param name="tenantPartitionedEvents"><c>Events.UseTenantPartitionedEvents</c>, under which the store-global row is not read.</param>
    public static RebuildFloor From(IReadOnlyList<ProjectionFloorRow>? rows, bool tenantPartitionedEvents = false) =>
        new(rows is null || tenantPartitionedEvents ? null : rows.FirstOrDefault(static x => x.TenantId.Length == 0)?.Floor);

    /// <summary>The events a replay reaches below <paramref name="highWaterMark" />: all of them less the stored floor.</summary>
    /// <param name="highWaterMark">The database's high-water mark.</param>
    public long EventsToReplay(long highWaterMark) =>
        Stored is { } floor ? Math.Max(0, highWaterMark - floor) : highWaterMark;
}
