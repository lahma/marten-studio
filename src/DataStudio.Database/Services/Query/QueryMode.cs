namespace DataStudio.Database.Services.Query;

/// <summary>Which of the Query page's modes a request, a saved query or an example belongs to.</summary>
/// <remarks>
/// Shared because the saved-query drawer keys its storage by mode and the SQL console is one of them. A studio
/// with no document types offers <see cref="Sql" /> alone; the Marten module's Query page offers all three.
/// </remarks>
internal enum QueryMode
{
    /// <summary>
    /// A Marten <c>where</c> clause against one registered document type. A read, needing no capability.
    /// </summary>
    Marten,

    /// <summary>
    /// The read-only SQL console. Gated on <see cref="StudioCapability.RunSql" />.
    /// </summary>
    Sql,

    /// <summary>
    /// A typed LINQ predicate over one document type, parsed by JasperFx's Dynamic LINQ under the studio's
    /// allow-list and translated by Marten's own <c>Query&lt;T&gt;()</c>. Gated on
    /// <see cref="StudioCapability.RunLinqQueries" />, and present only on Marten 9.48+ (F7).
    /// </summary>
    Linq,
}
