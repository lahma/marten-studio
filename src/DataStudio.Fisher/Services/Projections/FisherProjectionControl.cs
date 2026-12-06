using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// The calls that change what the application's own daemon is doing: start, stop, restart the high-water agent, rebuild, pause and resume. Nothing else calls them, and each is named in the allow-list
/// of <c>FisherStorageEnsuringCallTests</c> with the capability that gates it (<c>ControlDaemon</c> or <c>RebuildProjections</c>); <see cref="FisherProjectionDataService" /> requires that capability
/// and both policies, and audits the call, before it reaches any of these.
/// </summary>
/// <remarks>
/// Static and small on purpose: one place to read what the studio can make a daemon do. None of them provisions a file or a table, and none builds a daemon (D54; hard rule 11's neighbour): the
/// daemon is the one the application's coordinator already holds.
/// </remarks>
internal static class FisherProjectionControl
{
    /// <summary>Starts one shard's agent, and answers the agent the daemon holds for it.</summary>
    /// <param name="daemon">The file's daemon.</param>
    /// <param name="shard">The shard.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    internal static Task<ISubscriptionAgent> StartAsync(IProjectionDaemon daemon, ShardName shard, CancellationToken cancellationToken) =>
        daemon.StartAgentAsync(shard, cancellationToken);

    /// <summary>Stops one shard's agent by its identity; the agent is removed from the daemon's table.</summary>
    /// <param name="daemon">The file's daemon.</param>
    /// <param name="shardName">The shard's identity.</param>
    internal static Task StopAsync(IProjectionDaemon daemon, string shardName) => daemon.StopAgentAsync(shardName, null);

    /// <summary>Restarts the high-water agent.</summary>
    /// <param name="daemon">The file's daemon.</param>
    /// <param name="cancellationToken">Cancels the restart.</param>
    internal static Task RestartHighWaterAsync(IProjectionDaemon daemon, CancellationToken cancellationToken) => daemon.RestartHighWaterAgentAsync(cancellationToken);

    /// <summary>
    /// Rebuilds one projection, with the studio's own budget. The plain overload looks the same and forwards a five minute budget, which expires after the projection's tables were emptied
    /// on a store of any size, so the studio always names its own (<c>FisherOptions.RebuildShardTimeout</c>).
    /// </summary>
    /// <param name="daemon">The file's daemon.</param>
    /// <param name="projectionName">The projection's name.</param>
    /// <param name="shardTimeout">The per-shard replay budget.</param>
    /// <param name="cancellationToken">Cancels the replay.</param>
    internal static Task RebuildAsync(IProjectionDaemon daemon, string projectionName, TimeSpan shardTimeout, CancellationToken cancellationToken) =>
        daemon.RebuildProjectionAsync(projectionName, shardTimeout, cancellationToken);

    /// <summary>Pauses the application's coordinator: it stops every daemon of the store (every file's) and starts nothing until it is resumed.</summary>
    /// <param name="coordinator">The application's coordinator.</param>
    internal static Task PauseAsync(IProjectionCoordinator coordinator) => coordinator.PauseAsync();

    /// <summary>Resumes the application's coordinator: it starts every agent of every daemon it holds, and looks for tenants that appeared while it was paused.</summary>
    /// <param name="coordinator">The application's coordinator.</param>
    internal static Task ResumeAsync(IProjectionCoordinator coordinator) => coordinator.ResumeAsync();
}
