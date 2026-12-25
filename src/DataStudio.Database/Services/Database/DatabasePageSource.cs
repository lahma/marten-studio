using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// How a module's own pages turn a scope into the database behind it: the source policy decides, and what it refuses or does not find is a sentence the page says, not an
/// exception it renders. A source that will not build is thrown (<see cref="StudioStoreUnavailableException" />, whose words are the page's): it can build the next time,
/// so the page's read shows it with a retry. A database has no tenant, so one is dropped. No capability is asked unless one is named, so nothing is audited here (hard
/// rule 5: such a page is not a read authorized like a write).
/// </summary>
internal static class DatabasePageSource
{
    /// <summary>
    /// Resolves <paramref name="scope" /> to the module's database, or says why it cannot: a refusal of the scope policy as <paramref name="notAuthorized" />, a source that
    /// is not there as the resolver's own sentence, and another module's database as <paramref name="ownDatabasesOnly" />.
    /// </summary>
    /// <typeparam name="TDatabase">The module's own database.</typeparam>
    /// <param name="resolver">The circuit's resolver.</param>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="notAuthorized">What the page says to a visitor the scope policy refused.</param>
    /// <param name="ownDatabasesOnly">What it says of a database that is not the module's.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    /// <param name="capability">The capability the read is authorized with (the write policy is asked with it), or <see langword="null" /> for the source policy alone.</param>
    public static async Task<(TDatabase? Database, string? Refusal)> ResolveAsync<TDatabase>(
        StudioSourceResolver resolver,
        StudioScope scope,
        string notAuthorized,
        string ownDatabasesOnly,
        CancellationToken cancellationToken,
        string? capability = null)
        where TDatabase : class, IStudioDatabase
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            ResolvedSource resolved = await resolver.ResolveAsync(scope with { TenantId = null }, capability, cancellationToken).ConfigureAwait(false);

            return resolved.Target is TDatabase database
                ? (database, null)
                : (null, ownDatabasesOnly);
        }
        catch (StudioNotAuthorizedException)
        {
            return (null, notAuthorized);
        }
        catch (KeyNotFoundException exception) when (StudioSentence.Is(exception))
        {
            return (null, exception.Message);
        }
    }
}
