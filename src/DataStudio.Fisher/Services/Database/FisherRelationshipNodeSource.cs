using Fisher;
using Fisher.Storage;

using Microsoft.Extensions.Options;

using Weasel.Core;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Relationships;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Fisher.Services.Database;

/// <summary>
/// The Fisher module's <see cref="IRelationshipNodeSource" />: the store's document types as nodes over their tables, and the foreign keys the store's configuration declares between them - both from
/// <c>BuildFeatureSchemas()</c>'s Weasel tables, which touch no connection and create nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nodes and declared keys are configuration.</b> The one read here is the row estimate of each node, from <c>sqlite_stat1</c> through the studio's guarded connection (D52): unknown, never zero, until
/// <c>ANALYZE</c> has run, and unavailable for a table the file does not have yet. A read that fails leaves every node unavailable and says nothing else: the graph never fails for a count.
/// </para>
/// <para>
/// <b>What is not a node.</b> The event store, the bookkeeping, the full-text objects and a flat table are not document types: a flat table is a table of the graph like the application's, badged as the store's
/// (<see cref="FisherObjectClassifier" />), and the rest is dropped as bookkeeping - the tag tables' keys to the events table among it. A document table's keys are declared on its node.
/// </para>
/// <para>
/// <b>Only the resolved store's.</b> A node is a document type of the store the scope names; another store's tables in the same file are classified as its and never drawn here.
/// </para>
/// <para>
/// "Referenced by" counts the documents that point at one document, which reads their JSON: it comes with the store kit's data services and answers <see cref="ReferencedBy.None" /> until then.
/// </para>
/// </remarks>
internal sealed class FisherRelationshipNodeSource : IRelationshipNodeSource
{
    private readonly FisherStoreRegistry registry;
    private readonly IServiceProvider provider;
    private readonly IOptions<FisherOptions> options;
    private readonly TimeProvider timeProvider;

    /// <param name="registry">The stores the application registered.</param>
    /// <param name="provider">What the stores are resolved from.</param>
    /// <param name="options">The module's options: the budget of a read is <see cref="FisherOptions.QueryTimeout" />.</param>
    /// <param name="timeProvider">The clock of a read's budget; the system's when <see langword="null" />.</param>
    public FisherRelationshipNodeSource(
        FisherStoreRegistry registry,
        IServiceProvider provider,
        IOptions<FisherOptions> options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);

        this.registry = registry;
        this.provider = provider;
        this.options = options;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<RelationshipNodeSet> NodesAsync(ResolvedSource resolved, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        FisherStoreShape shape = ShapeOf(resolved);
        IReadOnlyDictionary<string, long> estimates = await EstimatesAsync(resolved, cancellationToken).ConfigureAwait(false);

        return NodeSet(shape, StoreOf(resolved), estimates);
    }

    /// <inheritdoc />
    public IReadOnlyList<RelationshipDeclaredKey> DeclaredKeys(ResolvedSource resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        return DeclaredKeysOf(ShapeOf(resolved));
    }

    /// <inheritdoc />
    public Task<ReferencedBy> GetReferencedByAsync(StudioScope scope, string alias, string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(ReferencedBy.None);

    /// <summary>The nodes, hidden tables and own schemas of one store's shape, with each node's row estimate.</summary>
    /// <param name="shape">What the store declares.</param>
    /// <param name="store">The store, whose mapped types name the nodes; <see langword="null" /> names them by alias.</param>
    /// <param name="estimates">The file's estimates by table; empty when the read did not happen.</param>
    internal static RelationshipNodeSet NodeSet(FisherStoreShape shape, IDocumentStore? store, IReadOnlyDictionary<string, long> estimates)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(estimates);

        Dictionary<string, string> typeNames = new(StringComparer.OrdinalIgnoreCase);
        if (store is not null)
        {
            foreach (DocumentMapping mapping in store.Options.Schema.AllMappings())
            {
                typeNames.TryAdd(mapping.Alias, mapping.DocumentType.Name);
            }
        }

        List<RelationshipNode> nodes = [];

        foreach (FisherShapeTable document in shape.Documents)
        {
            string alias = document.Alias!;

            nodes.Add(new RelationshipNode(
                alias,
                typeNames.TryGetValue(alias, out string? typeName) ? typeName : alias,
                CollectionColorizer.HueFor(alias),
                CountOf(document.Name, estimates),
                IsHierarchyRoot: document.Table.HasColumn("doc_type"),
                [])
            {
                Schema = FisherStoreShape.Main,
                Table = document.Name,
            });
        }

        return new RelationshipNodeSet(nodes, [], [FisherStoreShape.Main]);
    }

    /// <summary>The foreign keys a store's document tables declare, each with its target resolved to a node where the target is another document table.</summary>
    /// <param name="shape">What the store declares.</param>
    internal static IReadOnlyList<RelationshipDeclaredKey> DeclaredKeysOf(FisherStoreShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);

        Dictionary<string, string> aliasByTable = shape.Documents.ToDictionary(static x => x.Name, static x => x.Alias!, StringComparer.OrdinalIgnoreCase);
        List<RelationshipDeclaredKey> declared = [];

        foreach (FisherShapeTable document in shape.Documents)
        {
            foreach (ForeignKeyBase key in document.Table.ForeignKeys)
            {
                string[] columns = key.ColumnNames ?? [];

                if (columns.Length == 0)
                {
                    continue;
                }

                string? linked = key.LinkedTable?.Name;

                declared.Add(new RelationshipDeclaredKey(document.Alias!, key.Name, columns, key.LinkedNames ?? [], key.DeleteAction.ToString())
                {
                    ToAlias = linked is not null && aliasByTable.TryGetValue(linked, out string? target) ? target : null,
                    LinkedSchema = linked is null ? null : FisherStoreShape.Main,
                    LinkedTable = linked,
                    LinkedQualifiedName = linked,
                });
            }
        }

        return declared;
    }

    private static DocumentCount CountOf(string table, IReadOnlyDictionary<string, long> estimates)
    {
        if (!estimates.TryGetValue(table, out long rows))
        {
            return DocumentCount.Unavailable;
        }

        return rows < 0 ? DocumentCount.Unknown : DocumentCount.Estimate(rows);
    }

    private FisherStoreRegistration RegistrationOf(ResolvedSource resolved) =>
        registry.Find(resolved.Source.Key) ?? throw new ArgumentException(FisherWords.NotAFisherSource, nameof(resolved));

    private IDocumentStore? StoreOf(ResolvedSource resolved) =>
        registry.TryResolve(RegistrationOf(resolved), provider, out IDocumentStore? store).IsAvailable ? store : null;

    private FisherStoreShape ShapeOf(ResolvedSource resolved) =>
        FisherStoreShapeReader.Read(StoreOf(resolved) ?? throw new ArgumentException(FisherWords.NotAFisherSource, nameof(resolved)));

    private async Task<IReadOnlyDictionary<string, long>> EstimatesAsync(ResolvedSource resolved, CancellationToken cancellationToken)
    {
        try
        {
            return await new SqliteStatementRunner(options.Value.QueryTimeout, timeProvider)
                .RunAsync(resolved.Target, FisherEstimateQueries.Read, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The graph is drawn without numbers rather than not at all, and nothing here logs: a failed read of a file is the database browser's to report, on its own reads.
            return new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
