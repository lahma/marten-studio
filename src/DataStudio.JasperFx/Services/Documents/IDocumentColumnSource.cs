namespace DataStudio.StoreKit.Services.Documents;

/// <summary>
/// What a collection's table has, as far as the keys of a column chooser (<see cref="DocumentColumnKeys" />) need to know: which metadata columns it keeps and which fields are duplicated into columns of
/// their own. A store module's table description answers it, so a key from a stale bookmark is checked against the real table before it is used.
/// </summary>
internal interface IDocumentColumnSource
{
    /// <summary>Whether the table keeps the metadata column.</summary>
    /// <param name="column">The column.</param>
    bool HasMetadata(DocumentMetadataColumn column);

    /// <summary>The names of the columns that duplicate a field of the document.</summary>
    IEnumerable<string> DuplicatedColumnNames { get; }
}
