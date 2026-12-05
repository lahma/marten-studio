namespace DataStudio.Marten.Services;

/// <summary>
/// The sentences of the kit's models that say how Marten stores things (its tables, its own event types, its reservers): the module's words (<c>StoreText</c>), spelled as members of the kit's types so the pages,
/// services and tests that name them read as they always did. A page that has moved to the kit reads the settings' <c>StoreText</c> instead.
/// </summary>
internal static class MartenStoreWordsExtensions
{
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
        public string Describe() => key.Describe(MartenStoreText.Instance);
    }

    extension(FlowReads reads)
    {
        /// <summary>
        /// What the Rebuild dialog's "Event types read" row says: the event types the projection reads, by alias, and Marten's own
        /// after them - or that it declares none and so reads every event.
        /// </summary>
        public string Sentence => reads.Describe(MartenStoreText.Instance);
    }

    extension(ShapeCheckText)
    {
        /// <summary>The collection's table is not in this database.</summary>
        public static string TableMissing => MartenStoreText.Instance.ShapeTableMissing;

        /// <summary>The spread branch had no statistics.</summary>
        public static string NotAnalysed => MartenStoreText.Instance.ShapeNotAnalysed;
    }
}
