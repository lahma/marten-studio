using System.Collections.Concurrent;

using JasperFx.Events;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Daemon;
using JasperFx.Events.Subscriptions;

using Marten;
using Marten.Events.Aggregation;
using Marten.Exceptions;
using Marten.Internal;
using Marten.Schema;

namespace DataStudio.Marten.Services.Events;

/// <summary>
/// Finds the aggregate types a stream can be replayed into, and folds a stream's events into one with Marten's own
/// aggregator for a <see cref="Type" /> only known at run time.
/// </summary>
/// <remarks>
/// <para>
/// <b>Discovery.</b> Marten's <c>SingleStreamProjection&lt;TDoc,TId&gt;</c> derives from
/// <c>JasperFx.Events.Aggregation.JasperFxSingleStreamProjectionBase&lt;…&gt;</c>, which implements both
/// <see cref="ISubscriptionSource" /> and <see cref="IAggregateProjection" /> - so every row of
/// <c>store.Options.Events.Projections()</c> that is an aggregation answers <c>AggregateType</c>,
/// <c>IdentityType</c> and <c>Scope</c> directly, and there is no need to take apart the generic
/// arguments of <c>ImplementationType</c>. <c>Snapshot&lt;T&gt;()</c> goes the same way: it closes
/// <c>SingleStreamProjection&lt;T, TId&gt;</c> for you (verified against Marten 9.35's
/// <c>ProjectionOptions.SingleStreamProjection&lt;T&gt;</c>).
/// </para>
/// <para>
/// The interface cast is nevertheless not enough on its own. A container-scoped or composite
/// registration wraps the projection in a source that is an <see cref="ISubscriptionSource" /> but not an
/// <see cref="IAggregateProjection" /> - <c>ScopedProjectionWrapper</c>, <c>CompositeProjectionSource</c>
/// and friends - and for those the only thing left is <see cref="ISubscriptionSource.ImplementationType" />,
/// whose base chain still carries <c>TDoc</c> as the first generic argument of
/// <c>JasperFxAggregationProjectionBase&lt;TDoc,TId,…&gt;</c>. So both routes are tried, in that order.
/// </para>
/// <para>
/// <b>"Whose stream matches".</b> A single-stream projection keyed by <see cref="Guid" /> cannot be
/// replayed from a string-identified store and the reverse is equally meaningless, so a candidate is kept
/// only when its identity type agrees with the store's <see cref="StreamIdentity" />. Value types are
/// dropped as well: <c>AggregatorFor&lt;T&gt;</c> is constrained <c>where T : class</c>.
/// </para>
/// <para>
/// Worth knowing about that check: Marten 9.35 refuses the mismatch itself, in
/// <c>ProjectionGraph.AssertValidity</c>, so <c>DocumentStore.For</c> throws
/// <c>InvalidProjectionException</c> ("Id type mismatch") before a store carrying one can exist. The
/// filter therefore never fires on a store that was built at all. It stays because the wrapper path below
/// reads generic arguments off <c>ImplementationType</c> rather than off a validated registration, and
/// because the interface route may one day see a source Marten did not validate.
/// </para>
/// <para>
/// <b>The call.</b> Marten's aggregator is generic in the aggregate, and the studio only ever holds a
/// <see cref="Type" />, so closing a generic over it at run time is the only route - which AGENTS.md allows here, and
/// this is the one place it happens. It is paid once per aggregate type: the closed <see cref="IAggregateFolder" /> is
/// cached process-wide, so the reflection cost is not on the stepper's per-click path.
/// </para>
/// <para>
/// <b>One fold.</b> Time travel and the stepper (M1) both fold through <see cref="IAggregateFolder.FoldAsync" /> - Marten's
/// <c>AggregatorFor&lt;T&gt;().BuildAsync(events, session, state, token)</c> and nothing else. Time travel hands it every
/// event up to a version and no state; the stepper hands it one event and the state before it, or - for the projections
/// whose fold is not one event at a time (<see cref="AggregateStepShape" />) - every event from the first, again. Neither
/// re-implements a dispatch, and neither calls <c>DetermineActionAsync</c> or a projection's <c>Evolve</c> itself.
/// </para>
/// <para>
/// <b>Not <c>AggregateStreamAsync&lt;T&gt;</c> any more, and why.</b> That call reads the stream through
/// <c>FetchStreamAsync</c>, which opens with <c>EnsureStorageExistsAsync(typeof(IEvent))</c> (read at Marten
/// <c>V9.39.0</c> and <c>V9.50.2</c>): under the database's own <c>AutoCreate</c>, the event store's migration,
/// its dependent features and - on a store with a HiLo id - <c>mt_hilo</c>, the first time the process asks
/// (AGENTS.md hard rule 14). So the caller reads the events with the studio's own SQL and Marten's own event
/// selector (<c>StreamReadQueries.BuildReplayEvents</c>), and this folds them exactly as
/// <c>QueryEventStore.AggregateStreamAsync</c> does after its fetch: nothing for no events, nothing for a
/// version past the end, <c>ProjectionGraph.AggregatorFor&lt;T&gt;().BuildAsync</c>, then the stream's id set on
/// the aggregate through the type's own document storage when it has an identity.
/// </para>
/// </remarks>
internal static class AggregateStreamInvoker
{
    /// <summary>One folder per aggregate type, closed over it once.</summary>
    private static readonly ConcurrentDictionary<Type, IAggregateFolder> Folders = new();

    /// <summary>
    /// The aggregate types this store's streams can be replayed into: every registered single-stream
    /// projection first, then every document type the store knows, as the manual fallback.
    /// </summary>
    /// <param name="options">The store's own configuration - nothing here is guessed.</param>
    /// <param name="isVisible">
    /// <c>MartenOptions.IsDocumentTypeVisible</c>, or <see langword="null" /> for every type. A type it
    /// hides is not a candidate at all: the picker would print its name, and a replay would put its state on
    /// the screen that the Documents browser never shows.
    /// </param>
    /// <returns>The candidates, projections first, each type appearing once.</returns>
    /// <remarks>
    /// <para>
    /// The two halves are not the same claim, which is why they carry different
    /// <see cref="AggregateCandidateSource" /> values and the picker labels them differently.
    /// <see cref="AggregateCandidateSource.SingleStreamProjection" /> means the store itself registers a
    /// projection that aggregates this type from a single stream keyed the way this store's streams are
    /// keyed: replaying into it is what the store already does on every append, and it will work.
    /// <see cref="AggregateCandidateSource.DocumentType" /> means only that the store knows the type -
    /// the replay will ask Marten's <c>AggregatorFor&lt;T&gt;</c> to build an
    /// aggregator for it, which throws for a type with no <c>Create</c>/<c>Apply</c> for any of the
    /// stream's events. That is a "try any type (may fail)" affordance and the screen says so.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<AggregateTypeCandidate> Candidates(
        IReadOnlyStoreOptions options,
        Func<Type, bool>? isVisible = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        StreamIdentity identity = options.Events.StreamIdentity;

        List<AggregateTypeCandidate> candidates = [];
        HashSet<Type> seen = [];

        foreach (ISubscriptionSource source in options.Events.Projections())
        {
            Type? aggregate = SingleStreamAggregateType(source, identity);
            if (aggregate is not null && IsUsable(aggregate) && IsShown(aggregate, isVisible) && seen.Add(aggregate))
            {
                // The registration's own name, so a dead letter - which names its projection - can open the stepper on
                // the aggregate that projection folds (M1).
                candidates.Add(Describe(aggregate, AggregateCandidateSource.SingleStreamProjection) with { ProjectionName = source.Name });
            }
        }

        foreach (IDocumentType documentType in options.AllKnownDocumentTypes())
        {
            Type candidate = documentType.DocumentType;
            if (IsUsable(candidate) && IsShown(candidate, isVisible) && seen.Add(candidate))
            {
                candidates.Add(Describe(candidate, AggregateCandidateSource.DocumentType));
            }
        }

        return candidates;
    }

    /// <summary>
    /// Folds <paramref name="events" /> - <paramref name="streamId" />'s events up to <paramref name="version" />,
    /// already read - into <paramref name="aggregateType" />.
    /// </summary>
    /// <param name="session">
    /// A session on the scope's own store, database and tenant. It runs nothing itself: it is what Marten's aggregator
    /// is handed, so an <c>Apply</c> method that reads reference data reads it where the replay is.
    /// </param>
    /// <param name="aggregateType">The aggregate type, which must be a reference type.</param>
    /// <param name="streamId">The stream id, already parsed to a <see cref="Guid" /> or a string.</param>
    /// <param name="events">The stream's events in sequence order, resolved by Marten's own event selector.</param>
    /// <param name="version">The version replayed to; zero means the whole stream.</param>
    /// <param name="cancellationToken">Cancels the replay.</param>
    /// <returns>The aggregate, or <see langword="null" /> when the replay produced nothing.</returns>
    public static Task<object?> AggregateAtVersionAsync(
        IQuerySession session,
        Type aggregateType,
        object streamId,
        IReadOnlyList<IEvent> events,
        long version,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(aggregateType);
        ArgumentNullException.ThrowIfNull(streamId);
        ArgumentNullException.ThrowIfNull(events);

        IAggregateFolder folder = FolderFor(aggregateType);

        return AggregateAsync(folder, session, streamId, events, version, cancellationToken);
    }

    /// <summary>The folder for one aggregate type: Marten's aggregator for it, closed over it once and cached.</summary>
    /// <param name="aggregateType">The aggregate type, which must be a reference type.</param>
    /// <exception cref="ArgumentException">The type cannot be an aggregate at all.</exception>
    public static IAggregateFolder FolderFor(Type aggregateType)
    {
        ArgumentNullException.ThrowIfNull(aggregateType);

        if (!IsUsable(aggregateType))
        {
            throw new ArgumentException(
                $"'{aggregateType.Name}' cannot be an aggregate: Marten's aggregator is constrained to reference types.",
                nameof(aggregateType));
        }

        return Folders.GetOrAdd(
            aggregateType,
            static type => (IAggregateFolder) Activator.CreateInstance(typeof(Folder<>).MakeGenericType(type))!);
    }

    /// <summary>Time travel's replay: the whole fold to a version, then the stream's id on the aggregate.</summary>
    /// <remarks>
    /// <para>
    /// <c>QueryEventStore.AggregateStreamAsync&lt;T&gt;</c> after its <c>FetchStreamAsync</c>, line for line, at
    /// <c>V9.39.0</c> and <c>V9.50.2</c> (the file is identical): no events is no aggregate; a version past the
    /// stream's last event is no aggregate, which the caller turns into "this stream never reached that version";
    /// otherwise <c>Options.Projections.AggregatorFor&lt;T&gt;().BuildAsync(events, session, null, token)</c> - which is
    /// <see cref="IAggregateFolder.FoldAsync" /> with no state.
    /// </para>
    /// <para>
    /// The identity is set as Marten's <c>TryGetStorageForLiveAggregation</c> sets it - the type's document storage
    /// when it has one, nothing when Marten refuses it with <see cref="InvalidDocumentException" /> (an aggregate with
    /// no identity member). Marten also remembers that refusal on the host's <c>StoreOptions</c>, which is internal;
    /// the studio asks again instead, and changes nothing about the host's store.
    /// </para>
    /// </remarks>
    private static async Task<object?> AggregateAsync(
        IAggregateFolder folder,
        IQuerySession session,
        object streamId,
        IReadOnlyList<IEvent> events,
        long version,
        CancellationToken cancellationToken)
    {
        if (events.Count == 0)
        {
            return null;
        }

        if (version != 0 && version > events[^1].Version)
        {
            return null;
        }

        object? aggregate = await folder.FoldAsync(session, null, events, cancellationToken).ConfigureAwait(false);

        if (aggregate is not null)
        {
            folder.SetIdentity(session, aggregate, streamId);
        }

        return aggregate;
    }

    /// <summary>
    /// Marten's aggregator for one aggregate type, closed over it: the fold both time travel and the stepper use, the
    /// stream's identity on the result, and how the stepper may step it.
    /// </summary>
    /// <typeparam name="T">The aggregate type.</typeparam>
    private sealed class Folder<T> : IAggregateFolder where T : class
    {
        /// <inheritdoc />
        public Type AggregateType => typeof(T);

        /// <inheritdoc />
        public async Task<object?> FoldAsync(
            IQuerySession session,
            object? state,
            IReadOnlyList<IEvent> events,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(events);

            return await ((IMartenSession) session).Options.Projections
                .AggregatorFor<T>()
                .BuildAsync(events, session, (T?) state, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <inheritdoc />
        public void SetIdentity(IQuerySession session, object aggregate, object streamId)
        {
            if (IdentityStorage((IMartenSession) session) is { } storage)
            {
                Set(storage, (T) aggregate, streamId);
            }
        }

        /// <inheritdoc />
        public string ToJson(IQuerySession session, ISerializer serializer, object aggregate, object streamId)
        {
            ArgumentNullException.ThrowIfNull(serializer);

            T typed = (T) aggregate;

            if (IdentityStorage((IMartenSession) session) is not { } storage)
            {
                return serializer.ToJson(typed);
            }

            // What the aggregate held before: the state folds on from this very object, and Marten's own single fold
            // sets the identity only after its last event - so an Apply that reads the id must not see one the studio
            // put there to draw a step. A Guid or a string is put back; any other identity stays the stream's, which a
            // single-stream projection never has (its identity type is the stream's, checked in Candidates).
            object? previous = storage.IdentityFor(typed);

            Set(storage, typed, streamId);

            try
            {
                return serializer.ToJson(typed);
            }
            finally
            {
                switch (previous)
                {
                    case Guid guid:
                        storage.SetIdentityFromGuid(typed, guid);
                        break;
                    case string text:
                        storage.SetIdentityFromString(typed, text);
                        break;
                }
            }
        }

        /// <inheritdoc />
        public AggregateStepShape ShapeOf(IQuerySession session)
        {
            ArgumentNullException.ThrowIfNull(session);

            IAggregator<T, IQuerySession> aggregator = ((IMartenSession) session).Options.Projections.AggregatorFor<T>();

            return AggregateStepShapes.Of(aggregator, typeof(T), MartenStoreText.Instance);
        }

        /// <summary>
        /// Both overloads named, as Marten's two <c>AggregateStreamAsync</c> overloads do: the id was parsed against the
        /// store's stream identity, so exactly one of them is right.
        /// </summary>
        private static void Set(Weasel.Storage.IDocumentStorage<T> storage, T aggregate, object streamId)
        {
            if (streamId is Guid guid)
            {
                storage.SetIdentityFromGuid(aggregate, guid);
            }
            else
            {
                storage.SetIdentityFromString(aggregate, (string) streamId);
            }
        }

        /// <summary>The aggregate type's document storage, or <see langword="null" /> when it has no identity to set.</summary>
        private static Weasel.Storage.IDocumentStorage<T>? IdentityStorage(IMartenSession session)
        {
            try
            {
                return session.StorageFor<T>();
            }
            catch (InvalidDocumentException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// The aggregate type behind one projection registration, when it is a single-stream one whose
    /// identity matches this store's streams.
    /// </summary>
    private static Type? SingleStreamAggregateType(ISubscriptionSource source, StreamIdentity identity)
    {
        if (source is IAggregateProjection aggregation)
        {
            return aggregation.Scope == AggregationScope.SingleStream && Matches(aggregation.IdentityType, identity)
                ? aggregation.AggregateType
                : null;
        }

        // A wrapper - container-scoped or composite - is an ISubscriptionSource but not an
        // IAggregateProjection. Its ImplementationType's base chain still carries the aggregate.
        return FromImplementationType(source.ImplementationType, identity);
    }

    /// <summary>
    /// The two closed generic bases a single-stream projection's type is reached through, matched by type
    /// identity.
    /// </summary>
    /// <remarks>
    /// <c>Marten.Events.Aggregation.SingleStreamProjection&lt;TDoc,TId&gt;</c> derives from
    /// <c>JasperFx.Events.Aggregation.JasperFxSingleStreamProjectionBase&lt;TDoc,TId,IDocumentOperations,IQuerySession&gt;</c>
    /// (verified against Marten 9.35), so the second entry alone would do — the first is here so that the
    /// intent survives a JasperFx release that reshuffles the base chain. Both are <c>typeof</c>, so the
    /// compiler checks the arity and a rename breaks the build rather than silently matching nothing.
    /// </remarks>
    private static readonly Type[] SingleStreamBases =
        [typeof(SingleStreamProjection<,>), typeof(JasperFxSingleStreamProjectionBase<,,,>)];

    /// <summary>
    /// <c>TDoc</c> and <c>TId</c> from the aggregation base in a projection type's base chain.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only reached for a source that is <em>not</em> an <see cref="IAggregateProjection" /> — a
    /// container-scoped or composite wrapper. The base is matched by <b>type identity</b> against the open
    /// generic definitions in <see cref="SingleStreamBases" />, never by the name of the generic type
    /// definition: a name prefix would have matched any type somebody happened to call
    /// <c>SingleStreamProjectionOfMine&lt;,&gt;</c>, and would have stopped matching the moment JasperFx
    /// renamed its own base without anything failing to compile.
    /// </para>
    /// <para>
    /// The aggregate is the base's first generic argument and its identity the second, which is what
    /// <c>&lt;TDoc, TId&gt;</c> means in both of them.
    /// </para>
    /// <para>
    /// <c>internal</c> rather than <c>private</c> so it can be tested directly: reaching it through
    /// <see cref="Candidates" /> needs a registration Marten only produces for a container-scoped or
    /// composite projection, which a unit test cannot build without a container - and the regression this
    /// guards (a type merely <em>named</em> like a single-stream projection) is worth a test of its own.
    /// </para>
    /// </remarks>
    /// <param name="implementationType">The projection's own type, from <c>ISubscriptionSource</c>.</param>
    /// <param name="identity">How this store's streams are keyed.</param>
    /// <returns>The aggregate type, or <see langword="null" /> when this is not a matching projection.</returns>
    internal static Type? FromImplementationType(Type? implementationType, StreamIdentity identity)
    {
        for (Type? type = implementationType; type is not null; type = type.BaseType)
        {
            if (!type.IsGenericType)
            {
                continue;
            }

            Type definition = type.GetGenericTypeDefinition();
            if (Array.IndexOf(SingleStreamBases, definition) < 0)
            {
                continue;
            }

            Type[] arguments = type.GetGenericArguments();

            return Matches(arguments[1], identity) ? arguments[0] : null;
        }

        return null;
    }

    /// <summary>Whether a projection's identity type is the one this store's streams are keyed by.</summary>
    private static bool Matches(Type? identityType, StreamIdentity identity) =>
        identity == StreamIdentity.AsString
            ? identityType == typeof(string)
            : identityType == typeof(Guid);

    /// <summary>
    /// Whether a type can be an aggregate at all: <c>AggregatorFor&lt;T&gt;</c> is
    /// <c>where T : class</c>, and an open generic or an abstract type cannot be closed over.
    /// </summary>
    private static bool IsUsable(Type type) =>
        !type.IsValueType && !type.ContainsGenericParameters && !type.IsAbstract && !type.IsInterface;

    private static bool IsShown(Type type, Func<Type, bool>? isVisible) => isVisible is null || isVisible(type);

    private static AggregateTypeCandidate Describe(Type type, AggregateCandidateSource source) =>
        new(type, type.Name, type.FullName ?? type.Name, source);
}
