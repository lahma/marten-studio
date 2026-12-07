using JasperFx.Events;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Settings;

using StreamState = DataStudio.StoreKit.Services.Events.StreamState;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// What the store kit's Events pages read from a Fisher store, and the refusals of what they would change (P402-3): the shape, the streams, the feed, the event types, the tags, the natural keys, the
/// dead letters and the event flow.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every read is the studio's own statement on the SQLite module's guarded read-only connection (D52, D54).</b> No Fisher session, store diagnostic or daemon is touched, no file is created and no tenant is
/// registered: <see cref="FisherReadSession" /> opens a file that exists, and a table the file lacks is "not created" and never a failed statement. A read returns its failures as values
/// (<see cref="EventDataError" />) so that one broken region never blanks a page.
/// </para>
/// <para>
/// <b>Tenants (N6, N8).</b> Under conjoined tenancy a stream is <c>(tenant_id, id)</c>, so a read of one stream needs the row's tenant. A tenant-scoped visitor's tenant is the one it is read for; a visitor with no tenant is
/// asked which tenant first (<see cref="TenantsOfStream" />, which only they reach), and a stream that two tenants have is answered with "choose a tenant", never with a builder's exception.
/// </para>
/// <para>
/// <b>Dead letters are read-only</b> (D-1, O4): Fisher 2.0.0-rc.6 has no API to discard, skip or replay one, so the four <c>ManageDeadLetters</c> members refuse through the capability guard, which Fisher never
/// enables, and the shape says <see cref="EventStoreShape.CanSkip" /> is <see langword="false" />.
/// </para>
/// <para>
/// A partial class: the time travel, the stepper and the compaction's reads are another file's (P402-4).
/// </para>
/// </remarks>
internal sealed partial class FisherEventDataService : IEventDataService
{
    /// <summary>The most event types the screen will list.</summary>
    internal const int MaxEventTypes = 2_000;

    /// <summary>The most streams the Overview's panel will read, however many it asks for.</summary>
    private const int MaxRecentStreams = 50;

    /// <summary>The most dead letters one page will read, however large a page is asked for.</summary>
    private const int MaxDeadLetterPageSize = 200;

    /// <summary>A body is read whole: a page is bounded in rows, and an event's JSON is what the page is for.</summary>
    private const int WholeBody = int.MaxValue;

    private static readonly string[] MetadataColumnNames = ["tenant_id", "dotnet_type", "correlation_id", "causation_id", "headers", "user_name"];

    private readonly FisherScope scope;
    private readonly FisherReadSession reads;
    private readonly FisherWriteGate gate;
    private readonly StudioCapabilityGuard capabilities;
    private readonly IDatabaseSettings settings;
    private readonly IStoreSettings storeSettings;
    private readonly StudioAuthorization authorization;
    private readonly DeadLetterGroupCache groups;
    private readonly EventFlowCache flows;
    private readonly EventTypeListingCache listings;
    private readonly IServiceProvider services;
    private readonly ILogger<FisherEventDataService> logger;
    private readonly TimeProvider timeProvider;

    /// <param name="scope">The typed scope resolver.</param>
    /// <param name="reads">The guarded read.</param>
    /// <param name="gate">The write gate, which the dead letters' refusals go through.</param>
    /// <param name="capabilities">The capability guard, which the dead-letter plan asks.</param>
    /// <param name="settings">The module's settings.</param>
    /// <param name="storeSettings">The store kit's settings: the words.</param>
    /// <param name="authorization">The visitor's authorization, for the tenants a dead-letter group names.</param>
    /// <param name="groups">The grouped dead-letter view's shared read.</param>
    /// <param name="flows">The event flow's per-store model.</param>
    /// <param name="listings">The counted event types' shared listing.</param>
    /// <param name="aggregates">Time travel, the stepper and the compaction's reads (P402-4).</param>
    /// <param name="services">The container Fisher's event store is found in, for the archive and the compaction (P402-8).</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock; the system's when <see langword="null" />.</param>
    public FisherEventDataService(
        FisherScope scope,
        FisherReadSession reads,
        FisherWriteGate gate,
        StudioCapabilityGuard capabilities,
        IDatabaseSettings settings,
        IStoreSettings storeSettings,
        StudioAuthorization authorization,
        DeadLetterGroupCache groups,
        EventFlowCache flows,
        EventTypeListingCache listings,
        FisherAggregateService aggregates,
        IServiceProvider services,
        ILogger<FisherEventDataService> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(storeSettings);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(flows);
        ArgumentNullException.ThrowIfNull(listings);
        ArgumentNullException.ThrowIfNull(aggregates);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        this.scope = scope;
        this.reads = reads;
        this.gate = gate;
        this.capabilities = capabilities;
        this.settings = settings;
        this.storeSettings = storeSettings;
        this.authorization = authorization;
        this.groups = groups;
        this.flows = flows;
        this.listings = listings;
        Aggregates = aggregates;
        this.services = services;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Builds the statement that says which tenants have a stream of an id. A seam so that a test can prove that only a visitor with no tenant reaches it (N8); the module's own is
    /// <see cref="FisherStreamQueries.BuildTenantsOfStream" />.
    /// </summary>
    internal Func<FisherSchema, object, FisherStatement?> TenantsOfStream { get; set; } = FisherStreamQueries.BuildTenantsOfStream;

    private StoreText Words => storeSettings.StoreText;

    /// <inheritdoc />
    public async Task<EventStoreShape> DescribeAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            FisherSchema schema = await reads.ReadAsync(resolved, static (_, schema) => schema, cancellationToken).ConfigureAwait(false);
            FisherTableInfo events = schema.Events;

            return new EventStoreShape
            {
                StreamIdentity = resolved.Store.Options.Events.StreamIdentity,
                Schema = resolved.Store.Options.DatabaseSchemaName ?? string.Empty,
                EventTablesExist = events.Created && schema.Streams.Created,
                HasTenantId = events.Has("tenant_id"),
                EventsConjoined = schema.ConjoinedEvents,

                // One AUTOINCREMENT key numbers every event (Fisher's fi_events.seq_id): there is no tenant-partitioned numbering.
                PerTenantSequences = false,
                HasIsArchived = events.Has("is_archived"),

                // Fisher records no skipped events: there is no column and no daemon switch, so a skip is never offered.
                HasIsSkipped = false,
                SkippingEnabled = false,

                // From the store's own options (memory only): Fisher's default error policy parks a failing identity, which records no dead letter, and the page says so.
                ParksFailures = FisherErrorParking.Parks(resolved.Store.Options),
                ApplyFailures = FisherErrorParking.ApplyHandling(resolved.Store.Options.Projections.Errors),
                SerializationFailures = FisherErrorParking.SerializationHandling(resolved.Store.Options.Projections.Errors),
                HasBinaryData = events.Has("data_binary"),
                OptionalColumns = [.. MetadataColumnNames.Where(events.Has)],
                TenantId = scope.TenantId,
                Scope = new StudioScope(resolved.StoreKey, resolved.Database.Identity, resolved.TenantId),
                TagStorage = FisherEventTags.From(resolved.Store).Storage,
                NaturalKeys = [.. NaturalKeyAliases(schema)],
            };
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventStoreShape.Unavailable(Describe(exception, "describe the event store"));
        }
    }

    /// <inheritdoc />
    public async Task<StreamPage> ListStreamsAsync(StudioScope scope, StreamListRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            int pageSize = Math.Clamp(request.PageSize, 1, settings.MaxPageSize);
            object? id = null;

            if (!string.IsNullOrWhiteSpace(request.StreamId))
            {
                id = ParseStreamId(resolved, request.StreamId);

                if (id is null)
                {
                    // A box that takes any text: an id the store cannot hold names no stream.
                    return StreamPage.Empty;
                }
            }

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    FisherStreamListQuery query = new(
                        resolved.TenantId,
                        request.Tenants,
                        id,
                        string.IsNullOrWhiteSpace(request.TypePrefix) ? null : request.TypePrefix,
                        request.IncludeArchived,
                        request.Order == StreamListOrder.Newest && request.Cursor is { } cursor && StreamCursorId.TryDecode(cursor.Id, out string cursorTenant, out string cursorId)
                            ? new FisherStreamListCursor(FisherSqlText.Timestamp(cursor.Timestamp), cursorTenant, cursorId)
                            : null,
                        request.Order == StreamListOrder.RecentlyActive ? Math.Max(0, request.Offset) : 0,
                        pageSize + 1);

                    if (FisherStreamQueries.BuildList(schema, query) is not { } statement)
                    {
                        return StreamPage.Empty;
                    }

                    List<FisherStreamRow> read = FisherReads.Rows(connection, statement, FisherStreamQueries.Read);
                    List<StreamRow> rows = [.. read.Select(row => ToStreamRow(schema, row))];

                    // One more than asked for, so "is there another page" is answered without a count.
                    bool hasMore = rows.Count > pageSize;

                    if (hasMore)
                    {
                        rows.RemoveRange(pageSize, rows.Count - pageSize);
                    }

                    StreamCursor? next = null;

                    if (hasMore && request.Order == StreamListOrder.Newest && rows.Count > 0)
                    {
                        // fi_streams.timestamp is NOT NULL with a default, so a row always has one; a table somebody changed by hand may not, and a "Next" that goes nowhere is worse than stopping.
                        next = rows[^1].LastEvent is { } timestamp ? new StreamCursor(timestamp, StreamCursorId.Encode(read[rows.Count - 1].TenantId, rows[^1].Id)) : null;
                        hasMore = next is not null;
                    }

                    return new StreamPage(rows, next, hasMore);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return StreamPage.Failed(Describe(exception, "list the streams"));
        }
    }

    /// <inheritdoc />
    public async Task<StreamState> GetStreamAsync(StudioScope scope, string streamId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (string.IsNullOrWhiteSpace(streamId))
        {
            return StreamState.Missing(streamId ?? string.Empty);
        }

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            if (ParseStreamId(resolved, streamId) is not { } id)
            {
                return StreamState.Missing(streamId);
            }

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    if (!schema.Streams.Created)
                    {
                        return StreamState.Missing(streamId);
                    }

                    StreamTenant tenant = ResolveStreamTenant(connection, schema, resolved, id);

                    if (tenant.Outcome == StreamTenantOutcome.Missing)
                    {
                        return StreamState.Missing(streamId);
                    }

                    if (tenant.Outcome == StreamTenantOutcome.NeedsTenant)
                    {
                        return StreamState.Failed(streamId, NeedsTenant());
                    }

                    if (FisherStreamQueries.BuildOne(schema, id, tenant.TenantId) is not { } statement
                        || FisherReads.Rows(connection, statement, FisherStreamQueries.Read).FirstOrDefault() is not { } row)
                    {
                        return StreamState.Missing(streamId);
                    }

                    StreamRow mapped = ToStreamRow(schema, row);

                    return new StreamState(mapped.Id, Exists: true, mapped.AggregateType, mapped.Version, mapped.Created, mapped.LastEvent, mapped.IsArchived, mapped.TenantId)
                    {
                        CompactedVersion = mapped.CompactedVersion,
                    };
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return StreamState.Failed(streamId, Describe(exception, "read the stream"));
        }
    }

    /// <inheritdoc />
    public async Task<EventPage> GetStreamEventsAsync(StudioScope scope, string streamId, long afterVersion, int take, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            int pageSize = Math.Clamp(take, 1, settings.MaxPageSize);

            if (ParseStreamId(resolved, streamId ?? string.Empty) is not { } id)
            {
                return EventPage.Failed(new EventDataError(FisherWords.NotAStreamId, null, false));
            }

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    if (!schema.Events.Created)
                    {
                        return EventPage.Empty;
                    }

                    // The events of a conjoined store are read for the stream's own tenant (N6), asked for first when the visitor has none (N8).
                    string? tenantId = resolved.TenantId;

                    if (schema.ConjoinedEvents && tenantId is null)
                    {
                        StreamTenant tenant = ResolveStreamTenant(connection, schema, resolved, id);

                        if (tenant.Outcome == StreamTenantOutcome.Missing)
                        {
                            return EventPage.Empty;
                        }

                        if (tenant.Outcome == StreamTenantOutcome.NeedsTenant)
                        {
                            return EventPage.Failed(NeedsTenant());
                        }

                        tenantId = tenant.TenantId;
                    }

                    FisherStatement? statement = FisherEventQueries.BuildStreamEvents(schema, id, tenantId, afterVersion + 1, includeArchived: true, WholeBody, pageSize + 1);

                    return statement is null ? EventPage.Empty : ReadEventPage(connection, schema, resolved, statement, pageSize, trimFollowed: null);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventPage.Failed(Describe(exception, "read the stream's events"));
        }
    }

    /// <inheritdoc />
    public async Task<long?> GetHighestSequenceAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            // The table's own highest key, never the tenant's: a cheap "has anything happened" tripwire for follow mode, whose delta read is the tenant-scoped one.
            return await reads.ReadAsync(
                resolved,
                (connection, schema) => FisherEventQueries.BuildLastSequence(schema, tenantId: null) is { } statement
                    ? (long?) (FisherReads.Scalar(connection, statement) is long last ? last : 0)
                    : null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            logger.LogDebug(exception, "Data Studio could not read the highest event sequence");
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<EventStoreCounts> GetEventStoreCountsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    if (!schema.Events.Created || !schema.Streams.Created)
                    {
                        return EventStoreCounts.NoEventStorage;
                    }

                    // Estimates first, always (D8): sqlite_stat1 is what ANALYZE counted. The one case that is paid for is a table it never counted, which is counted exactly when it is small enough
                    // and is "unknown" when it is not - never a scan of a large log because somebody opened the front page.
                    IReadOnlyDictionary<string, long> estimates = FisherEstimateQueries.Read(connection);

                    return new EventStoreCounts(
                        CountOf(connection, schema.Streams, estimates),
                        CountOf(connection, schema.Events, estimates),
                        TablesExist: true,
                        Error: null);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventStoreCounts.Failed(Describe(exception, "count the event store"));
        }
    }

    /// <inheritdoc />
    public async Task<RecentStreams> GetRecentStreamsAsync(StudioScope scope, int take, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // Fisher sets fi_streams.timestamp on every append (the stream's version update), whatever the store's append mode: the column means "last appended to", which is what a quick append mode
        // means, so the panel is headed and worded as one.
        const EventAppendMode AppendMode = EventAppendMode.Quick;

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    FisherStreamListQuery query = new(resolved.TenantId, null, null, null, IncludeArchived: false, null, 0, Math.Clamp(take, 1, MaxRecentStreams));

                    return FisherStreamQueries.BuildList(schema, query) is { } statement
                        ? new RecentStreams([.. FisherReads.Rows(connection, statement, FisherStreamQueries.Read).Select(row => ToStreamRow(schema, row))], AppendMode, null)
                        : new RecentStreams([], AppendMode, null);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return RecentStreams.Failed(Describe(exception, "read the newest streams"));
        }
    }

    // ------------------------------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------------------------------

    private static bool IsReadFailure(Exception exception) => exception is not OperationCanceledException;

    /// <summary>The stream id as the store's identity types it: a <see cref="Guid" /> or the text itself; <see langword="null" /> for text a GUID store cannot hold.</summary>
    private static object? ParseStreamId(FisherResolvedScope resolved, string text) =>
        resolved.Store.Options.Events.StreamIdentity == StreamIdentity.AsGuid
            ? Guid.TryParse(text, out Guid guid) ? guid : null
            : text;

    private static EventDataError NeedsTenant() => new(FisherWords.StreamNeedsATenant, null, false) { NeedsTenant = true };

    private static StreamRow ToStreamRow(FisherSchema schema, FisherStreamRow row) =>
        new(
            row.Id,
            row.Type,
            row.Version,
            row.Created,
            row.Timestamp,
            row.IsArchived,
            schema.Streams.IsTenantKeyed || !string.Equals(row.TenantId, global::JasperFx.StorageConstants.DefaultTenantId, StringComparison.Ordinal) ? row.TenantId : null)
        {
            CompactedVersion = row.CompactedVersion,
        };

    private static IEnumerable<string> NaturalKeyAliases(FisherSchema schema)
    {
        string prefix = schema.Prefix + "natural_key_";

        return schema.NaturalKeyTables.Select(x => x.Name[prefix.Length..]).Order(StringComparer.Ordinal);
    }

    private EventDataError Describe(Exception exception, string what)
    {
        switch (exception)
        {
            case StudioNotAuthorizedException:
                // Deliberately says nothing about what is behind the refusal (D5).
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

    private EventStoreCount CountOf(SqliteConnection connection, FisherTableInfo table, IReadOnlyDictionary<string, long> estimates)
    {
        if (estimates.TryGetValue(table.Name, out long estimate) && estimate >= 0)
        {
            return EventStoreCount.Estimate(estimate);
        }

        long threshold = Math.Max(settings.ExactCountThreshold, 0);

        if (FisherEventQueries.BuildBoundedTableCount(table, (int) Math.Min(threshold + 1, int.MaxValue - 1)) is not { } statement
            || FisherReads.Scalar(connection, statement) is not long counted)
        {
            return EventStoreCount.Unknown;
        }

        return counted > threshold ? EventStoreCount.Unknown : EventStoreCount.Exact(counted);
    }

    /// <summary>What the tenant of a stream resolved to.</summary>
    private enum StreamTenantOutcome
    {
        /// <summary>One tenant: read the stream for it (or, with no tenant to name, for all).</summary>
        Found,

        /// <summary>No tenant has a stream of this id.</summary>
        Missing,

        /// <summary>Two or more tenants have one, and the visitor selected none.</summary>
        NeedsTenant,
    }

    private readonly record struct StreamTenant(StreamTenantOutcome Outcome, string? TenantId);

    /// <summary>
    /// Decides the tenant a stream is read for. A tenant-scoped visitor's own tenant is used and the file is never asked which tenants have the id (N8). A visitor with none is asked, when the
    /// streams are keyed by tenant, and a stream that two tenants have is "choose a tenant" (N6).
    /// </summary>
    private StreamTenant ResolveStreamTenant(SqliteConnection connection, FisherSchema schema, FisherResolvedScope resolved, object id)
    {
        if (resolved.TenantId is { } tenant)
        {
            return new StreamTenant(StreamTenantOutcome.Found, tenant);
        }

        if (!schema.Streams.IsTenantKeyed && !schema.ConjoinedEvents)
        {
            return new StreamTenant(StreamTenantOutcome.Found, null);
        }

        if (TenantsOfStream(schema, id) is not { } statement)
        {
            return new StreamTenant(StreamTenantOutcome.Missing, null);
        }

        List<string> tenants = [.. FisherReads.Rows(connection, statement, static row => row.Text("tenant_id")).Where(static x => x is not null).Select(static x => x!)];

        return tenants.Count switch
        {
            0 => new StreamTenant(StreamTenantOutcome.Missing, null),
            1 => new StreamTenant(StreamTenantOutcome.Found, tenants[0]),
            _ => new StreamTenant(StreamTenantOutcome.NeedsTenant, null),
        };
    }

    /// <summary>Reads one page of events, one past <paramref name="pageSize" /> to know whether there is more, with its tags.</summary>
    private EventPage ReadEventPage(SqliteConnection connection, FisherSchema schema, FisherResolvedScope resolved, FisherStatement statement, int pageSize, long? trimFollowed)
    {
        List<EventRow> rows = [.. FisherReads.Rows(connection, statement, FisherEventQueries.Read).Select(row => ToEventRow(schema, row))];

        if (trimFollowed is { } since)
        {
            rows.RemoveAll(row => row.Sequence <= since);
            (List<EventRow> delta, EventTagLoad deltaTags) = AttachTags(connection, schema, resolved, rows);

            return new EventPage(delta, delta.Count > 0 ? delta[^1].Sequence : null, HasMore: false) { TagLoad = deltaTags };
        }

        bool hasMore = rows.Count > pageSize;

        if (hasMore)
        {
            rows.RemoveRange(pageSize, rows.Count - pageSize);
        }

        (List<EventRow> tagged, EventTagLoad tags) = AttachTags(connection, schema, resolved, rows);

        return new EventPage(tagged, tagged.Count > 0 ? tagged[^1].Sequence : null, hasMore) { TagLoad = tags };
    }

    private static EventRow ToEventRow(FisherSchema schema, FisherEventRow row)
    {
        Dictionary<string, string?> metadata = new(StringComparer.Ordinal);

        foreach (string column in MetadataColumnNames.Where(schema.Events.Has))
        {
            metadata[column] = column switch
            {
                "tenant_id" => row.TenantId,
                "dotnet_type" => row.DotnetType,
                "correlation_id" => row.CorrelationId,
                "causation_id" => row.CausationId,
                "headers" => row.Headers,
                _ => row.UserName,
            };
        }

        return new EventRow(
            row.SeqId,
            Guid.TryParse(row.Id, out Guid id) ? id : Guid.Empty,
            row.StreamId,
            row.Version,
            row.Type,
            row.Timestamp ?? default,
            row.TenantId,
            row.DotnetType,
            row.IsArchived,
            IsSkipped: false,
            HasBinary: row.IsBinary,
            row.BinaryLength,
            row.IsBinary ? null : row.Json,
            metadata);
    }
}

/// <summary>
/// The id half of the stream list's cursor. The kit's cursor is a timestamp and an id and has no tenant, and the list orders by timestamp, id and tenant, so the Fisher module carries the tenant inside the
/// id half, as <c>&lt;length of the tenant&gt;:&lt;tenant&gt;&lt;id&gt;</c>: unambiguous whatever characters either holds, and opaque to the kit, which only hands it back.
/// </summary>
internal static class StreamCursorId
{
    /// <summary>The id half for a row of <paramref name="tenant" /> with stream id <paramref name="id" />.</summary>
    public static string Encode(string tenant, string id) =>
        tenant.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + tenant + id;

    /// <summary>Reads an id half back; a cursor that is not one (an old link, a hand-made one) starts the list from the top.</summary>
    public static bool TryDecode(string text, out string tenant, out string id)
    {
        tenant = id = string.Empty;
        int colon = text.IndexOf(':', StringComparison.Ordinal);

        if (colon <= 0
            || !int.TryParse(text.AsSpan(0, colon), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int length)
            || colon + 1 + length > text.Length)
        {
            return false;
        }

        tenant = text.Substring(colon + 1, length);
        id = text[(colon + 1 + length)..];

        return true;
    }
}
