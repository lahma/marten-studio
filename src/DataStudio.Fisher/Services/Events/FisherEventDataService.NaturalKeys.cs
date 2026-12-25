using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

// Finding a stream by its natural key. In a file of its own; the class's documentation is FisherEventDataService.cs's.
internal sealed partial class FisherEventDataService
{
    /// <inheritdoc />
    public async Task<NaturalKeyLookup> FindStreamsByNaturalKeyAsync(
        StudioScope scope,
        string value,
        bool includeArchived,
        IReadOnlyList<string>? tenants,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (string.IsNullOrWhiteSpace(value))
        {
            return NaturalKeyLookup.None;
        }

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    if (!schema.Streams.Created || schema.NaturalKeyTables.Count == 0)
                    {
                        return NaturalKeyLookup.None;
                    }

                    List<NaturalKeyMatch> matches = [];
                    List<string> searched = [];
                    string prefix = schema.Prefix + "natural_key_";
                    HashSet<string> admitted = tenants is null ? [] : new(tenants, StringComparer.Ordinal);

                    foreach (FisherTableInfo table in schema.NaturalKeyTables)
                    {
                        // Declared and never created (or without its columns): nothing to look up, and nothing here will create it (D54).
                        if (!table.Has("natural_key_value") || !(table.Has("stream_id") || table.Has("stream_key")))
                        {
                            continue;
                        }

                        // Parsed against the column the file has: a word is not a number, so an integer-keyed table is simply not asked about it.
                        if (FisherSqlText.ForColumn(table.TypeOf("natural_key_value"), value) is null)
                        {
                            continue;
                        }

                        string label = table.Name[prefix.Length..];
                        searched.Add(label);

                        if (FisherNaturalKeyQueries.BuildByKey(schema, table, value, resolved.TenantId) is not { } statement)
                        {
                            continue;
                        }

                        foreach (FisherNaturalKeyRow key in FisherReads.Rows(connection, statement, FisherNaturalKeyQueries.Read))
                        {
                            foreach (StreamRow stream in StreamsOfKey(connection, schema, resolved, key))
                            {
                                if ((includeArchived || !stream.IsArchived) && (tenants is null || resolved.TenantId is not null || admitted.Contains(stream.TenantId ?? global::JasperFx.StorageConstants.DefaultTenantId)))
                                {
                                    matches.Add(new NaturalKeyMatch(label, stream));
                                }
                            }
                        }
                    }

                    return new NaturalKeyLookup(matches, searched);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return NaturalKeyLookup.Failed(Describe(exception, scope, "look the stream up by its natural key"));
        }
    }

    /// <summary>
    /// The streams a key names. The key's own tenant is the stream's when it has one; otherwise the tenant is the visitor's, and only a visitor with none asks the file which tenants have the stream (N6, N8):
    /// the key of a stream that two tenants have names both.
    /// </summary>
    private List<StreamRow> StreamsOfKey(Microsoft.Data.Sqlite.SqliteConnection connection, FisherSchema schema, FisherResolvedScope resolved, FisherNaturalKeyRow key)
    {
        if (ParseStreamId(resolved, key.StreamId) is not { } id)
        {
            return [];
        }

        List<string?> tenants = [];

        if (key.TenantId is { } own)
        {
            tenants.Add(own);
        }
        else if (resolved.TenantId is { } selected)
        {
            tenants.Add(selected);
        }
        else if (schema.Streams.IsTenantKeyed || schema.ConjoinedEvents)
        {
            if (TenantsOfStream(schema, id) is { } probe)
            {
                tenants.AddRange(FisherReads.Rows(connection, probe, static row => row.Text("tenant_id")));
            }
        }
        else
        {
            tenants.Add(null);
        }

        List<StreamRow> rows = [];

        foreach (string? tenant in tenants.Distinct())
        {
            if (FisherStreamQueries.BuildOne(schema, id, tenant) is { } statement
                && FisherReads.Rows(connection, statement, FisherStreamQueries.Read).FirstOrDefault() is { } row)
            {
                rows.Add(ToStreamRow(schema, row));
            }
        }

        return rows;
    }
}
