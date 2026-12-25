using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services.Events;

// Dead letters: read-only, and the four members that would change them. In a file of its own; the class's documentation is FisherEventDataService.cs's.
internal sealed partial class FisherEventDataService
{
    internal const string DiscardAction = "Discard dead letter";
    internal const string SkipEventAction = "Skip event";
    internal const string SkipGroupAction = "Skip dead-letter group";
    internal const string RewindAction = "Rewind subscription";

    /// <summary>The dead letters hidden by the host, if it hides them (<c>IsDocumentTypeVisible</c> about the dead-letter document), and the failure of asking, if it failed.</summary>
    private bool DeadLettersVisible() => DeadLetterVisibility.IsVisible(settings.IsDocumentTypeVisible, out _);

    /// <inheritdoc />
    public async Task<DeadLetterPage> ListDeadLettersAsync(StudioScope scope, DeadLetterQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            if (!DeadLettersVisible())
            {
                return DeadLetterPage.Hidden;
            }

            int pageSize = Math.Clamp(query.PageSize, 1, MaxDeadLetterPageSize);
            string? projection = string.IsNullOrWhiteSpace(query.ProjectionName) ? null : query.ProjectionName;
            string? shard = string.IsNullOrWhiteSpace(query.ShardName) ? null : query.ShardName;
            string? exception = string.IsNullOrWhiteSpace(query.ExceptionType) ? null : query.ExceptionType;
            int offset = Math.Max(0, query.Offset);

            return await reads.ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    if (query.Group is { } group)
                    {
                        return ReadGroupPage(connection, schema, resolved, query, group, projection, shard, exception, offset, pageSize);
                    }

                    FisherStatement? statement = FisherDeadLetterQueries.BuildList(
                        schema, resolved.TenantId, projection, shard, exception, query.EventSequence, offset, FisherDeadLetterQueries.MaxMessageCharacters, pageSize + 1);

                    if (statement is null)
                    {
                        return DeadLetterPage.Empty;
                    }

                    List<DeadLetterRow> rows = [.. FisherReads.Rows(connection, statement, FisherDeadLetterQueries.Read).Select(ToDeadLetterRow)];

                    return Paged(rows, pageSize, lettersCut: false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return DeadLetterPage.Failed(Describe(exception, scope, "list the dead letters"));
        }
    }

    /// <inheritdoc />
    public async Task<long?> CountDeadLettersAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            if (!DeadLettersVisible())
            {
                return null;
            }

            // Fisher's fi_dead_letters has a tenant column, so a tenant-scoped visitor's badge is their own letters' count (the table records the tenant the failing event belonged to).
            return await reads.ReadAsync(
                resolved,
                (connection, schema) => FisherDeadLetterQueries.BuildCount(schema, resolved.TenantId, null, null, 1_000_000) is { } statement
                    ? FisherReads.Scalar(connection, statement) is long count ? count : 0
                    : 0,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            logger.LogDebug(exception, "Data Studio could not count the dead letters");
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<DeadLetterGroupList> ListDeadLetterGroupsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        try
        {
            FisherResolvedScope resolved = await this.scope.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

            if (!DeadLettersVisible())
            {
                return DeadLetterGroupList.Hidden;
            }

            DeadLetterGroupList read = await groups.GetAsync(new ScopeKey(resolved), token => ReadGroupsAsync(resolved, token), cancellationToken).ConfigureAwait(false);

            return read.Groups.Count == 0 ? read : await NameVisibleTenantsAsync(resolved, read, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return DeadLetterGroupList.Failed(Describe(exception, scope, "group the dead letters"));
        }
    }

    /// <inheritdoc />
    public Task<DeadLetterGroupSkipPlan> DescribeDeadLetterGroupSkipAsync(StudioScope scope, DeadLetterGroupKey group, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(group);

        // A describe is not a write and is not audited; it is refused as the write would be: Fisher never enables the capability, and says why.
        try
        {
            capabilities.Require(StudioCapability.ManageDeadLetters);
        }
        catch (StudioCapabilityDeniedException denied)
        {
            return Task.FromResult(DeadLetterGroupSkipPlan.Refused(denied.Message));
        }

        return Task.FromResult(DeadLetterGroupSkipPlan.Refused(Words.SkippingOffMessage));
    }

    /// <inheritdoc />
    public Task DiscardDeadLetterAsync(StudioScope scope, Guid id, CancellationToken cancellationToken = default) =>
        RefuseDeadLetterWriteAsync(scope, DiscardAction, id.ToString("D"), cancellationToken);

    /// <inheritdoc />
    public Task SkipEventAsync(StudioScope scope, long sequence, CancellationToken cancellationToken = default) =>
        RefuseDeadLetterWriteAsync(scope, SkipEventAction, sequence.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);

    /// <inheritdoc />
    public async Task<long> SkipDeadLetterGroupAsync(StudioScope scope, DeadLetterGroupKey group, string confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);

        await RefuseDeadLetterWriteAsync(scope, SkipGroupAction, group.Describe(Words), cancellationToken).ConfigureAwait(false);

        return 0;
    }

    /// <inheritdoc />
    public Task RewindSubscriptionAsync(StudioScope scope, string projectionName, long eventSequence, CancellationToken cancellationToken = default) =>
        RefuseDeadLetterWriteAsync(scope, RewindAction, StudioLogValue.Cap(projectionName) ?? string.Empty, cancellationToken);

    /// <summary>
    /// Refuses a dead-letter write the way every write is gated (hard rule 5): the capability first, audited as denied. Fisher 2.0.0 has no API to discard, skip or replay a dead letter, so the capability is never
    /// enabled and this always ends in <see cref="StudioCapabilityDeniedException" />; the sentence after it is only for a caller that got past the guard some other way.
    /// </summary>
    private async Task RefuseDeadLetterWriteAsync(StudioScope scope, string action, string target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        await gate.AuthorizeAsync(StudioCapability.ManageDeadLetters, scope, action, target, cancellationToken: cancellationToken).ConfigureAwait(false);

        throw new StudioSentenceException(Words.SkippingOffMessage);
    }

    private DeadLetterPage ReadGroupPage(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        FisherSchema schema,
        FisherResolvedScope resolved,
        DeadLetterQuery query,
        DeadLetterGroupKey group,
        string? projection,
        string? shard,
        string? exception,
        int offset,
        int pageSize)
    {
        int window = groups.LettersGrouped;

        if (FisherDeadLetterQueries.BuildGroupRows(schema, resolved.TenantId, DeadLetterFingerprint.MaxInputLength, window + 1) is not { } statement)
        {
            return DeadLetterPage.Empty;
        }

        // The group's letters are those among the newest the grouped view groups, which is what its counts are of; its fingerprint is a function of the message, so it is matched here.
        List<FisherDeadLetterRow> read = FisherReads.Rows(connection, statement, FisherDeadLetterQueries.Read);
        bool lettersCut = read.Count > window;

        List<DeadLetterRow> rows =
        [
            .. read.Take(window)
                .Where(row => InGroup(row, group)
                    && (projection is null || row.ProjectionName == projection)
                    && (shard is null || row.ShardName == shard)
                    && (exception is null || (row.ExceptionType ?? string.Empty).Contains(exception, StringComparison.OrdinalIgnoreCase))
                    && (query.EventSequence is not { } sequence || row.EventSequence == sequence))
                .Skip(offset)
                .Take(pageSize + 1)
                .Select(ToDeadLetterRow),
        ];

        return Paged(rows, pageSize, lettersCut);
    }

    private static bool InGroup(FisherDeadLetterRow row, DeadLetterGroupKey group) =>
        string.Equals(row.ProjectionName, group.ProjectionName, StringComparison.Ordinal)
        && string.Equals(row.ShardName, group.ShardName, StringComparison.Ordinal)
        && string.Equals(row.EventType, group.EventType, StringComparison.Ordinal)
        && string.Equals(row.ExceptionType, group.ExceptionType, StringComparison.Ordinal)
        && string.Equals(DeadLetterFingerprint.Of(row.ExceptionMessage), group.Fingerprint, StringComparison.Ordinal);

    private static DeadLetterPage Paged(List<DeadLetterRow> rows, int pageSize, bool lettersCut)
    {
        bool hasMore = rows.Count > pageSize;

        if (hasMore)
        {
            rows.RemoveRange(pageSize, rows.Count - pageSize);
        }

        return new DeadLetterPage(rows, hasMore) { LettersCut = lettersCut };
    }

    private static DeadLetterRow ToDeadLetterRow(FisherDeadLetterRow row) =>
        new(
            Guid.TryParse(row.Id, out Guid id) ? id : Guid.Empty,
            row.ProjectionName,
            row.ShardName,
            row.Timestamp ?? default,
            row.ExceptionType ?? string.Empty,
            row.ExceptionMessage ?? string.Empty,
            row.EventSequence,
            row.TenantId ?? string.Empty);

    private Task<DeadLetterGroupList> ReadGroupsAsync(FisherResolvedScope resolved, CancellationToken cancellationToken) =>
        reads.ReadAsync(
            resolved,
            (connection, schema) =>
            {
                DateTimeOffset readAt = timeProvider.GetUtcNow();

                if (FisherDeadLetterQueries.BuildGroupRows(schema, resolved.TenantId, DeadLetterFingerprint.MaxInputLength, groups.LettersGrouped + 1) is not { } statement)
                {
                    // No table: the daemon never recorded one, and the studio never creates it.
                    return DeadLetterGroupList.Empty with { ReadAt = readAt };
                }

                IEnumerable<DeadLetterGroupRow> rows = FisherReads.Rows(connection, statement, FisherDeadLetterQueries.Read)
                    .Select(static x => new DeadLetterGroupRow(
                        x.ProjectionName,
                        x.ShardName,
                        x.ExceptionType,
                        x.TenantId,
                        x.Timestamp,
                        x.ExceptionMessage,
                        x.EventType,
                        EventSkipped: null,
                        EventKey: x.TenantId + "|" + x.EventSequence.ToString(System.Globalization.CultureInfo.InvariantCulture)));

                // Fisher records no skipped events, so the group list says "skipped" of nothing and offers no skip.
                return DeadLetterGrouping.Group(rows, groups.LettersGrouped, DeadLetterGroupLimits.MaxGroups, readAt, recordsSkips: false) with { SkippingEnabled = false };
            },
            cancellationToken);

    private async Task<DeadLetterGroupList> NameVisibleTenantsAsync(FisherResolvedScope resolved, DeadLetterGroupList read, CancellationToken cancellationToken)
    {
        string[] names = [.. read.Groups.SelectMany(static x => x.TenantNames).Distinct(StringComparer.Ordinal)];

        if (names.Length == 0)
        {
            return read;
        }

        string storeKey = resolved.StoreKey;
        string identity = resolved.Database.Identity;

        HashSet<string> visible = new(
            await authorization.FilterAsync(names, tenant => new StudioScope(storeKey, identity, tenant), take: null, cancellationToken).ConfigureAwait(false),
            StringComparer.Ordinal);

        return visible.Count == names.Length
            ? read
            : read with { Groups = [.. read.Groups.Select(group => group with { TenantNames = [.. group.TenantNames.Where(visible.Contains)] })] };
    }
}
