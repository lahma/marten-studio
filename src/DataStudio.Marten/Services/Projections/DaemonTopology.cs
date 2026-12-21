
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;

using Marten;
using Marten.Storage;

using DataStudio.Marten.Services.Health.Checks;


using MartenCoordinator = Marten.Events.Daemon.Coordination.IProjectionCoordinator;

namespace DataStudio.Marten.Services.Projections;

/// <summary>
/// Which store-global shards this node's coordinator leads in one database - asked of its distributor in memory, never of
/// the database.
/// </summary>
/// <remarks>
/// <para>
/// <b>The distributor's own answer.</b> <c>IProjectionDistributor.HasLock(set)</c> is what the leadership loop asks
/// before it starts a set's agents, and it reads only <c>set.Database.Identifier</c> and <c>set.LockId</c>: the advisory
/// lock this node holds for that database, kept in memory, and Weasel's <c>AdvisoryLock.HasLock</c>, which reads its
/// handles under its own lock (Weasel 9.33 and 9.47). So a probe set of this studio's own, with the lock id the
/// distributor computes, gets the same answer the loop would, with no connection and no lock taken. The ids are
/// <c>ProjectionLockIds.Compute(eventSchema, storeGlobalShard, DaemonLockId)</c> per shard and <c>DaemonLockId</c> per
/// database (<c>DaemonCheckConfiguration.LockKeysFor</c> names the same set).
/// </para>
/// <para>
/// <b>A pause keeps it.</b> <c>PauseAsync</c> (the application's own) stops the loop and the agents and releases no
/// lock - only <c>StopAsync</c> does - so while a pause is in effect the answer is still what this node led when it
/// paused, which is what decides whether an agent started here would run beside another node's.
/// </para>
/// <para>
/// The distributor's dictionary of locks is written by the loop when it first meets a database; a read that races that
/// write answers "not known", never a guess.
/// </para>
/// </remarks>
internal sealed class DaemonLeadership
{
    private readonly IProjectionDistributor distributor;
    private readonly IProjectionDatabase database;
    private readonly string eventSchema;
    private readonly int daemonLockId;

    private DaemonLeadership(IProjectionDistributor distributor, IProjectionDatabase database, string eventSchema, int daemonLockId)
    {
        this.distributor = distributor;
        this.database = database;
        this.eventSchema = eventSchema;
        this.daemonLockId = daemonLockId;

        Distribution = distributor switch
        {
            SoloProjectionDistributor => DaemonDistribution.Solo,
            SingleTenantProjectionDistributor => DaemonDistribution.PerShard,
            MultiTenantedProjectionDistributor => DaemonDistribution.PerDatabase,
            _ => DaemonDistribution.Unknown,
        };
    }

    /// <summary>How the distributor divides the shards.</summary>
    public DaemonDistribution Distribution { get; }

    /// <summary>Whether shards run on whichever node holds their lock - HotCold - rather than on this one by construction.</summary>
    public bool IsHotCold => Distribution is DaemonDistribution.PerShard or DaemonDistribution.PerDatabase;

    /// <summary>
    /// The leadership of a coordinator with a loop over <paramref name="database" />, or <see langword="null" /> for any
    /// other coordinator, and for one constructed with no distributor (<c>Disabled</c>, <c>ExternallyManaged</c>).
    /// </summary>
    /// <param name="coordinator">The coordinator the accessor resolved.</param>
    /// <param name="store">The store, for its event schema and <c>DaemonLockId</c>.</param>
    /// <param name="database">The resolved database.</param>
    public static DaemonLeadership? For(MartenCoordinator coordinator, IDocumentStore store, IMartenDatabase database)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(database);

        if (coordinator is not ProjectionCoordinatorBase { Distributor: { } distributor } || database is not IProjectionDatabase projectionDatabase)
        {
            return null;
        }

        return new DaemonLeadership(
            distributor,
            projectionDatabase,
            store.Options.Events.DatabaseSchemaName,
            DaemonCheckConfiguration.DaemonLockIdOf(store.Options));
    }

    /// <summary>
    /// Whether this node holds the leadership lock <paramref name="shard" /> runs under - a tenant's shard runs under its
    /// store-global shard's - or <see langword="null" /> when that cannot be told.
    /// </summary>
    /// <param name="shard">The shard, store-global or one tenant's.</param>
    public bool? Leads(ShardName shard)
    {
        ArgumentNullException.ThrowIfNull(shard);

        try
        {
            int lockId;

            switch (Distribution)
            {
                case DaemonDistribution.Solo:
                    return true;

                case DaemonDistribution.PerShard:
                    ShardName neutral = shard.TenantId is null ? shard : ShardName.Compose(shard.Name, shard.ShardKey, null, shard.Version);
                    lockId = ProjectionLockIds.Compute(eventSchema, neutral, daemonLockId);
                    break;

                case DaemonDistribution.PerDatabase:
                    lockId = daemonLockId;
                    break;

                default:
                    return null;
            }

            return distributor.HasLock(new LockProbe(lockId, database));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A dictionary the loop is writing at this moment, or the one hash Compute cannot turn into an id: not known.
            return null;
        }
    }

    /// <summary>The set a probe asks about: the lock id and the database, which is all <c>HasLock</c> reads.</summary>
    private sealed class LockProbe(int lockId, IProjectionDatabase database) : IProjectionSet
    {
        public int LockId { get; } = lockId;

        public IProjectionDatabase Database { get; } = database;

        public IReadOnlyList<ShardName> Names { get; } = [];
    }
}
