using JasperFx.Events;

using Marten;

namespace DataStudio.Marten.Services.Events;

/// <summary>
/// Marten's aggregator for one aggregate type, closed over it (<see cref="AggregateStreamInvoker.FolderFor" />): the one
/// fold time travel and the stepper share.
/// </summary>
internal interface IAggregateFolder
{
    /// <summary>The aggregate type the folder is closed over.</summary>
    Type AggregateType { get; }

    /// <summary>
    /// <c>AggregatorFor&lt;T&gt;().BuildAsync(events, session, state, token)</c>: Marten's own fold of
    /// <paramref name="events" /> onto <paramref name="state" />, and nothing else.
    /// </summary>
    /// <param name="session">The scope's session, which Marten hands to the projection's own code.</param>
    /// <param name="state">The aggregate to fold onto, or <see langword="null" /> for none. Marten may change it in place.</param>
    /// <param name="events">The events, in sequence order.</param>
    /// <param name="cancellationToken">Cancels the fold, as far as the projection's code honours it.</param>
    /// <returns>The aggregate after the events, or <see langword="null" /> for none.</returns>
    Task<object?> FoldAsync(IQuerySession session, object? state, IReadOnlyList<IEvent> events, CancellationToken cancellationToken);

    /// <summary>Puts the stream's id on the aggregate as Marten's own replay does, where the type has an identity.</summary>
    void SetIdentity(IQuerySession session, object aggregate, object streamId);

    /// <summary>
    /// The aggregate as the store's own serializer writes it, with the stream's id on it - and the aggregate itself left
    /// as the fold made it, so a fold that goes on from it goes on from what Marten would have.
    /// </summary>
    string ToJson(IQuerySession session, ISerializer serializer, object aggregate, object streamId);

    /// <summary>Whether this store's aggregator for the type folds one event at a time, and why not when it does not.</summary>
    AggregateStepShape ShapeOf(IQuerySession session);
}

/// <summary>
/// The Marten module's binding of the stepper to the store kit's walk (<see cref="AggregateWalk" />): Marten's folder, bound to the scope's session and the store's serializer, and Marten's words for the
/// walk's refusals.
/// </summary>
internal static class AggregateStepping
{
    /// <summary>The walk's refusals in the Marten module's words, which are the sentences the stepper has always said.</summary>
    private static readonly AggregateWalkWords Words = new(
        MartenStoreText.Instance,
        static limit => "Folding from the stream's first event for every step is something the studio does for the first "
            + limit + " events of a stream, and this step is past them.",
        "This stream is compacted, and folding it from its first event more than once would start each fold from "
        + "the snapshot the fold before it changed - so the studio does not step it this way.");

    /// <summary>Binds a folder to the scope's session and the store's serializer: the kit's folder, whose members take no store type.</summary>
    /// <param name="folder">The aggregate type's folder.</param>
    /// <param name="session">The scope's session, which Marten hands to the projection's own code.</param>
    /// <param name="serializer">The store's own serializer (hard rule 10).</param>
    public static IBoundAggregateFolder Bind(IAggregateFolder folder, IQuerySession session, ISerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(serializer);

        return new BoundFolder(folder, session, serializer);
    }

    /// <summary>Starts a walk of one stream: the kit's walk over Marten's folder, in Marten's words.</summary>
    /// <param name="folder">The aggregate type's folder.</param>
    /// <param name="session">The scope's session.</param>
    /// <param name="serializer">The store's own serializer.</param>
    /// <param name="streamId">The stream, parsed against the store's stream identity.</param>
    /// <param name="limit">How many events a walk from the start may fold; <see cref="AggregateWalk.FromTheStartLimit" /> outside tests.</param>
    public static AggregateWalk WalkOf(
        IAggregateFolder folder,
        IQuerySession session,
        ISerializer serializer,
        object streamId,
        int limit = AggregateWalk.FromTheStartLimit) =>
        new(Bind(folder, session, serializer), streamId, Words, limit);

    private sealed class BoundFolder : IBoundAggregateFolder
    {
        private readonly IAggregateFolder folder;
        private readonly IQuerySession session;
        private readonly ISerializer serializer;

        public BoundFolder(IAggregateFolder folder, IQuerySession session, ISerializer serializer)
        {
            this.folder = folder;
            this.session = session;
            this.serializer = serializer;
        }

        public Type AggregateType => folder.AggregateType;

        public Task<object?> FoldAsync(object? state, IReadOnlyList<IEvent> events, CancellationToken cancellationToken) =>
            folder.FoldAsync(session, state, events, cancellationToken);

        public void SetIdentity(object aggregate, object streamId) => folder.SetIdentity(session, aggregate, streamId);

        public string ToJson(object aggregate, object streamId) => folder.ToJson(session, serializer, aggregate, streamId);

        public AggregateStepShape ShapeOf() => folder.ShapeOf(session);
    }
}
