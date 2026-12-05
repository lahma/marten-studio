using System.Collections.Concurrent;
using System.Reflection;

using Fisher;

using JasperFx;
using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Daemon;
using JasperFx.Events.Subscriptions;

using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// Fisher's aggregator for one aggregate type, closed over it (<see cref="FisherAggregateFolders.FolderFor" />): the one fold time travel, the stepper and the compaction dialog's check share.
/// </summary>
internal interface IFisherAggregateFolder
{
    /// <summary>The aggregate type the folder is closed over.</summary>
    Type AggregateType { get; }

    /// <summary>
    /// <c>Projections.AggregatorFor&lt;T&gt;().BuildAsync(events, session, state, token)</c>: Fisher's own fold of <paramref name="events" /> onto <paramref name="state" />, and nothing else.
    /// </summary>
    /// <param name="options">The store's own configuration.</param>
    /// <param name="state">The aggregate to fold onto, or <see langword="null" /> for none. The aggregator may change it in place.</param>
    /// <param name="events">The events, in version order.</param>
    /// <param name="cancellationToken">Cancels the fold, as far as the projection's code honours it.</param>
    /// <returns>The aggregate after the events, or <see langword="null" /> for none.</returns>
    Task<object?> FoldAsync(StoreOptions options, object? state, IReadOnlyList<IEvent> events, CancellationToken cancellationToken);

    /// <summary>Puts the stream's id on the aggregate as Fisher's own replay does, where the type has a settable identity of the stream's type.</summary>
    void SetIdentity(object aggregate, object streamId);

    /// <summary>The aggregate as the store's own serializer writes it with the stream's id on it, and the aggregate itself left as the fold made it.</summary>
    string ToJson(StoreOptions options, object aggregate, object streamId);

    /// <summary>Whether this store's aggregator for the type folds one event at a time, and why not when it does not.</summary>
    AggregateStepShape ShapeOf(StoreOptions options);
}

/// <summary>
/// The aggregate types a Fisher store's streams can be replayed into, and the folder for each.
/// </summary>
/// <remarks>
/// <para>
/// <b>No session.</b> Fisher's aggregator takes the session a fold runs in and passes it to the projection's own code. The studio opens none (D54: a session is what a read never opens), so the
/// aggregator is handed <see langword="null" />. JasperFx's own fold never reads it (<c>BuildAsync</c>, <c>DetermineActionAsync</c> and the evolvers only pass it on), so a projection whose
/// <c>Apply</c> does not ask for a session folds exactly as it does in Fisher; one that does ask throws on it, and that is the event the stepper stops at, shown as what the projection threw.
/// </para>
/// <para>
/// <b>Closing the generic.</b> The aggregator is generic in the aggregate and the studio only holds a <see cref="Type" />, so a generic is closed over it at run time, once a type, and cached.
/// </para>
/// </remarks>
internal static class FisherAggregateFolders
{
    private static readonly ConcurrentDictionary<Type, IFisherAggregateFolder> Folders = new();

    /// <summary>
    /// The aggregate types this store's streams can be replayed into: every registered single-stream projection first, then every document type the store maps, as the manual fallback.
    /// </summary>
    /// <param name="options">The store's own configuration.</param>
    /// <returns>The candidates, projections first, each type appearing once.</returns>
    public static IReadOnlyList<AggregateTypeCandidate> Candidates(StoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        StreamIdentity identity = options.EventGraph.StreamIdentity;
        List<AggregateTypeCandidate> candidates = [];
        HashSet<Type> seen = [];

        foreach (IAggregateProjection aggregation in options.Projections.AllAggregateProjections())
        {
            if (aggregation.Scope != AggregationScope.SingleStream
                || !Matches(aggregation.IdentityType, identity)
                || !IsUsable(aggregation.AggregateType)
                || !seen.Add(aggregation.AggregateType))
            {
                continue;
            }

            candidates.Add(Describe(aggregation.AggregateType, AggregateCandidateSource.SingleStreamProjection) with
            {
                ProjectionName = (aggregation as ISubscriptionSource)?.Name,
            });
        }

        foreach (global::Fisher.Storage.DocumentMapping mapping in options.Schema.AllMappings())
        {
            Type type = mapping.DocumentType;

            if (IsUsable(type) && seen.Add(type))
            {
                candidates.Add(Describe(type, AggregateCandidateSource.DocumentType));
            }
        }

        return candidates;
    }

    /// <summary>The folder for one aggregate type: Fisher's aggregator for it, closed over it once and cached.</summary>
    /// <param name="aggregateType">The aggregate type, which must be a reference type.</param>
    /// <exception cref="ArgumentException">The type cannot be an aggregate at all.</exception>
    public static IFisherAggregateFolder FolderFor(Type aggregateType)
    {
        ArgumentNullException.ThrowIfNull(aggregateType);

        if (!IsUsable(aggregateType))
        {
            throw new ArgumentException("'" + aggregateType.Name + "' cannot be an aggregate: Fisher's aggregator is constrained to reference types.", nameof(aggregateType));
        }

        return Folders.GetOrAdd(aggregateType, static type => (IFisherAggregateFolder) Activator.CreateInstance(typeof(Folder<>).MakeGenericType(type))!);
    }

    /// <summary>Binds a folder to the store's options: the kit's folder, whose members take no store type.</summary>
    /// <param name="folder">The aggregate type's folder.</param>
    /// <param name="options">The store's own configuration.</param>
    public static IBoundAggregateFolder Bind(IFisherAggregateFolder folder, StoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(options);

        return new BoundFolder(folder, options);
    }

    /// <summary>Starts a walk of one stream: the kit's walk over Fisher's folder, in Fisher's words.</summary>
    /// <param name="folder">The aggregate type's folder.</param>
    /// <param name="options">The store's own configuration.</param>
    /// <param name="streamId">The stream, parsed against the store's stream identity.</param>
    /// <param name="limit">How many events a walk from the start may fold; <see cref="AggregateWalk.FromTheStartLimit" /> outside tests.</param>
    public static AggregateWalk WalkOf(IFisherAggregateFolder folder, StoreOptions options, object streamId, int limit = AggregateWalk.FromTheStartLimit) =>
        new(Bind(folder, options), streamId, Words, limit);

    /// <summary>The walk's refusals in Fisher's words.</summary>
    private static readonly AggregateWalkWords Words = new(FisherStoreText.Instance, FisherWords.StepFromTheStartPastLimit, FisherWords.StepCompactedFromTheStart);

    /// <summary>
    /// Time travel's replay of events already read: no events is no aggregate, a version past the stream's last event is no aggregate, otherwise the whole fold with no state and then the
    /// stream's id on the aggregate.
    /// </summary>
    /// <remarks>
    /// The past-the-end rule is <c>AggregateStreamToLastKnownAsync</c>'s (fisher#687), not <c>AggregateStreamAsync</c>'s: Fisher's own <c>AggregateStreamAsync</c> answers the stream's last state for
    /// a version past its end, which a time-travel view would show as the state at a version the stream never reached. The page says the stream never got that version instead
    /// (<see cref="AggregateMissingReason.VersionPastEnd" />).
    /// </remarks>
    /// <param name="folder">The aggregate type's folder.</param>
    /// <param name="options">The store's own configuration.</param>
    /// <param name="streamId">The stream id, parsed against the store's identity.</param>
    /// <param name="events">The stream's events up to the version, in order.</param>
    /// <param name="version">The version replayed to; zero means the whole stream.</param>
    /// <param name="cancellationToken">Cancels the replay.</param>
    /// <returns>The aggregate, or <see langword="null" /> when the replay produced nothing.</returns>
    public static async Task<object?> AggregateAtVersionAsync(
        IFisherAggregateFolder folder,
        StoreOptions options,
        object streamId,
        IReadOnlyList<IEvent> events,
        long version,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);

        if (events.Count == 0 || (version != 0 && version > events[^1].Version))
        {
            return null;
        }

        object? aggregate = await folder.FoldAsync(options, null, events, cancellationToken).ConfigureAwait(false);

        if (aggregate is not null)
        {
            folder.SetIdentity(aggregate, streamId);
        }

        return aggregate;
    }

    /// <summary>Whether a type can be an aggregate at all: a reference type that can be created.</summary>
    internal static bool IsUsable(Type type) =>
        !type.IsValueType && !type.ContainsGenericParameters && !type.IsAbstract && !type.IsInterface;

    private static bool Matches(Type? identityType, StreamIdentity identity) =>
        identity == StreamIdentity.AsString ? identityType == typeof(string) : identityType == typeof(Guid);

    private static AggregateTypeCandidate Describe(Type type, AggregateCandidateSource source) =>
        new(type, type.Name, type.FullName ?? type.Name, source);

    private sealed class BoundFolder : IBoundAggregateFolder
    {
        private readonly IFisherAggregateFolder folder;
        private readonly StoreOptions options;

        public BoundFolder(IFisherAggregateFolder folder, StoreOptions options)
        {
            this.folder = folder;
            this.options = options;
        }

        public Type AggregateType => folder.AggregateType;

        public Task<object?> FoldAsync(object? state, IReadOnlyList<IEvent> events, CancellationToken cancellationToken) =>
            folder.FoldAsync(options, state, events, cancellationToken);

        public void SetIdentity(object aggregate, object streamId) => folder.SetIdentity(aggregate, streamId);

        public string ToJson(object aggregate, object streamId) => folder.ToJson(options, aggregate, streamId);

        public AggregateStepShape ShapeOf() => folder.ShapeOf(options);
    }

    private sealed class Folder<T> : IFisherAggregateFolder where T : class
    {
        public Type AggregateType => typeof(T);

        public async Task<object?> FoldAsync(StoreOptions options, object? state, IReadOnlyList<IEvent> events, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(events);

            // No session: see the class remarks.
            return await options.Projections.AggregatorFor<T>().BuildAsync(events, null!, (T?) state, cancellationToken).ConfigureAwait(false);
        }

        public void SetIdentity(object aggregate, object streamId) => Identity.TrySet(aggregate, streamId);

        public string ToJson(StoreOptions options, object aggregate, object streamId)
        {
            ArgumentNullException.ThrowIfNull(options);

            // What the aggregate held before: a fold that goes on from it goes on from what Fisher's own would have, so an Apply that reads the id must not see one the studio put
            // there to draw a step.
            object? previous = Identity.Get(aggregate);
            Identity.TrySet(aggregate, streamId);

            try
            {
                return options.Serializer.ToJson(aggregate);
            }
            finally
            {
                Identity.Restore(aggregate, previous);
            }
        }

        public AggregateStepShape ShapeOf(StoreOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            return AggregateStepShapes.Of(options.Projections.AggregatorFor<T>(), typeof(T), FisherStoreText.Instance);
        }
    }

    /// <summary>The aggregate's identity member, read and written the way Fisher's own replay does: an <c>[Identity]</c> member or an <c>Id</c>, of the stream's type.</summary>
    private static class Identity
    {
        private static readonly ConcurrentDictionary<Type, MemberInfo?> Members = new();

        public static object? Get(object aggregate) => Member(aggregate) switch
        {
            PropertyInfo property => property.GetValue(aggregate),
            FieldInfo field => field.GetValue(aggregate),
            _ => null,
        };

        public static void TrySet(object aggregate, object streamId)
        {
            Type? wanted = streamId is Guid ? typeof(Guid) : typeof(string);

            switch (Member(aggregate))
            {
                case PropertyInfo { CanWrite: true } property when property.PropertyType == wanted:
                    property.SetValue(aggregate, streamId);
                    break;
                case FieldInfo { IsInitOnly: false } field when field.FieldType == wanted:
                    field.SetValue(aggregate, streamId);
                    break;
            }
        }

        public static void Restore(object aggregate, object? previous)
        {
            switch (Member(aggregate))
            {
                case PropertyInfo { CanWrite: true } property when previous is null || property.PropertyType == previous.GetType():
                    property.SetValue(aggregate, previous);
                    break;
                case FieldInfo { IsInitOnly: false } field when previous is null || field.FieldType == previous.GetType():
                    field.SetValue(aggregate, previous);
                    break;
            }
        }

        private static MemberInfo? Member(object aggregate) =>
            Members.GetOrAdd(aggregate.GetType(), static type => DocumentIdentity.FindIdMember(type));
    }
}
