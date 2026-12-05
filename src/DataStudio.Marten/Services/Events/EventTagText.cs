namespace DataStudio.Marten.Services.Events;

/// <summary>Sentences the tag screens share, so the feed, the timeline and the Event types screen say one thing: the module's words (<c>StoreText</c>), for the code that has not yet read them from the settings.</summary>
internal static class EventTagText
{
    /// <summary>Why a tenant-scoped visitor is shown no tag-table estimate on a conjoined store.</summary>
    /// <remarks>
    /// The documents rail's rule (<c>DocumentDataService.CrossTenantEstimateNote</c>) for the same reason:
    /// <c>pg_class.reltuples</c> counts every tenant's rows, and a number over one tenant's screen that is
    /// everybody's is the cardinality disclosure that note closed.
    /// </remarks>
    public static string CrossTenantEstimateNote => MartenStoreText.Instance.CrossTenantEstimateNote;

    /// <summary>Why a page's tags were not read with it.</summary>
    /// <param name="table">The tag table that is too large.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c>.</param>
    public static string Deferred(string table, long threshold) => MartenStoreText.Instance.TagsDeferred(table, threshold);
}
