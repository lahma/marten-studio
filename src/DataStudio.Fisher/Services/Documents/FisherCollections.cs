using Fisher;
using Fisher.Storage;

using JasperFx;
using JasperFx.Events.Aggregation;
using JasperFx.Events.Projections;
using JasperFx.MultiTenancy;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Documents;

namespace DataStudio.Fisher.Services.Documents;

/// <summary>
/// One collection of a Fisher store as a file has it: the mapping the options declare, its table settled against the file's columns, and the facts the browser needs (the id's kind, the flags beside the
/// name). It is also the table's answer for the column chooser (<see cref="IDocumentColumnSource" />), so a key from a stale bookmark is checked against the real table before it is used.
/// </summary>
/// <remarks>
/// <para>
/// Everything here comes from public members of Fisher's mapping and from the columns the file has: a hierarchy is a table with a <c>doc_type</c> column, a duplicated field is a column of the table
/// that no standard column explains (a generated column), and the mapping's own <c>SubClasses</c>, <c>DuplicatedFields</c> and <c>ForeignKeys</c> are internal and never touched. Reading the mappings
/// registers none (<c>AllMappings</c>, never <c>MappingFor</c>, D54).
/// </para>
/// </remarks>
internal sealed class FisherCollection : IDocumentColumnSource
{
    private readonly HashSet<string> duplicated;

    /// <param name="mapping">The mapping the options declare.</param>
    /// <param name="table">The collection's table, settled against the file.</param>
    /// <param name="alias">The alias the address names: the mapping's, or a subclass's <c>doc_type</c>.</param>
    /// <param name="docType">The subclass alias the reads keep, or <see langword="null" /> for the root.</param>
    /// <param name="writtenByProjection">Whether a projection writes the collection's documents with the stream's version as their revision.</param>
    public FisherCollection(DocumentMapping mapping, FisherTableInfo table, string alias, string? docType, bool writtenByProjection)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);

        Mapping = mapping;
        Table = table;
        Alias = alias;
        DocType = docType;
        WrittenByProjection = writtenByProjection;
        duplicated = new HashSet<string>(table.Columns.Where(static x => !FisherDocumentQueries.IsStandardColumn(x)), StringComparer.OrdinalIgnoreCase);
        IdColumnType = KindOf(mapping, table);
    }

    /// <summary>The mapping the options declare for the collection's type.</summary>
    public DocumentMapping Mapping { get; }

    /// <summary>The table, settled against the file.</summary>
    public FisherTableInfo Table { get; }

    /// <summary>The alias the address names.</summary>
    public string Alias { get; }

    /// <summary>The subclass alias a read keeps, or <see langword="null" /> for the root.</summary>
    public string? DocType { get; }

    /// <summary>Whether this is a subclass of a hierarchy.</summary>
    public bool IsSubclass => DocType is not null;

    /// <summary>Whether a projection writes the documents with the stream's version as their revision, which the studio does not edit.</summary>
    public bool WrittenByProjection { get; }

    /// <summary>The kind of the id column, which decides what an id in an address is parsed as.</summary>
    public DocumentIdColumnType IdColumnType { get; }

    /// <summary>Whether the table soft-deletes: the file has <c>is_deleted</c>, or, with no table yet, the mapping says so.</summary>
    public bool IsSoftDeleted => Table.Created ? Table.Has("is_deleted") : Mapping.DeleteStyle == DeleteStyle.SoftDelete;

    /// <summary>Whether the table is keyed by tenant.</summary>
    public bool IsConjoined => Table.Created ? Table.IsTenantKeyed : Mapping.TenancyStyle == TenancyStyle.Conjoined;

    /// <summary>Whether the table holds more than one type, discriminated by <c>doc_type</c>.</summary>
    public bool IsHierarchy => Table.Has("doc_type");

    /// <summary>Whether a write checks the document's version or revision.</summary>
    public bool HasOptimisticConcurrency => Mapping.UseOptimisticConcurrency || Mapping.UseNumericRevisions;

    /// <summary>How many duplicated-field columns the table has.</summary>
    public int DuplicatedFieldCount => duplicated.Count;

    /// <inheritdoc />
    public IEnumerable<string> DuplicatedColumnNames => duplicated;

    /// <inheritdoc />
    public bool HasMetadata(DocumentMetadataColumn column) => Table.Has(ColumnOf(column));

    /// <summary>The physical column a metadata column is.</summary>
    /// <param name="column">The metadata column.</param>
    public static string ColumnOf(DocumentMetadataColumn column) => column switch
    {
        DocumentMetadataColumn.IsSoftDeleted => "is_deleted",
        DocumentMetadataColumn.SoftDeletedAt => "deleted_at",
        DocumentMetadataColumn.Version => "guid_version",
        DocumentMetadataColumn.Revision => "revision",
        DocumentMetadataColumn.LastModified => "last_modified",
        DocumentMetadataColumn.CreatedAt => "created_at",
        DocumentMetadataColumn.TenantId => "tenant_id",
        DocumentMetadataColumn.DotNetType => "dotnet_type",
        DocumentMetadataColumn.DocumentType => "doc_type",
        DocumentMetadataColumn.CausationId => "causation_id",
        DocumentMetadataColumn.CorrelationId => "correlation_id",
        DocumentMetadataColumn.LastModifiedBy => "last_modified_by",
        DocumentMetadataColumn.Headers => "headers",
        _ => column.ToString(),
    };

    /// <summary>
    /// An id as an address carries it, as the typed value the id column is compared with: a Guid, a whole number or the text itself - or <see langword="null" /> when it does not fit the column,
    /// which the page turns into a sentence rather than a statement.
    /// </summary>
    /// <param name="text">The id as text.</param>
    public object? BindId(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return IdColumnType switch
        {
            DocumentIdColumnType.Uuid => Guid.TryParse(text, out Guid guid) ? guid : null,
            DocumentIdColumnType.Int4 or DocumentIdColumnType.Int8 =>
                long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long whole) ? whole : null,
            _ => text,
        };
    }

    /// <summary>What an id of this collection must be, for the sentence that says an id does not fit.</summary>
    public string IdDescription => IdColumnType switch
    {
        DocumentIdColumnType.Uuid => FisherWords.IdIsGuid,
        DocumentIdColumnType.Int4 or DocumentIdColumnType.Int8 => FisherWords.IdIsNumber,
        _ => "text",
    };

    private static DocumentIdColumnType KindOf(DocumentMapping mapping, FisherTableInfo table)
    {
        Type id = mapping.IdType;

        if (id == typeof(Guid))
        {
            return DocumentIdColumnType.Uuid;
        }

        if (id == typeof(int))
        {
            return DocumentIdColumnType.Int4;
        }

        if (id == typeof(long))
        {
            return DocumentIdColumnType.Int8;
        }

        if (id == typeof(string))
        {
            return DocumentIdColumnType.Text;
        }

        // A strong-typed id is stored as what it wraps: the declared column says which.
        return table.TypeOf("id") is { } declared && declared.Contains("INT", StringComparison.OrdinalIgnoreCase) ? DocumentIdColumnType.Int8 : DocumentIdColumnType.Text;
    }
}

/// <summary>What the options declare about a store's documents, read without a connection and without registering a mapping.</summary>
internal static class FisherCollections
{
    /// <summary>The store's mappings by alias, in ordinal order. <c>AllMappings</c> only lists what was mapped; it registers nothing (<c>MappingFor</c> would, D54).</summary>
    /// <param name="store">The built store.</param>
    public static IReadOnlyList<DocumentMapping> Mappings(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return [.. store.Options.Schema.AllMappings().OrderBy(static x => x.Alias, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Whether a registered projection writes this type's documents: a single-stream or multi-stream aggregate, a snapshot, or any type a projection publishes, in any lifecycle (inline, async or live).
    /// A save through the studio would be overwritten by the projection's next event, and where the document keeps a numeric revision it would move it past the stream's version, so the studio does not
    /// edit them (the kit's <c>ProjectionOwnedDocuments</c>). Read from the options alone: nothing is built, opened or registered (D54).
    /// </summary>
    /// <param name="store">The built store.</param>
    /// <param name="mapping">The mapping.</param>
    public static bool IsProjectionOwned(IDocumentStore store, DocumentMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(mapping);

        Type documentType = mapping.DocumentType;

        if (store.Options.Projections.AllAggregateTypes().Contains(documentType))
        {
            return true;
        }

        foreach (IProjectionSource<IDocumentSession, IQuerySession> source in store.Options.Projections.All)
        {
            if ((source is IAggregateProjection aggregate && aggregate.AggregateType == documentType) || source.PublishedTypes().Contains(documentType))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The collection of the root type of <paramref name="mapping" />, settled against <paramref name="schema" />.</summary>
    /// <param name="store">The built store.</param>
    /// <param name="schema">The file's tables.</param>
    /// <param name="mapping">The mapping.</param>
    public static FisherCollection Root(IDocumentStore store, FisherSchema schema, DocumentMapping mapping) =>
        new(mapping, schema.Document(mapping.Alias), mapping.Alias, null, IsProjectionOwned(store, mapping));

    /// <summary>A subclass of a hierarchy: the root's table, narrowed by <c>doc_type</c>.</summary>
    /// <param name="root">The hierarchy's root collection.</param>
    /// <param name="docType">The subclass alias the table holds rows of.</param>
    public static FisherCollection Subclass(FisherCollection root, string docType) =>
        new(root.Mapping, root.Table, docType, docType, root.WrittenByProjection);
}
