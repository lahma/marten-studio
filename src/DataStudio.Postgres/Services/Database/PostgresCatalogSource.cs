using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Npgsql;

namespace DataStudio.Postgres.Services.Database;

/// <summary>
/// Reads the database browser's catalog from <c>pg_catalog</c>, inside the read-only session (<see cref="IDatabaseCatalogSource" />): the Postgres half of what
/// <c>DatabaseCatalog</c> asks for, and the one place the browser's catalog statements are run.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every read is a read-only transaction</b> through <see cref="ReadOnlySqlSession.InTransactionAsync{T}" />:
/// <c>SET TRANSACTION READ ONLY</c>, <c>statement_timeout</c> from the studio's <c>QueryTimeout</c>, a three-second <c>lock_timeout</c> - so a catalog read
/// queued behind somebody's migration gives up rather than joining the queue - and <c>SET LOCAL ROLE</c> to the studio's <c>SqlConsoleRole</c> when
/// one is set, which is what makes <c>has_*_privilege</c> answer for that role.
/// </para>
/// <para>
/// <b>Every transaction pins the <c>search_path</c> to <c>pg_catalog</c> first</b> (<see cref="DatabaseCatalogQueries.PinSearchPathSql" />), so every
/// deparsed name is printed with its schema and a withheld schema's name can be masked wherever it appears.
/// </para>
/// <para>
/// <b>Nothing here migrates.</b> The connection comes from <see cref="IStudioDatabase.CreateConnection" /> for a read, and nothing touches
/// <c>AllObjects()</c>, <c>AllSchemaNames()</c> or any Weasel migration (AGENTS.md hard rule 14); <c>DatabaseNoDdlLiveTests</c> holds every service
/// method to that, live. What it returns is decoded by <see cref="CatalogDecoders">the reader</see>: the kit never sees a catalog character.
/// </para>
/// </remarks>
internal sealed class PostgresCatalogSource : IDatabaseCatalogSource
{
    private readonly IStudioSettings settings;

    /// <summary>Creates the source over the module's settings (the query timeout and the reading role).</summary>
    /// <param name="settings">The module's settings.</param>
    public PostgresCatalogSource(IStudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CatalogSchema>> ReadSchemasAsync(IStudioDatabase database, CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                DatabaseCatalogQueries.ReadSchemasAsync(connection, transaction, timeout, token),
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogSnapshot> ReadAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        CatalogParts parts,
        string nameFilter,
        int cap,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            async (connection, transaction, timeout, token) =>
            {
                CatalogList<CatalogRelation> relations = CatalogList<CatalogRelation>.Empty;
                CatalogList<CatalogRoutine> routines = CatalogList<CatalogRoutine>.Empty;
                CatalogList<CatalogTrigger> triggers = CatalogList<CatalogTrigger>.Empty;
                CatalogList<CatalogSequence> sequences = CatalogList<CatalogSequence>.Empty;
                CatalogList<CatalogType> types = CatalogList<CatalogType>.Empty;
                CatalogList<CatalogForeignKey> foreignKeys = CatalogList<CatalogForeignKey>.Empty;
                CatalogList<CatalogViewDependency> dependencies = CatalogList<CatalogViewDependency>.Empty;
                CatalogList<CatalogViewReference> references = CatalogList<CatalogViewReference>.Empty;

                if (parts.HasFlag(CatalogParts.Relations))
                {
                    relations = await DatabaseCatalogQueries.ReadRelationsAsync(
                        connection, transaction, schemas, nameFilter, null, cap, timeout, token).ConfigureAwait(false);
                }

                if (parts.HasFlag(CatalogParts.Routines))
                {
                    routines = await DatabaseCatalogQueries.ReadRoutinesAsync(
                        connection, transaction, schemas, nameFilter, null, cap, timeout, token).ConfigureAwait(false);
                }

                if (parts.HasFlag(CatalogParts.Triggers))
                {
                    triggers = await DatabaseCatalogQueries.ReadTriggersAsync(
                        connection, transaction, schemas, nameFilter, null, null, cap, timeout, token).ConfigureAwait(false);
                }

                if (parts.HasFlag(CatalogParts.Sequences))
                {
                    sequences = await DatabaseCatalogQueries.ReadSequencesAsync(
                        connection, transaction, schemas, nameFilter, null, cap, timeout, token).ConfigureAwait(false);
                }

                if (parts.HasFlag(CatalogParts.Types))
                {
                    types = await DatabaseCatalogQueries.ReadTypesAsync(
                        connection, transaction, schemas, nameFilter, null, cap, timeout, token).ConfigureAwait(false);
                }

                // Keys and view dependencies are not name-filtered: they are what a list's rows are annotated with, whatever the list was filtered by.
                if (parts.HasFlag(CatalogParts.ForeignKeys))
                {
                    foreignKeys = await DatabaseCatalogQueries.ReadForeignKeysAsync(
                        connection, transaction, schemas, null, null, cap, timeout, token).ConfigureAwait(false);
                }

                if (parts.HasFlag(CatalogParts.ViewDependencies))
                {
                    dependencies = await DatabaseCatalogQueries.ReadViewDependenciesAsync(
                        connection, transaction, schemas, null, cap, timeout, token).ConfigureAwait(false);
                    references = await DatabaseCatalogQueries.ReadViewReferencesAsync(
                        connection, transaction, schemas, null, cap, timeout, token).ConfigureAwait(false);
                }

                return new CatalogSnapshot(relations, routines, triggers, sequences, types, foreignKeys, dependencies)
                {
                    ViewReferences = references,
                };
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CatalogObjectCount>> ReadCountsAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        IReadOnlyList<string> hiddenTables,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                DatabaseCatalogQueries.ReadObjectCountsAsync(connection, transaction, schemas, hiddenTables, timeout, token),
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogRelationDetail?> ReadRelationAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                DatabaseCatalogQueries.ReadRelationDetailAsync(connection, transaction, schema, name, timeout, token),
            cancellationToken);

    /// <inheritdoc />
    public async Task<CatalogSequence?> ReadSequenceAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken)
    {
        CatalogList<CatalogSequence> found = await RunAsync(
                database,
                (connection, transaction, timeout, token) =>
                    DatabaseCatalogQueries.ReadSequencesAsync(connection, transaction, [schema], null, name, 1, timeout, token),
                cancellationToken)
            .ConfigureAwait(false);

        return found.Items.Count == 0 ? null : found.Items[0];
    }

    /// <inheritdoc />
    public Task<CatalogSequenceValue?> ReadSequenceValueAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                DatabaseCatalogQueries.ReadSequenceValueAsync(connection, transaction, schema, name, timeout, token),
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadViewDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                DatabaseCatalogQueries.ReadViewDefinitionAsync(connection, transaction, schema, name, timeout, token),
            cancellationToken);

    /// <inheritdoc />
    public Task<PhysicalForeignKeyRead> ReadForeignKeysAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        int cap,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                RelationshipQueries.ReadForeignKeysTouchingAsync(connection, transaction, schemas, cap, timeout, token),
            cancellationToken,
            pinSearchPath: false);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadRoutineDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string name,
        string identityArguments,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                DatabaseCatalogQueries.ReadRoutineDefinitionAsync(
                    connection, transaction, schema, name, identityArguments, timeout, token),
            cancellationToken);

    /// <inheritdoc />
    public Task<CatalogDefinition?> ReadTriggerDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string table,
        string name,
        CancellationToken cancellationToken) =>
        RunAsync(
            database,
            (connection, transaction, timeout, token) =>
                DatabaseCatalogQueries.ReadTriggerDefinitionAsync(connection, transaction, schema, table, name, timeout, token),
            cancellationToken);

    private async Task<T> RunAsync<T>(
        IStudioDatabase database,
        Func<NpgsqlConnection, NpgsqlTransaction, int, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken,
        bool pinSearchPath = true)
    {
        ArgumentNullException.ThrowIfNull(database);

        var session = new ReadOnlySqlSession(new ReadOnlySqlOptions
        {
            StatementTimeout = settings.QueryTimeout,
            Role = settings.SqlConsoleRole,
        });

        // A little past the server-side statement_timeout, which is what should fire: it produces 57014
        // with a message, where a client-side timeout only breaks the connection.
        int commandTimeout = (int) Math.Ceiling(settings.QueryTimeout.TotalSeconds) + 5;

        await using NpgsqlConnection connection = database.CreateNpgsqlConnection(StudioConnectionUsage.Read);
        await PostgresFailure.OpenAsync(connection, cancellationToken).ConfigureAwait(false);

        return await session
            .InTransactionAsync(
                connection,
                async (transaction, token) =>
                {
                    // First, always: every deparsed name after this is printed with its schema. The foreign-key read deparses nothing, and never
                    // pinned it.
                    if (pinSearchPath)
                    {
                        await DatabaseCatalogQueries.PinSearchPathAsync(connection, transaction, commandTimeout, token)
                            .ConfigureAwait(false);
                    }

                    return await read(connection, transaction, commandTimeout, token).ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }
}
