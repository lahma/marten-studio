using DataStudio.Database.Services.Sources;
using DataStudio.Services;

using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services;

/// <summary>One source as the picker offers it.</summary>
internal sealed record StoreListing(string Key, string DisplayName, StoreAvailability Availability);

/// <summary>
/// The sources the visitor may see, in the two groups the studio keeps apart (1.2): the ones the picker offers, and the ones whose
/// databases could not be listed.
/// </summary>
/// <param name="Listed">Every source the visitor may see, unavailable ones included and marked.</param>
/// <param name="Unlistable">
/// Sources that built and whose databases could not be listed (an unreachable master database), and that the source policy passes
/// for the source as a whole. Not selectable - there is no database to select - but known, so a page that names the sources can
/// say so rather than let the source vanish.
/// </param>
internal sealed record StoreListings(IReadOnlyList<StoreListing> Listed, IReadOnlyList<StoreListing> Unlistable)
{
    /// <summary>No source at all.</summary>
    public static StoreListings None { get; } = new([], []);
}

/// <summary>The databases of one source the visitor may see, and whether they could not be listed at all.</summary>
/// <param name="Databases">The databases, filtered for the visitor.</param>
/// <param name="Failed">Whether the enumeration failed (or the source will not build), as distinct from a visitor who may see none.</param>
internal sealed record StoreDatabaseListing(IReadOnlyList<DatabaseListing> Databases, bool Failed);

/// <summary>One database as the picker offers it. The key is the database's stable identity, never a connection string.</summary>
internal sealed record DatabaseListing(string Identity, string Name, string Server);

/// <summary>
/// What the header needs to know about one source and database beyond the listings: how many databases
/// there could be, whether a tenant selector means anything, and which tenants it would offer.
/// </summary>
internal sealed record StoreScopeFacts(
    StudioDatabaseCardinality Cardinality,
    bool ShowTenantSelector,
    TenantList Tenants,
    string? UnavailableMessage)
{
    /// <summary>What a source nobody could build looks like.</summary>
    public static StoreScopeFacts Unavailable(string? message) =>
        new(StudioDatabaseCardinality.Single, ShowTenantSelector: false, TenantList.Unavailable, message);

    /// <summary>What no source at all looks like.</summary>
    public static StoreScopeFacts None { get; } =
        new(StudioDatabaseCardinality.Single, ShowTenantSelector: false, TenantList.Unavailable, null);
}

/// <summary>The database a tenant was found in, and the facts that database's listing was read into.</summary>
/// <param name="DatabaseId">The database's identity.</param>
/// <param name="Facts">What <see cref="IStudioScopeCatalog.DescribeAsync" /> would have answered for it.</param>
internal sealed record TenantDatabaseHit(string DatabaseId, StoreScopeFacts Facts);

/// <summary>
/// Where a source whose configuration declares its tenants places a tenant (ZW38).
/// </summary>
/// <param name="Declared">Whether the source declares its tenants at all; <see langword="false" /> means the tenant listings are the only way to look.</param>
/// <param name="Hit">For a declaring source, the one database the tenant is placed in, or <see langword="null" /> when it is not placed.</param>
internal sealed record DeclaredTenantPlacement(bool Declared, TenantDatabaseHit? Hit)
{
    /// <summary>The source declares nothing: the caller looks in the tenant listings.</summary>
    public static DeclaredTenantPlacement NotDeclared { get; } = new(false, null);

    /// <summary>The source declares its tenants and this one is placed nowhere the visitor may see - for whatever reason, which is not told.</summary>
    public static DeclaredTenantPlacement NotPlaced { get; } = new(true, null);
}

/// <summary>
/// Where <see cref="StudioState" /> gets its authorization-filtered listings.
/// </summary>
/// <remarks>
/// A seam rather than a method on the state object, for two reasons. The listings are IO - they build
/// sources, enumerate databases and may query for tenants - and the state is what a circuit holds;
/// keeping them apart means a component test can say what the header should show without a Postgres
/// anywhere near it.
/// </remarks>
internal interface IStudioScopeCatalog
{
    /// <summary>Every source the visitor may see, unavailable ones included and marked - and, apart, the ones whose databases could not be listed.</summary>
    Task<StoreListings> ListStoresAsync(CancellationToken cancellationToken = default);

    /// <summary>Every database of one source the visitor may see.</summary>
    Task<IReadOnlyList<DatabaseListing>> ListDatabasesAsync(string storeKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// The same listing as <see cref="ListDatabasesAsync" />, and whether the source's databases could not be enumerated: an empty list
    /// that means "this visitor may see none" and one that means "could not be read" are different answers (Find's "Search in").
    /// </summary>
    async Task<StoreDatabaseListing> TryListDatabasesAsync(string storeKey, CancellationToken cancellationToken = default) =>
        new(await ListDatabasesAsync(storeKey, cancellationToken).ConfigureAwait(false), false);

    /// <summary>The facts the header renders about one source and database.</summary>
    Task<StoreScopeFacts> DescribeAsync(string storeKey, string databaseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The first of <paramref name="databaseIds" />, in the order given, whose tenant listing carries <paramref name="tenantId" />, with the
    /// facts that listing was read into; <see langword="null" /> when none does. A database whose tenants cannot be read is skipped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What a link that names a tenant and no database asks (<see cref="StudioState.SetScopeAsync" />): the same listing
    /// <see cref="DescribeAsync" /> gives for each database - the source's tenants, filtered by the policy per tenant - with the source's
    /// databases enumerated <b>once</b> for the whole search rather than once per database, because that enumeration is the expensive
    /// call on a dynamic tenancy. Tenant-aware rather than a predicate over each database's facts, so that the membership test is made in
    /// one place and nothing crosses the seam but ids. The default asks <see cref="DescribeAsync" /> per database.
    /// </para>
    /// <para>The caller bounds the list; the catalog trusts the databases it is given exactly as <see cref="DescribeAsync" /> does.</para>
    /// </remarks>
    /// <param name="storeKey">The source.</param>
    /// <param name="databaseIds">The databases to look in, already the ones the visitor may see.</param>
    /// <param name="tenantId">The tenant, matched exactly.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    async Task<TenantDatabaseHit?> FindTenantDatabaseAsync(
        string storeKey,
        IReadOnlyList<string> databaseIds,
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        foreach (string databaseId in databaseIds)
        {
            StoreScopeFacts facts;
            try
            {
                facts = await DescribeAsync(storeKey, databaseId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
            {
                // The caller's token cancelled and something else was thrown: the search is abandoned, not failed.
                cancellationToken.ThrowIfCancellationRequested();

                // A database whose listing throws - a handler's own timeout or cancellation included - is that database's failure, not the search's.
                continue;
            }

            if (facts.Tenants.Ids.Contains(tenantId, StringComparer.Ordinal))
            {
                return new TenantDatabaseHit(databaseId, facts);
            }
        }

        return null;
    }

    /// <summary>
    /// Places <paramref name="tenantId" /> by the source's configuration, for a source that declares which database serves each tenant (a
    /// Marten static multi-database tenancy); <see cref="DeclaredTenantPlacement.NotDeclared" /> for every other. The tenant is placed in exactly one
    /// database or not at all: not declared, declared in more than one database (counted over the whole declaration, before any policy is
    /// asked, so the answer cannot depend on the visitor), declared in a database the visitor may not see - one answer for all three.
    /// </summary>
    /// <param name="storeKey">The source.</param>
    /// <param name="databaseIds">Every database the visitor may see, the usual one included.</param>
    /// <param name="tenantId">The tenant, matched exactly.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<DeclaredTenantPlacement> PlaceDeclaredTenantAsync(
        string storeKey,
        IReadOnlyList<string> databaseIds,
        string tenantId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DeclaredTenantPlacement.NotDeclared);

    /// <summary>Forgets whatever was cached, for the refresh button.</summary>
    void Invalidate();
}

/// <summary>
/// The real catalog: the source provider, the scope policy and the sources' tenant discovery, in that order.
/// </summary>
/// <remarks>
/// Every listing is filtered before it is returned, which is what makes it the set
/// <see cref="StudioState.SetScopeAsync" /> validates against. A source whose every database the visitor
/// may not see is not listed at all - not listed as empty, not listed as denied.
/// </remarks>
internal sealed class StudioScopeCatalog : IStudioScopeCatalog
{
    private readonly IStudioSourceProvider sources;
    private readonly StudioAuthorization authorization;
    private readonly ILogger<StudioScopeCatalog> logger;
    private readonly StudioLogThrottle? throttle;

    /// <remarks>
    /// <paramref name="throttle" /> is optional so that a test can build a catalog by hand; the container
    /// always supplies it, and without one every failure is simply a Warning
    /// (<see cref="StudioLogThrottle.LevelOrWarning" />).
    /// </remarks>
    public StudioScopeCatalog(
        IStudioSourceProvider sources,
        StudioAuthorization authorization,
        ILogger<StudioScopeCatalog> logger,
        StudioLogThrottle? throttle = null)
    {
        this.sources = sources;
        this.authorization = authorization;
        this.logger = logger;
        this.throttle = throttle;
    }

    /// <inheritdoc />
    public async Task<StoreListings> ListStoresAsync(CancellationToken cancellationToken = default)
    {
        List<StoreListing> stores = [];
        List<StoreListing> unlistable = [];

        foreach (StudioSourceRegistration registration in sources.Registrations())
        {
            StoreAvailability availability = sources.TryResolve(registration, out IStudioSource? source);
            if (!availability.IsAvailable || source is null)
            {
                // A source the application registered but that will not build is offered and greyed out
                // rather than omitted - but only to someone the policy would let reach it. The resource
                // carries an empty database identity because there is no database to name yet.
                if (await authorization.IsAuthorizedAsync(new StudioScope(registration.Key, string.Empty, null), null, cancellationToken).ConfigureAwait(false))
                {
                    stores.Add(new StoreListing(registration.Key, registration.DisplayName, availability));
                }

                continue;
            }

            (IReadOnlyList<DatabaseListing> databases, bool failed) = await ListDatabasesCoreAsync(registration.Key, source, cancellationToken).ConfigureAwait(false);
            if (databases.Count > 0)
            {
                stores.Add(new StoreListing(registration.Key, registration.DisplayName, availability));
            }
            else if (failed
                && await authorization.IsAuthorizedAsync(new StudioScope(registration.Key, string.Empty, null), null, cancellationToken).ConfigureAwait(false))
            {
                // A source whose databases could not be listed is not selectable, but it is not nothing: it is kept, apart, for
                // the pages that name every source - and only for a visitor the policy passes for the source as a whole.
                unlistable.Add(new StoreListing(registration.Key, registration.DisplayName, availability));
            }
        }

        return new StoreListings(stores, unlistable);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DatabaseListing>> ListDatabasesAsync(string storeKey, CancellationToken cancellationToken = default)
    {
        StudioSourceRegistration? registration = sources.Find(storeKey);
        if (registration is null)
        {
            return [];
        }

        StoreAvailability availability = sources.TryResolve(registration, out IStudioSource? source);
        return availability.IsAvailable && source is not null
            ? await ListDatabasesAsync(registration.Key, source, cancellationToken).ConfigureAwait(false)
            : [];
    }

    /// <inheritdoc />
    public async Task<StoreDatabaseListing> TryListDatabasesAsync(string storeKey, CancellationToken cancellationToken = default)
    {
        StudioSourceRegistration? registration = sources.Find(storeKey);
        if (registration is null)
        {
            return new StoreDatabaseListing([], false);
        }

        StoreAvailability availability = sources.TryResolve(registration, out IStudioSource? source);
        if (!availability.IsAvailable || source is null)
        {
            return new StoreDatabaseListing([], true);
        }

        // A policy handler that throws while the databases are filtered propagates: the caller says it could not search, as for a failure.
        (IReadOnlyList<DatabaseListing> databases, bool failed) = await ListDatabasesCoreAsync(registration.Key, source, cancellationToken).ConfigureAwait(false);
        return new StoreDatabaseListing(databases, failed);
    }

    /// <inheritdoc />
    public async Task<StoreScopeFacts> DescribeAsync(string storeKey, string databaseId, CancellationToken cancellationToken = default)
    {
        StudioSourceRegistration? registration = sources.Find(storeKey);
        if (registration is null)
        {
            return StoreScopeFacts.None;
        }

        StoreAvailability availability = sources.TryResolve(registration, out IStudioSource? source);
        if (!availability.IsAvailable || source is null)
        {
            return StoreScopeFacts.Unavailable(availability.Message);
        }

        return await DescribeDatabaseAsync(storeKey, registration, source, shared: null, databaseId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TenantDatabaseHit?> FindTenantDatabaseAsync(
        string storeKey,
        IReadOnlyList<string> databaseIds,
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(databaseIds);

        StudioSourceRegistration? registration = sources.Find(storeKey);
        if (registration is null || databaseIds.Count == 0)
        {
            return null;
        }

        StoreAvailability availability = sources.TryResolve(registration, out IStudioSource? source);
        if (!availability.IsAvailable || source is null)
        {
            return null;
        }

        if (source.DeclaresTenants)
        {
            // A source that declares where each tenant is places it by that declaration (PlaceDeclaredTenantAsync), never by listings.
            return null;
        }

        if (!source.ShowsTenantSelector)
        {
            // Nothing is tenanted per row here, and the source declares nothing: no database lists a tenant.
            return null;
        }

        // One enumeration for the whole search, made by the first database's description and shared by the rest; each database then
        // discovers and filters its own tenants, as DescribeAsync does. A source whose databases cannot be enumerated finds nothing.
        Enumeration enumeration = new();
        foreach (string databaseId in databaseIds)
        {
            StoreScopeFacts facts = await DescribeDatabaseAsync(storeKey, registration, source, enumeration, databaseId, cancellationToken).ConfigureAwait(false);
            if (enumeration.Failed)
            {
                return null;
            }

            if (facts.Tenants.Ids.Contains(tenantId, StringComparer.Ordinal))
            {
                return new TenantDatabaseHit(databaseId, facts);
            }
        }

        return null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// One enumeration (the site <see cref="DescribeDatabaseAsync" /> uses) and one read of the declaration
    /// (<see cref="IStudioSource.DatabasesDeclaringAsync" />, from memory), however many databases there are: the search over the visitor's
    /// listing has no bound because it asks nothing of any database. Whatever the reason a tenant is not placed - undeclared, declared twice,
    /// declared in a database the visitor may not see or one the catalog is not given, a tenant the policy refuses there, a source that cannot
    /// be read - the answer is the same value, and nothing is logged that names a database the visitor was refused.
    /// </para>
    /// <para>
    /// The matched database is put to the policy once more, as <c>(source, database, no tenant)</c>, so a catalog asked with an id the visitor
    /// may not see still places nothing. Where rows are tenanted too (<see cref="IStudioSource.ShowsTenantSelector" />) the tenant must also
    /// be in that database's policy-filtered listing; where they are not, the hit's facts carry no tenant and the scope it opens is the database alone.
    /// </para>
    /// </remarks>
    public async Task<DeclaredTenantPlacement> PlaceDeclaredTenantAsync(
        string storeKey,
        IReadOnlyList<string> databaseIds,
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(databaseIds);
        ArgumentNullException.ThrowIfNull(tenantId);

        StudioSourceRegistration? registration = sources.Find(storeKey);
        if (registration is null)
        {
            return DeclaredTenantPlacement.NotDeclared;
        }

        StoreAvailability availability = sources.TryResolve(registration, out IStudioSource? source);
        if (!availability.IsAvailable || source is null || !source.DeclaresTenants)
        {
            return DeclaredTenantPlacement.NotDeclared;
        }

        Enumeration enumeration = new();
        IReadOnlyList<string> declaring;

        try
        {
            IReadOnlyList<IStudioDatabase> databases = await EnumerateAsync(source, enumeration, cancellationToken).ConfigureAwait(false);
            declaring = await source.DatabasesDeclaringAsync(tenantId, databases, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            LogTenantDiscoveryFailed(storeKey, exception);
            return DeclaredTenantPlacement.NotPlaced;
        }

        if (declaring.Count != 1)
        {
            return DeclaredTenantPlacement.NotPlaced;
        }

        string? placed = null;
        foreach (string databaseId in databaseIds)
        {
            if (string.Equals(databaseId, declaring[0], StringComparison.OrdinalIgnoreCase))
            {
                placed = databaseId;
                break;
            }
        }

        if (placed is null
            || !await authorization.IsAuthorizedAsync(new StudioScope(registration.Key, placed, null), null, cancellationToken).ConfigureAwait(false))
        {
            return DeclaredTenantPlacement.NotPlaced;
        }

        StoreScopeFacts facts = await DescribeDatabaseAsync(storeKey, registration, source, enumeration, placed, cancellationToken).ConfigureAwait(false);

        return source.ShowsTenantSelector && !facts.Tenants.Ids.Contains(tenantId, StringComparer.Ordinal)
            ? DeclaredTenantPlacement.NotPlaced
            : new DeclaredTenantPlacement(true, new TenantDatabaseHit(placed, facts));
    }

    /// <summary>
    /// The source's databases: the shared holder's when a search already read them, otherwise one read, kept on the holder. The one
    /// enumeration site of a description or a search.
    /// </summary>
    private static async ValueTask<IReadOnlyList<IStudioDatabase>> EnumerateAsync(IStudioSource source, Enumeration? shared, CancellationToken cancellationToken)
    {
        IReadOnlyList<IStudioDatabase> databases = shared?.Databases ?? await source.DatabasesAsync(cancellationToken).ConfigureAwait(false);
        shared?.Databases = databases;
        return databases;
    }

    /// <summary>The source's databases, read once for a search and shared by every database it describes.</summary>
    private sealed class Enumeration
    {
        public IReadOnlyList<IStudioDatabase>? Databases { get; set; }

        public bool Failed { get; set; }
    }

    private void LogTenantDiscoveryFailed(string storeKey, Exception exception)
    {
        // Warning the first time in a window, Debug after: the header asks this on every scope change
        // in every circuit, so one unreachable database would otherwise be a Warning per click.
        LogLevel level = StudioLogThrottle.LevelOrWarning(
            throttle, "Store.Tenants", storeKey, null, StudioLogThrottle.KindOf(exception));

        logger.TenantDiscoveryFailed(level, exception, storeKey);
    }

    /// <summary>
    /// The facts of one database: its source's tenants, discovered and filtered by the policy. <paramref name="shared" /> holds the
    /// source's databases enumeration when the caller describes several databases in one search (read here by the first, reused by the
    /// rest); without it the enumeration is made for this database alone.
    /// </summary>
    private async Task<StoreScopeFacts> DescribeDatabaseAsync(
        string storeKey,
        StudioSourceRegistration registration,
        IStudioSource source,
        Enumeration? shared,
        string databaseId,
        CancellationToken cancellationToken)
    {
        StudioDatabaseCardinality cardinality = source.Cardinality;
        bool showTenants = source.ShowsTenantSelector;
        if (!showTenants || string.IsNullOrEmpty(databaseId))
        {
            return new StoreScopeFacts(cardinality, showTenants, TenantList.Unavailable, null);
        }

        TenantList discovered;
        string identity;

        try
        {
            // The one enumeration site (EnumerateAsync): made once, and kept on the shared holder for the rest of a search.
            IReadOnlyList<IStudioDatabase> databases = await EnumerateAsync(source, shared, cancellationToken).ConfigureAwait(false);
            IStudioDatabase? database = null;
            foreach (IStudioDatabase candidate in databases)
            {
                if (string.Equals(candidate.Identity, databaseId, StringComparison.OrdinalIgnoreCase))
                {
                    database = candidate;
                    break;
                }
            }

            if (database is null)
            {
                return new StoreScopeFacts(cardinality, showTenants, MarkedUnderPolicy(TenantList.Unavailable), null);
            }

            identity = database.Identity;

            // With the list just read, so that the database's same-identity twins answer for their tenants too.
            discovered = await source.DiscoverTenantsAsync(database, databases, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (shared is { Databases: null })
            {
                // The enumeration itself failed: the rest of a search has nothing to look in.
                shared.Failed = true;
            }

            LogTenantDiscoveryFailed(storeKey, exception);

            return new StoreScopeFacts(cardinality, showTenants, MarkedUnderPolicy(TenantList.Unavailable), null);
        }

        try
        {
            TenantList tenants = await FilterTenantsAsync(registration.Key, identity, discovered, cancellationToken)
                .ConfigureAwait(false);

            return new StoreScopeFacts(cardinality, showTenants, tenants, null);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Discovery worked and the host's own policy threw while it was being asked about the tenants
            // it found - which is not "could not discover the tenants", and filing it under 9219 sent
            // whoever read the log to the database instead of to their authorization handler. Its own
            // event, throttled the same way and for the same reason. Nothing is listed: a policy that could
            // not answer has not said yes to anything, and a handler's own cancellation or timeout under a
            // token that is not cancelled is a policy that could not answer.
            LogLevel level = StudioLogThrottle.LevelOrWarning(
                throttle, "Store.TenantPolicy", storeKey, identity, StudioLogThrottle.KindOf(exception));

            logger.TenantPolicyFailed(level, exception, storeKey, identity);

            return new StoreScopeFacts(cardinality, showTenants, MarkedUnderPolicy(TenantList.Unavailable), null);
        }
    }

    /// <inheritdoc />
    public void Invalidate() => sources.Invalidate();

    /// <summary>
    /// The tenants of <paramref name="tenants" /> the visitor may address, in the order discovery found
    /// them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tenant selector is a listing like the source and database pickers, and it is filtered like them
    /// (plan section 4.2: authorization-filtered listings, and the count of tenants is itself withheld).
    /// Discovery answers for the whole database - the host's configured tenants, the source's descriptors,
    /// or the tenant columns themselves - so without this a visitor whose policy allows one tenant was
    /// shown every tenant's name, and could pick one only for the layout to refuse the page. Each id is
    /// asked about exactly as <see cref="StudioSourceResolver" /> would ask when that scope is resolved:
    /// the scope policy, with this source, this database and that tenant, and no capability.
    /// </para>
    /// <para>
    /// <b>A filtered listing is never claimed to be complete</b> (DB-0-fix-2, F7). Under a policy the
    /// answer is always marked <see cref="TenantList.IsTruncated" />, whether or not discovery hit its cap,
    /// and whether it found no tenant or could not be read (<see cref="DescribeDatabaseAsync" /> marks the
    /// lists of its two failures the same way): "there may be tenants this list does not show" is true for
    /// every visitor a policy filters, and saying it only when discovery found more than two hundred, or
    /// found some, told them that it had. It is also what lets <c>ScopeSelector</c> offer the filtered list
    /// with an "Other…" entry beside it - the way to reach an allowed tenant past the cap - and have
    /// <see cref="StudioState.SetScopeAsync" /> accept what is typed there, the same way whatever the
    /// source holds. What is typed is resolved like any other scope: it opens only if the policy and the
    /// provider's own check both accept it. The policy refuses a tenant in the layout and in every data
    /// call, and the provider refuses one its own list does not carry while that list is complete (200 or
    /// fewer). A tenant both accept that this list could not show, because the handler threw for another
    /// tenant, opens. The list the visitor is <em>shown</em> still names only the ones it allows.
    /// </para>
    /// <para>
    /// A handler that throws is not answered here; <see cref="DescribeAsync" /> logs it as event 9221 and
    /// lists nothing. A list with no tenant in it asks the policy nothing.
    /// </para>
    /// </remarks>
    private async Task<TenantList> FilterTenantsAsync(
        string storeKey,
        string databaseId,
        TenantList tenants,
        CancellationToken cancellationToken)
    {
        if (!authorization.IsEnabled)
        {
            return tenants;
        }

        if (tenants.Ids.Count == 0)
        {
            return MarkedUnderPolicy(tenants);
        }

        // All or nothing, unlike every other listing: a policy that threw while the tenants were judged lists no tenant (event 9221, below).
        List<string> allowed = await authorization
            .FilterOrThrowAsync(
                tenants.Ids,
                tenantId => new StudioScope(storeKey, databaseId, tenantId),
                take: null,
                cancellationToken)
            .ConfigureAwait(false);

        return MarkedUnderPolicy(tenants with { Ids = allowed });
    }

    /// <summary>
    /// <paramref name="tenants" /> marked as possibly incomplete when a store policy is configured, and as they are otherwise. Ids and
    /// source are never touched.
    /// </summary>
    private TenantList MarkedUnderPolicy(TenantList tenants) =>
        authorization.IsEnabled && !tenants.IsTruncated ? tenants with { IsTruncated = true } : tenants;

    /// <summary>The databases of one source the visitor may see, one per identity.</summary>
    /// <remarks>
    /// <b>One per identity, ignoring case</b>, as the Overview's cards are. Two master-table rows with one connection
    /// string are two database instances over one database, and the studio scopes by that identity and resolves it to
    /// the first match - so the picker offered the same database twice, as two options with one value, and the policy
    /// was asked about it twice. The first is kept, which is the one the resolver matches.
    /// </remarks>
    private async Task<IReadOnlyList<DatabaseListing>> ListDatabasesAsync(
        string storeKey,
        IStudioSource source,
        CancellationToken cancellationToken) =>
        (await ListDatabasesCoreAsync(storeKey, source, cancellationToken).ConfigureAwait(false)).Databases;

    /// <summary>The same list, and whether the enumeration failed (as distinct from a source with no database the visitor may see).</summary>
    private async Task<(IReadOnlyList<DatabaseListing> Databases, bool Failed)> ListDatabasesCoreAsync(
        string storeKey,
        IStudioSource source,
        CancellationToken cancellationToken)
    {
        List<DatabaseListing> listings = [];
        try
        {
            HashSet<string> identities = new(StringComparer.OrdinalIgnoreCase);

            foreach (IStudioDatabase database in await source.DatabasesAsync(cancellationToken).ConfigureAwait(false))
            {
                if (identities.Add(database.Identity))
                {
                    listings.Add(new DatabaseListing(database.Identity, database.Name, database.Server));
                }
            }
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The same event, and the same throttle key, as the Overview's store card (9213).
            LogLevel level = StudioLogThrottle.LevelOrWarning(
                throttle, "Store.Databases", storeKey, null, StudioLogThrottle.KindOf(exception));

            logger.StoreDatabasesUnreadable(level, exception, storeKey);

            return ([], true);
        }

        return (await authorization
            .FilterAsync(
                listings,
                x => new StudioScope(storeKey, x.Identity, null),
                take: null,
                cancellationToken)
            .ConfigureAwait(false), false);
    }
}
