using Fisher;

using JasperFx.MultiTenancy;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

/// <summary>
/// The aggregate a stream compacts into, resolved from the store's own registrations: a stream's <c>type</c> is the alias the store records for its aggregate, and only a registered single-stream
/// projection's aggregate answers to one. A name two registered types share is ambiguous and is never guessed.
/// </summary>
internal static class FisherCompactionAggregates
{
    /// <summary>Every registered single-stream aggregate of the store, with the alias its streams are recorded under.</summary>
    /// <param name="options">The store's own configuration.</param>
    public static IReadOnlyList<CompactionAggregate> Registered(StoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<CompactionAggregate> aggregates = [];

        foreach (AggregateTypeCandidate candidate in FisherAggregateFolders.Candidates(options))
        {
            if (candidate.Source == AggregateCandidateSource.SingleStreamProjection)
            {
                aggregates.Add(new CompactionAggregate(candidate.Type, options.EventGraph.AggregateAliasFor(candidate.Type)));
            }
        }

        return aggregates;
    }

    /// <summary>The registered aggregate a stream's type names, or why there is none.</summary>
    /// <param name="registered">The store's single-stream aggregates.</param>
    /// <param name="streamType">The stream's recorded type.</param>
    public static (CompactionAggregate? Aggregate, CompactionUnavailableReason Reason) Resolve(IReadOnlyList<CompactionAggregate> registered, string? streamType)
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

        return found is null ? (null, CompactionUnavailableReason.AggregateNotRegistered) : (found, CompactionUnavailableReason.None);
    }

    /// <summary>
    /// The plan for one stream, and the aggregate it compacts into. Fisher records no skipped events, so nothing stays for that reason, and an archived stream is not offered: the kit's rule refuses it
    /// whatever the store (<see cref="FisherStoreText.CompactionArchivedReason" />).
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="tenantId">The scope's tenant, or <see langword="null" />.</param>
    /// <param name="stream">The stream the page has read.</param>
    public static (CompactionPlan Plan, CompactionAggregate? Aggregate) Assess(IDocumentStore store, string? tenantId, StreamState stream)
    {
        ArgumentNullException.ThrowIfNull(store);
        StoreOptions options = store.Options;
        ArgumentNullException.ThrowIfNull(stream);

        (CompactionAggregate? aggregate, CompactionUnavailableReason reason) = Resolve(Registered(options), stream.AggregateType);
        bool conjoined = options.Events.TenancyStyle == TenancyStyle.Conjoined;

        // Declared tag tables are known from the configuration alone: no connection, nothing created.
        EventTagStorage tags = FisherSchema.From(FisherSchema.Declare(store), options.DatabaseSchemaName, conjoined, new Dictionary<string, IReadOnlyList<string>>()).TagTables.Count > 0
            ? EventTagStorage.TagTables
            : EventTagStorage.None;

        CompactionPlan plan = StreamCompactionRules.Plan(
            FisherStoreText.Instance,
            stream,
            options.EventGraph.StreamIdentity,
            aggregate,
            reason,
            conjoined,
            tenantId,
            tags,
            skipping: false,
            // Fisher deletes a compacted event's tag rows before the events ("Tag rows go first", DeleteEventsOperation), so a tagged stream is never refused by a tag table's foreign key.
            storeDeletesTagRows: true);

        return (plan, plan.IsOffered ? aggregate : null);
    }
}
