

using Marten;
using Marten.Events;

namespace DataStudio.Marten.Services.Events;

/// <summary>
/// Resolves a stream's aggregate type the way Marten does in a freshly started process - and without
/// touching the cache Marten itself resolves through.
/// </summary>
/// <remarks>
/// <para>
/// <b>How Marten does it.</b> The untyped <c>IEventStore.CompactStreamAsync(id)</c> reads the stream state
/// and takes <c>StreamState.AggregateType</c>, which <c>EventDocumentStorage</c> fills with
/// <c>EventGraph.AggregateTypeFor(mt_streams.type)</c>: a lookup in a cache whose miss handler walks
/// <c>Projections.AllAggregateTypes()</c> comparing aliases ignoring case, and returns <see langword="null" />
/// when none matches (9.39.0).
/// </para>
/// <para>
/// <b>Why the studio does not call it.</b> That cache stores the <see langword="null" />, and its
/// <c>Fill</c> - which is how <c>AggregateAliasFor</c> teaches it a type when the host later starts a stream
/// with <c>StartStream&lt;T&gt;</c> - never overwrites an entry (JasperFx 2.74.0 <c>Cache.Fill</c>). So a
/// studio that asked about an alias Marten had not learned yet would have taught Marten that the alias
/// means nothing, for the life of the process, and Marten's own stream-state reads would go on answering
/// "no aggregate type" for it. That is the host's behaviour changed by registering the studio.
/// </para>
/// <para>
/// <b>What it does instead.</b> It asks the other direction: for every registered single-stream aggregate
/// (<see cref="AggregateStreamInvoker.Candidates" />, the time-travel picker's own list), Marten's alias via
/// <c>AggregateAliasFor(type)</c> - whose only side effect is to fill both caches with a pair Marten's
/// <c>Initialize</c> already pre-warmed for every registered aggregate - and matches the stream's type
/// against those, ignoring case as Marten does. That is the set Marten resolves in a fresh process; a type
/// Marten only knows because something in this process aggregated it live is left out, and the plan says
/// the stream's type is not one the store registers. A registered single-stream projection is also exactly
/// what makes compaction safe to rebuild through: it fast-forwards from <c>Compacted&lt;T&gt;</c>
/// (<c>JasperFxSingleStreamProjectionBase.BuildAsync</c>).
/// </para>
/// </remarks>
internal static class CompactionAggregates
{
    /// <summary>The registered single-stream aggregates and their aliases.</summary>
    /// <param name="options">The store's own options.</param>
    public static IReadOnlyList<CompactionAggregate> Registered(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Events is not EventGraph graph)
        {
            return [];
        }

        List<CompactionAggregate> aggregates = [];

        foreach (AggregateTypeCandidate candidate in AggregateStreamInvoker.Candidates(options))
        {
            if (candidate.Source != AggregateCandidateSource.SingleStreamProjection)
            {
                continue;
            }

            aggregates.Add(new CompactionAggregate(candidate.Type, graph.AggregateAliasFor(candidate.Type)));
        }

        return aggregates;
    }

    /// <summary>The registered aggregate a stream's <c>mt_streams.type</c> names, or why there is none.</summary>
    /// <param name="registered">What <see cref="Registered" /> returned.</param>
    /// <param name="streamType">The stream's <c>type</c> column.</param>
    /// <param name="isVisible">
    /// <c>MartenOptions.IsDocumentTypeVisible</c>: an aggregate it hides is refused as
    /// <see cref="CompactionUnavailableReason.AggregateHidden" /> - matched first and refused after, so the
    /// refusal is that reason rather than "not registered", and says nothing about which type it is.
    /// </param>
    public static (CompactionAggregate? Aggregate, CompactionUnavailableReason Reason) Resolve(
        IReadOnlyList<CompactionAggregate> registered,
        string? streamType,
        Func<Type, bool>? isVisible = null)
    {
        ArgumentNullException.ThrowIfNull(registered);

        if (string.IsNullOrWhiteSpace(streamType))
        {
            return (null, CompactionUnavailableReason.Untyped);
        }

        CompactionAggregate? found = null;

        foreach (CompactionAggregate aggregate in registered)
        {
            if (!string.Equals(aggregate.Alias, streamType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found is not null && found.Type != aggregate.Type)
            {
                return (null, CompactionUnavailableReason.AggregateAmbiguous);
            }

            found = aggregate;
        }

        if (found is null)
        {
            return (null, CompactionUnavailableReason.AggregateNotRegistered);
        }

        return isVisible is not null && !isVisible(found.Type)
            ? (null, CompactionUnavailableReason.AggregateHidden)
            : (found, CompactionUnavailableReason.None);
    }
}
