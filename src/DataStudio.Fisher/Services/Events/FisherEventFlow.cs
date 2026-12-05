using Fisher;
using Fisher.Events;
using Fisher.Storage;

using JasperFx.Core.Reflection;
using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Descriptors;
using JasperFx.Events.Projections;
using JasperFx.Events.Projections.Composite;
using JasperFx.Events.Subscriptions;

using DataStudio.Database.Services;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// The event flow of a Fisher store: which projections and subscriptions read each event type, and what each writes, from <c>StoreOptions</c> and the projection graph alone (hard rule 14's analogue, D54):
/// no connection, no file, nothing described, validated, built or migrated. The model is the kit's, cached per store by <see cref="EventFlowCache" />.
/// </summary>
/// <remarks>
/// What this does not do is map a published subclass to its document hierarchy's root (Fisher keeps a document hierarchy's subclasses internal): a published subclass is listed by name
/// among a source's outputs that are not drawn, and its root is drawn when it is published itself.
/// </remarks>
internal static class FisherEventFlow
{
    /// <summary>How deep a composite of composites is followed.</summary>
    private const int MaxCompositeDepth = 8;

    /// <summary>Builds the model for a store.</summary>
    /// <param name="store">The store; only its options are read.</param>
    public static EventFlowModel Build(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return new Builder(store).Build();
    }

    /// <summary>What the kit's cache compares to know the configuration moved: the known event types, the projections and the daemon's shards.</summary>
    /// <param name="store">The store; only its options are read.</param>
    public static EventFlowCache.Stamp StampOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return new EventFlowCache.Stamp(
            store.Options.EventGraph.AllKnownEventTypes().Count,
            store.Options.Projections.All.Count,
            AllShardsOf(store)?.Count ?? -1);
    }

    private static IReadOnlyList<AsyncShard<IDocumentSession, IQuerySession>>? AllShardsOf(IDocumentStore store)
    {
        try
        {
            return store.Options.Projections.AllShards();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The CLR simple name, a closed generic spelled <c>Compacted&lt;OrderSummary&gt;</c>.</summary>
    internal static string ClrName(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.Name;
        }

        string name = type.Name;
        int tick = name.IndexOf('`', StringComparison.Ordinal);

        if (tick > 0)
        {
            name = name[..tick];
        }

        return name + "<" + string.Join(", ", type.GetGenericArguments().Select(ClrName)) + ">";
    }

    /// <summary>Whether a type is declared by JasperFx or Fisher: <c>Archived</c>, <c>Compacted&lt;T&gt;</c>, <c>Tombstone</c>.</summary>
    internal static bool IsStoreOwn(Type type)
    {
        Type declared = type.IsGenericType ? type.GetGenericTypeDefinition() : type;

        return declared.Assembly == typeof(Archived).Assembly || declared.Assembly == typeof(IDocumentStore).Assembly;
    }

    private sealed class Builder(IDocumentStore store)
    {
        private readonly StoreOptions options = store.Options;
        private readonly List<FlowSource> sources = [];
        private readonly List<FlowRead> reads = [];
        private readonly List<FlowWrite> writes = [];
        private readonly Dictionary<string, FlowOutput> outputs = new(StringComparer.Ordinal);
        private readonly HashSet<object> visited = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, Type> clrByKey = new(StringComparer.Ordinal);
        private readonly Dictionary<Type, DocumentMapping> documents = [];

        private List<FlowEventType> eventTypes = [];

        public EventFlowModel Build()
        {
            ReadDocumentTypes();
            ReadEventTypes();

            HashSet<string> listed = new(StringComparer.OrdinalIgnoreCase);

            foreach (IProjectionSource<IDocumentSession, IQuerySession> source in options.Projections.All)
            {
                AddSource(source, null, 0, listed);
            }

            string? unavailable = AddSubscriptions(listed);

            List<FlowSource> ordered = [.. sources.OrderBy(static x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(static x => x.Name, StringComparer.Ordinal)];

            return new EventFlowModel(
                eventTypes,
                ordered,
                [.. reads.Distinct().OrderBy(static x => x.EventAlias, StringComparer.Ordinal).ThenBy(static x => x.Source, StringComparer.Ordinal)],
                [.. writes.Distinct().OrderBy(static x => x.Source, StringComparer.Ordinal).ThenBy(static x => x.OutputKey, StringComparer.Ordinal)],
                [.. outputs.Values.OrderBy(static x => x.Title, StringComparer.OrdinalIgnoreCase).ThenBy(static x => x.Key, StringComparer.Ordinal)],
                FisherEventTags.From(store).Types,
                unavailable);
        }

        private void ReadDocumentTypes()
        {
            foreach (DocumentMapping mapping in options.Schema.AllMappings())
            {
                documents.TryAdd(mapping.DocumentType, mapping);
            }
        }

        private void ReadEventTypes()
        {
            List<FisherEventType> known = [.. options.EventGraph.AllKnownEventTypes()];
            Dictionary<string, List<FisherEventType>> byAlias = new(StringComparer.Ordinal);

            foreach (FisherEventType type in known)
            {
                if (!byAlias.TryGetValue(type.EventTypeName, out List<FisherEventType>? list))
                {
                    byAlias[type.EventTypeName] = list = [];
                }

                list.Add(type);
            }

            List<FlowEventType> result = [];
            HashSet<string> keys = new(StringComparer.Ordinal);

            foreach (FisherEventType type in known)
            {
                List<FisherEventType> sharing = byAlias[type.EventTypeName];
                bool shared = sharing.Count > 1;
                string key = shared ? type.EventTypeName + "|" + type.DotNetTypeName : type.EventTypeName;

                if (!keys.Add(key))
                {
                    continue;
                }

                Type clr = type.EventType;
                FisherEventType? other = shared ? sharing.FirstOrDefault(x => !ReferenceEquals(x, type)) : null;

                result.Add(new FlowEventType(type.EventTypeName, ClrName(clr), type.DotNetTypeName, IsStoreOwn(clr), clr.IsInterface || clr.IsAbstract)
                {
                    Key = key,
                    SharesAliasWith = other is null ? null : ClrName(other.EventType),
                });

                clrByKey[key] = clr;
            }

            // A type a projection declares is an event type of the flow whether or not this process has met it yet: the registry grows as events are appended or read.
            EventNamingStyle style = global::JasperFx.Events.Event.NamingStyle;
            HashSet<Type> registered = [.. known.Select(static x => x.EventType)];

            foreach (Type declared in DeclaredByAnySource())
            {
                if (registered.Contains(declared))
                {
                    continue;
                }

                string alias;

                try
                {
                    alias = declared.GetEventTypeName(style);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    continue;
                }

                registered.Add(declared);
                string key = keys.Contains(alias) ? alias + "|" + declared.FullName : alias;

                if (!keys.Add(key))
                {
                    continue;
                }

                result.Add(new FlowEventType(alias, ClrName(declared), (declared.FullName ?? declared.Name) + ", " + declared.Assembly.GetName().Name, IsStoreOwn(declared), declared.IsInterface || declared.IsAbstract)
                {
                    Key = key,
                    NotRegistered = true,
                });

                clrByKey[key] = declared;
            }

            eventTypes =
            [
                .. result.OrderBy(static x => x.IsStoreOwn)
                    .ThenBy(static x => x.Alias, StringComparer.Ordinal)
                    .ThenBy(static x => x.Key, StringComparer.Ordinal),
            ];
        }

        /// <summary>Every type any source declares it takes in: projections, composite members and the daemon's shard filters.</summary>
        private List<Type> DeclaredByAnySource()
        {
            List<Type> declared = [];
            HashSet<object> seen = new(ReferenceEqualityComparer.Instance);

            void Walk(object source, int depth)
            {
                if (!seen.Add(source))
                {
                    return;
                }

                try
                {
                    declared.AddRange(DeclaredInputs(source).Declared);

                    if (source is CompositeProjection<IDocumentSession, IQuerySession> composite && depth < MaxCompositeDepth)
                    {
                        foreach (IProjectionSource<IDocumentSession, IQuerySession> member in composite.AllProjections())
                        {
                            Walk(member, depth + 1);
                        }
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // The source's own row carries the note.
                }
            }

            foreach (IProjectionSource<IDocumentSession, IQuerySession> source in options.Projections.All)
            {
                Walk(source, 0);
            }

            foreach (AsyncShard<IDocumentSession, IQuerySession> shard in AllShardsOf(store) ?? [])
            {
                declared.AddRange(shard.Filters.IncludedEventTypes);
            }

            return declared;
        }

        private void AddSource(ISubscriptionSource source, string? composite, int depth, HashSet<string> listed)
        {
            if (!visited.Add(source))
            {
                return;
            }

            string name = source.GetType().Name;
            FlowSourceKind kind = FlowSourceKind.Custom;
            ProjectionLifecycle lifecycle = ProjectionLifecycle.Async;
            uint version = 0;

            try
            {
                name = source.Name;
                listed.Add(name);
                lifecycle = source.Lifecycle;
                version = source.Version;
                kind = KindOf(source);

                IReadOnlyList<string> shards = composite is null ? ShardIdentities(source) : [ShardName.Compose(name, version: version).Identity];

                (List<Type> declared, bool readable) = DeclaredInputs(source);
                bool isComposite = kind == FlowSourceKind.Composite;
                FlowInput input = !isComposite && (declared.Count == 0 || !readable) ? FlowInput.Everything : FlowInput.Declared;

                List<string> also = isComposite ? [] : MatchReads(name, declared, input);
                List<string> undrawn = [];

                string? note = readable || isComposite ? null : FisherWords.FlowUnreadableInput;
                string? writesNote = null;

                if (!isComposite)
                {
                    MapOutputs(source, name, undrawn, ref writesNote);
                }

                EventFilterable? filter = source as EventFilterable;
                string? streamType = filter?.StreamType is { } stream ? ClrName(stream) : null;
                string? tagType = null;

                if (source is IAggregateProjection aggregate)
                {
                    tagType = options.EventGraph.TagTypes.FirstOrDefault(x => x.TagType == aggregate.IdentityType)?.TagType.Name;

                }

                if (isComposite && depth < MaxCompositeDepth)
                {
                    AddMembers(source, name, depth, listed, undrawn, ref note, ref writesNote);
                }

                sources.Add(new FlowSource(
                    name, kind, lifecycle, version, shards, composite, input,
                    [.. also.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                    [.. undrawn.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                    streamType, filter?.IncludeArchivedEvents ?? false, tagType, note)
                {
                    WritesNote = writesNote,
                });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                sources.Add(new FlowSource(name, kind, lifecycle, version, [], composite, FlowInput.Declared, [], [], null, false, null, FisherWords.FlowCouldNotDescribe(exception.GetType().Name)));
            }
        }

        private void AddMembers(ISubscriptionSource source, string name, int depth, HashSet<string> listed, List<string> undrawn, ref string? note, ref string? writesNote)
        {
            if (source is not CompositeProjection<IDocumentSession, IQuerySession> composite)
            {
                return;
            }

            IReadOnlyList<IProjectionSource<IDocumentSession, IQuerySession>> all;

            try
            {
                all = composite.AllProjections();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                note = FisherWords.FlowCouldNotListMembers(exception.GetType().Name);
                return;
            }

            HashSet<Type> memberTypes = [];

            foreach (IProjectionSource<IDocumentSession, IQuerySession> member in all)
            {
                AddSource(member, name, depth + 1, listed);

                try
                {
                    foreach (Type published in member.PublishedTypes())
                    {
                        memberTypes.Add(published);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // The member's own row carries the note.
                }
            }

            try
            {
                MapPublished(name, [.. composite.PublishedTypes().Where(x => !memberTypes.Contains(x))], null, undrawn);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                writesNote = FisherWords.FlowCouldNotDescribeWrites(exception.GetType().Name);
            }
        }

        private static FlowSourceKind KindOf(ISubscriptionSource source)
        {
            if (source is IProjectionWrapper { InnerProjection: not ProjectionBase })
            {
                return FlowSourceKind.Custom;
            }

            return source.Type switch
            {
                SubscriptionType.SingleStreamProjection => FlowSourceKind.SingleStream,
                SubscriptionType.MultiStreamProjection => FlowSourceKind.MultiStream,
                SubscriptionType.FlatTableProjection => FlowSourceKind.FlatTable,
                SubscriptionType.EventProjection => FlowSourceKind.EventProjection,
                SubscriptionType.CompositeProjection => FlowSourceKind.Composite,
                SubscriptionType.Subscription => FlowSourceKind.Subscription,
                _ => FlowSourceKind.Custom,
            };
        }

        private static (List<Type> Declared, bool Readable) DeclaredInputs(object source)
        {
            IEnumerable<Type>? types = source switch
            {
                IAggregateProjection aggregation => aggregation.AllEventTypes,
                EventFilterable filterable => filterable.IncludedEventTypes,
                _ => null,
            };

            return types is null ? ([], false) : ([.. types.Distinct()], true);
        }

        private List<string> MatchReads(string source, List<Type> declared, FlowInput input)
        {
            if (input == FlowInput.Everything)
            {
                return [];
            }

            List<Type> ordered = [.. declared.OrderBy(static x => x.FullName ?? x.Name, StringComparer.Ordinal)];
            HashSet<Type> matched = [];

            foreach (FlowEventType flow in eventTypes)
            {
                Type clr = clrByKey[flow.Key];
                Type? exact = ordered.FirstOrDefault(x => x == clr);

                if (exact is not null)
                {
                    matched.Add(exact);
                    reads.Add(new FlowRead(flow.Key, source, null));
                    continue;
                }

                Type? via = ordered.FirstOrDefault(x => clr.CanBeCastTo(x));

                if (via is not null)
                {
                    matched.Add(via);
                    reads.Add(new FlowRead(flow.Key, source, ClrName(via)));
                }
            }

            return [.. ordered.Where(x => !matched.Contains(x)).Select(ClrName)];
        }

        private void MapOutputs(ISubscriptionSource source, string name, List<string> undrawn, ref string? writesNote)
        {
            Type? live = source is IAggregateProjection { Lifecycle: ProjectionLifecycle.Live } aggregation ? aggregation.AggregateType : null;

            if (live is not null)
            {
                FlowOutput output = new("a:" + (live.FullName ?? live.Name), FlowOutputKind.LiveAggregate, ClrName(live), "folded live, not stored", CollectionColorizer.HueFor(ClrName(live)));
                outputs.TryAdd(output.Key, output);
                writes.Add(new FlowWrite(name, output.Key, null));
            }

            Type[] published;

            try
            {
                published = source is IPublishesTypes publishes ? [.. publishes.PublishedTypes()] : [];
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                writesNote = FisherWords.FlowCouldNotDescribeWrites(exception.GetType().Name);
                return;
            }

            MapPublished(name, published, live, undrawn);
        }

        private void MapPublished(string name, IEnumerable<Type> published, Type? live, List<string> undrawn)
        {
            foreach (Type type in published.Distinct())
            {
                if (type == live)
                {
                    continue;
                }

                if (documents.TryGetValue(type, out DocumentMapping? mapping))
                {
                    string key = "d:" + mapping.Alias;
                    outputs.TryAdd(key, new FlowOutput(key, FlowOutputKind.Document, mapping.Alias, ClrName(mapping.DocumentType), CollectionColorizer.HueFor(mapping.Alias))
                    {
                        Alias = mapping.Alias,
                    });
                    writes.Add(new FlowWrite(name, key, null));
                }
                else
                {
                    undrawn.Add(ClrName(type));
                }
            }
        }

        private string? AddSubscriptions(HashSet<string> listed)
        {
            IReadOnlyList<AsyncShard<IDocumentSession, IQuerySession>>? shards = AllShardsOf(store);

            if (shards is null)
            {
                return FisherWords.FlowSubscriptionsUnavailable;
            }

            try
            {
                foreach (IGrouping<string, AsyncShard<IDocumentSession, IQuerySession>> group in shards
                             .Where(x => !listed.Contains(x.Name.Name))
                             .GroupBy(static x => x.Name.Name, StringComparer.OrdinalIgnoreCase))
                {
                    AsyncShard<IDocumentSession, IQuerySession> first = group.First();
                    EventFilterable filters = first.Filters;
                    List<Type> declared = [.. filters.IncludedEventTypes.Distinct()];

                    FlowInput input = declared.Count == 0 ? FlowInput.Everything : FlowInput.Declared;
                    List<string> also = MatchReads(group.Key, declared, input);
                    string? stream = filters.StreamType is { } type ? ClrName(type) : null;

                    sources.Add(new FlowSource(
                        group.Key, FlowSourceKind.Subscription, ProjectionLifecycle.Async, first.Name.Version,
                        [.. group.Select(static x => x.Name.Identity).Distinct(StringComparer.OrdinalIgnoreCase)],
                        null, input, [.. also.Order(StringComparer.Ordinal)], [], stream, filters.IncludeArchivedEvents, null, null));
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return FisherWords.FlowSubscriptionsUnavailable;
            }

            return null;
        }

        private static IReadOnlyList<string> ShardIdentities(ISubscriptionSource source)
        {
            ShardName[] shards;

            try
            {
                shards = source.ShardNames();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return [source.Name + ":All"];
            }

            return shards.Length == 0 ? [source.Name + ":All"] : [.. shards.Select(static x => x.Identity)];
        }
    }
}
