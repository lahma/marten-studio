using System.Globalization;
using System.Reflection;

using Fisher;
using Fisher.Storage;

using Microsoft.Extensions.Logging;

using Weasel.Core;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services.Schema;

/// <summary>
/// <see cref="IFisherSchemaService" />: this file against this host's Fisher options, checked and previewed on the SQLite module's guarded read connection (D52, D54) and applied through
/// Fisher's own migration for that one file.
/// </summary>
/// <remarks>
/// <para>
/// <b>Everything is per database file.</b> The store-level overloads of Fisher's migration, assertion and apply reach every database a store knows and register tenants of a dynamic one, so
/// none is called (<c>FisherStorageEnsuringCallTests</c>); the check is Weasel's own comparison over the studio's connection, and the apply is the one database's
/// <see cref="FisherSchemaApplier" />.
/// </para>
/// <para>
/// <b>Apply uses <c>AutoCreate.CreateOrUpdate</c>, never <c>All</c>, and nothing here says it is additive:</b> the migration for SQLite rebuilds tables and can drop what the options do not
/// declare (<see cref="FisherWords.SchemaApplyCaution" />). The preview is rendered with the same mode, so what a person reads is what runs.
/// </para>
/// <para>
/// <b>The order of an apply</b> is <c>QueryService</c>'s (hard rule 5): the capability, then the store policy and the write policy - asked one at a time, so the refusal and event 9203 name the
/// one that said no - for the database as a whole whichever tenant is selected, then the scope resolved with the capability named, the typed confirmation, the preview and only then Fisher.
/// Every outcome is audited, on failure as on success.
/// </para>
/// </remarks>
internal sealed class FisherSchemaService : IFisherSchemaService
{
    /// <summary>How much of the migration's SQL goes into the audit entry and the log message.</summary>
    private const int AuditedSqlLength = 4000;

    private readonly IDatabaseSettings settings;
    private readonly StudioSourceResolver resolver;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioAuthorization authorization;
    private readonly StudioActionLog audit;
    private readonly FisherStoreRegistry registry;
    private readonly FisherTenancyReader reader;
    private readonly IServiceProvider services;
    private readonly ILogger<FisherSchemaService> logger;
    private readonly TimeProvider timeProvider;

    public FisherSchemaService(
        IDatabaseSettings settings,
        StudioSourceResolver resolver,
        StudioCapabilityGuard capabilities,
        StudioAuthorization authorization,
        StudioActionLog audit,
        FisherStoreRegistry registry,
        FisherTenancyReader reader,
        IServiceProvider services,
        ILogger<FisherSchemaService> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        this.settings = settings;
        this.resolver = resolver;
        this.capabilities = capabilities;
        this.authorization = authorization;
        this.audit = audit;
        this.registry = registry;
        this.reader = reader;
        this.services = services;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<FisherSchemaCheck> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        Examination found = await ExamineAsync(scope, cancellationToken).ConfigureAwait(false);

        if (found.Refusal is not null)
        {
            return FisherSchemaCheck.Refused(found.Refusal);
        }

        FisherFile file = found.File!;

        if (found.NotCreated)
        {
            return new FisherSchemaCheck(null, FisherSchemaStatus.NotCreated, new FisherSchemaFileFacts(file.FileName, null, null, RuntimeTenantOf(found)), found.Host, 0, [], FisherWords.SchemaNotCreated(file.FileName));
        }

        FisherSchemaFileFacts facts = new(file.FileName, SqlitePageSource.FileSize(found.Database!.FilePath, found.Database.IsInMemory, string.Empty), found.Read?.Facts, RuntimeTenantOf(found));

        if (found.Read is null)
        {
            return new FisherSchemaCheck(null, FisherSchemaStatus.Unreadable, facts, found.Host, 0, [], found.Failure);
        }

        IReadOnlyList<FisherSchemaObject> differences = FisherSchemaCatalog.Differences(found.Read.Migration);

        return new FisherSchemaCheck(
            null,
            found.Read.Migration.Difference == SchemaPatchDifference.None ? FisherSchemaStatus.Matches : FisherSchemaStatus.Differs,
            facts,
            found.Host,
            found.Read.Migration.Deltas.Count,
            differences,
            null);
    }

    /// <inheritdoc />
    public async Task<FisherSchemaPreview> PreviewAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        Examination found = await ExamineAsync(scope, cancellationToken).ConfigureAwait(false);

        if (found.Refusal is not null)
        {
            return FisherSchemaPreview.Refused(found.Refusal);
        }

        if (found.NotCreated)
        {
            return FisherSchemaPreview.None with { Notice = FisherWords.SchemaPreviewNotCreated };
        }

        if (found.Read is null)
        {
            return FisherSchemaPreview.None with { Notice = found.Failure };
        }

        try
        {
            return new FisherSchemaPreview(
                null,
                FisherSchemaCatalog.Render(found.Read.Migration),
                found.Read.Migration.Deltas.Count(static x => x.Difference != SchemaPatchDifference.None),
                FisherSchemaCatalog.Differences(found.Read.Migration),
                null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "schema preview", found.File!.Identity);

            return FisherSchemaPreview.None with { Notice = FisherWords.SchemaCheckFailed(SqliteHostFailure.Words(exception)) };
        }
    }

    /// <inheritdoc />
    public async Task<FisherSchemaApplyResult> ApplyAsync(StudioScope scope, string confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        string target = StudioLogValue.Cap(scope.DatabaseId) ?? string.Empty;

        // 1. The capability, process-wide. Hiding the button is a convenience; this is the refusal.
        try
        {
            capabilities.Require(StudioCapability.ApplySchemaChanges);
        }
        catch (StudioCapabilityDeniedException denied)
        {
            audit.RecordCapabilityDenied(denied, FisherWords.ApplySchemaAction, target);
            throw;
        }

        // 2. The visitor, against the store policy and then the write policy, for this store and database AS A WHOLE: an apply rewrites the file for every tenant that lives in it, so the
        //    question is asked with no tenant, whichever tenant the visitor has selected. One at a time, so the refusal names the policy that said no; every refusal is audited against the
        //    tenant-less scope, the one that was refused.
        StudioScope whole = scope with { TenantId = null };

        if (!await authorization.IsAuthorizedAsync(whole, capability: null, cancellationToken).ConfigureAwait(false))
        {
            audit.RecordScopeDenied(whole, DatabaseAccess.StorePolicyName(settings), FisherWords.ApplySchemaAction, target, StudioCapability.ApplySchemaChanges);
            throw new StudioNotAuthorizedException(whole);
        }

        ResolvedSource resolved;

        try
        {
            resolved = await resolver.ResolveAsync(whole, nameof(StudioCapability.ApplySchemaChanges), cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException)
        {
            audit.RecordScopeDenied(whole, DatabaseAccess.WritePolicyName(settings), FisherWords.ApplySchemaAction, target, StudioCapability.ApplySchemaChanges);
            throw;
        }
        catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            // A file that is not there, a store that will not build: nothing was changed, and the entry says so.
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, exception.Message, StudioCapability.ApplySchemaChanges, whole);

            return Failed(exception.Message);
        }

        if (resolved.Target is not SqliteDatabase database)
        {
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, SqliteWords.ReadsOnlyItsOwnDatabases, StudioCapability.ApplySchemaChanges, whole);

            return Failed(SqliteWords.ReadsOnlyItsOwnDatabases);
        }

        target = StudioLogValue.Cap(database.Identity) ?? target;
        (IDocumentStore? store, FisherFile? file) = await FindFileAsync(resolved.Source.Key, database.Identity, cancellationToken).ConfigureAwait(false);

        if (store is null || file is null)
        {
            string missing = FisherWords.NoDatabase(StudioLogValue.Cap(database.Identity) ?? string.Empty, resolved.Source.Key);
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, missing, StudioCapability.ApplySchemaChanges, whole);

            return Failed(missing);
        }

        // 3. What the visitor typed: the file's name. The dialog checks this too; this is the check that counts, because a Blazor circuit is a long-lived object a client can drive.
        if (file.FileName.Length == 0)
        {
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, FisherWords.SchemaNoFileToApply, StudioCapability.ApplySchemaChanges, whole);

            return Failed(FisherWords.SchemaNoFileToApply);
        }

        if (!string.Equals(confirmation?.Trim(), file.FileName, StringComparison.Ordinal))
        {
            string message = FisherWords.SchemaConfirmationMismatch;
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, message, StudioCapability.ApplySchemaChanges, whole);

            throw new InvalidOperationException(message);
        }

        // 4. Everything past the confirmation runs on a token of this method's own, never the caller's: the migration is a sequence of statements, and a closed tab or a dropped socket is not a
        //    decision to abandon one somebody has typed a file's name to start. The rendered script is inside the same boundary, because it is the audit record of what ran.
        using CancellationTokenSource applying = new();
        string user = await authorization.UserNameAsync().ConfigureAwait(false);

        FisherSchemaCatalog.Examined examined;
        string sql;

        try
        {
            SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);
            examined = await FisherSchemaCatalog.ExamineAsync(runner, database, FisherSchemaCatalog.Declared(store), applying.Token).ConfigureAwait(false);
            sql = FisherSchemaCatalog.Render(examined.Migration);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Nothing has been changed: the file could not be read to say what the migration would do.
            Debug(exception, "schema apply preview", database.Identity);
            string reason = FisherWords.SchemaCheckFailed(SqliteHostFailure.Words(exception));
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, reason, StudioCapability.ApplySchemaChanges, whole);

            return Failed(reason);
        }

        int objectCount = examined.Migration.Deltas.Count(static x => x.Difference != SchemaPatchDifference.None);

        if (examined.Migration.Difference == SchemaPatchDifference.None)
        {
            string nothing = FisherWords.SchemaNothingToApply(file.FileName);
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: true, nothing, StudioCapability.ApplySchemaChanges, whole);

            return new FisherSchemaApplyResult(true, SchemaPatchDifference.None.ToString(), 0, nothing);
        }

        (FisherDatabase? fisherDatabase, string? refusal) = FisherSchemaApplier.Find(store, file);

        if (fisherDatabase is null)
        {
            string reason = refusal ?? FisherWords.SchemaNoFisherDatabase(file.FileName);
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, reason, StudioCapability.ApplySchemaChanges, whole);

            return Failed(reason);
        }

        string auditedSql = StudioLogValue.CapText(sql.Length == 0 ? "(no statements)" : sql) ?? string.Empty;

        if (auditedSql.Length > AuditedSqlLength)
        {
            auditedSql = auditedSql[..AuditedSqlLength];
        }

        try
        {
            SchemaPatchDifference applied = await FisherSchemaApplier.ApplyAsync(fisherDatabase, applying.Token).ConfigureAwait(false);

            string summary = string.Create(
                CultureInfo.InvariantCulture,
                $"Applied {objectCount} object(s) with AutoCreate.CreateOrUpdate; Fisher reported {applied}. SQL: {auditedSql}");

            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: true, summary, StudioCapability.ApplySchemaChanges, whole);
            logger.SchemaChangeApplied(user, scope.StoreKey, database.Identity, summary);

            return new FisherSchemaApplyResult(true, applied.ToString(), objectCount, FisherWords.SchemaApplied(file.FileName, applied.ToString()));
        }
        catch (OperationCanceledException exception)
        {
            // Only the process going down reaches this, and it is precisely the case where the file may be half migrated: an audit that records nothing because the operation was
            // cancelled cannot answer what ran afterwards.
            string summary = FisherWords.SchemaApplyCancelledAudit + " SQL: " + auditedSql;
            audit.Record(FisherWords.ApplySchemaAction, target, succeeded: false, summary, StudioCapability.ApplySchemaChanges, whole);
            logger.SchemaChangeApplied(user, scope.StoreKey, database.Identity, "CANCELLED: " + summary);
            Debug(exception, "schema apply", database.Identity);

            throw;
        }
        catch (Exception exception)
        {
            // The ring keeps the kind of failure and the log keeps the words (bounded by the host-failure rule): every visitor the store policy passes reads the ring.
            audit.Record(
                FisherWords.ApplySchemaAction, target, succeeded: false, FisherWords.SchemaApplyFailedAudit(exception.GetType().Name) + " SQL: " + auditedSql, StudioCapability.ApplySchemaChanges, whole);
            logger.SchemaChangeApplied(user, scope.StoreKey, database.Identity, "FAILED: " + SqliteHostFailure.Words(exception) + " SQL: " + auditedSql);

            return new FisherSchemaApplyResult(false, SchemaPatchDifference.Invalid.ToString(), objectCount, FisherWords.SchemaApplyFailed(SqliteHostFailure.Words(exception)));
        }
    }

    /// <summary>The runtime tenant an apply on this file would register in the running process: the first of the file's tenants, escaped and bounded, for a store whose tenants come from a source.</summary>
    private static string? RuntimeTenantOf(Examination found) =>
        found.Store is { } store && found.File is { } file && FisherTenancyReader.KindOf(store) == FisherTenancyKind.Dynamic
            ? StudioLogValue.Cap(file.TenantIds.Count > 0 ? file.TenantIds[0] : file.Identity)
            : null;

    private static FisherSchemaApplyResult Failed(string message) => new(false, SchemaPatchDifference.Invalid.ToString(), 0, message);

    /// <summary>What a check or a preview read: where the file is, what the host declares, and what the guarded connection said.</summary>
    private sealed record Examination(
        string? Refusal,
        IDocumentStore? Store,
        FisherFile? File,
        SqliteDatabase? Database,
        FisherSchemaHostFacts? Host,
        bool NotCreated,
        FisherSchemaCatalog.Examined? Read,
        string? Failure);

    private async Task<Examination> ExamineAsync(StudioScope scope, CancellationToken cancellationToken)
    {
        StudioScope whole = scope with { TenantId = null };
        IDocumentStore? store;
        FisherFile? file;
        SqliteDatabase? database;

        try
        {
            ResolvedSource resolved = await resolver.ResolveAsync(whole, capability: null, cancellationToken).ConfigureAwait(false);

            if (resolved.Target is not SqliteDatabase resolvedDatabase)
            {
                return Refused(SqliteWords.ReadsOnlyItsOwnDatabases);
            }

            database = resolvedDatabase;
            (store, file) = await FindFileAsync(resolved.Source.Key, database.Identity, cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException)
        {
            return Refused(FisherWords.SchemaNotAuthorized);
        }
        catch (KeyNotFoundException exception)
        {
            // The resolver authorized the scope before it looked anything up, so what it could not find is the visitor's to hear about. A file that is simply not there is a result, not an
            // error: it is shown, and never opened.
            (store, file) = await FindFileAsync(whole.StoreKey, whole.DatabaseId, cancellationToken).ConfigureAwait(false);

            return store is not null && file is { Exists: false }
                ? new Examination(null, store, file, file.Database, HostFacts(store), NotCreated: true, null, null)
                : Refused(exception.Message);
        }
        catch (StudioStoreUnavailableException exception)
        {
            return Refused(exception.Message);
        }

        if (store is null || file is null)
        {
            return Refused(FisherWords.NoDatabase(StudioLogValue.Cap(whole.DatabaseId) ?? string.Empty, whole.StoreKey));
        }

        FisherSchemaHostFacts host = HostFacts(store);

        try
        {
            SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);
            FisherSchemaCatalog.Examined read = await FisherSchemaCatalog.ExamineAsync(runner, database, FisherSchemaCatalog.Declared(store), cancellationToken).ConfigureAwait(false);

            return new Examination(null, store, file, database, host, NotCreated: false, read, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (StudioSourceTimeoutException)
        {
            return new Examination(
                null, store, file, database, host, NotCreated: false, null,
                FisherWords.SchemaCheckStopped(SqliteReadConnection.Seconds(settings.QueryTimeout)));
        }
        catch (Exception exception)
        {
            Debug(exception, "schema check", database.Identity);

            return new Examination(null, store, file, database, host, NotCreated: false, null, FisherWords.SchemaCheckFailed(SqliteHostFailure.Words(exception)));
        }
    }

    private static Examination Refused(string reason) => new(reason, null, null, null, null, NotCreated: false, null, null);

    /// <summary>The store and the file a scope names, listed without registering or creating anything; both <see langword="null" /> when either cannot be found.</summary>
    private async Task<(IDocumentStore? Store, FisherFile? File)> FindFileAsync(string storeKey, string databaseId, CancellationToken cancellationToken)
    {
        if (registry.Find(storeKey) is not { } registration || !registry.TryResolve(registration, services, out IDocumentStore? store).IsAvailable || store is null)
        {
            return (null, null);
        }

        try
        {
            FisherTenancyListing listing = await reader.ListAsync(registration.Key, store, cancellationToken).ConfigureAwait(false);

            FisherFile? file = databaseId.Length == 0
                ? (listing.Files.Count > 0 ? listing.Files[0] : null)
                : listing.Files.FirstOrDefault(x => string.Equals(x.Identity, databaseId, StringComparison.OrdinalIgnoreCase));

            return (store, file);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "schema listing", storeKey);

            return (null, null);
        }
    }

    private static FisherSchemaHostFacts HostFacts(IDocumentStore store)
    {
        string version = typeof(DocumentStore).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(DocumentStore).Assembly.GetName().Version?.ToString()
            ?? string.Empty;
        int plus = version.IndexOf('+', StringComparison.Ordinal);

        return new FisherSchemaHostFacts(
            plus >= 0 ? version[..plus] : version,
            store.Options.StoreName,
            store.Options.DatabaseSchemaName,
            store.Options.AutoCreateSchemaObjects.ToString());
    }

    private void Debug(Exception exception, string what, string subject)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(exception, "Data Studio could not complete the {What} of {Subject}", what, StudioLogValue.Cap(subject));
        }
    }
}
