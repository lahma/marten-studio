namespace DataStudio.StoreKit.Services.Documents;

/// <summary>
/// The two caps the documents pages say aloud and a store module's services enforce, in one place so that the screen and the service cannot drift apart: the module's query builder and write service
/// take their constants from here.
/// </summary>
internal static class DocumentLimits
{
    /// <summary>
    /// The largest offset the documents list will ask for. Beyond this the database is counting past ten thousand rows to throw them away, and the page must use the keyset cursor instead.
    /// </summary>
    public const int MaxOffset = 10_000;

    /// <summary>
    /// The most ids one bulk delete will take: the page says it, the service refuses above it. A browser holding a transaction open over more rows than this is the wrong tool.
    /// </summary>
    public const int MaxBulkDeleteIds = 500;
}
