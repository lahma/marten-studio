using JasperFx.Events.Projections;

namespace DataStudio.StoreKit.Services.Projections;

/// <summary>What a row of <c>mt_event_progression</c> is, as this store's configuration answers it.</summary>
internal enum ProgressionRowKind
{
    /// <summary>Marten's own high-water bookkeeping: never a shard (<c>IsBookkeepingRow</c>).</summary>
    Bookkeeping,

    /// <summary>A registered async shard - a projection's or a subscription's - by its store-global identity.</summary>
    Shard,

    /// <summary>A composite projection's member, which the composite's own agent advances in its batch.</summary>
    CompositeMember,

    /// <summary>
    /// One tenant's row of a registered shard (or member), <c>{Name}:{ShardKey}:{tenant}</c>, on a store whose events are
    /// numbered per tenant (<c>UseTenantPartitionedEvents</c>), where the daemon runs one agent per shard and tenant.
    /// </summary>
    TenantShard,

    /// <summary>A row nothing this store registers advances: an orphan, with an <see cref="OrphanReason" />.</summary>
    Orphan,
}

/// <summary>Why nothing this store registers advances an orphaned progression row.</summary>
internal enum OrphanReason
{
    /// <summary>No projection or subscription of that name is registered: it was renamed or removed.</summary>
    NoSuchProjection,

    /// <summary>The projection is registered at another version, whose rows carry their own identity.</summary>
    OtherVersion,

    /// <summary>The projection is registered at that version, and no longer has that shard.</summary>
    ShardNotRegistered,

    /// <summary>The projection is registered, inline or live: the async daemon does not run it.</summary>
    NotAsync,

    /// <summary>
    /// One tenant's row of a registered shard on a store that does not number its events per tenant
    /// (<c>UseTenantPartitionedEvents</c> off), whose daemon runs only the store-global agent.
    /// </summary>
    TenantRowWithoutPartitioning,

    /// <summary>A name no <c>ShardName</c> parses, so nothing in this store can claim it.</summary>
    NotAShardName,
}

/// <summary>One async shard this store registers.</summary>
/// <param name="Identity">The store-global <c>ShardName.Identity</c>.</param>
/// <param name="Projection">The projection or subscription that runs it.</param>
/// <param name="GatesSideEffectsBehindPriorVersion">
/// <c>AsyncOptions.GateSideEffectsBehindPriorVersion</c> (JasperFx 2.74 and 2.95): the daemon reads the highest prior
/// version's progression row each time this shard starts, and suppresses side effects up to that row's position.
/// </param>
internal sealed record RegisteredShard(string Identity, string Projection, bool GatesSideEffectsBehindPriorVersion = false);

/// <summary>One projection or subscription this store registers, of any lifecycle.</summary>
/// <param name="Name">Its name, which is the first segment of every identity it writes.</param>
/// <param name="Lifecycle">Inline, Live or Async.</param>
/// <param name="Version">Its version, which is part of the identity of every row it writes above version 1.</param>
internal sealed record RegisteredSource(string Name, ProjectionLifecycle Lifecycle, uint Version);

/// <summary>What one progression row is.</summary>
/// <param name="Kind">Which kind of row.</param>
/// <param name="Projection">
/// The registered projection or subscription it belongs to - or, for an orphan, the one its name points at where one is
/// registered; <see langword="null" /> when none is.
/// </param>
/// <param name="Reason">Why nothing advances it, for an <see cref="ProgressionRowKind.Orphan" />.</param>
/// <param name="TenantId">The tenant its name carries, or <see langword="null" />.</param>
/// <param name="RegisteredVersion">The version the projection is registered at, for <see cref="OrphanReason.OtherVersion" />.</param>
/// <param name="RowVersion">The version the row's name carries, when it parses.</param>
/// <param name="ReadByDaemon">
/// Whether the daemon may still read it: a lower version's row of a projection whose registered version gates its side
/// effects behind the prior version (<see cref="RegisteredShard.GatesSideEffectsBehindPriorVersion" />).
/// </param>
/// <param name="OfCompositeMember">Whether a tenant's row is a composite member's, which the composite's agent advances.</param>
internal sealed record ProgressionRowClass(
    ProgressionRowKind Kind,
    string? Projection = null,
    OrphanReason? Reason = null,
    string? TenantId = null,
    uint? RegisteredVersion = null,
    uint? RowVersion = null,
    bool ReadByDaemon = false,
    bool OfCompositeMember = false)
{
    /// <summary>Whether something this store registers advances the row.</summary>
    public bool IsRegistered => Kind is ProgressionRowKind.Shard or ProgressionRowKind.CompositeMember or ProgressionRowKind.TenantShard;
}
