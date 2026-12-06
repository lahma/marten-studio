using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Projections.Composite;
using JasperFx.Events.Subscriptions;

using Marten;
using Marten.Events;
using Marten.Events.Projections.Flattened;

namespace DataStudio.Marten.Services.Events;

/// <summary>
/// Binds the kit's event-flow walk (<see cref="EventFlowBuilder" />, 1.2 M6) to a Marten store: which projections and subscriptions read each event type, and what each writes, from
/// <c>StoreOptions</c> and the projection graph alone.
/// </summary>
/// <remarks>
/// <para>
/// The walk, its rule for which source reads which event type, what it never calls and how it hides what the host hides are the kit's; this file keeps what names Marten: the store's lists
/// (<see cref="MartenEventFlowStore" />), the flat table a projection writes and its words.
/// </para>
/// <para>
/// <b>What it never calls</b> (<c>EventFlowPurityTests</c> holds the list, for this file and the kit's): <c>Describe</c>, <c>TryCreateUsage</c>,
/// <c>AggregatorFor</c>, <c>AssembleAndAssertValidity</c>, <c>CreateSchemaObjects</c>, <c>Shards()</c>,
/// <c>BuildExecution</c> and <c>EventMappingFor</c>. Each registers, builds, validates, enumerates the tenancy or touches
/// storage, and a screen that only reads the configuration may do none of them (hard rule 14).
/// </para>
/// </remarks>
internal static class EventFlowGraph
{
    /// <summary>What a source whose event types the studio cannot read is told.</summary>
    private const string UnreadableInputNote = "The studio cannot read which event types this declares, so it is shown as fed every event.";

    /// <summary>Why the daemon's shard list could not be read.</summary>
    internal const string SubscriptionsUnavailableText = "Subscriptions could not be read from this store's options.";

    /// <summary>Why no source lists what it writes: Marten would not give the store's document types.</summary>
    internal const string DocumentTypesUnavailableText = "This store's document types could not be read, so what each projection writes is not listed.";

    private static readonly EventFlowWords Words = new(
        UnreadableInputNote,
        SubscriptionsUnavailableText,
        DocumentTypesUnavailableText,
        static exceptionType => "could not describe its event types: " + exceptionType,
        static exceptionType => "could not list its members: " + exceptionType,
        static exceptionType => "could not describe what it writes: " + exceptionType);

    /// <summary>Builds the model for a store.</summary>
    /// <param name="store">The store; only its options are read.</param>
    /// <param name="isVisible"><c>MartenOptions.IsDocumentTypeVisible</c>, or <see langword="null" /> to hide nothing.</param>
    public static EventFlowModel Build(IDocumentStore store, Func<Type, bool>? isVisible)
    {
        ArgumentNullException.ThrowIfNull(store);

        return EventFlowBuilder.Build(new MartenEventFlowStore(store.Options), Words, isVisible);
    }

    /// <summary>
    /// What the kit's cache compares to know the configuration moved: the known event types, the projections and the daemon's shards, three
    /// cheap list reads of the store's options.
    /// </summary>
    /// <param name="store">The store; only its options are read.</param>
    public static EventFlowCache.Stamp StampOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return EventFlowBuilder.StampOf(new MartenEventFlowStore(store.Options));
    }

    /// <summary>A Marten store's options, read as the kit's walk asks.</summary>
    private sealed class MartenEventFlowStore(IReadOnlyStoreOptions options) : IEventFlowStore
    {
        public System.Reflection.Assembly StoreAssembly => typeof(IDocumentStore).Assembly;

        public EventNamingStyle NamingStyle => (options.Events as EventGraph)?.EventNamingStyle ?? EventNamingStyle.ClassicTypeName;

        public IReadOnlyList<IEventType> KnownEventTypes() => [.. options.Events.AllKnownEventTypes()];

        public IReadOnlyList<ISubscriptionSource> Projections() => [.. options.Events.Projections()];

        public IReadOnlyList<ISubscriptionSource>? MembersOf(ISubscriptionSource source) =>
            source is CompositeProjection<IDocumentOperations, IQuerySession> composite ? [.. composite.AllProjections()] : null;

        public IReadOnlyList<Type> PublishedByComposite(ISubscriptionSource composite) =>
            [.. ((CompositeProjection<IDocumentOperations, IQuerySession>) composite).PublishedTypes()];

        /// <summary>
        /// The daemon's shards - the only place a subscription is listed - or <see langword="null" /> for an options object
        /// of another shape, or one that will not enumerate them.
        /// </summary>
        public IReadOnlyList<EventFlowShard>? DaemonShards()
        {
            try
            {
                return options is StoreOptions concrete ? [.. concrete.Projections.AllShards().Select(static x => new EventFlowShard(x.Name, x.Filters))] : null;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return null;
            }
        }

        public IReadOnlyList<EventFlowDocument> DocumentRoots() =>
            [.. options.AllKnownDocumentTypes().Select(static root => new EventFlowDocument(root.DocumentType, root.Alias, [.. root.SubClasses.Select(static x => x.DocumentType)]))];

        public EventFlowAggregateFacts AggregateFactsOf(IAggregateProjection aggregate, Func<Type, bool> isHidden)
        {
            if (options.Events is not EventGraph graph)
            {
                return new EventFlowAggregateFacts(null, null);
            }

            return new EventFlowAggregateFacts(
                graph.TagTypes.FirstOrDefault(x => x.TagType == aggregate.IdentityType)?.TagType.Name,
                graph.GlobalAggregates.Contains(aggregate.AggregateType) && !isHidden(aggregate.AggregateType) ? "global: one aggregate across tenants" : null);
        }

        public EventFlowTable? TableOf(ISubscriptionSource source)
        {
            if (source is not FlatTableProjection flat)
            {
                return null;
            }

            // Never CreateSchemaObjects: it moves the schema, and deletes data on teardown. SchemaNameSource says where it goes.
            string schema = flat.SchemaNameSource switch
            {
                SchemaNameSource.DocumentSchema => options.DatabaseSchemaName,
                SchemaNameSource.EventSchema => options.Events.DatabaseSchemaName,
                _ => flat.Table.Identifier.Schema,
            };

            return new EventFlowTable(schema, flat.Table.Identifier.Name);
        }

        public EventTagModel Tags(Func<Type, bool> aggregateVisible) => EventTagModel.From(options, aggregateVisible);
    }
}
