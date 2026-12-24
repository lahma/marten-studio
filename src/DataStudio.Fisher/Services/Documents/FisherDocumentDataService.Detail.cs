using System.Text;

using Fisher.Storage;

using JasperFx.Events;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services.Database;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.StoreKit.Services.Documents;
using DataStudio.StoreKit.Services.Find;

namespace DataStudio.Fisher.Services.Documents;

internal sealed partial class FisherDocumentDataService
{
    /// <summary>How many tenants one find hit names before it says how many more there are.</summary>
    internal const int MaxFindTenantsShown = 5;

    /// <inheritdoc />
    public async Task<DocumentDetailResult> GetDocumentAsync(StudioScope scope, string alias, string id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(resolved, (connection, schema) => Detail(connection, resolved, schema, alias, id), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "read a document of", alias);

            return DocumentDetailResult.Missing(Describe(exception));
        }
    }

    private static DocumentDetailResult Detail(SqliteConnection connection, FisherResolvedScope resolved, FisherSchema schema, string alias, string id)
    {
        string shownAlias = StudioLogValue.Cap(alias) ?? string.Empty;
        string shownId = StudioLogValue.Cap(id) ?? string.Empty;
        FisherCollection? collection = Find(connection, resolved, schema, alias);

        if (collection is null)
        {
            return DocumentDetailResult.Missing(FisherWords.NoCollection(shownAlias));
        }

        if (!collection.Table.Created)
        {
            return DocumentDetailResult.NotCreated(FisherWords.CollectionNotCreated(shownAlias, collection.Table.Name));
        }

        // A table that exists without id or data is not the one Fisher writes: a fault, never "not created yet".
        if (!collection.Table.HasAll("id", "data"))
        {
            return DocumentDetailResult.Missing(FisherWords.CollectionTableNotFishers(shownAlias, collection.Table.Name));
        }

        // A malformed id is an ordinary thing - somebody pasted half a Guid into the address bar - so the page says what shape the id has and offers to look elsewhere.
        if (collection.BindId(id) is not { } typed)
        {
            return DocumentDetailResult.Missing(FisherWords.IdMalformed(shownAlias, collection.IdDescription), null, malformed: true);
        }

        string? tenant = resolved.TenantId;

        // N6: a conjoined table holds one document of an id for each tenant. With no tenant selected the row's tenants are found first and the visitor is asked which, so the builder's own
        // exception never reaches a page.
        if (collection.Table.IsTenantKeyed && tenant is null)
        {
            List<string> tenants = [.. TenantsOf(connection, collection, typed)];

            if (tenants.Count == 0)
            {
                return DocumentDetailResult.Missing(FisherWords.DocumentNotFound(shownAlias, shownId, null));
            }

            if (tenants.Count > 1)
            {
                return DocumentDetailResult.Missing(FisherWords.DocumentInSeveralTenants(shownAlias, shownId));
            }

            tenant = tenants[0];
        }

        // The builder answers null only for a table without id or data, which returned above.
        FisherStatement statement = FisherDocumentQueries.BuildOne(collection.Table, typed, tenant)!;

        List<(FisherDocumentRow Row, List<PhysicalColumnValue> Columns)> found = FisherReads.Rows(connection, statement, x => (FisherDocumentQueries.Read(x), PhysicalColumns(collection, x)));

        // A subclass is a view of the root's table: a row of another subclass is not in it.
        if (found.Count == 0 || (collection.DocType is { } docType && !string.Equals(found[0].Row.DocType, docType, StringComparison.Ordinal)))
        {
            return DocumentDetailResult.Missing(FisherWords.DocumentNotFound(shownAlias, shownId, StudioLogValue.Cap(resolved.TenantId)), statement.Text);
        }

        (FisherDocumentRow row, List<PhysicalColumnValue> columns) = found[0];
        string json = row.Json ?? string.Empty;
        long bytes = Encoding.UTF8.GetByteCount(json);
        (string? expected, bool mismatch) = CheckDotNetType(collection, row);

        return DocumentDetailResult.Ok(new DocumentDetail
        {
            Alias = alias,
            Id = row.Id,
            Json = json,
            TextBytes = bytes,
            StoredBytes = bytes,
            Columns = columns,

            // A duplicated field is a generated column: it is computed from the document, so it cannot disagree with it, and there is nothing to compare.
            Duplicated = [],
            TableName = collection.Table.Name,

            // The console's statement takes the id in the database's own storage class, which an integer id does not share with a text.
            Row = new DocumentTableRow(FisherStoreShape.Main, collection.Table.Name, [new("id", typed is long whole ? SqliteValues.Integer(whole) : SqliteValues.Text(row.Id))]),
            UpsertFunction = null,
            StoredDotNetType = row.DotnetType,
            ExpectedDotNetType = expected,
            DotNetTypeMismatch = mismatch,
            ClrType = collection.Mapping.DocumentType,
            IsRegistered = true,
            WrittenByProjection = collection.WrittenByProjection,
            IsDeleted = row.IsDeleted ?? false,
            TenantId = row.TenantId,
            DocumentTypeAlias = row.DocType,
            IdColumnType = collection.IdColumnType,
            IdColumnTypeText = collection.Table.TypeOf("id")?.ToLowerInvariant(),
        });
    }

    /// <summary>Every physical column of the row the statement selected, in the table's order: the data is shown on the left, never repeated.</summary>
    private static List<PhysicalColumnValue> PhysicalColumns(FisherCollection collection, FisherRecord record)
    {
        List<PhysicalColumnValue> columns = [];

        foreach (string name in collection.Table.Columns)
        {
            PhysicalColumnRole role = string.Equals(name, "id", StringComparison.OrdinalIgnoreCase) ? PhysicalColumnRole.Identity
                : string.Equals(name, "data", StringComparison.OrdinalIgnoreCase) ? PhysicalColumnRole.Data
                : FisherDocumentQueries.IsStandardColumn(name) ? PhysicalColumnRole.Metadata
                : PhysicalColumnRole.Duplicated;

            columns.Add(new PhysicalColumnValue(name, role == PhysicalColumnRole.Data ? null : record.Text(name), role));
        }

        return columns;
    }

    /// <summary>
    /// What the row's stored <c>dotnet_type</c> should be and whether it is: the mapped type for a collection of one type. A hierarchy's subclass type is not public in Fisher's mapping, so a hierarchy
    /// is not judged - the studio will not claim a mismatch it cannot name.
    /// </summary>
    private static (string? Expected, bool Mismatch) CheckDotNetType(FisherCollection collection, FisherDocumentRow row)
    {
        if (collection.IsHierarchy || row.DotnetType is null)
        {
            return (null, false);
        }

        string expected = collection.Mapping.DocumentType.FullName ?? collection.Mapping.DocumentType.Name;
        bool same = string.Equals(row.DotnetType, expected, StringComparison.Ordinal) || row.DotnetType.StartsWith(expected + ",", StringComparison.Ordinal);

        return (expected, !same);
    }

    /// <summary>The tenants a conjoined table holds a document of this id for: at most <see cref="FisherDocumentQueries.FindLimit" />.</summary>
    private static IEnumerable<string> TenantsOf(SqliteConnection connection, FisherCollection collection, object typed)
    {
        FisherStatement? statement = FisherDocumentQueries.BuildFind(collection.Table, typed, null, null);

        return statement is null ? [] : FisherReads.Rows(connection, statement, FisherDocumentQueries.ReadFind).Select(static x => x.TenantId).OfType<string>().Distinct(StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public async Task<RelatedDocuments> GetRelatedAsync(StudioScope scope, string alias, string id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        DocumentDetailResult document = await GetDocumentAsync(scope, alias, id, cancellationToken).ConfigureAwait(false);

        return document.Detail is { } detail ? await GetRelatedAsync(scope, alias, detail, cancellationToken).ConfigureAwait(false) : RelatedDocuments.None;
    }

    /// <inheritdoc />
    public async Task<RelatedDocuments> GetRelatedAsync(StudioScope scope, string alias, DocumentDetail detail, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(detail);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(resolved, (connection, schema) => Related(connection, resolved, schema, alias, detail), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "read the related documents of", alias);

            return new RelatedDocuments([], Describe(exception));
        }
    }

    private static RelatedDocuments Related(SqliteConnection connection, FisherResolvedScope resolved, FisherSchema schema, string alias, DocumentDetail detail)
    {
        FisherCollection? collection = Find(connection, resolved, schema, alias);

        if (collection is null)
        {
            return RelatedDocuments.None;
        }

        List<DocumentMapping> mappings = [.. FisherCollections.Mappings(resolved.Store)];
        List<RelatedDocumentLink> links = [];

        foreach (FisherForeignKey key in FisherForeignKeys.Of(resolved.Store, collection.Table.Name))
        {
            string? value = detail.Columns.FirstOrDefault(x => string.Equals(x.Name, key.Column, StringComparison.OrdinalIgnoreCase))?.Value;
            DocumentMapping? target = mappings.FirstOrDefault(x => string.Equals(schema.Document(x.Alias).Name, key.TargetTable, StringComparison.OrdinalIgnoreCase));

            if (target is null)
            {
                continue;
            }

            FisherCollection targetCollection = FisherCollections.Root(resolved.Store, schema, target);
            bool exists = value is not null && targetCollection.BindId(value) is { } typed && FisherDocumentQueries.BuildExists(targetCollection.Table, typed, resolved.TenantId) is { } statement
                && FisherReads.Rows(connection, statement, static x => x.Long("one")).Count > 0;

            links.Add(new RelatedDocumentLink(key.Column, target.Alias, target.DocumentType.Name, value, exists, CollectionColorizer.HueFor(target.Alias)));
        }

        return new RelatedDocuments(links);
    }

    /// <inheritdoc />
    public async Task<bool> StreamExistsAsync(StudioScope scope, string id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    object? typed = resolved.Store.Options.Events.StreamIdentity == StreamIdentity.AsGuid ? (Guid.TryParse(id, out Guid guid) ? guid : null) : id;

                    if (typed is null)
                    {
                        return false;
                    }

                    // N8: the tenants of a stream are asked for only when no tenant is selected, never for a tenant-scoped visitor.
                    FisherStatement? statement = schema.Streams.IsTenantKeyed && resolved.TenantId is null
                        ? FisherStreamQueries.BuildTenantsOfStream(schema, typed)
                        : FisherStreamQueries.BuildOne(schema, typed, resolved.TenantId);

                    return statement is not null && FisherReads.Rows(connection, statement, static _ => 1).Count > 0;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The link is a convenience: a stream that cannot be looked for is a link that is not offered.
            Debug(exception, "look for the stream", id);

            return false;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentIdProbe>> ProbeIdAsync(StudioScope scope, string id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    List<DocumentIdProbe> probes = [];

                    foreach (DocumentMapping mapping in FisherCollections.Mappings(resolved.Store))
                    {
                        if (probes.Count >= MaxIdProbes)
                        {
                            break;
                        }

                        FisherCollection collection = FisherCollections.Root(resolved.Store, schema, mapping);

                        // Only collections whose id this text could be: probing a Guid column with "ORD-2026-0001" can only answer no.
                        if (!collection.Table.Created || collection.BindId(id) is not { } typed)
                        {
                            continue;
                        }

                        bool found = FisherDocumentQueries.BuildExists(collection.Table, typed, resolved.TenantId) is { } statement && FisherReads.Rows(connection, statement, static x => x.Long("one")).Count > 0;

                        probes.Add(new DocumentIdProbe(collection.Alias, CollectionColorizer.HueFor(collection.Alias), found));
                    }

                    return (IReadOnlyList<DocumentIdProbe>) probes;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Debug(exception, "probe the collections for", id);

            return [];
        }
    }

    /// <inheritdoc />
    public async Task<DocumentFindResult> FindByIdAsync(StudioScope scope, string value, FindTenants tenants, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(tenants);

        FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        // The scope as the resolver matched it - the registered key and the database's own identity, with the tenant selected - which is what a link carries and what a policy is asked about a tenant.
        StudioScope concrete = resolved.Scope;

        (List<(FisherCollection Collection, List<FisherFindRow> Rows, bool Tenanted)> Probed, int Visible, bool Limited) read = await reads.ReadAsync(
            resolved,
            (connection, schema) =>
            {
                List<(FisherCollection, List<FisherFindRow>, bool)> results = [];
                int visibleTypes = 0;
                int probed = 0;
                bool limit = false;

                foreach (DocumentMapping mapping in FisherCollections.Mappings(resolved.Store))
                {
                    visibleTypes++;

                    if (probed >= MaxIdProbes)
                    {
                        limit = true;
                        continue;
                    }

                    FisherCollection collection = FisherCollections.Root(resolved.Store, schema, mapping);

                    if (collection.BindId(value) is not { } typed)
                    {
                        continue;
                    }

                    // A conjoined collection with no tenant selected is read in the visitor's own tenants (N6): under a policy a row of a tenant the visitor may not address would fill the limit.
                    FisherStatement? statement = FisherDocumentQueries.BuildFind(collection.Table, typed, resolved.TenantId, tenants.Only);

                    if (statement is null)
                    {
                        continue;
                    }

                    probed++;
                    results.Add((collection, FisherReads.Rows(connection, statement, FisherDocumentQueries.ReadFind), collection.Table.Has("tenant_id")));
                }

                return (results, visibleTypes, limit);
            },
            cancellationToken).ConfigureAwait(false);

        List<DocumentFindHit> hits = [];
        bool tenantRestricted = false;

        foreach ((FisherCollection collection, List<FisherFindRow> rows, bool tenanted) in read.Probed)
        {
            // A conjoined collection read across tenants under a policy is read in the visitor's tenants only, and the Find says so.
            tenantRestricted |= resolved.TenantId is null && tenants.Only is not null && tenanted;

            if (rows.Count == 0)
            {
                continue;
            }

            // Every tenant a hit names is one the store policy admits for this database; a refused one is dropped and never counted.
            List<FisherFindRow> admitted = tenanted
                ? await authorization.FilterAsync(rows, x => concrete with { TenantId = x.TenantId }, take: null, cancellationToken).ConfigureAwait(false)
                : rows;

            if (admitted.Count == 0)
            {
                continue;
            }

            // "Or more" only when the row limit was reached and every row read was one the visitor may see.
            bool maybeMore = rows.Count >= FisherDocumentQueries.FindLimit && admitted.Count == rows.Count;

            hits.Add(new DocumentFindHit(
                collection.Alias,
                CollectionColorizer.HueFor(collection.Alias),
                value,
                [.. admitted.Take(MaxFindTenantsShown).Select(x => new DocumentFindRow(x.TenantId, SubclassName(collection, x.DocType), x.IsDeleted))],
                Math.Max(admitted.Count - MaxFindTenantsShown, 0),
                maybeMore));
        }

        return new DocumentFindResult(hits, read.Visible, 0, read.Limited, concrete, tenantRestricted);
    }

    /// <summary>The name of the subclass a row is, or <see langword="null" /> for the collection's own type.</summary>
    private static string? SubclassName(FisherCollection collection, string? docType) =>
        string.IsNullOrWhiteSpace(docType) || string.Equals(docType, collection.Alias, StringComparison.Ordinal) ? null : docType;
}
