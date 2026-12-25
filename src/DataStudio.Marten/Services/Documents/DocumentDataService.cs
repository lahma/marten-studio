using System.Globalization;
using System.Text.Json;

using JasperFx.MultiTenancy;

using Marten;
using Marten.Schema;
using Marten.Storage;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Weasel.Core;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services;
using DataStudio.Postgres.Services.Query;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Sources;
using DataStudio.Database.Services.Database;
using DataStudio.Services;

namespace DataStudio.Marten.Services.Documents;

/// <summary>The one table name the documents browser leaves out of the discovered group for Marten's own bookkeeping.</summary>
internal static class MartenCollectionAliases
{
    /// <summary>
    /// Marten's own dead-letter table, which the events area owns and the documents browser therefore
    /// leaves out of the discovered group.
    /// </summary>
    public const string DeadLetterTable = "mt_doc_deadletterevent";
}

/// <summary>
/// Everything the documents browser reads, against one resolved scope at a time.
/// </summary>
/// <remarks>
/// <para>
/// Reads are raw parameterised SQL built from <c>IDocumentType</c> metadata (D6): the studio only ever
/// knows a document type as a runtime <see cref="Type"/>, so a generic <c>session.Query&lt;T&gt;()</c> is
/// not available to it. Every statement comes out of <see cref="DocumentQueryBuilder"/> or
/// <see cref="DocumentBrowseQueries"/>, which is the one place an identifier becomes SQL text (AGENTS.md
/// hard rule 4).
/// </para>
/// <para>
/// Every method resolves its <see cref="StudioScope"/> first and passes nothing else across the seam
/// (plan §4.2). Failures are values wherever a page has to keep rendering: a collection whose count could
/// not be read is <see cref="DocumentCount.Unavailable"/> rather than an exception, and a list that could
/// not be read blanks the list region rather than the page (plan §4.8).
/// </para>
/// </remarks>
internal sealed partial class DocumentDataService : IDocumentDataService, IDocumentWhatIfService
{
    /// <summary>How many never-analysed tables the rail will pay an exact <c>count(*)</c> for.</summary>
    private const int MaxExactCountsPerRail = 25;

    /// <summary>
    /// How long one of the rail's speculative counts may run, whatever <c>QueryTimeout</c> allows.
    /// </summary>
    /// <remarks>
    /// The rail is navigation: it is read on every load of the documents page, by every circuit, and a
    /// person looking at it is waiting to click something. The host's <c>QueryTimeout</c> is the patience
    /// for a query somebody typed — thirty seconds by default — and twenty-five of those is not a page
    /// load, it is an outage. A count that cannot finish in two seconds is one the badge does not need.
    /// </remarks>
    private const int RailSpeculativeTimeoutSeconds = 2;

    /// <summary>Why a tenant-scoped visitor gets no number beside a conjoined collection.</summary>
    internal const string CrossTenantEstimateNote =
        "No estimate in this scope: pg_class.reltuples counts every tenant's rows, and this collection is " +
        "conjoined-tenanted. Ask for the exact count to get this tenant's.";

    /// <summary>How many JSON keys the column chooser offers from a sampled page.</summary>
    private const int MaxJsonSuggestions = 50;

    /// <summary>How many collections the "search other collections for this id" action probes.</summary>
    private const int MaxIdProbes = 25;

    private readonly IOptions<MartenOptions> options;
    private readonly StudioScopeResolver resolver;
    private readonly ColumnCatalog columnCatalog;
    private readonly IndexCatalog indexCatalog;
    private readonly ILogger<DocumentDataService> logger;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioActionLog audit;
    private readonly StudioAuthorization authorization;
    private readonly HypotheticalIndexReader hypothetical;
    private readonly StudioLogThrottle throttle;

    public DocumentDataService(
        IOptions<MartenOptions> options,
        StudioScopeResolver resolver,
        ColumnCatalog columnCatalog,
        IndexCatalog indexCatalog,
        ILogger<DocumentDataService> logger,
        StudioCapabilityGuard capabilities,
        StudioActionLog audit,
        StudioAuthorization authorization,
        HypotheticalIndexReader hypothetical,
        StudioLogThrottle throttle)
    {
        this.options = options;
        this.resolver = resolver;
        this.columnCatalog = columnCatalog;
        this.indexCatalog = indexCatalog;
        this.logger = logger;
        this.capabilities = capabilities;
        this.audit = audit;
        this.authorization = authorization;
        this.hypothetical = hypothetical;
        this.throttle = throttle;
    }

    private int CommandTimeoutSeconds => Math.Max(1, (int) options.Value.QueryTimeout.TotalSeconds);

    /// <summary>
    /// A counter that knows both of the host's bounds: how long a statement may run, and how big a
    /// collection may be before an exact count is declined.
    /// </summary>
    /// <remarks>
    /// Built here rather than at each call site because the threshold was missed at two of the three
    /// before, which is how <see cref="MartenOptions.ExactCountThreshold"/> came to be documented
    /// behaviour the studio did not have.
    /// </remarks>
    private CountEstimator Counter() => Counter(CommandTimeoutSeconds);

    /// <summary>The same counter, with a patience shorter than the host's.</summary>
    /// <remarks>
    /// Never longer: a caller asking for two seconds on a host that allows one gets one. The option is the
    /// ceiling, and a constant in this file is not allowed to raise it.
    /// </remarks>
    /// <param name="commandTimeoutSeconds">The bound this caller wants, clamped to the host's.</param>
    private CountEstimator Counter(int commandTimeoutSeconds) => new()
    {
        CommandTimeoutSeconds = Math.Clamp(commandTimeoutSeconds, 1, CommandTimeoutSeconds),
        ExactCountThreshold = Math.Max(options.Value.ExactCountThreshold, 0),
    };

    /// <summary>
    /// The exact count, when <see cref="MartenOptions.ExactCountThreshold"/> allows one — and the
    /// cheap answer, marked as the only one on offer, when it does not.
    /// </summary>
    /// <remarks>
    /// The gate runs before any <c>count(*)</c> and, for a collection with an estimate, before the table
    /// is touched at all. Callers hand in the estimate they already read rather than having it read twice.
    /// </remarks>
    private static async Task<DocumentCount> CountWithinThresholdAsync(
        CountEstimator estimator,
        NpgsqlConnection connection,
        DocumentTableInfo table,
        DocumentCount estimate,
        string? tenantId,
        DeletedFilter deleted,
        CancellationToken cancellationToken)
    {
        var mayCount = await estimator
            .MayCountExactlyAsync(connection, table.Schema, table.Table, estimate, cancellationToken)
            .ConfigureAwait(false);

        return mayCount
            ? await estimator
                .CountExactAsync(connection, table, tenantId, deleted, commandTimeout: null, cancellationToken)
                .ConfigureAwait(false)
            : DocumentCount.RefusedAbove(estimate, estimator.ExactCountThreshold, DocumentCountEstimator.ExactCountOption);
    }

    /// <inheritdoc />
    public async Task<CollectionRail> GetCollectionsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

            HashSet<string> schemas = SchemaNames(resolved.Store);

            // Every table a mapping claims, visible or not. Building this from the *visible* types was how
            // a hidden document type came back: its table matched no known mapping, so discovery offered it
            // as "Discovered (unregistered)", with counts, a list and a detail page - the exact data
            // IsDocumentTypeVisible was set to keep off the screen (P2-fix B3).
            HashSet<string> knownTables = ClaimedTables(resolved.Store);

            // Paired once, and iterated once. Two independent walks of VisibleDocumentTypes lined up by
            // index is a rail that mislabels every count after the first disagreement - and disagreeing is
            // allowed: IsDocumentTypeVisible is a host delegate, called twice, with nothing promising it
            // answers the same way both times.
            List<(IDocumentType Type, DocumentTableInfo Table)> visible = [];

            foreach (IDocumentType documentType in VisibleDocumentTypes(resolved.Store))
            {
                DocumentTableInfo table = DocumentTableInfo.FromDocumentType(documentType);

                visible.Add((documentType, table));
                schemas.Add(table.Schema);
            }

            // The schemas come from the mappings rather than from `Storage.AllSchemaNames()`: the latter
            // walks Marten's feature set, which lazily migrates the HiLo sequence on first touch, and the
            // rail is a read - it has no business applying schema changes to get a row count.
            IReadOnlyDictionary<string, DocumentBrowseQueries.TableEstimate> estimates = await DocumentBrowseQueries
                .EstimateAllAsync(connection, [.. schemas], CommandTimeoutSeconds, cancellationToken)
                .ConfigureAwait(false);

            // One budget for the whole rail, registered and discovered alike. Discovery used to pass
            // `static () => true`, so a schema full of never-analysed orphan tables was unbounded
            // speculative counting after the registered side had carefully stopped at twenty-five.
            var exactCountsSpent = 0;
            var budget = () => exactCountsSpent++ < MaxExactCountsPerRail;

            List<CollectionInfo> registered = [];

            foreach ((IDocumentType documentType, DocumentTableInfo table) in visible)
            {
                DocumentCount count = await CountForRailAsync(
                        connection, estimates, table, resolved.TenantId, budget, cancellationToken)
                    .ConfigureAwait(false);

                registered.Add(Describe(documentType, table, count));
            }

            registered.Sort(static (left, right) => string.CompareOrdinal(left.Alias, right.Alias));

            List<CollectionInfo> discovered = await DiscoverAsync(
                    resolved, connection, [.. schemas], knownTables, estimates, budget, cancellationToken)
                .ConfigureAwait(false);

            List<CollectionGroup> groups =
            [
                new(CollectionGroupKind.Recent, "Recent", [RecentCollection()]),
                new(CollectionGroupKind.Documents, "Documents", registered),
            ];

            if (discovered.Count > 0)
            {
                groups.Add(new CollectionGroup(CollectionGroupKind.Discovered, "Discovered (unregistered)", discovered));
            }

            return new CollectionRail(groups);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return CollectionRail.Failed(Failed(exception, scope, "list the document collections"));
        }
    }

    /// <inheritdoc />
    public async Task<DocumentCount> CountExactAsync(
        StudioScope scope,
        string alias,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);

            // Marked, so that a dry pool or a connect timeout is never read as the count's own statement
            // timeout by the IsTimeout filter below: that would draw "?" and offer the button again for a
            // database that is not answering at all.
            await PostgresFailure.OpenAsync(connection, cancellationToken).ConfigureAwait(false);

            CollectionContext? context = await LoadContextAsync(resolved, connection, alias, cancellationToken)
                .ConfigureAwait(false);

            if (context is null)
            {
                return DocumentCount.Unavailable;
            }

            CountEstimator estimator = Counter();

            // A tenant-scoped count of a conjoined collection never goes near the whole-table threshold.
            // Two reasons, both load-bearing. Cost: Marten puts tenant_id first in a conjoined table's
            // primary key, so `count(*) where tenant_id = @t` is index-backed and proportional to this
            // tenant's rows, not the table's - the threshold describes a query this is not. Disclosure:
            // the threshold path answers with the whole-table reltuples, which is every tenant's
            // cardinality - the very number the rail withholds (CrossTenantEstimateNote) and the number
            // pressing "=" exists to replace. The adversarial review of P2-perf measured the leak: a
            // visitor scoped to one tenant pressed "=" and got the whole store's count under an
            // "estimate only" title.
            if (resolved.TenantId is not null && context.Table.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined)
            {
                return await estimator
                    .CountExactAsync(
                        connection,
                        context.Table,
                        resolved.TenantId,
                        DeletedFilter.Include,
                        commandTimeout: null,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // The cheap answer first, even though an exact one was asked for: it is what
            // ExactCountThreshold is compared against, and on a collection above the threshold it is also
            // the answer. A button is not a reason to start a sequential scan over ten million rows.
            DocumentCount estimate = await estimator
                .EstimateAsync(connection, context.Table.Schema, context.Table.Table, cancellationToken)
                .ConfigureAwait(false);

            // Deleted rows are counted, because the estimate this replaces is a whole-table reltuples and
            // the two numbers sit in the same badge.
            return await CountWithinThresholdAsync(
                    estimator,
                    connection,
                    context.Table,
                    estimate,
                    resolved.TenantId,
                    DeletedFilter.Include,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (PostgresFailure.IsTimeout(exception))
        {
            // The collection is certainly there and measuring it costs more than the host allows a
            // statement to take: "unknown", not "unreachable".
            //
            // The difference is a screen the visitor cannot get back from. Unknown renders as "?" beside
            // the collection with the "=" button still offered, so pressing it again - or narrowing the
            // scope, or running ANALYZE - is something a person can do. Unavailable renders as "could not
            // read this table": the badge and the button both go, and the only way out is a reload. The
            // general catch below used to swallow this case, so the button that started a count(*) too
            // slow to finish was a button that removed itself.
            //
            // Debug: the visitor asked for this count, the badge already says it timed out, and the budget
            // is the one the host configured (QueryTimeout) doing its job.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio's exact count of '{Alias}' timed out", StudioLogValue.Cap(alias));
            }

            return DocumentCount.Unknown;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Data Studio could not count '{Alias}' exactly", StudioLogValue.Cap(alias));
            return DocumentCount.Unavailable;
        }
    }

    /// <inheritdoc />
    public async Task<RecentDocuments> ListRecentAsync(
        StudioScope scope,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);

            // Through PostgresFailure, so that the timeout catch below never reads a pool that ran dry or
            // a connect that timed out - spelled exactly like a statement timeout - as "too large to scan".
            await PostgresFailure.OpenAsync(connection, cancellationToken).ConfigureAwait(false);

            List<DocumentTableInfo> tables = [];

            foreach (IDocumentType documentType in VisibleDocumentTypes(resolved.Store))
            {
                // Against the physical columns, like every other read: a union branch that named a
                // mt_last_modified the table does not have any more would take the whole region down, and
                // one branch per collection is a lot of chances for the configuration to be ahead of the
                // database.
                DocumentTableInfo table = DocumentTableInfo.FromDocumentType(documentType)
                    .WithPhysicalColumns(await columnCatalog
                        .GetAsync(connection, documentType.TableName.Schema, documentType.TableName.Name, cancellationToken)
                        .ConfigureAwait(false));

                if (table.HasMetadata(DocumentMetadataColumn.LastModified))
                {
                    tables.Add(table);
                }
            }

            var perTable = Math.Clamp(limit, 1, 100);

            await using NpgsqlCommand? command = DocumentBrowseQueries.BuildRecent(
                tables, resolved.TenantId, perTable, Math.Clamp(limit, 1, 200), CommandTimeoutSeconds);

            if (command is null)
            {
                return RecentDocuments.None;
            }

            return await ReadRecentAsync(connection, command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (PostgresFailure.IsTimeout(exception))
        {
            // The union ran past its statement_timeout. That is a fact about the store - some collection
            // in it sorts millions of rows to answer this, because Marten declares no index on
            // mt_last_modified - and saying so is more use than an empty region that looks like calm.
            // Debug: that is a fact about a large store that the region already says, not a fault.
            // Either spelling: the server's 57014, or - when the backend is too busy to answer the cancel
            // in time - Npgsql's own client-side timeout, which is the same budget expiring.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio's recent-documents read of {StoreKey} timed out", StudioLogValue.Cap(scope.StoreKey));
            }

            return RecentDocuments.TooLarge(MartenStoreText.Instance);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The _recent pseudo-collection is one region of a page. A store where one table of fifty has
            // drifted must lose that region, not the documents browser.
            return RecentDocuments.Failed(Failed(exception, scope, "read the recent documents"));
        }
    }

    /// <summary>
    /// Runs the <c>_recent</c> union under a server-side <c>statement_timeout</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why the transaction is here rather than the timeout being left to Npgsql.</b> Each branch of the
    /// union is <c>order by mt_last_modified desc limit n</c>, and Marten declares no index on that column
    /// — so on a collection of any size the branch is a sequential scan and a top-N sort, and the cost of
    /// the whole region grows with the store. <c>CommandTimeout</c> would bound it only by breaking the
    /// connection; <c>statement_timeout</c> ends it with <c>57014</c>, which is what lets the region say
    /// "too large to scan" instead of going blank. The client timeout is set a little longer so the
    /// server's is the one that fires.
    /// </para>
    /// <para>
    /// Rolled back rather than committed: nothing here writes, and a rollback returns a pooled connection
    /// with no transaction on it whatever happened.
    /// </para>
    /// </remarks>
    private async Task<RecentDocuments> ReadRecentAsync(
        NpgsqlConnection connection,
        NpgsqlCommand command,
        CancellationToken cancellationToken)
    {
        NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await using (NpgsqlCommand timeout = DocumentQueryBuilder.BuildStatementTimeout(options.Value.QueryTimeout))
            {
                timeout.Connection = connection;
                timeout.Transaction = transaction;

                await timeout.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            command.Connection = connection;
            command.Transaction = transaction;
            command.CommandTimeout = CommandTimeoutSeconds + 5;

            List<RecentDocument> recent = [];

            await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var alias = reader.GetString(0);

                    recent.Add(new RecentDocument(
                        alias,
                        reader.GetString(1),
                        reader.GetFieldValue<DateTimeOffset>(2),
                        CollectionColorizer.HueFor(alias),
                        reader.IsDBNull(3) ? null : reader.GetString(3)));
                }
            }

            return RecentDocuments.From(recent);
        }
        finally
        {
            // Always, and with its own token: a rollback skipped because the caller cancelled is a
            // transaction left open on a pooled connection.
            try
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (NpgsqlException)
            {
                // The connection is already broken; disposing is all that is left to do.
            }
            catch (InvalidOperationException)
            {
                // The transaction has already completed.
            }

            await transaction.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<DocumentPage> ListAsync(
        StudioScope scope,
        string alias,
        DocumentListRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

            CollectionContext? context = await LoadContextAsync(resolved, connection, alias, cancellationToken)
                .ConfigureAwait(false);

            if (context is null)
            {
                return DocumentPage.Failed($"This store has no collection called '{alias}'.");
            }

            return await ListCoreAsync(resolved, connection, context, request, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException postgres)
        {
            return FromPostgres(postgres);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return DocumentPage.Failed(Failed(exception, scope, "list the documents of '" + alias + "'"));
        }
    }

    private async Task<DocumentPage> ListCoreAsync(
        ResolvedScope resolved,
        NpgsqlConnection connection,
        CollectionContext context,
        DocumentListRequest request,
        CancellationToken cancellationToken,
        Func<NpgsqlCommand, IReadOnlyList<HypotheticalIndex>, DocumentPage>? capture = null)
    {
        DocumentTableInfo table = context.Table;

        IReadOnlyList<StoreIndex> indexes = await indexCatalog
            .GetAsync(connection, table.Schema, table.Table, cancellationToken)
            .ConfigureAwait(false);

        SearchGrammarResult parse = SearchGrammar.Parse(request.Search);

        List<DocumentPredicate> predicates = [.. parse.Predicates];

        if (context.SubclassAlias is { } subclass)
        {
            predicates.Insert(0, new DocumentPredicate.SubclassIs(subclass));
        }

        IReadOnlyList<DocumentColumnHeader> available = AvailableColumns(table, context.IsRegistered);
        List<DocumentColumnHeader> visible = SelectColumns(table, request.ColumnKeys, available, context);

        DocumentColumn requestedSort = DocumentColumnKeys.Resolve(table, request.SortKey) ?? DefaultSort;
        SortDirection direction = request.SortKey is null ? DefaultDirection : request.Direction;

        // A json: sort on a member the store duplicates orders by its column, and one Marten stores in a metadata column ([Version], [CreatedAt],
        // [LastModified], [TenantId]) by that column, as the search compares it: an index on the column serves it, and the JSON copy is one write
        // behind. The page still reports the key the visitor asked for.
        DocumentColumn sort = requestedSort is DocumentColumn.JsonPath requestedPath && table.FindDuplicated(requestedPath.Path) is { } found
            ? !found.IsMetadataAlias
                ? new DocumentColumn.Duplicated(found.ColumnName)
                : table.MetadataColumns.FirstOrDefault(x => string.Equals(x.ColumnName, found.ColumnName, StringComparison.Ordinal)) is { } metadataColumn
                    ? new DocumentColumn.Metadata(metadataColumn.Column)
                    : requestedSort
            : requestedSort;

        // The sort column has to be in the select list even when the chooser hides it: the keyset cursor
        // is (sort value, id), and a cursor whose sort half was never read cannot page.
        List<DocumentColumn> queryColumns = [];

        foreach (DocumentColumnHeader header in visible)
        {
            if (header.Column is not DocumentColumn.Id)
            {
                queryColumns.Add(header.Column);
            }
        }

        var sortOrdinal = -1;

        if (sort is not DocumentColumn.Id)
        {
            sortOrdinal = queryColumns.FindIndex(x => x == sort);

            if (sortOrdinal < 0)
            {
                queryColumns.Add(sort);
                sortOrdinal = queryColumns.Count - 1;
            }
        }

        // The three columns behind the badges the table draws beside an id - deleted, tenant, subclass -
        // are selected whether or not a header shows them, for the same reason the sort column is: the
        // page needs the value, not the column. They are deliberately not in the default column set any
        // more (see DefaultColumns), and before this a collection whose chooser hid `mt_deleted` drew no
        // `deleted` badge on a row that was deleted - the list quietly stopped saying the one thing about
        // a row that it is not safe to leave out. Each is a physical column on the row already being
        // read: no join, no JSON traversal, and nothing appended before `sortOrdinal` is settled above.
        foreach (DocumentMetadataColumn badge in BadgeColumns)
        {
            if (!table.HasMetadata(badge))
            {
                continue;
            }

            var column = new DocumentColumn.Metadata(badge);

            if (!queryColumns.Contains(column))
            {
                queryColumns.Add(column);
            }
        }

        IReadOnlyDictionary<string, SearchMember> members = SearchMembers(context, indexes, predicates, resolved.TenantId is not null);
        SortMember? sortMember = sort is DocumentColumn.JsonPath jsonSort
            ? ResolveSortMember(context, indexes, predicates, jsonSort, direction, resolved.TenantId is not null)
            : null;

        IndexAdvice advice = IndexAdvisor.Evaluate(
            table, indexes, predicates, sort, tenantInScope: resolved.TenantId is not null, members: members, sortMember: sortMember, direction: direction);
        SearchVerdict verdict = BuildVerdict(parse, advice, predicates);
        IReadOnlyList<HypotheticalIndex> whatIf = context.DocumentType is { } mapping ? WhatIfIndexes(mapping, table, advice, sort, sortMember) : [];

        // A what-if plans the statement the page would run once the imagined index exists: a date member's index is on Marten's function, which an
        // inline cast cannot match, so the sort decides its form with the imagined index among the candidates. The "now" plan is then the function
        // form without the index, the pessimistic side.
        if (capture is not null && sortMember is { UseFunction: false } && sort is DocumentColumn.JsonPath whatIfSort
            && whatIf.FirstOrDefault(static x => x.Key == SortWhatIfKey) is { } imagined)
        {
            sortMember = ResolveSortMember(
                context, [.. indexes, new StoreIndex("hypothetical", imagined.Definition)], predicates, whatIfSort, direction, resolved.TenantId is not null) ?? sortMember;
        }

        var pageSize = DocumentListQuery.PageSizeOf(request.PageSize, options.Value.DefaultPageSize, options.Value.MaxPageSize);

        var query = new DocumentListQuery
        {
            Predicates = predicates,
            Sort = sort,
            Direction = direction,
            Cursor = request.UseOffsetPaging ? null : request.Cursor,
            Offset = request.UseOffsetPaging ? request.Offset : 0,
            // One more than the page, so "is there a next page" needs no second query.
            PageSize = pageSize + 1,
            IncludeDeleted = table.SoftDeleteEnabled ? request.Deleted : DeletedFilter.Exclude,
            TenantId = resolved.TenantId,
            Columns = queryColumns,
            MaxInlineValueBytes = options.Value.MaxInlineValueBytes,
            CommandTimeoutSeconds = CommandTimeoutSeconds,
        };

        DocumentCount estimate = await EstimateAsync(
                connection, table, resolved.TenantId, query.IncludeDeleted, cancellationToken)
            .ConfigureAwait(false);

        // Built before the verdict gate, and its refusals folded back into the verdict. A predicate the
        // collection cannot answer - `is:deleted` on a collection that is not soft-deleted, `tenant:` on a
        // single-tenant one, an `id:` that is not a GUID - used to throw out of here after the strip had
        // already been drawn green, and the page rendered an ArgumentException's text (parameter name and
        // all) beside a green badge. It is a grammar error like any other (W2-fix-2).
        if (!DocumentQueryBuilder.TryBuildList(table, query, out NpgsqlCommand? command, out DocumentQueryRefusal refusal, members, sortMember))
        {
            // Paging is not something anybody typed into the search box: an offset past the studio's cap,
            // or a cursor from a stale bookmark, belongs in the page's error region rather than as a red
            // badge on a search that is perfectly good.
            if (!refusal.IsFilter)
            {
                return DocumentPage.Failed(refusal.Message);
            }

            SearchVerdict refused = WithRefusal(verdict, refusal.Message);

            return new DocumentPage
            {
                Columns = visible,
                AvailableColumns = available,
                Estimate = estimate,
                Sql = string.Empty,
                Verdict = refused,
                DocumentClrType = context.ClrType,
                NamingPolicy = context.NamingPolicy,
                SortKey = DocumentColumnKeys.KeyFor(requestedSort),
                Direction = direction,
                State = DocumentListState.BlockedByVerdict,
                Suggestion = refused.Suggestion,
            };
        }

        await using (command)
        {
            // X2: a what-if takes the statement the page would run, and runs nothing.
            if (capture is not null)
            {
                return capture(command, whatIf);
            }

            try
            {
                DocumentPage page = await ReadPageAsync(
                        connection, command, table, context, request, verdict, estimate, visible, available,
                        queryColumns, requestedSort, direction, sortOrdinal, pageSize, cancellationToken)
                    .ConfigureAwait(false);

                return page with { WhatIf = whatIf };
            }
            catch (PostgresException typedFailure) when ((members.Count > 0 || sortMember is not null) && IsTypedValueFailure(typedFailure))
            {
                // A document holds a value that is not of its member's type, which the typed form cannot read where the text form can. The
                // failure is Postgres' and quotes the value, so it never reaches the page: the same read runs once as text, and says so.
            }
            catch (PostgresException unreadable) when (IsTypedValueFailure(unreadable))
            {
                return DocumentPage.Failed(UnreadableValueMessage(table, predicates), unreadable.SqlState);
            }
        }

        // A cursor that is not of the member's type fails the typed form, and the fall-back's sentence would blame a document: it is the address's
        // cursor that is unusable, and is answered as one is today. Checked only here, so a cursor Postgres would have read is never refused.
        if (UnusableCursor(request, sortMember) is { } unusable)
        {
            return DocumentPage.Failed(unusable);
        }

        SearchVerdict asText = WithTextFallback(verdict, members.Count > 0, sortMember is not null ? ((DocumentColumn.JsonPath) sort).Path : null);

        if (!DocumentQueryBuilder.TryBuildList(table, query, out NpgsqlCommand? textCommand, out DocumentQueryRefusal textRefusal))
        {
            return DocumentPage.Failed(textRefusal.Message);
        }

        await using (textCommand)
        {
            try
            {
                DocumentPage page = await ReadPageAsync(
                        connection, textCommand, table, context, request, asText, estimate, visible, available,
                        queryColumns, requestedSort, direction, sortOrdinal, pageSize, cancellationToken)
                    .ConfigureAwait(false);

                return page with { WhatIf = [] };
            }
            catch (PostgresException unreadable) when (IsTypedValueFailure(unreadable))
            {
                return DocumentPage.Failed(UnreadableValueMessage(table, predicates), unreadable.SqlState);
            }
        }
    }

    /// <summary>
    /// What the page says when a comparison met a stored value it cannot read as its type: the terms that cast, never Postgres' message, which
    /// quotes the value from whichever document it was reading (another tenant's, a deleted one's).
    /// </summary>
    /// <param name="table">The document table.</param>
    /// <param name="predicates">The search's terms.</param>
    internal static string UnreadableValueMessage(DocumentTableInfo table, IReadOnlyList<DocumentPredicate> predicates)
    {
        IReadOnlyList<DocumentPredicate.FieldCompare> terms = DocumentQueryBuilder.CastingTerms(table, predicates);

        return terms.Count switch
        {
            0 => UnreadableValueSentence,
            1 => UnreadableTermSentence(terms[0]),
            _ => UnreadableTermsSentence(terms),
        };
    }

    /// <summary>The sentence for one term that could not read a stored value.</summary>
    /// <param name="term">The term.</param>
    internal static string UnreadableTermSentence(DocumentPredicate.FieldCompare term)
    {
        ArgumentNullException.ThrowIfNull(term);

        var member = string.Join('.', term.Path);
        var kind = term.Value switch
        {
            SearchValue.Number => "a number",
            SearchValue.Timestamp => "a date and time",
            _ => "true or false",
        };

        return "A document holds a value of " + member + " that is not " + kind + ", so the term \"" + DescribePredicate(term)
            + "\" could not compare it and the search did not run. The value is not shown: Postgres may have read it in a document this page does not list. "
            + "To find such documents, match " + member + " as text (" + member + " ~ …), or leave the term out.";
    }

    /// <summary>The sentence for several terms, one of which could not read a stored value.</summary>
    /// <param name="terms">The casting terms.</param>
    internal static string UnreadableTermsSentence(IReadOnlyList<DocumentPredicate.FieldCompare> terms)
    {
        ArgumentNullException.ThrowIfNull(terms);

        return "A document holds a value that one of the terms " + string.Join(", ", terms.Select(static x => "\"" + DescribePredicate(x) + "\""))
            + " cannot read as the type it compares, so the search did not run. The value is not shown: Postgres may have read it in a document this page does not list. "
            + "Leave the terms out one at a time to find which one.";
    }

    /// <summary>The sentence for a stored value no term is known to have read.</summary>
    internal const string UnreadableValueSentence =
        "A document holds a value that this read could not convert to the type it compares, so it did not run. "
        + "The value is not shown: Postgres may have read it in a document this page does not list.";

    /// <summary>
    /// What the page says of a keyset cursor whose sort value is not of the typed sort member's type, or <see langword="null" /> when the page
    /// pages by offset, has no typed sort or its cursor converts.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="sortMember">The typed sort member, or <see langword="null" />.</param>
    internal static string? UnusableCursor(DocumentListRequest request, SortMember? sortMember) =>
        !request.UseOffsetPaging && sortMember is not null && request.Cursor?.SortValue is { } value
        && !DocumentQueryBuilder.TryConvert(sortMember.Locator.DbType, new SearchValue.Text(value), out _)
            ? DocumentQueryBuilder.CursorValueRefusal(value)
            : null;

    /// <summary>The SQLSTATEs of a value that is not of the type a typed form reads it as: invalid text, out of range, invalid datetime, field out of range.</summary>
    internal static bool IsTypedValueFailure(PostgresException exception) =>
        exception.SqlState is "22P02" or "22003" or "22007" or "22008";

    /// <summary>The sentence the page says when a typed form met a value that is not of its type.</summary>
    internal const string TextFallbackSentence =
        "A document holds a value that is not of its member's type, so this page compares and sorts members as text, as the studio did before.";

    /// <summary>
    /// The verdict of a page that fell back to the text form: a predicate chip `as text` when the search compared a member typed, and the sort chip red
    /// when the sort did. Amber never withholds a read.
    /// </summary>
    /// <param name="verdict">The verdict of the typed statement.</param>
    /// <param name="search">Whether the search compared a member in its own type.</param>
    /// <param name="sortPath">The path of the sort when it ordered by a member's typed value, or <see langword="null" />.</param>
    internal static SearchVerdict WithTextFallback(SearchVerdict verdict, bool search, IReadOnlyList<string>? sortPath)
    {
        ArgumentNullException.ThrowIfNull(verdict);

        List<SearchChip> chips = [.. verdict.Chips];
        int sortAt = chips.FindLastIndex(static x => x.Kind == SearchChipKind.Sort);

        if (sortPath is not null && sortAt >= 0)
        {
            chips[sortAt] = new SearchChip(
                SearchChipKind.Sort,
                "sort",
                IndexVerdictLevel.Red,
                TextFallbackSentence + " Sorting by " + string.Join('.', sortPath) + " as text reads and sorts the whole collection.",
                null);
        }

        if (search)
        {
            chips.Insert(
                sortAt >= 0 ? sortAt : chips.Count,
                new SearchChip(SearchChipKind.Predicate, "as text", IndexVerdictLevel.Amber, TextFallbackSentence, null));
        }

        IndexVerdictLevel worst = IndexVerdictLevel.Green;
        IndexVerdictLevel filterWorst = IndexVerdictLevel.Green;

        foreach (SearchChip chip in chips)
        {
            worst = chip.Level > worst ? chip.Level : worst;

            if (chip.Kind != SearchChipKind.Sort && chip.Level > filterWorst)
            {
                filterWorst = chip.Level;
            }
        }

        return verdict with { Level = worst, FilterLevel = filterWorst, Chips = chips };
    }

    /// <summary>
    /// The member a JSON-path sort orders by, as Marten compares it: what lets a computed index the store declares serve an ascending sort. It is
    /// <see langword="null" /> when the path goes through a collection or names no single member the mapping knows, when Marten's text for it is not a
    /// shape <see cref="MartenMemberLocator.Read" /> recognizes, or when the store duplicates the member (the sort then orders by the column).
    /// Runs no query and opens nothing: the options and the mapping only (hard rule 14).
    /// </summary>
    /// <param name="context">The collection.</param>
    /// <param name="indexes">The table's indexes, which decide whether a date member is written with Marten's function.</param>
    /// <param name="predicates">The search's terms.</param>
    /// <param name="sort">The sort.</param>
    /// <param name="direction">The direction: Marten's function is written only where an index serves an ascending order.</param>
    /// <param name="tenantInScope">Whether a tenant is in scope, so the statement tests <c>tenant_id</c>.</param>
    internal static SortMember? ResolveSortMember(
        CollectionContext context,
        IReadOnlyList<StoreIndex> indexes,
        IReadOnlyList<DocumentPredicate> predicates,
        DocumentColumn.JsonPath sort,
        SortDirection direction,
        bool tenantInScope = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(predicates);
        ArgumentNullException.ThrowIfNull(sort);

        DocumentTableInfo table = context.Table;

        if (context.DocumentType is not { } mapping || context.ClrType is not { } clrType || table.FindDuplicated(sort.Path) is not null
            || MartenJsonMembers.ResolveMembers(clrType, sort.Path, context.NamingPolicy) is not { } chain
            || MartenIndexDdl.Locator(mapping, chain) is not { } text
            || MartenMemberLocator.Read(text) is not { } locator
            || !locator.Keys.SequenceEqual(sort.Path))
        {
            return null;
        }

        bool useFunction = false;

        if (locator.FunctionName is not null && direction == SortDirection.Ascending)
        {
            bool testsTenantId = table.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined
                && (tenantInScope || predicates.Any(static x => x is DocumentPredicate.Tenant));
            List<JsonIndexCandidate> candidates = [.. indexes.Select(static x => new JsonIndexCandidate(x.Name, x.Definition, JsonIndexExpression.Predicate(x.Definition)))];
            JsonServing judged = JsonIndexServing.Judge(candidates, JsonIndexExpression.Normalize(locator.Sql(true)), JsonIndexUse.Range, testsTenantId, conditions: null);

            useFunction = judged.Serving is not null || judged.PartialOnly is not null;
        }

        return new SortMember(locator, useFunction, [.. chain]);
    }

    /// <summary>
    /// The members of the search the store's mapping declares, as Marten compares them (<see cref="MartenMemberLocator" />), keyed by
    /// <see cref="DocumentQueryBuilder.MemberKey" />: what lets a computed index the store declares (<c>Index(x =&gt; x.Email)</c>) serve the search.
    /// A path has no entry when it is duplicated (compared on its column), when it goes through a collection or names no single member the
    /// mapping knows, or when Marten's text for it is not a shape <see cref="MartenMemberLocator.Read" /> recognizes: it keeps the <c>#&gt;&gt;</c> form.
    /// Runs no query and opens nothing: the options and the mapping only (hard rule 14).
    /// </summary>
    /// <param name="context">The collection.</param>
    /// <param name="indexes">The table's indexes, which decide whether a date member is written with Marten's function.</param>
    /// <param name="predicates">The search's terms.</param>
    /// <param name="tenantInScope">Whether a tenant is in scope, so the statement tests <c>tenant_id</c> (a <c>tenant:</c> term does too): an index that leads with it then counts.</param>
    internal static IReadOnlyDictionary<string, SearchMember> SearchMembers(
        CollectionContext context,
        IReadOnlyList<StoreIndex> indexes,
        IReadOnlyList<DocumentPredicate> predicates,
        bool tenantInScope = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(predicates);

        Dictionary<string, SearchMember> found = new(StringComparer.Ordinal);

        if (context.DocumentType is not { } mapping || context.ClrType is not { } clrType)
        {
            return found;
        }

        DocumentTableInfo table = context.Table;
        bool testsTenantId = table.TenancyStyle == JasperFx.MultiTenancy.TenancyStyle.Conjoined
            && (tenantInScope || predicates.Any(static x => x is DocumentPredicate.Tenant));
        List<JsonIndexCandidate>? candidates = null;

        foreach (DocumentPredicate predicate in predicates)
        {
            IReadOnlyList<string>? path = predicate switch
            {
                DocumentPredicate.FieldCompare compare => compare.Path,
                DocumentPredicate.FieldLike like => like.Path,
                _ => null,
            };

            if (path is null || table.FindDuplicated(path) is not null || found.ContainsKey(DocumentQueryBuilder.MemberKey(path))
                || MartenJsonMembers.ResolveMembers(clrType, path, context.NamingPolicy) is not { } chain
                || MartenIndexDdl.Locator(mapping, chain) is not { } text
                || MartenMemberLocator.Read(text) is not { } locator
                || !locator.Keys.SequenceEqual(path))
            {
                // Marten's key is not the key the visitor typed (a Newtonsoft [JsonProperty] under another serializer): the search compares the key typed.
                continue;
            }

            bool useFunction = false;

            if (locator.FunctionName is not null)
            {
                candidates ??= [.. indexes.Select(static x => new JsonIndexCandidate(x.Name, x.Definition, JsonIndexExpression.Predicate(x.Definition)))];

                JsonServing judged = JsonIndexServing.Judge(
                    candidates, JsonIndexExpression.Normalize(locator.Sql(true)), JsonIndexUse.Equality, testsTenantId, conditions: null);

                useFunction = judged.Serving is not null || judged.PartialOnly is not null;
            }

            Type last = chain[^1] is System.Reflection.PropertyInfo property ? property.PropertyType : ((System.Reflection.FieldInfo) chain[^1]).FieldType;

            found[DocumentQueryBuilder.MemberKey(path)] = new SearchMember(locator, useFunction, Nullable.GetUnderlyingType(last) ?? last);
        }

        return found;
    }

    /// <summary>The key of the index a what-if imagines for the list's sort: <c>documents:sort</c> under Marten's origin prefix.</summary>
    private const string SortWhatIfKey = "marten:documents:sort";

    /// <summary>What the audit ring calls a what-if over a Documents list (X2).</summary>
    internal const string WhatIfAction = "DocumentsWhatIf";

    /// <summary>What a Documents what-if says of an index this list's advice does not offer.</summary>
    internal const string NotOfferedMessage =
        "Not compared: the studio imagines only the index Marten would create on a column this list's statement already reads.";

    /// <summary>
    /// X2: the index Marten would create for each of the advice's lines that declares one on a column the page's own statement
    /// reads - <c>Index(x =&gt; x.Member)</c> on a duplicated field, <c>IndexLastModified()</c>, <c>SoftDeletedWithIndex()</c> - as
    /// Marten writes it (<see cref="MartenIndexDdl" />). Never a <c>Duplicate</c> line: it adds a column, and the page reads a
    /// JSON path with <c>#&gt;&gt;</c>, which no index Marten declares serves (LINQ mode on Query plans Marten's own statement). Pure.
    /// </summary>
    internal static IReadOnlyList<HypotheticalIndex> WhatIfIndexes(
        IDocumentType mapping,
        DocumentTableInfo table,
        IndexAdvice advice,
        DocumentColumn sort,
        SortMember? sortMember = null)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(advice);

        List<HypotheticalIndex> found = [];

        for (int i = 0; i < advice.Predicates.Count; i++)
        {
            (DocumentPredicate predicate, IndexVerdict verdict) = (advice.Predicates[i].Predicate, advice.Predicates[i].Verdict);

            if (verdict.Level == IndexVerdictLevel.Green || verdict.Suggestion is not { } line)
            {
                continue;
            }

            string? definition = predicate switch
            {
                DocumentPredicate.FieldCompare compare when line.Contains(".Index(", StringComparison.Ordinal)
                    && table.FindDuplicated(compare.Path) is { IsMetadataAlias: false } duplicated
                    && DuplicatedMembers(mapping, duplicated.ColumnName) is { } members => MartenIndexDdl.Computed(mapping, members),
                DocumentPredicate.IsDeleted when line.Contains("SoftDeletedWithIndex()", StringComparison.Ordinal)
                    && table.MetadataColumnName(DocumentMetadataColumn.SoftDeletedAt) is { } deletedAt
                    && table.MetadataColumnName(DocumentMetadataColumn.IsSoftDeleted) is { } deleted => MartenIndexDdl.OnColumn(mapping, deletedAt, deleted),
                _ => null,
            };

            Add("filter " + i.ToString(CultureInfo.InvariantCulture), definition, line);
        }

        if (advice.Sort is { Level: not IndexVerdictLevel.Green, Suggestion: { } sortLine })
        {
            string? definition = sort switch
            {
                DocumentColumn.Metadata { Column: DocumentMetadataColumn.LastModified } when sortLine.Contains("IndexLastModified()", StringComparison.Ordinal)
                    && table.MetadataColumnName(DocumentMetadataColumn.LastModified) is { } column => MartenIndexDdl.OnColumn(mapping, column),
                DocumentColumn.Duplicated duplicated when DuplicatedMembers(mapping, duplicated.ColumnName) is { } members => MartenIndexDdl.Computed(mapping, members),
                DocumentColumn.JsonPath when sortMember is not null && sortLine.Contains(".Index(", StringComparison.Ordinal) => MartenIndexDdl.Computed(mapping, sortMember.Members),
                _ => null,
            };

            Add("sort", definition, sortLine);
        }

        return found;

        void Add(string key, string? definition, string line)
        {
            if (definition is not null && !found.Any(x => string.Equals(x.Definition, definition, StringComparison.Ordinal)))
            {
                found.Add(MartenIndexDdl.Index("documents:" + key, definition, line, table, duplicate: false));
            }
        }
    }

    /// <summary>The members of the duplicated field Marten stores in <paramref name="column" />, or <see langword="null" />.</summary>
    private static System.Reflection.MemberInfo[]? DuplicatedMembers(IDocumentType mapping, string column) =>
        DataStudio.Marten.Internal.MartenDuplicatedFields.Physical(mapping).FirstOrDefault(x => string.Equals(x.ColumnName, column, StringComparison.Ordinal))?.Members;

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <b>The plan's gate, the Query page's.</b> The advisor that offers these indexes is the one LINQ mode shows on the Query page,
    /// and its plan is asked as LINQ mode's is: <c>RunLinqQueries</c>, then the store policy and the write policy for the database as
    /// a whole, because a plan's estimates count every tenant's rows - refused before anything is read, and audited.
    /// </para>
    /// <para>
    /// <b>The page's own statement, composed again.</b> The list is built exactly as <see cref="ListAsync" /> builds it, from the
    /// same request, and planned twice, never run - and only an index <see cref="WhatIfIndexes" /> offers for it is imagined.
    /// </para>
    /// </remarks>
    public async Task<WhatIfResult> WhatIfAsync(
        StudioScope scope,
        string alias,
        DocumentListRequest request,
        HypotheticalIndex index,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(index);

        string target = QueryService.Target(alias + ": " + (string.IsNullOrWhiteSpace(request.Search) ? "(all)" : request.Search));
        StudioScope planScope = QueryService.SqlScope(scope);

        try
        {
            capabilities.Require(StudioCapability.RunLinqQueries);
        }
        catch (StudioCapabilityDeniedException denied)
        {
            audit.RecordCapabilityDenied(denied, WhatIfAction, target);
            return WhatIfResult.Refused(index,
                capabilities.ReadOnly ? DataStudio.Database.Services.Database.DatabaseRefusal.ReadOnly : DataStudio.Database.Services.Database.DatabaseRefusal.CapabilityOff,
                denied.Message);
        }

        if (!await authorization.IsAuthorizedAsync(planScope, capability: null, cancellationToken).ConfigureAwait(false)
            || !await authorization.IsAuthorizedAsync(planScope, nameof(StudioCapability.RunLinqQueries), cancellationToken).ConfigureAwait(false))
        {
            audit.RecordScopeDenied(planScope, options.Value.WriteAuthorizationPolicy ?? options.Value.StoreAuthorizationPolicy ?? "(none)",
                WhatIfAction, target, StudioCapability.RunLinqQueries);
            return WhatIfResult.Refused(index, DataStudio.Database.Services.Database.DatabaseRefusal.WritePolicy, LinqQueryService.PlanRefusedMessage);
        }

        NpgsqlCommand? statement = null;
        IReadOnlyList<HypotheticalIndex> offered = [];
        ResolvedScope resolved;

        try
        {
            resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            // The plan's gate asked again by the registered key and the database's own identity when the visitor spelled
            // either another way, as LINQ mode's plan asks it - and the what-if audited against that resource - so a policy
            // that compares names exactly is not passed by another spelling of them (D29, H1; INT-W1).
            StudioScope named = QueryService.SqlScope(StudioSourceResolver.Named(scope, resolved.Source, resolved.Target));

            if (named != planScope)
            {
                if (!await authorization.IsAuthorizedAsync(named, capability: null, cancellationToken).ConfigureAwait(false)
                    || !await authorization.IsAuthorizedAsync(named, nameof(StudioCapability.RunLinqQueries), cancellationToken).ConfigureAwait(false))
                {
                    audit.RecordScopeDenied(named, options.Value.WriteAuthorizationPolicy ?? options.Value.StoreAuthorizationPolicy ?? "(none)",
                        WhatIfAction, target, StudioCapability.RunLinqQueries);
                    return WhatIfResult.Refused(index, DataStudio.Database.Services.Database.DatabaseRefusal.WritePolicy, LinqQueryService.PlanRefusedMessage);
                }

                planScope = named;
            }

            await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

            if (await LoadContextAsync(resolved, connection, alias, cancellationToken).ConfigureAwait(false) is { } context)
            {
                await ListCoreAsync(resolved, connection, context, request with { RunAnyway = true }, cancellationToken, (built, indexes) =>
                {
                    // Kept past the list's own command, which is disposed when it returns: the text and a copy of every value.
                    statement = new NpgsqlCommand(built.CommandText);

                    foreach (NpgsqlParameter parameter in built.Parameters)
                    {
                        statement.Parameters.Add(parameter.Clone());
                    }

                    offered = indexes;
                    return DocumentPage.Failed(string.Empty);
                }).ConfigureAwait(false);
            }
        }
        catch (StudioNotAuthorizedException)
        {
            audit.RecordScopeDenied(scope, options.Value.StoreAuthorizationPolicy ?? "(none)", WhatIfAction, target);
            return WhatIfResult.Refused(index, DataStudio.Database.Services.Database.DatabaseRefusal.StorePolicy, "You are not authorized for this store, database or tenant.");
        }
        catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            return WhatIfResult.Refused(index, DataStudio.Database.Services.Database.DatabaseRefusal.Unavailable, StudioHostFailure.Words(exception, MartenText.Instance));
        }
        catch (Exception exception) when (exception is NpgsqlException or System.Net.Sockets.SocketException)
        {
            return WhatIfResult.NotCompared(index, "Not compared: the studio could not read this collection (" + exception.GetType().Name + ").");
        }

        await using NpgsqlCommand? owned = statement;

        if (owned is not { } built || !offered.Any(x => x.Same(index)))
        {
            audit.Record(WhatIfAction, target, StudioActionOutcome.Refused, NotOfferedMessage, StudioCapability.RunLinqQueries, planScope);
            return WhatIfResult.NotCompared(index, NotOfferedMessage);
        }

        int commandTimeout = CommandTimeoutSeconds + 5;
        HypotheticalIndexPlanner planner = new(async (connection, transaction, token) =>
        {
            // EXPLAIN, never ANALYZE: the page's statement is planned, not run.
            await using NpgsqlCommand explain = LinqQuerySql.Bind(LinqQuerySql.Explain(built.CommandText), built, connection, transaction, commandTimeout);
            await using NpgsqlDataReader reader = await explain.ExecuteReaderAsync(token).ConfigureAwait(false);

            return await reader.ReadAsync(token).ConfigureAwait(false) && !await reader.IsDBNullAsync(0, token).ConfigureAwait(false)
                ? reader.GetString(0)
                : null;
        });

        WhatIfResult result;

        try
        {
            result = WhatIfResult.From(index, await hypothetical.ReadAsync(MartenSourceDatabase.Of(resolved.Database), index, planner, cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            audit.Record(WhatIfAction, target, StudioActionOutcome.Failed, "cancelled", StudioCapability.RunLinqQueries, planScope);
            throw;
        }
        catch (PostgresException exception)
        {
            result = WhatIfResult.NotCompared(index, WhatIfResult.Failed(exception.SqlState), HypotheticalIndexState.Available);
        }
        catch (Exception exception) when (exception is NpgsqlException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            result = WhatIfResult.NotCompared(index, "Not compared: the what-if failed (" + exception.GetType().Name + ").");
        }

        audit.Record(WhatIfAction, target, result.Before is not null ? StudioActionOutcome.Succeeded : StudioActionOutcome.Failed, result.Outcome(), StudioCapability.RunLinqQueries, planScope);
        return result;
    }

    /// <summary>Runs the built list read, or withholds it because the filter's verdict is red.</summary>
    private async Task<DocumentPage> ReadPageAsync(
        NpgsqlConnection connection,
        NpgsqlCommand command,
        DocumentTableInfo table,
        CollectionContext context,
        DocumentListRequest request,
        SearchVerdict verdict,
        DocumentCount estimate,
        IReadOnlyList<DocumentColumnHeader> visible,
        IReadOnlyList<DocumentColumnHeader> available,
        List<DocumentColumn> queryColumns,
        DocumentColumn sort,
        SortDirection direction,
        int sortOrdinal,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var sql = command.CommandText;
        List<string> parameterNames = [];

        foreach (NpgsqlParameter parameter in command.Parameters)
        {
            parameterNames.Add("@" + parameter.ParameterName);
        }

        var shell = new DocumentPage
        {
            Columns = visible,
            AvailableColumns = available,
            Estimate = estimate,
            Sql = sql,
            ParameterNames = parameterNames,
            Verdict = verdict,
            DocumentClrType = context.ClrType,
            NamingPolicy = context.NamingPolicy,
            SortKey = DocumentColumnKeys.KeyFor(sort),
            Direction = direction,
        };

        if (verdict.FilterIsRed && !request.RunAnyway)
        {
            return shell with { State = DocumentListState.BlockedByVerdict, Suggestion = verdict.Suggestion };
        }

        command.Connection = connection;
        command.CommandTimeout = CommandTimeoutSeconds;

        List<DocumentRow> rows = [];

        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(ReadRow(reader, table, queryColumns, visible, sortOrdinal));
            }
        }

        var hasMore = rows.Count > pageSize;

        if (hasMore)
        {
            rows.RemoveRange(pageSize, rows.Count - pageSize);
        }

        DocumentKeysetCursor? next = null;

        if (!request.UseOffsetPaging && hasMore && rows.Count > 0)
        {
            DocumentRow last = rows[^1];
            next = new DocumentKeysetCursor(sort is DocumentColumn.Id ? null : last.SortValue, last.Id);
        }

        return shell with
        {
            Rows = rows,
            HasMore = hasMore,
            NextCursor = next,
            JsonSuggestions = SampleJsonKeys(rows),
            State = DocumentListState.Loaded,
        };
    }

    /// <summary>
    /// The number under the collection's title: the free estimate, or an exact count when there is no
    /// estimate to be had and the collection is small enough to pay for one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The exact count is scoped the way the list is, by tenant and by the soft-delete tri-state, so the
    /// header and the rows agree about what is being counted. It is never scoped by the <em>search</em>,
    /// and there is no request flag asking it to be — see the note on <see cref="DocumentListRequest"/>.
    /// </para>
    /// <para>
    /// A never-analysed table has no estimate at all — <c>reltuples</c> is <c>-1</c>, which is the state
    /// every freshly seeded collection is in — so the header pays for one <c>count(*)</c> rather than
    /// printing "~0 documents" over a page of rows. It pays for it only once the threshold probe says the
    /// collection is small enough to be worth it, and if the scan runs past the query timeout the answer
    /// stays unknown: the header says nothing rather than something false.
    /// </para>
    /// <para>
    /// <see cref="MartenOptions.ExactCountThreshold"/> governs the upgrade. Above it the header shows
    /// the estimate with <see cref="DocumentCount.IsExactRefused"/> set, which is a value the page renders
    /// and not a failure.
    /// </para>
    /// <para>
    /// <b>A tenant-scoped visitor is never shown the whole-table estimate of a conjoined collection.</b>
    /// <c>~24 documents</c> over a grid of twelve is the cardinality disclosure
    /// <see cref="CrossTenantEstimateNote"/> closed on the rail, and it changes answer the next time
    /// autovacuum runs. The rule here is one line: for that visitor the collection is treated exactly as
    /// one Postgres has never analysed, so <c>reltuples</c> is neither shown nor compared against the
    /// threshold, and the only number on offer is this tenant's own <c>count(*)</c> — which Marten makes
    /// index-backed by putting <c>tenant_id</c> first in a conjoined table's primary key, and which the
    /// whole-table probe still bounds. Above that bound the header says nothing and says why, and the
    /// "=" button answers in scope, as it does on the rail.
    /// </para>
    /// <para>
    /// <b>And a never-analysed table whose heap is already beyond
    /// <see cref="CountEstimator.MaxSpeculativePages"/> is declined before the probe.</b> That probe is
    /// bounded by <c>min(threshold, table)</c> and not by the threshold: a table with fewer rows than the
    /// threshold has to be read in full for the probe to find that out, so on a few-rows/huge-heap
    /// collection the probe reads the whole heap and the <c>count(*)</c> behind it reads it again. The
    /// rail declined that already; pressing "=" still pays for it, because a button somebody pressed is a
    /// different question from a page somebody opened.
    /// </para>
    /// </remarks>
    private async Task<DocumentCount> EstimateAsync(
        NpgsqlConnection connection,
        DocumentTableInfo table,
        string? tenantId,
        DeletedFilter deleted,
        CancellationToken cancellationToken)
    {
        var crossTenant = tenantId is not null && table.TenancyStyle == TenancyStyle.Conjoined;

        CountEstimator estimator = Counter();

        try
        {
            (DocumentCount estimate, var pages) = await estimator
                .EstimateWithPagesAsync(connection, table.Schema, table.Table, cancellationToken)
                .ConfigureAwait(false);

            if (crossTenant)
            {
                // Whatever reltuples said, it is every tenant's rows and this visitor is in one of them.
                // Dropping it here rather than returning early is what keeps the tenant's own count: the
                // path below is already scoped by tenant and by the soft-delete tri-state.
                estimate = DocumentCount.Unknown;
            }
            else if (!estimate.IsUnknown)
            {
                // An estimate is the answer, whatever its size: that is D8, and there is no longer a
                // request flag that can override it - see the note on DocumentListRequest.
                return estimate;
            }

            if (pages > CountEstimator.MaxSpeculativePages)
            {
                return DocumentCount.RefusedExact(DocumentCount.Unknown, 0, CountEstimator.LargeHeapNote);
            }

            DocumentCount counted = await CountWithinThresholdAsync(
                    estimator, connection, table, estimate, tenantId, deleted, cancellationToken)
                .ConfigureAwait(false);

            // A refusal above the threshold carries the threshold's own sentence, which is a true but
            // useless account of why a tenant-scoped visitor has no number: the reason they have none is
            // that the cheap answer is not theirs to see.
            if (crossTenant && counted.IsExactRefused)
            {
                return DocumentCount.RefusedExact(DocumentCount.Unknown, 0, CrossTenantEstimateNote);
            }

            // The probe that found the table too big read the whole table, soft-deleted rows and all: of a list that leaves some of them out, "more than" is
            // not known.
            return table.SoftDeleteEnabled && deleted != DeletedFilter.Include ? counted with { MoreThan = null } : counted;
        }
        catch (Exception exception) when (PostgresFailure.IsTimeout(exception))
        {
            // The table is certainly there and its size is simply not worth what it would cost to find
            // out: "unknown" rather than "could not be reached". The header draws nothing and the page
            // goes on working, rather than claiming the collection could not be read. Debug, because
            // that is the whole of it: a large table, and a header that says "?" about it.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio's count of '{Alias}' timed out", StudioLogValue.Cap(table.Alias));
            }

            return DocumentCount.Unknown;
        }
        catch (PostgresException exception)
        {
            logger.LogWarning(exception, "Data Studio could not count '{Alias}'", StudioLogValue.Cap(table.Alias));
            return DocumentCount.Unavailable;
        }
    }

    private static DocumentRow ReadRow(
        NpgsqlDataReader reader,
        DocumentTableInfo table,
        List<DocumentColumn> queryColumns,
        IReadOnlyList<DocumentColumnHeader> visible,
        int sortOrdinal)
    {
        // The builder's select list is always id, data, data_bytes, then the requested columns in order.
        const int FirstColumnOrdinal = 3;

        var id = DisplayValue(reader.IsDBNull(0) ? null : reader.GetValue(0)) ?? string.Empty;
        var json = reader.IsDBNull(1) ? null : reader.GetString(1);
        var bytes = reader.IsDBNull(2) ? 0L : Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture);

        var values = new object?[queryColumns.Count];

        for (var i = 0; i < queryColumns.Count; i++)
        {
            var ordinal = FirstColumnOrdinal + i;
            values[i] = reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal);
        }

        List<string?> cells = [];

        foreach (DocumentColumnHeader header in visible)
        {
            if (header.Column is DocumentColumn.Id)
            {
                cells.Add(id);
                continue;
            }

            var index = IndexOf(queryColumns, header.Column);
            cells.Add(index < 0 ? null : DisplayValue(values[index]));
        }

        return new DocumentRow
        {
            Id = id,
            Json = json,
            SizeBytes = bytes,
            Cells = cells,
            LastModified = Timestamp(Find(table, queryColumns, values, DocumentMetadataColumn.LastModified)),
            IsDeleted = Find(table, queryColumns, values, DocumentMetadataColumn.IsSoftDeleted) is true,
            TenantId = DisplayValue(Find(table, queryColumns, values, DocumentMetadataColumn.TenantId)),
            DocumentTypeAlias = DisplayValue(Find(table, queryColumns, values, DocumentMetadataColumn.DocumentType)),
            SortValue = sortOrdinal < 0 ? null : CursorValue(values[sortOrdinal]),
        };
    }

    private static object? Find(
        DocumentTableInfo table,
        List<DocumentColumn> queryColumns,
        object?[] values,
        DocumentMetadataColumn column)
    {
        if (!table.HasMetadata(column))
        {
            return null;
        }

        var index = IndexOf(queryColumns, new DocumentColumn.Metadata(column));
        return index < 0 ? null : values[index];
    }

    private static int IndexOf(List<DocumentColumn> columns, DocumentColumn column)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i] == column)
            {
                return i;
            }
        }

        return -1;
    }

    private static DateTimeOffset? Timestamp(object? value) => value switch
    {
        DateTimeOffset offset => offset,
        DateTime dateTime => new DateTimeOffset(DateTime.SpecifyKind(dateTime, DateTimeKind.Utc)),
        _ => null,
    };

    /// <summary>
    /// A value as the table shows it: invariant, never localised, and never a round-trip format where a
    /// friendlier one exists. Timestamps keep their offset because a row's time without one is a lie.
    /// </summary>
    internal static string? DisplayValue(object? value) => value switch
    {
        null or DBNull => null,
        string text => text,
        bool boolean => boolean ? "true" : "false",
        DateTimeOffset offset => offset.ToString("yyyy-MM-dd HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
        DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
        Guid guid => guid.ToString("D", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    /// <summary>
    /// A value as the keyset cursor carries it: round-trippable, because it is parsed back into the sort
    /// column's own type before it is bound to the next page's query.
    /// </summary>
    internal static string? CursorValue(object? value) => value switch
    {
        null or DBNull => null,
        DateTimeOffset offset => offset.ToString("O", CultureInfo.InvariantCulture),
        DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
        _ => DisplayValue(value),
    };

    /// <summary>
    /// The top-level JSON keys of the documents on this page, most frequent first.
    /// </summary>
    /// <remarks>
    /// Sampled from what was loaded rather than from the collection: reading every document to find out
    /// what properties exist is the query the studio is trying to help people avoid, and the page in front
    /// of the user is a perfectly good sample of the shape they are looking at.
    /// </remarks>
    internal static IReadOnlyList<JsonPropertySuggestion> SampleJsonKeys(IReadOnlyList<DocumentRow> rows)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);

        foreach (DocumentRow row in rows)
        {
            if (row.Json is null)
            {
                continue;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(row.Json, new JsonDocumentOptions { MaxDepth = 64 });

                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (JsonProperty property in document.RootElement.EnumerateObject())
                {
                    counts[property.Name] = counts.GetValueOrDefault(property.Name) + 1;
                }
            }
            catch (JsonException)
            {
                // A row whose data is not valid JSON is a real thing to find in a database somebody
                // migrated by hand. It contributes no suggestions and breaks nothing.
            }
        }

        return
        [
            .. counts
                .OrderByDescending(static x => x.Value)
                .ThenBy(static x => x.Key, StringComparer.Ordinal)
                .Take(MaxJsonSuggestions)
                .Select(static x => new JsonPropertySuggestion(x.Key, x.Value))
        ];
    }

    /// <summary>Turns the parse result and the advisor's verdicts into the chips the strip renders.</summary>
    internal static SearchVerdict BuildVerdict(
        SearchGrammarResult parse,
        IndexAdvice advice,
        IReadOnlyList<DocumentPredicate> predicates)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(advice);

        List<SearchChip> chips = [];
        var worst = IndexVerdictLevel.Green;
        var filterWorst = IndexVerdictLevel.Green;
        string? suggestion = null;

        foreach (PredicateVerdict verdict in advice.Predicates)
        {
            if (verdict.Verdict.Level > filterWorst)
            {
                filterWorst = verdict.Verdict.Level;
            }

            chips.Add(new SearchChip(
                SearchChipKind.Predicate,
                DescribePredicate(verdict.Predicate),
                verdict.Verdict.Level,
                verdict.Verdict.Reason,
                verdict.Verdict.Suggestion));

            if (verdict.Verdict.Level > worst)
            {
                worst = verdict.Verdict.Level;
            }

            suggestion ??= verdict.Verdict.Level == IndexVerdictLevel.Red ? verdict.Verdict.Suggestion : null;
        }

        foreach (SearchGrammarError error in parse.Errors)
        {
            chips.Add(new SearchChip(SearchChipKind.Error, error.Message, IndexVerdictLevel.Red, error.Message, null));
        }

        if (advice.Sort is { } sort)
        {
            chips.Add(new SearchChip(SearchChipKind.Sort, "sort", sort.Level, sort.Reason, sort.Suggestion));

            if (sort.Level > worst)
            {
                worst = sort.Level;
            }

            suggestion ??= sort.Level == IndexVerdictLevel.Red ? sort.Suggestion : null;
        }

        return new SearchVerdict
        {
            Level = parse.HasErrors ? IndexVerdictLevel.Red : worst,
            FilterLevel = parse.HasErrors ? IndexVerdictLevel.Red : filterWorst,
            Chips = chips,
            Errors = parse.Errors,
            Predicates = predicates,
            Suggestion = suggestion,
        };
    }

    /// <summary>
    /// Folds a builder refusal into the verdict, so it lands where every other thing the studio could not
    /// make sense of lands: as an error chip in the parse strip, with the rest of the verdict intact.
    /// </summary>
    /// <remarks>
    /// The position is the whole search text rather than a range, because the refusal is about the
    /// collection rather than about a character — <c>is:deleted</c> parses perfectly and is simply not
    /// something this collection can answer.
    /// </remarks>
    internal static SearchVerdict WithRefusal(SearchVerdict verdict, string message)
    {
        ArgumentNullException.ThrowIfNull(verdict);

        List<SearchChip> chips = [.. verdict.Chips, new SearchChip(
            SearchChipKind.Error, message, IndexVerdictLevel.Red, message, null)];

        List<SearchGrammarError> errors = [.. verdict.Errors, new SearchGrammarError(message, 0, 1)];

        return verdict with
        {
            Level = IndexVerdictLevel.Red,
            FilterLevel = IndexVerdictLevel.Red,
            Chips = chips,
            Errors = errors,
            Suggestion = verdict.Suggestion,
        };
    }

    /// <summary>One filter term, written back out in the grammar's own words.</summary>
    internal static string DescribePredicate(DocumentPredicate predicate) => predicate switch
    {
        DocumentPredicate.IdEquals id => "id:" + id.Id,
        DocumentPredicate.Tenant tenant => "tenant:" + tenant.TenantId,
        DocumentPredicate.IsDeleted deleted => deleted.Value ? "is:deleted" : "is:not-deleted",
        DocumentPredicate.SubclassIs subclass => "type:" + subclass.Alias,
        DocumentPredicate.Contains contains => "@> " + contains.Json,
        DocumentPredicate.FreeText free => "\"" + free.Text + "\"",
        DocumentPredicate.FieldLike like => string.Join('.', like.Path) + " ~ " + like.Text,
        DocumentPredicate.FieldCompare compare =>
            string.Join('.', compare.Path) + " " + OperatorText(compare.Operator) + " " + ValueText(compare.Value),
        _ => predicate.GetType().Name,
    };

    private static string OperatorText(ComparisonOperator op) => op switch
    {
        ComparisonOperator.NotEqual => "!=",
        ComparisonOperator.GreaterThan => ">",
        ComparisonOperator.GreaterThanOrEqual => ">=",
        ComparisonOperator.LessThan => "<",
        ComparisonOperator.LessThanOrEqual => "<=",
        _ => "=",
    };

    private static string ValueText(SearchValue value) => value switch
    {
        SearchValue.Text text => text.Value,
        SearchValue.Number number => number.Value.ToString(CultureInfo.InvariantCulture),
        SearchValue.Boolean boolean => boolean.Value ? "true" : "false",
        SearchValue.Timestamp timestamp => timestamp.Value.ToString("O", CultureInfo.InvariantCulture),
        _ => "null",
    };

    /// <summary>
    /// The order a collection opens in: the primary key, descending.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It used to be <c>mt_last_modified desc</c>, and that made opening a collection O(rows).</b>
    /// Marten declares no index on <c>mt_last_modified</c> — it is an opt-in
    /// (<c>Schema.For&lt;T&gt;().IndexLastModified()</c>) and almost nobody opts in — so the first page of
    /// every collection was a sequential scan plus a top-N sort. Measured through these services against
    /// the generated data set on 2026-09-14: 88 ms at 100 k documents, 784 ms at 1.2 M, against a 250 ms
    /// budget, and an offset page at the 10 000 cap cost a full second. Nothing about that is fixable in
    /// the query — the sort key has no index behind it, and the cap is not the protection it looks like
    /// because the sort happens before the offset does.
    /// </para>
    /// <para>
    /// <b>Why descending rather than ascending.</b> The primary key is indexed on every Marten table and a
    /// btree walks either way, so both directions cost the same; descending is chosen because it keeps the
    /// behaviour people had. Marten's default identity for a <c>Guid</c> is <c>SequentialGuidIdGeneration</c>
    /// (JasperFx's <c>SequentialGuid</c>), whose values increase with time, and every other generator it ships — HiLo, <c>Identity</c>,
    /// <c>Sequence</c> — is monotonic by construction. On all of them "highest id first" is "newest first",
    /// which is what <c>mt_last_modified desc</c> was being asked for. On a collection keyed by something
    /// arbitrary (a string key, a natural key) it is simply reverse key order, which is a stable, cheap,
    /// total order and no more arbitrary than the alternative.
    /// </para>
    /// <para>
    /// <c>mt_last_modified</c> is still available and still one click away in the column header; the sort
    /// verdict turns red for it and offers <c>IndexLastModified()</c>, which is the honest answer — the
    /// studio should not make that read the default on everybody's behalf.
    /// </para>
    /// </remarks>
    internal static DocumentColumn DefaultSort => DocumentColumn.ById;

    /// <summary>Descending, for the reason <see cref="DefaultSort"/> gives.</summary>
    internal static SortDirection DefaultDirection => SortDirection.Descending;

    /// <summary>
    /// The metadata columns a row's badges are read from. Selected on every list read, shown as a column
    /// only if the chooser asks for one.
    /// </summary>
    internal static readonly DocumentMetadataColumn[] BadgeColumns =
    [
        DocumentMetadataColumn.IsSoftDeleted,
        DocumentMetadataColumn.TenantId,
        DocumentMetadataColumn.DocumentType,
    ];

    /// <summary>Every column the chooser may offer for this table.</summary>
    internal static IReadOnlyList<DocumentColumnHeader> AvailableColumns(DocumentTableInfo table, bool registered)
    {
        List<DocumentColumnHeader> headers = [DocumentColumnKeys.HeaderFor(DocumentColumn.ById)];

        foreach (DocumentMetadataColumnInfo metadata in table.MetadataColumns)
        {
            headers.Add(DocumentColumnKeys.HeaderFor(new DocumentColumn.Metadata(metadata.Column)));
        }

        foreach (DuplicatedColumnInfo duplicated in table.DuplicatedColumns)
        {
            headers.Add(DocumentColumnKeys.HeaderFor(new DocumentColumn.Duplicated(duplicated.ColumnName)));
        }

        _ = registered;
        return headers;
    }

    private static List<DocumentColumnHeader> SelectColumns(
        DocumentTableInfo table,
        IReadOnlyList<string> keys,
        IReadOnlyList<DocumentColumnHeader> available,
        CollectionContext context)
    {
        if (keys.Count > 0)
        {
            // Resolved and capped in one place, because `?cols=` is a query string: see
            // DocumentColumnKeys.MaxColumns.
            return DocumentColumnKeys.ResolveAll(table, keys);
        }

        return DefaultColumns(available, context.IsRegistered);
    }

    /// <summary>
    /// The columns a collection opens with, out of everything <see cref="AvailableColumns" /> offers:
    /// the id, <c>mt_last_modified</c> where the store keeps it, and every physical duplicated field.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It used to be <em>every</em> column there is, and two of those earned their place on nobody's
    /// screen. <c>mt_dotnet_type</c> is the same string on every row of a non-hierarchy collection —
    /// 300 px of <c>DataStudio.Sample.Marten.Domain.Documents.Customer</c> repeated twenty-five times — and a
    /// hierarchy already says which subclass a row is in the badge beside its id, so it is not the
    /// default there either. <c>mt_version</c> is a GUID nobody reads at a glance. Between them they
    /// pushed the id column down to a width that truncated a GUID in the middle, which for sequential
    /// ids cut off exactly the part that differs.
    /// </para>
    /// <para>
    /// Neither is gone: both are still in the chooser, both are still honoured by a pasted
    /// <c>?cols=</c>, and a collection whose author wants them back gets a URL that says so. What
    /// changed is what a collection looks like before anyone has chosen anything.
    /// </para>
    /// <para>
    /// The row badges — deleted, tenant, subclass — do not come from this list. They are read off
    /// <c>mt_deleted</c>, <c>tenant_id</c> and <c>mt_doc_type</c>, which are selected whether or not a
    /// header shows them; see <see cref="BadgeColumns" /> and its use in <c>ListCoreAsync</c>.
    /// </para>
    /// </remarks>
    /// <param name="available">Every column the chooser may offer, in chooser order.</param>
    /// <param name="registered">
    /// Whether a mapping claims this table. An unregistered one gets no duplicated columns: they are only
    /// guesses about what somebody else's schema means (plan §3.2, "read-only always").
    /// </param>
    internal static List<DocumentColumnHeader> DefaultColumns(
        IReadOnlyList<DocumentColumnHeader> available,
        bool registered)
    {
        ArgumentNullException.ThrowIfNull(available);

        List<DocumentColumnHeader> defaults = [];

        foreach (DocumentColumnHeader header in available)
        {
            var wanted = header.Column switch
            {
                DocumentColumn.Id => true,
                DocumentColumn.Metadata metadata => metadata.Column == DocumentMetadataColumn.LastModified,
                DocumentColumn.Duplicated => registered,
                _ => false,
            };

            if (wanted)
            {
                defaults.Add(header);
            }
        }

        return defaults;
    }

    private static CollectionInfo RecentCollection() => new()
    {
        Alias = CollectionAliases.Recent,
        ClrTypeName = null,
        Schema = string.Empty,
        Table = string.Empty,
        Hue = CollectionColorizer.HueFor(CollectionAliases.Recent),
        Count = DocumentCount.Unavailable,
        IsRegistered = false,
    };

    private static CollectionInfo Describe(IDocumentType documentType, DocumentTableInfo table, DocumentCount count)
    {
        List<CollectionInfo> subclasses = [];

        foreach (SubClassMapping subclass in documentType.SubClasses)
        {
            subclasses.Add(new CollectionInfo
            {
                Alias = subclass.Alias,
                ClrTypeName = subclass.DocumentType.Name,
                FullTypeName = subclass.DocumentType.FullName,
                Schema = table.Schema,
                Table = table.Table,
                Hue = CollectionColorizer.HueFor(subclass.Alias),
                Count = DocumentCount.Unavailable,
                IsRegistered = true,
                IsSubclass = true,
                RootAlias = table.Alias,
                Flags = Flags(table, documentType),
                IdColumnType = table.IdColumnType,
                DuplicatedFieldCount = table.DuplicatedColumns.Count,
            });
        }

        subclasses.Sort(static (left, right) => string.CompareOrdinal(left.Alias, right.Alias));

        return new CollectionInfo
        {
            Alias = table.Alias,
            ClrTypeName = documentType.DocumentType.Name,
            FullTypeName = documentType.DocumentType.FullName,
            Schema = table.Schema,
            Table = table.Table,
            Hue = CollectionColorizer.HueFor(table.Alias),
            Count = count,
            IsRegistered = true,
            Flags = Flags(table, documentType),
            IdColumnType = table.IdColumnType,
            DuplicatedFieldCount = table.DuplicatedColumns.Count,
            SubCollections = subclasses,
        };
    }

    private static CollectionFlags Flags(DocumentTableInfo table, IDocumentType documentType) => new(
        table.SoftDeleteEnabled,
        table.TenancyStyle == TenancyStyle.Conjoined,
        documentType.UseOptimisticConcurrency,
        documentType.IsHierarchy());

    /// <summary>
    /// The <c>mt_doc_*</c> tables the database has that no visible mapping claims.
    /// </summary>
    /// <remarks>
    /// The table list comes from <c>information_schema</c> and never from
    /// <c>IMartenDatabase.DocumentTables()</c>, which is <c>AllObjects()</c> by another name and applies
    /// Marten's HiLo migration on the way (P2-fix B4; see
    /// <see cref="DocumentBrowseQueries.ListDocumentTablesAsync"/>).
    /// </remarks>
    private async Task<List<CollectionInfo>> DiscoverAsync(
        ResolvedScope resolved,
        NpgsqlConnection connection,
        IReadOnlyList<string> schemas,
        HashSet<string> knownTables,
        IReadOnlyDictionary<string, DocumentBrowseQueries.TableEstimate> estimates,
        Func<bool> budget,
        CancellationToken cancellationToken)
    {
        List<CollectionInfo> discovered = [];

        IReadOnlyList<DocumentBrowseQueries.DocumentTableName> tables;

        try
        {
            tables = await DocumentBrowseQueries
                .ListDocumentTablesAsync(connection, schemas, CommandTimeoutSeconds, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Data Studio could not list the document tables of the database");
            return discovered;
        }

        foreach (DocumentBrowseQueries.DocumentTableName name in tables)
        {
            if (knownTables.Contains(DocumentBrowseQueries.Key(name.Schema, name.Name)) ||
                string.Equals(name.Name, MartenCollectionAliases.DeadLetterTable, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            TableColumns physical = await columnCatalog
                .GetAsync(connection, name.Schema, name.Name, cancellationToken)
                .ConfigureAwait(false);

            if (!physical.Exists)
            {
                continue;
            }

            DocumentTableInfo table = DocumentTableInfo.FromDiscoveredTable(name.Schema, name.Name, physical.Columns);

            DocumentCount count = await CountForRailAsync(
                    connection, estimates, table, resolved.TenantId, budget, cancellationToken)
                .ConfigureAwait(false);

            discovered.Add(new CollectionInfo
            {
                Alias = table.Alias,
                ClrTypeName = null,
                Schema = table.Schema,
                Table = table.Table,
                Hue = CollectionColorizer.HueFor(table.Alias),
                Count = count,
                IsRegistered = false,
                Flags = new CollectionFlags(
                    table.SoftDeleteEnabled,
                    table.TenancyStyle == TenancyStyle.Conjoined,
                    OptimisticConcurrency: false,
                    Hierarchy: table.HasMetadata(DocumentMetadataColumn.DocumentType)),
                IdColumnType = table.IdColumnType,
                DuplicatedFieldCount = table.DuplicatedColumns.Count,
            });
        }

        discovered.Sort(static (left, right) => string.CompareOrdinal(left.Alias, right.Alias));

        return discovered;
    }

    /// <summary>
    /// The rail's count for one table: the grouped estimate, or a bounded guess for a table Postgres has
    /// never analysed — and nothing at all on a conjoined collection the visitor is scoped into.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>reltuples</c> is <c>-1</c> until the first <c>ANALYZE</c>, which is exactly the state a freshly
    /// seeded demo database, a <c>pg_restore</c>d one and a store with autovacuum turned off are all in —
    /// and "~0" beside a collection that visibly has rows in it is worse than a round trip. <b>Three
    /// separate bounds</b> keep that round trip from becoming the denial of service D8 exists to prevent,
    /// because each of them alone leaves a hole the other two close:
    /// </para>
    /// <para>
    /// <b>1. <see cref="MaxExactCountsPerRail"/></b> bounds how many tables are paid for. It is not enough
    /// on its own: twenty-five never-analysed collections of ten million rows each are twenty-five
    /// sequential scans, inside the budget, on every load of the documents page — and the rail is loaded
    /// per circuit rather than through the snapshot cache.
    /// <b>2. <see cref="MartenOptions.ExactCountThreshold"/></b> bounds what each one may cost, asked
    /// through <c>select 1 … offset N limit 1</c>, whose work is the threshold and not the collection.
    /// <b>3. <see cref="CountEstimator.MaxSpeculativePages"/></b> is the guard for what the probe cannot see: a table of
    /// very large documents can be gigabytes of heap and still hold fewer rows than the threshold, so
    /// <c>relpages</c> — which costs nothing, being in the same <c>pg_class</c> row — declines it first.
    /// Every statement this method issues also carries <see cref="RailSpeculativeTimeoutSeconds"/> rather
    /// than the host's whole <c>QueryTimeout</c>, because a rail is navigation and navigation has a much
    /// shorter patience than a query somebody typed.
    /// </para>
    /// <para>
    /// <b>The conjoined case answers nothing, on purpose.</b> The badge used to be whole-table
    /// <c>reltuples</c> when there was one and <em>this tenant's</em> exact count when there was not — so a
    /// visitor scoped to one tenant saw "3" beside a collection, and "~1,200" beside the same collection
    /// after autovacuum next ran. That is two different questions under one number, and the second of them
    /// is a cardinality disclosure about tenants the visitor is not scoped to. D8 says an estimate is a
    /// whole-table number; a visitor who is not looking at the whole table therefore gets
    /// <see cref="DocumentCount.Unknown"/>, and the "=" button answers exactly and in scope on demand.
    /// </para>
    /// </remarks>
    private async Task<DocumentCount> CountForRailAsync(
        NpgsqlConnection connection,
        IReadOnlyDictionary<string, DocumentBrowseQueries.TableEstimate> estimates,
        DocumentTableInfo table,
        string? tenantId,
        Func<bool> budget,
        CancellationToken cancellationToken)
    {
        if (!estimates.TryGetValue(DocumentBrowseQueries.Key(table.Schema, table.Table), out var estimate))
        {
            return DocumentCount.Unavailable;
        }

        // Before anything is read: a tenant-scoped visitor is not owed a whole-table number, and must not
        // be given one that changes meaning the next time autovacuum runs. See the remarks.
        if (tenantId is not null && table.TenancyStyle == TenancyStyle.Conjoined)
        {
            return DocumentCount.RefusedExact(DocumentCount.Unknown, 0, CrossTenantEstimateNote);
        }

        // The estimate stands whenever there is one: reltuples describes the whole table and nothing
        // narrower, and D8 is that the rail costs one cheap query rather than one sequential scan per
        // collection. Only a table Postgres has never looked at is worth paying anything for.
        if (!estimate.NeverAnalysed)
        {
            return DocumentCount.Estimate(estimate.Rows);
        }

        if (estimate.Pages > CountEstimator.MaxSpeculativePages)
        {
            return DocumentCount.RefusedExact(DocumentCount.Unknown, 0, CountEstimator.LargeHeapNote);
        }

        if (!budget())
        {
            // Not "zero documents": the table is there and nobody has measured it. The badge draws nothing
            // rather than a number the rest of the page would contradict.
            return DocumentCount.Unknown;
        }

        CountEstimator estimator = Counter(RailSpeculativeTimeoutSeconds);

        try
        {
            // No tenant: a conjoined collection never reaches here, and on every other kind there is no
            // tenant column to filter by.
            return await CountWithinThresholdAsync(
                    estimator,
                    connection,
                    table,
                    DocumentCount.Unknown,
                    tenantId: null,
                    DeletedFilter.Include,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (PostgresFailure.IsTimeout(exception))
        {
            // The rail's own short patience ran out. The table is certainly there and nobody has measured
            // it, which is "unknown" - and a rail that failed because one collection is slow would be a
            // rail that fails on exactly the store this budget exists for. A speculative count running out
            // of a two-second budget is the budget working, so it is Debug.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio's rail count of '{Alias}' timed out", StudioLogValue.Cap(table.Alias));
            }

            return DocumentCount.Unknown;
        }
        catch (PostgresException exception)
        {
            logger.LogWarning(exception, "Data Studio could not count '{Alias}'", StudioLogValue.Cap(table.Alias));
            return DocumentCount.Unavailable;
        }
    }

    private IEnumerable<IDocumentType> VisibleDocumentTypes(IDocumentStore store) =>
        VisibleDocumentTypesOf(store, options.Value.IsDocumentTypeVisible);

    /// <summary>
    /// The registered document types a visitor may see: Marten's own bookkeeping and every type <paramref name="visible" /> refuses
    /// left out. The one copy of the gate, shared with the shape check (1.2-SHAPE).
    /// </summary>
    /// <param name="store">The store.</param>
    /// <param name="visible"><c>MartenOptions.IsDocumentTypeVisible</c>, or <see langword="null" /> for all.</param>
    internal static IEnumerable<IDocumentType> VisibleDocumentTypesOf(IDocumentStore store, Func<Type, bool>? visible)
    {
        foreach (IDocumentType documentType in store.Options.AllKnownDocumentTypes())
        {
            // Marten's own bookkeeping is not one of this application's collections, and the browser's
            // capabilities are not the ones that answer for it - see CollectionAliases.
            if (CollectionAliases.IsStoreInfrastructure(documentType.DocumentType))
            {
                continue;
            }

            if (visible is null || visible(documentType.DocumentType))
            {
                yield return documentType;
            }
        }
    }

    /// <summary>
    /// Every table a mapping claims — hidden types and Marten's own bookkeeping included.
    /// </summary>
    /// <remarks>
    /// <b>This is the visibility gate, not a display filter (P2-fix B3).</b> Discovery offers every
    /// <c>mt_doc_*</c> table that no known mapping claims; building "known" out of the <em>visible</em>
    /// mappings therefore handed a hidden type's table straight back in the Discovered band, where it had a
    /// row count, a list and a detail page. <c>IsDocumentTypeVisible</c> is documented as a gate a host sets
    /// to keep data off this screen, so the set of tables discovery must skip is the set of tables Marten
    /// knows about at all.
    /// </remarks>
    private static HashSet<string> ClaimedTables(IDocumentStore store)
    {
        HashSet<string> tables = new(StringComparer.OrdinalIgnoreCase);

        foreach (IDocumentType documentType in store.Options.AllKnownDocumentTypes())
        {
            tables.Add(DocumentBrowseQueries.Key(documentType.TableName.Schema, documentType.TableName.Name));
        }

        return tables;
    }

    /// <summary>
    /// Whether a table belongs to a mapping this visitor may not see, or to Marten's own bookkeeping.
    /// </summary>
    /// <remarks>
    /// The other half of <see cref="ClaimedTables"/>: discovery skips these, and
    /// <see cref="LoadContextAsync"/> refuses to open one by name. Without the second half, hiding a type
    /// only hid it from the rail — <c>/marten/documents/customer</c> typed into the address bar still fell
    /// through to the discovered-table branch and read the very same rows.
    /// </remarks>
    private bool IsHiddenOrInfrastructure(IDocumentStore store, string schema, string table)
    {
        if (string.Equals(table, MartenCollectionAliases.DeadLetterTable, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        Func<Type, bool>? visible = options.Value.IsDocumentTypeVisible;

        foreach (IDocumentType documentType in store.Options.AllKnownDocumentTypes())
        {
            if (!string.Equals(documentType.TableName.Name, table, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(documentType.TableName.Schema, schema, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return CollectionAliases.IsStoreInfrastructure(documentType.DocumentType) ||
                   (visible is not null && !visible(documentType.DocumentType));
        }

        return false;
    }

    /// <summary>
    /// The schemas this store owns, from <c>StoreOptions</c>.
    /// </summary>
    /// <remarks>
    /// Never <c>IMartenDatabase.AllSchemaNames()</c>, which is <c>AllObjects()</c> and applies Marten's
    /// HiLo migration on the way through. <c>SchemaDeclarationReader</c> reads the same mappings without
    /// touching the database, and keeps its own fallback for a store whose configuration will not build.
    /// </remarks>
    private static HashSet<string> SchemaNames(IDocumentStore store) =>
        new(DataStudio.Marten.Services.Schema.SchemaDeclarationReader.SchemaNames(store.Options), StringComparer.Ordinal);

    /// <summary>
    /// Everything one collection is, resolved once per call: its table as the database really has it, the
    /// mapping behind it when there is one, and the subclass filter when the alias names a subclass.
    /// </summary>
    internal sealed record CollectionContext(
        DocumentTableInfo Table,
        IDocumentType? DocumentType,
        Type? ClrType,
        string? SubclassAlias,
        bool IsRegistered,
        JsonNamingPolicy? NamingPolicy);

    private async Task<CollectionContext?> LoadContextAsync(
        ResolvedScope resolved,
        NpgsqlConnection connection,
        string alias,
        CancellationToken cancellationToken)
    {
        JsonNamingPolicy? namingPolicy = NamingPolicyFor(resolved.Store);

        foreach (IDocumentType documentType in VisibleDocumentTypes(resolved.Store))
        {
            var isRoot = string.Equals(documentType.Alias, alias, StringComparison.OrdinalIgnoreCase);
            SubClassMapping? matched = null;

            if (!isRoot)
            {
                foreach (SubClassMapping subclass in documentType.SubClasses)
                {
                    if (string.Equals(subclass.Alias, alias, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = subclass;
                        break;
                    }
                }
            }

            if (!isRoot && matched is null)
            {
                continue;
            }

            DocumentTableInfo table = DocumentTableInfo.FromDocumentType(documentType);

            TableColumns physical = await columnCatalog
                .GetAsync(connection, table.Schema, table.Table, cancellationToken)
                .ConfigureAwait(false);

            table = table.WithPhysicalColumns(physical);

            return new CollectionContext(
                table,
                documentType,
                matched?.DocumentType ?? documentType.DocumentType,
                matched?.Alias,
                IsRegistered: true,
                namingPolicy);
        }

        // Not a mapped type the visitor may see. It may still be a table the database has and StoreOptions
        // does not - but a table that belongs to a mapping this visitor may not see is refused here rather
        // than falling through to the discovered branch, which would read the very rows
        // IsDocumentTypeVisible was set to hide (P2-fix B3).
        IReadOnlyList<DocumentBrowseQueries.DocumentTableName> tables = await DocumentBrowseQueries
            .ListDocumentTablesAsync(connection, [.. SchemaNames(resolved.Store)], CommandTimeoutSeconds, cancellationToken)
            .ConfigureAwait(false);

        foreach (DocumentBrowseQueries.DocumentTableName name in tables)
        {
            if (!string.Equals(name.Alias, alias, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (IsHiddenOrInfrastructure(resolved.Store, name.Schema, name.Name))
            {
                return null;
            }

            TableColumns physical = await columnCatalog
                .GetAsync(connection, name.Schema, name.Name, cancellationToken)
                .ConfigureAwait(false);

            if (!physical.Exists)
            {
                return null;
            }

            return new CollectionContext(
                DocumentTableInfo.FromDiscoveredTable(name.Schema, name.Name, physical.Columns),
                DocumentType: null,
                ClrType: null,
                SubclassAlias: null,
                IsRegistered: false,
                namingPolicy);
        }

        return null;
    }

    /// <summary>
    /// The serializer's casing as a <see cref="JsonNamingPolicy"/>, so the JSON viewer can turn a JSON key
    /// back into the CLR member a Marten LINQ path needs.
    /// </summary>
    /// <remarks>
    /// Read from <c>store.Options.Serializer().Casing</c> rather than assumed: Marten's default is
    /// <c>Casing.Default</c>, which writes the CLR names verbatim, and a viewer that assumed camel case
    /// would fail to find every property of a store that took the default.
    /// </remarks>
    internal static JsonNamingPolicy? NamingPolicyFor(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        try
        {
            return store.Options.Serializer().Casing switch
            {
                Casing.CamelCase => JsonNamingPolicy.CamelCase,
                Casing.SnakeCase => JsonNamingPolicy.SnakeCaseLower,
                _ => null,
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    internal static DocumentPage FromPostgres(PostgresException exception)
    {
        // 57014 is statement_timeout. It is the one failure the studio can give useful advice about,
        // because it means the filter did exactly what the index verdict warned it would.
        if (string.Equals(exception.SqlState, "57014", StringComparison.Ordinal))
        {
            return DocumentPage.Failed(
                "This read ran past the studio's query timeout. Narrow the filter, or add an index for it.",
                exception.SqlState);
        }

        // Postgres' text for a value it could not convert quotes that value, from whichever document it was reading: never the page's.
        if (IsTypedValueFailure(exception))
        {
            return DocumentPage.Failed(UnreadableValueSentence, exception.SqlState);
        }

        return DocumentPage.Failed($"{exception.SqlState}: {exception.MessageText}", exception.SqlState);
    }

    /// <summary>What a region of the documents browser says of a read that failed for a reason nobody expected, which event 9239 has.</summary>
    private string Failed(Exception exception, StudioScope scope, string action) =>
        Describe(exception, PostgresFailure.LoggedWords(exception, MartenText.Instance, logger, throttle, action, scope.StoreKey, scope.DatabaseId));

    /// <summary>The sentence over <paramref name="words" />: a refusal by its SQLSTATE and Postgres' text, but for a value it could not convert, which that text quotes.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="words">What may be said of it (<see cref="PostgresFailure.Words" />).</param>
    internal static string Describe(Exception exception, string words) => exception switch
    {
        PostgresException postgres when IsTypedValueFailure(postgres) => UnreadableValueSentence,
        PostgresException postgres => $"{postgres.SqlState}: {postgres.MessageText}",
        NpgsqlException => "The database could not be reached: " + words,
        _ => StudioHostFailure.AsLine(words),
    };
}
