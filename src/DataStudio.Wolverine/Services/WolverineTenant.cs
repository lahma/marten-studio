namespace DataStudio.Wolverine.Services;

/// <summary>
/// What a tenant id read from Wolverine means (D57): Wolverine's default tenant is no tenant. JasperFx's <c>IsDefaultTenant()</c> treats a missing or empty id and <c>*DEFAULT*</c> (<c>StorageConstants.DefaultTenantId</c>,
/// read at JasperFx 3.24.1) as "no tenant", and Wolverine turns <c>*DEFAULT*</c> into null itself. The module writes the same comparison here, widened to whitespace, rather than calling it: a call of JasperFx's is an entry of the
/// allow-list for a comparison of two strings. Every tenant read from Wolverine - a dead letter's, a store's <c>TenantIds</c> - goes through here before a policy is asked, a tenant column is drawn, an audit entry is
/// written or a write's question is built, so that a dead letter tagged <c>*DEFAULT*</c> is asked as the untenanted one it is.
/// </summary>
internal static class WolverineTenant
{
    /// <summary>JasperFx's <c>StorageConstants.DefaultTenantId</c>.</summary>
    internal const string DefaultTenantId = "*DEFAULT*";

    /// <summary>The tenant a message belongs to, or <see langword="null" /> for none: a missing, empty or whitespace id and the default tenant are the same thing.</summary>
    /// <param name="tenantId">What Wolverine holds.</param>
    public static string? Normalize(string? tenantId) =>
        string.IsNullOrWhiteSpace(tenantId) || string.Equals(tenantId, DefaultTenantId, StringComparison.Ordinal) ? null : tenantId;
}
