using JasperFx.Events.Projections;

using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// What the store's configuration says each row of the progression table is: a shard a registered projection or subscription runs, the store's own bookkeeping, or an orphan that nothing this
/// store registers advances, with the reason.
/// </summary>
/// <remarks>
/// Fisher numbers its events store-wide and keeps no row per tenant, so there is no tenant shard to classify: a name that carries a tenant is an orphan of the tenant kind, never a shard. The
/// classification is memory only; it is the same one the removal asks again at the call, over the row it has just read, so a row that a projection registered since is not removed.
/// </remarks>
internal sealed class FisherProgressionClassifier
{
    private readonly Dictionary<string, RegisteredShard> shards = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RegisteredSource> sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> members = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="projections">What the store registers.</param>
    /// <param name="asyncShards">The shards the daemon runs, with whether each gates its side effects behind a prior version.</param>
    public FisherProgressionClassifier(IReadOnlyList<ProjectionInfo> projections, IReadOnlyList<(ShardName Name, bool GatesSideEffects)> asyncShards)
    {
        ArgumentNullException.ThrowIfNull(projections);
        ArgumentNullException.ThrowIfNull(asyncShards);

        foreach (ProjectionInfo projection in projections)
        {
            sources.TryAdd(projection.Name, new RegisteredSource(projection.Name, projection.Lifecycle, projection.Version));

            if (projection.IsAsync)
            {
                foreach (string shard in projection.ShardNames)
                {
                    shards.TryAdd(shard, new RegisteredShard(shard, projection.Name));
                }

                foreach (string member in projection.MemberShardNames)
                {
                    members.TryAdd(member, projection.Name);

                    if (ShardName.TryParse(member, out ShardName? parsed) && parsed is not null)
                    {
                        sources.TryAdd(parsed.Name, new RegisteredSource(parsed.Name, ProjectionLifecycle.Async, parsed.Version));
                    }
                }
            }
        }

        // The daemon's own list last: every subscription and every shard's gate comes from here.
        foreach ((ShardName name, bool gates) in asyncShards)
        {
            shards[name.Identity] = new RegisteredShard(name.Identity, name.Name, gates);
            sources.TryAdd(name.Name, new RegisteredSource(name.Name, ProjectionLifecycle.Async, name.Version));
        }
    }

    /// <summary>Every registered shard identity, in ordinal order.</summary>
    public IReadOnlyList<string> RegisteredIdentities => [.. shards.Keys.Order(StringComparer.Ordinal)];

    /// <summary>
    /// Whether removing this orphan would reach a projection this store registers. Fisher's removal of a row also deletes the parked identities and the slice-index rows of the projection name and
    /// version the row's name parses to - across every tenant, and the whole slice index - so a row that names a registered projection at its registered version (a tenant's row of a registered
    /// shard, a shard the projection does not run, a projection that is not async) would empty what that projection's running shards read. A row of another version of it is the old version's alone.
    /// </summary>
    /// <param name="row">What <see cref="Classify" /> answered.</param>
    public static bool RemovalReachesALiveProjection(ProgressionRowClass row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row.Kind == ProgressionRowKind.Orphan && row.Projection is not null && row.Reason != OrphanReason.OtherVersion;
    }

    /// <summary>Classifies one row by its name.</summary>
    /// <param name="progressionName">The row's <c>name</c>.</param>
    public ProgressionRowClass Classify(string progressionName)
    {
        ArgumentNullException.ThrowIfNull(progressionName);

        if (FisherProjectionModel.IsBookkeepingRow(progressionName))
        {
            return new ProgressionRowClass(ProgressionRowKind.Bookkeeping);
        }

        if (shards.TryGetValue(progressionName, out RegisteredShard? shard))
        {
            return new ProgressionRowClass(ProgressionRowKind.Shard, shard.Projection);
        }

        if (members.TryGetValue(progressionName, out string? composite))
        {
            return new ProgressionRowClass(ProgressionRowKind.CompositeMember, composite);
        }

        if (!ShardName.TryParse(progressionName, out ShardName? parsed) || parsed is null)
        {
            return new ProgressionRowClass(ProgressionRowKind.Orphan, Reason: OrphanReason.NotAShardName);
        }

        if (parsed.TenantId is { } tenant)
        {
            string neutral = ShardName.Compose(parsed.Name, parsed.ShardKey, null, parsed.Version).Identity;

            if (shards.TryGetValue(neutral, out RegisteredShard? owner))
            {
                return new ProgressionRowClass(ProgressionRowKind.Orphan, owner.Projection, OrphanReason.TenantRowWithoutPartitioning, tenant, RowVersion: parsed.Version);
            }
        }

        if (!sources.TryGetValue(parsed.Name, out RegisteredSource? source))
        {
            return new ProgressionRowClass(ProgressionRowKind.Orphan, null, OrphanReason.NoSuchProjection, parsed.TenantId, RowVersion: parsed.Version);
        }

        if (source.Lifecycle != ProjectionLifecycle.Async)
        {
            return new ProgressionRowClass(ProgressionRowKind.Orphan, source.Name, OrphanReason.NotAsync, parsed.TenantId, RowVersion: parsed.Version);
        }

        if (parsed.Version != source.Version)
        {
            // The daemon reads a prior version only from a newer one that gates its side effects behind it.
            bool read = parsed.Version < source.Version
                && shards.TryGetValue(ShardName.Compose(source.Name, parsed.ShardKey, null, source.Version).Identity, out RegisteredShard? current)
                && current.GatesSideEffectsBehindPriorVersion;

            return new ProgressionRowClass(ProgressionRowKind.Orphan, source.Name, OrphanReason.OtherVersion, parsed.TenantId, source.Version, parsed.Version, read);
        }

        return new ProgressionRowClass(ProgressionRowKind.Orphan, source.Name, OrphanReason.ShardNotRegistered, parsed.TenantId, RowVersion: parsed.Version);
    }
}
