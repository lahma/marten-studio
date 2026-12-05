using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using DataStudio.StoreKit.Services.Documents;

namespace DataStudio.Fisher.Services.Documents;

/// <summary>Where a document's version is kept: the three ways Fisher answers <c>StoredDocument.Version</c>.</summary>
internal enum FisherVersionKind
{
    /// <summary>A <c>guid_version</c> column (<c>UseOptimisticConcurrency</c>).</summary>
    GuidColumn,

    /// <summary>A numeric <c>revision</c> column (<c>UseNumericRevisions</c>).</summary>
    Revision,

    /// <summary>No column: Fisher derives an opaque token from the row's content.</summary>
    Content,
}

/// <summary>
/// Fisher's version of a document row and the kit's <see cref="DocumentConcurrencyToken" />, in both directions.
/// </summary>
/// <remarks>
/// <para>
/// <b>A token for every row.</b> Fisher guards a write with the row's <c>StoredDocument.Version</c> whether or not the type kept a version column: the Guid column's canonical text, the numeric
/// revision, or - for a type with neither - the first 32 hex digits of a SHA-256 over <c>last_modified</c>, <c>data</c> and (for a soft-deleted row) <c>deleted_at</c>, which Fisher computes in
/// <c>DocumentStore.DocumentDiagnostics.cs</c> (<c>ContentVersion</c>, v2.0.0-rc.4). The kit's token holds a Guid or a number, and 32 hex digits are a Guid in the <c>N</c> format, so the
/// content version travels as <c>Guid.ParseExact(hash, "N")</c> and is formatted back with <c>"N"</c>. The hash is re-implemented here, on the row's raw columns, and
/// <c>FisherVersionTokenTests</c> pins it against Fisher's own <c>LoadDocumentJsonAsync(...).Version</c>: if Fisher changes its recipe the test fails, and a save then refuses every edit as a
/// conflict rather than writing over a row.
/// </para>
/// </remarks>
internal static class FisherVersionToken
{
    /// <summary>The kind of version a mapping keeps.</summary>
    /// <param name="useOptimisticConcurrency">The mapping's <c>UseOptimisticConcurrency</c>.</param>
    /// <param name="useNumericRevisions">The mapping's <c>UseNumericRevisions</c>.</param>
    public static FisherVersionKind KindOf(bool useOptimisticConcurrency, bool useNumericRevisions) =>
        useOptimisticConcurrency ? FisherVersionKind.GuidColumn : useNumericRevisions ? FisherVersionKind.Revision : FisherVersionKind.Content;

    /// <summary>The first 32 hex digits of Fisher's content hash: <c>$"{lastModified}\n{json}"</c>, plus <c>\n{deletedAt}</c> for a soft-deleted row, as UTF-8.</summary>
    /// <param name="lastModified">The <c>last_modified</c> column's raw text.</param>
    /// <param name="json">The <c>data</c> column's raw text.</param>
    /// <param name="deletedAt">The <c>deleted_at</c> column's raw text, or <see langword="null" /> for a live row.</param>
    public static string ContentVersion(string? lastModified, string json, string? deletedAt) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(deletedAt is null
            ? $"{lastModified}\n{json}"
            : $"{lastModified}\n{json}\n{deletedAt}")))[..32];

    /// <summary>The token a row's columns say, as Fisher's own read would version it.</summary>
    /// <param name="kind">Where the mapping keeps its version.</param>
    /// <param name="row">The row, with its raw columns.</param>
    /// <returns>The token, or <see cref="DocumentConcurrencyToken.None" /> where the version column holds nothing the studio can read.</returns>
    public static DocumentConcurrencyToken Of(FisherVersionKind kind, FisherWriteRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        switch (kind)
        {
            case FisherVersionKind.GuidColumn:
                return Guid.TryParse(row.GuidVersion, CultureInfo.InvariantCulture, out Guid version) ? DocumentConcurrencyToken.ForVersion(version) : DocumentConcurrencyToken.None;

            case FisherVersionKind.Revision:
                return row.Revision is { } revision ? DocumentConcurrencyToken.ForRevision(revision) : DocumentConcurrencyToken.None;

            default:
                string hash = ContentVersion(row.LastModified, row.Json, row.DeletedAt);
                return DocumentConcurrencyToken.ForVersion(Guid.ParseExact(hash, "N"));
        }
    }

    /// <summary>The token as Fisher's <c>ExpectedVersion</c> spells it.</summary>
    /// <param name="kind">Where the mapping keeps its version.</param>
    /// <param name="token">The token.</param>
    /// <returns>The text, or <see langword="null" /> when the token does not hold what the kind needs.</returns>
    public static string? Expected(FisherVersionKind kind, DocumentConcurrencyToken token) => kind switch
    {
        FisherVersionKind.GuidColumn => token.Version?.ToString("D", CultureInfo.InvariantCulture),
        FisherVersionKind.Revision => token.Revision?.ToString(CultureInfo.InvariantCulture),
        _ => token.Version?.ToString("N", CultureInfo.InvariantCulture),
    };

    /// <summary>Reads Fisher's <c>StoredDocument.Version</c> back into a token.</summary>
    /// <param name="kind">Where the mapping keeps its version.</param>
    /// <param name="version">Fisher's text.</param>
    public static DocumentConcurrencyToken Parse(FisherVersionKind kind, string? version)
    {
        if (string.IsNullOrEmpty(version))
        {
            return DocumentConcurrencyToken.None;
        }

        switch (kind)
        {
            case FisherVersionKind.Revision:
                return long.TryParse(version, NumberStyles.Integer, CultureInfo.InvariantCulture, out long revision) ? DocumentConcurrencyToken.ForRevision(revision) : DocumentConcurrencyToken.None;

            case FisherVersionKind.GuidColumn:
                return Guid.TryParse(version, CultureInfo.InvariantCulture, out Guid guid) ? DocumentConcurrencyToken.ForVersion(guid) : DocumentConcurrencyToken.None;

            default:
                return Guid.TryParseExact(version, "N", out Guid hash) ? DocumentConcurrencyToken.ForVersion(hash) : DocumentConcurrencyToken.None;
        }
    }
}
