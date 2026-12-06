namespace DataStudio.Fisher.Services;

/// <summary>The sentences of the projections area: the daemon card, the controls' refusals and outcomes, and the progression corrections (D49: every sentence a visitor sees is here, never inline).</summary>
internal static partial class FisherWords
{
    /// <summary>The action the ring and the log name a start of one shard's agent by.</summary>
    public const string StartAgentAction = "StartAgent";

    /// <summary>The action a stop of one shard's agent is recorded as.</summary>
    public const string StopAgentAction = "StopAgent";

    /// <summary>The action a pause of the store's coordinator is recorded as.</summary>
    public const string PauseDaemonAction = "PauseDaemon";

    /// <summary>The action a resume of the store's coordinator is recorded as.</summary>
    public const string ResumeDaemonAction = "ResumeDaemon";

    /// <summary>The action a restart of the high-water agent is recorded as.</summary>
    public const string RestartHighWaterAgentAction = "RestartHighWaterAgent";

    /// <summary>The action a rebuild is recorded as.</summary>
    public const string RebuildProjectionAction = "RebuildProjection";

    /// <summary>The action a stop of a running operation is recorded as.</summary>
    public const string CancelOperationAction = "CancelOperation";

    /// <summary>The action a move of the high-water mark is recorded as.</summary>
    public const string AdvanceHighWaterMarkAction = "AdvanceHighWaterMark";

    /// <summary>The action a pull back of progression is recorded as.</summary>
    public const string CorrectProgressionAction = "CorrectProgression";

    /// <summary>The action a removal of an orphaned progression row is recorded as.</summary>
    public const string RemoveOrphanAction = "RemoveOrphanedProgression";

    /// <summary>The daemon card for a store whose projections an external system runs.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonExternallyManaged(string storeKey) =>
        "The async projections of Fisher store '" + storeKey + "' are run by an external system (its daemon mode is ExternallyManaged), so starting, stopping and rebuilding them belong to that system and are not offered here.";

    /// <summary>The daemon card when the application registered no projection coordinator: the daemon, if there is one, runs elsewhere.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonNoCoordinator(string storeKey) =>
        "No projection coordinator is registered in this process for Fisher store '" + storeKey + "': its async daemon, if there is one, runs in another process, or the application did not call AddAsyncDaemon(). The progress below is read from the file either way.";

    /// <summary>The daemon card for a file whose daemon the studio does not look for: a runtime tenant's, or a tenancy of the application's own.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonNotLookedFor(string database, string storeKey) =>
        "Data Studio does not look for the daemon of database '" + database + "' of Fisher store '" + storeKey + "': its tenancy builds the file's database when it is asked, and asking the coordinator for the daemon of a database it has none for makes it look for new tenants and start their projections. The progress below is read from the file.";

    /// <summary>The daemon card for a coordinator that holds a daemon for the file.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonHosted(string storeKey) =>
        "The application's projection coordinator runs the async daemon of Fisher store '" + storeKey + "' in this process.";

    /// <summary>The daemon card for a coordinator that has no daemon for the file yet: its host has not started, or the file is not one it runs.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string DaemonNoneForFile(string database, string storeKey) =>
        "The application's projection coordinator has no daemon for database '" + database + "' of Fisher store '" + storeKey + "': its daemons exist only once the host has started, and only for the files the store runs.";

    /// <summary>The refusal for a projection the store does not register; the name is the visitor's, escaped and bounded.</summary>
    /// <param name="projectionName">The name that was asked for.</param>
    public static string UnknownProjection(string projectionName) =>
        "This store has no projection named '" + projectionName + "'.";

    /// <summary>Why a start was refused: the shard is no async projection, subscription or shard this store registers.</summary>
    /// <param name="shard">The shard, escaped and bounded.</param>
    public static string StartNotRegistered(string shard) =>
        shard + " was not started: it is not an async projection, subscription or shard this store registers.";

    /// <summary>Why a start was refused: Data Studio is rebuilding the projection.</summary>
    /// <param name="shard">The shard's identity.</param>
    /// <param name="projection">The projection's name.</param>
    /// <param name="operationId">The rebuild's operation.</param>
    public static string StartRefusedRebuildingByStudio(string shard, string projection, string operationId) =>
        shard + " was not started: Data Studio is rebuilding " + projection + " (operation " + operationId + "), and a continuous agent started now would run beside the replay. Start it once the rebuild has finished.";

    /// <summary>Why a start was refused: the daemon is rebuilding the projection.</summary>
    /// <param name="shard">The shard's identity.</param>
    public static string StartRefusedRebuildingByDaemon(string shard) =>
        shard + " was not started: its projection is being rebuilt on this daemon right now, and the daemon refuses a continuous start until the rebuild finishes.";

    /// <summary>Why a start was refused: the daemon has an agent for the shard and it is not running.</summary>
    /// <param name="shard">The shard's identity.</param>
    /// <param name="status">The agent's status.</param>
    /// <param name="failure">What stopped it, or empty.</param>
    public static string StartAgentNotRunning(string shard, string status, string failure) =>
        shard + " was not started: the daemon has an agent for it, and it is " + status + (failure.Length > 0 ? " after " + failure : string.Empty) + ".";

    /// <summary>Why a start was refused: the daemon would not start the agent.</summary>
    /// <param name="shard">The shard's identity.</param>
    /// <param name="explanation">The daemon's reason, classified.</param>
    public static string StartDaemonRefused(string shard, string explanation) => shard + ": " + explanation;

    /// <summary>What a rebuild's result line says when the rebuild completed: nothing restarts the shards it stopped, because Fisher's coordinator has no leadership loop.</summary>
    /// <param name="projection">The projection's name.</param>
    public static string RebuildCompletedNoLoop(string projection) =>
        "Completed. Fisher's coordinator has no loop to start " + projection + "'s shards again; start them from the Start buttons.";

    /// <summary>What a rebuild that was stopped, or failed, says about the shards.</summary>
    /// <param name="projection">The projection's name.</param>
    public static string RebuildNotHandedBack(string projection) =>
        " Nothing was started again: the shards of " + projection + " are as the rebuild left them.";

    /// <summary>The refusal for a rebuild the daemon here is already running that Data Studio did not start.</summary>
    /// <param name="projection">The projection's name.</param>
    public static string RebuildAlreadyRunningElsewhere(string projection) =>
        projection + " is already being rebuilt on this daemon, by something other than Data Studio. Nothing was started; the projections screen shows it as rebuilding until the daemon says it has finished.";

    /// <summary>The audit outcome of a rebuild that was started.</summary>
    /// <param name="operationId">The operation.</param>
    /// <param name="timeout">The per-shard budget, already formatted.</param>
    public static string RebuildStarted(string operationId, string timeout) =>
        "Started as operation " + operationId + "; per-shard timeout " + timeout + ".";

    /// <summary>The audit outcome of a rebuild that was already running.</summary>
    /// <param name="operationId">The operation.</param>
    public static string RebuildAlreadyRunning(string operationId) =>
        "Already running as operation " + operationId + "; nothing was started.";

    /// <summary>The outcome of a stop of an operation that does not exist in this scope.</summary>
    public static string NoSuchOperation => "No such operation in this scope.";

    /// <summary>The outcome of a stop that was asked of a running operation.</summary>
    /// <param name="operationId">The operation.</param>
    public static string OperationAsked(string operationId) => "Asked operation " + operationId + " to stop.";

    /// <summary>The outcome of a stop of an operation that had finished.</summary>
    /// <param name="operationId">The operation.</param>
    public static string OperationNoLongerRunning(string operationId) => "Operation " + operationId + " was no longer running.";

    /// <summary>The outcome of a control the daemon carried out.</summary>
    public static string ControlDone => "Done.";

    /// <summary>What a control that failed says in the audit ring: the type of the failure, never its words.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static string ControlFailed(string exceptionType) => "Failed (" + exceptionType + ").";

    /// <summary>The refusal of a correction aimed at a file whose database the studio does not hold: a runtime tenant's.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    /// <param name="storeKey">The store's key.</param>
    public static string CorrectionNeedsAHeldFile(string database, string storeKey) =>
        "Nothing was changed: database '" + database + "' of Fisher store '" + storeKey + "' is a file whose tenant is registered while the process runs, and resolving its database for a write would register that tenant. Correct progression from the application's own code.";

    /// <summary>The refusal of a correction for a store whose tenancy is a dynamic or the application's own one.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string CorrectionNeedsAKnownTenancy(string storeKey) =>
        "Nothing was changed: Fisher store '" + storeKey + "' places its tenants while the process runs or with a tenancy of the application's own, and correcting progression would reach files the studio cannot name first.";

    /// <summary>The refusal of a correction for a store whose event store the application did not register.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string CorrectionNoEventStore(string storeKey) =>
        "Nothing was changed: Fisher registered no event store for Fisher store '" + storeKey + "' in this container.";

    /// <summary>The audit outcome of an advance of the high-water mark.</summary>
    /// <param name="outcome">What Fisher answered.</param>
    /// <param name="previousMark">The mark before.</param>
    /// <param name="newMark">The mark after.</param>
    /// <param name="skipped">How many sequences were skipped.</param>
    public static string HighWaterAdvanceOutcome(string outcome, long previousMark, long newMark, long skipped) =>
        outcome + ": the mark was " + previousMark.ToString(System.Globalization.CultureInfo.InvariantCulture) + " and is "
        + newMark.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", "
        + skipped.ToString(System.Globalization.CultureInfo.InvariantCulture) + " sequences skipped.";

    /// <summary>The audit outcome of a correction of progression.</summary>
    /// <param name="reach">Which files it reached.</param>
    public static string CorrectionOutcome(string reach) => "Progression was pulled back to the highest real sequence in " + reach + ".";

    /// <summary>What a correction that reached one file calls it.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    public static string CorrectionOneFile(string database) => "database '" + database + "'";

    /// <summary>What a correction that reached every file of the store calls them.</summary>
    /// <param name="storeKey">The store's key.</param>
    public static string CorrectionEveryFile(string storeKey) => "every database of Fisher store '" + storeKey + "'";

    /// <summary>The refusal of the removal of an orphaned row from a file whose database the studio does not hold.</summary>
    /// <param name="database">The file's identity, escaped and bounded.</param>
    /// <param name="row">The row's name, escaped and bounded.</param>
    public static string OrphanRemovalNeedsAHeldFile(string database, string row) =>
        "The row " + row + " was not removed: database '" + database + "' is a file whose tenant is registered while the process runs, and resolving its database for a write would register that tenant.";

    /// <summary>The audit outcome of a removed row.</summary>
    public static string OrphanRemoved => "Removed one row of fi_event_progression, and with it the parked identities and slice-index rows of the projection version its name belongs to, which nothing registered here uses.";

    /// <summary>The refusal of the removal of an orphan whose name and version are a registered projection's: Fisher's removal would empty what that projection's running shards read.</summary>
    /// <param name="row">The row's name, escaped and bounded.</param>
    /// <param name="projection">The registered projection's name, escaped and bounded.</param>
    public static string OrphanRemovalReachesAProjection(string row, string projection) =>
        "The row " + row + " was not removed: Fisher's removal also deletes the parked identities and the slice-index rows of the projection version a row's name belongs to, for every tenant, and " + projection
        + " is registered at that version, so its running shards would lose what they read. Nothing was removed.";

    /// <summary>What the orphan's row says in place of a Remove button when its removal would reach a registered projection.</summary>
    /// <param name="projection">The registered projection's name, escaped and bounded.</param>
    public static string OrphanNotOfferedLiveProjection(string projection) =>
        "Not offered for removal: Fisher's removal also deletes the parked identities and slice-index rows of the version this name belongs to, and " + projection + " is registered at that version.";

    /// <summary>What the page says of a removed row.</summary>
    /// <param name="row">The row's name, as the table holds it.</param>
    public static string OrphanRemovedMessage(string row) => "Removed the progression row " + row + ".";

    /// <summary>The failure when Fisher's removal returned and the row is still there.</summary>
    public static string OrphanStillThere => "Fisher's removal returned, and the progression row is still in fi_event_progression.";

    /// <summary>The explanation of the high-water mark: a Fisher file keeps no open transactions to ask about.</summary>
    public static string HighWaterNotExplained =>
        "Fisher numbers its events from the events table's own key, so no open transaction can hold a gap, and a SQLite file has no sessions or locks to ask: there is nothing to explain here.";

    /// <summary>The Overview's tile when the projection summary could not be read.</summary>
    /// <param name="exceptionType">The failure's type name.</param>
    public static string SummaryUnreadable(string exceptionType) => "The projections could not be read (" + exceptionType + ").";
}
