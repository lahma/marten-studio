using System.Text.Json;

using Fisher.Storage;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Documents;
using DataStudio.StoreKit.Services.Query;
using DataStudio.StoreKit.Services.Settings;

namespace DataStudio.Fisher.Services.Documents;

/// <summary>
/// Everything the documents browser reads of a Fisher store: the collections' rail, a count, one page of a collection, one document, what it points at, and the probes by id (D54: every read is the
/// studio's own statement on the SQLite module's guarded read-only connection, never a Fisher session).
/// </summary>
/// <remarks>
/// <para>
/// <b>What the options declare, against what the file has.</b> A collection is a mapping of the store's options (<c>AllMappings</c>, which registers nothing) and its table, settled against the
/// columns the file holds (<see cref="FisherSchema" />): a table the file lacks is "not created" and no statement is built over it.
/// </para>
/// <para>
/// <b>A conjoined table is keyed by tenant (N6).</b> A read of one document with no tenant selected finds the row's tenants first and asks which one when there are several: the builder's own
/// <see cref="InvalidOperationException" /> never reaches a visitor.
/// </para>
/// <para>
/// <b>The list has no search yet</b> (decision O12): a search typed into the box is answered with a sentence that says so, and never with rows that ignore it.
/// </para>
/// </remarks>
internal sealed partial class FisherDocumentDataService : IDocumentDataService
{
    /// <summary>How many never-analysed tables the rail will pay a bounded count for.</summary>
    private const int MaxExactCountsPerRail = 25;

    /// <summary>How many collections the "search other collections for this id" action probes.</summary>
    private const int MaxIdProbes = 25;

    /// <summary>How many subclasses of a hierarchy the rail lists.</summary>
    private const int MaxSubclasses = 50;

    /// <summary>How many JSON keys the column chooser offers from a sampled page.</summary>
    private const int MaxJsonSuggestions = 50;

    private readonly FisherScope scope;
    private readonly FisherReadSession reads;
    private readonly IStoreSettings settings;
    private readonly StudioAuthorization authorization;
    private readonly ILogger<FisherDocumentDataService> logger;

    /// <param name="scope">Resolves a scope to the store and the file.</param>
    /// <param name="reads">The guarded read-only connection.</param>
    /// <param name="settings">The module's settings: the page sizes, the inline cap and the exact-count threshold.</param>
    /// <param name="authorization">The store policy, asked about each tenant a probe finds.</param>
    /// <param name="logger">Receives what a read could not do, at Debug.</param>
    public FisherDocumentDataService(FisherScope scope, FisherReadSession reads, IStoreSettings settings, StudioAuthorization authorization, ILogger<FisherDocumentDataService> logger)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(logger);

        this.scope = scope;
        this.reads = reads;
        this.settings = settings;
        this.authorization = authorization;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<CollectionRail> GetCollectionsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(resolved, (connection, schema) => Rail(connection, resolved, schema), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "list the collections of", scope.StoreKey);

            return CollectionRail.Failed(Describe(exception));
        }
    }

    private CollectionRail Rail(SqliteConnection connection, FisherResolvedScope resolved, FisherSchema schema)
    {
        IReadOnlyDictionary<string, long> estimates = FisherEstimateQueries.Read(connection);
        ExactBudget budget = new(MaxExactCountsPerRail);
        List<CollectionInfo> registered = [];

        foreach (DocumentMapping mapping in FisherCollections.Mappings(resolved.Store))
        {
            FisherCollection root = FisherCollections.Root(resolved.Store, schema, mapping);
            List<CollectionInfo> subclasses = [];

            if (root.IsHierarchy && FisherDocumentQueries.BuildSubclasses(root.Table, MaxSubclasses) is { } statement)
            {
                foreach (string docType in FisherReads.Rows(connection, statement, static x => x.Text("doc_type")!).Where(x => !string.Equals(x, root.Alias, StringComparison.Ordinal)))
                {
                    subclasses.Add(Describe(FisherCollections.Subclass(root, docType), DocumentCount.Unknown, [], root.Alias));
                }
            }

            DocumentCount count = Count(connection, root, resolved.TenantId, FisherDeletedFilter.Include, estimates, budget);
            registered.Add(Describe(root, count, subclasses, null));
        }

        return new CollectionRail(
        [
            new CollectionGroup(CollectionGroupKind.Recent, "Recent", [RecentCollection()]),
            new CollectionGroup(CollectionGroupKind.Documents, "Documents", registered),
        ]);
    }

    /// <inheritdoc />
    public async Task<DocumentCount> CountExactAsync(StudioScope scope, string alias, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    FisherCollection? collection = Find(connection, resolved, schema, alias);

                    if (collection is null || !collection.Table.Created)
                    {
                        return DocumentCount.Unavailable;
                    }

                    // The deleted rows are counted: the number replaces an estimate of the whole table, and the two sit in the same badge.
                    IReadOnlyDictionary<string, long> estimates = FisherEstimateQueries.Read(connection);

                    return BoundedCount(connection, collection, resolved.TenantId, FisherDeletedFilter.Include, EstimateOf(collection, resolved.TenantId, estimates));
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudioSourceTimeoutException)
        {
            // The collection is certainly there and measuring it costs more than the host allows a statement to take: unknown, not unreachable.
            return DocumentCount.Unknown;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "count exactly", alias);

            return DocumentCount.Unavailable;
        }
    }

    /// <inheritdoc />
    public async Task<RecentDocuments> ListRecentAsync(StudioScope scope, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    List<KeyValuePair<string, FisherTableInfo>> tables = [];

                    foreach (DocumentMapping mapping in FisherCollections.Mappings(resolved.Store))
                    {
                        FisherTableInfo table = schema.Document(mapping.Alias);

                        if (table.HasAll("id", "last_modified"))
                        {
                            tables.Add(new KeyValuePair<string, FisherTableInfo>(mapping.Alias, table));
                        }
                    }

                    FisherStatement? statement = FisherDocumentQueries.BuildRecent(tables, resolved.TenantId, Math.Clamp(limit, 1, 100), Math.Clamp(limit, 1, 200));

                    if (statement is null)
                    {
                        return RecentDocuments.None;
                    }

                    List<RecentDocument> recent = FisherReads.Rows(
                        connection,
                        statement,
                        static x => new RecentDocument(x.Text("alias") ?? string.Empty, x.Text("id") ?? string.Empty, x.Moment("last_modified") ?? default, CollectionColorizer.HueFor(x.Text("alias")), x.Text("tenant_id")));

                    return RecentDocuments.From(recent);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudioSourceTimeoutException)
        {
            // The read ran past the query timeout: a fact about the store (a collection with no index on last_modified), which the region says.
            return RecentDocuments.TooLarge(FisherStoreText.Instance);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The recent region is one region of a page: a file that has drifted must lose it, not the documents browser.
            Debug(exception, "read the recent documents of", scope.StoreKey);

            return RecentDocuments.Failed(Describe(exception));
        }
    }

    /// <inheritdoc />
    public async Task<DocumentPage> ListAsync(StudioScope scope, string alias, DocumentListRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(resolved, (connection, schema) => List(connection, resolved, schema, alias, request), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "list", alias);

            return DocumentPage.Failed(Describe(exception));
        }
    }

    private DocumentPage List(SqliteConnection connection, FisherResolvedScope resolved, FisherSchema schema, string alias, DocumentListRequest request)
    {
        FisherCollection? collection = Find(connection, resolved, schema, alias);

        if (collection is null)
        {
            return DocumentPage.Failed(FisherWords.NoCollection(StudioLogValue.Cap(alias) ?? string.Empty));
        }

        IReadOnlyList<DocumentColumnHeader> available = AvailableColumns(collection);
        List<DocumentColumnHeader> visible = request.ColumnKeys.Count > 0 ? DocumentColumnKeys.ResolveAll(collection, request.ColumnKeys) : DefaultColumns(available);
        visible.RemoveAll(static x => x.Column is DocumentColumn.JsonPath path && FisherDocumentQueries.JsonPath(path.Path) is null);

        DocumentColumn sort = DocumentColumnKeys.Resolve(collection, request.SortKey) ?? DocumentColumn.ById;

        if (sort is DocumentColumn.JsonPath sortPath && FisherDocumentQueries.JsonPath(sortPath.Path) is null)
        {
            sort = DocumentColumn.ById;
        }

        SortDirection direction = request.SortKey is null ? SortDirection.Descending : request.Direction;

        DocumentPage shell = new()
        {
            Columns = visible,
            AvailableColumns = available,
            DocumentClrType = collection.Mapping.DocumentType,
            SortKey = DocumentColumnKeys.KeyFor(sort),
            Direction = direction,
        };

        if (!collection.Table.Created)
        {
            return shell with { State = DocumentListState.NotCreated, Error = FisherWords.CollectionNotCreated(StudioLogValue.Cap(collection.Alias) ?? string.Empty, collection.Table.Name) };
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            return shell with { State = DocumentListState.Failed, Error = FisherWords.SearchNotAvailable };
        }

        if (request.UseOffsetPaging && request.Offset > DocumentLimits.MaxOffset)
        {
            return shell with { State = DocumentListState.Failed, Error = FisherWords.OffsetTooLarge(DocumentLimits.MaxOffset) };
        }

        int pageSize = Math.Clamp(request.PageSize <= 0 ? settings.DefaultPageSize : request.PageSize, 1, Math.Min(settings.MaxPageSize, DocumentListQuery.MaxPageSize - 1));
        FisherDeletedFilter deleted = collection.IsSoftDeleted ? ToFisher(request.Deleted) : FisherDeletedFilter.Hide;

        // The cells follow the physical columns and then the JSON properties, which is the order the builder reads them in: each visible header knows where its cell is.
        List<string> columns = [];
        List<IReadOnlyList<string>> jsonPaths = [];

        foreach (DocumentColumnHeader header in visible)
        {
            switch (header.Column)
            {
                case DocumentColumn.Metadata metadata:
                    columns.Add(FisherCollection.ColumnOf(metadata.Column));
                    break;
                case DocumentColumn.Duplicated duplicated:
                    columns.Add(duplicated.ColumnName);
                    break;
                case DocumentColumn.JsonPath path:
                    jsonPaths.Add(path.Path);
                    break;
            }
        }

        FisherListSort listSort = sort switch
        {
            DocumentColumn.Metadata metadata => new FisherListSort(FisherSortKind.Column, FisherCollection.ColumnOf(metadata.Column)),
            DocumentColumn.Duplicated duplicated => new FisherListSort(FisherSortKind.Column, duplicated.ColumnName),
            DocumentColumn.JsonPath path => new FisherListSort(FisherSortKind.Json, JsonPath: path.Path),
            _ => FisherListSort.ById,
        };

        FisherListRequest list = new(
            collection.Table,
            resolved.TenantId,
            deleted,
            collection.DocType,
            columns,
            jsonPaths,
            listSort,
            direction == SortDirection.Descending,
            request.UseOffsetPaging || request.Cursor is null ? null : new FisherListCursor(request.Cursor.SortValue, request.Cursor.LastId),
            request.UseOffsetPaging ? request.Offset : 0,
            pageSize + 1,
            settings.MaxInlineValueBytes,
            collection.BindId);

        FisherStatement? statement;

        try
        {
            statement = FisherDocumentQueries.BuildList(list);
        }
        catch (ArgumentException)
        {
            return shell with { State = DocumentListState.Failed, Error = FisherWords.CursorInvalid };
        }

        if (statement is null)
        {
            // The table exists (a missing one returned above), so the builder refuses it for lacking id or data: a fault, not a table nobody created yet.
            return shell with { State = DocumentListState.Failed, Error = FisherWords.CollectionTableNotFishers(StudioLogValue.Cap(collection.Alias) ?? string.Empty, collection.Table.Name) };
        }

        IReadOnlyDictionary<string, long> estimates = FisherEstimateQueries.Read(connection);
        DocumentCount estimate = Count(connection, collection, resolved.TenantId, deleted, estimates, new ExactBudget(1));
        List<FisherListRow> read = FisherReads.Rows(connection, statement, x => FisherDocumentQueries.ReadListRow(x, list));

        bool hasMore = read.Count > pageSize;

        if (hasMore)
        {
            read.RemoveRange(pageSize, read.Count - pageSize);
        }

        // Where each visible header's cell is: the physical columns first, in the order the headers named them, then the JSON properties.
        List<int> cellOf = [];
        int physical = 0;
        int json = 0;

        foreach (DocumentColumnHeader header in visible.Where(static x => x.Column is not DocumentColumn.Id))
        {
            cellOf.Add(header.Column is DocumentColumn.JsonPath ? columns.Count + json++ : physical++);
        }

        bool lastModifiedShown = visible.Any(static x => x.Column is DocumentColumn.Metadata { Column: DocumentMetadataColumn.LastModified });
        bool tenantKeyed = collection.Table.Has("tenant_id") && resolved.TenantId is null;

        List<DocumentRow> rows =
        [
            .. read.Select(row => new DocumentRow
            {
                Id = row.Id,
                Json = row.Json,
                SizeBytes = row.JsonBytes,
                Cells = [.. cellOf.Select(i => row.Cells[i])],
                LastModified = lastModifiedShown ? row.LastModified : null,
                IsDeleted = row.IsDeleted,
                TenantId = row.TenantId,
                DocumentTypeAlias = row.DocType,
                SortValue = row.SortValue,
            }),
        ];

        DocumentKeysetCursor? next = null;

        if (!request.UseOffsetPaging && hasMore && read.Count > 0)
        {
            FisherListRow last = read[^1];
            string? cursorValue = sort switch
            {
                DocumentColumn.Id => null,
                DocumentColumn.JsonPath => FisherDocumentQueries.JsonCursorValue(last.SortType, last.SortValue),
                _ => last.SortValue,
            };

            next = new DocumentKeysetCursor(cursorValue, FisherDocumentQueries.JoinCursorId(last.Id, tenantKeyed ? last.TenantId : null));
        }

        return shell with
        {
            Rows = rows,
            HasMore = hasMore,
            NextCursor = next,
            Estimate = estimate,
            Sql = statement.Text,
            ParameterNames = [.. statement.Parameters.Select(static x => x.Key)],
            JsonSuggestions = SampleJsonKeys(rows),
            State = DocumentListState.Loaded,
        };
    }

    // The collections --------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The collection an alias names: a mapping's own alias, or a subclass of a hierarchy found in a table's <c>doc_type</c> values. <see langword="null" /> when nothing names it.
    /// </summary>
    private static FisherCollection? Find(SqliteConnection connection, FisherResolvedScope resolved, FisherSchema schema, string alias)
    {
        if (string.IsNullOrEmpty(alias))
        {
            return null;
        }

        IReadOnlyList<DocumentMapping> mappings = FisherCollections.Mappings(resolved.Store);

        foreach (DocumentMapping mapping in mappings)
        {
            if (string.Equals(mapping.Alias, alias, StringComparison.OrdinalIgnoreCase))
            {
                return FisherCollections.Root(resolved.Store, schema, mapping);
            }
        }

        foreach (DocumentMapping mapping in mappings)
        {
            FisherCollection root = FisherCollections.Root(resolved.Store, schema, mapping);

            if (root.IsHierarchy && FisherDocumentQueries.BuildSubclasses(root.Table, MaxSubclasses) is { } statement)
            {
                string? docType = FisherReads.Rows(connection, statement, static x => x.Text("doc_type")!).FirstOrDefault(x => string.Equals(x, alias, StringComparison.OrdinalIgnoreCase));

                if (docType is not null)
                {
                    return FisherCollections.Subclass(root, docType);
                }
            }
        }

        return null;
    }

    private static CollectionInfo Describe(FisherCollection collection, DocumentCount count, IReadOnlyList<CollectionInfo> subclasses, string? rootAlias) => new()
    {
        Alias = collection.Alias,
        ClrTypeName = collection.IsSubclass ? null : collection.Mapping.DocumentType.Name,
        FullTypeName = collection.IsSubclass ? FisherWords.SubclassOf(rootAlias ?? string.Empty) : collection.Mapping.DocumentType.FullName,
        Schema = "main",
        Table = collection.Table.Name,
        Hue = CollectionColorizer.HueFor(collection.Alias),
        Count = count,
        IsRegistered = true,
        IsSubclass = collection.IsSubclass,
        RootAlias = rootAlias,
        Flags = new CollectionFlags(collection.IsSoftDeleted, collection.IsConjoined, collection.HasOptimisticConcurrency, collection.IsHierarchy),
        IdColumnType = collection.IdColumnType,
        DuplicatedFieldCount = collection.DuplicatedFieldCount,
        SubCollections = subclasses,
    };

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

    /// <summary>The metadata columns a row's badges are read from, read on every list whether or not a header shows them.</summary>
    internal static IReadOnlyList<DocumentColumnHeader> AvailableColumns(FisherCollection collection)
    {
        List<DocumentColumnHeader> headers = [DocumentColumnKeys.HeaderFor(DocumentColumn.ById)];

        foreach (DocumentMetadataColumn column in Enum.GetValues<DocumentMetadataColumn>())
        {
            if (collection.HasMetadata(column))
            {
                headers.Add(DocumentColumnKeys.HeaderFor(new DocumentColumn.Metadata(column)));
            }
        }

        foreach (string name in collection.DuplicatedColumnNames)
        {
            headers.Add(DocumentColumnKeys.HeaderFor(new DocumentColumn.Duplicated(name)));
        }

        return headers;
    }

    /// <summary>The columns a collection opens with: the id, <c>last_modified</c> where the file keeps it, and every duplicated field.</summary>
    internal static List<DocumentColumnHeader> DefaultColumns(IReadOnlyList<DocumentColumnHeader> available) =>
    [
        .. available.Where(static x => x.Column switch
        {
            DocumentColumn.Id => true,
            DocumentColumn.Metadata metadata => metadata.Column == DocumentMetadataColumn.LastModified,
            DocumentColumn.Duplicated => true,
            _ => false,
        }),
    ];

    private static FisherDeletedFilter ToFisher(DeletedFilter filter) => filter switch
    {
        DeletedFilter.Include => FisherDeletedFilter.Include,
        DeletedFilter.Only => FisherDeletedFilter.Only,
        _ => FisherDeletedFilter.Hide,
    };

    // The counts -------------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>How many bounded counts the rail may still pay for.</summary>
    private sealed class ExactBudget(int total)
    {
        private int left = total;

        public bool TrySpend() => left-- > 0;
    }

    /// <summary>
    /// <c>sqlite_stat1</c>'s estimate of the whole table, or <see langword="null" /> where it is not the number to show: the table was never analysed, or the visitor is scoped to one tenant of a conjoined
    /// table, for whom the whole table's cardinality is every other tenant's (the rail withholds it).
    /// </summary>
    private static long? EstimateOf(FisherCollection collection, string? tenantId, IReadOnlyDictionary<string, long> estimates)
    {
        if (tenantId is not null && collection.IsConjoined)
        {
            return null;
        }

        return estimates.TryGetValue(collection.Table.Name, out long estimate) && estimate >= 0 ? estimate : null;
    }

    /// <summary>The number beside a collection: the free estimate, or a bounded exact count while the budget lasts.</summary>
    private DocumentCount Count(SqliteConnection connection, FisherCollection collection, string? tenantId, FisherDeletedFilter deleted, IReadOnlyDictionary<string, long> estimates, ExactBudget budget)
    {
        if (!collection.Table.Created)
        {
            return DocumentCount.Unavailable;
        }

        if (EstimateOf(collection, tenantId, estimates) is { } estimate)
        {
            return DocumentCount.Estimate(estimate);
        }

        return budget.TrySpend() ? BoundedCount(connection, collection, tenantId, deleted, null) : DocumentCount.Unknown;
    }

    /// <summary>
    /// An exact count read to <c>ExactCountThreshold</c> and one row more: a collection at or below the threshold has its exact number, and one above it keeps the cheap answer marked as the only one on
    /// offer.
    /// </summary>
    private DocumentCount BoundedCount(SqliteConnection connection, FisherCollection collection, string? tenantId, FisherDeletedFilter deleted, long? estimate)
    {
        long threshold = Math.Max(settings.ExactCountThreshold, 0);
        FisherStatement? statement = FisherDocumentQueries.BuildCount(collection.Table, tenantId, deleted, collection.DocType, (int) Math.Min(threshold + 1, int.MaxValue));

        if (statement is null)
        {
            return DocumentCount.Unavailable;
        }

        long counted = Convert.ToInt64(FisherReads.Scalar(connection, statement) ?? 0L, System.Globalization.CultureInfo.InvariantCulture);

        if (counted <= threshold)
        {
            return DocumentCount.Exact(counted);
        }

        DocumentCount cheap = estimate is { } known ? DocumentCount.Estimate(known) : DocumentCount.Unknown;

        return DocumentCount.RefusedExact(cheap, threshold, DocumentCount.RefusedAboveNote(threshold, FisherWords.ExactCountOption));
    }

    // Helpers ----------------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The top-level keys of the page's documents, most frequent first: what the column chooser offers.</summary>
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
                // A row whose data is not valid JSON contributes no suggestions and breaks nothing.
            }
        }

        return [.. counts.OrderByDescending(static x => x.Value).ThenBy(static x => x.Key, StringComparer.Ordinal).Take(MaxJsonSuggestions).Select(static x => new JsonPropertySuggestion(x.Key, x.Value))];
    }

    /// <summary>What a failed read says to a visitor: a sentence of the studio's own, never the exception's words, which may carry the host's.</summary>
    private static string Describe(Exception exception) => exception switch
    {
        StudioSourceTimeoutException timeout => timeout.Message,
        KeyNotFoundException missing => missing.Message,
        _ => FisherWords.ReadFailed(exception.GetType().Name),
    };

    private void Debug(Exception exception, string what, string subject)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(exception, "Data Studio could not {What} {Subject}", what, StudioLogValue.Cap(subject));
        }
    }
}
