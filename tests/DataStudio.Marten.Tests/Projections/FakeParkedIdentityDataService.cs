using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The parked identities, as a page is told them: the counts and the page are stated by the test, and every call is recorded with what it was asked.
/// </summary>
internal sealed class FakeParkedIdentityDataService : IParkedIdentityDataService
{
    /// <summary>Whether the store lists its parked identities at all; a store module that parks and does not list answers <see langword="false" />.</summary>
    public bool Lists { get; set; } = true;

    /// <summary>What the counts read answers; a store that does not park, until a test says otherwise.</summary>
    public ParkedCounts Counts { get; set; } = ParkedCounts.Unsupported;

    /// <summary>What every page read answers, whatever it was asked for, when <see cref="Rows" /> is empty and no availability was set.</summary>
    public ParkedAvailability Availability { get; set; } = ParkedAvailability.Available;

    /// <summary>The identities the list holds, newest first; the fake pages them as the real service does.</summary>
    public List<ParkedIdentityRow> Rows { get; } = [];

    /// <summary>The queries the list was asked.</summary>
    public List<ParkedIdentityQuery> Queries { get; } = [];

    /// <summary>The scopes the counts and the list were asked for.</summary>
    public List<StudioScope> Scopes { get; } = [];

    /// <summary>Counts for a store that parks.</summary>
    /// <param name="counts">One entry per projection and shard.</param>
    public FakeParkedIdentityDataService WithCounts(params ParkedCount[] counts)
    {
        Counts = new ParkedCounts(ParkedAvailability.Available, counts);
        return this;
    }

    /// <summary>One row of the list, with everything but the named values set to something plain.</summary>
    public static ParkedIdentityRow Row(
        string identity,
        string projection = "DailySales",
        string shardKey = "All",
        string tenantId = "*DEFAULT*",
        string? exceptionType = "System.InvalidOperationException",
        string? exceptionMessage = "boom",
        DateTimeOffset? parkedAt = null) =>
        new(
            projection,
            1,
            shardKey,
            tenantId,
            identity,
            "Guid",
            42,
            41,
            "Apply",
            exceptionType,
            exceptionMessage,
            "item_added",
            null,
            "stream-1",
            parkedAt ?? new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
            0,
            null,
            null,
            null,
            null);

    /// <inheritdoc />
    public Task<ParkedCounts> GetCountsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Scopes.Add(scope);
        return Task.FromResult(Counts);
    }

    /// <inheritdoc />
    public Task<ParkedIdentityPage> ListAsync(StudioScope scope, ParkedIdentityQuery query, CancellationToken cancellationToken = default)
    {
        Scopes.Add(scope);
        Queries.Add(query);

        if (Availability != ParkedAvailability.Available)
        {
            return Task.FromResult(Availability switch
            {
                ParkedAvailability.Unsupported => ParkedIdentityPage.Unsupported,
                ParkedAvailability.NotAttributable => ParkedIdentityPage.NotAttributable,
                ParkedAvailability.UnknownProjection => ParkedIdentityPage.UnknownProjection,
                _ => ParkedIdentityPage.NotCreated,
            });
        }

        int size = Math.Clamp(query.PageSize, 1, ParkedIdentityLimits.MaxPageSize);
        List<ParkedIdentityRow> matching =
        [
            .. Rows.Where(x => string.Equals(x.ProjectionName, query.ProjectionName, StringComparison.Ordinal)
                && (query.ShardKey is not { Length: > 0 } || string.Equals(x.ShardKey, query.ShardKey, StringComparison.Ordinal))),
        ];

        List<ParkedIdentityRow> page = [.. matching.Skip(Math.Max(0, query.Offset)).Take(size)];

        // As the real service: a place at or beyond the end says where the last page starts.
        int? lastPage = page.Count == 0 && query.Offset > 0 && matching.Count > 0 ? (matching.Count - 1) / size * size : null;

        return Task.FromResult(new ParkedIdentityPage(ParkedAvailability.Available, page, matching.Count > Math.Max(0, query.Offset) + size, LastPageOffset: lastPage, Total: lastPage is null ? null : matching.Count));
    }
}
