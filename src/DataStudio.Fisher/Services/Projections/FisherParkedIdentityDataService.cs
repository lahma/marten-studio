using Fisher;

using JasperFx.MultiTenancy;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Live;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// The parked identities of a Fisher store (fisher#652): what the projections page counts and the parked identities page lists, read from <c>fi_parked_identities</c> and never written.
/// </summary>
/// <remarks>
/// <para>
/// <b>A plain read under the store policy,</b> as the dead-letter list is, which shows exception text the same way: the scope resolves on every call (store, file and tenant), no capability gates
/// it and nothing is audited. Replaying or discarding an identity is a write and a decision of its own, and Fisher 2.0.0-rc.4's operations for it are not the studio's.
/// </para>
/// <para>
/// <b>Never Fisher's own read, and never a creating one</b> (D54): the file's catalog says whether the table is there (<see cref="FisherParkedIdentityQueries.Usable" />), and a file without
/// it is <see cref="ParkedAvailability.NotCreated" />, an expected state that is logged at nothing above Debug. The statements run on the SQLite module's read-only connection, and the counts
/// are the list's own, never <c>fi_event_progression.parked_count</c>, which is store-wide.
/// </para>
/// </remarks>
internal sealed class FisherParkedIdentityDataService : IParkedIdentityDataService
{
    private readonly FisherScope scopes;
    private readonly FisherReadSession reads;
    private readonly StudioSnapshotCache cache;
    private readonly ILogger<FisherParkedIdentityDataService> logger;

    /// <param name="scopes">The typed resolver: the store policy, on every call.</param>
    /// <param name="reads">The guarded read.</param>
    /// <param name="cache">The single-flight snapshot cache the counts are shared through.</param>
    /// <param name="logger">The log.</param>
    public FisherParkedIdentityDataService(FisherScope scopes, FisherReadSession reads, StudioSnapshotCache cache, ILogger<FisherParkedIdentityDataService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(logger);

        this.scopes = scopes;
        this.reads = reads;
        this.cache = cache;
        this.logger = logger;
    }

    /// <inheritdoc />
    public bool Lists => true;

    /// <summary>
    /// How a pinned scope is narrowed, or that it cannot be.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No tenant pinned: the file's rows, whole. A tenant pinned on a store whose events are conjoined: <c>tenant_id = $tenant</c>, because the daemon writes each identity's own tenant there.
    /// </para>
    /// <para>
    /// On a store whose events are not conjoined (a file per tenant, or one file for a few), the daemon writes the default tenant id, <c>*DEFAULT*</c>, whichever tenant the failing event was
    /// appended for (read live, <c>FisherParkedIdentityDataServiceTests</c>), so the column says nothing about the tenant. The resolved file is then the only thing that can stand for the tenant,
    /// and only when it is <em>exclusively</em> that tenant's - the module's one rule for that (<see cref="FisherReach.IsExclusivelyTenants" />): a store with a file per tenant, this file not
    /// shared, and listing exactly the pinned tenant. Then no filter is needed and the scope is the file's. Anywhere else the rows cannot be told apart for one tenant, nothing is read, and the
    /// answer is <see cref="ParkedAvailability.NotAttributable" />: a pinned visitor is told so, and learns nothing of anyone else's failures.
    /// </para>
    /// </remarks>
    /// <param name="resolved">The scope as it resolved.</param>
    internal static (bool Attributable, string? TenantFilter) Attribution(FisherResolvedScope resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        if (resolved.TenantId is not { Length: > 0 } tenant)
        {
            return (true, null);
        }

        if (resolved.Store.Options.Events.TenancyStyle == TenancyStyle.Conjoined)
        {
            return (true, tenant);
        }

        return FisherReach.IsExclusivelyTenants(resolved, tenant) ? (true, null) : (false, null);
    }

    /// <summary>
    /// Each projection the store registers, with the version it registers it at: the only versions whose parked identities are counted and listed. An older version's leftover rows stay in the
    /// table until Fisher ejects that version, and a projection no longer registered has none that is current.
    /// </summary>
    /// <param name="store">The store.</param>
    internal static IReadOnlyList<(string Name, int Version)> CurrentVersionsOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return
        [
            .. FisherProjectionModel.RegisteredProjectionsOf(store)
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
            FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            // The read is shared between circuits for the cache's time to live, keyed by the file and the tenant it is narrowed to (a pinned visitor must never be handed the whole file's).
            return await cache
                .GetAsync(
                    resolved.StoreKey + "|" + resolved.File.Identity + "|" + (resolved.TenantId ?? string.Empty) + "|parked-counts",
                    token => ReadCountsAsync(resolved, token),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ParkedCounts.Failed(Describe(exception, "count the parked identities"));
        }
    }

    /// <inheritdoc />
    public async Task<ParkedIdentityPage> ListAsync(StudioScope scope, ParkedIdentityQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            // Before any connection: a pinned scope that cannot be told apart reads nothing.
            (bool attributable, string? tenantFilter) = Attribution(resolved);

            if (!attributable)
            {
                return ParkedIdentityPage.NotAttributable;
            }

            // Only the current version of a projection the store registers: anything else is an older version's leftover, or a projection that is gone.
            (string Name, int Version) registered = CurrentVersionsOf(resolved.Store).FirstOrDefault(x => string.Equals(x.Name, query.ProjectionName, StringComparison.Ordinal));

            return await reads.ReadAsync(
                resolved,
                (connection, schema) => ReadPage(connection, schema, query, tenantFilter, registered),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ParkedIdentityPage.Failed(Describe(exception, "list the parked identities"));
        }
    }

    private static ParkedIdentityPage ReadPage(SqliteConnection connection, FisherSchema schema, ParkedIdentityQuery query, string? tenantFilter, (string Name, int Version) registered)
    {
        if (!FisherParkedIdentityQueries.Usable(schema))
        {
            return ParkedIdentityPage.NotCreated;
        }

        if (registered.Name is null)
        {
            return new ParkedIdentityPage(ParkedAvailability.Available, [], false);
        }

        int pageSize = Math.Clamp(query.PageSize, 1, ParkedIdentityLimits.MaxPageSize);

        FisherStatement statement = FisherParkedIdentityQueries.BuildPage(schema, query, tenantFilter, registered.Version)!;
        List<ParkedIdentityRow> rows = FisherReads.Rows(connection, statement, FisherParkedIdentityQueries.ReadRow);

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
            FisherStatement count = FisherParkedIdentityQueries.BuildListCount(schema, query, tenantFilter, registered.Version)!;

            if (FisherReads.Scalar(connection, count) is long total && total > 0)
            {
                lastPage = (int) ((total - 1) / pageSize * pageSize);
            }
        }

        return new ParkedIdentityPage(ParkedAvailability.Available, rows, hasMore, LastPageOffset: lastPage);
    }

    private Task<ParkedCounts> ReadCountsAsync(FisherResolvedScope resolved, CancellationToken cancellationToken)
    {
        (bool attributable, string? tenantFilter) = Attribution(resolved);

        if (!attributable)
        {
            return Task.FromResult(ParkedCounts.NotAttributable);
        }

        IReadOnlyList<(string Name, int Version)> current = CurrentVersionsOf(resolved.Store);

        return reads.ReadAsync(
            resolved,
            (connection, schema) =>
            {
                if (!FisherParkedIdentityQueries.Usable(schema))
                {
                    return ParkedCounts.NotCreated;
                }

                FisherStatement statement = FisherParkedIdentityQueries.BuildCounts(schema, tenantFilter, current)!;

                return Capped(FisherReads.Rows(connection, statement, FisherParkedIdentityQueries.ReadCount));
            },
            cancellationToken);
    }

    /// <summary>
    /// The counts of the groups read: at most <see cref="FisherParkedIdentityQueries.MaxGroups" /> of them, and <see cref="ParkedCounts.Truncated" /> when the statement's one extra group came back, so a cut is
    /// said and never mistaken for "nothing parked" on the projections it cut off.
    /// </summary>
    /// <param name="rows">The groups the statement returned, at most one more than the cap.</param>
    internal static ParkedCounts Capped(List<ParkedCount> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        bool truncated = rows.Count > FisherParkedIdentityQueries.MaxGroups;

        if (truncated)
        {
            rows.RemoveRange(FisherParkedIdentityQueries.MaxGroups, rows.Count - FisherParkedIdentityQueries.MaxGroups);
        }

        return new ParkedCounts(ParkedAvailability.Available, rows) { Truncated = truncated };
    }

    /// <summary>A failure as a value for the page, and as a line at Debug: a refusal says nothing of what is behind it (D5), and the rest is the failure's own words.</summary>
    private EventDataError Describe(Exception exception, string what)
    {
        switch (exception)
        {
            case StudioNotAuthorizedException:
                return new EventDataError(FisherWords.EventsNotAuthorized, null, false);

            case StudioStoreUnavailableException unavailable:
                return new EventDataError(unavailable.Reason, null, true);

            case StudioSourceTimeoutException timeout:
                return new EventDataError(timeout.Message, null, true);

            case KeyNotFoundException notFound:
                // An expected state, in words the studio wrote: shown, not logged.
                return new EventDataError(notFound.Message, null, false);

            default:
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug(exception, "Data Studio could not {What}", what);
                }

                return new EventDataError(exception.Message, null, exception is SqliteException);
        }
    }
}
