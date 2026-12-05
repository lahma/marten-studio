using JasperFx.Documents;

using DataStudio.Database.Services;
using DataStudio.Services.Json;

namespace DataStudio.StoreKit.Services.Documents;

/// <summary>
/// Calls JasperFx's <c>IDocumentStoreDiagnosticsWriter.PreviewDocumentJsonAsync</c> on the store and compares its answer with the
/// studio's round trip.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing is read or written.</b> The first implementation of the writer (v9.53.0, unchanged at v9.57.0) resolves the type name in
/// memory, deserializes the edit with the store's own serializer, refuses an id in the JSON that differs from the
/// requested one, and serializes the document back: no session, no connection, no <c>EnsureStorageExistsAsync</c>
/// (hard rule 14), and no tenant or database (hard rule 15). A store that is not an
/// <see cref="IDocumentStoreDiagnosticsWriter" /> answers <see cref="StorePreviewVerdict.Unavailable" />, in the words of
/// the module's <see cref="StoreText" />.
/// </para>
/// <para>
/// <b>The type is named by the module</b>, in the spelling its store's resolver reads (the CLR full name, for the first store) - the concrete type the row's type column names, for a hierarchy,
/// which the store's resolver finds among the root's subclasses and deserializes as itself, exactly as the studio's round
/// trip does.
/// </para>
/// </remarks>
internal static class StoreEditPreview
{
    /// <summary>The longest refusal the dialog prints; a serializer's message can carry a fragment of the document.</summary>
    internal const int MaxReasonLength = 600;

    /// <summary>
    /// Asks the store what saving <paramref name="editedJson" /> as <paramref name="documentTypeName" /> would keep, and
    /// compares it with <paramref name="studioRoundTrip" />.
    /// </summary>
    /// <param name="store">The store object the document belongs to; the store's own preview is asked when it implements the writer.</param>
    /// <param name="text">The module's words, for the reason a store with no preview gives.</param>
    /// <param name="documentTypeName">The concrete CLR type the studio's round trip used, spelled the way the store's own resolver reads it: the module chooses the spelling, because a nested type is spelled differently by different resolvers.</param>
    /// <param name="id">The document's id, as the studio addresses it.</param>
    /// <param name="editedJson">The edit.</param>
    /// <param name="studioRoundTrip">What the studio's round trip produced from the same edit.</param>
    /// <param name="cancellationToken">Cancels the preview.</param>
    public static async Task<StorePreviewCheck> CheckAsync(
        object store,
        StoreText text,
        string documentTypeName,
        string id,
        string editedJson,
        string studioRoundTrip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(documentTypeName);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(editedJson);
        ArgumentNullException.ThrowIfNull(studioRoundTrip);

        if (store is not IDocumentStoreDiagnosticsWriter writer)
        {
            return new StorePreviewCheck
            {
                Verdict = StorePreviewVerdict.Unavailable,
                Reason = text.PreviewUnavailable,
            };
        }

        string storeJson;

        try
        {
            storeJson = await writer
                .PreviewDocumentJsonAsync(new DocumentWriteRequest(documentTypeName, id, editedJson), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Refused(exception);
        }

        JsonDiffResult differences = RoundTripDiffer.Diff(studioRoundTrip, storeJson);

        return new StorePreviewCheck
        {
            Verdict = differences.IsEmpty ? StorePreviewVerdict.Agrees : StorePreviewVerdict.Disagrees,
            StoreJson = storeJson,
            Differences = differences,
        };
    }

    private static StorePreviewCheck Refused(Exception exception)
    {
        // The store's words can carry what the visitor typed - the edited JSON, its id - so they reach the dialog escaped and
        // bounded, as error words reach every refusal (H1; INT-W1), then cut to the dialog's own length.
        string message = StudioLogValue.CapText(exception.Message) ?? string.Empty;

        if (message.Length > MaxReasonLength)
        {
            message = message[..MaxReasonLength] + "…";
        }

        return new StorePreviewCheck
        {
            Verdict = StorePreviewVerdict.Refused,
            Reason = exception.GetType().Name + ": " + message,
        };
    }
}
