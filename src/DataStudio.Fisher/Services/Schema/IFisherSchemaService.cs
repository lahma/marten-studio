using DataStudio.Database.Services;

namespace DataStudio.Fisher.Services.Schema;

/// <summary>What the Schema page reads and the one place a schema change is applied from, per database file.</summary>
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

    /// <summary>
    /// Applies the options' schema to the file, with <c>AutoCreate.CreateOrUpdate</c>. The capability, the store policy and the write policy for the database as a whole (never one tenant),
    /// the typed confirmation and the preview all come first, in the service, and every outcome is audited.
    /// </summary>
    /// <param name="scope">The visitor's scope; the tenant in it is dropped.</param>
    /// <param name="confirmation">What the visitor typed: <see cref="FisherSchemaFileFacts.ConfirmationPhrase" /> - the file's name and the store and database it belongs to - so a confirmation read for another file is refused.</param>
    /// <param name="cancellationToken">Cancels the steps before anything has been changed; the apply itself runs on a token of its own.</param>
    /// <exception cref="StudioCapabilityDeniedException">The capability is off, or the module is read-only.</exception>
    /// <exception cref="StudioNotAuthorizedException">The store policy or the write policy refused the visitor.</exception>
    /// <exception cref="InvalidOperationException">The typed confirmation did not match.</exception>
    /// <remarks>Every refusal or failure past the two policies is one ring entry and one event 9802, and a memory database, a suspended tenant and a Fisher database that names another file are refused before anything changes.</remarks>
    Task<FisherSchemaApplyResult> ApplyAsync(StudioScope scope, string confirmation, CancellationToken cancellationToken = default);
}
