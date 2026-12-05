using JasperFx.Events;

namespace DataStudio.StoreKit.Services.Events;

/// <summary>How the stepper folds a stream into one aggregate type.</summary>
internal enum AggregateStepMode
{
    /// <summary>
    /// One event onto the state before it. For every dispatch Marten's aggregator has - the generated
    /// <c>Create</c>/<c>Apply</c>/<c>ShouldDelete</c> dispatchers and an <c>Evolve</c> or <c>EvolveAsync</c> override -
    /// that is the same state Marten's single fold of every event up to it produces (read at JasperFx <c>V2.74.0</c> and
    /// <c>V2.95.1</c>, and held by <c>AggregateSteppingTests</c>).
    /// </summary>
    EventByEvent,

    /// <summary>
    /// Every event from the first, again, for every step: the projection decides over a batch of events, so a step is
    /// only what Marten's aggregate would be when the batch is the whole stream up to it.
    /// </summary>
    FromTheStart,
}

/// <summary>The stepper's bounds, which the page names and the store's service keeps.</summary>
internal static class AggregateStepLimits
{
    /// <summary>How many events the search for the next change looks at, at most.</summary>
    public const int SearchLimit = 5_000;
}

/// <summary>How the stepper may step one store's aggregate.</summary>
/// <param name="Mode">How it folds.</param>
/// <param name="Reason">Why it folds from the start, in a sentence the page shows; <see langword="null" /> event by event.</param>
/// <param name="IsDeleteEvent">
/// Whether an event is one the projection registered with <c>DeleteEvent&lt;T&gt;()</c>. On the <c>Evolve</c> path Marten's
/// single fold answers nothing for a batch that holds one (<c>buildActionAsync</c>'s <c>MatchesAnyDeleteType</c>), whatever
/// comes before or after it; a generated dispatch deletes at the event instead. Which one a projection has is not visible
/// from outside, so from that event on a step is folded from the start, which is exact for both.
/// </param>
internal sealed record AggregateStepShape(AggregateStepMode Mode, string? Reason, Func<IEvent, bool> IsDeleteEvent);
