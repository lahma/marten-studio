
namespace DataStudio.StoreKit.Services.Query;

/// <summary>What to do about archived events, through Marten's own filters (1.1).</summary>
internal enum ArchivedFilter
{
    /// <summary>Leave them out: Marten's own <c>is_archived = FALSE</c> stays, as it does for the host's <c>QueryRawEvents()</c>.</summary>
    Exclude,

    /// <summary>Live and archived, through Marten's <c>MaybeArchived()</c>.</summary>
    Include,

    /// <summary>Archived only, through <c>IsArchived</c> composed by the studio.</summary>
    Only,
}
