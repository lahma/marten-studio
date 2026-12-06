namespace DataStudio.Fisher.Tests.Conventions;

/// <summary>The calls each area's gated writes may make: this file is the projections area's.</summary>
internal static partial class FisherAllowedCalls
{
    private const string Accessor = "DataStudio.Fisher.Services.Projections.FisherDaemonAccessor";
    private const string Control = "DataStudio.Fisher.Services.Projections.FisherProjectionControl";
    private const string Progression = "DataStudio.Fisher.Services.Projections.FisherProgressionService";

    /// <summary>
    /// The Projections area's calls: the outermost type that makes each call (full name), the member it calls, the type that declares it (its name) and what gates it, as
    /// <see cref="FisherStorageEnsuringCallTests" />'s own list is written. The daemon types are banned whole, so a read of the daemon or the coordinator is named here too, beside the controls.
    /// </summary>
    public static (string Type, string Member, string Target, string Needs)[] Projections =>
    [
        // The reads of the application's own coordinator and daemon (FisherDaemonAccessor): they ask what is running and change nothing.
        (Accessor, "DaemonForDatabase", "IProjectionCoordinator",
            "nothing: asked only for a file whose database the tenancy held from construction (a static tenancy), never for a dynamic tenancy, where the coordinator answers a database it has no daemon for by looking for new tenants; a lookup, never a start"),
        (Accessor, "get_IsRunning", "IProjectionDaemon", "nothing: whether the daemon says it is running"),
        (Accessor, "HasAnyPaused", "IProjectionDaemon", "nothing: whether the daemon reports a paused shard"),
        (Accessor, "get_HighWaterLastPolledAt", "IProjectionDaemon", "nothing: when the high-water agent last polled"),
        (Accessor, "CurrentAgents", "IProjectionDaemon", "nothing: the agents the daemon holds now, to say what runs and to refuse a control that would be a no-op"),
        (Accessor, "get_Tracker", "IProjectionDaemon", "nothing: the observable of shard states the live page subscribes to while a page is open"),

        // The controls (FisherProjectionControl): each is reached only after the capability, both policies and the whole-file reach, and is audited on success and on failure.
        (Control, "StartAgentAsync", "IProjectionDaemon",
            "ControlDaemon: starts one shard's agent on the daemon the application's coordinator holds for the resolved file; creates no file and no table"),
        (Control, "StopAgentAsync", "IProjectionDaemon", "ControlDaemon: stops one shard's agent and removes it from the daemon's table"),
        (Control, "RestartHighWaterAgentAsync", "IProjectionDaemon", "ControlDaemon: restarts the high-water agent of the resolved file's daemon"),
        (Control, "RebuildProjectionAsync", "IProjectionDaemon",
            "RebuildProjections: empties the projection's tables in the whole file and replays its events, with the studio's own per-shard budget, detached under the operation tracker"),
        (Control, "PauseAsync", "IProjectionCoordinator",
            "ControlDaemon: stops every daemon the application's coordinator holds, in every file of the store: the visitor is asked for each file first"),
        (Control, "ResumeAsync", "IProjectionCoordinator",
            "ControlDaemon: starts every agent of every daemon the coordinator holds again; it also refreshes a dynamic tenancy, as the host's own resume would, which the page says before it asks"),

        // The corrections (FisherProgressionService): each is reached only under CorrectProgression, after the reach is proved, and never for a runtime tenant's file.
        (Progression, "AdvanceHighWaterMarkToLatestAsync", "IEventStore",
            "CorrectProgression: moves the high-water mark of one file the tenancy held from construction; Fisher first ensures the file's event storage under the file's own AutoCreate, which the confirmation says"),
        (Progression, "TryCorrectProgressInDatabaseAsync", "AdvancedOperations",
            "CorrectProgression: pulls every progression row of the file Fisher picks back to the highest real sequence (every file of a store of several, when no tenant is selected, which the visitor is asked for); Fisher first ensures the event storage"),
        (Progression, "DeleteProjectionProgressByShardNameAsync", "IEventDatabase",
            "CorrectProgression and the file as a whole: removes one progression row by its exact name, after the studio has read the table again and found it still orphaned and not a registered projection's at its registered version (the call also deletes the parked identities and slice-index rows of the version the name belongs to, for every tenant); one delete on the file's own connection, which ensures no storage (a missing table is left as it is) - and the module never reaches it for a runtime tenant's file, the one that migrates on first use"),
    ];
}
