using System.Reflection;

using Fisher;

using Microsoft.Extensions.Logging;

using Weasel.Core;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services.Schema;

/// <summary>
/// <see cref="IFisherSchemaService" />: this file against this host's Fisher options, checked and previewed on the SQLite module's guarded read connection (D52, D54). It changes no file.
/// </summary>
/// <remarks>
/// <para>
/// <b>Everything is per database file.</b> The store-level overloads of Fisher's migration, assertion and apply reach every database a store knows and register tenants of a dynamic one, so
/// none is called (<c>FisherStorageEnsuringCallTests</c>); the check is Weasel's own comparison over the studio's connection.
/// </para>
/// <para>
/// <b>The preview is rendered with <c>AutoCreate.CreateOrUpdate</c>, never <c>All</c>, and nothing here says it is additive:</b> the migration for SQLite rebuilds tables and can drop what the
/// options do not declare (<see cref="FisherWords.SchemaMigrationCaution" />).
/// </para>
/// </remarks>
internal sealed class FisherSchemaService : IFisherSchemaService
{
    private readonly IDatabaseSettings settings;
    private readonly StudioSourceResolver resolver;
    private readonly FisherStoreRegistry registry;
    private readonly FisherTenancyReader reader;
    private readonly IServiceProvider services;
    private readonly ILogger<FisherSchemaService> logger;
    private readonly TimeProvider timeProvider;

    public FisherSchemaService(
        IDatabaseSettings settings,
        StudioSourceResolver resolver,
        FisherStoreRegistry registry,
        FisherTenancyReader reader,
        IServiceProvider services,
        ILogger<FisherSchemaService> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        this.settings = settings;
        this.resolver = resolver;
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
            return new FisherSchemaCheck(null, FisherSchemaStatus.NotCreated, new FisherSchemaFileFacts(file.FileName, null, null), found.Host, 0, [], FisherWords.SchemaNotCreated(file.FileName));
        }

        FisherSchemaFileFacts facts = new(file.FileName, SqlitePageSource.FileSize(found.Database!.ResolvedFilePath, found.Database.IsInMemory, string.Empty), found.Read?.Facts);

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

            return FisherSchemaPreview.None with { Notice = FisherWords.SchemaCheckFailed(StudioHostFailure.Words(exception, FisherText.Instance)) };
        }
    }

    /// <summary>What a check or a preview read: where the file is, what the host declares, and what the guarded connection said.</summary>
    private sealed record Examination(
        string? Refusal,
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
                ? new Examination(null, file, file.Database, HostFacts(whole.StoreKey, store), NotCreated: true, null, null)
                : Refused(StudioHostFailure.Words(exception, FisherText.Instance));
        }
        catch (StudioStoreUnavailableException exception)
        {
            return Refused(exception.Message);
        }

        if (store is null || file is null)
        {
            return Refused(FisherWords.NoDatabase(StudioLogValue.Cap(whole.DatabaseId) ?? string.Empty, whole.StoreKey));
        }

        FisherSchemaHostFacts host = HostFacts(whole.StoreKey, store);

        try
        {
            SqliteStatementRunner runner = new(settings.QueryTimeout, timeProvider);
            FisherSchemaCatalog.Examined read = await FisherSchemaCatalog.ExamineAsync(runner, database, FisherSchemaCatalog.Declared(store), cancellationToken).ConfigureAwait(false);

            return new Examination(null, file, database, host, NotCreated: false, read, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (StudioSourceTimeoutException)
        {
            return new Examination(
                null, file, database, host, NotCreated: false, null,
                FisherWords.SchemaCheckStopped(SqliteReadConnection.Seconds(settings.QueryTimeout)));
        }
        catch (Exception exception)
        {
            Debug(exception, "schema check", database.Identity);

            return new Examination(null, file, database, host, NotCreated: false, null, FisherWords.SchemaCheckFailed(StudioHostFailure.Words(exception, FisherText.Instance)));
        }
    }

    private static Examination Refused(string reason) => new(reason, null, null, null, NotCreated: false, null, null);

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

    private FisherSchemaHostFacts HostFacts(string storeKey, IDocumentStore store)
    {
        string version = typeof(DocumentStore).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(DocumentStore).Assembly.GetName().Version?.ToString()
            ?? string.Empty;
        int plus = version.IndexOf('+', StringComparison.Ordinal);

        return new FisherSchemaHostFacts(
            plus >= 0 ? version[..plus] : version,
            registry.Find(storeKey)?.DisplayName ?? storeKey,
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
