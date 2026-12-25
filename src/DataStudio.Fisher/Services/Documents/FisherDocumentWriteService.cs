using System.Globalization;

using JasperFx.Core.Reflection;
using JasperFx.Documents;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Documents;
using DataStudio.Services;

namespace DataStudio.Fisher.Services.Documents;

/// <summary>
/// <see cref="IDocumentWriteService" /> over a Fisher store: the preview, save, delete, undelete and bulk delete of the store kit's Documents page, each gated, authorized and audited here, in the
/// service (hard rule 5), and made through Fisher's own diagnostics writer and never through SQL of the studio's.
/// </summary>
/// <remarks>
/// <para>
/// <b>The order of every write</b> is the write gate's: the capability, the store policy and the write policy, the scope resolved with the capability named, then rule W-T - the file Fisher will pick
/// for the tenant it is given must be the file the studio resolved - and only then the read of the row and Fisher's call. Every outcome is audited, on failure as on success.
/// </para>
/// <para>
/// <b>What a write never does.</b> Fisher's writer ensures the document table before it writes, which would create a table the file lacks: the service reads the file's own columns first and
/// refuses a collection whose table is not there. A collection kept per tenant is never written without a tenant (Fisher would write the default tenant's row), and the writer is given a tenant
/// only where it picks a file by it or keys the row by it.
/// </para>
/// <para>
/// <b>A bulk delete is not one transaction.</b> Fisher's writer takes its file's write lock for one document at a time, so each id has its own outcome and the audit entry says so. A hierarchy's
/// sub-class is not public in Fisher, so a row's own type is found from what the application has loaded (<see cref="FisherWriteTarget" />).
/// </para>
/// <para>
/// <b>A document a projection writes is not edited</b> (the kit's <c>ProjectionOwnedDocuments</c>, detected as the reads detect it: <see cref="FisherCollections.IsProjectionOwned" />). Fisher writes a
/// projected document with numeric revisions as an overwrite whose revision is the version of its stream (fisher#369), and a save here would move it one past: the preview and the save are refused
/// before the row is read, a delete and an undelete are not (a rebuild recreates the document, and neither touches the revision).
/// </para>
/// </remarks>
internal sealed class FisherDocumentWriteService : IDocumentWriteService
{
    private const string PreviewAction = "PreviewDocumentEdit";
    private const string SaveAction = "EditDocument";
    private const string DeleteAction = "DeleteDocument";
    private const string UndeleteAction = "UndeleteDocument";
    private const string BulkDeleteAction = "BulkDeleteDocuments";

    private readonly FisherWriteGate gate;
    private readonly FisherReadSession reads;
    private readonly StudioAuthorization authorization;
    private readonly IServiceProvider services;
    private readonly ILogger<FisherDocumentWriteService> logger;
    private readonly StudioLogThrottle throttle;

    /// <param name="gate">The capability, the policies and the audit.</param>
    /// <param name="reads">The guarded read of a row.</param>
    /// <param name="authorization">The visitor, for event 9803.</param>
    /// <param name="services">The container Fisher's writer is found in.</param>
    /// <param name="logger">The log.</param>
    /// <param name="throttle">The window a repeated failure (event 9239) is a Warning in once.</param>
    public FisherDocumentWriteService(
        FisherWriteGate gate,
        FisherReadSession reads,
        StudioAuthorization authorization,
        IServiceProvider services,
        ILogger<FisherDocumentWriteService> logger,
        StudioLogThrottle throttle)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(throttle);

        this.gate = gate;
        this.reads = reads;
        this.authorization = authorization;
        this.services = services;
        this.logger = logger;
        this.throttle = throttle;
    }

    /// <inheritdoc />
    public async Task<WritePreview> PreviewAsync(StudioScope scope, string alias, string id, string editedJson, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(editedJson);

        string target = Target(alias, id);
        FisherResolvedScope resolved = await AuthorizeAsync(StudioCapability.EditDocuments, scope, PreviewAction, target, cancellationToken).ConfigureAwait(false);
        WritePreview preview;

        try
        {
            preview = await PreviewCoreAsync(resolved, alias, id, editedJson, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            gate.RecordFailure(PreviewAction, target, exception, StudioCapability.EditDocuments, resolved.Scope);
            throw;
        }

        gate.Record(PreviewAction, target, preview.AuditOutcome, preview.Summary(), StudioCapability.EditDocuments, resolved.Scope);

        return preview;
    }

    /// <inheritdoc />
    public async Task<WriteResult> SaveAsync(
        StudioScope scope,
        string alias,
        string id,
        string editedJson,
        DocumentConcurrencyToken expectedToken,
        bool acknowledgeDrops,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(editedJson);

        string target = Target(alias, id);
        FisherResolvedScope resolved = await AuthorizeAsync(StudioCapability.EditDocuments, scope, SaveAction, target, cancellationToken).ConfigureAwait(false);
        WriteResult result;

        try
        {
            result = await SaveCoreAsync(resolved, alias, id, editedJson, expectedToken, acknowledgeDrops, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            gate.RecordFailure(SaveAction, target, exception, StudioCapability.EditDocuments, resolved.Scope);
            throw;
        }

        gate.Record(SaveAction, target, result.AuditOutcome, result.IsSaved ? result.Preview?.Summary() ?? "Saved." : result.AuditMessage(), StudioCapability.EditDocuments, resolved.Scope);

        // 9803: the save happened and it lost something. The dialog showed the paths before the click; this is the record that somebody accepted them.
        if (result.IsSaved && result.Preview is { HasDrops: true } preview)
        {
            logger.FisherDocumentWriteRoundTripDropped(
                await authorization.UserNameAsync().ConfigureAwait(false),
                preview.DocumentTypeName ?? alias,
                id,
                resolved.StoreKey,
                preview.DroppedPaths.Length,
                preview.DroppedPathsSummary());
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<DeleteResult> DeleteAsync(StudioScope scope, string alias, string id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(id);

        string target = Target(alias, id);
        FisherResolvedScope resolved = await AuthorizeAsync(StudioCapability.DeleteDocuments, scope, DeleteAction, target, cancellationToken).ConfigureAwait(false);
        DeleteResult result;

        try
        {
            result = await DeleteCoreAsync(resolved, alias, id, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            gate.RecordFailure(DeleteAction, target, exception, StudioCapability.DeleteDocuments, resolved.Scope);
            throw;
        }

        gate.Record(DeleteAction, target, result.AuditOutcome, result.Describe(), StudioCapability.DeleteDocuments, resolved.Scope);

        return result;
    }

    /// <inheritdoc />
    public async Task<DeleteResult> UndeleteAsync(StudioScope scope, string alias, string id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(id);

        string target = Target(alias, id);
        FisherResolvedScope resolved = await AuthorizeAsync(StudioCapability.DeleteDocuments, scope, UndeleteAction, target, cancellationToken).ConfigureAwait(false);
        DeleteResult result;

        try
        {
            result = await UndeleteCoreAsync(resolved, alias, id, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            gate.RecordFailure(UndeleteAction, target, exception, StudioCapability.DeleteDocuments, resolved.Scope);
            throw;
        }

        gate.Record(UndeleteAction, target, result.AuditOutcome, result.Describe(), StudioCapability.DeleteDocuments, resolved.Scope);

        return result;
    }

    /// <inheritdoc />
    public async Task<BulkDeleteResult> BulkDeleteAsync(StudioScope scope, string alias, IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(ids);

        string target = string.Create(CultureInfo.InvariantCulture, $"{WriteAuditText.Sanitize(alias, WriteAuditText.MaxTokenLength)} ({ids.Count} ids)");
        FisherResolvedScope resolved = await AuthorizeAsync(StudioCapability.DeleteDocuments, scope, BulkDeleteAction, target, cancellationToken).ConfigureAwait(false);
        (BulkDeleteResult Result, string? Cancelled, Exception? Failure) outcome;

        try
        {
            outcome = await BulkDeleteCoreAsync(resolved, alias, ids, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            gate.RecordFailure(BulkDeleteAction, target, exception, StudioCapability.DeleteDocuments, resolved.Scope);
            throw;
        }

        string summary = outcome.Result.Accepted ? outcome.Result.Summary() + " " + FisherWords.WriteBulkNotAtomic : outcome.Result.Summary();

        if (outcome.Failure is { } failed)
        {
            gate.RecordFailure(BulkDeleteAction, target, failed, StudioCapability.DeleteDocuments, resolved.Scope, before: summary);
        }
        else
        {
            gate.Record(
                BulkDeleteAction,
                target,
                outcome.Cancelled is null ? outcome.Result.AuditOutcome : StudioActionOutcome.Failed,
                outcome.Cancelled is { } cancelled ? summary + " " + cancelled : summary,
                StudioCapability.DeleteDocuments,
                resolved.Scope);
        }

        return outcome.Result;
    }

    // ---- the preview and the save ----

    private async Task<WritePreview> PreviewCoreAsync(FisherResolvedScope resolved, string alias, string id, string editedJson, CancellationToken cancellationToken)
    {
        Loaded loaded = await LoadAsync(resolved, alias, [id], cancellationToken, forEdit: true).ConfigureAwait(false);

        if (loaded.Refusal is { } refusal)
        {
            return WritePreview.Refused(alias, id, refusal, editedJson: editedJson, auditReason: loaded.AuditReason);
        }

        FisherWriteTarget target = loaded.Target!;
        Found found = loaded.Rows[0];

        if (found.Error is { } error)
        {
            return WritePreview.Refused(alias, id, error, editedJson: editedJson, documentTypeName: target.RootType.Name);
        }

        if (found.Row is not { } row)
        {
            return WritePreview.NotFound(alias, id, target.RootType.Name);
        }

        (Type? type, string? typeRefusal) = target.RuntimeType(row);

        if (type is null)
        {
            return WritePreview.Refused(alias, id, typeRefusal!, typeIsConstructible: false, editedJson: editedJson, storedJson: row.Json, documentTypeName: target.RootType.Name);
        }

        DocumentConcurrencyToken token = FisherVersionToken.Of(target.Kind, row);
        FisherWritePreviews.Result built = FisherWritePreviews.Build(alias, id, type, resolved.Store.Options.Serializer, row.Json, row.Id, target.Mapping.IdMember, editedJson, token, target.Kind, Unexpected(resolved));

        if (built.Preview.Status != WritePreviewStatus.Ready || built.Preview.RoundTrippedJson is not { } roundTrip)
        {
            return built.Preview;
        }

        // Fisher's own preview of the same save, beside the round trip: nothing is read or written, and the kit asks it of the writer (D54: its one call is named there).
        StorePreviewCheck check = await StoreEditPreview
            .CheckAsync((object?) FindWriter(resolved) ?? resolved.Store, FisherStoreText.Instance, type.FullNameInCode(), id, editedJson, roundTrip, Unexpected(resolved), cancellationToken)
            .ConfigureAwait(false);

        return built.Preview with { StoreCheck = check };
    }

    private async Task<WriteResult> SaveCoreAsync(
        FisherResolvedScope resolved,
        string alias,
        string id,
        string editedJson,
        DocumentConcurrencyToken expectedToken,
        bool acknowledgeDrops,
        CancellationToken cancellationToken)
    {
        Loaded loaded = await LoadAsync(resolved, alias, [id], cancellationToken, forEdit: true).ConfigureAwait(false);

        if (loaded.Refusal is { } refusal)
        {
            return WriteResult.Refused(refusal, preview: null, auditReason: loaded.AuditReason);
        }

        FisherWriteTarget target = loaded.Target!;
        Found found = loaded.Rows[0];

        if (found.Error is { } error)
        {
            return WriteResult.Refused(error);
        }

        if (found.Row is not { } row)
        {
            WritePreview notFound = WritePreview.NotFound(alias, id, target.RootType.Name);

            return WriteResult.StateConflict(notFound.Reason!, notFound);
        }

        (Type? type, string? typeRefusal) = target.RuntimeType(row);

        if (type is null)
        {
            return WriteResult.Refused(typeRefusal!);
        }

        DocumentConcurrencyToken current = FisherVersionToken.Of(target.Kind, row);
        FisherWritePreviews.Result built = FisherWritePreviews.Build(alias, id, type, resolved.Store.Options.Serializer, row.Json, row.Id, target.Mapping.IdMember, editedJson, current, target.Kind, Unexpected(resolved));
        WritePreview preview = built.Preview;

        if (built.Document is null)
        {
            // The preview's own audit wording where it has one: an id the edit changed to, or a converter's message, stays on the screen and out of the log.
            return WriteResult.Refused(preview.Reason ?? FisherWords.WriteRefusedByTheStoreAudit("none"), preview, preview.AuditReason);
        }

        if (!current.IsKnown)
        {
            return WriteResult.Refused(FisherWords.WriteVersionUnreadable, preview);
        }

        if (row.IsDeleted)
        {
            return WriteResult.StateConflict(FisherWords.WriteDocumentIsDeleted, preview);
        }

        if (preview.HasDrops && !acknowledgeDrops)
        {
            return WriteResult.Refused(FisherWords.WriteWouldDrop(preview.DocumentTypeName ?? alias, preview.DroppedPaths.Length, preview.DroppedPathsSummary()), preview);
        }

        string? expected = FisherVersionToken.Expected(target.Kind, expectedToken);

        if (expected is null)
        {
            return WriteResult.Refused(FisherWords.WriteNoVersionOnTheEdit, preview);
        }

        if (FindWriter(resolved) is not { } writer)
        {
            return WriteResult.Refused(FisherWords.WriteStoreHasNoWriter(resolved.StoreKey), preview);
        }

        DocumentWriteResult written;

        try
        {
            written = await writer
                .SaveDocumentJsonAsync(new DocumentWriteRequest(type.FullNameInCode(), row.Id, editedJson) { ExpectedVersion = expected, TenantId = TenantFor(resolved, target) }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            // The writer was called and refused the argument: the store was called, so the audit says failed.
            return WriteResult.StoreDeclined(FisherWords.WriteRefusedByTheStore(exception.GetType().Name, Bounded(exception.Message)), preview, FisherWords.WriteRefusedByTheStoreAudit(exception.GetType().Name));
        }

        return written.Status switch
        {
            DocumentWriteStatus.Saved => WriteResult.Saved(FisherVersionToken.Parse(target.Kind, written.Document?.Version), preview),
            DocumentWriteStatus.ConcurrencyConflict when written.Document is { } now => WriteResult.Conflict(FisherVersionToken.Parse(target.Kind, now.Version), preview),
            _ => WriteResult.StateConflict(FisherWords.WriteDeletedWhileOpen, preview),
        };
    }

    // ---- delete, undelete and the bulk delete ----

    private async Task<DeleteResult> DeleteCoreAsync(FisherResolvedScope resolved, string alias, string id, CancellationToken cancellationToken)
    {
        Loaded loaded = await LoadAsync(resolved, alias, [id], cancellationToken).ConfigureAwait(false);

        if (loaded.Refusal is { } refusal)
        {
            return DeleteResult.Refused(alias, id, refusal);
        }

        FisherWriteTarget target = loaded.Target!;
        Found found = loaded.Rows[0];

        if (found.Error is { } error)
        {
            return DeleteResult.Refused(alias, id, error);
        }

        if (found.Row is not { } row)
        {
            return DeleteResult.NotFound(alias, id);
        }

        if (row.IsDeleted)
        {
            return DeleteResult.StateConflict(alias, id, FisherWords.WriteAlreadyDeleted);
        }

        return await DeleteOneAsync(resolved, target, alias, row, id, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DeleteResult> UndeleteCoreAsync(FisherResolvedScope resolved, string alias, string id, CancellationToken cancellationToken)
    {
        Loaded loaded = await LoadAsync(resolved, alias, [id], cancellationToken, requireSoftDelete: true).ConfigureAwait(false);

        if (loaded.Refusal is { } refusal)
        {
            return DeleteResult.Refused(alias, id, refusal);
        }

        FisherWriteTarget target = loaded.Target!;
        Found found = loaded.Rows[0];

        if (found.Error is { } error)
        {
            return DeleteResult.Refused(alias, id, error);
        }

        if (found.Row is not { } row)
        {
            return DeleteResult.NotFound(alias, id);
        }

        if (!row.IsDeleted)
        {
            return DeleteResult.Undeleted(alias, id, FisherWords.WriteNotDeleted);
        }

        if (FindWriter(resolved) is not { } writer)
        {
            return DeleteResult.Refused(alias, id, FisherWords.WriteStoreHasNoWriter(resolved.StoreKey));
        }

        DocumentWriteResult written;

        try
        {
            written = await writer
                .UndeleteDocumentAsync(new DocumentUndeleteRequest(target.RootType.FullNameInCode(), row.Id) { TenantId = TenantFor(resolved, target) }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            // The writer was called and refused the argument: the store was called, so the audit says failed.
            return DeleteResult.StoreDeclined(alias, id, FisherWords.WriteRefusedByTheStore(exception.GetType().Name, Bounded(exception.Message)), FisherWords.WriteRefusedByTheStoreAudit(exception.GetType().Name));
        }

        return written.Status switch
        {
            DocumentWriteStatus.Undeleted => DeleteResult.Undeleted(alias, id),
            DocumentWriteStatus.NotFound => DeleteResult.NotFound(alias, id),
            DocumentWriteStatus.NotSupported => DeleteResult.StoreDeclined(alias, id, FisherWords.WriteUndeleteNotSupported(WriteAuditText.Sanitize(alias, WriteAuditText.MaxTokenLength))),
            _ => DeleteResult.StateConflict(alias, id, FisherWords.WriteMovedUnderTheWrite),
        };
    }

    private async Task<DeleteResult> DeleteOneAsync(FisherResolvedScope resolved, FisherWriteTarget target, string alias, FisherWriteRow row, string id, CancellationToken cancellationToken)
    {
        if (FindWriter(resolved) is not { } writer)
        {
            return DeleteResult.Refused(alias, id, FisherWords.WriteStoreHasNoWriter(resolved.StoreKey));
        }

        DocumentWriteResult written;

        try
        {
            written = await writer
                .DeleteDocumentAsync(new DocumentDeleteRequest(target.RootType.FullNameInCode(), row.Id) { TenantId = TenantFor(resolved, target) }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            // The writer was called and refused the argument: the store was called, so the audit says failed.
            return DeleteResult.StoreDeclined(alias, id, FisherWords.WriteRefusedByTheStore(exception.GetType().Name, Bounded(exception.Message)), FisherWords.WriteRefusedByTheStoreAudit(exception.GetType().Name));
        }

        return written.Status switch
        {
            DocumentWriteStatus.Deleted => target.SoftDeleted ? DeleteResult.SoftDeleted(alias, id) : DeleteResult.HardDeleted(alias, id),
            DocumentWriteStatus.NotFound => DeleteResult.NotFound(alias, id),
            _ => DeleteResult.StateConflict(alias, id, FisherWords.WriteMovedUnderTheWrite),
        };
    }

    /// <returns>What happened to each id, and what stopped the rest: a cancellation, in the studio's words, or the exception Fisher threw.</returns>
    private async Task<(BulkDeleteResult Result, string? Cancelled, Exception? Failure)> BulkDeleteCoreAsync(FisherResolvedScope resolved, string alias, IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        if (ids.Count > DocumentLimits.MaxBulkDeleteIds)
        {
            return (BulkDeleteResult.Refused(FisherWords.WriteBulkTooMany(ids.Count, DocumentLimits.MaxBulkDeleteIds)), null, null);
        }

        if (ids.Count == 0)
        {
            return (BulkDeleteResult.Completed([]), null, null);
        }

        Loaded loaded = await LoadAsync(resolved, alias, ids, cancellationToken).ConfigureAwait(false);

        if (loaded.Refusal is { } refusal)
        {
            return (BulkDeleteResult.Refused(refusal), null, null);
        }

        FisherWriteTarget target = loaded.Target!;
        DeleteResult[] outcomes = new DeleteResult[ids.Count];
        Dictionary<string, DeleteResult> done = new(StringComparer.Ordinal);
        string? cancelled = null;
        Exception? failure = null;

        for (int i = 0; i < ids.Count; i++)
        {
            Found found = loaded.Rows[i];

            // Each id commits on its own, so a cancellation does not undo what went before it: the rest are not attempted, and the entry the caller writes says how many were deleted.
            if (cancelled is null && failure is null && cancellationToken.IsCancellationRequested)
            {
                cancelled = FisherWords.WriteBulkCancelled(DeletedCount(outcomes, i));
            }

            if (cancelled is not null || failure is not null)
            {
                outcomes[i] = DeleteResult.Refused(alias, ids[i], cancelled is not null ? FisherWords.WriteBulkNotAttemptedCancelled : FisherWords.WriteBulkNotAttempted);
            }
            else if (found.Error is { } error)
            {
                outcomes[i] = DeleteResult.Refused(alias, ids[i], error);
            }
            else if (found.Row is not { } row)
            {
                outcomes[i] = DeleteResult.NotFound(alias, ids[i]);
            }
            else if (row.IsDeleted)
            {
                outcomes[i] = DeleteResult.StateConflict(alias, ids[i], FisherWords.WriteAlreadyDeleted);
            }
            else if (done.TryGetValue(row.Id, out DeleteResult? first))
            {
                // The same id twice in one selection is one delete and two answers.
                outcomes[i] = first with { Id = ids[i] };
            }
            else
            {
                try
                {
                    outcomes[i] = await DeleteOneAsync(resolved, target, alias, row, ids[i], cancellationToken).ConfigureAwait(false);
                    done[row.Id] = outcomes[i];
                }
                catch (OperationCanceledException)
                {
                    // Cancelled inside Fisher's write: whether this one committed first is not known, and the entry says so rather than guess.
                    cancelled = FisherWords.WriteBulkCancelled(DeletedCount(outcomes, i));
                    outcomes[i] = DeleteResult.Refused(alias, ids[i], FisherWords.WriteBulkCancelledInFlight);
                }
                catch (Exception exception)
                {
                    failure = exception;
                    outcomes[i] = DeleteResult.Refused(alias, ids[i], FisherWords.WriteBulkFailed(exception.GetType().Name));
                }
            }
        }

        return (BulkDeleteResult.Completed([.. outcomes]), cancelled, failure);
    }

    private static int DeletedCount(DeleteResult?[] outcomes, int before) => outcomes.Take(before).Count(static x => x is { Changed: true });

    // ---- the front door and the read ----

    private async Task<FisherResolvedScope> AuthorizeAsync(StudioCapability capability, StudioScope scope, string action, string target, CancellationToken cancellationToken)
    {
        try
        {
            return await gate.AuthorizeAsync(capability, scope, action, target, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or StudioCapabilityDeniedException or StudioNotAuthorizedException
                                                            or KeyNotFoundException or StudioStoreUnavailableException))
        {
            // The gate audits every refusal it makes, a file that is not there and a store that will not build included: only what it did not expect is recorded here.
            gate.RecordFailure(action, target, exception, capability, scope);
            throw;
        }
    }

    /// <summary>What the read of the rows of a write found.</summary>
    /// <param name="Target">The collection, or <see langword="null" /> when it was refused.</param>
    /// <param name="Refusal">Why nothing was read, or <see langword="null" />.</param>
    /// <param name="Rows">One entry per id asked for.</param>
    /// <param name="AuditReason">What the audit records instead of <paramref name="Refusal" />, when the two differ.</param>
    private sealed record Loaded(FisherWriteTarget? Target, string? Refusal, IReadOnlyList<Found> Rows, string? AuditReason = null);

    /// <param name="Row">The row, or <see langword="null" /> when there is none.</param>
    /// <param name="Error">Why the id could not be looked up, or <see langword="null" />.</param>
    private sealed record Found(FisherWriteRow? Row, string? Error);

    /// <summary>
    /// The refusals that need no row - no such collection, the file Fisher would pick, a table the file lacks, a tenant the collection needs - and then the rows, read on the guarded connection.
    /// </summary>
    private async Task<Loaded> LoadAsync(FisherResolvedScope resolved, string alias, IReadOnlyList<string> ids, CancellationToken cancellationToken, bool requireSoftDelete = false, bool forEdit = false)
    {
        string shown = WriteAuditText.Sanitize(alias, WriteAuditText.MaxTokenLength);

        if (FisherWriteTarget.Find(resolved.Store, alias) is not { } target)
        {
            return new Loaded(null, FisherWords.WriteNoSuchCollection(shown, resolved.StoreKey), []);
        }

        if (requireSoftDelete && !target.SoftDeleted)
        {
            return new Loaded(null, FisherWords.WriteNotSoftDeleted(shown), []);
        }

        // Before a file is touched: a document a projection writes is not edited, whatever the page shows (the kit's contract: the service refuses, not only the page).
        if (forEdit && FisherCollections.IsProjectionOwned(resolved.Store, target.Mapping))
        {
            return new Loaded(null, FisherWords.WriteProjectionOwned(WriteAuditText.Sanitize(ids.Count > 0 ? ids[0] : string.Empty, WriteAuditText.MaxTokenLength)), [], ProjectionOwnedDocuments.AuditReason);
        }

        // Rule W-T: the file Fisher will pick for the tenant it is given must be the file this scope resolved.
        if (FisherWriteGate.WhichFile(resolved) is { } sentence)
        {
            return new Loaded(null, sentence, []);
        }

        string? tenant = resolved.TenantId;

        Loaded read = await reads.ReadAsync(
            resolved,
            (connection, schema) =>
            {
                FisherTableInfo table = schema.Document(target.Alias);

                if (!table.HasAll("id", "data"))
                {
                    return new Loaded(null, FisherWords.WriteTableNotCreated(shown, resolved.File.FileName), []);
                }

                if (!table.Has(target.VersionColumn))
                {
                    return new Loaded(null, FisherWords.WriteVersionColumnMissing(shown, resolved.File.FileName, target.VersionColumn), []);
                }

                if ((target.Conjoined || table.IsTenantKeyed) && tenant is null)
                {
                    return new Loaded(null, FisherWords.WriteNeedsATenant(shown), []);
                }

                List<Found> rows = new(ids.Count);

                foreach (string id in ids)
                {
                    object? typed = target.TypedId(id);

                    if (typed is null || FisherDocumentQueries.BuildOne(table, typed, tenant) is not { } statement)
                    {
                        rows.Add(new Found(null, FisherWords.WriteIdNotValid(shown, WriteAuditText.Sanitize(id, WriteAuditText.MaxTokenLength))));
                        continue;
                    }

                    rows.Add(new Found(FisherReads.Rows(connection, statement, FisherWriteRow.Read).FirstOrDefault(), null));
                }

                return new Loaded(target, null, rows);
            },
            cancellationToken).ConfigureAwait(false);

        return read;
    }

    private IDocumentStoreDiagnosticsWriter? FindWriter(FisherResolvedScope resolved) =>
        FisherStoreRegistry.FindDiagnosticsWriter(resolved.Store, services) ?? resolved.Store as IDocumentStoreDiagnosticsWriter;

    /// <summary>
    /// The tenant Fisher's writer is given: the one the visitor selected where Fisher picks the file by it or keys the row by it, and none where the store is one file and the collection is not
    /// kept per tenant (the writer then writes the one file, whatever tenant it was told).
    /// </summary>
    private static string? TenantFor(FisherResolvedScope resolved, FisherWriteTarget target) =>
        target.Conjoined || FisherTenancyReader.KindOf(resolved.Store) != FisherTenancyKind.Single ? resolved.TenantId : null;

    /// <summary>What a preview says of an exception that says nothing about the edit: its type, and event 9239, which has its words.</summary>
    private Func<Exception, string> Unexpected(FisherResolvedScope resolved) =>
        exception => StudioHostFailure.LoggedWords(
            exception, FisherText.Instance, logger, throttle, "work out what saving an edited document would do", resolved.StoreKey, resolved.File.Identity);

    private static string Bounded(string message) => WriteAuditText.Sanitize(StudioLogValue.CapText(message), 600);

    /// <summary>The audit's name for what was acted on: both halves come from a URL, so both are sanitised.</summary>
    private static string Target(string alias, string id) =>
        WriteAuditText.Sanitize(alias, WriteAuditText.MaxTokenLength) + "/" + WriteAuditText.Sanitize(id, WriteAuditText.MaxTokenLength);
}
