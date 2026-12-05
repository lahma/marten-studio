using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>Which soft-deleted rows a document read shows.</summary>
internal enum FisherDeletedFilter
{
    /// <summary>The live rows only: the default.</summary>
    Hide,

    /// <summary>Live and soft-deleted rows.</summary>
    Include,

    /// <summary>The soft-deleted rows only.</summary>
    Only,
}

/// <summary>
/// Reads of one document table (<c>fi_doc_&lt;alias&gt;</c>): a page by id keyset, one document, a bounded count. Each answers <see langword="null" /> when the file has no such table - "not created" -
/// and names only columns the file has: a duplicated field is a generated column and is read like any other.
/// </summary>
/// <remarks>
/// Under conjoined tenancy the table has <c>tenant_id</c>, first in its key: a read with a tenant carries it in its predicate, and a read of every tenant orders and pages by <c>(id, tenant_id)</c>
/// so the keyset is unique. An id is a typed value - a <see cref="Guid" /> binds as lowercase text, a number as an integer, a string as it is.
/// </remarks>
internal static class FisherDocumentQueries
{
    private const string Alias = "d";

    private static readonly HashSet<string> KnownColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "tenant_id", "data", "dotnet_type", "doc_type", "last_modified", "is_deleted", "deleted_at", "guid_version", "revision",
        "created_at", "correlation_id", "causation_id", "last_modified_by", "headers", "data#bytes",
    };

    /// <summary>One page of the table, ordered by id (then tenant), after <paramref name="afterId" />.</summary>
    /// <param name="table">The document table, settled against the file.</param>
    /// <param name="tenantId">The tenant to read, or <see langword="null" /> for every tenant of a conjoined table.</param>
    /// <param name="deleted">Which soft-deleted rows to show; ignored where the table does not soft-delete.</param>
    /// <param name="docType">A hierarchy's type alias to keep, or <see langword="null" />.</param>
    /// <param name="afterId">The id the page starts after, typed (a Guid, a number or a string).</param>
    /// <param name="afterTenantId">With no tenant, the tenant of the row the page starts after.</param>
    /// <param name="maxInlineBytes">The most bytes of a document's JSON the page brings back (the module's <c>MaxInlineValueBytes</c>): a larger document's <c>Json</c> is <see langword="null" /> and its size is beside it.</param>
    /// <param name="limit">The page's size, bounded.</param>
    public static FisherStatement? BuildPage(
        FisherTableInfo table,
        string? tenantId,
        FisherDeletedFilter deleted,
        string? docType,
        object? afterId,
        string? afterTenantId,
        int maxInlineBytes,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.HasAll("id", "data"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ");
        AppendColumns(writer, table, maxInlineBytes);
        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        AppendWhere(writer, table, tenantId, deleted, docType);

        bool tenantKeyed = table.Has("tenant_id") && tenantId is null;

        if (afterId is not null)
        {
            if (tenantKeyed && afterTenantId is not null)
            {
                writer.Append("  and (").Column(Alias, "id").Append(", ").Column(Alias, "tenant_id").Append(") > (").Value(afterId).Append(", ").Value(afterTenantId).Line(")");
            }
            else
            {
                writer.Append("  and ").Column(Alias, "id").Append(" > ").Value(afterId).Line("");
            }
        }

        writer.Append("order by ").Column(Alias, "id");

        if (tenantKeyed)
        {
            writer.Append(", ").Column(Alias, "tenant_id");
        }

        writer.Append("\nlimit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>One document by id, with its whole JSON, for one tenant.</summary>
    /// <exception cref="InvalidOperationException">The table is keyed by tenant and no tenant was given: one id is one document of each tenant, and no tenant's is the first.</exception>
    public static FisherStatement? BuildOne(FisherTableInfo table, object id, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(id);

        if (table.IsTenantKeyed && tenantId is null)
        {
            throw new InvalidOperationException(FisherWords.DocumentNeedsOneTenant);
        }

        if (!table.HasAll("id", "data"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ");
        AppendColumns(writer, table, maxInlineBytes: null);
        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "id").Append(" = ").Value(id).Line("");
        AppendTenant(writer, table, tenantId);
        writer.Append("order by ");

        if (table.Has("tenant_id"))
        {
            writer.Column(Alias, "tenant_id").Append("\n");
        }
        else
        {
            writer.Column(Alias, "id").Append("\n");
        }

        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>How many rows the read matches, counted up to <paramref name="cap" /> so a large table is not scanned whole.</summary>
    public static FisherStatement? BuildCount(FisherTableInfo table, string? tenantId, FisherDeletedFilter deleted, string? docType, int cap)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.HasAll("id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Line("select count(*) as n from (").Append("select 1 from ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        AppendWhere(writer, table, tenantId, deleted, docType);
        writer.Append("limit ").Value(FisherSqlText.Limit(cap, int.MaxValue)).Append(")");

        return writer.Build();
    }

    /// <summary>Maps a row of a <see cref="BuildPage" /> or <see cref="BuildOne" /> read.</summary>
    public static FisherDocumentRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        List<KeyValuePair<string, object?>> extra = [];

        foreach (string name in row.Names)
        {
            if (!KnownColumns.Contains(name))
            {
                extra.Add(new KeyValuePair<string, object?>(name, row.Value(name)));
            }
        }

        return new FisherDocumentRow(
            row.Text("id") ?? string.Empty,
            row.Text("tenant_id"),
            row.Text("data"),
            row.Long(FisherSqlText.SizeColumn("data")),
            row.Text("dotnet_type"),
            row.Text("doc_type"),
            row.Moment("last_modified"),
            row.Flag("is_deleted"),
            row.Moment("deleted_at"),
            row.Text("guid_version"),
            row.Long("revision"),
            row.Moment("created_at"),
            row.Text("correlation_id"),
            row.Text("causation_id"),
            row.Text("last_modified_by"),
            row.Text("headers"),
            extra);
    }

    private static void AppendColumns(FisherStatementWriter writer, FisherTableInfo table, int? maxInlineBytes)
    {
        bool first = true;

        foreach (string column in table.Columns)
        {
            if (!first)
            {
                writer.Append(", ");
            }

            first = false;

            if (maxInlineBytes is { } cap && string.Equals(column, "data", StringComparison.OrdinalIgnoreCase))
            {
                writer.CappedValue(Alias, column, cap);
            }
            else
            {
                writer.Column(Alias, column);
            }
        }
    }

    private static void AppendWhere(FisherStatementWriter writer, FisherTableInfo table, string? tenantId, FisherDeletedFilter deleted, string? docType)
    {
        writer.Line("where 1 = 1");
        AppendTenant(writer, table, tenantId);

        if (table.Has("is_deleted") && deleted != FisherDeletedFilter.Include)
        {
            writer.Append("  and ").Column(Alias, "is_deleted").Line(deleted == FisherDeletedFilter.Only ? " = 1" : " = 0");
        }

        if (docType is not null && table.Has("doc_type"))
        {
            writer.Append("  and ").Column(Alias, "doc_type").Append(" = ").Value(docType).Line("");
        }
    }

    private static void AppendTenant(FisherStatementWriter writer, FisherTableInfo table, string? tenantId)
    {
        if (tenantId is not null && table.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }
    }
}
