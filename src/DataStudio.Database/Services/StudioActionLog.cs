using DataStudio.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services.Settings;

namespace DataStudio.Database.Services;

/// <summary>
/// What a service calls when a visitor changes something: the process-wide Activity ring, and the
/// application's own logger.
/// </summary>
/// <remarks>
/// <para>
/// Scoped, because the two things the ring cannot know are a circuit's: who did it, and what the studio
/// was pointed at when they did. <see cref="StudioActionLogService" /> is a singleton shared by every
/// circuit in the process, so the services talk to this and it talks to both.
/// </para>
/// <para>
/// Written on failure as well as on success (AGENTS.md hard rule 5). An audit that only records what
/// worked cannot answer the question people actually ask after an incident, which is what someone tried.
/// </para>
/// </remarks>
internal sealed class StudioActionLog
{
    /// <summary>What an entry says about a scope no selector has settled yet.</summary>
    private const string Unknown = "(unknown)";

    /// <summary>What an entry says about a view that is not filtered to one tenant.</summary>
    private const string AllTenants = "(all)";

    /// <summary>What event 9203 says when no policy refused: the row asked for is not in the scope.</summary>
    private const string NoPolicy = "(none)";

    private readonly StudioActivity activity;
    private readonly ILogger<StudioActionLog> logger;
    private readonly AuthenticationStateProvider authenticationStateProvider;
    private readonly StudioState state;
    private readonly StudioDescriptor descriptor;
    private readonly IDatabaseSettings settings;
    private readonly DatabaseText text;

    /// <param name="activity">The ring's neutral way in and out.</param>
    /// <param name="logger">Where events 9200-9203 and 9232 go.</param>
    /// <param name="authenticationStateProvider">Who is asking.</param>
    /// <param name="state">The circuit's active scope.</param>
    /// <param name="descriptor">The studio's descriptor, whose key is the database module's: the kind its entries are recorded under.</param>
    /// <param name="settings">The registered module's settings: the words the events are logged in, and the names of the policies.</param>
    public StudioActionLog(
        StudioActivity activity,
        ILogger<StudioActionLog> logger,
        AuthenticationStateProvider authenticationStateProvider,
        StudioState state,
        StudioDescriptor descriptor,
        IDatabaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        this.activity = activity;
        this.logger = logger;
        this.authenticationStateProvider = authenticationStateProvider;
        this.state = state;
        this.descriptor = descriptor;
        this.settings = settings;
        text = settings.Text;
    }

    /// <summary>
    /// Records one mutating action against the scope the studio is currently about.
    /// </summary>
    /// <param name="action">What was done, named the way the page names it.</param>
    /// <param name="target">What it was done to.</param>
    /// <param name="outcome">
    /// How it ended: <see cref="StudioActionOutcome.Succeeded" />; <see cref="StudioActionOutcome.Failed" /> for an operation that ran, or was attempted, and failed
    /// (event 9201); <see cref="StudioActionOutcome.Refused" /> when the studio's own guard said no before it ran (event 9232).
    /// </param>
    /// <param name="message">The outcome, or the reason it failed or was refused.</param>
    /// <param name="capability">The capability it required, when it required one: the entry is filed, and gated, under it.</param>
    /// <param name="scope">The scope it was aimed at, when it was not the active one.</param>
    /// <param name="refusedBy">
    /// The capability a refusal names without the entry being filed under it: the Marten where-clause guard names <c>RunSql</c> for a clause that needs no capability. It is shown in the
    /// Capability column and named by 9232, and never read by a gate, so who may see the entry is judged as it always was (<see cref="StudioActionLogEntry.RefusedBy" />).
    /// </param>
    public void Record(
        string action,
        string target,
        StudioActionOutcome outcome,
        string? message = null,
        StudioCapability? capability = null,
        StudioScope? scope = null,
        StudioCapability? refusedBy = null) =>
        Write(action, target, outcome, message, message, capability, scope, refusedBy);

    /// <summary>
    /// Records an action that <paramref name="exception" /> ended, for a caller that catches whatever comes: <see cref="StudioActionOutcome.Refused" /> when it is the studio's own rule refusing the
    /// input (<see cref="IStudioRefusal" />), <see cref="StudioActionOutcome.Failed" /> otherwise.
    /// </summary>
    /// <remarks>
    /// The ring is on the Activity page, which every visitor who may see the entry reads, and an exception's words can hold a connection string: the entry says the type, with the
    /// database's code where there is one, and names event 9201, whose reason in the server log has the words (<see cref="StudioHostFailure.Thrown" />). The studio's own sentence is said in both.
    /// </remarks>
    /// <param name="action">What was tried, named the way the page names it.</param>
    /// <param name="target">What it was aimed at.</param>
    /// <param name="exception">What ended it.</param>
    /// <param name="capability">The capability it required.</param>
    /// <param name="scope">The scope it was aimed at, when it was not the active one.</param>
    /// <param name="before">What was done before it ended, in the studio's words, when there is something to say of it.</param>
    public void RecordFailure(
        string action,
        string target,
        Exception exception,
        StudioCapability? capability = null,
        StudioScope? scope = null,
        string? before = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string? own = StudioSentence.Is(exception) ? StudioLogValue.CapText(exception.Message) : null;
        string lead = before is null ? string.Empty : before + " ";

        Write(
            action,
            target,
            exception is IStudioRefusal ? StudioActionOutcome.Refused : StudioActionOutcome.Failed,
            lead + (own ?? StudioHostFailure.Thrown(exception, text, DatabaseLog.ActionFailedEvent)),
            lead + (own ?? exception.GetType().Name + ": " + exception.Message),
            capability,
            scope,
            refusedBy: null);
    }

    /// <summary>The one write: <paramref name="message" /> to the ring, <paramref name="logged" /> to the event. They differ only for a failure whose words the ring may not have.</summary>
    private void Write(
        string action,
        string target,
        StudioActionOutcome outcome,
        string? message,
        string? logged,
        StudioCapability? capability,
        StudioScope? scope,
        StudioCapability? refusedBy)
    {
        StudioScope? effective = scope ?? state.ActiveScope;
        string storeKey = effective?.StoreKey ?? Unknown;
        string databaseId = effective?.DatabaseId ?? Unknown;
        string? tenantId = effective?.TenantId;
        string user = UserName();

        activity.Record(
            new DatabaseAuditScope(storeKey, databaseId, tenantId).ToAuditScope(descriptor.Key, hasTenants: text.HasTenants),
            action,
            target,
            outcome,
            message,
            capability?.ToString(),
            refusedBy?.ToString());

        switch (outcome)
        {
            case StudioActionOutcome.Succeeded:
                logger.ActionPerformed(user, action, target, storeKey, databaseId, tenantId ?? AllTenants, logged ?? "done");
                break;
            case StudioActionOutcome.Refused:
                logger.ActionRefused(user, action, target, storeKey, databaseId, tenantId ?? AllTenants, (capability ?? refusedBy)?.ToString(), logged);
                break;
            default:
                logger.ActionFailed(user, action, target, storeKey, databaseId, tenantId ?? AllTenants, logged);
                break;
        }
    }

    /// <summary>
    /// Records a capability refusal as <see cref="StudioActionOutcome.Refused" />: the ring entry a person reads, which names the capability, event 9232, and event 9202 for whoever is
    /// watching the application's log - except for a capability the module does not offer, which has no option
    /// 9202 could name (the ring entry and 9232 say what was refused).
    /// </summary>
    public void RecordCapabilityDenied(StudioCapabilityDeniedException denial, string action, string target)
    {
        ArgumentNullException.ThrowIfNull(denial);

        Record(action, target, StudioActionOutcome.Refused, denial.Message, denial.Capability);

        if (denial.Reason != CapabilityDenialReason.NotOffered)
        {
            logger.CapabilityDenied(UserName(), denial.Capability.ToString(), denial.CapabilityOption);
        }
    }

    /// <summary>
    /// Records a scope refusal as <see cref="StudioActionOutcome.Refused" />: events 9232 and 9203, and a ring entry naming the scope that was refused.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scope is named here and nowhere the visitor can see it. A refusal has to be reconstructible by
    /// whoever administers the process, and it must not tell the person who was refused which stores,
    /// databases and tenants exist.
    /// </para>
    /// <para>
    /// <paramref name="capability" /> is the capability the refused read needed - the one the write policy
    /// refused, or, for a database-browser read the store policy refused first, <c>BrowseDatabase</c>: it puts
    /// the entry under the same rule as a read of that capability on the Activity screen
    /// (<see cref="DatabaseAuditGate" />), so the name somebody was refused is shown only to a visitor who may
    /// make that read.
    /// </para>
    /// <para>
    /// <paramref name="refusedBy" /> is what the refusal itself says (<see cref="StudioNotAuthorizedException.RefusedBy" />, <see cref="StudioAuthorization.RefusedByAsync" />), and event 9203
    /// names that policy as the host configured it. A caller never names one: whoever reads the log goes to the setting it names.
    /// </para>
    /// </remarks>
    public void RecordScopeDenied(
        StudioScope scope,
        StudioPolicyKind? refusedBy,
        string action,
        string target,
        StudioCapability? capability = null)
    {
        ArgumentNullException.ThrowIfNull(scope);

        string policy = (refusedBy is { } kind ? StudioAuthorization.PolicyOf(settings, kind) : null) ?? NoPolicy;

        Record(action, target, StudioActionOutcome.Refused, text.ScopeDeniedEntry, capability, scope);
        logger.ScopeAuthorizationDenied(UserName(), scope.StoreKey, scope.DatabaseId, scope.TenantId ?? AllTenants, policy);
    }

    /// <summary>
    /// Records <paramref name="refusal" /> as it is: the scope it refused and the policy that did (<see cref="RecordScopeDenied(StudioScope, StudioPolicyKind?, string, string, StudioCapability?)" />).
    /// </summary>
    /// <remarks>
    /// The scope is the refusal's, never the one that was asked for: the resolver asks again by the registered names, and a refusal of those recorded under the visitor's spelling names a scope the policy
    /// allows. The Activity screen judges the entry by that scope too.
    /// </remarks>
    public void RecordScopeDenied(StudioNotAuthorizedException refusal, string action, string target, StudioCapability? capability = null)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        RecordScopeDenied(refusal.Scope, refusal.RefusedBy, action, target, capability);
    }

    /// <inheritdoc cref="StudioActionLogService.GetLatest" />
    public IReadOnlyList<StudioActionLogEntry> GetLatest(int maxCount = StudioActionLogService.MaxEntries) =>
        activity.GetLatest(maxCount);

    /// <summary>
    /// Who the circuit belongs to, or a placeholder when nothing has said.
    /// </summary>
    /// <remarks>
    /// Read from the already-completed task rather than awaited: every caller is a synchronous step of a
    /// service method, a circuit's authentication state is settled long before a visitor can click
    /// anything, and blocking on a task here is the one way this could go wrong. An application that
    /// authenticates nobody records the action under <c>anonymous</c>, which is the truth about it.
    /// </remarks>
    private string UserName() => StudioVisitor.NameOf(authenticationStateProvider);
}
