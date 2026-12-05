using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;

namespace DataStudio.Fisher.Services;

/// <summary>The document writes' log event (ids 9800-9899 are the Fisher module's block).</summary>
internal static partial class FisherLog
{
    // 9803 names the user and the store, which a visitor can shape, so a site writes it only through the wrapper below, which escapes and bounds both (StudioLogValue.Cap); the type, the id and
    // the paths arrive sanitized by the caller (WriteAuditText). The generated template is the Raw method, which only the wrapper calls.

    [LoggerMessage(EventId = 9803, Level = LogLevel.Warning, Message = "Data Studio user {User} saved {DocumentType} {Id} in Fisher store {StoreKey} and the round trip dropped {DroppedCount} properties: {Dropped}")]
    private static partial void DocumentWriteRoundTripDroppedRaw(this ILogger logger, string user, string documentType, string id, string storeKey, int droppedCount, string dropped);

    /// <summary>9803, with the user's name and the store escaped and bounded: a save happened and it lost properties the document's type has no member for.</summary>
    /// <remarks>The dialog showed the paths before the click; this is the record that somebody accepted them, and the only place the list survives.</remarks>
    public static void DocumentWriteRoundTripDropped(this ILogger logger, string user, string documentType, string id, string storeKey, int droppedCount, string dropped)
    {
        (user, storeKey) = (StudioLogValue.Cap(user), StudioLogValue.Cap(storeKey));
        logger.DocumentWriteRoundTripDroppedRaw(user, documentType, id, storeKey, droppedCount, dropped);
    }
}
