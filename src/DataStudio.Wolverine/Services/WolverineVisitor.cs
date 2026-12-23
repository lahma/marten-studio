using System.Security.Claims;

using Microsoft.AspNetCore.Components.Authorization;

namespace DataStudio.Wolverine.Services;

/// <summary>Who is asking, for the seams that hand the host a visitor (its audit sinks, replay gates, confirmation and write hook, D57).</summary>
internal static class WolverineVisitor
{
    /// <summary>The visitor the policies judged, or <see langword="null" /> when the authentication state could not say: what depends on the visitor has then allowed nothing, and a record names nobody.</summary>
    /// <param name="provider">The circuit's authentication state.</param>
    public static async Task<ClaimsPrincipal?> PrincipalAsync(AuthenticationStateProvider provider)
    {
        try
        {
            return (await provider.GetAuthenticationStateAsync().ConfigureAwait(false)).User;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The visitor nobody could name.</summary>
    public static ClaimsPrincipal Nobody() => new(new ClaimsIdentity());
}
