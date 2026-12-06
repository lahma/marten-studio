using Fisher;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Fisher.Services;

/// <summary>
/// What a scope resolved to, in the Fisher module's terms: the store, the file and the SQLite module's database over it, with the scope the resolver completed.
/// </summary>
/// <param name="Scope">The scope the resolver completed: the database named, and the tenant if one was selected.</param>
/// <param name="Registration">The store's registration.</param>
/// <param name="Store">The built store. Read for its options and its tenancy, never opened (D54).</param>
/// <param name="File">The file the scope names; it exists, or resolution would have refused it.</param>
/// <param name="Database">The SQLite module's database over <paramref name="File" />, which every read runs on the guarded read-only connection (D52).</param>
/// <param name="Files">Every file of the store's listing, <paramref name="File" /> among them: what rule W-T asks to know whether another file holds the same tenant.</param>
internal sealed record FisherResolvedScope(StudioScope Scope, FisherStoreRegistration Registration, IDocumentStore Store, FisherFile File, SqliteDatabase Database, IReadOnlyList<FisherFile> Files)
{
    /// <summary>The store's key.</summary>
    public string StoreKey => Registration.Key;

    /// <summary>The tenant the visitor selected, or <see langword="null" /> for all of them.</summary>
    public string? TenantId => Scope.TenantId;
}

/// <summary>
/// The Fisher module's typed face of <see cref="StudioSourceResolver" />, as every store module has one of its own: a <see cref="StudioScope" /> in, the store, the file and the
/// database out, under the store policy (and the write policy when a capability is named).
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing here opens a file or registers a tenant.</b> The file is found by listing the store's tenancy as <see cref="FisherTenancyReader" /> does, and the source's own completion
/// refuses a file that does not exist and a tenant the file does not list (<see cref="FisherSource" />), so what comes out is a file that is there.
/// </para>
/// <para>
/// A read resolves with no capability and is not audited; a write resolves through <see cref="FisherWriteGate" />, which has already required the capability.
/// </para>
/// </remarks>
internal sealed class FisherScope
{
    private readonly StudioSourceResolver resolver;
    private readonly FisherStoreRegistry registry;
    private readonly FisherTenancyReader reader;
    private readonly IServiceProvider services;

    /// <param name="resolver">The shared resolver: the store policy, and the write policy for a capability.</param>
    /// <param name="registry">The stores this application registered.</param>
    /// <param name="reader">Lists a store's files without registering or migrating anything.</param>
    /// <param name="services">The container the store is built from.</param>
    public FisherScope(StudioSourceResolver resolver, FisherStoreRegistry registry, FisherTenancyReader reader, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(services);

        this.resolver = resolver;
        this.registry = registry;
        this.reader = reader;
        this.services = services;
    }

    /// <summary>Resolves <paramref name="scope" /> to the store and the file it names.</summary>
    /// <param name="scope">What the visitor selected.</param>
    /// <param name="capability">The capability a write or a read authorized like one needs, or <see langword="null" /> for a plain read, which asks the store policy only.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    /// <exception cref="StudioNotAuthorizedException">A policy refused the scope.</exception>
    /// <exception cref="KeyNotFoundException">The file does not exist, the tenant is not one of its tenants, or the store has no such database: a sentence of the studio's own.</exception>
    /// <exception cref="StudioStoreUnavailableException">The store could not be built.</exception>
    public async ValueTask<FisherResolvedScope> ResolveAsync(StudioScope scope, StudioCapability? capability = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedSource resolved = await resolver.ResolveAsync(scope, capability?.ToString(), cancellationToken).ConfigureAwait(false);

        if (resolved.Target is not SqliteDatabase database)
        {
            throw new KeyNotFoundException(FisherWords.NoDatabase(StudioLogValue.Cap(scope.DatabaseId) ?? string.Empty, scope.StoreKey));
        }

        if (registry.Find(resolved.Source.Key) is not { } registration || !registry.TryResolve(registration, services, out IDocumentStore? store).IsAvailable || store is null)
        {
            throw new KeyNotFoundException(FisherWords.NoStoreRegistered(StudioLogValue.Cap(resolved.Source.Key) ?? string.Empty));
        }

        FisherTenancyListing listing = await reader.ListAsync(registration.Key, store, cancellationToken).ConfigureAwait(false);

        // The file the read runs on: the same identity (ordinally - two files of a case-sensitive file system can differ only in case) and the same connection, never the first that matches without regard to case.
        FisherFile file = listing.Files.FirstOrDefault(x => string.Equals(x.Identity, database.Identity, StringComparison.Ordinal) && x.Database.Equals(database))
            ?? throw new KeyNotFoundException(FisherWords.NoDatabase(StudioLogValue.Cap(database.Identity) ?? string.Empty, registration.Key));

        return new FisherResolvedScope(resolved.Scope, registration, store, file, database, listing.Files);
    }
}
