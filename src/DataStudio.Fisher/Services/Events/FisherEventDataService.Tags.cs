using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

// DCB event tags. In a file of its own; the class's documentation is FisherEventDataService.cs's.
internal sealed partial class FisherEventDataService
{
    /// <summary>The most events one tags lookup reads.</summary>
    internal const int MaxTagSequences = 1_000;

    /// <inheritdoc />
    public async Task<EventTagTypeList> ListTagTypesAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            EventTagModel model = FisherEventTags.From(resolved.Store);

            if (model.Storage == EventTagStorage.None)
            {
                return EventTagTypeList.None;
            }

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    // sqlite_stat1 counts every tenant's rows: on a conjoined store a visitor scoped to one tenant is shown no whole-table estimate at all.
                    bool crossTenant = model.IsConjoined && resolved.TenantId is not null;
                    IReadOnlyDictionary<string, long> estimates = FisherEstimateQueries.Read(connection);
                    List<EventTagTypeInfo> types = [];

                    foreach (EventTagTypeModel type in model.Types)
                    {
                        FisherTableInfo table = schema.TagTable(type.Suffix);

                        if (!table.Created)
                        {
                            // Declared and never created: nothing to read, and nothing here will create it.
                            types.Add(new EventTagTypeInfo(
                                type.Name, type.Suffix, type.ValueTypeName, type.AggregateName, type.Table,
                                TableExists: false,
                                EventStoreCount.Unknown,
                                FisherWords.TagTableNotCreatedNote,
                                IndexVerdictLevel.Red,
                                FisherWords.NoTagTableToFilterOn));
                            continue;
                        }

                        EventStoreCount rows = EventStoreCount.Unknown;
                        string? note = Words.CrossTenantEstimateNote;

                        if (!crossTenant)
                        {
                            rows = CountOf(connection, table, estimates);
                            note = rows.Value is null ? FisherWords.TagRowsNotCounted : rows.IsEstimate ? FisherWords.TagRowsEstimated : FisherWords.TagRowsCounted;
                        }

                        bool leads = FisherEventTypeQueries.BuildLeadsAnIndex(table, "value") is { } index && FisherReads.Scalar(connection, index) is not null;

                        types.Add(new EventTagTypeInfo(
                            type.Name, type.Suffix, type.ValueTypeName, type.AggregateName, table.Name,
                            TableExists: true,
                            rows,
                            note,
                            leads ? IndexVerdictLevel.Green : IndexVerdictLevel.Red,
                            leads ? FisherWords.TagTableIndexBacked(table.Name) : Words.TagTableNoIndex(table.Name)));
                    }

                    FisherTableInfo version = schema.Table(schema.Prefix + "dcb_tag_version");
                    EventStoreCount versionRows = version.Created && !crossTenant ? CountOf(connection, version, estimates) : EventStoreCount.Unknown;

                    return new EventTagTypeList(model.Storage, types, version.Created, versionRows, IsConjoined: model.IsConjoined);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventTagTypeList.Failed(Describe(exception, scope, "list the tag types"));
        }
    }

    /// <inheritdoc />
    public async Task<EventTagRead> GetEventTagsAsync(StudioScope scope, IReadOnlyList<long> sequences, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(sequences);

        if (sequences.Count == 0)
        {
            return EventTagRead.Empty;
        }

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            if (FisherEventTags.From(resolved.Store).Storage != EventTagStorage.TagTables)
            {
                return EventTagRead.Empty;
            }

            return await reads.ReadAsync(
                resolved,
                (connection, schema) => new EventTagRead(ReadTagRows(connection, schema, resolved, [.. sequences.Take(MaxTagSequences)])),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return EventTagRead.Failed(Describe(exception, scope, "read the events' tags"));
        }
    }

    private static (FisherTagPredicate? Predicate, string? Error) ResolveTagFilter(FisherResolvedScope resolved, FisherSchema schema, EventTagFilter filter)
    {
        EventTagModel model = FisherEventTags.From(resolved.Store);

        if (model.Storage == EventTagStorage.None)
        {
            return (null, FisherWords.NoTagTypes);
        }

        EventTagTypeModel? type = model.Find(filter.TypeName);

        if (type is null)
        {
            return (null, FisherWords.UnknownTagType(
                StudioLogValue.Cap(filter.TypeName) ?? string.Empty,
                string.Join(", ", model.Types.Select(static x => x.Name + " (\"" + x.Suffix + "\")"))));
        }

        if (!EventTagValues.TryParse(type.SimpleType, filter.Value, out _, out string? error))
        {
            return (null, error);
        }

        FisherTableInfo table = schema.TagTable(type.Suffix);

        return table.HasAll("value", "seq_id")
            ? (new FisherTagPredicate(table, filter.Value), null)
            : (null, FisherWords.TagTableNotInFile(type.Name, table.Name));
    }

    /// <summary>
    /// Attaches the tags to a page of events. They are always read with the page and never deferred: Fisher indexes every tag table's <c>seq_id</c>, so the tags of a page's events are found by event without
    /// reading the table (fisher#491).
    /// </summary>
    private (List<EventRow> Rows, EventTagLoad Load) AttachTags(SqliteConnection connection, FisherSchema schema, FisherResolvedScope resolved, List<EventRow> rows)
    {
        EventTagModel model = FisherEventTags.From(resolved.Store);

        if (model.Storage == EventTagStorage.None)
        {
            return (rows, EventTagLoad.NotApplicable);
        }

        if (rows.Count == 0)
        {
            return (rows, EventTagLoad.Loaded);
        }

        try
        {
            List<EventTagRow> tags = ReadTagRows(connection, schema, resolved, [.. rows.Select(static x => x.Sequence)]);

            return (EventTagView.Merge(rows, tags), EventTagLoad.Loaded);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return (rows, EventTagLoad.Failed(Describe(exception, resolved.Scope, "read the events' tags").Display));
        }
    }

    private static List<EventTagRow> ReadTagRows(SqliteConnection connection, FisherSchema schema, FisherResolvedScope resolved, long[] sequences)
    {
        EventTagModel model = FisherEventTags.From(resolved.Store);
        List<KeyValuePair<string, FisherTableInfo>> tables = [];

        foreach (EventTagTypeModel type in model.Types)
        {
            FisherTableInfo table = schema.TagTable(type.Suffix);

            if (table.HasAll("value", "seq_id"))
            {
                tables.Add(new KeyValuePair<string, FisherTableInfo>(type.Suffix, table));
            }
        }

        if (FisherTagQueries.BuildTagsForEvents(schema, tables, sequences, resolved.TenantId) is not { } statement)
        {
            return [];
        }

        return [.. FisherReads.Rows(connection, statement, FisherTagQueries.ReadForEvent).Select(static x => new EventTagRow(x.SeqId, x.TenantId, new EventTag(x.TagType, x.Value)))];
    }
}
