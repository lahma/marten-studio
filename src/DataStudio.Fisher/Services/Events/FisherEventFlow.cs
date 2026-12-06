using Fisher;

using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Projections.Composite;
using JasperFx.Events.Subscriptions;

using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// Binds the kit's event-flow walk (<see cref="EventFlowBuilder" />) to a Fisher store: which projections and subscriptions read each event type, and what each writes, from <c>StoreOptions</c>
/// and the projection graph alone (hard rule 14's analogue, D54): no connection, no file, nothing described, validated, built or migrated. The model is the kit's, cached per store by
/// <see cref="EventFlowCache" />.
/// </summary>
/// <remarks>
/// What this does not do is map a published subclass to its document hierarchy's root (Fisher keeps a document hierarchy's subclasses internal): a published subclass is listed by name
/// among a source's outputs that are not drawn, and its root is drawn when it is published itself.
/// </remarks>
internal static class FisherEventFlow
{
    private static readonly EventFlowWords Words = new(
        FisherWords.FlowUnreadableInput,
        FisherWords.FlowSubscriptionsUnavailable,
        FisherWords.FlowDocumentTypesUnavailable,
        FisherWords.FlowCouldNotDescribe,
        FisherWords.FlowCouldNotListMembers,
        FisherWords.FlowCouldNotDescribeWrites);

    /// <summary>Builds the model for a store.</summary>
    /// <param name="store">The store; only its options are read.</param>
    /// <param name="isVisible">The host's visibility rule for a document type, or <see langword="null" /> to hide nothing.</param>
    public static EventFlowModel Build(IDocumentStore store, Func<Type, bool>? isVisible)
    {
        ArgumentNullException.ThrowIfNull(store);

        return EventFlowBuilder.Build(new FisherEventFlowStore(store), Words, isVisible);
    }

    /// <summary>What the kit's cache compares to know the configuration moved: the known event types, the projections and the daemon's shards.</summary>
    /// <param name="store">The store; only its options are read.</param>
    public static EventFlowCache.Stamp StampOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return EventFlowBuilder.StampOf(new FisherEventFlowStore(store));
    }

    /// <summary>A Fisher store's options, read as the kit's walk asks.</summary>
    private sealed class FisherEventFlowStore(IDocumentStore store) : IEventFlowStore
    {
        private readonly StoreOptions options = store.Options;

        public System.Reflection.Assembly StoreAssembly => typeof(IDocumentStore).Assembly;

        public EventNamingStyle NamingStyle => global::JasperFx.Events.Event.NamingStyle;

        public IReadOnlyList<IEventType> KnownEventTypes() => [.. options.EventGraph.AllKnownEventTypes()];

        public IReadOnlyList<ISubscriptionSource> Projections() => [.. options.Projections.All];

        public IReadOnlyList<ISubscriptionSource>? MembersOf(ISubscriptionSource source) =>
            source is CompositeProjection<IDocumentSession, IQuerySession> composite ? [.. composite.AllProjections()] : null;

        public IReadOnlyList<Type> PublishedByComposite(ISubscriptionSource composite) =>
            [.. ((CompositeProjection<IDocumentSession, IQuerySession>) composite).PublishedTypes()];

        public IReadOnlyList<EventFlowShard>? DaemonShards()
        {
            try
            {
                return [.. options.Projections.AllShards().Select(static x => new EventFlowShard(x.Name, x.Filters))];
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return null;
            }
        }

        public IReadOnlyList<EventFlowDocument> DocumentRoots() =>
            [.. options.Schema.AllMappings().Select(static x => new EventFlowDocument(x.DocumentType, x.Alias, []))];

        public EventFlowAggregateFacts AggregateFactsOf(IAggregateProjection aggregate, Func<Type, bool> isHidden) =>
            new(options.EventGraph.TagTypes.FirstOrDefault(x => x.TagType == aggregate.IdentityType)?.TagType.Name, null);

        public EventFlowTable? TableOf(ISubscriptionSource source) => null;

        public EventTagModel Tags(Func<Type, bool> aggregateVisible) => FisherEventTags.From(store, aggregateVisible);
    }
}
