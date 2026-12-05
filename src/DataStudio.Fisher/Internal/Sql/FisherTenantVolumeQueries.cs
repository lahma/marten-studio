using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>What the volume read of one tenant (or of one whole file) found.</summary>
/// <param name="Documents">The rows of the document tables it counted, or <see langword="null" /> when the store has no created table it could count.</param>
/// <param name="DocumentTables">How many document tables were counted.</param>
/// <param name="DocumentTablesLeftOut">How many created document tables were past <see cref="FisherTenantVolumeQueries.MaxTables" /> and not counted.</param>
/// <param name="Events">The event rows counted, or <see langword="null" /> when the event store is not created or is not kept per tenant.</param>
/// <param name="Streams">The stream rows counted, or <see langword="null" /> as <paramref name="Events" />.</param>
/// <param name="LastSeqId">The highest event sequence, or <see langword="null" /> when there is none.</param>
/// <param name="LastEventAt">When that event was written.</param>
internal sealed record FisherVolume(long? Documents, int DocumentTables, int DocumentTablesLeftOut, long? Events, long? Streams, long? LastSeqId, DateTimeOffset? LastEventAt);

/// <summary>
/// The Tenants page's volumes (hard rule 4: the statements are built here and nowhere else, identifiers are quoted through <see cref="FisherSqlText" />, and the tenant is a parameter). SQLite
/// keeps no per-tenant estimate, so every number here is a <c>count(*)</c>: a scan of the table, which is why the read is authorized like a write (<c>BrowseDatabase</c>), bounded at
/// <see cref="MaxTables" /> document tables and run under the studio's <c>QueryTimeout</c> on the guarded read connection (D52).
/// </summary>
internal static class FisherTenantVolumeQueries
{
    /// <summary>The most document tables one tenant's volume counts: the same bound tenant discovery has.</summary>
    internal const int MaxTables = FisherTenantQueries.MaxTenantedTables;

    private const string TenantColumn = "tenant_id";

    /// <summary>
    /// <c>select count(*)</c> of one table, for one tenant when <paramref name="tenantId" /> is given: the table needs the tenant column then, or <see langword="null" /> is answered (the
    /// table is no tenant's), as it is for a table that is not created.
    /// </summary>
    /// <param name="table">The table, settled against the file.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" /> for every row.</param>
    public static FisherStatement? BuildCount(FisherTableInfo table, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.Created || (tenantId is not null && !table.Has(TenantColumn)))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select count(*) from ").Append(table.Quoted);

        if (tenantId is not null)
        {
            writer.Append(" where ").Identifier(TenantColumn).Append(" = ").Value(tenantId);
        }

        return writer.Build();
    }

    /// <summary>The newest event: its sequence and when it was written, for one tenant when <paramref name="tenantId" /> is given and the table is keyed by tenant.</summary>
    /// <param name="events">The events table, settled against the file.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" /> for every row.</param>
    public static FisherStatement? BuildLastEvent(FisherTableInfo events, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(events);

        if (!events.HasAll("seq_id", "timestamp") || (tenantId is not null && !events.Has(TenantColumn)))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Identifier("seq_id").Append(", ").Identifier("timestamp").Append(" from ").Append(events.Quoted);

        if (tenantId is not null)
        {
            writer.Append(" where ").Identifier(TenantColumn).Append(" = ").Value(tenantId);
        }

        writer.Append(" order by ").Identifier("seq_id").Append(" desc limit 1");

        return writer.Build();
    }

    /// <summary>
    /// What one tenant holds, or - with no tenant - what the whole file holds.
    /// </summary>
    /// <remarks>
    /// With a tenant, a document table without the tenant column is not counted (nobody's rows are in it, the page's footer says so) and the event tables are counted only when
    /// <paramref name="eventsPerTenant" /> says Fisher keeps the events per tenant. With no tenant every created table is counted whole.
    /// </remarks>
    /// <param name="connection">The studio's guarded connection to the file, open.</param>
    /// <param name="schema">The store's tables settled against the file.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" /> for the whole file.</param>
    /// <param name="eventsPerTenant">Whether the event store is conjoined, so that its rows belong to tenants.</param>
    public static FisherVolume Read(SqliteConnection connection, FisherSchema schema, string? tenantId, bool eventsPerTenant)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(schema);

        long? documents = null;
        int counted = 0;
        int leftOut = 0;

        foreach (FisherTableInfo table in schema.Documents)
        {
            if (BuildCount(table, tenantId) is not { } statement)
            {
                continue;
            }

            if (counted >= MaxTables)
            {
                leftOut++;
                continue;
            }

            documents = (documents ?? 0) + (Convert.ToInt64(FisherReads.Scalar(connection, statement), System.Globalization.CultureInfo.InvariantCulture));
            counted++;
        }

        // The event tables belong to a tenant only where they are conjoined; with no tenant they are the file's.
        string? eventTenant = eventsPerTenant ? tenantId : null;
        bool eventsCounted = tenantId is null || eventsPerTenant;

        long? events = eventsCounted && BuildCount(schema.Events, eventTenant) is { } eventStatement
            ? Convert.ToInt64(FisherReads.Scalar(connection, eventStatement), System.Globalization.CultureInfo.InvariantCulture)
            : null;

        long? streams = eventsCounted && BuildCount(schema.Streams, eventTenant) is { } streamStatement
            ? Convert.ToInt64(FisherReads.Scalar(connection, streamStatement), System.Globalization.CultureInfo.InvariantCulture)
            : null;

        long? lastSeq = null;
        DateTimeOffset? lastAt = null;

        if (eventsCounted && BuildLastEvent(schema.Events, eventTenant) is { } lastStatement)
        {
            foreach ((long seq, DateTimeOffset? at) in FisherReads.Rows(connection, lastStatement, static x => (x.Long("seq_id") ?? 0, x.Moment("timestamp"))))
            {
                lastSeq = seq;
                lastAt = at;
            }
        }

        return new FisherVolume(documents, counted, leftOut, events, streams, lastSeq, lastAt);
    }
}
