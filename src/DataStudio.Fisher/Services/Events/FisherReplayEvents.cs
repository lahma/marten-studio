using System.Globalization;

using Fisher;
using Fisher.Events;

using JasperFx.Events;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;

namespace DataStudio.Fisher.Services.Events;

/// <summary>An event the studio will not fold, with the reason in its own words.</summary>
internal sealed class FisherUnfoldableEventException : Exception, IStudioSentence
{
    /// <summary>An event refused for a reason a visitor reads.</summary>
    /// <param name="message">The sentence, which names the event and says why it is not folded.</param>
    public FisherUnfoldableEventException(string message) : base(message)
    {
    }
}

/// <summary>
/// One event row as an <see cref="IEvent" /> a projection can be folded over, built with the store's own public pieces and refusing, by name, what it cannot build the way Fisher does.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this exists.</b> Fisher turns a row into an event inside its own session reads, and the reader it uses is internal. The studio reads the rows with its own SQL on the guarded connection
/// (D54) and builds the event from what Fisher makes public: the event type mapping (<c>EventMappingFor</c> and its <c>Wrap</c>), the store's serializer and the type's binary serializer.
/// </para>
/// <para>
/// <b>It fails closed.</b> Three things Fisher does on that path are not the studio's to repeat, and an aggregate folded without them would not be the one Fisher's own fold builds, so a row
/// that needs one is refused, never approximated: an upcast (Fisher's upcast payload is internal, and a transformation may be the application's own code); a stored .NET type the store does not map
/// (resolving it would register a type on the application's store); a binary body whose type has no serializer here.
/// </para>
/// </remarks>
internal static class FisherReplayEvents
{
    /// <summary>
    /// Builds the event of one row of <see cref="FisherReplayQueries.BuildReplayEvents" />.
    /// </summary>
    /// <param name="options">The store's own configuration.</param>
    /// <param name="row">The row.</param>
    /// <param name="streamId">The stream the row was read for, parsed against the store's stream identity.</param>
    /// <exception cref="FisherUnfoldableEventException">The row cannot be turned into the event Fisher's own read would build.</exception>
    public static IEvent Hydrate(StoreOptions options, FisherRecord row, object streamId)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(streamId);

        long sequence = row.Long("seq_id") ?? 0;
        string typeName = row.Text("type") ?? string.Empty;
        string shownType = StudioLogValue.Cap(typeName) ?? string.Empty;

        if (options.EventGraph.Upcasters.HasAny && options.EventGraph.Upcasters.TryFindTransformation(typeName, out _))
        {
            throw new FisherUnfoldableEventException(FisherWords.EventNeedsUpcasting(sequence, shownType));
        }

        EventGraph graph = options.EventGraph;
        string? dotNetTypeName = row.Text("dotnet_type");
        Type? resolved = graph.ResolveEventType(dotNetTypeName);

        // Only a type the store already maps: asking for the mapping of any other would register it on the application's store. Time travel reads its events first, so a type the store has not mapped
        // is refused there. The stepper builds its aggregator before it reads an event (the walk asks for the aggregate's shape), and Fisher's aggregator registers the event types the aggregate
        // handles, in this process only, as the application's own aggregation of the stream does; a type the aggregate handles is therefore mapped by the time the stepper reads its event, and a
        // type it does not handle is refused here as in time travel.
        if (resolved is null || !graph.AllKnownEventTypes().Any(x => x.EventType == resolved))
        {
            throw new FisherUnfoldableEventException(FisherWords.EventNotMapped(sequence, shownType));
        }

        FisherEventType mapping = graph.EventMappingFor(resolved);
        object data;

        try
        {
            if (row.Value("data_binary") is byte[] bytes)
            {
                data = (mapping.BinarySerializer ?? throw new FisherUnfoldableEventException(FisherWords.EventBinaryNotReadable(sequence, shownType)))
                    .Deserialize(resolved, bytes);
            }
            else
            {
                data = options.Serializer.FromJson(resolved, row.Text("data") ?? "null");
            }
        }
        catch (FisherUnfoldableEventException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new FisherUnfoldableEventException(FisherWords.EventBodyNotReadable(sequence, shownType, exception.GetType().Name));
        }

        IEvent @event = mapping.Wrap(data);
        @event.Id = Guid.TryParse(row.Text("id"), CultureInfo.InvariantCulture, out Guid id) ? id : Guid.Empty;
        @event.Sequence = sequence;
        @event.Version = row.Long("version") ?? 0;
        @event.Timestamp = row.Moment("timestamp") ?? default;
        @event.EventTypeName = typeName;
        @event.DotNetTypeName = dotNetTypeName!;
        @event.IsArchived = row.Flag("is_archived") ?? false;

        if (row.Text("tenant_id") is { } tenant)
        {
            @event.TenantId = tenant;
        }

        if (streamId is Guid guid)
        {
            @event.StreamId = guid;
        }
        else
        {
            @event.StreamKey = (string) streamId;
        }

        @event.CorrelationId = row.Text("correlation_id");
        @event.CausationId = row.Text("causation_id");
        @event.UserName = row.Text("user_name");

        if (row.Text("headers") is { Length: > 0 } headers)
        {
            try
            {
                @event.Headers = options.Serializer.FromJson<Dictionary<string, object>>(headers);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new FisherUnfoldableEventException(FisherWords.EventBodyNotReadable(sequence, shownType, exception.GetType().Name));
            }
        }

        return @event;
    }
}
