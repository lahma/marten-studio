using Fisher.Events;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

// The global feed, the event types and one event by its sequence. In a file of its own; the class's documentation is FisherEventDataService.cs's.
internal sealed partial class FisherEventDataService
{
    /// <inheritdoc />
    public async Task<EventPage> GetFeedAsync(StudioScope scope, EventFeedRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            int pageSize = Math.Clamp(request.PageSize, 1, settings.MaxPageSize);
            object? streamId = null;

            if (!string.IsNullOrWhiteSpace(request.StreamId))
            {
                streamId = ParseStreamId(resolved, request.StreamId);

                if (streamId is null)
                {
                    return EventPage.Failed(new EventDataError(FisherWords.NotAStreamId, null, false));
                }
            }

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    if (!schema.Events.Created)
                    {
                        return EventPage.Empty;
                    }

                    // A tag type this store does not have, or a value its type cannot hold, is an answer rather than an empty page: "no event carries that tag" is a different fact.
                    FisherTagPredicate? tag = null;

                    if (request.Tag is { } filter)
                    {
                        (tag, string? tagError) = ResolveTagFilter(resolved, schema, filter);

                        if (tagError is not null)
                        {
                            return EventPage.Failed(new EventDataError(tagError, null, false));
                        }
                    }

                    FisherFeedQuery query = new(
                        resolved.TenantId,
                        request.EventTypes,
                        streamId,
                        request.From,
                        request.To,
                        request.IncludeArchived,
                        tag,
                        request.AfterSequence,
                        WholeBody,
                        pageSize + 1);

                    return FisherEventQueries.BuildFeedPage(schema, query) is { } statement
                        ? ReadEventPage(connection, schema, resolved, statement, pageSize, request.SinceSequence)
                        : EventPage.Empty;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventPage.Failed(Describe(exception, scope, "read the event feed"));
        }
    }

    /// <inheritdoc />
    public async Task<EventTypeList> ListEventTypesAsync(StudioScope scope, bool withCounts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            // The scope is resolved under the visitor, here, on every call, before the cache; the cache reads with what was resolved and resolves nothing.
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return withCounts
                ? await listings.GetAsync(new ScopeKey(resolved), token => ReadCountedAsync(resolved, token), cancellationToken).ConfigureAwait(false)
                : new EventTypeList(Order(RegisteredTypes(resolved).Values), CountsLoaded: false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventTypeList.Failed(Describe(exception, scope, "list the event types"));
        }
    }

    /// <inheritdoc />
    public async Task<EventTypeList?> SharedCountedListingAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            EventTypeList? held = await listings.TryGetAsync(new ScopeKey(resolved), cancellationToken).ConfigureAwait(false);

            return held is { Error: null } ? held : null;
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<EventRow?> GetEventBySequenceAsync(StudioScope scope, long sequence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return await reads.ReadAsync(
                resolved,
                (connection, schema) => FisherEventQueries.BuildBySequence(schema, sequence, resolved.TenantId, withStreamType: false) is { } statement
                    ? FisherReads.Rows(connection, statement, FisherEventQueries.Read).Select(row => ToEventRow(schema, row)).FirstOrDefault()
                    : null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {

            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not read event {Sequence}", sequence);
            }

            return null;
        }
    }

    internal static List<EventTypeInfo> Order(IEnumerable<EventTypeInfo> types) =>
        [.. types
            .OrderByDescending(static x => x.IsRegistered)
            .ThenBy(static x => x.Name, StringComparer.Ordinal)];

    /// <summary>The event types the store registers, by name.</summary>
    private static Dictionary<string, EventTypeInfo> RegisteredTypes(FisherResolvedScope resolved)
    {
        Dictionary<string, EventTypeInfo> registered = new(StringComparer.Ordinal);

        foreach (FisherEventType eventType in resolved.Store.Options.EventGraph.AllKnownEventTypes())
        {
            registered[eventType.EventTypeName] = new EventTypeInfo(eventType.EventTypeName, eventType.DotNetTypeName, IsRegistered: true);
        }

        return registered;
    }

    /// <summary>
    /// The counted listing, read now: what <see cref="EventTypeListingCache" /> shares, for a scope that is already resolved. A failure is thrown, not returned, and each waiting caller turns it into its own
    /// sentence. The group by is a scan of the events table, bounded by <c>QueryTimeout</c> on the guarded connection.
    /// </summary>
    private Task<EventTypeList> ReadCountedAsync(FisherResolvedScope resolved, CancellationToken cancellationToken)
    {
        Dictionary<string, EventTypeInfo> registered = RegisteredTypes(resolved);

        return reads.ReadAsync(
            resolved,
            (connection, schema) =>
            {
                if (FisherEventTypeQueries.BuildTypes(schema, resolved.TenantId, includeArchived: true, MaxEventTypes + 1) is not { } statement)
                {
                    return new EventTypeList(Order(registered.Values), CountsLoaded: true);
                }

                Dictionary<string, EventTypeInfo> merged = new(registered, StringComparer.Ordinal);
                bool truncated = false;

                foreach (FisherEventTypeRow row in FisherReads.Rows(connection, statement, FisherEventTypeQueries.Read))
                {
                    if (merged.Count >= MaxEventTypes)
                    {
                        // The row that did not fit is the proof there were more, and the screen has to say so.
                        truncated = true;
                        break;
                    }

                    EventTypeInfo? known = merged.GetValueOrDefault(row.Type);
                    merged[row.Type] = new EventTypeInfo(row.Type, known?.DotNetTypeName ?? row.DotnetType, known is not null, row.Count, row.FirstSeqId, row.LastSeqId);
                }

                // A registered type the group-by never mentioned has no events at all - unless the group-by was cut short, when "no events" would be a guess.
                if (!truncated)
                {
                    foreach (string name in registered.Keys)
                    {
                        if (merged[name].Count is null)
                        {
                            merged[name] = merged[name] with { Count = 0 };
                        }
                    }
                }

                return new EventTypeList(Order(merged.Values), CountsLoaded: true, IsTruncated: truncated);
            },
            cancellationToken);
    }

    /// <summary>A resolved scope as the kit's caches key it.</summary>
    private sealed class ScopeKey(FisherResolvedScope resolved) : IStoreScopeKey
    {
        public string StoreKey { get; } = resolved.StoreKey;

        public string DatabaseId { get; } = resolved.Database.Identity;

        public string? TenantId { get; } = resolved.TenantId;
    }
}
