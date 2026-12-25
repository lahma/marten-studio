using System.Reflection;

using JasperFx;

using Marten;
using Marten.Schema;
using Marten.Storage;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Schema;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Database;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Weasel.Core;
using Weasel.Core.Migrations;
using Weasel.Postgresql.Tables;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Marten.Services.Schema;

/// <summary>
/// Everything the Schema screen reads. It changes no schema.
/// </summary>
/// <remarks>
/// <para>
/// Four things about this service are deliberate and worth not undoing.
/// </para>
/// <para>
/// <b>Everything is per database, not per store.</b> <c>IMartenStorage</c> offers
/// <c>CreateMigrationAsync()</c> and <c>ToDatabaseScript()</c>, which in a <c>DynamicMultiple</c> store
/// reach <em>every</em> database the store knows about. The same members exist on
/// <c>IMartenDatabase</c> (through <c>Weasel.Core.Migrations.IDatabase</c>) and answer only for the
/// database the visitor resolved, which is the one they were authorized for. So this service never
/// touches <c>store.Storage</c> for anything that reads schema.
/// </para>
/// <para>
/// <b>The preview is rendered with <c>AutoCreate.CreateOrUpdate</c>, never <c>AutoCreate.All</c>.</b> <c>All</c> drops
/// and recreates every object it manages, which on a populated database means losing the data in it, and it
/// is also the only mode under which Weasel will write a migration it has judged <c>Invalid</c>. A migration
/// Weasel calls invalid is reported, not quietly forced.
/// </para>
/// <para>
/// <b><c>CreateOrUpdate</c> is not "additive", and nothing here may imply that it is.</b> Weasel's
/// <c>TableDelta.WriteUpdate</c> writes <c>drop index</c> for every physical index the configuration does
/// not declare, <c>drop column</c> for every extra column, <c>alter column … type</c> for a changed one,
/// a <c>drop constraint … CASCADE</c> pair for a changed primary key, and a temp-table copy for a changed
/// partition scheme - all of it reported as <c>Update</c>, and <c>Update</c> is what <c>CreateOrUpdate</c>
/// allows. <see cref="MigrationRisk" /> finds those statements in the preview so the page can show them.
/// </para>
/// <para>
/// <b>No read path calls <c>AllSchemaNames()</c>, <c>AllObjects()</c>, <c>ToDatabaseScript()</c> or
/// <c>CreateMigrationAsync()</c>.</b> Below Marten 9.50.3 the first two run Weasel migrations through Marten's
/// lazy <c>Sequences</c> feature - an <c>AllSchemaNames()</c> call on an empty schema creates <c>mt_hilo</c>
/// and <c>mt_get_next_hi</c>, proven live at the floor - and the last two are simply slow and connection-hungry.
/// From 9.50.3 (#5665) the enumeration is offline, and the rule stays, because the floor is not.
/// Everything a tab needs on navigation comes from <see cref="SchemaDeclarationReader" />, which reads
/// <c>StoreOptions</c> and nothing else; <see cref="CheckAsync" />, <see cref="PreviewAsync" /> and
/// <see cref="DdlAsync" /> are behind buttons and say what they may create.
/// </para>
/// <para>
/// <b>What Marten would run is shown only to a visitor who may see all of it</b> (<see cref="SchemaScriptGate" />).
/// The check, the preview and the script span every tenant and every document type, so they need the store
/// policy for the database as a whole and - while the store hides a document type - the database browser's
/// gate. A host with no policy and no hidden type sees no change.
/// </para>
/// </remarks>
internal sealed partial class SchemaDataService : ISchemaDataService
{
    /// <summary>What a refused drift check is audited as.</summary>
    private const string CheckAction = "Check schema";

    /// <summary>What a refused migration preview is audited as.</summary>
    private const string PreviewAction = "Preview schema migration";

    /// <summary>What a refused database script is audited as.</summary>
    private const string DdlAction = "Generate schema script";

    /// <summary>The mode the preview is rendered under. See the class remarks.</summary>
    private const AutoCreate PreviewMode = AutoCreate.CreateOrUpdate;

    /// <summary><c>lock_not_available</c>: a <c>lock_timeout</c> expired.</summary>
    private const string LockNotAvailable = "55P03";

    private readonly IOptions<MartenOptions> options;
    private readonly IStudioSettings settings;
    private readonly StudioScopeResolver resolver;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioAuthorization authorization;
    private readonly StudioActionLog audit;
    private readonly DatabaseAccess databaseAccess;
    private readonly DatabaseActivityGate activity;
    private readonly DatabaseCatalog catalog;
    private readonly MartenStoreRegistry registry;
    private readonly IServiceProvider provider;
    private readonly ILogger<SchemaDataService> logger;
    private readonly StudioLogThrottle throttle;

    public SchemaDataService(
        IOptions<MartenOptions> options,
        IStudioSettings settings,
        StudioScopeResolver resolver,
        StudioSourceResolver sources,
        StudioCapabilityGuard capabilities,
        StudioAuthorization authorization,
        StudioActionLog audit,
        DatabaseAccess databaseAccess,
        DatabaseCatalog catalog,
        MartenStoreRegistry registry,
        IServiceProvider provider,
        ILogger<SchemaDataService> logger,
        StudioLogThrottle throttle)
    {
        this.options = options;
        this.settings = settings;
        this.resolver = resolver;
        this.capabilities = capabilities;
        this.authorization = authorization;
        this.audit = audit;
        this.databaseAccess = databaseAccess;
        activity = new DatabaseActivityGate(settings, capabilities, authorization, sources, audit);
        this.catalog = catalog;
        this.registry = registry;
        this.provider = provider;
        this.logger = logger;
        this.throttle = throttle;
    }

    private int CommandTimeoutSeconds => (int) Math.Ceiling(options.Value.QueryTimeout.TotalSeconds);

    /// <inheritdoc />
    public async Task<SchemaCheck> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ScriptGrant grant = await RequireScriptAsync(scope, SchemaScript.Check, CheckAction, cancellationToken).ConfigureAwait(false);
        if (!grant.Allowed)
        {
            return SchemaCheck.Refused(grant.Withheld);
        }

        SchemaCheck check = await RunCheckAsync(grant.Resolved, cancellationToken).ConfigureAwait(false);

        if (await LateRefusalAsync(scope, grant, SchemaScript.Check, CheckAction, cancellationToken).ConfigureAwait(false) is { } late)
        {
            return SchemaCheck.Refused(late);
        }

        // Marten's assertion and a failure's message are free text about the database, and can name a schema this
        // visitor is not shown - a foreign key's far end, a function an index calls.
        return (check.AssertionMessage is { } assertion && !string.Equals(assertion, MatchesAssertion, StringComparison.Ordinal))
               || (check.Reason is not null && check.Status == SchemaCheckStatus.Unavailable)
            ? check with
            {
                AssertionMessage = await MaskAsync(scope, grant.Resolved, check.AssertionMessage, cancellationToken).ConfigureAwait(false),
                Reason = check.Status == SchemaCheckStatus.Unavailable
                    ? await MaskAsync(scope, grant.Resolved, check.Reason, cancellationToken).ConfigureAwait(false)
                    : check.Reason,
            }
            : check;
    }

    /// <inheritdoc />
    public async Task<MigrationPreview> PreviewAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ScriptGrant grant = await RequireScriptAsync(scope, SchemaScript.Preview, PreviewAction, cancellationToken).ConfigureAwait(false);
        if (!grant.Allowed)
        {
            return MigrationPreview.Refused(grant.Withheld);
        }

        MigrationPreview preview;
        try
        {
            preview = await RenderPreviewAsync(grant.Resolved.Database, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            preview = MigrationPreview.None with
            {
                Notice = await MaskAsync(scope, grant.Resolved, Failure(exception, grant.Resolved, "preview a schema migration"), cancellationToken).ConfigureAwait(false),
            };
        }

        if (await LateRefusalAsync(scope, grant, SchemaScript.Preview, PreviewAction, cancellationToken).ConfigureAwait(false) is { } late)
        {
            return MigrationPreview.Refused(late);
        }

        // The notes on what the script will lock: read last, once the script is known to be this visitor's to see. Never a refusal.
        return preview.HasSql
            ? preview with { Impact = await ReadImpactAsync(grant.Resolved, preview.Sql, cancellationToken).ConfigureAwait(false) }
            : preview;
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// Classified by the database browser's own rules (<see cref="DatabaseObjectClassifier" />, read through
    /// <see cref="DatabaseAccess.ReadDeclarations(DataStudio.Database.Services.Sources.ResolvedSource)" /> over every registered store). A store that
    /// cannot be read degrades the tab rather than blanking it (<see cref="SchemaClassification" />): what a
    /// readable store declares is listed, and what the unreadable one could own is withheld and counted. Only
    /// a configuration of the scope's own store that cannot be read is a tab that says so and lists nothing.
    /// </para>
    /// <para>
    /// Two things on this tab are counts of tenants: how many partitions a per-tenant partitioned table has,
    /// and how many rows Marten's tenancy tables hold (<see cref="SchemaTableAssembler.TenancyRegistryTables" />).
    /// Both are shown only when the visitor passes the database browser's gate - <c>Capabilities.BrowseDatabase</c>
    /// and, for the database with no tenant, the store policy and the write policy - asked here, in the service,
    /// with <see cref="DatabaseAccess.EvaluatePoliciesAsync" />: the same question the browser's enforcement asks,
    /// whose answer also says which policy refused.
    /// </para>
    /// <para>
    /// The read runs in the read-only session the browser uses, so its size functions give up after three
    /// seconds behind a lock rather than queue for the whole query timeout (<see cref="SchemaTables.Busy" />).
    /// </para>
    /// </remarks>
    public async Task<SchemaTables> TablesAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
        string[] schemas = SchemaNames(resolved);

        ClassificationRead classification = await ClassifyAsync(resolved, cancellationToken).ConfigureAwait(false);
        if (!classification.Succeeded)
        {
            return SchemaTables.Unavailable(classification.Failure);
        }

        DatabasePolicyAnswer answer = await databaseAccess
            .EvaluatePoliciesAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        string? withheld = SchemaTableAssembler.PartitionCountsWithheld(
            capabilities.ReadOnly, answer.CapabilityEnabled, answer.Authorized, answer.Refusal, settings.ReadOnlyOptionName);

        Dictionary<string, string> typeNames = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>?> declaredParameters = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, IDocumentType documentType) in DocumentTypesByTable(resolved.Store.Options))
        {
            typeNames[key] = SchemaTypeName.Of(documentType.DocumentType);

            // F6: what the mapping declares, on a Marten that can declare it (9.47+); null below, which is
            // "unknown", never "none".
            declaredParameters[key] = DeclaredStorageParameters.Of(documentType);
        }

        try
        {
            (IReadOnlyList<TableStatsRow> rows, IReadOnlyList<VectorColumnRow> vectors, long databaseBytes) = await InSessionAsync(
                    resolved,
                    async (connection, transaction, timeout, token) =>
                    {
                        IReadOnlyList<TableStatsRow> read = await SchemaStatsQueries
                            .ReadTablesAsync(connection, transaction, schemas, timeout, token)
                            .ConfigureAwait(false);

                        // pgvector columns, by the catalog alone: a type the vector extension owns and its type
                        // modifier, so no value is read to learn a dimension.
                        IReadOnlyList<VectorColumnRow> vectorColumns = await SchemaStatsQueries
                            .ReadVectorColumnsAsync(connection, transaction, schemas, timeout, token)
                            .ConfigureAwait(false);

                        // Last, because a refusal aborts the transaction: under SqlConsoleRole, a role without
                        // CONNECT on the database may not size it.
                        long bytes = await DatabaseSizeAsync(connection, transaction, timeout, token).ConfigureAwait(false);

                        return (read, vectorColumns, bytes);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            AssembledTables assembled = SchemaTableAssembler.Assemble(
                rows,
                classification.Value,
                resolved.Registration.Key,
                typeNames,
                partitionCountsShown: withheld is null,
                declaredParameters);

            return new SchemaTables(WithVectorColumns(assembled.Tables, vectors), schemas, databaseBytes, null, withheld)
            {
                ClassificationNotice = classification.Value.TablesNotice(assembled.Withheld),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState == LockNotAvailable)
        {
            // An expected state - somebody is migrating - that the tab renders, so Debug at most (LogLevelsTests).
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio's table statistics for database {DatabaseId} gave up on a lock", resolved.Database.Id.Identity);
            }

            return SchemaTables.Locked(LockedSentence("A table"));
        }
        catch (Exception exception)
        {
            string words = Failure(exception, resolved, "read the tables' statistics");
            return SchemaTables.Unavailable(await MaskAsync(scope, resolved, words, cancellationToken).ConfigureAwait(false) ?? words);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <b>What an apply migrates is wider than the document and event tables.</b> Marten's
    /// <c>StorageFeatures.AllActiveFeatures</c> yields <c>StoreOptions.Storage.ExtendedSchemaObjects</c> as a
    /// feature of its own, so an apply migrates those tables - and drops the indexes they do not declare -
    /// exactly as it does a document table. <see cref="SchemaDeclarationReader" /> declares them as managed
    /// tables with their own declared and ignored indexes, so the managed set is the kind map's (every table it
    /// names a document, event, projection, extended or infrastructure table), and a projection's or extended
    /// table's undeclared index is told so in words that fit a table the host built
    /// (<see cref="IndexAdvice.ManagedTableSuggestion" />).
    /// </para>
    /// <para>
    /// A hidden document type's indexes are left out with its table, by the browser's classification over
    /// every registered store; a store that cannot be read withholds the indexes of every table it could own
    /// (<see cref="SchemaClassification" />).
    /// </para>
    /// <para>
    /// <b>The list locks nothing it lists (1.2, D27).</b> It reads each index's key columns, access method, included
    /// columns, predicate presence and validity from the catalogs' columns and calls no deparse function, because
    /// <c>pg_get_indexdef</c> opens the indexed table and so queued behind a migration's lock until the session's
    /// <c>lock_timeout</c>. The statement of one index is <see cref="IndexDefinitionAsync" />. An expression key reads
    /// "(expression)". Nothing here names a schema, so there is nothing to mask.
    /// </para>
    /// </remarks>
    public async Task<SchemaIndexes> IndexesAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            // Read before the connection is opened, and deliberately not forgiving: a declaration set that
            // could not be built would make every index on the page look undeclared, which reads as "the
            // apply will drop this". A reason on screen is the only honest answer.
            SchemaDeclarationRead own = ReadDeclarations(resolved.Store, resolved.Registration.Key);

            if (!own.Succeeded)
            {
                return SchemaIndexes.Unavailable(own.Failure ?? "The store's configuration could not be read.");
            }

            ClassificationRead classification = await ClassifyAsync(resolved, cancellationToken).ConfigureAwait(false);
            if (!classification.Succeeded)
            {
                return SchemaIndexes.Unavailable(classification.Failure);
            }

            SchemaDeclarations declarations = own.Declarations;
            string[] schemas = [.. declarations.Schemas];

            ManagedTableSet managed = ManagedTables(declarations);

            IReadOnlyList<IndexStatsRow> actual = await InSessionAsync(
                    resolved,
                    (connection, transaction, timeout, token) =>
                        SchemaStatsQueries.ReadIndexesAsync(connection, transaction, schemas, timeout, token),
                    cancellationToken)
                .ConfigureAwait(false);

            IDatabaseObjectClassifier classifier = classification.Value.Classifier;
            HashSet<string> excluded = new(classifier.HiddenTables, StringComparer.OrdinalIgnoreCase);
            HashSet<string> withheldTables = new(StringComparer.OrdinalIgnoreCase);
            List<IndexStatsRow> shown = new(actual.Count);

            foreach (IndexStatsRow row in actual)
            {
                if (TableIsShown(classification.Value, row.Schema, row.Table, excluded, withheldTables))
                {
                    shown.Add(row);
                }
            }

            excluded.UnionWith(withheldTables);

            SchemaIndexes joined = IndexAdvice.Join(
                shown,
                managed.Indexes,
                DeclaredCollections(resolved),
                managed.Tables,
                managed.IgnoredIndexes,
                managed.RelationalTables,
                excluded);

            return joined with { ClassificationNotice = classification.Value.IndexesNotice(withheldTables.Count) };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState == LockNotAvailable)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio's index statistics for database {DatabaseId} gave up on a lock", resolved.Database.Id.Identity);
            }

            return SchemaIndexes.Locked(LockedSentence("An index"));
        }
        catch (Exception exception)
        {
            string words = Failure(exception, resolved, "read the indexes' statistics");
            return SchemaIndexes.Unavailable(await MaskAsync(scope, resolved, words, cancellationToken).ConfigureAwait(false) ?? words);
        }
    }

    /// <summary>
    /// Whether the visitor is shown the indexes of a table: it is neither a hidden document type's, nor - while the
    /// classification is degraded - one the classification cannot place or withholds. Shared by the list and the
    /// by-name definition read, so the second can never show what the first leaves out.
    /// </summary>
    /// <param name="classification">The store classification.</param>
    /// <param name="schema">The table's schema.</param>
    /// <param name="table">The table.</param>
    /// <param name="excluded">The hidden tables, which this adds a table the degraded classification cannot place to.</param>
    /// <param name="withheldTables">The tables a degraded classification withholds, which this adds to.</param>
    private static bool TableIsShown(
        SchemaClassification classification,
        string schema,
        string table,
        HashSet<string> excluded,
        HashSet<string> withheldTables)
    {
        string key = SchemaKey.For(schema, table);

        if (excluded.Contains(key) || withheldTables.Contains(key))
        {
            return false;
        }

        if (!classification.IsDegraded)
        {
            return true;
        }

        if (classification.Classifier.ClassifyRelation(schema, table) is not { } ownership)
        {
            excluded.Add(key);
            return false;
        }

        if (classification.WithholdsRelation(table, ownership))
        {
            withheldTables.Add(key);
            return false;
        }

        return true;
    }

    /// <summary>What the definition read says when it gave up behind the indexed table's lock.</summary>
    internal const string DefinitionLockedSentence =
        "The table this index is on is locked right now - somebody is changing it: a migration, or Marten adding a " +
        "tenant's partition - and the read gave up after three seconds rather than queue behind the lock and hold up " +
        "everything queued after it. Postgres opens the table while it prints an index's statement. Try again in a moment.";

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <b>The same visitors, the same indexes, the same masking as the list - and one table's lock.</b> The store
    /// policy is asked by the same <c>resolver.ResolveAsync</c>; the table must be one <see cref="TableIsShown" />
    /// lets the list show, and the answer for anything else (a hidden type, a schema the store does not own, an index
    /// that is gone) is the one sentence of <see cref="SchemaIndexDefinition.NotFound" />. The index is found by its
    /// names inside the store's schemas (<see cref="SchemaStatsQueries.IndexDefinitionSql" />), so a caller cannot
    /// name an oid. The statement is read with the <c>search_path</c> pinned to <c>pg_catalog</c> and masked through the
    /// browser's gate, so an expression index that calls a function in a withheld schema names <c>‹withheld›</c>, as
    /// the browser's object detail does.
    /// </para>
    /// <para>
    /// It deparses, so it opens the indexed table with <c>AccessShareLock</c> for the moment it runs and gives up at the
    /// session's <c>lock_timeout</c> behind a migration's <c>ACCESS EXCLUSIVE</c> lock: that is the price of one
    /// statement, paid only when a person asks for it, and the list never pays it. Reading the statement is a
    /// structure read like the list, ungated by a capability, and is not audited, as the list is not.
    /// </para>
    /// </remarks>
    public async Task<SchemaIndexDefinition> IndexDefinitionAsync(
        StudioScope scope,
        string schema,
        string table,
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        schema ??= string.Empty;
        table ??= string.Empty;
        name ??= string.Empty;

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            SchemaDeclarationRead own = ReadDeclarations(resolved.Store, resolved.Registration.Key);

            if (!own.Succeeded)
            {
                return SchemaIndexDefinition.Unavailable(own.Failure ?? "The store's configuration could not be read.");
            }

            ClassificationRead classification = await ClassifyAsync(resolved, cancellationToken).ConfigureAwait(false);
            if (!classification.Succeeded)
            {
                return SchemaIndexDefinition.Unavailable(classification.Failure);
            }

            string[] schemas = [.. own.Declarations.Schemas];

            if (schema.Length == 0 || table.Length == 0 || name.Length == 0
                || !schemas.Contains(schema, StringComparer.Ordinal)
                || !TableIsShown(
                    classification.Value,
                    schema,
                    table,
                    new HashSet<string>(classification.Value.Classifier.HiddenTables, StringComparer.OrdinalIgnoreCase),
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
            {
                return SchemaIndexDefinition.NotFound(schema, name);
            }

            IReadOnlySet<string> withheldSchemas = await WithheldSchemasAsync(scope, resolved, classification.Value, schemas, cancellationToken)
                .ConfigureAwait(false);

            string? statement = await InSessionAsync(
                    resolved,
                    (connection, transaction, timeout, token) =>
                        SchemaStatsQueries.ReadIndexDefinitionAsync(connection, transaction, schemas, schema, table, name, timeout, token),
                    cancellationToken)
                .ConfigureAwait(false);

            return statement is null
                ? SchemaIndexDefinition.NotFound(schema, name)
                : SchemaIndexDefinition.Read(WithheldNames.Redact(statement, withheldSchemas) ?? string.Empty);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState == LockNotAvailable)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio's index definition read for database {DatabaseId} gave up on a lock", resolved.Database.Id.Identity);
            }

            return SchemaIndexDefinition.Locked(DefinitionLockedSentence);
        }
        catch (Exception exception)
        {
            string words = Failure(exception, resolved, "read an index's definition");
            return SchemaIndexDefinition.Unavailable(await MaskAsync(scope, resolved, words, cancellationToken).ConfigureAwait(false) ?? words);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// Names and kinds only. A body is read one routine at a time, when a person opens its row, through
    /// <see cref="IDatabaseObjectService.GetDefinitionAsync" /> - the database browser's definition read,
    /// which is where the gate is enforced and audited (AGENTS.md hard rule 5). This tab used to read
    /// <c>pg_get_functiondef</c> for every function in the store's schemas on arrival, the host's own in
    /// <c>public</c> included, with no capability at all.
    /// </para>
    /// <para>
    /// <see cref="FunctionInfo.DefinitionAvailable" /> is the same gate's answer asked in advance -
    /// <see cref="DatabaseGate.DefinitionAccess" /> over the browser's classification - so the tab never
    /// offers a body the service would refuse: Marten's own in the store's own schemas to everybody, the
    /// rest only past <c>Capabilities.ViewDefinitions</c> (for a schema <c>BrowsableSchemas</c> names exactly) or
    /// <c>Capabilities.BrowseDatabase</c>, the write policy and <c>BrowsableSchemas</c>, and
    /// an aggregate's never. A gate that cannot be read withholds every body, with the reason.
    /// </para>
    /// <para>
    /// <b>Masked like the browser's lists.</b> The identity arguments are read with the <c>search_path</c>
    /// pinned to <c>pg_catalog</c> and masked through the gate, so an argument of a type in a withheld schema
    /// reads <c>‹withheld›.grade</c>; the definition read matches a masked signature back to its one overload.
    /// A per-type routine of a hidden document type, which a database an earlier Marten wrote keeps, is absent
    /// like the type's table (<see cref="SchemaClassification.HidesRoutine" />).
    /// </para>
    /// <para>
    /// <b>While a registered store cannot be read</b>, the browser reads nothing at all - it fails closed - so
    /// the tab reads Marten's own bodies in the store's own schemas itself, with the list
    /// (<see cref="SchemaStatsQueries.FunctionBodiesSql" />), and withholds every routine that store could own
    /// (<see cref="SchemaClassification" />). Marten's own routines were always on this tab, and an ancillary
    /// store with a bad connection string in another database is no reason to take them away.
    /// </para>
    /// </remarks>
    public async Task<SchemaFunctions> FunctionsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            SchemaDeclarations declarations = SchemaDeclarationReader.Read(
                resolved.Store.Options,
                options.Value.IsDocumentTypeVisible);

            string[] schemas = [.. declarations.Schemas];
            HashSet<string> storeSchemas = new(schemas, StringComparer.Ordinal);

            ClassificationRead classification = await ClassifyAsync(resolved, cancellationToken).ConfigureAwait(false);

            DatabaseGate? gate = null;
            string? gateFailure = classification.Failure;

            if (classification.Value is { IsDegraded: false })
            {
                (gate, gateFailure) = await DefinitionGateAsync(scope, resolved, cancellationToken).ConfigureAwait(false);
            }

            SchemaClassification? degraded = classification.Value is { IsDegraded: true } value ? value : null;
            IDatabaseObjectClassifier? classifier = gate?.Classifier ?? classification.Value?.Classifier;

            IReadOnlySet<string> withheldSchemas = gate?.WithheldSchemas
                ?? await EverySchemaButTheStoresAsync(resolved, schemas, cancellationToken).ConfigureAwait(false);

            (IReadOnlyList<FunctionStatsRow> rows, IReadOnlyList<FunctionBodyRow> bodies) = await InSessionAsync(
                    resolved,
                    async (connection, transaction, timeout, token) =>
                    {
                        IReadOnlyList<FunctionStatsRow> read = await SchemaStatsQueries
                            .ReadFunctionsAsync(connection, transaction, schemas, timeout, token)
                            .ConfigureAwait(false);

                        if (degraded is null)
                        {
                            return (read, (IReadOnlyList<FunctionBodyRow>) []);
                        }

                        // Only names already classified as Marten's, in the store's own schemas, ever reach the
                        // body read.
                        string[] martens =
                        [
                            .. read
                                .Where(x => x.Kind != "a"
                                    && !degraded.HidesRoutine(x.Schema, x.Name)
                                    && degraded.Classifier.ClassifyRoutine(x.Schema, x.Name)?.IsStore == true)
                                .Select(static x => x.Name)
                                .Distinct(StringComparer.Ordinal),
                        ];

                        IReadOnlyList<FunctionBodyRow> texts = await SchemaStatsQueries
                            .ReadFunctionBodiesAsync(connection, transaction, schemas, martens, timeout, token)
                            .ConfigureAwait(false);

                        return (read, texts);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            Dictionary<string, string?> bodyByKey = new(StringComparer.Ordinal);
            foreach (FunctionBodyRow body in bodies)
            {
                bodyByKey[body.Schema + "." + body.Name + "(" + body.IdentityArguments + ")"] = body.Definition;
            }

            List<FunctionInfo> functions = new(rows.Count);
            int withheldRoutines = 0;

            foreach (FunctionStatsRow row in rows)
            {
                if (classifier is not null
                    ? SchemaClassification.IsHiddenTypesRoutine(classifier, row.Schema, row.Name)
                    : IsPerTypeRoutine(row.Name) && options.Value.IsDocumentTypeVisible is not null)
                {
                    // A hidden type's per-type routine: absent, like its table. With no classification at all,
                    // every per-type routine is, while the host hides anything.
                    continue;
                }

                bool declaredHere = declarations.Functions.Contains(SchemaKey.For(row.Schema, row.Name));
                DatabaseObjectKind kind = CatalogDecoders.RoutineKind(row.Kind);

                DatabaseObjectOwnership ownership = classifier?.ClassifyRoutine(row.Schema, row.Name)
                    ?? (declaredHere || DatabaseObjectClassifier.IsMartenName(row.Name)
                        ? new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure)
                        : new DatabaseObjectOwnership(
                            DatabaseObjectOwner.Other,
                            RecognisedAs: DatabaseObjectClassifier.RecognisedAs(row.Schema, row.Name)));

                if (degraded is not null && degraded.WithholdsRoutine(ownership))
                {
                    withheldRoutines++;
                    continue;
                }

                string arguments = WithheldNames.Redact(row.IdentityArguments, withheldSchemas) ?? string.Empty;
                string? definition = null;

                DatabaseRowAccess access;
                if (kind == DatabaseObjectKind.Aggregate)
                {
                    access = DatabaseRowAccess.Refused(DatabaseRefusal.NotApplicable, settings.Text.AggregateHasNoBody);
                }
                else if (gate is not null)
                {
                    access = gate.DefinitionAccess(row.Schema, ownership);
                }
                else if (degraded is not null && ownership.IsStore && storeSchemas.Contains(row.Schema))
                {
                    definition = bodyByKey.TryGetValue(row.Schema + "." + row.Name + "(" + row.IdentityArguments + ")", out string? text)
                        ? WithheldNames.Redact(text, withheldSchemas)
                        : null;

                    access = definition is null
                        ? DatabaseRowAccess.Refused(DatabaseRefusal.NotFound, "Its body could not be read: it was dropped or replaced while the list was read.")
                        : DatabaseRowAccess.Granted;
                }
                else
                {
                    access = DatabaseRowAccess.Refused(
                        DatabaseRefusal.Unavailable,
                        gateFailure ?? degraded?.Who() ?? "The database browser's gate could not be read.");
                }

                functions.Add(new FunctionInfo(
                    row.Schema,
                    row.Name,
                    arguments,
                    kind,
                    declaredHere,
                    ownership,
                    access.Allowed,
                    access.Allowed ? null : access.Reason,
                    definition));
            }

            return new SchemaFunctions(functions, null)
            {
                ClassificationNotice = degraded?.FunctionsNotice(withheldRoutines),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string words = Failure(exception, resolved, "read the functions");
            return SchemaFunctions.Unavailable(await MaskAsync(scope, resolved, words, cancellationToken).ConfigureAwait(false) ?? words);
        }
    }

    /// <inheritdoc />
    public async Task<DdlScript> DdlAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ScriptGrant grant = await RequireScriptAsync(scope, SchemaScript.Ddl, DdlAction, cancellationToken).ConfigureAwait(false);
        if (!grant.Allowed)
        {
            return DdlScript.Refused(grant.Withheld);
        }

        DdlScript script;
        try
        {
            // Synchronous, and it builds every feature schema in the store, so it goes onto the thread
            // pool rather than onto the circuit's renderer. It also walks AllObjects(), which is why the
            // DDL tab is behind a button and says what pressing it may create (see the class remarks).
            IMartenDatabase database = grant.Resolved.Database;
            string text = await Task.Run(database.ToDatabaseScript, cancellationToken).ConfigureAwait(false);
            script = new DdlScript(text, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string words = Failure(exception, grant.Resolved, "produce the database's script");
            script = DdlScript.Unavailable(await MaskAsync(scope, grant.Resolved, words, cancellationToken).ConfigureAwait(false) ?? words);
        }

        return await LateRefusalAsync(scope, grant, SchemaScript.Ddl, DdlAction, cancellationToken).ConfigureAwait(false) is { } late
            ? DdlScript.Refused(late)
            : script;
    }

    /// <inheritdoc />
    public async Task<string> DatabaseIdentityAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
        return resolved.Database.Id.Identity;
    }

    /// <summary>
    /// What a tab says of a failure nobody expected: Postgres' own words, which the caller masks, and of anything else its type and event 9239, which has the exception either way.
    /// </summary>
    private string Failure(Exception exception, ResolvedScope resolved, string action) => Failure(exception, resolved.Registration.Key, resolved.Database.Id.Identity, action);

    private string Failure(Exception exception, string storeKey, string? databaseId, string action) =>
        StudioHostFailure.AsLine(PostgresFailure.LoggedWords(exception, MartenText.Instance, logger, throttle, action, storeKey, databaseId));

    /// <summary>One store's declarations, or why they could not be read (<see cref="SchemaDeclarationReader.ReadForClassification" />).</summary>
    private SchemaDeclarationRead ReadDeclarations(IDocumentStore store, string storeKey) =>
        SchemaDeclarationReader.ReadForClassification(
            store.Options,
            options.Value.IsDocumentTypeVisible,
            exception => Failure(exception, storeKey, databaseId: null, SchemaDeclarationReader.ReadAction));

    private async Task<SchemaCheck> RunCheckAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        IMartenDatabase database = resolved.Database;
        string[] schemas = SchemaNames(resolved);

        string? assertion;
        try
        {
            await database.AssertDatabaseMatchesConfigurationAsync(cancellationToken).ConfigureAwait(false);
            assertion = MatchesAssertion;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DatabaseValidationException difference)
        {
            // Marten's own assertion message names every object it disagrees about and is the single most
            // useful sentence on this tab. It arrives as an exception, and an exception on a tab is a
            // blank tab - so it is rendered as a value (plan section 4.8).
            assertion = difference.Message;
        }
        catch (Exception exception)
        {
            assertion = Failure(exception, resolved, "assert that the database matches the configuration");
        }

        try
        {
            SchemaMigration migration = await database.CreateMigrationAsync(cancellationToken).ConfigureAwait(false);
            List<SchemaObjectDifference> differences = Describe(migration);

            return differences.Count == 0
                ? SchemaCheck.Matches(schemas, assertion)
                : SchemaCheck.Differences(differences, schemas, assertion);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return SchemaCheck.Unavailable(Failure(exception, resolved, "create a schema migration"));
        }
    }

    /// <summary>
    /// The gate in front of everything Marten would run against the database: the store policy for the database
    /// as a whole, then - while the store hides a document type - the database browser's gate. Every refusal is
    /// audited under <paramref name="action" />; the grant carries the scope resolved with no tenant.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scope is resolved with no tenant: the script is the database's, whichever tenant the visitor happens to
    /// have selected. The resolver asks the store policy of it before anything is looked up, and again by the
    /// registered names, so a visitor refused it runs no tenant discovery and touches no database.
    /// </para>
    /// <para>
    /// "Hides a document type" is asked of what Marten knows: <c>AllKnownDocumentTypes()</c> materialises every
    /// registered type and every projection's published type first - the same set <c>ToDatabaseScript()</c> and
    /// <c>CreateMigrationAsync()</c> walk - so a hidden type the script would print is already known here. The
    /// callers ask once more after rendering (<see cref="LateRefusalAsync" />), for the type a session taught
    /// Marten in between.
    /// </para>
    /// </remarks>
    private async Task<ScriptGrant> RequireScriptAsync(
        StudioScope scope,
        SchemaScript script,
        string action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        StudioScope wholeDatabase = scope with { TenantId = null };
        ResolvedScope resolved;

        try
        {
            resolved = await resolver.ResolveAsync(wholeDatabase, null, cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException refused)
        {
            audit.RecordScopeDenied(refused, action, Target(refused.Scope));
            return ScriptGrant.Refused(new SchemaScriptRefusal(DatabaseRefusal.StorePolicy, SchemaScriptGate.StorePolicyDenial(script)));
        }

        return await RequireHiddenTypesAsync(scope, resolved, script, action, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The script's second gate, for a scope already resolved for the database as a whole: while the store
    /// hides a document type, the database browser's.
    /// </summary>
    private async Task<ScriptGrant> RequireHiddenTypesAsync(
        StudioScope scope,
        ResolvedScope resolved,
        SchemaScript script,
        string action,
        CancellationToken cancellationToken)
    {
        if (!HidesDocumentTypes(resolved.Store))
        {
            return new ScriptGrant(resolved, null, BrowseChecked: false);
        }

        SchemaScriptRefusal? refused = await RequireBrowseAsync(scope, resolved, script, action, cancellationToken).ConfigureAwait(false);

        return refused is null ? new ScriptGrant(resolved, null, BrowseChecked: true) : ScriptGrant.Refused(refused);
    }

    /// <summary>
    /// The second half of the script's gate, asked once more after the script was rendered - when a type Marten
    /// learned in between is one the host hides and the gate was not asked the first time.
    /// </summary>
    private async Task<SchemaScriptRefusal?> LateRefusalAsync(
        StudioScope scope,
        ScriptGrant grant,
        SchemaScript script,
        string action,
        CancellationToken cancellationToken)
    {
        if (grant.BrowseChecked || grant.Resolved is null || !HidesDocumentTypes(grant.Resolved.Store))
        {
            return null;
        }

        return await RequireBrowseAsync(scope, grant.Resolved, script, action, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The database browser's own enforcement - the capability, then both policies for the database with no
    /// tenant, each refusal audited - with its refusal reworded for the script.
    /// </summary>
    private async Task<SchemaScriptRefusal?> RequireBrowseAsync(
        StudioScope scope,
        ResolvedScope resolved,
        SchemaScript script,
        string action,
        CancellationToken cancellationToken)
    {
        DatabaseBrowseGrant grant = await databaseAccess
            .RequireBrowseAsync(scope, action, Target(resolved.Scope), cancellationToken)
            .ConfigureAwait(false);

        return grant.Allowed
            ? null
            : new SchemaScriptRefusal(grant.Refusal, SchemaScriptGate.HiddenTypesDenial(script, grant.Refusal, grant.Reason, settings.ReadOnlyOptionName));
    }

    /// <summary>
    /// Whether <see cref="MartenOptions.IsDocumentTypeVisible" /> hides any document type the store knows.
    /// A store whose types cannot be listed is taken to hide one: the answer decides whether a script that would
    /// print them is shown, and "cannot tell" must not read as "no".
    /// </summary>
    private bool HidesDocumentTypes(IDocumentStore store)
    {
        Func<Type, bool>? visible = options.Value.IsDocumentTypeVisible;
        if (visible is null)
        {
            return false;
        }

        try
        {
            foreach (IDocumentType documentType in store.Options.AllKnownDocumentTypes())
            {
                if (!visible(documentType.DocumentType))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return true;
        }
    }

    /// <summary>What an audit entry about this scope's schema names as its target.</summary>
    private static string Target(StudioScope scope) => scope.StoreKey + "/" + scope.DatabaseId;

    /// <summary>
    /// The classification the Tables, Indexes and Functions tabs draw with: the database browser's over every
    /// registered store, or - when one cannot be read - the readable stores' (<see cref="SchemaClassification" />).
    /// A failure only when the scope's own store's configuration cannot be read.
    /// </summary>
    /// <remarks>
    /// Mirrors <see cref="DatabaseAccess.ReadDeclarations(DataStudio.Database.Services.Sources.ResolvedSource)" />: every registration, ancillary
    /// stores included whatever <see cref="MartenOptions.IncludeAncillaryStores" /> says, the resolved
    /// store in its registration's place, options only and no database of any store enumerated. A store that
    /// cannot be read is named only to a visitor that store's store policy passes for the database with no
    /// tenant (AGENTS.md D27), as the browser shows another store's key.
    /// </remarks>
    private async Task<ClassificationRead> ClassifyAsync(
        ResolvedScope resolved,
        CancellationToken cancellationToken)
    {
        DatabaseDeclarations declared = databaseAccess.ReadDeclarations(resolved);

        if (declared.Succeeded)
        {
            return new ClassificationRead(SchemaClassification.Complete(declared.Classifier), null);
        }

        Func<Type, bool>? isVisible = options.Value.IsDocumentTypeVisible;
        string resolvedKey = resolved.Registration.Key;

        List<StoreDeclarations> readable = [];
        List<(string Key, string Problem, string Detail)> unreadable = [];
        bool sawResolved = false;

        foreach (MartenStoreRegistration registration in registry.Registrations(includeAncillaryStores: true))
        {
            bool isResolved = string.Equals(registration.Key, resolvedKey, StringComparison.OrdinalIgnoreCase);
            IDocumentStore? store;

            if (isResolved)
            {
                store = resolved.Store;
                sawResolved = true;
            }
            else
            {
                StoreAvailability availability = registry.TryResolve(registration, provider, out store);

                if (!availability.IsAvailable || store is null)
                {
                    unreadable.Add((registration.Key, "could not be built", availability.Message ?? "unknown reason"));
                    continue;
                }
            }

            SchemaDeclarationRead read = ReadDeclarations(store, registration.Key);

            if (!read.Succeeded)
            {
                if (isResolved)
                {
                    return new ClassificationRead(null, OwnConfigurationFailure(resolvedKey, read.Failure));
                }

                unreadable.Add((registration.Key, "could not be read", read.Failure ?? "unknown reason"));
                continue;
            }

            readable.Add(new StoreDeclarations(registration.Key, read.Declarations));
        }

        if (!sawResolved)
        {
            SchemaDeclarationRead read = ReadDeclarations(resolved.Store, resolvedKey);
            if (!read.Succeeded)
            {
                return new ClassificationRead(null, OwnConfigurationFailure(resolvedKey, read.Failure));
            }

            readable.Insert(0, new StoreDeclarations(resolvedKey, read.Declarations));
        }

        var classifier = new DatabaseObjectClassifier(readable, hidesDocumentTypes: isVisible is not null);

        if (unreadable.Count == 0)
        {
            // Whatever failed a moment ago reads now.
            return new ClassificationRead(SchemaClassification.Complete(classifier), null);
        }

        // Asked about the resolved database by its own identity, never the visitor's spelling of it (D29, H1): an empty
        // ?db= or one in another case is the same database, and a policy that keys on the identity must be asked about it.
        string databaseId = resolved.Database.Id.Identity;
        List<UnreadableStore> named = new(unreadable.Count);
        foreach ((string key, string problem, string detail) in unreadable)
        {
            bool mayKnow = await authorization
                .IsAuthorizedAsync(new StudioScope(key, databaseId, null), capability: null, cancellationToken)
                .ConfigureAwait(false);

            named.Add(mayKnow ? new UnreadableStore(key, problem, detail) : new UnreadableStore(null, problem, null));
        }

        return new ClassificationRead(SchemaClassification.Degraded(classifier, named), null);

        static string OwnConfigurationFailure(string key, string? failure) =>
            "The configuration of Marten store '" + key + "' could not be read, so the studio cannot tell its " +
            "tables from anybody else's: " + (failure ?? "unknown reason");
    }

    /// <summary>
    /// The schemas whose names this visitor may not read in a deparsed definition: the database browser's gate's
    /// withheld set, or - while the classification is degraded and the gate cannot be built - every schema that
    /// is neither the store's own nor a system schema.
    /// </summary>
    private async Task<IReadOnlySet<string>> WithheldSchemasAsync(
        StudioScope scope,
        ResolvedScope resolved,
        SchemaClassification classification,
        IReadOnlyList<string> storeSchemas,
        CancellationToken cancellationToken)
    {
        if (!classification.IsDegraded)
        {
            DatabaseGateRead read = await databaseAccess.GateAsync(scope, resolved, cancellationToken).ConfigureAwait(false);

            if (read.Succeeded)
            {
                return read.Gate.WithheldSchemas;
            }
        }

        return await EverySchemaButTheStoresAsync(resolved, storeSchemas, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What the drift check says when Marten's own assertion passed.</summary>
    private const string MatchesAssertion = "Marten reports that this database matches its configuration.";

    /// <summary>
    /// What a free text about the database says in its place when the schema list it would be masked against
    /// cannot be read (<see cref="MaskAsync" />).
    /// </summary>
    internal const string DetailsWithheld =
        "Details withheld: the schema list could not be read, so what the database said could not be checked " +
        "for the names of schemas you are not shown.";

    /// <summary>
    /// Free text about the database - an exception's message, Marten's assertion - with every schema this visitor
    /// is not shown masked (<see cref="PostgresErrorText" />): the browser gate's withheld set, or every schema but
    /// the store's own while the gate cannot be read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Fails closed. When neither the gate nor the schema list can be read, which schemas the text may not name
    /// is not known, and the text is replaced with <see cref="DetailsWithheld" /> rather than shown as it is: a
    /// failure that reaches this far is not always the connection's - a lock timeout, a role that may read the
    /// tables but not <c>pg_namespace</c>, a statement cancelled half way - and its message can name any object
    /// the failed read touched. A failed read's whole message is in the application's log, where its caller
    /// wrote it before asking for the mask.
    /// </para>
    /// <para>
    /// And it never throws but for cancellation. Every caller is a failure handler with an answer to give - a
    /// tab's failure frame, a preview's notice - and a mask that could not be
    /// settled must not replace that answer with an exception of its own: a host that does not resolve fails
    /// the schema list with a <see cref="System.Net.Sockets.SocketException" />, which is no Npgsql exception at
    /// all, and the tab used to go blank on it.
    /// </para>
    /// </remarks>
    private async Task<string?> MaskAsync(StudioScope scope, ResolvedScope resolved, string? text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        try
        {
            DatabaseGateRead read = await databaseAccess.GateAsync(scope, resolved, cancellationToken).ConfigureAwait(false);

            IReadOnlySet<string> withheld = read.Succeeded
                ? read.Gate.WithheldSchemas
                : await EverySchemaButTheStoresAsync(resolved, SchemaNames(resolved), cancellationToken).ConfigureAwait(false);

            return PostgresErrorText.Redact(text, withheld);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Debug: the failure being masked is the event, and its caller logged it whole; this is only why the
            // page shows less of it.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not read the schema list to mask a failure's text for database {DatabaseId}", resolved.Database.Id.Identity);
            }

            return DetailsWithheld;
        }
    }

    /// <summary>
    /// Every live schema that is neither the store's own nor a system schema - the conservative withheld set, for
    /// when the browser's gate cannot say which of them this visitor may see.
    /// </summary>
    private async Task<IReadOnlySet<string>> EverySchemaButTheStoresAsync(
        ResolvedScope resolved,
        IReadOnlyList<string> storeSchemas,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CatalogSchema> live = await catalog.SchemasAsync(resolved.Target, cancellationToken).ConfigureAwait(false);
        HashSet<string> own = new(storeSchemas, StringComparer.Ordinal);

        return live
            .Where(x => !BrowsableSchemaMatcher.IsSystemSchema(x.Name) && !own.Contains(x.Name))
            .Select(static x => x.Name)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether a routine is named like one of the per-document-type routines an earlier Marten installed.</summary>
    private static bool IsPerTypeRoutine(string name)
    {
        foreach (string prefix in SchemaClassification.PerTypeRoutinePrefixes)
        {
            if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Runs a Schema tab's catalog read the way the database browser runs its own: a read-only transaction,
    /// <c>statement_timeout</c> from <see cref="MartenOptions.QueryTimeout" />, a three-second
    /// <c>lock_timeout</c>, <c>SET LOCAL ROLE</c> to <see cref="MartenOptions.SqlConsoleRole" /> when one is
    /// set, and the <c>search_path</c> pinned to <c>pg_catalog</c> before anything else, so every name Postgres
    /// deparses is printed with its schema and can be masked.
    /// </summary>
    private async Task<T> InSessionAsync<T>(
        ResolvedScope resolved,
        Func<NpgsqlConnection, NpgsqlTransaction, int, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken,
        ConnectionUsage usage = ConnectionUsage.Read)
    {
        MartenOptions value = options.Value;

        var session = new ReadOnlySqlSession(new ReadOnlySqlOptions
        {
            StatementTimeout = value.QueryTimeout,
            Role = value.SqlConsoleRole,
        });

        // A little past the server-side statement_timeout, which is what should fire: it produces 57014 with a
        // message, where a client-side timeout only breaks the connection.
        int commandTimeout = CommandTimeoutSeconds + 5;

        await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, usage);
        await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

        return await session
            .InTransactionAsync(
                connection,
                async (transaction, token) =>
                {
                    await DatabaseCatalogQueries.PinSearchPathAsync(connection, transaction, commandTimeout, token)
                        .ConfigureAwait(false);

                    return await read(connection, transaction, commandTimeout, token).ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// <c>pg_database_size</c>, or <c>-1</c> ("n/a" on screen) when the reading role may not size the database -
    /// under <see cref="MartenOptions.SqlConsoleRole" />, a role without <c>CONNECT</c> on it.
    /// </summary>
    private static async Task<long> DatabaseSizeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        try
        {
            return await SchemaStatsQueries
                .ReadDatabaseSizeAsync(connection, transaction, commandTimeoutSeconds, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return -1;
        }
    }

    /// <summary>
    /// The tables with their pgvector columns attached - only the tables the assembler kept, so a hidden document
    /// type's table, a partition and a withheld table bring none.
    /// </summary>
    internal static IReadOnlyList<TableStats> WithVectorColumns(IReadOnlyList<TableStats> tables, IReadOnlyList<VectorColumnRow> vectors)
    {
        if (vectors.Count == 0)
        {
            return tables;
        }

        Dictionary<string, List<TableVectorColumn>> byTable = new(StringComparer.Ordinal);

        foreach (VectorColumnRow row in vectors)
        {
            if (PgVector.Column(PgVector.Extension, row.TypeName, row.TypeModifier) is not { } type)
            {
                continue;
            }

            string key = SchemaKey.For(row.Schema, row.Table);

            if (!byTable.TryGetValue(key, out List<TableVectorColumn>? columns))
            {
                byTable[key] = columns = [];
            }

            columns.Add(new TableVectorColumn(row.Column, type));
        }

        return [.. tables.Select(table => byTable.TryGetValue(SchemaKey.For(table.Schema, table.Table), out List<TableVectorColumn>? columns)
            ? table with { VectorColumns = columns }
            : table)];
    }

    /// <summary>What a Schema tab says when its read gave up behind a lock.</summary>
    /// <param name="what">What was locked, with its article: "A table", "An index".</param>
    private static string LockedSentence(string what) =>
        what + " in this store's schemas is locked right now - somebody is changing it: a migration, or " +
        "Marten adding a tenant's partition - and the read gave up after three seconds rather than queue behind " +
        "the lock and hold up everything queued after it. Try again in a moment.";

    /// <summary>
    /// Renders the migration for one database.
    /// </summary>
    /// <remarks>
    /// This is the whole of U5's answer: <c>SchemaMigration</c> has neither <c>ToSql()</c> nor
    /// <c>UpdateSql()</c> in Weasel 9.32, and <c>WriteAllUpdates</c> into a <see cref="StringWriter" />
    /// with the database's own <c>Migrator</c> is the only way to see the script. It reads the catalog
    /// and writes to a string; nothing is executed.
    /// </remarks>
    private static async Task<MigrationPreview> RenderPreviewAsync(
        IMartenDatabase database,
        CancellationToken cancellationToken)
    {
        SchemaMigration migration = await database.CreateMigrationAsync(cancellationToken).ConfigureAwait(false);
        List<SchemaObjectDifference> deltas = Describe(migration);

        if (migration.Difference == SchemaPatchDifference.None)
        {
            return new MigrationPreview(string.Empty, 0, deltas, migration.Difference.ToString(), null);
        }

        using var writer = new StringWriter();
        try
        {
            migration.WriteAllUpdates(writer, database.Migrator, PreviewMode);
        }
        catch (SchemaMigrationException exception)
        {
            // Weasel refuses to write an update script for a migration it judged Invalid, because applying
            // it would mean dropping something. Saying so beats an empty code block.
            //
            // The type matters: WriteAllUpdates calls AssertPatchingIsValid, which throws
            // Weasel.Core.SchemaMigrationException - a direct subclass of Exception, neither an
            // InvalidOperationException nor a NotSupportedException. Filtering on those two made this
            // notice unreachable and turned an invalid migration into a generic error alert.
            return new MigrationPreview(
                string.Empty,
                deltas.Count,
                deltas,
                migration.Difference.ToString(),
                "This migration cannot be applied as an update. " + exception.Message);
        }

        return new MigrationPreview(
            writer.ToString(),
            deltas.Count,
            deltas,
            migration.Difference.ToString(),
            null);
    }

    private static List<SchemaObjectDifference> Describe(SchemaMigration migration)
    {
        List<SchemaObjectDifference> differences = [];

        foreach (ISchemaObjectDelta delta in migration.Deltas)
        {
            if (delta.Difference == SchemaPatchDifference.None)
            {
                continue;
            }

            differences.Add(new SchemaObjectDifference(
                delta.SchemaObject.Identifier.QualifiedName,
                KindOf(delta.SchemaObject),
                delta.Difference.ToString()));
        }

        return differences;
    }

    /// <summary>
    /// The sort of object a delta is about.
    /// </summary>
    /// <remarks>
    /// Weasel's own type name (<c>Table</c>, <c>Function</c>, <c>SystemFunction</c>, <c>Sequence</c>),
    /// because it is what the reader will see again in Weasel's own messages and in Marten's source.
    /// </remarks>
    private static string KindOf(ISchemaObject schemaObject) =>
        schemaObject is Table ? "Table" : schemaObject.GetType().Name;

    /// <summary>
    /// The schemas this store owns in this database, from its options alone.
    /// </summary>
    /// <remarks>
    /// Never <c>IMartenDatabase.AllSchemaNames()</c>: that is <c>AllObjects()</c>, which is
    /// <c>BuildFeatureSchemas()</c>, which reaches Marten's lazy <c>Sequences</c> feature and applies a
    /// migration on the spot. See <see cref="SchemaDeclarationReader" />.
    /// </remarks>
    private static string[] SchemaNames(ResolvedScope resolved) =>
        SchemaDeclarationReader.SchemaNames(resolved.Store.Options);

    /// <summary>
    /// The database browser's gate for the Functions tab's bodies, or why there is none - asked, never
    /// enforced: enforcement is <see cref="IDatabaseObjectService.GetDefinitionAsync" />'s.
    /// </summary>
    /// <remarks>
    /// A gate that cannot be built - a configuration the classifier cannot read, a catalog read that failed -
    /// withholds every body with its reason rather than failing the list: the names are this tab's own
    /// structure, and only the bodies were ever the gate's.
    /// </remarks>
    private async Task<(DatabaseGate? Gate, string? Failure)> DefinitionGateAsync(
        StudioScope scope,
        ResolvedScope resolved,
        CancellationToken cancellationToken)
    {
        try
        {
            // The browser's own gate, with ViewDefinitions' answer in it: the tab offers a body exactly when
            // IDatabaseObjectService.GetDefinitionAsync, which it asks on a click, would give it.
            DatabaseGateRead read = await databaseAccess.ObjectGateAsync(scope, resolved, cancellationToken).ConfigureAwait(false);

            return read.Succeeded
                ? (read.Gate, null)
                : (null, read.Reason ?? "The database browser's gate could not be read.");
        }
        catch (Exception exception) when (databaseAccess.IsCatalogFailure(exception))
        {
            return (null, databaseAccess.CatalogFailure(exception));
        }
    }

    /// <summary>
    /// The tables Marten's migration covers, the indexes they declare and ignore, and which of them are
    /// relational tables the host shaped.
    /// </summary>
    /// <param name="Tables">Every table an apply migrates.</param>
    /// <param name="RelationalTables">The projections' and <c>ExtendedSchemaObjects</c>' tables among them.</param>
    /// <param name="Indexes">Every declared index, the extended tables' included.</param>
    /// <param name="IgnoredIndexes">Every ignored index, the extended tables' included.</param>
    private sealed record ManagedTableSet(
        IReadOnlySet<string> Tables,
        IReadOnlySet<string> RelationalTables,
        IReadOnlyList<DeclaredIndex> Indexes,
        IReadOnlySet<string> IgnoredIndexes);

    /// <summary>
    /// Everything an apply from this store migrates, from its options alone.
    /// </summary>
    /// <remarks>
    /// The kind map (<see cref="SchemaDeclarations.Objects" />) is the source of which tables: a document,
    /// event, projection, extended or infrastructure table is migrated by an apply. The indexes are the
    /// reader's own, the <c>ExtendedSchemaObjects</c> tables' declared and ignored ones included - it reads
    /// them from their Weasel definitions (<c>SchemaDeclarationReader.ReadExtendedObjects</c>), so this walks
    /// nothing a second time.
    /// </remarks>
    private static ManagedTableSet ManagedTables(SchemaDeclarations declarations)
    {
        HashSet<string> tables = new(declarations.ManagedTables, StringComparer.OrdinalIgnoreCase);
        HashSet<string> relational = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string key, StoreDeclaredObject declared) in declarations.Objects)
        {
            switch (declared.Kind)
            {
                case StoreObjectKind.DocumentTable:
                case StoreObjectKind.EventTable:
                case StoreObjectKind.Infrastructure:
                    tables.Add(key);
                    break;

                case StoreObjectKind.ProjectionOrExtendedTable:
                    tables.Add(key);
                    relational.Add(key);
                    break;
            }
        }

        return new ManagedTableSet(
            tables,
            relational,
            declarations.Indexes,
            new HashSet<string>(declarations.IgnoredIndexes, StringComparer.OrdinalIgnoreCase));
    }

    private Dictionary<string, IDocumentType> DocumentTypesByTable(IReadOnlyStoreOptions storeOptions)
    {
        Func<Type, bool>? visible = options.Value.IsDocumentTypeVisible;
        Dictionary<string, IDocumentType> byTable = new(StringComparer.OrdinalIgnoreCase);

        foreach (IDocumentType documentType in storeOptions.AllKnownDocumentTypes())
        {
            if (visible is not null && !visible(documentType.DocumentType))
            {
                continue;
            }

            byTable[SchemaKey.For(documentType.TableName.Schema, documentType.TableName.Name)] = documentType;
        }

        return byTable;
    }

    private List<DeclaredCollection> DeclaredCollections(ResolvedScope resolved)
    {
        List<DeclaredCollection> collections = [];

        foreach (KeyValuePair<string, IDocumentType> entry in DocumentTypesByTable(resolved.Store.Options))
        {
            IDocumentType documentType = entry.Value;

            collections.Add(new DeclaredCollection(
                documentType.Alias,
                SchemaTypeName.Of(documentType.DocumentType),
                documentType.TableName.Schema,
                documentType.TableName.Name,
                SampleMember(documentType)));
        }

        return collections;
    }

    /// <summary>
    /// A property of the document type worth naming in a suggested <c>Index(x =&gt; x.Prop)</c> line.
    /// </summary>
    /// <remarks>
    /// Cosmetic, and only ever used inside suggestion text: a suggestion that reads
    /// <c>Index(x =&gt; x.Email)</c> is one a person can paste, and <c>Index(x =&gt; x.Property)</c> is
    /// one they have to translate first.
    /// </remarks>
    private static string? SampleMember(IDocumentType documentType)
    {
        string? idMember = documentType.IdMember?.Name;

        foreach (PropertyInfo property in documentType.DocumentType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (string.Equals(property.Name, idMember, StringComparison.Ordinal))
            {
                continue;
            }

            return property.Name;
        }

        return null;
    }

    /// <summary>What the script's gate answers: the scope resolved with no tenant, or the refusal.</summary>
    /// <param name="Resolved">The scope, resolved with no tenant, when allowed.</param>
    /// <param name="Withheld">Why not, when refused.</param>
    /// <param name="BrowseChecked">Whether the database browser's gate was asked (and passed) already.</param>
    private sealed record ScriptGrant(ResolvedScope? Resolved, SchemaScriptRefusal? Withheld, bool BrowseChecked)
    {
        [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Resolved))]
        [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(false, nameof(Withheld))]
        public bool Allowed
        {
            get
            {
                if (Withheld is not null)
                {
                    return false;
                }

                if (Resolved is null)
                {
                    throw new InvalidOperationException("A script grant carries either a resolved scope or a refusal.");
                }

                return true;
            }
        }

        public static ScriptGrant Refused(SchemaScriptRefusal refusal) => new(null, refusal, BrowseChecked: false);
    }

    /// <summary>A classification, or why the scope's own store's configuration could not be read.</summary>
    /// <param name="Value">The classification.</param>
    /// <param name="Failure">Why there is none.</param>
    private sealed record ClassificationRead(SchemaClassification? Value, string? Failure)
    {
        [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Value))]
        [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(false, nameof(Failure))]
        public bool Succeeded
        {
            get
            {
                if (Failure is not null)
                {
                    return false;
                }

                if (Value is null)
                {
                    throw new InvalidOperationException("A classification read carries either a classification or a failure.");
                }

                return true;
            }
        }
    }
}
