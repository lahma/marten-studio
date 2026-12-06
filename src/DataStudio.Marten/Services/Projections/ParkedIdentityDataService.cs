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

            await using NpgsqlConnection connection = await OpenAsync(resolved, cancellationToken).ConfigureAwait(false);

            if (!await TableExistsAsync(connection, schema, cancellationToken).ConfigureAwait(false))
            {
                return ParkedIdentityPage.NotCreated;
            }

            int pageSize = Math.Clamp(query.PageSize, 1, ParkedIdentityLimits.MaxPageSize);

            await using NpgsqlCommand command = ParkedIdentityQueries.BuildPage(schema, query, resolved.TenantId, CommandTimeout);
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

            return new ParkedIdentityPage(ParkedAvailability.Available, rows, hasMore);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ParkedIdentityPage.Failed(Describe(scope, exception, "list the parked identities"));
        }
    }

    private async Task<ParkedCounts> ReadCountsAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        string schema = resolved.Store.Options.Events.DatabaseSchemaName;

        await using NpgsqlConnection connection = await OpenAsync(resolved, cancellationToken).ConfigureAwait(false);

        if (!await TableExistsAsync(connection, schema, cancellationToken).ConfigureAwait(false))
        {
            return ParkedCounts.NotCreated;
        }

        await using NpgsqlCommand command = ParkedIdentityQueries.BuildCounts(schema, resolved.TenantId, CommandTimeout);
        command.Connection = connection;

        List<ParkedCount> rows = [];

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(ParkedIdentityQueries.ReadCount(reader));
        }

        return new ParkedCounts(ParkedAvailability.Available, rows);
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
