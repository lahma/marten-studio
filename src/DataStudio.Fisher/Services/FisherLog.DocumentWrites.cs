using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.StoreKit.Services.Documents;

namespace DataStudio.Fisher.Services;

/// <summary>The document writes' log event (ids 9800-9899 are the Fisher module's block).</summary>
internal static partial class FisherLog
{
    // 9803 names the user, the store, the document's type and its id, which a visitor can shape, so a site writes it only through the wrapper below: it escapes and bounds the user and the store
    // (StudioLogValue.Cap) and the type and the id (WriteAuditText); the paths arrive summarized by the caller. The generated template is the Raw method, which only the wrapper calls.

    [LoggerMessage(EventId = 9803, Level = LogLevel.Warning, Message = "Data Studio user {User} saved {DocumentType} {Id} in Fisher store {StoreKey} and the round trip dropped {DroppedCount} properties: {Dropped}")]
    private static partial void DocumentWriteRoundTripDroppedRaw(this ILogger logger, string user, string documentType, string id, string storeKey, int droppedCount, string dropped);

    /// <summary>9803, with the user's name and the store escaped and bounded: a save happened and it lost properties the document's type has no member for.</summary>
    /// <remarks>The dialog showed the paths before the click; this is the record that somebody accepted them, and the only place the list survives.</remarks>
    public static void FisherDocumentWriteRoundTripDropped(this ILogger logger, string user, string documentType, string id, string storeKey, int droppedCount, string dropped)
    {
        logger.DocumentWriteRoundTripDroppedRaw(
            StudioLogValue.Cap(user),
            WriteAuditText.Sanitize(documentType, WriteAuditText.MaxTokenLength),
            WriteAuditText.Sanitize(id, WriteAuditText.MaxTokenLength),
            StudioLogValue.Cap(storeKey),
            droppedCount,
            dropped);
    }
}
