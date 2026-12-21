namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// Whether a file is exclusively one tenant's: the module's one rule for it, which the parked identities and the Tenants page's placement both ask.
/// </summary>
internal static class FisherReach
{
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
    /// known to be whole, and it lists exactly <paramref name="tenantId" />. The one place the rule is written: the parked identities and the Tenants page's placement both ask it.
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
}
