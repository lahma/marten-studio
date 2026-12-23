using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Postgres.Services.Health;

/// <summary>
/// What a finding offers to read beyond what its sweep already did, on demand, for the visitor who presses it (1.2).
/// </summary>
/// <remarks>
/// <para>
/// <b>An action is one visitor's, never the sweep's.</b> The sweep is visitor-less and shared; an action runs under
/// <em>this</em> visitor's gates, once per press, and its result is drawn for them and dropped. It is keyed by the check's
/// code and offered beside a finding, never carried on it: nothing about an action can be cached in a sweep, mapped into
/// the diagnostics API or exported - the types live in this assembly, which the engine cannot reference (D31).
/// </para>
/// <para>
/// <b>An action never writes.</b> Anything that changes state belongs to its own screen and capability, not to the Health
/// page. An action runs its statements only inside <see cref="ReadOnlySqlSession" />, under the studio's
/// <c>QueryTimeout</c> as <c>statement_timeout</c>, as the console's role.
/// </para>
/// </remarks>
internal interface IHealthFindingAction
{
    /// <summary>A stable, ordinal name - <c>e06.longest-streams</c>. Never in an address, never persisted.</summary>
    string Id { get; }

    /// <summary>The check it belongs to - <c>E06</c>.</summary>
    string Code { get; }

    /// <summary>The button, verb first - "Find the 20 longest streams".</summary>
    string Label { get; }

    /// <summary>What it reads, what it costs and that it is audited, in one or two sentences.</summary>
    string Description { get; }

    /// <summary>What the Activity ring calls a press - "Find the longest streams".</summary>
    string AuditAction { get; }

    /// <summary>What a press reads, never a value - "the event store's streams (mt_streams)".</summary>
    string AuditTarget { get; }

    /// <summary>The least gate a press runs under; the finding's own is asked as well, and the stricter wins.</summary>
    HealthGate Gate { get; }

    /// <summary>
    /// The capability a press requires, or <see langword="null" /> for none. A capability is declared by an action that reads what a
    /// capability guards: other sessions or statements, rows of a non-Marten table, visitor-shaped SQL. Its write policy is
    /// asked after the capability, as every capability's is (hard rule 5).
    /// </summary>
    StudioCapability? Capability { get; }

    /// <summary>Whether this finding offers the action. Pure: no I/O, no policy.</summary>
    /// <param name="finding">The finding.</param>
    bool AppliesTo(HealthFinding finding);

    /// <summary>
    /// Runs the action, after every gate the runner asks has passed. An expected state is an outcome, never an exception; an
    /// unexpected exception is the runner's to log and answer.
    /// </summary>
    /// <param name="context">What the runner resolved and asked.</param>
    /// <param name="cancellationToken">Cancelled when the page is left.</param>
    Task<HealthActionResult> RunAsync(HealthActionContext context, CancellationToken cancellationToken);
}

/// <summary>What the runner hands an action: the scope as selected, the gates it may still ask, and its cost bounds.</summary>
/// <param name="Resolved">
/// The resolver's own record for the scope as the visitor selected it (a studio's checks read its subtype - the Marten module's
/// <c>ResolvedScope</c>), tenant and all.
/// </param>
/// <param name="Whole">The database as a whole: the registered key, the database's identity and no tenant (D29).</param>
/// <param name="Finding">The finding as this visitor's report shows it.</param>
/// <param name="Gate">This visitor's gates, asked lazily; the same implementation the report asked.</param>
/// <param name="Session">The read-only session's options: <c>QueryTimeout</c> as the statement timeout and the console's role.</param>
/// <param name="CommandTimeoutSeconds">The command timeout to set: the statement timeout, rounded up, and five seconds.</param>
internal sealed record HealthActionContext(
    ResolvedSource Resolved,
    StudioScope Whole,
    HealthReportFinding Finding,
    HealthVisitorGate Gate,
    ReadOnlySqlOptions Session,
    int CommandTimeoutSeconds);
