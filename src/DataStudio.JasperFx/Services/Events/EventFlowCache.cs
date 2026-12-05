using System.Runtime.CompilerServices;

namespace DataStudio.StoreKit.Services.Events;

/// <summary>
/// The event flow model of each store, built once and rebuilt only when the configuration has visibly moved (1.2, M6).
/// </summary>
/// <remarks>
/// <para>
/// A singleton. The model is a pure function of the store's options and the visibility delegate, both process-wide, so it is
/// the same for every visitor and nothing visitor-specific is in it: authorization is the scope resolution in front of this
/// cache (<see cref="IEventDataService.GetEventFlowAsync" />), never inside it.
/// </para>
/// <para>
/// Why a stamp, and not "once per store build": a store's event-type registry grows at run time the first time the process
/// appends or maps a type it had not registered, and the Event types page sees that growth, so the flow has to agree with it.
/// The stamp is three cheap list reads - the known event types, the projections and the daemon's shards - which the module
/// takes from its store, and a request that finds it unchanged does nothing else. The entries sit in a
/// <see cref="ConditionalWeakTable{TKey, TValue}" /> keyed on the store object, so a disposed store's goes with it. Two concurrent requests may both rebuild; the entry is an immutable record replaced atomically and
/// both answers are equal.
/// </para>
/// </remarks>
internal sealed class EventFlowCache
{
    private readonly ConditionalWeakTable<object, Entry> entries = new();

    /// <summary>The model for <paramref name="store" />, rebuilt when its configuration moved or the delegate changed.</summary>
    /// <param name="store">The store object the entry is kept against; nothing of it is read here.</param>
    /// <param name="stamp">What the store's configuration looks like now.</param>
    /// <param name="isVisible">The module's document-type visibility delegate, or <see langword="null" />.</param>
    /// <param name="build">Builds the model; called only when the stamp or the delegate moved.</param>
    public EventFlowModel Get(object store, Stamp stamp, Func<Type, bool>? isVisible, Func<EventFlowModel> build)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(build);

        if (entries.TryGetValue(store, out Entry? entry) && entry.Stamp == stamp && ReferenceEquals(entry.Visible, isVisible))
        {
            return entry.Model;
        }

        EventFlowModel model = build();
        entries.AddOrUpdate(store, new Entry(stamp, isVisible, model));

        return model;
    }

    /// <summary>The three counts that, moving, say the configuration did.</summary>
    /// <param name="EventTypes">How many event types the store knows.</param>
    /// <param name="Projections">How many projections it declares.</param>
    /// <param name="Shards">How many shards the daemon has, or <c>-1</c> when the list cannot be read.</param>
    public readonly record struct Stamp(int EventTypes, int Projections, int Shards);

    private sealed record Entry(Stamp Stamp, Func<Type, bool>? Visible, EventFlowModel Model);
}
