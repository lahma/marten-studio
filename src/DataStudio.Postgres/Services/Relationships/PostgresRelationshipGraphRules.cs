using DataStudio.Database.Services.Relationships;

namespace DataStudio.Postgres.Services.Relationships;

/// <summary>
/// The Relationships graph's rules for a Postgres database that may hold a Marten store's own tables (<see cref="IRelationshipGraphRules" />): the
/// <c>mt_</c> bookkeeping tables are dropped from the graph, a key's <c>tenant_id</c> half is the scope and not the relationship, and an
/// <c>mt_doc_</c> table no mapping claims is a discovered collection that stays reportable. Today's rules, verbatim: a Postgres-only host and a Marten
/// host behave as they always have.
/// </summary>
internal sealed class PostgresRelationshipGraphRules : IRelationshipGraphRules
{
    /// <summary>The tenant column, which a conjoined-to-conjoined key carries as its second half.</summary>
    private const string TenantColumn = "tenant_id";

    /// <summary>The prefix of a Marten document table, which the <c>mt_</c> bookkeeping rule leaves reportable.</summary>
    private const string DocumentTablePrefix = "mt_doc_";

    /// <summary>
    /// Whether a table is Marten's own bookkeeping rather than one of this application's collections.
    /// </summary>
    /// <remarks>
    /// The <c>mt_</c> prefix minus the <c>mt_doc_</c> one: <c>mt_events</c>, <c>mt_streams</c>,
    /// <c>mt_event_progression</c>, <c>mt_hilo</c> and the rest. A document table that no mapping claims
    /// is a different thing entirely and stays reportable, because a discovered collection with a foreign
    /// key on it is exactly the kind of thing somebody wants to be told about.
    /// </remarks>
    /// <param name="table">The unqualified table name.</param>
    internal static bool IsMartenBookkeeping(string table) =>
        table.StartsWith("mt_", StringComparison.OrdinalIgnoreCase) &&
        !table.StartsWith(DocumentTablePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The column the relationship is really about, for a key between two document types.
    /// </summary>
    /// <remarks>
    /// A conjoined-to-conjoined key is <c>(column, tenant_id)</c>: the tenant half is the scope, not the
    /// relationship, and drawing an edge labelled <c>tenant_id</c> would describe every such key
    /// identically.
    /// </remarks>
    /// <param name="columns">The key's columns.</param>
    internal static string PrimaryColumnOf(IReadOnlyList<string> columns)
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
    public bool IsBookkeeping(string table) => IsMartenBookkeeping(table);

    /// <inheritdoc />
    public string PrimaryColumn(IReadOnlyList<string> columns) => PrimaryColumnOf(columns);

    /// <inheritdoc />
    public bool IsDiscoveredCollection(string table) => table.StartsWith(DocumentTablePrefix, StringComparison.OrdinalIgnoreCase);
}
