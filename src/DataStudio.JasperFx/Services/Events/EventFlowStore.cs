using System.Reflection;

using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

namespace DataStudio.StoreKit.Services.Events;

/// <summary>
/// What the event flow's walk reads of a store: its event types, its projections and their composites' members, the daemon's shards, its document types and its tag types. Every member reads the
/// store's options and the projection graph, and no member connects, builds, validates or registers anything.
/// </summary>
/// <remarks>
/// The module answers it, so the walk (<see cref="EventFlowBuilder" />) names no store type. A member may throw; the walk catches where the flow can go on without the answer, and says what it
/// could not read.
/// </remarks>
internal interface IEventFlowStore
{
    /// <summary>The assembly that declares the store's own types: an event type declared there, or by JasperFx, is the store's, not the application's.</summary>
    Assembly StoreAssembly { get; }

    /// <summary>The naming style the store gives an event type's alias.</summary>
    EventNamingStyle NamingStyle { get; }

    /// <summary>Every event type the store knows now, which grows as events are appended or read.</summary>
    IReadOnlyList<IEventType> KnownEventTypes();

    /// <summary>Every projection the store declares, of any lifecycle: not the subscriptions, which are only shards of the daemon.</summary>
    IReadOnlyList<ISubscriptionSource> Projections();

    /// <summary>The members of a composite projection, or <see langword="null" /> when <paramref name="source" /> is not one.</summary>
    /// <param name="source">The source.</param>
    IReadOnlyList<ISubscriptionSource>? MembersOf(ISubscriptionSource source);

    /// <summary>The types a composite projection publishes: its members' own, and what it adds.</summary>
    /// <param name="composite">A source <see cref="MembersOf" /> answered for.</param>
    IReadOnlyList<Type> PublishedByComposite(ISubscriptionSource composite);

    /// <summary>The daemon's shards, the only place a subscription is listed, or <see langword="null" /> when they cannot be read.</summary>
    IReadOnlyList<EventFlowShard>? DaemonShards();

    /// <summary>The store's document types, each root with the subclasses it resolves for; throws when the registry cannot be read.</summary>
    IReadOnlyList<EventFlowDocument> DocumentRoots();

    /// <summary>What the store says of an aggregate beyond what the projection graph does.</summary>
    /// <param name="aggregate">The aggregation.</param>
    /// <param name="isHidden">Whether the host hides a type; the answer may name no type that is hidden.</param>
    EventFlowAggregateFacts AggregateFactsOf(IAggregateProjection aggregate, Func<Type, bool> isHidden);

    /// <summary>The table a source writes outside the document tables, or <see langword="null" /> when it writes none.</summary>
    /// <param name="source">The source.</param>
    EventFlowTable? TableOf(ISubscriptionSource source);

    /// <summary>The store's tag types, with an aggregate name for each whose aggregate <paramref name="aggregateVisible" /> admits.</summary>
    /// <param name="aggregateVisible">Whether an aggregate type may be named.</param>
    EventTagModel Tags(Func<Type, bool> aggregateVisible);
}

/// <summary>One shard of the daemon, with the filter it reads by.</summary>
/// <param name="Name">The shard's name.</param>
/// <param name="Filters">The shard's own filter: a subscription's, and the one a projection's shard reads by.</param>
internal sealed record EventFlowShard(ShardName Name, EventFilterable Filters);

/// <summary>A document type of the store: its root, its alias and the subclasses that have no table of their own.</summary>
/// <param name="Type">The root's CLR type.</param>
/// <param name="Alias">The root's alias.</param>
/// <param name="SubClasses">The subclasses the root resolves for; none for a store that has no hierarchy.</param>
internal sealed record EventFlowDocument(Type Type, string Alias, IReadOnlyList<Type> SubClasses);

/// <summary>What a store says of one aggregate: the tag type that identifies it and a note on its scope.</summary>
/// <param name="TagType">The tag type's name when the aggregate's identity is one, or <see langword="null" />.</param>
/// <param name="GlobalNote">The sentence for an aggregate that spans tenants, or <see langword="null" />.</param>
internal sealed record EventFlowAggregateFacts(string? TagType, string? GlobalNote);

/// <summary>A table a source writes, with its schema as the configuration places it.</summary>
/// <param name="Schema">The schema.</param>
/// <param name="Table">The table.</param>
internal sealed record EventFlowTable(string Schema, string Table);

/// <summary>The words the flow's walk says when it cannot read something: the module's own sentences, which the walk is handed.</summary>
/// <param name="UnreadableInput">Why a source whose event types cannot be read is shown as fed every event.</param>
/// <param name="SubscriptionsUnavailable">Why the daemon's shard list could not be read.</param>
/// <param name="DocumentTypesUnavailable">Why no source lists what it writes.</param>
/// <param name="CouldNotDescribe">Why a source's event types could not be described, from the exception's type name.</param>
/// <param name="CouldNotListMembers">Why a composite's members could not be listed, from the exception's type name.</param>
/// <param name="CouldNotDescribeWrites">Why what a source writes could not be described, from the exception's type name.</param>
internal sealed record EventFlowWords(
    string UnreadableInput,
    string SubscriptionsUnavailable,
    string DocumentTypesUnavailable,
    Func<string, string> CouldNotDescribe,
    Func<string, string> CouldNotListMembers,
    Func<string, string> CouldNotDescribeWrites);
