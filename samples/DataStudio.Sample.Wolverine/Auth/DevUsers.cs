using System.Security.Claims;

using Microsoft.AspNetCore.Authentication.Cookies;

namespace DataStudio.Sample.Wolverine.Auth;

/// <summary>
/// The three hard-coded users the demo signs in: <c>staff</c> reads everything, <c>operator</c> reads everything and may replay and discard dead letters, and <c>acme</c> may read one tenant's messages and nothing
/// of the whole store, which is what shows the module's tenant rules.
/// </summary>
/// <remarks>
/// Passwords equal to user names, in a sample that starts a throwaway container. This exists so the demo can show what each user sees that the others do not - not as an example of how to store a credential.
/// </remarks>
internal static class DevUsers
{
    /// <summary>May open the studio.</summary>
    public const string ReadScope = "studio:read";

    /// <summary>May read every message store and tenant of the Wolverine module, and every store of the Marten module.</summary>
    public const string AllTenantsScope = "wolverine:all";

    /// <summary>May replay and discard dead letters.</summary>
    public const string OperateScope = "wolverine:operate";

    /// <summary>May read one tenant only; the tenant is the user's <see cref="TenantClaim" />.</summary>
    public const string OneTenantScope = "wolverine:tenant";

    /// <summary>Claim type of the one tenant a <see cref="OneTenantScope" /> user may read.</summary>
    public const string TenantClaim = "tenant";

    /// <summary>The tenant the <c>acme</c> user may read.</summary>
    public const string AcmeTenant = "acme";

    private static readonly Dictionary<string, string[]> Users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["staff"] = [ReadScope, AllTenantsScope],
        ["operator"] = [ReadScope, AllTenantsScope, OperateScope],
        ["acme"] = [ReadScope, OneTenantScope],
    };

    /// <summary>Every user name the demo knows, for the login page's own hint text.</summary>
    public static IEnumerable<KeyValuePair<string, string[]>> All => Users;

    /// <summary>The principal for <paramref name="userName" /> when <paramref name="password" /> matches the demo's rule (the password is the user name), or <see langword="null" />.</summary>
    /// <param name="userName">The user name.</param>
    /// <param name="password">The password.</param>
    public static ClaimsPrincipal? Authenticate(string? userName, string? password)
    {
        if (string.IsNullOrWhiteSpace(userName)
            || !Users.TryGetValue(userName, out string[]? scopes)
            || !string.Equals(userName, password, StringComparison.Ordinal))
        {
            return null;
        }

        List<Claim> claims = [new(ClaimTypes.Name, userName)];

        foreach (string scope in scopes)
        {
            claims.Add(new Claim(SamplePolicies.ScopeClaim, scope));
        }

        if (scopes.Contains(OneTenantScope))
        {
            claims.Add(new Claim(TenantClaim, AcmeTenant));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }
}
