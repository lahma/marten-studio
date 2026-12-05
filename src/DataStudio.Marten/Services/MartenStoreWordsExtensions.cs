namespace DataStudio.Marten.Services;

/// <summary>
/// The sentences of the kit's models that say how Marten stores things (its tables, its own event types, its reservers): the module's words (<c>StoreText</c>), spelled as members of the kit's types so the pages,
/// services and tests that name them read as they always did. A page that has moved to the kit reads the settings' <c>StoreText</c> instead.
/// </summary>
internal static class MartenStoreWordsExtensions
{
    extension(DeadLetterGroupText)
    {
        /// <summary>What a group whose events are all skipped, or none of which this scope can see, says on its button.</summary>
        public static string NothingLeft => MartenStoreText.Instance.DeadLetterNothingLeft;
    }

    extension(DeadLetterVisibility)
    {
        /// <summary>
        /// What the dead-letter page, a refused Discard and a refused Rewind say while the type is hidden. Constant: it never
        /// names the type's alias or table, so a host that re-aliased the type it hides does not have the alias printed.
        /// </summary>
        public static string HiddenMessage => MartenStoreText.Instance.DeadLettersHidden;
    }

    extension(DeadLetterGroupKey key)
    {
        /// <summary>
        /// The key as one line, for the audit entry and the list's filter chip: <c>projection:shard, event type, exception
        /// type, "fingerprint"</c>, a missing part named as missing.
        /// </summary>
        public string Describe() =>
            (key.ProjectionName ?? "(no projection)") + ":" + (key.ShardName ?? "(no shard)")
            + ", event " + (key.EventType ?? MartenStoreText.Instance.DeadLetterNotInEvents)
            + ", " + (key.ExceptionType ?? "(no exception type)")
            + ", " + (key.Fingerprint is null ? "(no message)" : "\"" + key.Fingerprint + "\"");
    }

    extension(RecentStreams streams)
    {
        /// <summary>Why it is called that, for the line under the heading.</summary>
        public string Explanation => MartenStoreText.Instance.StreamOrderExplanation(streams.TimestampTracksAppends, streams.AppendMode.ToString());
    }

    extension(FlowReads reads)
    {
        /// <summary>
        /// What the Rebuild dialog's "Event types read" row says: the event types the projection reads, by alias, and Marten's own
        /// after them - or that it declares none and so reads every event.
        /// </summary>
        public string Sentence
        {
            get
            {
                if (reads.Input == FlowInput.Everything)
                {
                    return reads.ThroughMember ? "every event type (a member declares none)" : "every event type (it declares none)";
                }

                string own = reads.StoreOwnAliases.Count == 0 ? string.Empty : MartenStoreText.Instance.OwnEventsPrefix + FlowReads.Names(reads.StoreOwnAliases);

                return (reads.Aliases.Count, reads.StoreOwnAliases.Count) switch
                {
                    (0, 0) => "none listed",
                    (0, _) => own,
                    (_, 0) => FlowReads.Names(reads.Aliases),
                    _ => FlowReads.Names(reads.Aliases) + " (and " + own + ")",
                };
            }
        }
    }

    extension(ShapeCheckText)
    {
        /// <summary>The collection's table is not in this database.</summary>
        public static string TableMissing => MartenStoreText.Instance.ShapeTableMissing;

        /// <summary>The spread branch had no statistics.</summary>
        public static string NotAnalysed => MartenStoreText.Instance.ShapeNotAnalysed;
    }

    extension(HighWaterExplanation explanation)
    {
        /// <summary>The answer in one line, for a person: who might be holding it.</summary>
        public string Summary => explanation.Unavailable ?? (!explanation.IsPinned
            ? "The high-water mark is not pinned behind a gap right now."
            : explanation.OpenTransactions + explanation.PreparedBeforePin + explanation.HiddenWriters == 0
                ? MartenStoreText.Instance.HighWaterNoReserver
                : string.Join(", ", explanation.Parts()) + " could still fill the gap.");
    }
}
