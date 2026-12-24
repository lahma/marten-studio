using DataStudio.Database.Services;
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

/// <summary>What a list is sorted by.</summary>
internal enum FisherSortKind
{
    /// <summary>The id.</summary>
    Id,

    /// <summary>A physical column of the table: a metadata column or a duplicated field (a generated column).</summary>
    Column,

    /// <summary>A property of the document, read with <c>json_extract</c>.</summary>
    Json,
}

/// <summary>The sort key of a list: a kind, and the column or the property path it names.</summary>
/// <param name="Kind">What the key is.</param>
/// <param name="Column">The physical column, for <see cref="FisherSortKind.Column" />.</param>
/// <param name="JsonPath">The property names, for <see cref="FisherSortKind.Json" />.</param>
internal sealed record FisherListSort(FisherSortKind Kind, string? Column = null, IReadOnlyList<string>? JsonPath = null)
{
    /// <summary>Sorted by id.</summary>
    public static FisherListSort ById { get; } = new(FisherSortKind.Id);
}

/// <summary>Where the next page of a list starts: the last row's sort value as text (<see langword="null" /> for SQL null) and its id, with its tenant joined on where the table is keyed by tenant.</summary>
/// <param name="SortValue">The last row's sort value.</param>
/// <param name="LastId">The last row's id (<see cref="FisherDocumentQueries.JoinCursorId" />).</param>
internal sealed record FisherListCursor(string? SortValue, string LastId);

/// <summary>What a documents list reads.</summary>
/// <param name="Table">The document table, settled against the file.</param>
/// <param name="TenantId">The tenant, or <see langword="null" /> for every tenant of a conjoined table.</param>
/// <param name="Deleted">Which soft-deleted rows to show.</param>
/// <param name="DocType">A hierarchy's subclass alias, or <see langword="null" />.</param>
/// <param name="Columns">The physical columns to show, beyond the id and the badge columns.</param>
/// <param name="JsonPaths">The document properties to show, each a path of names.</param>
/// <param name="Sort">The sort key.</param>
/// <param name="Descending">Whether the sort is descending.</param>
/// <param name="Cursor">The keyset cursor, or <see langword="null" />.</param>
/// <param name="Offset">The offset, when there is no cursor.</param>
/// <param name="Limit">The rows to read.</param>
/// <param name="MaxInlineBytes">The most bytes of a document's JSON a row brings back.</param>
/// <param name="BindId">Turns an id as text into the typed value the table's id column is compared with, or <see langword="null" /> when it does not fit.</param>
internal sealed record FisherListRequest(
    FisherTableInfo Table,
    string? TenantId,
    FisherDeletedFilter Deleted,
    string? DocType,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> JsonPaths,
    FisherListSort Sort,
    bool Descending,
    FisherListCursor? Cursor,
    int Offset,
    int Limit,
    int MaxInlineBytes,
    Func<string, object?> BindId);

/// <summary>One row of a documents list.</summary>
/// <param name="Id">The id as text.</param>
/// <param name="TenantId">The tenant, where the table has one.</param>
/// <param name="Json">The document's JSON, or <see langword="null" /> when it is larger than the cap.</param>
/// <param name="JsonBytes">The document's size in bytes.</param>
/// <param name="DocType">The subclass alias, where the table is a hierarchy.</param>
/// <param name="LastModified">When the row was last written, where the table keeps it.</param>
/// <param name="IsDeleted">Whether the row is soft-deleted.</param>
/// <param name="SortValue">The sort value as text, or <see langword="null" /> for SQL null and for a list sorted by id.</param>
/// <param name="Cells">The chosen columns' and properties' values as text, in the order they were asked for.</param>
/// <param name="SortType">For a list sorted by a document property, the SQLite type of its value in this row (<c>json_type</c>); otherwise <see langword="null" />.</param>
internal sealed record FisherListRow(string Id, string? TenantId, string? Json, long JsonBytes, string? DocType, DateTimeOffset? LastModified, bool IsDeleted, string? SortValue, IReadOnlyList<string?> Cells, string? SortType = null);

/// <summary>One row a probe found: the tenant, the subclass alias and whether the row is soft-deleted.</summary>
/// <param name="TenantId">The tenant, where the table has one.</param>
/// <param name="DocType">The subclass alias, where the table is a hierarchy.</param>
/// <param name="IsDeleted">Whether the row is soft-deleted.</param>
internal sealed record FisherFindRow(string? TenantId, string? DocType, bool IsDeleted);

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
            throw new StudioSentenceException(FisherWords.DocumentNeedsOneTenant);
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

    /// <summary>Whether a column is one Fisher always writes or an option adds - not a duplicated field.</summary>
    /// <param name="column">The column's name.</param>
    public static bool IsStandardColumn(string column) => KnownColumns.Contains(column);

    /// <summary>The most tenants of one id a probe reads: one more than the studio shows, so "and more" can be said.</summary>
    internal const int FindLimit = 21;

    /// <summary>
    /// The path of a property of the document as SQLite's <c>json_extract</c> takes it (<c>$."Address"."City"</c>), or <see langword="null" /> when a segment cannot be quoted safely. The path is bound as a
    /// parameter, never spelled into the statement.
    /// </summary>
    /// <param name="segments">The property names, outermost first.</param>
    public static string? JsonPath(IReadOnlyList<string> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);

        if (segments.Count == 0)
        {
            return null;
        }

        System.Text.StringBuilder path = new("$");

        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment.Any(static x => x is '"' or '\\' || char.IsControl(x)))
            {
                return null;
            }

            path.Append(".\"").Append(segment).Append('"');
        }

        return path.ToString();
    }

    /// <summary>
    /// One page of the table as the documents list reads it: the badge columns the page always needs, the capped JSON, the chosen columns and JSON properties, and the sort value, ordered by the sort with the
    /// id (then the tenant) as the tiebreaker, nulls last.
    /// </summary>
    /// <param name="request">What the list asks for.</param>
    /// <exception cref="ArgumentException">The cursor's value does not fit the sort column, or the sort names a property that cannot be quoted.</exception>
    public static FisherStatement? BuildList(FisherListRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        FisherTableInfo table = request.Table;

        if (!table.HasAll("id", "data"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "id");

        HashSet<string> selected = new(StringComparer.OrdinalIgnoreCase) { "id" };

        foreach (string column in Badges.Concat(request.Columns))
        {
            if (table.Has(column) && !string.Equals(column, "data", StringComparison.OrdinalIgnoreCase) && selected.Add(column))
            {
                writer.Append(", ").Column(Alias, column);
            }
        }

        writer.Append(", ").CappedValue(Alias, "data", request.MaxInlineBytes);

        for (int i = 0; i < request.JsonPaths.Count; i++)
        {
            string path = JsonPath(request.JsonPaths[i]) ?? throw new ArgumentException("A property name that cannot be quoted.", nameof(request));
            writer.Append(", ");
            AppendJsonValue(writer, path);
            writer.Append(" as ").Identifier(JsonColumn(i));
        }

        bool sorted = request.Sort.Kind != FisherSortKind.Id;

        if (sorted)
        {
            writer.Append(", ");
            AppendSort(writer, table, request.Sort);
            writer.Append(" as ").Identifier(SortColumn);

            // The storage class of a property's value rides beside it: SQLite orders every number before every text, so the next page must compare with a value of the type this one read.
            if (request.Sort.Kind == FisherSortKind.Json)
            {
                writer.Append(", json_type(").Column(Alias, "data").Append(", ").Value(JsonPath(request.Sort.JsonPath ?? []) ?? throw new ArgumentException("A property name that cannot be quoted.", nameof(request))).Append(") as ").Identifier(SortTypeColumn);
            }
        }

        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        AppendWhere(writer, table, request.TenantId, request.Deleted, request.DocType);

        bool tenantKeyed = table.Has("tenant_id") && request.TenantId is null;
        string op = request.Descending ? "<" : ">";

        if (request.Cursor is { } cursor)
        {
            string text = request.Sort.Kind == FisherSortKind.Id ? string.Empty : cursor.SortValue ?? string.Empty;
            (string lastId, string? lastTenant) = tenantKeyed ? SplitCursorId(cursor.LastId) : (cursor.LastId, null);
            object id = request.BindId(lastId) ?? throw new ArgumentException("The cursor's id does not fit the id column.", nameof(request));

            // The tiebreaker is the id, then the tenant where one id may be in several tenants' rows.
            void AppendTie()
            {
                if (tenantKeyed && lastTenant is not null)
                {
                    writer.Append("(").Column(Alias, "id").Append(", ").Column(Alias, "tenant_id").Append(") ").Append(op).Append(" (").Value(id).Append(", ").Value(lastTenant).Append(")");
                }
                else
                {
                    writer.Column(Alias, "id").Append(" ").Append(op).Append(" ").Value(id);
                }
            }

            if (!sorted)
            {
                writer.Append("  and ");
                AppendTie();
                writer.Line("");
            }
            else if (cursor.SortValue is null)
            {
                writer.Append("  and (");
                AppendSort(writer, table, request.Sort);
                writer.Append(" is null and ");
                AppendTie();
                writer.Line(")");
            }
            else
            {
                writer.Append("  and (");
                AppendSort(writer, table, request.Sort);
                writer.Append(" ").Append(op).Append(" ");
                AppendSortValue(writer, table, request.Sort, text);
                writer.Append(" or (");
                AppendSort(writer, table, request.Sort);
                writer.Append(" = ");
                AppendSortValue(writer, table, request.Sort, text);
                writer.Append(" and ");
                AppendTie();
                writer.Append(") or ");
                AppendSort(writer, table, request.Sort);
                writer.Line(" is null)");
            }
        }

        string direction = request.Descending ? " desc" : " asc";
        writer.Append("order by ");

        if (sorted)
        {
            AppendSort(writer, table, request.Sort);
            writer.Append(direction).Append(" nulls last, ");
        }

        writer.Column(Alias, "id").Append(direction);

        if (tenantKeyed)
        {
            writer.Append(", ").Column(Alias, "tenant_id").Append(direction);
        }

        writer.Append("\nlimit ").Value(FisherSqlText.Limit(request.Limit));

        if (request.Cursor is null && request.Offset > 0)
        {
            writer.Append(" offset ").Value(request.Offset);
        }

        return writer.Build();
    }

    /// <summary>Maps a row of a <see cref="BuildList" /> read: the cells follow <see cref="FisherListRequest.Columns" /> and then <see cref="FisherListRequest.JsonPaths" />.</summary>
    public static FisherListRow ReadListRow(FisherRecord row, FisherListRequest request)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(request);

        List<string?> cells = [];

        foreach (string column in request.Columns)
        {
            cells.Add(row.Text(column));
        }

        for (int i = 0; i < request.JsonPaths.Count; i++)
        {
            cells.Add(row.Text(JsonColumn(i)));
        }

        return new FisherListRow(
            row.Text("id") ?? string.Empty,
            row.Text("tenant_id"),
            row.Text("data"),
            row.Long(FisherSqlText.SizeColumn("data")) ?? 0,
            row.Text("doc_type"),
            row.Moment("last_modified"),
            row.Flag("is_deleted") ?? false,
            request.Sort.Kind == FisherSortKind.Id ? null : row.Text(SortColumn),
            cells,
            request.Sort.Kind == FisherSortKind.Json ? row.Text(SortTypeColumn) : null);
    }

    /// <summary>
    /// The newest documents of every table that keeps <c>last_modified</c>: one branch a table, each ordered and limited on its own, then the union ordered and limited again. The read is a scan where the
    /// host declared no index on the column, so the caller runs it under the connection's own query timeout.
    /// </summary>
    /// <param name="tables">The collections' aliases and tables.</param>
    /// <param name="tenantId">The tenant to read, or <see langword="null" /> for every tenant.</param>
    /// <param name="perTable">The most rows a table contributes.</param>
    /// <param name="total">The most rows the read answers.</param>
    public static FisherStatement? BuildRecent(IReadOnlyList<KeyValuePair<string, FisherTableInfo>> tables, string? tenantId, int perTable, int total)
    {
        ArgumentNullException.ThrowIfNull(tables);

        FisherStatementWriter writer = new();
        bool first = true;

        foreach (KeyValuePair<string, FisherTableInfo> entry in tables)
        {
            FisherTableInfo table = entry.Value;

            if (!table.HasAll("id", "last_modified"))
            {
                continue;
            }

            writer.Append(first ? "select * from (" : "\nunion all\nselect * from (");
            first = false;
            writer.Append("select ").Value(entry.Key).Append(" as ").Identifier("alias").Append(", ").Column(Alias, "id").Append(" as ").Identifier("id").Append(", ").Column(Alias, "last_modified").Append(" as ").Identifier("last_modified");

            // The row's own tenant, where the table keeps one: one id lives under many tenants, so the list keys and links its rows by it.
            writer.Append(", ");

            if (table.Has("tenant_id"))
            {
                writer.Column(Alias, "tenant_id");
            }
            else
            {
                writer.Append("null");
            }

            writer.Append(" as ").Identifier("tenant_id");
            writer.Append(" from ").Append(table.Quoted).Append(" as ").Identifier(Alias).Append(" where 1 = 1");
            AppendFilter(writer, table, tenantId, FisherDeletedFilter.Hide, null);
            writer.Append(" order by ").Column(Alias, "last_modified").Append(" desc limit ").Value(FisherSqlText.Limit(perTable)).Append(")");
        }

        if (first)
        {
            return null;
        }

        writer.Append("\norder by ").Identifier("last_modified").Append(" desc, ").Identifier("alias").Append(", ").Identifier("id").Append("\nlimit ").Value(FisherSqlText.Limit(total));

        return writer.Build();
    }

    /// <summary>Whether a row with this id is in the table, for one tenant when the table is keyed by tenant and one is given: <c>select 1 ... limit 1</c>, which reads no document.</summary>
    public static FisherStatement? BuildExists(FisherTableInfo table, object id, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(id);

        if (!table.HasAll("id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select 1 as one from ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "id").Append(" = ").Value(id).Line("");
        AppendTenant(writer, table, tenantId);
        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>
    /// The rows that hold an id, for the probes: the tenant, the subclass and whether the row is soft-deleted, at most <see cref="FindLimit" />. With <paramref name="tenantId" /> one tenant is read, with
    /// <paramref name="onlyTenants" /> only those, and with neither every tenant of a conjoined table. No document is read.
    /// </summary>
    /// <param name="table">The document table.</param>
    /// <param name="id">The id, typed.</param>
    /// <param name="tenantId">The selected tenant, or <see langword="null" />.</param>
    /// <param name="onlyTenants">The tenants a visitor under a policy may read, or <see langword="null" />.</param>
    /// <param name="limit">The most rows read, bounded by <see cref="FindLimit" />.</param>
    /// <returns><see langword="null" /> when the table is not created, or when <paramref name="onlyTenants" /> names no tenant at all.</returns>
    public static FisherStatement? BuildFind(FisherTableInfo table, object id, string? tenantId, IReadOnlyList<string>? onlyTenants, int limit = FindLimit)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(id);

        if (!table.HasAll("id") || (table.Has("tenant_id") && tenantId is null && onlyTenants is { Count: 0 }))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "id");

        foreach (string column in new[] { "tenant_id", "doc_type", "is_deleted" })
        {
            if (table.Has(column))
            {
                writer.Append(", ").Column(Alias, column);
            }
        }

        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "id").Append(" = ").Value(id).Line("");
        AppendTenant(writer, table, tenantId);

        if (tenantId is null && onlyTenants is not null && table.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" in (");

            for (int i = 0; i < onlyTenants.Count; i++)
            {
                writer.Append(i == 0 ? string.Empty : ", ").Value(onlyTenants[i]);
            }

            writer.Line(")");
        }

        writer.Append("order by ");

        if (table.Has("tenant_id"))
        {
            writer.Column(Alias, "tenant_id");
        }
        else
        {
            writer.Column(Alias, "id");
        }

        writer.Append("\nlimit ").Value(FisherSqlText.Limit(limit, FindLimit));

        return writer.Build();
    }

    /// <summary>Maps a row of a <see cref="BuildFind" /> read.</summary>
    public static FisherFindRow ReadFind(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new FisherFindRow(row.Text("tenant_id"), row.Text("doc_type"), row.Flag("is_deleted") ?? false);
    }

    /// <summary>The type aliases a hierarchy's table holds rows of, in order, at most <paramref name="limit" /> of them.</summary>
    public static FisherStatement? BuildSubclasses(FisherTableInfo table, int limit)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.HasAll("doc_type"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select distinct ").Column(Alias, "doc_type").Append(" as ").Identifier("doc_type").Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Line("where " + FisherSqlText.Quote(Alias) + "." + FisherSqlText.Quote("doc_type") + " is not null");
        writer.Append("order by 1\nlimit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>A cursor's id as the list encodes it for a table keyed by tenant: the id, a unit separator and the tenant. A cursor of another table has no separator and no tenant.</summary>
    public static string JoinCursorId(string id, string? tenantId) => tenantId is null ? id : id + CursorSeparator + tenantId;

    /// <summary>The id and the tenant of a cursor's id (<see cref="JoinCursorId" />).</summary>
    public static (string Id, string? TenantId) SplitCursorId(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        int at = text.LastIndexOf(CursorSeparator);

        return at < 0 ? (text, null) : (text[..at], text[(at + 1)..]);
    }

    private const char CursorSeparator = '\u001F';

    private static readonly string[] Badges = ["tenant_id", "doc_type", "is_deleted", "last_modified"];

    private static void AppendJsonValue(FisherStatementWriter writer, string path) =>
        writer.Append("json_extract(").Column(Alias, "data").Append(", ").Value(path).Append(")");

    private static void AppendSort(FisherStatementWriter writer, FisherTableInfo table, FisherListSort sort)
    {
        if (sort.Kind == FisherSortKind.Json)
        {
            AppendJsonValue(writer, JsonPath(sort.JsonPath ?? []) ?? throw new ArgumentException("A property name that cannot be quoted.", nameof(sort)));
        }
        else if (sort.Kind == FisherSortKind.Column && sort.Column is { } column && table.Has(column))
        {
            writer.Column(Alias, column);
        }
        else
        {
            writer.Column(Alias, "id");
        }
    }

    /// <summary>Appends the cursor's sort value as a parameter of the type the sort expression answers: a number a property holds as a number, a text as text.</summary>
    private static void AppendSortValue(FisherStatementWriter writer, FisherTableInfo table, FisherListSort sort, string text)
    {
        if (sort.Kind == FisherSortKind.Json)
        {
            // The cursor's value is "<kind>:<text>" (JsonCursorValue): json_extract answers a number as a number and a string as text, and SQLite orders every number before every text, so the
            // value is bound as the type the last row's property had - "00123" as a string stays a string.
            if (text.Length < 2 || text[1] != ':')
            {
                throw new ArgumentException("The cursor's value does not carry its type.", nameof(sort));
            }

            string value = text[2..];

            switch (text[0])
            {
                case 'i' when long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long whole):
                    writer.Value(whole);
                    break;
                case 'r' when double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double real) && double.IsFinite(real):
                    writer.Append("cast(").Value(real.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(" as real)");
                    break;
                case 't':
                    writer.Value(value);
                    break;
                default:
                    throw new ArgumentException("The cursor's value does not fit the sort property.", nameof(sort));
            }

            return;
        }

        writer.Value(FisherSqlText.ForColumn(sort.Column is { } column ? table.TypeOf(column) : null, text)
            ?? throw new ArgumentException("The cursor's value does not fit the sort column.", nameof(sort)));
    }

    /// <summary>
    /// A document property's sort value as the keyset cursor carries it: its kind and its text (<c>i:42</c>, <c>r:1.5</c>, <c>t:00123</c>), from the <c>json_type</c> the list read beside it. A property that is
    /// absent or null has no value to carry (<see langword="null" />), and a boolean is read as the integer <c>json_extract</c> answers.
    /// </summary>
    /// <param name="type">The row's <c>json_type</c> of the property.</param>
    /// <param name="value">The row's sort value as text, or <see langword="null" />.</param>
    public static string? JsonCursorValue(string? type, string? value)
    {
        if (value is null)
        {
            return null;
        }

        string kind = type switch
        {
            "integer" or "true" or "false" => "i",
            "real" => "r",
            _ => "t",
        };

        return kind + ":" + value;
    }

    /// <summary>The alias a list read gives the sort value's <c>json_type</c>.</summary>
    internal const string SortTypeColumn = "sort#type";

    /// <summary>The alias a list read gives the sort value.</summary>
    internal const string SortColumn = "sort#value";

    /// <summary>The alias a list read gives the <paramref name="index" />th chosen JSON property.</summary>
    internal static string JsonColumn(int index) => "json#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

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
        AppendFilter(writer, table, tenantId, deleted, docType);
    }

    private static void AppendFilter(FisherStatementWriter writer, FisherTableInfo table, string? tenantId, FisherDeletedFilter deleted, string? docType)
    {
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
