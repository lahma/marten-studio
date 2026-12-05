using DataStudio.Database.Services.Relationships;

namespace DataStudio.Fisher.Services.Database;

/// <summary>
/// The Relationships graph's rules for a SQLite file that holds a Fisher store's own tables (<see cref="IRelationshipGraphRules" />): the store's bookkeeping - every table with the default prefix but a
/// document's - is dropped from the graph, a key's <c>tenant_id</c> half is the scope and not the relationship, and a document table no registered store declares any more is a discovered collection
/// that stays reportable.
/// </summary>
internal sealed class FisherRelationshipGraphRules : IRelationshipGraphRules
{
    private const string TenantColumn = "tenant_id";

    /// <inheritdoc />
    public bool IsBookkeeping(string table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return HasFisherPrefix(table) && !IsDocumentTable(table);
    }

    /// <inheritdoc />
    public string PrimaryColumn(IReadOnlyList<string> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        foreach (string column in columns)
        {
            if (!string.Equals(column, TenantColumn, StringComparison.OrdinalIgnoreCase))
            {
                return column;
            }
        }

        return columns.Count > 0 ? columns[0] : string.Empty;
    }

    /// <inheritdoc />
    public bool IsDiscoveredCollection(string table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return IsDocumentTable(table);
    }

    /// <summary>A name with the default prefix, <c>fi_</c>. A store's own <c>&lt;schema&gt;_fi_</c> is the classifier's to recognise, which knows the registered stores' schema names.</summary>
    private static bool HasFisherPrefix(string table) =>
        table.StartsWith(FisherObjectClassifier.DefaultPrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsDocumentTable(string table) =>
        table.StartsWith(FisherObjectClassifier.DefaultPrefix + FisherStoreShape.DocumentFamily, StringComparison.OrdinalIgnoreCase);
}
