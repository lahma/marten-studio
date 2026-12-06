using DataStudio.Database.Services;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// What a call that changes a whole file reaches, and the questions it must be allowed before it is made: the file as a whole for a call that rewrites its progression, every file of the store for a
/// pause that stops every daemon the coordinator holds.
/// </summary>
/// <remarks>
/// <para>
/// A rebuild, a high-water advance, a correction and an agent's controls change the file's bookkeeping for every tenant that lives in it, whichever tenant the visitor selected. The
/// scope resolver authorized <c>(store, file, tenant)</c> and no more, so a tenant-scoped visitor is asked once more about <c>(store, file, no tenant)</c> unless the file is exclusively that
/// tenant's (a store with a file per tenant, this tenant the only one in the file, and the file's tenant list known to be whole: a registry read in part, or a listing that is not complete, may leave out a tenant that
/// shares the file, so it never says "exclusively"). The removal of an orphaned row never skips the question: it is always asked of the whole file. A policy that answers neither question (none configured)
/// asks nothing more.
/// </para>
/// <para>
/// A pause or a resume stops or starts the daemons of <em>every</em> file the coordinator holds, so every file of the store is asked about, with no tenant, and the first refusal is a scope denial.
/// </para>
/// </remarks>
internal sealed class FisherReach
{
    private readonly StudioAuthorization authorization;
    private readonly FisherTenancyReader reader;

    /// <param name="authorization">The policies.</param>
    /// <param name="reader">Lists a store's files without registering or migrating anything.</param>
    public FisherReach(StudioAuthorization authorization, FisherTenancyReader reader)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(reader);

        this.authorization = authorization;
        this.reader = reader;
    }

    /// <summary>Whether any policy answers for <paramref name="capability" />: with none configured nothing is asked beyond the scope the resolver already admitted.</summary>
    /// <param name="capability">The capability the call needs.</param>
    public bool AnyPolicyAnswersFor(StudioCapability capability) =>
        !string.IsNullOrWhiteSpace(authorization.PolicyFor(null)) || !string.IsNullOrWhiteSpace(authorization.PolicyFor(capability.ToString()));

    /// <summary>Requires the policies' yes for one database and tenant.</summary>
    /// <param name="resolved">The scope as it resolved.</param>
    /// <param name="databaseId">The database the call reaches.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" /> for the file as a whole.</param>
    /// <param name="capability">The capability the call needs.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <exception cref="StudioNotAuthorizedException">A policy refused; it names the scope that was refused.</exception>
    public async Task RequireDatabaseAsync(FisherResolvedScope resolved, string databaseId, string? tenantId, StudioCapability capability, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        StudioScope reached = new(resolved.StoreKey, databaseId, tenantId);

        bool allowed =
            await authorization.IsAuthorizedAsync(reached, null, cancellationToken).ConfigureAwait(false)
            && await authorization.IsAuthorizedAsync(reached, capability.ToString(), cancellationToken).ConfigureAwait(false);

        if (!allowed)
        {
            throw new StudioNotAuthorizedException(reached);
        }
    }

    /// <summary>Requires the policies' yes for the file as a whole, whatever tenant is selected, unless the file is exclusively that tenant's.</summary>
    /// <param name="resolved">The scope as it resolved.</param>
    /// <param name="capability">The capability the call needs.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <exception cref="StudioNotAuthorizedException">A policy refused.</exception>
    public async Task RequireWholeFileAsync(FisherResolvedScope resolved, StudioCapability capability, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        if (!AnyPolicyAnswersFor(capability))
        {
            return;
        }

        string databaseId = resolved.File.Identity;

        if (resolved.TenantId is { Length: > 0 } tenantId)
        {
            await RequireDatabaseAsync(resolved, databaseId, tenantId, capability, cancellationToken).ConfigureAwait(false);

            if (IsExclusivelyTenants(resolved, tenantId))
            {
                return;
            }
        }

        await RequireDatabaseAsync(resolved, databaseId, tenantId: null, capability, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Requires the policies' yes, with no tenant, for every file of the store: what a pause, a resume, or a correction with no tenant on a store of several files reaches.</summary>
    /// <param name="resolved">The scope as it resolved.</param>
    /// <param name="capability">The capability the call needs.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <exception cref="StudioNotAuthorizedException">A policy refused; a store whose files cannot all be listed (a listing that is not complete, or is truncated) is refused as a scope the visitor may not reach.</exception>
    public async Task RequireEveryFileOfTheStoreAsync(FisherResolvedScope resolved, StudioCapability capability, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        if (!AnyPolicyAnswersFor(capability))
        {
            return;
        }

        FisherTenancyListing listing = await reader.ListAsync(resolved.StoreKey, resolved.Store, cancellationToken).ConfigureAwait(false);

        // A listing that is not whole - a registry not created or not readable, a source of the application's own, more files than the studio lists - names fewer files than Fisher's pause stops, so
        // the visitor cannot be asked about every one and is refused.
        if (listing.State != FisherTenantListing.Complete || listing.IsTruncated)
        {
            throw new StudioNotAuthorizedException(resolved.Scope);
        }

        foreach (FisherFile file in listing.Files)
        {
            await RequireDatabaseAsync(resolved, file.Identity, tenantId: null, capability, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The files of the store, as the tenancy lists them without registering or migrating anything.</summary>
    /// <param name="resolved">The scope as it resolved.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    public async Task<IReadOnlyList<FisherFile>> FilesOfAsync(FisherResolvedScope resolved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        FisherTenancyListing listing = await reader.ListAsync(resolved.StoreKey, resolved.Store, cancellationToken).ConfigureAwait(false);

        return listing.Files;
    }

    /// <summary>
    /// Whether the file is exclusively <paramref name="tenantId" />'s: a file per tenant, no one else in it, and a tenant list that is known to be whole (<see cref="FisherFile.TenantListComplete" />). A file whose list
    /// may be missing a tenant - a registry read in part, a source the studio does not list - answers <see langword="false" />, the stricter answer: it only ever widens what is asked or hidden.
    /// </summary>
    /// <param name="resolved">The scope as it resolved.</param>
    /// <param name="tenantId">The tenant.</param>
    internal static bool IsExclusivelyTenants(FisherResolvedScope resolved, string tenantId)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        return IsExclusivelyTenants(FisherTenancyReader.KindOf(resolved.Store), resolved.File, tenantId);
    }

    /// <summary>
    /// The rule itself, over a file: the store spreads its data over files of tenants (<see cref="FisherTenancyKind.Separate" /> or <see cref="FisherTenancyKind.Dynamic" />), the file is not shared, its tenant list is
    /// known to be whole, and it lists exactly <paramref name="tenantId" />. The one place the rule is written: the reach of an operation, the parked identities and the Tenants page's placement all ask it.
    /// </summary>
    /// <param name="kind">How the store spreads its data over files.</param>
    /// <param name="file">The file.</param>
    /// <param name="tenantId">The tenant.</param>
    internal static bool IsExclusivelyTenants(FisherTenancyKind kind, FisherFile file, string tenantId)
    {
        ArgumentNullException.ThrowIfNull(file);

        return kind is FisherTenancyKind.Separate or FisherTenancyKind.Dynamic
            && !file.IsShared
            && file.TenantListComplete
            && file.TenantIds.Count == 1
            && string.Equals(file.TenantIds[0], tenantId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether the file is exclusively <em>some</em> tenant's: <see cref="IsExclusivelyTenants(FisherTenancyKind, FisherFile, string)" /> for the one tenant it lists. What the Tenants page asks of the scope's file
    /// before it draws "Shared by every tenant": every collection of such a file is that tenant's, so none is shared.
    /// </summary>
    /// <param name="kind">How the store spreads its data over files.</param>
    /// <param name="file">The file.</param>
    internal static bool IsExclusivelyOneTenants(FisherTenancyKind kind, FisherFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return file.TenantIds.Count == 1 && IsExclusivelyTenants(kind, file, file.TenantIds[0]);
    }
}
