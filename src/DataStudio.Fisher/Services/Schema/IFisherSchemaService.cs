using DataStudio.Database.Services;

namespace DataStudio.Fisher.Services.Schema;

/// <summary>What the Schema page reads, per database file. Nothing here changes one.</summary>
internal interface IFisherSchemaService
{
    /// <summary>
    /// Compares the file behind <paramref name="scope" /> with this host's Fisher options, read-only and on the studio's own connection. Behind the store policy for the database as a
    /// whole: it reads the catalog and no row, so no capability is asked. Never throws but for cancellation.
    /// </summary>
    /// <param name="scope">The visitor's scope; a tenant in it is dropped, because a file's schema belongs to no tenant.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FisherSchemaCheck> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>Renders the SQL Fisher's migration would run for the file, without running it. Gated as <see cref="CheckAsync" />.</summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<FisherSchemaPreview> PreviewAsync(StudioScope scope, CancellationToken cancellationToken = default);
}
