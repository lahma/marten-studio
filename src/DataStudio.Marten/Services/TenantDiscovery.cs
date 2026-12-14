using System.Data;

using JasperFx.Descriptors;
using JasperFx.MultiTenancy;

using Marten;
using Marten.Schema;
using Marten.Storage;
using DataStudio.Marten.Internal.Sql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;
using NpgsqlTypes;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;

namespace DataStudio.Marten.Services;

/// <summary>
/// Finds the tenant ids of one store and database, in three tiers, cheapest first.
/// </summary>
/// <remarks>
/// <para>
/// Tier 1 is <see cref="MartenOptions.KnownTenantIds" />: a host that knows its tenants says so and
/// nothing is discovered. Tier 2 is what Marten itself lists for the database
/// (<see cref="ListedTenantsAsync" />). On a master-table or sharded tenancy that is the <c>TenantIds</c> of
/// every instance with the database's identity, which the caller's <c>AllDatabases()</c> has just
/// reconciled: describing either would be <c>BuildDatabases()</c> again, a read of the master or pool table
/// (AGENTS.md D27). On every other
/// tenancy it is <c>Tenancy.DescribeDatabasesAsync</c>, which answers from configuration for a static or
/// single-server multi-tenancy. Tier 3 is a bounded <c>select distinct tenant_id</c> over every table in the
/// store that has a tenant column, run only when <see cref="MartenOptions.DiscoverTenantIds" />
/// allows it.
/// </para>
/// <para>
/// "Every table that has one" and not just <c>mt_streams</c>: conjoined tenancy is a per-document-type
/// setting, and a store whose documents are conjoined while its event store is not — which is the common
/// shape, and the sample's — has its tenant ids only in the document tables. Asking only the event store
/// meant such a store discovered nothing, the selector offered nothing, and
/// <see cref="StudioScopeResolver" /> then refused every tenant the visitor could have typed.
/// </para>
/// <para>
/// The tier-3 query is capped at 201 rows so that "more than 200" is answerable without counting, and the
/// whole answer is cached for a minute per store and database - a selector that re-ran a
/// <c>select distinct</c> on every render would be a small denial of service against the database the
/// studio exists to help you understand.
/// </para>
/// </remarks>
internal sealed class TenantDiscovery
{
    /// <inheritdoc cref="TenantList.MaxListedTenants" />
    public const int MaxListedTenants = TenantList.MaxListedTenants;

    private static readonly TimeSpan CacheWindow = TimeSpan.FromSeconds(60);

    private readonly IOptions<MartenOptions> options;
    private readonly ILogger<TenantDiscovery> logger;
    private readonly TimeProvider timeProvider;
    private readonly StudioLogThrottle? throttle;
    private readonly Lock gate = new();
    private readonly Dictionary<(string StoreKey, string DatabaseId), (DateTimeOffset At, TenantList List)> cache = [];
    private long generation;

    /// <remarks>
    /// <paramref name="throttle" /> is optional so that a test can build a discovery by hand; the container always supplies it, and without one
    /// a failed discovery is simply a Warning (<see cref="StudioLogThrottle.LevelOrWarning" />). One constructor with optional parameters, not
    /// several overloads, because the container takes the longest one it can satisfy and must not stop short of the throttle.
    /// </remarks>
    public TenantDiscovery(
        IOptions<MartenOptions> options,
        ILogger<TenantDiscovery> logger,
        TimeProvider? timeProvider = null,
        StudioLogThrottle? throttle = null)
    {
        this.options = options;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.throttle = throttle;
    }

    /// <summary>
    /// Whether anything in this store is tenanted per row, which is what makes a tenant selector mean
    /// something: any document type the visitor can see, or the event store itself.
    /// </summary>
    public bool IsTenantScopeRelevant(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return StoreTenancy.KeepsRowsPerTenant(store.Options, options.Value.IsDocumentTypeVisible);
    }

    /// <summary>
    /// The tenants of <paramref name="database" /> in <paramref name="store" />, cached for a minute.
    /// </summary>
    /// <param name="storeKey">The store's registration key, which the cache is keyed by.</param>
    /// <param name="store">The store.</param>
    /// <param name="database">The database the scope resolved to: the first of <paramref name="enumerated" /> with its identity.</param>
    /// <param name="enumerated">
    /// What <c>Storage.AllDatabases()</c> has just answered, and <paramref name="database" /> came from - the
    /// resolver and the scope catalog both have it in hand, and nothing else calls this. On a master-table or
    /// sharded tenancy the answer is the <c>TenantIds</c> that call reconciled, of every instance in it with
    /// <paramref name="database" />'s identity (<see cref="ListedTenantsAsync" />). Required rather than
    /// defaulted, so that no caller can drop the siblings without saying so.
    /// </param>
    /// <param name="cancellationToken">Cancels the discovery.</param>
    public async ValueTask<TenantList> DiscoverAsync(
        string storeKey,
        IDocumentStore store,
        IMartenDatabase database,
        IReadOnlyList<IMartenDatabase> enumerated,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(enumerated);

        MartenOptions value = options.Value;

        // Tier 1. A host that listed its tenants has answered, and nothing is discovered - which is also
        // the only tier that works for a store whose tenants exist but have no streams yet.
        if (value.KnownTenantIds.Count > 0)
        {
            // Once each, in the order the host wrote them: a duplicated entry would be two rows and two options with one key.
            return new TenantList([.. value.KnownTenantIds.Distinct(StringComparer.Ordinal)], IsTruncated: false, TenantListSource.Configured);
        }

        if (!value.DiscoverTenantIds)
        {
            return TenantList.Unavailable;
        }

        (string StoreKey, string DatabaseId) cacheKey = (storeKey, database.Id.Identity);
        lock (gate)
        {
            if (cache.TryGetValue(cacheKey, out (DateTimeOffset At, TenantList List) cached)
                && timeProvider.GetUtcNow() - cached.At < CacheWindow)
            {
                return cached.List;
            }
        }

        TenantList discovered = await DiscoverUncachedAsync(storeKey, store, database, enumerated, value, cancellationToken).ConfigureAwait(false);

        lock (gate)
        {
            cache[cacheKey] = (timeProvider.GetUtcNow(), discovered);
        }

        return discovered;
    }

    /// <summary>
    /// The tenants Marten itself lists for <paramref name="database" /> - tier 2 and never tier 3, so no tenant-column scan runs in
    /// any database (1.2: the Tenants overview asks it of every database but the scope's own). Not cached: it is the
    /// enumeration's own lists, already in hand, read through the same private path <see cref="DiscoverAsync" />'s tier 2 takes.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="database">The database.</param>
    /// <param name="listed">What <c>Storage.AllDatabases()</c> answered for this request, <paramref name="database" /> among it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The list, or <see langword="null" /> when Marten lists none for this database or cannot say.</returns>
    public async ValueTask<TenantList?> ListedOnlyAsync(
        IDocumentStore store,
        IMartenDatabase database,
        IReadOnlyList<IMartenDatabase> listed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(listed);

        try
        {
            return await ListedTenantsAsync(store, database, listed, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogDebug(exception, "Data Studio could not describe the tenants of one database of a store for the Tenants page");
            return null;
        }
    }

    /// <summary>Forgets what was cached, for the selector's refresh button.</summary>
    public void Invalidate()
    {
        lock (gate)
        {
            cache.Clear();
            generation++;
        }
    }

    /// <summary>
    /// How many times <see cref="Invalidate" /> has run. A caller that remembers an answer it took from this discovery
    /// - the health badge's tenant placement - keeps the generation it was read under and stops trusting the answer
    /// when it moves, so the selector's refresh clears that answer too.
    /// </summary>
    public long Generation
    {
        get
        {
            lock (gate)
            {
                return generation;
            }
        }
    }

    private async ValueTask<TenantList> DiscoverUncachedAsync(
        string storeKey,
        IDocumentStore store,
        IMartenDatabase database,
        IReadOnlyList<IMartenDatabase> enumerated,
        MartenOptions value,
        CancellationToken cancellationToken)
    {
        // Tier 2: what Marten itself lists for this database. It answers for tenants that are configured or
        // assigned rather than inferred from data - a tenant with no rows yet included.
        try
        {
            if (await ListedTenantsAsync(store, database, enumerated, cancellationToken).ConfigureAwait(false) is { } listed)
            {
                return listed;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A tenancy strategy that cannot describe itself is not a fault the selector should render as
            // one; the next tier may still answer.
            logger.LogDebug(exception, "Data Studio could not describe the databases of a store while discovering tenants");
        }

        // Tier 3: the tenant columns, which are the only place tenant ids exist as data rather than as
        // configuration.
        List<(string Schema, string Table)> candidates = TenantedTables(store, value);
        if (candidates.Count == 0)
        {
            return TenantList.Unavailable;
        }

        try
        {
            return await QueryAsync(candidates, database, value, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A read that failed is not a discovery that is off (#215): the list is empty and complete, so no typed tenant is accepted (the
            // check is never lifted by a failure), and the page says it failed. The failure is cached like an answer, so a broken database is
            // not read again on every render, and it is the one event 9219, Warning the first time in a window and Debug after.
            LogLevel level = StudioLogThrottle.LevelOrWarning(
                throttle, "Store.Tenants", storeKey, null, StudioLogThrottle.KindOf(exception));

            logger.TenantDiscoveryFailed(level, exception, storeKey);
            return TenantList.Failed;
        }
    }

    /// <summary>
    /// How many tenanted tables tier 3 will read from before it gives up on being exhaustive.
    /// </summary>
    /// <remarks>
    /// A store with three hundred conjoined document types would otherwise produce a three-hundred-branch
    /// union, and the point of this tier is to be cheap. The cap is taken after the filter: the tables that
    /// exist, in the order Marten knows them with the event store first, so it is deterministic rather than
    /// arbitrary, and when more than this many exist the list is marked truncated (a tenant whose rows are
    /// only in a table past the cap can still be typed, instead of being refused as "not a tenant").
    /// </remarks>
    private const int MaxTenantedTablesQueried = TenantList.MaxTenantedTablesRead;

    /// <summary>
    /// Every table of <paramref name="store" /> that carries a <c>tenant_id</c> as far as the options go, whether or not it exists yet,
    /// event store first. Not capped: the cap is applied to the tables that exist (<see cref="MaxTenantedTablesQueried" />).
    /// </summary>
    private static List<(string Schema, string Table)> TenantedTables(IDocumentStore store, MartenOptions value)
    {
        List<(string Schema, string Table)> tables = [];

        if (store.Options.Events.TenancyStyle == TenancyStyle.Conjoined)
        {
            tables.Add((store.Options.Events.DatabaseSchemaName, "mt_streams"));
        }

        // The visibility filter is applied here as well as in navigation (AGENTS.md: it is a data-layer
        // filter, not a UI one), so a hidden document type's tenants are not discovered on its behalf.
        Func<Type, bool>? visible = value.IsDocumentTypeVisible;
        foreach (IDocumentType documentType in store.Options.AllKnownDocumentTypes())
        {
            if (documentType.TenancyStyle != TenancyStyle.Conjoined
                || (visible is not null && !visible(documentType.DocumentType)))
            {
                continue;
            }

            // Both halves are Marten's own mapping, and the statement quotes them (TenantIdQueries, hard rule 4).
            (string Schema, string Table) table = (documentType.TableName.Schema, documentType.TableName.Name);
            if (!tables.Contains(table))
            {
                tables.Add(table);
            }
        }

        return tables;
    }

    /// <summary>
    /// The tenants Marten itself lists for <paramref name="database" />, in ordinal order and without
    /// duplicates; <see langword="null" /> when it lists none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A master-table or sharded tenancy is read from the instance.</b> Both fill each database's
    /// <c>TenantIds</c> in <c>BuildDatabases()</c> - a master-table database lists the one tenant whose row it
    /// was built from, and a shard lists its active assignments, reconciled against the assignment table on
    /// every call (Marten #4868) - and their <c>DescribeDatabasesAsync</c> is <c>BuildDatabases()</c> again
    /// followed by a copy of those same lists (read at <c>V9.39.0</c> and <c>V9.50.2</c>, in
    /// <c>MasterTableTenancy</c> and <c>ShardedTenancy</c>). Describing would be a second read of the lookup
    /// table for an answer already in hand, because the instances handed in are what <c>AllDatabases()</c>
    /// has just returned (<see cref="DiscoverAsync" />).
    /// </para>
    /// <para>
    /// <b>Every instance with the database's identity, not only the one it resolved to.</b> Two master-table
    /// rows with one connection string are two <c>MartenDatabase</c> objects over one database, each listing
    /// its own tenant, and the studio - which scopes by <c>Id.Identity</c> - resolves that database to the
    /// first of them. Reading that one alone dropped the second row's tenant from the selector, and a link
    /// naming it was refused as "not a tenant of this database". The union of every same-identity instance's
    /// list is what describing would have matched by server and database name, and it costs no enumeration:
    /// the list is the caller's. The same twins are why <c>DatabaseReach.IsExclusivelyTenantsAsync</c> refuses
    /// a database another instance shares.
    /// </para>
    /// <para>
    /// <b>Every other tenancy is described.</b> A static multi-tenancy describes from its configuration, and a
    /// single-server one from its configured tenant-to-database map, which the descriptors carry (its
    /// databases list their tenants too in Marten 10). Neither reads a lookup table. A single-server describe call does run
    /// <c>BuildDatabases()</c>, but after the caller's own enumeration every database it names is built.
    /// Their lists are the host's configuration and are kept whole, so the resolver can refuse a tenant that is
    /// another database's.
    /// </para>
    /// <para>
    /// <b>A tenant-partitioned single database lists its tenants on the main descriptor</b>, and on no other
    /// (CL1 item 8). <c>TenantPartitionedSingleDatabaseTenancy.DescribeDatabasesAsync</c> is <c>DefaultTenancy</c>'s -
    /// one <c>MainDatabase</c>, no <c>Databases</c> - with that descriptor's <c>TenantIds</c> filled by
    /// <c>FetchManagedTenantIdsAsync</c>, one plain <c>select partition_value from mt_tenant_partitions</c> on its own
    /// connection, and empty when the table is not there (read at <c>V9.39.0</c> and <c>V9.50.2</c>). Reading only
    /// <c>Databases</c> threw that answer away and fell through to tier 3's scan of the tenanted tables, for a list
    /// the describe had already read - one that also misses a registered tenant with no rows yet. The main
    /// descriptor is read, then, when it describes this database and no per-database descriptor named a tenant:
    /// read-only, no call added, and no enumeration - this tenancy is <c>Single</c> and has nothing to build. That
    /// list is data and grows with the tenants, so it is capped like tier 3's: the first
    /// <see cref="MaxListedTenants" />, and truncated beyond them, which turns the selector into a free-text box.
    /// </para>
    /// </remarks>
    private static async ValueTask<TenantList?> ListedTenantsAsync(
        IDocumentStore store,
        IMartenDatabase database,
        IReadOnlyList<IMartenDatabase> enumerated,
        CancellationToken cancellationToken)
    {
        SortedSet<string> tenants = new(StringComparer.Ordinal);
        ITenancy tenancy = store.Options.Tenancy;

        if (ReadsTenantsFromTheInstance(tenancy))
        {
            // Copied before each is read: a sharded tenancy reconciles these lists from whichever thread asks.
            Add([.. database.TenantIds]);

            foreach (IMartenDatabase sibling in enumerated)
            {
                if (!ReferenceEquals(sibling, database)
                    && string.Equals(sibling.Id.Identity, database.Id.Identity, StringComparison.OrdinalIgnoreCase))
                {
                    Add([.. sibling.TenantIds]);
                }
            }

            return Whole();
        }

        DatabaseUsage usage = await DescribeAsync(tenancy, cancellationToken).ConfigureAwait(false);
        foreach (DatabaseDescriptor descriptor in usage.Databases)
        {
            if (DescribesSameDatabase(descriptor, database))
            {
                Add(descriptor.TenantIds);
            }
        }

        if (tenants.Count > 0)
        {
            return Whole();
        }

        if (usage.MainDatabase is { } main && DescribesSameDatabase(main, database))
        {
            // Known limit: this is the list of tenants Marten has registered partitions for, and a tenant can hold rows
            // without one. A conjoined document type configured with DisablePartitioningIfAny keeps every tenant's rows
            // in one unpartitioned table, so a tenant that has written only there is in no mt_tenant_partitions row -
            // and, while this list is complete (200 or fewer), IsAcceptable refuses it as "not a tenant of this
            // database". Tier 3's scan of the tenanted tables would have found it; it is not run once this answers.
            Add(main.TenantIds);

            if (tenants.Count > 0)
            {
                return new TenantList(
                    [.. tenants.Take(MaxListedTenants)],
                    IsTruncated: tenants.Count > MaxListedTenants,
                    TenantListSource.Descriptor);
            }
        }

        return null;

        TenantList? Whole() => tenants.Count > 0 ? new TenantList([.. tenants], IsTruncated: false, TenantListSource.Descriptor) : null;

        void Add(IEnumerable<string> tenantIds)
        {
            foreach (string tenantId in tenantIds)
            {
                if (!string.IsNullOrWhiteSpace(tenantId))
                {
                    tenants.Add(tenantId);
                }
            }
        }
    }

    /// <summary>
    /// The one <c>DescribeDatabasesAsync</c> call of this class (<c>TenancyEnumerationCallTests</c>): a static or single-server
    /// multi-tenancy answers it from configuration, and so does a one-database tenancy.
    /// </summary>
    private static ValueTask<DatabaseUsage> DescribeAsync(ITenancy tenancy, CancellationToken cancellationToken) =>
        tenancy.DescribeDatabasesAsync(cancellationToken);

    /// <summary>
    /// The identities of the databases a <see cref="StaticMultiTenancy" />'s configuration places <paramref name="tenantId" /> in - one read of
    /// the declaration, counted over every database it declares (a tenant declared in two databases is in two, and Marten itself keeps only
    /// the last), each identity once, ordinally on the tenant and ignoring case on the database as the studio scopes by identity. A descriptor
    /// that names no listed database still counts, under its own identifier, so a declaration the listing cannot place is never mistaken for
    /// a single one. Nothing is connected to and nothing is enumerated (hard rule 14): a static tenancy describes itself from memory.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="tenantId">The tenant, matched exactly.</param>
    /// <param name="databases">What <c>Storage.AllDatabases()</c> has just answered.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async ValueTask<IReadOnlyList<string>> DeclaringDatabasesAsync(
        IDocumentStore store,
        string tenantId,
        IReadOnlyList<IMartenDatabase> databases,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tenantId);
        ArgumentNullException.ThrowIfNull(databases);

        if (store.Options.Tenancy is not StaticMultiTenancy tenancy)
        {
            return [];
        }

        DatabaseUsage usage = await DescribeAsync(tenancy, cancellationToken).ConfigureAwait(false);
        HashSet<string> identities = new(StringComparer.OrdinalIgnoreCase);

        foreach (DatabaseDescriptor descriptor in usage.Databases)
        {
            if (!descriptor.TenantIds.Contains(tenantId, StringComparer.Ordinal))
            {
                continue;
            }

            string identity = descriptor.Identifier;
            foreach (IMartenDatabase database in databases)
            {
                if (DescribesSameDatabase(descriptor, database))
                {
                    identity = database.Id.Identity;
                    break;
                }
            }

            identities.Add(identity);
        }

        return [.. identities.Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Whether <paramref name="tenancy" />'s databases carry tenant lists of their own, reconciled by the
    /// enumeration that handed them out: Marten's <c>MasterTableTenancy</c> and <c>ShardedTenancy</c>.
    /// </summary>
    internal static bool ReadsTenantsFromTheInstance(ITenancy tenancy) =>
        tenancy is MasterTableTenancy or ShardedTenancy;

    /// <summary>
    /// Whether <paramref name="descriptor" /> is about <paramref name="database" />.
    /// </summary>
    /// <remarks>
    /// Not by name. <c>DatabaseDescriptor.Identifier</c> is the logical name the host gave the database
    /// (<c>tenants-a</c>), while <c>IMartenDatabase.Id.Identity</c> is Marten's composed server-and-database
    /// identity (<c>h1!invalid.none</c>) - the two are never equal for a statically multi-tenanted store,
    /// and comparing them was a silent no-match that made every descriptor tier fall through to a query.
    /// The server and database names are the pair both sides really carry.
    /// </remarks>
    private static bool DescribesSameDatabase(DatabaseDescriptor descriptor, IMartenDatabase database)
    {
        return (string.Equals(descriptor.ServerName, database.Id.Server, StringComparison.OrdinalIgnoreCase)
                && string.Equals(descriptor.DatabaseName, database.Id.Name, StringComparison.OrdinalIgnoreCase))
            || string.Equals(descriptor.Identifier, database.Id.Identity, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// One bounded read over every tenanted table that exists, de-duplicated by the database.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tables are filtered first (<see cref="TenantIdQueries.ExistingTables" />, on the same connection and under the same command timeout),
    /// because under <c>AutoCreate</c> a table exists only after its first use and one missing relation fails a whole union (#215). None of
    /// the candidates existing is an empty, complete list of source <see cref="TenantListSource.Queried" />: "no tenant yet", which refuses
    /// every typed tenant. More than <see cref="MaxTenantedTablesQueried" /> that exist, and the first of them are read and the list is marked
    /// truncated.
    /// </para>
    /// <para>
    /// Each branch is capped at <see cref="MaxListedTenants" /> + 1 rows of its own, so the union can
    /// never carry more than the number of tables times that however large the tables are, and the whole
    /// statement is capped again on the way out - "more than two hundred" is then answerable without
    /// counting. <c>CommandTimeout</c> is the studio's <see cref="MartenOptions.QueryTimeout" />,
    /// because a <c>select distinct</c> over a table with no index on <c>tenant_id</c> is a scan and this
    /// runs behind a page that someone is looking at.
    /// </para>
    /// </remarks>
    private static async ValueTask<TenantList> QueryAsync(
        IReadOnlyList<(string Schema, string Table)> candidates,
        IMartenDatabase database,
        MartenOptions value,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(database, ConnectionUsage.Read);
        await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

        int timeout = (int) Math.Ceiling(value.QueryTimeout.TotalSeconds);

        HashSet<(string Schema, string Table)> existing = await ExistingAsync(connection, candidates, timeout, cancellationToken).ConfigureAwait(false);

        // Filter, then cap: today's order, the tables that exist, the first sixteen of them.
        List<(string Schema, string Table)> present = [.. candidates.Where(existing.Contains)];
        if (present.Count == 0)
        {
            return new TenantList([], IsTruncated: false, TenantListSource.Queried);
        }

        bool tablesCapped = present.Count > MaxTenantedTablesQueried;
        if (tablesCapped)
        {
            present.RemoveRange(MaxTenantedTablesQueried, present.Count - MaxTenantedTablesQueried);
        }

        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText = TenantIdQueries.DistinctTenantIds(present, MaxListedTenants);
        command.CommandTimeout = timeout;

        List<string> ids = [];
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
                {
                    ids.Add(reader.GetString(0));
                }
            }
        }

        bool truncated = ids.Count > MaxListedTenants;
        if (truncated)
        {
            ids.RemoveRange(MaxListedTenants, ids.Count - MaxListedTenants);
        }

        return new TenantList(ids, truncated || tablesCapped, TenantListSource.Queried);
    }

    /// <summary>The candidates that exist as ordinary or partitioned tables, by one read of the catalog.</summary>
    private static async ValueTask<HashSet<(string Schema, string Table)>> ExistingAsync(
        NpgsqlConnection connection,
        IReadOnlyList<(string Schema, string Table)> candidates,
        int commandTimeout,
        CancellationToken cancellationToken)
    {
        ExistingTablesQuery query = TenantIdQueries.ExistingTables(candidates);

        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText = query.Sql;
        command.CommandTimeout = commandTimeout;
        command.Parameters.Add(new NpgsqlParameter(TenantIdQueries.SchemasParameter, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = query.Schemas });
        command.Parameters.Add(new NpgsqlParameter(TenantIdQueries.TablesParameter, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = query.Tables });

        HashSet<(string Schema, string Table)> existing = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            existing.Add((reader.GetString(0), reader.GetString(1)));
        }

        return existing;
    }

    /// <inheritdoc cref="TenantList.IsAcceptable" />
    public static bool IsAcceptable(TenantList tenants, string? tenantId) => TenantList.IsAcceptable(tenants, tenantId);
}
