namespace DataStudio.StoreKit.Services.Documents;

/// <summary>The aliases the documents browser reserves for itself.</summary>
internal static class CollectionAliases
{
    /// <summary>The pseudo-collection of the most recently modified documents, whatever their type.</summary>
    public const string Recent = "_recent";

    /// <summary>
    /// Whether a document type is Marten's own bookkeeping rather than one of the host's collections.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only <c>DeadLetterEvent</c> so far, and only once the store has an event store: a store with an
    /// async projection gets the mapping for free, so the type arrives in
    /// <c>AllKnownDocumentTypes()</c> in the registered band rather than as a discovered orphan table -
    /// which is why excluding the table name from discovery is not enough on its own.
    /// </para>
    /// <para>
    /// <b>The documents browser leaves it out entirely, and this is not cosmetic.</b> Dead letters have
    /// a screen of their own whose actions are gated on <c>ManageDeadLetters</c>; the same rows reached
    /// as an ordinary collection would be editable and deletable under <c>EditDocuments</c> and
    /// <c>DeleteDocuments</c> instead, which is a different capability answering for the same data. The
    /// Query page takes the opposite line on purpose and keeps it in the picker - it is queryable there,
    /// read-only, and sorted last (<c>QueryService.CompareAliases</c>).
    /// </para>
    /// </remarks>
    public static bool IsStoreInfrastructure(Type documentType) =>
        documentType == typeof(JasperFx.Events.Daemon.DeadLetterEvent);
}
