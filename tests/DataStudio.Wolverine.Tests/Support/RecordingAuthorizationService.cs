using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// An <see cref="IAuthorizationService" /> that answers for the Wolverine module's one resource and records every question, so that a test can say which resource reached which policy. A question about any
/// other resource is refused, and a handler that throws is written as a function that throws.
/// </summary>
public sealed class RecordingAuthorizationService : IAuthorizationService
{
    private readonly List<(string Policy, WolverineStoreResource Resource)> calls = [];
    private Func<string, WolverineStoreResource, bool> handler = static (_, _) => true;

    /// <summary>Every question asked so far, in order: the policy's name and the resource, a copy taken under the recorder's lock (a page that polls asks from its timer's thread).</summary>
    public IReadOnlyList<(string Policy, WolverineStoreResource Resource)> Calls
    {
        get
        {
            lock (calls)
            {
                return [.. calls];
            }
        }
    }

    /// <summary>What the policies allow, by policy name and resource; everything by default.</summary>
    /// <param name="predicate">The handler.</param>
    public void Allow(Func<string, WolverineStoreResource, bool> predicate) => handler = predicate;

    /// <summary>Allows only the resources <paramref name="predicate" /> picks, whatever the policy.</summary>
    /// <param name="predicate">Which resources.</param>
    public void Allow(Func<WolverineStoreResource, bool> predicate) => handler = (_, resource) => predicate(resource);

    /// <summary>Forgets the questions asked so far.</summary>
    public void ClearCalls()
    {
        lock (calls)
        {
            calls.Clear();
        }
    }

    /// <inheritdoc />
    public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) =>
        Task.FromResult(AuthorizationResult.Failed());

    /// <inheritdoc />
    public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName)
    {
        if (resource is not WolverineStoreResource store)
        {
            return Task.FromResult(AuthorizationResult.Failed());
        }

        lock (calls)
        {
            calls.Add((policyName, store));
        }

        return Task.FromResult(handler(policyName, store) ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }
}
