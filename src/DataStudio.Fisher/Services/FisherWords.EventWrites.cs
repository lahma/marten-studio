namespace DataStudio.Fisher.Services;

/// <summary>
/// The sentences of the event writes (<c>FisherEventDataService</c>'s archive and compaction): what a refused or confirmed archive or compaction says. A value a visitor could shape (a stream id, a
/// tenant) arrives already escaped and bounded by the caller, and no sentence carries a path or a connection string.
/// </summary>
internal static partial class FisherWords
{
    /// <summary>What an archive that landed says: the audit's outcome and the page's confirmation.</summary>
    public static string ArchiveOutcome => "archived";

    /// <summary>The stream is archived already: archiving it again would change nothing and be recorded as if it had.</summary>
    /// <param name="id">The stream's id, escaped and bounded.</param>
    public static string ArchiveAlreadyArchived(string id) =>
        "Stream '" + id + "' is archived already. Nothing was written.";

    /// <summary>The save returned and the read-back does not find the stream archived: neither a success nor a refusal.</summary>
    /// <param name="id">The stream's id, escaped and bounded.</param>
    public static string ArchiveNotConfirmed(string id) =>
        "Archiving stream '" + id + "' was saved, but the stream does not read back as archived. Reload the page to see what the stream holds now.";

    /// <summary>The store's event store is not one the studio can open a session on.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string EventWriteNoSessionFactory(string storeKey) =>
        "Fisher store '" + storeKey + "' offers the studio no way to open a session pinned to one of its files, so nothing was written.";

    /// <summary>Fisher refused the compaction: an async projection or subscription has not processed the events that would be folded, or its own check failed.</summary>
    /// <param name="detail">What Fisher said, escaped and bounded.</param>
    public static string CompactionRefusedByFisher(string detail) =>
        "Fisher refused the compaction and nothing was compacted: " + detail;

    /// <summary>The audit's line for a compaction Fisher refused: the type of its refusal and never its words.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string CompactionRefusedByFisherAudit(string exceptionType) =>
        "Fisher refused the compaction (" + exceptionType + "); nothing was compacted.";

    /// <summary>The compaction was saved, but the stream could not be read back.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string CompactionReadBackFailed(string exceptionType) =>
        "the stream could not be read back (" + exceptionType + ")";
}
