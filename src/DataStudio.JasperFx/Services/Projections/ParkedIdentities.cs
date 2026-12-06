using DataStudio.Database.Services;

namespace DataStudio.StoreKit.Services.Projections;

/// <summary>Whether a store keeps the list of identities its async projections parked, and whether that list exists yet.</summary>
internal enum ParkedAvailability
{
    /// <summary>The store does not park an identity: nothing is drawn for it.</summary>
    Unsupported,

    /// <summary>
    /// The store parks, and its event schema has no table for the list yet - a database migrated before the store's engine began to park, under a creation mode that does not migrate it. An expected state:
    /// it is said in one quiet sentence and logged at nothing above Debug.
    /// </summary>
    NotCreated,

    /// <summary>
    /// The scope is pinned to one tenant and the store records its parked identities without a tenant (a store whose events are not conjoined) in a database that is not exclusively that tenant's, so
    /// nothing can be told apart for it. Nothing is read; the page says so in one quiet sentence, and never names another tenant or counts theirs.
    /// </summary>
    NotAttributable,

    /// <summary>The table is there, and what it holds is what the read found.</summary>
    Available,

    /// <summary>A page asked about a projection the store does not register: not an empty list, a name the store has no projection by.</summary>
    UnknownProjection,
}

/// <summary>How many identities one shard of one projection holds parked.</summary>
/// <param name="ProjectionName">The projection's name, which is <c>ShardName.Name</c>.</param>
/// <param name="ShardKey">The shard's key within the projection (<c>All</c> for a projection that runs as one shard).</param>
/// <param name="Count">How many identities are parked, in the scope the read was made for.</param>
/// <param name="OldestParkedAt">When the oldest of them was parked, in the database server's time.</param>
/// <param name="TenantId">
/// The tenant these identities belong to, so that a per-tenant shard row of a store that numbers its events per tenant counts its own tenant's and no other's;
/// <see langword="null" /> where the read did not split by tenant.
/// </param>
/// <remarks>Only the projection's current version is counted: an older version's leftover rows are not this projection's.</remarks>
internal sealed record ParkedCount(string ProjectionName, string ShardKey, long Count, DateTimeOffset? OldestParkedAt = null, string? TenantId = null);

/// <summary>
/// The parked identities of a scope, counted per projection and shard: what the projections page draws a badge from.
/// </summary>
/// <remarks>
/// Counted from the list itself, in the scope the visitor holds - never from the progression table's store-wide <c>parked_count</c>, which would show a tenant-pinned visitor the failures of
/// every other tenant.
/// </remarks>
/// <param name="Availability">Whether the store parks and the list exists.</param>
/// <param name="Rows">One row per projection and shard that has at least one parked identity.</param>
/// <param name="Error">What went wrong, when the counts could not be read; the page then says so rather than drawing no badge.</param>
internal sealed record ParkedCounts(ParkedAvailability Availability, IReadOnlyList<ParkedCount> Rows, EventDataError? Error = null)
{
    /// <summary>
    /// Whether the read stopped at its cap: more projection, shard and tenant groups hold parked identities than <see cref="Rows" /> lists, which are the first by name. Some projection then shows no
    /// badge, or a count that is "at least", though identities are parked there, and the page says so.
    /// </summary>
    public bool Truncated { get; init; }

    /// <summary>A store that does not park.</summary>
    public static ParkedCounts Unsupported { get; } = new(ParkedAvailability.Unsupported, []);

    /// <summary>A store whose list does not exist yet.</summary>
    public static ParkedCounts NotCreated { get; } = new(ParkedAvailability.NotCreated, []);

    /// <summary>A pinned scope whose rows cannot be told apart.</summary>
    public static ParkedCounts NotAttributable { get; } = new(ParkedAvailability.NotAttributable, []);

    /// <summary>A read that failed.</summary>
    /// <param name="error">What went wrong.</param>
    public static ParkedCounts Failed(EventDataError error) => new(ParkedAvailability.Available, [], error);

    /// <summary>
    /// The counts of the groups a module's statement read: at most <see cref="ParkedIdentityLimits.MaxCountGroups" /> of them, and <see cref="Truncated" /> when the statement's one extra
    /// group came back, so a cut is said and never mistaken for "nothing parked" on the projections it cut off.
    /// </summary>
    /// <param name="rows">The groups the statement returned, at most one more than the cap.</param>
    public static ParkedCounts Capped(List<ParkedCount> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        bool truncated = rows.Count > ParkedIdentityLimits.MaxCountGroups;
        if (truncated)
        {
            rows.RemoveRange(ParkedIdentityLimits.MaxCountGroups, rows.Count - ParkedIdentityLimits.MaxCountGroups);
        }

        return new ParkedCounts(ParkedAvailability.Available, rows) { Truncated = truncated };
    }

    /// <summary>How many identities a projection holds parked, over every shard it runs as.</summary>
    /// <param name="projectionName">The projection's name.</param>
    public long CountOf(string projectionName) =>
        Rows.Where(x => string.Equals(x.ProjectionName, projectionName, StringComparison.OrdinalIgnoreCase)).Sum(static x => x.Count);

    /// <summary>How many identities one shard holds parked, over every tenant in the scope.</summary>
    /// <param name="projectionName">The projection's name.</param>
    /// <param name="shardKey">The shard's key.</param>
    public long CountOf(string projectionName, string shardKey) =>
        Rows.Where(x => string.Equals(x.ProjectionName, projectionName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.ShardKey, shardKey, StringComparison.Ordinal))
            .Sum(static x => x.Count);

    /// <summary>How many identities one tenant's shard holds parked: the row of a store that runs a shard per tenant counts its own tenant's only.</summary>
    /// <param name="projectionName">The projection's name.</param>
    /// <param name="shardKey">The shard's key.</param>
    /// <param name="tenantId">The tenant the shard runs for.</param>
    public long CountOf(string projectionName, string shardKey, string tenantId) =>
        Rows.Where(x => string.Equals(x.ProjectionName, projectionName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.ShardKey, shardKey, StringComparison.Ordinal)
                && string.Equals(x.TenantId, tenantId, StringComparison.Ordinal))
            .Sum(static x => x.Count);
}

/// <summary>One parked identity, with every column the store's list keeps.</summary>
/// <param name="ProjectionName">The projection's name.</param>
/// <param name="ProjectionVersion">The projection's version.</param>
/// <param name="ShardKey">The shard's key.</param>
/// <param name="TenantId">The tenant the identity belongs to (the store's default tenant for a store that is not tenanted).</param>
/// <param name="Identity">The identity, as the canonical text the store keeps.</param>
/// <param name="IdentityType">What the identity unwraps to.</param>
/// <param name="FirstFailingSequence">The sequence of the first event that failed for it.</param>
/// <param name="ResumeAfter">The sequence the projection resumed after, with the identity left out.</param>
/// <param name="FailureCategory">The failure's category, by its name.</param>
/// <param name="ExceptionType">The exception's type, when one is recorded.</param>
/// <param name="ExceptionMessage">The exception's message, bounded to <see cref="ParkedIdentityLimits.TextLength" /> characters.</param>
/// <param name="EventType">The failing event's type, when one is recorded.</param>
/// <param name="EventId">The failing event's id, when one is recorded.</param>
/// <param name="FailingStream">The failing event's stream, when one is recorded.</param>
/// <param name="ParkedAt">When it was parked, in the database server's time.</param>
/// <param name="ReplayAttempts">How many times it has been replayed.</param>
/// <param name="LastAttemptAt">When it was last replayed.</param>
/// <param name="LastAttemptError">The last replay's error, bounded to <see cref="ParkedIdentityLimits.TextLength" /> characters.</param>
/// <param name="RequestedAction">The action somebody asked for (replay or discard), when one is waiting.</param>
/// <param name="RequestedAt">When it was asked for.</param>
internal sealed record ParkedIdentityRow(
    string ProjectionName,
    int ProjectionVersion,
    string ShardKey,
    string TenantId,
    string Identity,
    string IdentityType,
    long FirstFailingSequence,
    long ResumeAfter,
    string FailureCategory,
    string? ExceptionType,
    string? ExceptionMessage,
    string? EventType,
    Guid? EventId,
    string? FailingStream,
    DateTimeOffset ParkedAt,
    int ReplayAttempts,
    DateTimeOffset? LastAttemptAt,
    string? LastAttemptError,
    string? RequestedAction,
    DateTimeOffset? RequestedAt);

/// <summary>The bounds the parked identities' reads keep.</summary>
internal static class ParkedIdentityLimits
{
    /// <summary>The longest exception text the list reads, cut in the statement.</summary>
    public const int TextLength = 4_000;

    /// <summary>The most identities one page lists.</summary>
    public const int MaxPageSize = 200;

    /// <summary>The page size when the address names none.</summary>
    public const int DefaultPageSize = 50;

    /// <summary>
    /// The most projection, shard and tenant groups one count read keeps. A module's statement asks for one more, so that hitting the cap is known and said
    /// (<see cref="ParkedCounts.Capped" />).
    /// </summary>
    public const int MaxCountGroups = 2_000;
}

/// <summary>What one list of parked identities is asking for.</summary>
internal sealed record ParkedIdentityQuery
{
    /// <summary>The projection whose identities are listed.</summary>
    public string ProjectionName { get; init; } = string.Empty;

    /// <summary>Only this shard's, or <see langword="null" /> for every shard of the projection.</summary>
    public string? ShardKey { get; init; }

    /// <summary>How many to skip.</summary>
    public int Offset { get; init; }

    /// <summary>How many to return, clamped to 1 and <see cref="ParkedIdentityLimits.MaxPageSize" />.</summary>
    public int PageSize { get; init; } = ParkedIdentityLimits.DefaultPageSize;
}

/// <summary>One page of parked identities.</summary>
/// <param name="Availability">Whether the store parks and the list exists.</param>
/// <param name="Rows">The identities, newest parked first.</param>
/// <param name="HasMore">Whether there is another page.</param>
/// <param name="Error">What went wrong, when the page could not be read.</param>
/// <param name="LastPageOffset">
/// For a page that asked for a place at or beyond the end and found nothing: the offset the last page starts at, so the page can link back to it; <see langword="null" /> otherwise (and
/// when nothing is parked at all).
/// </param>
/// <param name="Total">With <paramref name="LastPageOffset" />: how many identities the list holds in this scope, so that the page can say it is past the end of that many.</param>
internal sealed record ParkedIdentityPage(ParkedAvailability Availability, IReadOnlyList<ParkedIdentityRow> Rows, bool HasMore, EventDataError? Error = null, int? LastPageOffset = null, long? Total = null)
{
    /// <summary>A projection the store does not register.</summary>
    public static ParkedIdentityPage UnknownProjection { get; } = new(ParkedAvailability.UnknownProjection, [], false);

    /// <summary>A store that does not park.</summary>
    public static ParkedIdentityPage Unsupported { get; } = new(ParkedAvailability.Unsupported, [], false);

    /// <summary>A store whose list does not exist yet.</summary>
    public static ParkedIdentityPage NotCreated { get; } = new(ParkedAvailability.NotCreated, [], false);

    /// <summary>A pinned scope whose rows cannot be told apart.</summary>
    public static ParkedIdentityPage NotAttributable { get; } = new(ParkedAvailability.NotAttributable, [], false);

    /// <summary>A page that failed.</summary>
    /// <param name="error">What went wrong.</param>
    public static ParkedIdentityPage Failed(EventDataError error) => new(ParkedAvailability.Available, [], false, error);
}

/// <summary>
/// What the projections page and the parked identities page read of the identities an async projection parked: a read, under the store policy, and nothing that changes one.
/// </summary>
/// <remarks>
/// No capability, because nothing is written: it is authorized like the dead-letter list, which shows exception text the same way, and a tenant-pinned scope sees only its own tenant's
/// identities. Replaying or discarding one is a different decision (a capability-gated, audited write) and is not here.
/// </remarks>
internal interface IParkedIdentityDataService
{
    /// <summary>
    /// Whether this store lists its parked identities at all. <see langword="false" /> for a store module that does not (the kit's default): the Dead letters page offers no link, and the parked
    /// identities page says only that this store does not list them.
    /// </summary>
    bool Lists { get; }

    /// <summary>The parked identities of the scope, counted per projection and shard.</summary>
    /// <param name="scope">The store, database and tenant the visitor addressed.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ParkedCounts> GetCountsAsync(StudioScope scope, CancellationToken cancellationToken = default);

    /// <summary>One page of the parked identities of one projection, newest first.</summary>
    /// <param name="scope">The store, database and tenant the visitor addressed.</param>
    /// <param name="query">The projection, the shard and the page.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ParkedIdentityPage> ListAsync(StudioScope scope, ParkedIdentityQuery query, CancellationToken cancellationToken = default);
}

/// <summary>The answer of a store that does not park an identity: every read says so, and reads nothing.</summary>
internal sealed class UnsupportedParkedIdentityDataService : IParkedIdentityDataService
{
    /// <inheritdoc />
    public bool Lists => false;

    /// <inheritdoc />
    public Task<ParkedCounts> GetCountsAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
        Task.FromResult(ParkedCounts.Unsupported);

    /// <inheritdoc />
    public Task<ParkedIdentityPage> ListAsync(StudioScope scope, ParkedIdentityQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult(ParkedIdentityPage.Unsupported);
}
