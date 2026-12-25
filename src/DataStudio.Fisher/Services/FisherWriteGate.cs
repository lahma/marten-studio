using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Services;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The front door of every gated write of the Fisher module (hard rule 5): the capability, then the store policy and the write policy, then the scope resolved with the capability named, and
/// the audit entry a write leaves whether it succeeded or not.
/// </summary>
/// <remarks>
/// <para>
/// <b>The order</b>, kept in one place for every write: the capability is required
/// process-wide and a refusal is audited; the visitor is asked against the store policy and then the write policy, one at a time so that the refusal and event 9203 name the policy that said no;
/// and only then is the scope resolved. A question about a whole file (the Tenants overview's volumes) passes <c>wholeDatabase</c> so that the question is asked with no tenant,
/// whichever tenant the visitor selected.
/// </para>
/// <para>
/// <b>Rule W-T: the file Fisher will pick.</b> Fisher's own diagnostic writer picks the file from the tenant id it is given: none selects the default tenant's, and a tenant's own file is
/// reached only with that tenant. A write service calls <c>WhichFile</c> on what the gate returned and refuses on a sentence, so a scope on a tenant's own file with no tenant selected
/// is refused and never written to another file.
/// </para>
/// </remarks>
internal sealed class FisherWriteGate
{
    private readonly IDatabaseSettings settings;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioAuthorization authorization;
    private readonly StudioActionLog audit;
    private readonly FisherScope scope;

    /// <param name="settings">The module's settings, for the policies' names in a refusal.</param>
    /// <param name="capabilities">The capability switches.</param>
    /// <param name="authorization">The policies.</param>
    /// <param name="audit">The audit ring and log.</param>
    /// <param name="scope">The typed resolver.</param>
    public FisherWriteGate(IDatabaseSettings settings, StudioCapabilityGuard capabilities, StudioAuthorization authorization, StudioActionLog audit, FisherScope scope)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(scope);

        this.settings = settings;
        this.capabilities = capabilities;
        this.authorization = authorization;
        this.audit = audit;
        this.scope = scope;
    }

    /// <summary>
    /// Requires <paramref name="capability" />, asks both policies and resolves the scope with the capability named. <b>Every refusal is audited here, against the scope that was refused, and then
    /// thrown</b>: the capability's, each policy's, and what the resolution cannot find (<see cref="KeyNotFoundException" />, <see cref="StudioStoreUnavailableException" />: a file that is not
    /// there, a database or store that is not known, a store that will not build). <b>A caller must not audit any of these again</b> - one refusal is one ring entry - and audits only what happens
    /// after the gate returned.
    /// </summary>
    /// <param name="capability">The capability the write needs.</param>
    /// <param name="requested">What the visitor selected.</param>
    /// <param name="action">The action's name, as the ring and the log say it.</param>
    /// <param name="target">What it is aimed at, already escaped and bounded by the caller.</param>
    /// <param name="wholeDatabase">Whether the write changes the file for every tenant that lives in it, so that the policies are asked with no tenant.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    /// <exception cref="StudioCapabilityDeniedException">The capability is off.</exception>
    /// <exception cref="StudioNotAuthorizedException">A policy refused.</exception>
    /// <exception cref="KeyNotFoundException">The file does not exist, the database or the tenant is not known, or the store is not registered: audited, then thrown with the studio's own sentence.</exception>
    /// <exception cref="StudioStoreUnavailableException">The store could not be built: audited, then thrown.</exception>
    public async ValueTask<FisherResolvedScope> AuthorizeAsync(
        StudioCapability capability,
        StudioScope requested,
        string action,
        string target,
        bool wholeDatabase = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentException.ThrowIfNullOrEmpty(action);
        ArgumentNullException.ThrowIfNull(target);

        // 1. The capability, process-wide. Hiding the button is a convenience; this is the refusal.
        try
        {
            capabilities.Require(capability);
        }
        catch (StudioCapabilityDeniedException denied)
        {
            audit.RecordCapabilityDenied(denied, action, target);
            throw;
        }

        // 2. The visitor: the store policy first, then the write policy with the capability on the resource, so that each refusal names the policy that said no.
        StudioScope effective = wholeDatabase ? requested with { TenantId = null } : requested;

        if (!await authorization.IsAuthorizedAsync(effective, capability: null, cancellationToken).ConfigureAwait(false))
        {
            audit.RecordScopeDenied(effective, DatabaseAccess.StorePolicyName(settings), action, target, capability);
            throw new StudioNotAuthorizedException(effective);
        }

        try
        {
            return await scope.ResolveAsync(effective, capability, cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException)
        {
            audit.RecordScopeDenied(effective, DatabaseAccess.WritePolicyName(settings), action, target, capability);
            throw;
        }
        catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            // Nothing was changed, and the entry says so in the studio's own sentence (FisherScope's and the resolver's): a KeyNotFoundException of the host's own is said by its type.
            audit.RecordFailure(action, target, exception, capability, effective);
            throw;
        }
    }

    /// <summary>One audit entry for a write, on success and on failure alike.</summary>
    /// <param name="action">The action's name.</param>
    /// <param name="target">What it was aimed at, escaped and bounded.</param>
    /// <param name="outcome">How it ended: it worked, it ran and failed, or the studio's own guard refused it before anything was written.</param>
    /// <param name="message">The outcome, or the reason it failed or was refused: the studio's own sentence, never an exception's words.</param>
    /// <param name="capability">The capability the write needed.</param>
    /// <param name="scoped">The scope it was aimed at.</param>
    public void Record(string action, string target, StudioActionOutcome outcome, string message, StudioCapability capability, StudioScope scoped) =>
        audit.Record(action, target, outcome, message, capability, scoped);

    /// <summary>The audit entry for a write that an exception ended: its type in the ring, its words in event 9201 only (<see cref="StudioActionLog.RecordFailure" />).</summary>
    /// <param name="action">The action's name.</param>
    /// <param name="target">What it was aimed at, escaped and bounded.</param>
    /// <param name="exception">What ended it.</param>
    /// <param name="capability">The capability the write needed.</param>
    /// <param name="scoped">The scope it was aimed at.</param>
    /// <param name="before">What was done before it ended, or <see langword="null" />.</param>
    public void RecordFailure(string action, string target, Exception exception, StudioCapability capability, StudioScope scoped, string? before = null) =>
        audit.RecordFailure(action, target, exception, capability, scoped, before);

    /// <summary>
    /// Rule W-T: whether the file Fisher's diagnostic writer will pick for <paramref name="resolved" />'s tenant is the file the scope resolved to.
    /// </summary>
    /// <param name="resolved">What the gate resolved.</param>
    /// <returns><see langword="null" /> when the file is the one Fisher will write, otherwise the studio's sentence for the refusal; the caller refuses before it calls Fisher.</returns>
    public static string? WhichFile(FisherResolvedScope resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        return WhichFile(FisherTenancyReader.KindOf(resolved.Store), resolved.File, resolved.Files, resolved.TenantId, resolved.StoreKey);
    }

    /// <summary>The rule W-T over its facts, which a test supplies: the tenancy's kind, the file, the tenant selected and the store's key.</summary>
    /// <param name="kind">How the store spreads its data over files.</param>
    /// <param name="file">The file the scope resolved to.</param>
    /// <param name="files">Every file of the store's listing, <paramref name="file" /> among them.</param>
    /// <param name="tenantId">The tenant the visitor selected, or <see langword="null" />.</param>
    /// <param name="storeKey">The store's key.</param>
    internal static string? WhichFile(FisherTenancyKind kind, FisherFile file, IReadOnlyList<FisherFile> files, string? tenantId, string storeKey)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(files);

        switch (kind)
        {
            case FisherTenancyKind.Single:
                // One file, whatever the tenant: a tenant is a value in the rows, and Fisher writes this file for every one of them.
                return null;

            case FisherTenancyKind.Separate or FisherTenancyKind.Dynamic:
                // No tenant selected is the default tenant's file; a tenant is its own file's (or a shared one's). The file must list the tenant Fisher will be given.
                string effective = tenantId ?? JasperFx.StorageConstants.DefaultTenantId;

                // Fisher resolves a tenant without regard to case, so two files that hold tenants differing only in case are one tenant to it, and it answers from whichever it resolved first:
                // which file a write would reach cannot be told, and nothing is written (REVIEW-4F F5).
                if (files.Count(x => x.TenantIds.Contains(effective, StringComparer.OrdinalIgnoreCase)) > 1)
                {
                    return FisherWords.WriteTenantIsAmbiguous(StudioLogValue.Cap(effective), storeKey);
                }

                return file.TenantIds.Contains(effective, StringComparer.Ordinal)
                    ? null
                    : tenantId is null
                        ? FisherWords.WriteNeedsTheTenantOfThisFile(StudioLogValue.Cap(file.Identity), file.FileName, storeKey)
                        : FisherWords.WriteTenantIsNotInThisFile(StudioLogValue.Cap(tenantId), file.FileName, storeKey);

            default:
                // A tenancy of the application's own: which file a write reaches is its decision, and the studio cannot tell.
                return FisherWords.WriteTenancyIsNotKnown(storeKey);
        }
    }
}
