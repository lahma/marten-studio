using DataStudio.Database.Services;
using DataStudio.Database.Services.Live;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Services;

using Marten.Storage;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

namespace DataStudio.Marten.Services.Projections;

/// <summary>
/// The parked identities of a Marten 10 store (marten#6003): what the projections page counts and the parked identities page lists, read from <c>mt_parked_identities</c> and never written.
/// </summary>
/// <remarks>
/// <para>
/// <b>A plain read under the store policy,</b> as the dead-letter list is, which shows exception text the same way: the scope resolves on every call (store, database and tenant), no
/// capability gates it and nothing is audited. Replaying or discarding an identity is a write and a decision of its own, and is not here.
/// </para>
/// <para>
/// <b>Never Marten's own read, and never a creating one</b> (hard rule 14): the table is probed in the catalog first, and a database whose event schema has none is
/// <see cref="ParkedAvailability.NotCreated" />, an expected state that is logged at nothing above Debug. A tenant-pinned scope sees only its own tenant's identities, on the resolved database (hard rule 15),
/// and the counts are the list's own, never <c>mt_event_progression.parked_count</c>, which is store-wide.
/// </para>
/// </remarks>
internal sealed class ParkedIdentityDataService : IParkedIdentityDataService
{
    private readonly StudioScopeResolver resolver;
    private readonly StudioSnapshotCache cache;
    private readonly IOptions<MartenOptions> options;
    private readonly StudioLogThrottle throttle;
    private readonly ILogger<ParkedIdentityDataService> logger;

    public ParkedIdentityDataService(
        StudioScopeResolver resolver,
        StudioSnapshotCache cache,
        IOptions<MartenOptions> options,
        StudioLogThrottle throttle,
        ILogger<ParkedIdentityDataService> logger)
    {
        this.resolver = resolver;
        this.cache = cache;
        this.options = options;
        this.throttle = throttle;
        this.logger = logger;
    }

    private TimeSpan CommandTimeout => options.Value.QueryTimeout;

    /// <inheritdoc />
    public bool Lists => true;

    /// <summary>
    /// How a pinned scope is narrowed, or that it cannot be.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No tenant pinned: the database's rows, whole. A tenant pinned on a store whose events are conjoined: <c>tenant_id = @tenant</c>, because Marten writes each identity's own tenant there.
    /// </para>
    /// <para>
    /// On a store whose events are not conjoined (a database per tenant, or one database for a few), Marten writes its default tenant id, <c>*DEFAULT*</c>, whichever tenant the failing event was
    /// appended in (read live, <c>ParkedIdentitiesPerDatabaseLiveTests</c>), so the column says nothing about the tenant. The resolved database is then the only thing that can stand for the tenant, and
    /// only when it is <em>exclusively</em> that tenant's - the module's one rule for that (<see cref="DatabaseReach.IsExclusivelyTenantsAsync" />): not a pooled shard, not a default database an untenanted session can reach (Marten refuses every one under <c>DefaultTenantUsageEnabled = false</c>, which <c>MultiTenantedDatabases</c> sets, so a static tenancy's first database qualifies), not one of
    /// two rows over one physical database, and listing exactly the pinned tenant after the tenancy is reconciled. Then no filter is needed and the scope is the database's. Anywhere else the rows cannot
    /// be told apart for one tenant, nothing is read, and the answer is <see cref="ParkedAvailability.NotAttributable" />: a pinned visitor is told so, and learns nothing of anyone else's failures.
    /// </para>
    /// </remarks>
    /// <param name="resolved">The scope as it resolved.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    internal static async Task<(bool Attributable, string? TenantFilter)> AttributionAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        if (resolved.TenantId is not { Length: > 0 } tenant)
        {
            return (true, null);
        }

        if (resolved.Store.Options.Events.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined)
        {
            return (true, tenant);
        }

        return await DatabaseReach.IsExclusivelyTenantsAsync(resolved.Store, resolved.Database, tenant, cancellationToken).ConfigureAwait(false)
            ? (true, null)
            : (false, null);
    }

    /// <summary>
    /// Each projection the store registers, with the version it registers it at: the only versions whose parked identities are counted and listed. An older version's leftover rows stay in the
    /// table until Marten ejects that version, and a projection no longer registered has none that is current.
    /// </summary>
    /// <param name="store">The store.</param>
    internal static IReadOnlyList<(string Name, int Version)> CurrentVersionsOf(global::Marten.IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return
        [
            .. ProjectionDataService.RegisteredProjectionsOf(store)
                .Select(static x => (x.Name, Version: (int) x.Version))
                .Distinct(),
        ];
    }

    /// <inheritdoc />
    public async Task<ParkedCounts> GetCountsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            // The read is shared between circuits for the cache's time to live, keyed by the database and the tenant it is narrowed to (a pinned visitor must never be handed the whole database's).
            return await cache
                .GetAsync(
                    resolved.Registration.Key + "|" + resolved.Database.Id.Identity + "|" + (resolved.TenantId ?? string.Empty) + "|parked-counts",
                    token => ReadCountsAsync(resolved, token),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ParkedCounts.Failed(Describe(scope, exception, "count the parked identities"));
        }
    }

    /// <inheritdoc />
    public async Task<ParkedIdentityPage> ListAsync(StudioScope scope, ParkedIdentityQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            string schema = resolved.Store.Options.Events.DatabaseSchemaName;

            // Before any connection: a pinned scope that cannot be told apart reads nothing.
            (bool attributable, string? tenantFilter) = await AttributionAsync(resolved, cancellationToken).ConfigureAwait(false);
            if (!attributable)
            {
                return ParkedIdentityPage.NotAttributable;
            }

            await using NpgsqlConnection connection = await OpenAsync(resolved, cancellationToken).ConfigureAwait(false);

            if (!await TableExistsAsync(connection, schema, cancellationToken).ConfigureAwait(false))
            {
                return ParkedIdentityPage.NotCreated;
            }

            int pageSize = Math.Clamp(query.PageSize, 1, ParkedIdentityLimits.MaxPageSize);

            // Only the current version of a projection the store registers: anything else is an older version's leftover, or a projection that is gone.
            (string Name, int Version) registered = CurrentVersionsOf(resolved.Store).FirstOrDefault(x => string.Equals(x.Name, query.ProjectionName, StringComparison.Ordinal));
            if (registered.Name is null)
            {
                return new ParkedIdentityPage(ParkedAvailability.Available, [], false);
            }

            await using NpgsqlCommand command = ParkedIdentityQueries.BuildPage(schema, query, tenantFilter, registered.Version, CommandTimeout);
            command.Connection = connection;

            List<ParkedIdentityRow> rows = [];

            await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    rows.Add(ParkedIdentityQueries.ReadRow(reader));
                }
            }

            // One row more than the page was asked for: "is there another page" without a count.
            bool hasMore = rows.Count > pageSize;
            if (hasMore)
            {
                rows.RemoveRange(pageSize, rows.Count - pageSize);
            }

            // A place at or beyond the end finds nothing, and the page then needs to know where the last page starts to link back to it: asked only then.
            int? lastPage = null;
            if (rows.Count == 0 && query.Offset > 0)
            {
                await using NpgsqlCommand count = ParkedIdentityQueries.BuildListCount(schema, query, tenantFilter, registered.Version, CommandTimeout);
                count.Connection = connection;

                long total = Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (total > 0)
                {
                    lastPage = (int) ((total - 1) / pageSize * pageSize);
                }
            }

            return new ParkedIdentityPage(ParkedAvailability.Available, rows, hasMore, LastPageOffset: lastPage);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ParkedIdentityPage.Failed(Describe(scope, exception, "list the parked identities"));
        }
    }

    private async Task<ParkedCounts> ReadCountsAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        string schema = resolved.Store.Options.Events.DatabaseSchemaName;

        (bool attributable, string? tenantFilter) = await AttributionAsync(resolved, cancellationToken).ConfigureAwait(false);
        if (!attributable)
        {
            return ParkedCounts.NotAttributable;
        }

        await using NpgsqlConnection connection = await OpenAsync(resolved, cancellationToken).ConfigureAwait(false);

        if (!await TableExistsAsync(connection, schema, cancellationToken).ConfigureAwait(false))
        {
            return ParkedCounts.NotCreated;
        }

        await using NpgsqlCommand command = ParkedIdentityQueries.BuildCounts(schema, tenantFilter, CurrentVersionsOf(resolved.Store), CommandTimeout);
        command.Connection = connection;

        List<ParkedCount> rows = [];

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(ParkedIdentityQueries.ReadCount(reader));
        }

        return Capped(rows);
    }

    /// <summary>
    /// The counts of the groups read: at most <see cref="ParkedIdentityQueries.MaxGroups" /> of them, and <see cref="ParkedCounts.Truncated" /> when the statement's one extra group came back, so a cut is
    /// said and never mistaken for "nothing parked" on the projections it cut off.
    /// </summary>
    /// <param name="rows">The groups the statement returned, at most one more than the cap.</param>
    internal static ParkedCounts Capped(List<ParkedCount> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        bool truncated = rows.Count > ParkedIdentityQueries.MaxGroups;
        if (truncated)
        {
            rows.RemoveRange(ParkedIdentityQueries.MaxGroups, rows.Count - ParkedIdentityQueries.MaxGroups);
        }

        return new ParkedCounts(ParkedAvailability.Available, rows) { Truncated = truncated };
    }

    /// <summary>Whether the table is there: asked of the catalog on every read, because a probe cached across a migration would hide a list that now exists.</summary>
    private async Task<bool> TableExistsAsync(NpgsqlConnection connection, string schema, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand probe = ParkedIdentityQueries.BuildTableProbe(schema, CommandTimeout);
        probe.Connection = connection;

        return await probe.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<NpgsqlConnection> OpenAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);

        try
        {
            await PostgresFailure.OpenAsync(connection, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>A failure as a value for the page, and as one log line at the level the failure deserves (a timeout or a stale link at Debug, the rest a throttled warning).</summary>
    private EventDataError Describe(StudioScope scope, Exception exception, string what)
    {
        switch (exception)
        {
            case StudioNotAuthorizedException:
                // Deliberately says nothing about what is behind the refusal (D5).
                return new EventDataError("Not authorized for this store, database or tenant.", null, false);
            case StudioStoreUnavailableException unavailable:
                return new EventDataError(unavailable.Reason, null, true);
        }

        string? sqlState = (exception as PostgresException)?.SqlState;
        LogLevel level = Services.Events.EventDataService.IsExpectedReadFailure(exception)
            ? LogLevel.Debug
            : throttle.WarningOrDebug("ParkedIdentityDataService." + what, scope.StoreKey, scope.DatabaseId, StudioLogThrottle.KindOf(exception));

        if (logger.IsEnabled(level))
        {
            logger.EventReadFailed(level, exception, what, StudioLogValue.Cap(scope.StoreKey), StudioLogValue.Cap(scope.DatabaseId), sqlState);
        }

        return exception switch
        {
            PostgresException postgres => new EventDataError(postgres.MessageText, postgres.SqlState, EventDataError.IsRetryable(postgres.SqlState)),
            NpgsqlException => new EventDataError(exception.Message, null, true),
            _ => new EventDataError(exception.Message, null, false),
        };
    }
}
