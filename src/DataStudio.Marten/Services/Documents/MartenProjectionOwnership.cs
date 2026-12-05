using Marten.Schema;

namespace DataStudio.Marten.Services.Documents;

/// <summary>
/// Whether a Marten mapping is one a projection writes with the version of its event stream as the revision, which the studio does not edit (the kit's
/// <c>ProjectionOwnedDocuments</c> words the refusal and the audit reason).
/// </summary>
internal static class MartenProjectionOwnership
{
    /// <summary>
    /// Whether a projection writes this mapping's documents with the version of the stream as their revision.
    /// </summary>
    /// <param name="mapping">The mapping, or <see langword="null" /> for a table nothing maps.</param>
    internal static bool IsProjectionOwned(DocumentMapping? mapping) => mapping is { UseVersionFromMatchingStream: true };
}
