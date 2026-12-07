using JasperFx.Descriptors;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;
using JasperFx.MultiTenancy;

using Marten;
using Marten.Storage;

using Weasel.Core.MultiTenancy;

namespace DataStudio.Marten.Services;

/// <summary>
/// How far an operation reaches, which is what it has to be authorized for - as opposed to what the URL
/// it was asked from names.
/// </summary>
/// <remarks>
/// <para>
/// A tenant in the scope selector narrows what the studio <em>reads</em>. It narrows almost nothing the
/// daemon or the SQL console <em>does</em>. Verified against Marten 9.31 and the JasperFx.Events 2.60 it
/// brings:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <c>AdvanceHighWaterMarkToLatestAsync(tenantId)</c> and <c>TryCorrectProgressInDatabaseAsync(tenantId)</c>
/// find the tenant's database and build a <c>HighWaterDetector</c> over it with no tenant: the first
/// marks the store-global <c>HighWaterMark</c> row, the second rewrites every row of
/// <c>mt_event_progression</c> with no <c>where</c> on a tenant. Both reach every tenant stored in that
/// database.
/// </description></item>
/// <item><description>
/// <c>RebuildProjectionAsync(name, timeout, token)</c> tears the projection's storage down for the whole
/// database (<c>TeardownExistingProjectionStateAsync(Database, name)</c>) and replays every event in it.
/// </description></item>
/// <item><description>
/// <c>RestartHighWaterAgentAsync</c> restarts the database's high-water agent - or, under per-tenant
/// partitioning, every tenant's.
/// </description></item>
/// <item><description>
/// <c>StartAgentAsync(name)</c> and <c>StopAgentAsync(name)</c> act on the one agent the shard name
/// names. That is one tenant's only when the name carries a tenant (<c>{Name}:{ShardKey}:{tenant}</c>,
/// the per-tenant partitioning form) and is not itself a shard the store registers
/// (<see cref="TenantOfShard(IDocumentStore, string)" />); a store-global shard processes every tenant's
/// events, and a name with no colon at all starts every shard of the projection.
/// </description></item>
/// <item><description>
/// <c>RewindSubscriptionAsync(name, token, floor)</c> - the dead-letter page's "Rewind subscription" -
/// stops every agent of the subscription in the daemon's database, then
/// <c>IEventStore.RewindSubscriptionProgressAsync</c> opens a session with <c>AllowAnyTenant = true</c>,
/// rewrites <em>every</em> shard's progression row of that projection and runs
/// <c>DeleteWhere&lt;DeadLetterEvent&gt;(ProjectionName == name &amp;&amp; EventSequence &gt;= floor)</c>
/// with no tenant, and the agents restart from the floor (<c>DocumentStore.EventStore.cs</c> and
/// <c>JasperFxAsyncDaemon.RewindSubscriptionAsync</c>). A visitor allowed only <c>acme</c> who rewound a
/// conjoined subscription deleted <c>globex</c>'s dead letters and re-applied <c>globex</c>'s poison
/// event - live-proven by the DB-0-fix-2 review. The one exception is the per-tenant overload under
/// <c>UseTenantPartitionedEvents</c>, from Marten 9.51 with JasperFx 2.91 (#5700, jasperfx#1025): it stops only that
/// tenant's agents, rewrites only that tenant's shard rows and deletes only that tenant's dead letters of the shard, so
/// <c>EventDataService.RewindTenantAsync</c> authorizes it as the tenant - and makes it only for an agent the daemon
/// here runs. The store-global form is never made on such a store.
/// </description></item>
/// <item><description>
/// The SQL console runs whatever it is given against the database, and nothing puts a tenant into a
/// statement somebody typed - see <c>QueryService.SqlScope</c>.
/// </description></item>
/// </list>
/// <para>
/// So an operation that reaches a database is authorized as <c>(store, database, null)</c> - "this
/// database as a whole" - and not as the tenant the visitor happened to have selected. The exception is
/// a database that is <em>exclusively</em> that tenant's (<see cref="IsExclusivelyTenantsAsync" />):
/// database-per-tenant, where reaching the database and reaching the tenant are the same thing, and the
/// tenant-scoped question is the equivalent one. The questions themselves are asked by
/// <see cref="DatabaseReachAuthorization" />.
/// </para>
/// </remarks>
internal static class DatabaseReach
{
    /// <summary>
    /// The tenant a shard name belongs to, or <see langword="null" /> when the agent it names processes
    /// more than one tenant's events.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>ShardName.TryParse</c> rather than a suffix: <c>Foo:acme</c>'s trailing segment is a shard key
    /// and <c>Orders:All:acme</c>'s is a tenant, and only parsing tells them apart - the same rule
    /// <c>ProjectionDataService.BelongsToTenant</c> applies to progression rows. A name that does not
    /// parse is not attributable to a tenant, so it reaches the database.
    /// </para>
    /// <para>
    /// <b>But the parse is a guess, and the daemon does not guess.</b> <c>JasperFxAsyncDaemon.StartAgentAsync</c>
    /// looks the name up among the store's registered shards <em>first</em>, by exact identity, and only
    /// parses what it did not find. A projection whose own name holds a colon - <c>Billing:Invoices</c>,
    /// which nothing in Marten or JasperFx refuses - has the store-global identity
    /// <c>Billing:Invoices:All</c>, which <c>TryParse</c> reads as tenant <c>All</c> of projection
    /// <c>Billing</c>. Asked about as "tenant <c>All</c>", a visitor holding exactly that tenant could stop
    /// an agent that processes every tenant's events. So a name that is the identity of a shard the store
    /// registers is store-global, whatever the parse says, and a store whose shards cannot be listed is
    /// answered <see langword="null" /> - the stricter question.
    /// </para>
    /// </remarks>
    /// <param name="store">The store whose registered shards decide what the name is.</param>
    /// <param name="shardName">The name a control was asked for.</param>
    public static string? TenantOfShard(IDocumentStore store, string shardName)
    {
        ArgumentNullException.ThrowIfNull(store);

        return TenantOfShard(shardName, RegisteredShardIdentities(store));
    }

    /// <summary>
    /// <see cref="TenantOfShard(IDocumentStore, string)" /> against a set of registered shard identities,
    /// or against none that could be read.
    /// </summary>
    /// <param name="shardName">The name a control was asked for.</param>
    /// <param name="registeredShardIdentities">
    /// Every shard identity the store registers, compared ordinally as the daemon compares them; or
    /// <see langword="null" /> when they could not be read, which makes every name store-global.
    /// </param>
    internal static string? TenantOfShard(string shardName, IReadOnlySet<string>? registeredShardIdentities)
    {
        if (!ShardName.TryParse(shardName, out ShardName? shard) || shard?.TenantId is not { Length: > 0 } tenantId)
        {
            return null;
        }

        return registeredShardIdentities is null || registeredShardIdentities.Contains(shardName)
            ? null
            : tenantId;
    }

    /// <summary>
    /// Every shard identity the store registers - projections and subscriptions both - or
    /// <see langword="null" /> when they cannot be listed.
    /// </summary>
    /// <remarks>
    /// <c>ProjectionOptions.AllShards()</c> is the list <c>StartAgentAsync</c> searches (through
    /// <c>IEventStore.AllShards()</c>, which <c>DocumentStore</c> implements as exactly that). It is only
    /// reachable on the concrete <see cref="StoreOptions" />, which is what every <see cref="DocumentStore" />
    /// hands out; any other options object falls back to <c>IReadOnlyEventStoreOptions.Projections()</c>,
    /// which lists the projections without the raw subscriptions. Configuration only - no connection.
    /// </remarks>
    internal static HashSet<string>? RegisteredShardIdentities(IDocumentStore store)
    {
        try
        {
            if (store.Options is StoreOptions concrete)
            {
                return concrete.Projections.AllShards().Select(static x => x.Name.Identity).ToHashSet(StringComparer.Ordinal);
            }

            HashSet<string> identities = new(StringComparer.Ordinal);
            foreach (ISubscriptionSource source in store.Options.Events.Projections())
            {
                foreach (ShardName name in source.ShardNames())
                {
                    identities.Add(name.Identity);
                }
            }

            return identities;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether <paramref name="database" /> holds <paramref name="tenantId" />'s data and nobody else's,
    /// so that an operation on the whole database reaches that tenant and no other.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Four conditions, each one a way a database can hold more than its one listed tenant:
    /// </para>
    /// <list type="number">
    /// <item><description>
    /// The tenancy does not pool tenants by design. <c>ShardedTenancy</c> (an <see cref="ITenantDatabasePool" />)
    /// puts many tenants into each shard, conjoined and list-partitioned, and rebuilds each shard's
    /// <c>TenantIds</c> from its <em>active</em> assignments only (<c>where disabled = false</c>, read at
    /// <c>V9.31.0</c>, <c>ShardedTenancy.BuildDatabases</c>) - while a disabled tenant's partitions stay in
    /// the shard, and a progression correction rewrites <c>Name:All:globex</c> as readily as
    /// <c>Name:All:acme</c>. A shard listing only <c>acme</c> is therefore not provably <c>acme</c>'s alone,
    /// and is never treated as such.
    /// </description></item>
    /// <item><description>
    /// It is not the tenancy's default database <em>while an untenanted session can reach it</em> (<c>AsDefault()</c> on a
    /// static multi-tenancy, which is also what the first <c>AddSingleTenantDatabase</c> does): untenanted writes land there beside
    /// the tenant's own. The condition is lifted when all three hold: the tenancy is a static multi-tenancy
    /// (<c>Cardinality == StaticMultiple</c>, whose other tenants have databases of their own); <c>Advanced.DefaultTenantUsageEnabled</c> is
    /// <see langword="false" /> (read now, so a host that turns it on after its tenancy keeps the condition); and the default tenant's
    /// own id is <c>*DEFAULT*</c>, which is what Marten's refusal of an untenanted session catches (<c>SessionOptions.Initialize</c>,
    /// from <c>V10.0.0-rc.5</c>; rc.6 also refuses before it resolves a tenant). Then Marten refuses every untenanted session there unless it was opened with <c>AllowAnyTenant</c>, and what the
    /// database holds is its tenant's. <c>MultiTenantedDatabases</c> turns the flag off itself.
    /// <para>
    /// <b>What the lift widens.</b> A visitor allowed only <c>acme</c> no longer needs the database-wide grant, on <c>acme</c>'s database, to
    /// rebuild, correct, restart and steer projections and agents; to rewind dead letters; to archive or compact streams; or to run LINQ queries
    /// over collections not kept per tenant. The Tenants overview places <c>acme</c> as owning that database and reads its volumes, and its parked
    /// identities are listed to a visitor pinned to it. <b>What it does not:</b> a schema apply, the SQL console and removing an orphaned progression
    /// row always need the database-wide grant.
    /// </para>
    /// <para>
    /// <b>The limits:</b> rows Marten cannot tell apart from the tenant's. Untenanted rows written before the flag was turned off, by a session
    /// opened with <c>AllowAnyTenant</c> (which <c>SessionOptions.ForDatabase</c> sets itself), are not told apart; a bulk insert with no tenant
    /// (<c>BulkInsertAsync</c>, <c>BulkInsertDocumentsAsync</c>, <c>BulkInsertEnlistTransactionAsync</c>, <c>BulkInsertEventsAsync</c>) is refused with the flag off from
    /// <c>V10.0.0-rc.6</c>, the floor, and was not before it. <b>Single-server tenancy</b> has no default database to protect from that version: its <c>Default</c> throws, which
    /// this reads as "no default database" (marten#6244), and it refuses a tenant-less session and a tenant-less bulk insert before it resolves a tenant. Its databases list their tenants
    /// (marten#6245). <b>On a single-server tenancy a database is exclusively a tenant's only when the database's name equals that tenant's id</b> (ordinally, after the store's <c>TenantIdStyle</c>
    /// correction: Marten's default naming, <see cref="IsNamedForItsTenant" />) <b>and it lists that tenant alone</b> (task 5b4v). A database that lists two tenants is neither's, and one a tenant was
    /// mapped to with <c>InDatabaseNamed</c> under another name stays asked as a whole, because a tenant whose id is that name opens the database too, unlisted until it is resolved. The condition is kept for a single database, conjoined or tenant-partitioned,
    /// whose host turned the flag off: every tenant's session writes there. A tenancy with no default - <c>MasterTableTenancy</c> and
    /// <c>ShardedTenancy</c> throw from <c>Default</c> - has none to be.
    /// </para>
    /// </description></item>
    /// <item><description>
    /// Its <c>TenantIds</c> are exactly <c>[tenantId]</c>, compared after
    /// <c>TenantIdStyle.MaybeCorrectTenantId</c> - which is how every tenancy stores them - and read
    /// <em>after</em> <c>AllDatabases()</c> has run, because that call is what reconciles a dynamic
    /// tenancy's lists: read before it, the list is whatever the previous caller left. A conjoined single
    /// database lists none; a static database with several tenants lists them all.
    /// </description></item>
    /// <item><description>
    /// No other database of the store is the same physical database. <c>MasterTableTenancy</c> builds one
    /// <c>MartenDatabase</c> per tenant row, each listing only its own tenant; two rows with the same
    /// connection string are two objects over one database, and a correction through either writes the
    /// progression table both of them read. Compared by <c>DatabaseId.Identity</c>, the studio's own key.
    /// </description></item>
    /// </list>
    /// <para>
    /// Anything that cannot be answered is answered <see langword="false" />, which asks the stricter
    /// question: not knowing how far an operation reaches is not a reason to authorize less of it. Nothing
    /// here asks the tenancy for a tenant (<c>GetTenantAsync</c>), which on a dynamic tenancy provisions one
    /// - see <see cref="FindTenantDatabaseAsync" />.
    /// </para>
    /// </remarks>
    public static async Task<bool> IsExclusivelyTenantsAsync(
        IDocumentStore store,
        IMartenDatabase database,
        string tenantId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        try
        {
            if (IsPooledByDesign(store.Options.Tenancy) || IsDefaultDatabase(store, database))
            {
                return false;
            }

            IReadOnlyList<IMartenDatabase> databases = await store.Storage.AllDatabases().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // After the refresh, never before it: the list is what AllDatabases() just reconciled.
            return IsExclusivelyTenants(store, database, tenantId, databases);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// <see cref="IsExclusivelyTenantsAsync" />'s four conditions, asked of a list of databases the caller already holds (1.2): the
    /// Tenants overview places every row of a page with the enumeration the scope's resolution has just made, and enumerates nothing
    /// of its own.
    /// </summary>
    /// <remarks>
    /// <paramref name="listed" /> must be what <c>AllDatabases()</c> answered for this request - the call that reconciles a dynamic
    /// tenancy's tenant lists - and is read here, never refreshed. A list that is empty stands for "no other database"; anything
    /// that cannot be answered is <see langword="false" />, the stricter question.
    /// </remarks>
    /// <param name="store">The store.</param>
    /// <param name="database">The database a tenant is placed in.</param>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="listed">Every database the store's enumeration listed, twins of <paramref name="database" /> included.</param>
    public static bool IsExclusivelyTenants(
        IDocumentStore store,
        IMartenDatabase database,
        string tenantId,
        IReadOnlyList<IMartenDatabase> listed)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(listed);

        try
        {
            if (IsPooledByDesign(store.Options.Tenancy) || IsDefaultDatabase(store, database))
            {
                return false;
            }

            string corrected = store.Options.TenantIdStyle.MaybeCorrectTenantId(tenantId);

            if (!HoldsOnly(database, corrected) || !IsNamedForItsTenant(store, database, corrected))
            {
                return false;
            }

            foreach (IMartenDatabase other in listed)
            {
                if (!ReferenceEquals(other, database)
                    && string.Equals(other.Id.Identity, database.Id.Identity, StringComparison.OrdinalIgnoreCase)
                    && !HoldsOnly(other, corrected))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether <paramref name="tenancy" /> puts several tenants into one database by design, so that no
    /// database of it is ever one tenant's alone.
    /// </summary>
    /// <remarks>
    /// <c>ShardedTenancy</c> is the one Marten 9.31 ships, and <see cref="ITenantDatabasePool" /> is the
    /// Weasel interface it implements to be a pool - named as well, so a pool that is not Marten's own
    /// class is treated the same way.
    /// </remarks>
    internal static bool IsPooledByDesign(ITenancy tenancy) =>
        tenancy is ShardedTenancy or ITenantDatabasePool;

    /// <summary>
    /// The database Marten's tenant overloads would reach for <paramref name="tenantId" />, found without
    /// provisioning anything - or <see langword="null" /> when no database the store lists holds that
    /// tenant yet.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>On a dynamic tenancy, finding a tenant creates one.</b> <c>ShardedTenancy.GetTenantAsync</c> for a
    /// tenant it has not assigned runs <c>findOrAssignTenantDatabaseAsync</c> - an assignment row, and the
    /// tenant's partitions and sequences as DDL; <c>SingleServerMultiTenancy.GetTenantAsync</c> for a tenant
    /// it was not configured with creates a database named after it (read at <c>V9.31.0</c>). The studio
    /// accepts a tenant from <c>KnownTenantIds</c> or a truncated discovery list for any database, so a
    /// visitor could name one that is not provisioned yet - and the progression correction's own
    /// <c>TenantDatabaseAsync</c> used to call <c>GetTenantAsync</c> with it <em>before</em> the
    /// whole-database authorization, which is DDL on behalf of a request that was then refused.
    /// </para>
    /// <para>
    /// So on a tenancy whose cardinality is <c>DynamicMultiple</c> - or that cannot say - the tenant has to
    /// be <em>present</em> first: listed in the <c>TenantIds</c> of a database <c>AllDatabases()</c> answers
    /// (sharded and master-table tenancies fill those), or in a database descriptor
    /// <c>DescribeDatabasesAsync</c> answers (single-server tenancy fills its databases' lists from Marten 10.0.0-rc.6, and did not before: its
    /// descriptors carry the configured map as well). Both calls run <c>BuildDatabases()</c>, which the resolver has already
    /// run for this request; neither asks for a tenant by name. Only a present tenant is then asked for,
    /// through the same two calls <c>AdvancedOperations</c> makes -
    /// <c>TenantIdStyle.MaybeCorrectTenantId</c>, then <c>Tenancy.GetTenantAsync</c> - which for a present
    /// tenant is a lookup, so the database authorized is the database the correction then writes to. A
    /// static or single-database tenancy never provisions from <c>GetTenantAsync</c>, and is asked
    /// directly.
    /// </para>
    /// <para>
    /// Known limit: a tenant disabled between this check and Marten's own <c>GetTenantAsync</c> a moment
    /// later is the tenancy's to handle; the window is one call wide.
    /// </para>
    /// </remarks>
    public static async Task<IMartenDatabase?> FindTenantDatabaseAsync(
        IDocumentStore store,
        string tenantId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        ITenancy tenancy = store.Options.Tenancy;
        string corrected = store.Options.TenantIdStyle.MaybeCorrectTenantId(tenantId);

        if (!MayProvisionOnLookup(tenancy)
            || await IsPresentAsync(store, tenancy, corrected, cancellationToken).ConfigureAwait(false))
        {
            Tenant tenant = await tenancy.GetTenantAsync(corrected).ConfigureAwait(false);
            return tenant.Database;
        }

        return null;
    }

    /// <summary>
    /// Whether asking <paramref name="tenancy" /> for a tenant it does not have may create one.
    /// </summary>
    /// <remarks>
    /// <c>Single</c> (<c>DefaultTenancy</c>, the tenant-partitioned single database) answers every tenant
    /// with its one database, and <c>StaticMultiple</c> throws <c>UnknownTenantIdException</c> for one it
    /// was not configured with; neither creates anything. Every <c>DynamicMultiple</c> tenancy may, and a
    /// tenancy that cannot say is treated as one that may.
    /// </remarks>
    private static bool MayProvisionOnLookup(ITenancy tenancy)
    {
        try
        {
            return tenancy.Cardinality is not (DatabaseCardinality.Single or DatabaseCardinality.StaticMultiple);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return true;
        }
    }

    /// <summary>Whether a database the store already knows holds <paramref name="corrected" />.</summary>
    private static async Task<bool> IsPresentAsync(
        IDocumentStore store,
        ITenancy tenancy,
        string corrected,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<IMartenDatabase> databases = await store.Storage.AllDatabases().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        foreach (IMartenDatabase database in databases)
        {
            if (Lists(database.TenantIds, corrected))
            {
                return true;
            }
        }

        DatabaseUsage usage = await tenancy.DescribeDatabasesAsync(cancellationToken).ConfigureAwait(false);

        if (usage.MainDatabase is { } main && Lists(main.TenantIds, corrected))
        {
            return true;
        }

        foreach (DatabaseDescriptor descriptor in usage.Databases)
        {
            if (Lists(descriptor.TenantIds, corrected))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a tenant list - copied first, since a tenancy may reconcile it on another thread - holds the id.</summary>
    private static bool Lists(IEnumerable<string> tenantIds, string tenantId)
    {
        string[] tenants = [.. tenantIds];
        return tenants.Contains(tenantId, StringComparer.Ordinal);
    }

    /// <summary>
    /// On a single-server tenancy, whether the database is named for the tenant: Marten's default naming, where a tenant that no <c>InDatabaseNamed</c> mapped has a database named
    /// by its id. Any other tenancy has no such rule and answers <see langword="true" />.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> At <c>V10.0.0-rc.6</c> a tenant id in no mapping falls back to a database of the same name (<c>SingleServerMultiTenancy.databaseNameFor</c>, <c>SingleServerMultiTenancy.cs:176-179</c>),
    /// and tenant resolution never checks whether that name is a database another tenant was mapped to (<c>GetTenant</c> and <c>GetTenantAsync</c>, <c>:134-174</c>; only <c>FindOrCreateDatabase</c> does,
    /// <c>:200-218</c>). So with <c>WithTenants("x").InDatabaseNamed("db1")</c> a session for tenant <c>db1</c> writes into <c>db1</c>, and a fresh process lists it as <c>x</c>'s alone until something
    /// resolves <c>db1</c>. A database whose name is its tenant's id can be reached, unlisted, only by that tenant: a tenant mapped to it is listed when the database is built (<c>:354-365</c>), and any
    /// other id has a database of its own. One mapped with <c>InDatabaseNamed</c> to another name stays asked as a whole, as every release up to 3.0.0-preview.6 asked all of them.
    /// </para>
    /// <para>
    /// <b>The name</b> is the database's own, read from the database Marten built: <c>IMartenDatabase.Id.Name</c>, the <c>Database</c> of the connection string the database opens (Weasel
    /// <c>PostgresqlDatabase.cs:39</c> and <c>:49</c>, v10.0.0), which Weasel's <c>SingleServerDatabaseCollection</c> sets to the name it was asked for (<c>Migrations/SingleServerDatabaseCollection.cs:219-221</c>, the
    /// name Marten passes as the database's identifier, <c>SingleServerMultiTenancy.cs:356</c>). Names are case-exact end to end (Weasel creates, looks up and caches by the exact name), so the comparison is
    /// ordinal against the tenant id after <c>TenantIdStyle</c>'s correction. A name that cannot be read, or an empty one, answers <see langword="false" />: not knowing is the stricter question.
    /// </para>
    /// </remarks>
    internal static bool IsNamedForItsTenant(IDocumentStore store, IMartenDatabase database, string correctedTenantId)
    {
        if (store.Options.Tenancy is not ISingleServerMultiTenancy)
        {
            return true;
        }

        try
        {
            string? name = database.Id?.Name;
            return !string.IsNullOrEmpty(name) && string.Equals(name, correctedTenantId, StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Whether a database lists exactly one tenant, and it is this one.</summary>
    /// <remarks>
    /// Copied before it is read: a sharded tenancy reconciles its databases' tenant lists whenever it
    /// rebuilds them, from whichever thread asked.
    /// </remarks>
    private static bool HoldsOnly(IMartenDatabase database, string tenantId)
    {
        string[] tenants = [.. database.TenantIds];
        return tenants is [string only] && string.Equals(only, tenantId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="database" /> is where the tenancy's default tenant lives <em>and an untenanted session can reach it</em>.
    /// </summary>
    /// <remarks>
    /// Read at decision time, from the configuration alone (no connection, no enumeration): the default tenant is a
    /// <c>Tenant</c> with a database, and <c>Advanced.DefaultTenantUsageEnabled</c> a flag. Marten's refusal is
    /// <c>SessionOptions.Initialize</c> from <c>V10.0.0-rc.5</c> (rc.6 also refuses before it resolves a tenant): with the flag off, a session whose tenant is null or whose <c>TenantId</c> is
    /// <c>*DEFAULT*</c> throws <c>DefaultTenantUsageDisabledException</c>, unless it was opened with <c>AllowAnyTenant</c>. It is the
    /// default <em>tenant's</em> own id that decides whether the refusal covers the default database: a static tenancy's <c>AsDefault()</c>
    /// builds <c>new Tenant(*DEFAULT*, database)</c>, which it covers; single-server tenancy's <c>Default</c> was, up to <c>V10.0.0-rc.5</c>, its first resolved
    /// tenant, with that tenant's own id, which it never caught; since rc.6 (the floor) it throws <c>NotSupportedException</c>, caught below as "no default database": nothing to protect (task 5b4v).
    /// </remarks>
    private static bool IsDefaultDatabase(IDocumentStore store, IMartenDatabase database)
    {
        Tenant? defaultTenant;

        try
        {
            defaultTenant = store.Options.Tenancy.Default;
        }
        catch (NotSupportedException)
        {
            // MasterTableTenancy and ShardedTenancy have no default tenant, by design.
            return false;
        }

        IMartenDatabase? defaultDatabase = defaultTenant?.Database;

        if (defaultDatabase is null
            || !(ReferenceEquals(defaultDatabase, database)
                || string.Equals(defaultDatabase.Id.Identity, database.Id.Identity, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // Lifted only on a static multi-tenancy, whose default is one tenant's database and whose other tenants have databases of their own. A single
        // database - conjoined, tenant-partitioned - is where every tenant's session writes, whatever the flag says.
        if (store.Options.Tenancy.Cardinality != DatabaseCardinality.StaticMultiple)
        {
            return true;
        }

        // Marten refuses every untenanted session here: nothing untenanted lands in this database through a session, so it is a tenant's.
        return store.Options.Advanced.DefaultTenantUsageEnabled
            || !string.Equals(defaultTenant!.TenantId, global::JasperFx.StorageConstants.DefaultTenantId, StringComparison.Ordinal);
    }
}
