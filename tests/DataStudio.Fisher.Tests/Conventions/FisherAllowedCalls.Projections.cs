namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>The calls each area's gated writes may make: this file is the projections area's.</summary>
internal static partial class FisherAllowedCalls
{
    private const string Accessor = "DataStudio.Fisher.Services.Projections.FisherDaemonAccessor";

    /// <summary>
    /// The Projections area's calls: the outermost type that makes each call (full name), the member it calls, the type that declares it (its name) and what gates it, as
    /// <see cref="FisherStorageEnsuringCallTests" />'s own list is written. The daemon types are banned whole, so each read of the daemon or the coordinator is named here: the area writes nothing.
    /// </summary>
    public static (string Type, string Member, string Target, string Needs)[] Projections =>
    [
        // The reads of the application's own coordinator and daemon (FisherDaemonAccessor): they ask what is running and change nothing.
        (Accessor, "DaemonForDatabase", "IProjectionCoordinator",
            "nothing: asked only for a file whose database the tenancy held from construction (a static tenancy), never for a dynamic tenancy, where the coordinator answers a database it has no daemon for by looking for new tenants; a lookup, never a start"),
        (Accessor, "get_IsRunning", "IProjectionDaemon", "nothing: whether the daemon says it is running"),
        (Accessor, "HasAnyPaused", "IProjectionDaemon", "nothing: whether the daemon reports a paused shard"),
        (Accessor, "get_HighWaterLastPolledAt", "IProjectionDaemon", "nothing: when the high-water agent last polled"),
        (Accessor, "CurrentAgents", "IProjectionDaemon", "nothing: the agents the daemon holds now, to say what runs"),
        (Accessor, "get_Tracker", "IProjectionDaemon", "nothing: the observable of shard states the live page subscribes to while a page is open"),
    ];
}
