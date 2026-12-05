using System.CodeDom.Compiler;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;

using Fisher;

using JasperFx;
using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Daemon;
using JasperFx.Events.Subscriptions;

using DataStudio.Services.Json;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Settings;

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

            return FisherStepShapes.Of(options.Projections.AggregatorFor<T>(), typeof(T));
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

/// <summary>
/// What a store's aggregator is, as far as stepping it goes: read off its runtime type once per type.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it is asked.</b> Fisher's <c>IAggregator&lt;T&gt;.BuildAsync</c> folds a batch. For a projection whose dispatch is one of JasperFx's per-event loops - every generated dispatcher, and the
/// <c>Evolve</c>/<c>EvolveAsync</c> overrides - folding events 1..N is folding 1..N-1 and then N, so the stepper may fold one event at a time. Two things break that, and both are recognised here
/// rather than guessed at: a projection that overrides <c>DetermineAction</c> or <c>DetermineActionAsync</c> with code of its own (not generated), and an event registered with
/// <c>DeleteEvent&lt;T&gt;()</c>. An aggregator that is not a <c>JasperFxAggregationProjectionBase</c> at all is a shape the studio has not read, and is folded from the start too.
/// </para>
/// </remarks>
internal static class FisherStepShapes
{
    private static readonly ConcurrentDictionary<(Type Aggregator, Type Aggregate), Inspection> Inspections = new();

    /// <summary>The shape of one store's aggregator for <paramref name="aggregateType" />.</summary>
    /// <param name="aggregator">What <c>AggregatorFor&lt;T&gt;()</c> answered.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    public static AggregateStepShape Of(object aggregator, Type aggregateType)
    {
        ArgumentNullException.ThrowIfNull(aggregator);
        ArgumentNullException.ThrowIfNull(aggregateType);

        Inspection inspection = Inspections.GetOrAdd((aggregator.GetType(), aggregateType), static key => Inspect(key.Aggregator, key.Aggregate));
        Func<IEvent, bool> isDeleteEvent = static _ => false;

        if (inspection.MatchesAnyDeleteType is { } method)
        {
            Func<IReadOnlyList<IEvent>, bool> matches = method.CreateDelegate<Func<IReadOnlyList<IEvent>, bool>>(aggregator);
            isDeleteEvent = e => matches([e]);
        }

        return new AggregateStepShape(inspection.Mode, inspection.Reason, isDeleteEvent);
    }

    private static Inspection Inspect(Type runtime, Type aggregateType)
    {
        StoreText text = FisherStoreText.Instance;
        Type? projection = AggregationBase(runtime, aggregateType);

        if (projection is null)
        {
            return new Inspection(AggregateStepMode.FromTheStart, text.FoldedFromTheStartReason(aggregateType.Name, Name(runtime)), null);
        }

        MethodInfo? matches = projection.GetMethod("MatchesAnyDeleteType", BindingFlags.Public | BindingFlags.Instance, [typeof(IReadOnlyList<IEvent>)]);

        if (OwnBatchDispatch(runtime, projection) is { } own)
        {
            return new Inspection(AggregateStepMode.FromTheStart, text.BatchOverrideReason(Name(runtime), own), matches);
        }

        return new Inspection(AggregateStepMode.EventByEvent, null, matches);
    }

    private static Type? AggregationBase(Type runtime, Type aggregateType)
    {
        for (Type? type = runtime; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(JasperFxAggregationProjectionBase<,,,>)
                && type.GetGenericArguments()[0] == aggregateType)
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>
    /// The name of the batch dispatch the projection overrides with its own code - <c>DetermineAction</c> or <c>DetermineActionAsync</c> - or <see langword="null" />: JasperFx's own test, declared
    /// outside JasperFx.Events and overriding its declaration, with a generated override (a per-event loop) not counted.
    /// </summary>
    private static string? OwnBatchDispatch(Type runtime, Type projection)
    {
        Assembly jasperFx = typeof(IEvent).Assembly;

        foreach (string name in (string[]) ["DetermineAction", "DetermineActionAsync"])
        {
            MethodInfo? declaration = projection.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal) && x.DeclaringType == projection);

            if (declaration is null)
            {
                continue;
            }

            Type[] parameters = [.. declaration.GetParameters().Select(static x => x.ParameterType)];

            bool overridden = runtime.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(x => string.Equals(x.Name, name, StringComparison.Ordinal)
                            && x.GetParameters().Select(static p => p.ParameterType).SequenceEqual(parameters))
                .Any(x => x.DeclaringType is { } owner
                          && owner.Assembly != jasperFx
                          && x.GetBaseDefinition().DeclaringType?.Assembly == jasperFx
                          && !x.IsDefined(typeof(GeneratedCodeAttribute), inherit: false));

            if (overridden)
            {
                return name;
            }
        }

        return null;
    }

    private static string Name(Type type) =>
        type.IsGenericType ? type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)] : type.Name;

    private sealed record Inspection(AggregateStepMode Mode, string? Reason, MethodInfo? MatchesAnyDeleteType);
}

/// <summary>
/// A stream folded into one aggregate one event at a time, as the stepper walks it: each event fed is folded with the folder's one fold, and a failure is the event that was being folded.
/// </summary>
/// <remarks>
/// Bounded: event by event the walk holds the aggregate and nothing else, so a stream of any length can be walked with its events streamed past it. Folding from the start needs every event so far,
/// so the walk keeps the first <see cref="FromTheStartLimit" /> it is fed and refuses beyond them. The fold is Fisher's aggregator, which calls the projection's own <c>Create</c>,
/// <c>Apply</c>, <c>ShouldDelete</c> or <c>Evolve</c> - exactly what time travel runs.
/// </remarks>
internal sealed class FisherAggregateWalk
{
    /// <summary>The most events a walk that folds from the start will fold, and so keep.</summary>
    public const int FromTheStartLimit = 2_000;

    private readonly IFisherAggregateFolder folder;
    private readonly StoreOptions options;
    private readonly object streamId;
    private readonly AggregateStepShape shape;
    private readonly int limit;
    private List<IEvent>? fed = [];
    private object? state;
    private bool compacted;

    /// <summary>Starts a walk at the stream's beginning: no events, no aggregate.</summary>
    /// <param name="folder">The aggregate type's folder.</param>
    /// <param name="options">The store's own configuration.</param>
    /// <param name="streamId">The stream, parsed against the store's stream identity.</param>
    /// <param name="limit">How many events a walk from the start may fold; <see cref="FromTheStartLimit" /> outside tests.</param>
    public FisherAggregateWalk(IFisherAggregateFolder folder, StoreOptions options, object streamId, int limit = FromTheStartLimit)
    {
        this.folder = folder ?? throw new ArgumentNullException(nameof(folder));
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.streamId = streamId ?? throw new ArgumentNullException(nameof(streamId));
        this.limit = Math.Max(1, limit);

        shape = folder.ShapeOf(options);
        Mode = shape.Mode;
        ModeReason = shape.Reason;
    }

    /// <summary>How the walk is folding now. It moves from event by event to from the start at a delete event, never back.</summary>
    public AggregateStepMode Mode { get; private set; }

    /// <summary>Why it folds from the start, when it does.</summary>
    public string? ModeReason { get; private set; }

    /// <summary>How many events have been folded.</summary>
    public long Count { get; private set; }

    /// <summary>Whether there is an aggregate after the last event.</summary>
    public bool HasAggregate => state is not null;

    /// <summary>Folds the next event of the stream.</summary>
    /// <param name="next">The event, in version order after the last one fed.</param>
    /// <param name="cancellationToken">Cancels the fold; a cancellation is never reported as the event's failure.</param>
    /// <returns>Whether it folded, what it threw, or that the walk cannot fold it from the start.</returns>
    public async Task<FisherWalkOutcome> FeedAsync(IEvent next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);

        // Before each event, not only inside the fold: a generated dispatch never looks at the token.
        cancellationToken.ThrowIfCancellationRequested();

        if (fed is not null)
        {
            fed.Add(next);

            if (fed.Count > limit)
            {
                fed = null;
            }
        }

        compacted |= next.Data is { } data && data.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(Compacted<>);

        if (Mode == AggregateStepMode.EventByEvent && shape.IsDeleteEvent(next))
        {
            Mode = AggregateStepMode.FromTheStart;
            ModeReason = FisherStoreText.Instance.DeleteEventReason(string.IsNullOrEmpty(next.EventTypeName) ? next.EventType.Name : next.EventTypeName);
        }

        if (Mode == AggregateStepMode.FromTheStart)
        {
            if (fed is null)
            {
                return FisherWalkOutcome.Refused(FisherWords.StepFromTheStartPastLimit(limit.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
            }

            // A Compacted<T> event carries its snapshot as an object of its own, which a fold starts from and a projection that changes its aggregate in place changes - so a second fold
            // from the start would begin from a snapshot the first one changed.
            if (compacted)
            {
                return FisherWalkOutcome.Refused(FisherWords.StepCompactedFromTheStart);
            }
        }

        try
        {
            state = Mode == AggregateStepMode.EventByEvent
                ? await folder.FoldAsync(options, state, [next], cancellationToken).ConfigureAwait(false)
                : await folder.FoldAsync(options, null, fed!, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The event being folded is the one that threw, by construction: the fold through the event before it did not.
            return FisherWalkOutcome.Failed(StepFailure.From(exception));
        }

        Count++;
        return FisherWalkOutcome.Folded;
    }

    /// <summary>The aggregate now, as the store's serializer writes it, or <see langword="null" /> for none.</summary>
    public string? StateJson() => state is null ? null : folder.ToJson(options, state, streamId);
}

/// <summary>What feeding one event to a <see cref="FisherAggregateWalk" /> did.</summary>
/// <param name="Kind">Folded, failed or refused.</param>
/// <param name="Failure">What the projection threw, when it failed.</param>
/// <param name="Refusal">Why the walk will not fold it, when it refused.</param>
internal readonly record struct FisherWalkOutcome(FisherWalkOutcomeKind Kind, StepFailure? Failure, string? Refusal)
{
    /// <summary>The event was folded.</summary>
    public static FisherWalkOutcome Folded => new(FisherWalkOutcomeKind.Folded, null, null);

    /// <summary>Folding the event threw.</summary>
    public static FisherWalkOutcome Failed(StepFailure failure) => new(FisherWalkOutcomeKind.Failed, failure, null);

    /// <summary>The walk folds from the start and cannot fold this event that way.</summary>
    public static FisherWalkOutcome Refused(string reason) => new(FisherWalkOutcomeKind.Refused, null, reason);
}

/// <summary>The three things feeding an event can do.</summary>
internal enum FisherWalkOutcomeKind
{
    /// <summary>Folded.</summary>
    Folded,

    /// <summary>Folding it threw; the walk is over.</summary>
    Failed,

    /// <summary>The walk folds from the start and cannot fold it that way - past the limit, or a compacted stream.</summary>
    Refused,
}

/// <summary>A dotted JSON path a visitor typed, and the value it names in an aggregate's JSON.</summary>
internal static class FisherStepPaths
{
    private const string Absent = "\u0000absent";

    /// <summary>Reads <c>total</c>, <c>items[0].sku</c>, <c>$.items[0].sku</c> or <c>["odd key"].x</c> into segments; a blank path is <see langword="false" />.</summary>
    public static bool TryParse(string? text, out IReadOnlyList<JsonPathSegment> segments)
    {
        string trimmed = (text ?? string.Empty).Trim();

        if (trimmed.StartsWith('$'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.StartsWith('.'))
        {
            trimmed = trimmed[1..];
        }

        segments = JsonPathExpressions.ParseDotPath(trimmed);
        return segments.Count > 0;
    }

    /// <summary>The path in JSONPath form, as the diff names it.</summary>
    public static string Display(IReadOnlyList<JsonPathSegment> segments) => JsonPathExpressions.ToJsonPath(segments);

    /// <summary>The value at the path, canonical - or one marker for "not there", whether the member or the whole aggregate is missing.</summary>
    public static string ValueAt(string? json, IReadOnlyList<JsonPathSegment> segments)
    {
        if (json is null || !JsonCanonicalizer.TryCanonicalize(json, out JsonNode? node, out _))
        {
            return Absent;
        }

        foreach (JsonPathSegment segment in segments)
        {
            node = Child(node, segment);

            if (node is null)
            {
                return Absent;
            }
        }

        return JsonCanonicalizer.ToCanonicalString(node);
    }

    private static JsonNode? Child(JsonNode? node, JsonPathSegment segment)
    {
        if (segment.Key is { } key)
        {
            return node is JsonObject obj && obj.TryGetPropertyValue(key, out JsonNode? member) ? member : null;
        }

        return node is JsonArray array && segment.Index >= 0 && segment.Index < array.Count ? array[segment.Index] : null;
    }
}
