using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services;

/// <summary>What a gate answered a read: the database it resolved to, or why not.</summary>
/// <param name="Resolved">The database, when the visitor may have it.</param>
/// <param name="Scope">
/// What the answer is about, with no tenant: the database as a whole, by the names the resolver gave it; what the policy refused, when it did (the visitor's own spelling or those names); and the
/// visitor's own spelling when nothing was resolved.
/// </param>
/// <param name="Refusal">Why not, when the visitor may not.</param>
/// <param name="Reason">What to say of it.</param>
/// <param name="Failure">What the resolver threw, when the source is not available: for the audit, whose event has the words that <paramref name="Reason" /> may not say.</param>
internal sealed record DatabaseGrant(ResolvedSource? Resolved, StudioScope Scope, DatabaseRefusal Refusal, string? Reason, Exception? Failure = null);

/// <summary>
/// The one gate of a read about a database as a whole (<c>HealthGate.Database</c>): the scope policy, asked with no tenant, about the database by its own names (D29).
/// What shows other connections' activity asks <see cref="DatabaseActivityGate" />, which asks this first. A refusal is an answer, and nothing is audited here: a
/// service whose refusals are audited records them itself.
/// </summary>
internal static class WholeDatabaseGate
{
    /// <summary>
    /// The database behind <paramref name="scope" />, resolved with no tenant, when the scope policy allows it: asked by the resolver of the visitor's spelling, before
    /// anything is looked up, and then of the source's registered key and the database's own identity when either spelling was another: an empty database, or another case.
    /// </summary>
    /// <param name="resolver">The circuit's resolver.</param>
    /// <param name="authorization">The circuit's authorization.</param>
    /// <param name="scope">The visitor's scope; its tenant is dropped.</param>
    /// <param name="text">The module's words, for a source that is not there or will not build (<see cref="StudioHostFailure.Words" />).</param>
    /// <param name="scopePolicyDenial">What to say when the scope policy refuses.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<DatabaseGrant> ResolveAsync(
        StudioSourceResolver resolver,
        StudioAuthorization authorization,
        StudioScope scope,
        DatabaseText text,
        string scopePolicyDenial,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(scope);

        StudioScope asked = scope with { TenantId = null };
        ResolvedSource resolved;

        try
        {
            resolved = await resolver.ResolveAsync(asked, null, cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException refused)
        {
            return new DatabaseGrant(null, refused.Scope, DatabaseRefusal.StorePolicy, scopePolicyDenial);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            return new DatabaseGrant(null, asked, DatabaseRefusal.Unavailable, StudioHostFailure.Words(exception, text), exception);
        }

        StudioScope whole = new(resolved.Source.Key, resolved.Target.Identity, null);

        bool askedAlready = string.Equals(asked.StoreKey, whole.StoreKey, StringComparison.Ordinal)
            && string.Equals(asked.DatabaseId, whole.DatabaseId, StringComparison.Ordinal);

        return askedAlready || await authorization.IsAuthorizedAsync(whole, capability: null, cancellationToken).ConfigureAwait(false)
            ? new DatabaseGrant(resolved, whole, DatabaseRefusal.None, null)
            : new DatabaseGrant(null, whole, DatabaseRefusal.StorePolicy, scopePolicyDenial);
    }
}
