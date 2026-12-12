using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Services.Health;

/// <summary>Why a visitor was given no report.</summary>
internal enum HealthRefusal
{
    /// <summary>Nothing refused.</summary>
    None,

    /// <summary>The store policy refused the scope.</summary>
    StorePolicy,

    /// <summary>The store, or the database, could not be reached or does not exist.</summary>
    Unavailable,
}

/// <summary>Whether a report includes a costlier kind of sweep.</summary>
internal enum HealthDeeperChecks
{
    /// <summary>Only if one ran recently and is still cached - never start one.</summary>
    IfCached,

    /// <summary>
    /// Run one now (or take the one already running): what "Run deeper checks" asks for. Honoured only for a visitor
    /// through the tier's gate; anyone else is answered as <see cref="IfCached" />.
    /// </summary>
    Run,
}

/// <summary>What a page asks for.</summary>
/// <param name="Deeper">Whether to run the tier-2 checks, or only show a recent run.</param>
/// <param name="Statements">Whether to run the tier-3 checks, or only show a recent run - for a visitor through the activity gate.</param>
internal sealed record HealthReportRequest(
    HealthDeeperChecks Deeper = HealthDeeperChecks.IfCached,
    HealthDeeperChecks Statements = HealthDeeperChecks.IfCached)
{
    /// <summary>The regular sweep, with whatever deeper results are still cached.</summary>
    public static HealthReportRequest Regular { get; } = new();
}

/// <summary>One finding as a visitor is shown it.</summary>
/// <param name="Finding">The finding, as the shared sweep recorded it.</param>
/// <param name="Evidence">Its evidence, with every value this visitor may not see withheld.</param>
/// <param name="MuteKey">What "mute in this browser" stores: the store, the database and the finding's key.</param>
/// <param name="DocsUrl">The check's docs anchor.</param>
/// <param name="RemedyAvailable">
/// Whether this host can use the remedy as written - <see langword="false" /> when it needs a feature this
/// host's Marten does not have.
/// </param>
/// <param name="HostRuns">What this host runs, for a remedy it cannot use yet ("Marten 9.39.0").</param>
internal sealed record HealthReportFinding(
    HealthFinding Finding,
    IReadOnlyList<HealthEvidence> Evidence,
    string MuteKey,
    string DocsUrl,
    bool RemedyAvailable,
    string? HostRuns)
{
    /// <summary>The finding's code.</summary>
    public string Code => Finding.Code;

    /// <summary>How much it matters.</summary>
    public HealthSeverity Severity => Finding.Severity;

    /// <summary>
    /// Whether the host accepted this finding's check (issue #35): drawn muted as accepted, and in no count or state.
    /// Independent of a browser's mute, and the stronger of the two for counting.
    /// </summary>
    public bool Accepted => Finding.Accepted;

    /// <summary>The host's reason, shown only where this finding is.</summary>
    public string? AcceptedReason => Finding.AcceptedReason;

    /// <summary>
    /// Whether this finding counts toward the Warning and Critical totals, the worst state, the badge, the banners and the
    /// toast: not when the host accepted its check, and not when this browser muted it.
    /// </summary>
    /// <param name="isMuted">Whether this browser muted the finding's key.</param>
    public bool Counts(Func<string, bool> isMuted)
    {
        ArgumentNullException.ThrowIfNull(isMuted);
        return !Accepted && !isMuted(MuteKey);
    }

    /// <summary>
    /// The page anchor of the finding's card, unique within a report: the report suffixes one whose key reads
    /// like another's, because an element id is one per page.
    /// </summary>
    public string Anchor { get; init; } = AnchorFor(Finding);

    /// <summary>The element id of a finding's card on the Health page.</summary>
    /// <param name="finding">The finding.</param>
    internal static string AnchorFor(HealthFinding finding) => "finding-" + HealthCheckInfo.Anchor(finding.Key.Replace('|', '-'));
}

/// <summary>One check's status row: whether it ran, and what it found or why not.</summary>
/// <param name="Code">The code.</param>
/// <param name="Title">What it looks for.</param>
/// <param name="Area">Its area.</param>
/// <param name="Tier">Its cost tier.</param>
/// <param name="Outcome">How its last run ended.</param>
/// <param name="FindingCount">How many findings this visitor is shown.</param>
/// <param name="Note">What its evaluator said beside "no finding", or why it did not apply.</param>
/// <param name="Problem">
/// Why it did not check, in the studio's words - then, each under its own label, Postgres' own words once every
/// withheld schema's name is masked out of them for this visitor (D27), and a connection error's words for a
/// visitor through the database-wide gate. No other exception's message is shown.
/// </param>
/// <param name="SqlState">The SQLSTATE, when Postgres said something.</param>
/// <param name="DocsUrl">The check's docs anchor.</param>
/// <param name="Statements">What it ran, for "Show SQL".</param>
/// <param name="FindingsWithheld">
/// Whether <paramref name="FindingCount" /> leaves findings out, so the row must not read "nothing found": always
/// for a check whose gate this visitor is short of - whether or not it found anything, which the row does not say -
/// and, for one they pass, when some of its findings were withheld one by one (a finding about a tenant needs the
/// activity gate and that tenant's store policy).
/// </param>
internal sealed record HealthCheckStatus(
    string Code,
    string Title,
    HealthArea Area,
    HealthCostTier Tier,
    HealthCheckOutcome Outcome,
    int FindingCount,
    string? Note,
    string? Problem,
    string? SqlState,
    string DocsUrl,
    IReadOnlyList<HealthStatement> Statements,
    bool FindingsWithheld = false)
{
    /// <summary>
    /// What it would take to see this check's row, when the visitor is short of the check's own gate - "needs
    /// <c>ViewDatabaseActivity</c>" - or <see langword="null" /> for a row they pass. Kept apart from
    /// <see cref="FindingsWithheld" />, which is also set for a row they pass when findings about tenants were withheld one by
    /// one: the studio's snapshot download says "withheld" for the first and counts the second (W5-API).
    /// </summary>
    public string? BelowGate { get; init; }

    /// <summary>
    /// How many of the findings this visitor is shown the host accepted (<see cref="HealthCheckStatus.FindingCount" /> leaves
    /// them out, as every count does). Zero for a row the visitor is short of the gate of.
    /// </summary>
    public int AcceptedCount { get; init; }

    /// <summary>The host's reason for accepting the check, when <see cref="AcceptedCount" /> is above zero; else <see langword="null" />.</summary>
    public string? AcceptedReason { get; init; }

    /// <summary>
    /// For an <see cref="HealthCheckOutcome.Unavailable" /> row, which kind of expected state it is (<see cref="HealthCheckProblem.UnavailableReason" />),
    /// so the Health page can tell "the host chose this" from "it ran out of time" without parsing a sentence. <see langword="null" /> for any other
    /// outcome, and for a row the visitor is short of the gate of: what such a check did is not theirs to be told.
    /// </summary>
    public HealthUnavailableReason? UnavailableReason { get; init; }
}

/// <summary>
/// Which server answered the regular sweep, and the compute capacity the host's source reported for it (issue #8 A1, A8) - one
/// line on the Health page, both Overviews and the Server page, for a visitor through the database-wide gate.
/// </summary>
/// <param name="AnsweredBy">
/// "instance studio-test-instance-2 (a reader), Aurora 16.4.1" (<see cref="PostgresServerFacts.AnsweredBy" />), or
/// <see langword="null" /> on a platform that names no instance.
/// </param>
/// <param name="StartedAt">When that server started, or <see langword="null" /> when it was not read.</param>
/// <param name="Capacity">"4.5 ACU (min 0.5, max 16), measured 2026-11-04 12:01:00 UTC", or <see langword="null" /> without a reading.</param>
/// <param name="CapacityUnknown">Why a registered source gave none this interval, or <see langword="null" />.</param>
internal sealed record HealthServerLine(string? AnsweredBy, DateTimeOffset? StartedAt, string? Capacity, string? CapacityUnknown)
{
    /// <summary>The capacity <see cref="Capacity" /> words, as the host's source reported it, for the studio's snapshot download.</summary>
    public PostgresComputeCapacity? Compute { get; init; }

    /// <summary>
    /// What the regular sweep read of the server and its capacity (its shared reads), or <see langword="null" /> when it read
    /// nothing worth a line: no instance to name, and no capacity source registered.
    /// </summary>
    public static HealthServerLine? Of(HealthSweep sweep)
    {
        ArgumentNullException.ThrowIfNull(sweep);

        sweep.TryShared(HealthServerQueries.PlatformKey, out PostgresServerFacts? server);
        sweep.TryShared(Aurora.CapacityReading.Key, out Aurora.CapacityReading? capacity);

        string? answeredBy = server?.AnsweredBy;
        string? reading = capacity?.Text;
        string? unknown = capacity is { SourceRegistered: true, Capacity: null } ? "capacity unknown this interval: " + capacity.Unknown : null;

        return answeredBy is null && reading is null && unknown is null
            ? null
            : new HealthServerLine(answeredBy, answeredBy is null ? null : server?.StartedAt, reading, unknown) { Compute = capacity?.Capacity };
    }
}

/// <summary>Everything the Health page draws for one visitor and one database.</summary>
internal sealed record HealthReport
{
    /// <summary>
    /// Which server answered and its capacity, for a visitor through the database-wide gate - an instance id is the cluster's
    /// own name for one of its instances, database-wide information (D29) - or <see langword="null" />.
    /// </summary>
    public HealthServerLine? Server { get; init; }

    /// <summary>
    /// "The statistics look reset since the last check: another instance answered; its counters started at ...": said once,
    /// in the sweep that first sees a reset, so a failover reads as such and not as a quiet database - for a visitor through
    /// the database-wide gate, the window's own. <see langword="null" /> otherwise.
    /// </summary>
    public string? StatisticsReset { get; init; }

    /// <summary>Why there is no report, or <see cref="HealthRefusal.None" />.</summary>
    public HealthRefusal Refusal { get; init; }

    /// <summary>The sentence for a refusal.</summary>
    public string? Reason { get; init; }

    /// <summary>The store's key.</summary>
    public string StoreKey { get; init; } = string.Empty;

    /// <summary>The database's identity.</summary>
    public string DatabaseId { get; init; } = string.Empty;

    /// <summary>When the regular sweep read its facts.</summary>
    public DateTimeOffset? MeasuredAt { get; init; }

    /// <summary>How long the regular sweep took.</summary>
    public TimeSpan? SweepDuration { get; init; }

    /// <summary>When the deeper checks last ran, if their results are still cached.</summary>
    public DateTimeOffset? DeeperMeasuredAt { get; init; }

    /// <summary>When the statement checks last ran, if their results are still cached and this visitor may see them.</summary>
    public DateTimeOffset? StatementsMeasuredAt { get; init; }

    /// <summary>Every finding this visitor may see, worst first. Muting is the page's, per browser.</summary>
    public IReadOnlyList<HealthReportFinding> Findings { get; init; } = [];

    /// <summary>How many findings exist that this visitor is not shown.</summary>
    public int WithheldCount { get; init; }

    /// <summary>What it would take to see them, naming the setting or the policy.</summary>
    public string? WithheldReason { get; init; }

    /// <summary>Every check considered, by area and code.</summary>
    public IReadOnlyList<HealthCheckStatus> Checks { get; init; } = [];

    /// <summary>"Watching for 4 min (5 samples)".</summary>
    public string? History { get; init; }

    /// <summary>
    /// What the studio itself spent in this database in the last five minutes, or <see langword="null" /> for a
    /// visitor short of the database-wide gate - it is a number about the database as a whole.
    /// </summary>
    public StudioCost? Cost { get; init; }

    /// <summary>
    /// Issue #44: the studio's share of this database's pool - how many of its connections the studio may hold at a time
    /// (<c>MaxStudioConnections</c>, never above the data source's <c>Maximum Pool Size</c>, issue #49) and how many it holds now - or <see langword="null" /> when the source exposes no pool, or
    /// under the same gate as <see cref="Cost" />.
    /// </summary>
    public StudioConnectionShare? StudioConnections { get; init; }

    /// <summary>Why <see cref="Cost" /> is not shown, when it is not.</summary>
    public string? CostWithheld { get; init; }

    /// <summary>Whether any tier-2 check exists in this version of the studio.</summary>
    public bool DeeperChecksExist { get; init; }

    /// <summary>
    /// Whether this visitor may start the tier-2 checks. They read a bounded slice of the data in every table they
    /// check, which is a database-wide act, so it takes the store policy for the database as a whole
    /// (<see cref="HealthGate.Database" />) - decided in the service, whatever the page's button says.
    /// </summary>
    public bool DeeperChecksAllowed { get; init; }

    /// <summary>
    /// What starting the tier-2 checks would take, naming the policy, when they exist and this visitor may not.
    /// </summary>
    public string? DeeperChecksRefused { get; init; }

    /// <summary>Whether any tier-3 check exists in this version of the studio.</summary>
    public bool StatementChecksExist { get; init; }

    /// <summary>Whether this visitor may run the statement checks (the activity gate).</summary>
    public bool StatementChecksAllowed { get; init; }

    /// <summary>
    /// What running the statement checks would take, naming the setting or the policy, when they exist and this
    /// visitor may not - the service's refusal, said on the page so a disabled button is not a mystery.
    /// </summary>
    public string? StatementChecksRefused { get; init; }

    /// <summary>The worst severity among the findings the host has not accepted, or <see langword="null" /> for none.</summary>
    public HealthSeverity? Worst => Findings.Where(static x => !x.Accepted).Select(static x => (HealthSeverity?) x.Severity).Min();

    /// <summary>A report that says why there is none.</summary>
    public static HealthReport Refused(HealthRefusal refusal, string reason) => new() { Refusal = refusal, Reason = reason };
}

/// <summary>One Critical finding, as the sidebar and the toast know it.</summary>
/// <param name="MuteKey">The finding's mute key, which also identifies it across sweeps.</param>
/// <param name="Title">Its title.</param>
internal sealed record HealthGlanceItem(string MuteKey, string Title);

/// <summary>
/// What the navigation badge knows about a database's health: counts from the last sweep, for this visitor,
/// unmuted - read without starting a sweep.
/// </summary>
/// <param name="MeasuredAt">When the sweep behind it read its facts.</param>
/// <param name="Critical">How many Critical findings.</param>
/// <param name="Warning">How many Warnings.</param>
/// <param name="Criticals">The Critical findings, for the toast.</param>
/// <param name="Withheld">
/// How many of the last regular sweep's findings, of any severity, this visitor is not shown - the Health page's notice
/// counts a recent deeper run's as well, so it can say more. Said beside the counts, never folded into them: a badge that
/// coloured itself by findings the visitor may not see would tell them what the gate withholds.
/// </param>
internal sealed record HealthGlance(
    DateTimeOffset MeasuredAt,
    int Critical,
    int Warning,
    IReadOnlyList<HealthGlanceItem> Criticals,
    int Withheld = 0)
{
    /// <summary>The worst severity worth a badge, or <see langword="null" /> when there is nothing to draw.</summary>
    public HealthSeverity? Worst => Critical > 0 ? HealthSeverity.Critical : Warning > 0 ? HealthSeverity.Warning : null;

    /// <summary>
    /// The scope this glance was read for, exactly as the reader asked for it - so a glance that is handed on after the
    /// visitor has moved to another scope can be told apart from one about the scope they are on
    /// (<c>HealthAlerts.ObserveAsync</c>). <see langword="null" /> for a glance nobody stamped, which is
    /// observed as nothing.
    /// </summary>
    public StudioScope? Scope { get; init; }

    /// <summary>
    /// How many Info findings this visitor is shown and has not muted (1.2): the Stores page's chip says "N suggestions" with it.
    /// Never drawn on the sidebar's badge, which is for Critical and Warning alone.
    /// </summary>
    public int Suggestions { get; init; }

    /// <summary>
    /// How many checks of the last regular sweep failed for a reason nobody chose (1.2), (a check's outcome is shown at every gate). The
    /// Stores chip and the Overview's tile say "N checks could not run" with it, and are never green while it is above zero.
    /// </summary>
    public int FailedChecks { get; init; }
}

/// <summary>
/// Issue #44, #49: the studio's share of one pool, as the Health page says it.
/// </summary>
/// <param name="Max">The cap in force: <c>MaxStudioConnections</c>, never above the data source's <c>Maximum Pool Size</c>.</param>
/// <param name="InUse">How many connections of the pool the studio holds now.</param>
/// <param name="Configured">What <c>MaxStudioConnections</c> was set to.</param>
/// <param name="PoolSize">The data source's <c>Maximum Pool Size</c> when it held the cap below <paramref name="Configured" />, else <see langword="null" />.</param>
internal sealed record StudioConnectionShare(int Max, int InUse, int Configured, int? PoolSize);
