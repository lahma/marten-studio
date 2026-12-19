namespace DataStudio.Wolverine.Services;

/// <summary>
/// The Wolverine module's own sentences (D49, D57): the shell's <c>StudioText</c> does not change, so none of its words are borrowed. One place, so
/// that a rename of the product is one edit, pinned by <c>WolverineWordsTests</c>.
/// </summary>
internal static class WolverineText
{
    /// <summary>The module's key: its audit scope kind, and its segment under the studio's mount.</summary>
    public const string Key = "wolverine";

    /// <summary>The module's name: the rail's credit line, the chip's headings and the front page's tile.</summary>
    public const string ProductName = "Wolverine";

    /// <summary>The title of the module's rail section.</summary>
    public const string RailSection = "Wolverine";

    /// <summary>The label of the rail's first entry, the message stores page.</summary>
    public const string MessageStoresLabel = "Message stores";

    /// <summary>The durable audit events the Wolverine module logs, as the Activity page's footer names them: 9700 to 9704, see D57.</summary>
    public const string AuditEventIds = "9700-9704";

    /// <summary>The capability chip's group name, under the module's: <c>Wolverine: writes</c>.</summary>
    public const string CapabilitiesGroup = "writes";

    /// <summary>What the shell's front page says under the module's name.</summary>
    public const string Summary = "Dead letters, stuck and scheduled messages, and nodes of the application's Wolverine message stores.";

    /// <summary>The sentence the anonymous banner adds after the shell's own.</summary>
    public const string ExposedSentence =
        "The Wolverine pages show the message stores of this application's Wolverine: their counts, dead letters with their headers "
        + "and bodies, stuck and scheduled messages, nodes and agents, and the handlers it knows.";

    /// <summary>What the module says when the host has no Wolverine, in place of its stores.</summary>
    public const string NoWolverine = "This application has no Wolverine, so there are no message stores to show.";

    /// <summary>What the module says before the host has started, in place of its stores: Wolverine has not found them yet.</summary>
    public const string NotStarted = "Wolverine has not started yet, so its message stores are not known. Try again once the application is running.";

    /// <summary>The validation failure of a null <c>WolverineModuleOptions.Capabilities</c>.</summary>
    public const string CapabilitiesNull =
        "WolverineModuleOptions.Capabilities cannot be null: use new WolverineCapabilities() for none, or WolverineCapabilities.All()";

    /// <summary>The validation failure of a <c>WolverineModuleOptions.QueryTimeout</c> out of its bounds.</summary>
    public const string QueryTimeoutOutOfBounds = "WolverineModuleOptions.QueryTimeout must be between one second and ten minutes";

    /// <summary>The master switch's option, as a host writes it: named by the chip while the switch is on.</summary>
    public const string ReadOnlyOption = "WolverineModuleOptions.ReadOnly";

    /// <summary>The one-line opt-in that turns every capability on, as a host writes it.</summary>
    public const string AllCapabilitiesOption = "WolverineCapabilities.All()";

    /// <summary>The option that switches the replay capability on, as a host writes it.</summary>
    public const string ReplayDeadLettersOption = "WolverineModuleOptions.Capabilities.ReplayDeadLetters";

    /// <summary>The option that switches the discard capability on, as a host writes it.</summary>
    public const string DiscardDeadLettersOption = "WolverineModuleOptions.Capabilities.DiscardDeadLetters";

    // ------------------------------------------------------------------------------------------------
    // The scope: the header's selector, the page frame and what a visitor is told instead of a page (WM-4)
    // ------------------------------------------------------------------------------------------------

    /// <summary>The header selector's label of the store.</summary>
    public const string StoreLabel = "Store";

    /// <summary>The header selector's label of the tenant filter.</summary>
    public const string TenantLabel = "Tenant";

    /// <summary>The tenant filter's placeholder, and what it means while it is empty.</summary>
    public const string AllTenants = "All tenants";

    /// <summary>The tenant filter's apply button.</summary>
    public const string ApplyTenantButton = "Apply";

    /// <summary>The accessible name of the tenant filter's apply button.</summary>
    public const string ApplyTenant = "Apply tenant";

    /// <summary>What the frame says when the application holds no message store the visitor may see.</summary>
    public const string NoStoreYouMaySee = "There is no message store you may see here.";

    /// <summary>What the frame says when the address names a store, or a store and tenant, that is not open to the visitor: a refused one reads as a missing one.</summary>
    public const string StoreNotFound = "That message store was not found.";

    /// <summary>The label of a main store.</summary>
    public const string KindMain = "main";

    /// <summary>The label of a tenant's database.</summary>
    public const string KindTenantDatabase = "tenant database";

    /// <summary>The label of an ancillary store.</summary>
    public const string KindAncillary = "ancillary";

    /// <summary>The audit scope's label of a store, with its tenant: <c>{store} / {tenant}</c>.</summary>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="tenant">The tenant filter, or <see langword="null" />.</param>
    public static string ScopeLabel(string store, string? tenant) => tenant is null ? store : store + " / " + tenant;

    // ------------------------------------------------------------------------------------------------
    // Message stores (WM-4)
    // ------------------------------------------------------------------------------------------------

    /// <summary>The title of the first page.</summary>
    public const string MessageStoresTitle = "Message stores";

    /// <summary>The accessible name of the status line of the page.</summary>
    public const string MessageStoresStatusLabel = "Message stores at a glance";

    /// <summary>The accessible name of the table of stores.</summary>
    public const string MessageStoresTableLabel = "Message stores";

    /// <summary>What the first page's About says: what the numbers are and how often they are read.</summary>
    public const string MessageStoresAbout =
        "Each row is one message store of this application's Wolverine: the main store, the databases of a tenant-per-database setup that Wolverine has already found, "
        + "and the ancillary stores. The numbers are Wolverine's own exact counts of its durable inbox, scheduled messages, outbox and dead letters "
        + "(IMessageStoreAdmin.FetchCountsAsync), one query per store at each refresh, however many people are watching. A tenant database Wolverine finds after "
        + "the application started appears once Wolverine knows it; the studio never searches for one, and creates and migrates nothing.";

    /// <summary>The header of the store's kind.</summary>
    public const string ColumnKind = "Kind";

    /// <summary>The header of the store's database and schema.</summary>
    public const string ColumnStore = "Database / schema";

    /// <summary>The header of the incoming count.</summary>
    public const string ColumnIncoming = "Incoming";

    /// <summary>The header of the scheduled count.</summary>
    public const string ColumnScheduled = "Scheduled";

    /// <summary>The header of the outgoing count.</summary>
    public const string ColumnOutgoing = "Outgoing";

    /// <summary>The header of the age of the oldest outgoing message.</summary>
    public const string ColumnOldestOutgoing = "Oldest outgoing";

    /// <summary>The header of the dead-letter count.</summary>
    public const string ColumnDeadLetters = "Dead letters";

    /// <summary>The header of the handled count.</summary>
    public const string ColumnHandled = "Handled";

    /// <summary>What a count that was not read says.</summary>
    public const string NotRead = "n/a";

    /// <summary>
    /// The line a store shows in place of its counts when they are the whole store's and the visitor's access, or the tenant filter, is of one tenant: Wolverine keeps no tenant filter inside one database, so the counts of a
    /// store its tenants share are every tenant's. It names no policy and no tenant.
    /// </summary>
    public const string WholeStoreNeeded = "These counts are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.";

    /// <summary>What the page says while a refresh failed and the last numbers stay on screen.</summary>
    public const string CouldNotRefresh = "Could not refresh: showing what was last read. The next refresh will try again.";

    /// <summary>What the page says when its first read threw: the read runner returns failures as values, so this is a dying circuit, and the log has it.</summary>
    public const string ReadFailed = "Could not read the message stores. The application's log has the reason.";

    /// <summary>What a store's row says when its read ran out of the query timeout.</summary>
    public const string FailureTimeout = "The read timed out.";

    /// <summary>What a store's row says when the store could not be reached.</summary>
    public const string FailureUnreachable = "The store could not be reached.";

    /// <summary>What a store's row says when Wolverine's tables are not there: the studio creates nothing.</summary>
    public const string FailureMissingTables = "Wolverine's message tables are missing from this store.";

    /// <summary>What a store's row says when its read failed for another reason; the log has it.</summary>
    public const string FailureOther = "The read failed. The application's log has the reason.";

    /// <summary>The status line's count of stores.</summary>
    public const string StoreNoun = "store";

    /// <summary>The plural of <see cref="StoreNoun" />.</summary>
    public const string StoresNoun = "stores";

    /// <summary>The status line's noun for dead letters.</summary>
    public const string DeadLetterNoun = "dead letter";

    /// <summary>The plural of <see cref="DeadLetterNoun" />.</summary>
    public const string DeadLettersNoun = "dead letters";

    /// <summary>What a store's row says about the number of scheduled messages that are due.</summary>
    /// <param name="due">How many of them are due.</param>
    public static string ScheduledDue(string due) => $"{due} due";

    // ------------------------------------------------------------------------------------------------
    // Capabilities, the startup guard and the audit log (WM-4)
    // ------------------------------------------------------------------------------------------------

    /// <summary>What a visitor is told when a service refuses a capability that is off: neutral, naming no option (D4, #74, #88); the disabled control's hint and the log have the option.</summary>
    /// <param name="action">What was tried.</param>
    public static string CapabilityNotAvailable(string action) => action + " is not available here.";

    /// <summary>The words for replaying dead letters, as an action.</summary>
    public const string ReplayDeadLettersAction = "Replaying dead letters";

    /// <summary>The words for discarding dead letters, as an action.</summary>
    public const string DiscardDeadLettersAction = "Discarding dead letters";

    /// <summary>The log's and the audit's sentence for a capability refused by a master switch.</summary>
    /// <param name="capability">The capability's name.</param>
    /// <param name="option">The master switch that is on, as a host writes it.</param>
    public static string CapabilityRefusedReadOnly(string capability, string option) =>
        $"Data Studio refused '{capability}' because {option} is true, which turns every capability off.";

    /// <summary>The log's and the audit's sentence for a capability that is off.</summary>
    /// <param name="capability">The capability's name.</param>
    /// <param name="option">The option that would turn it on, as a host writes it.</param>
    public static string CapabilityRefusedDisabled(string capability, string option) =>
        $"Data Studio refused '{capability}' because {option} is false.";

    /// <summary>The audit message of an entry a store or tenant policy refused: it names nothing.</summary>
    public const string RefusedEntry = "Refused by the store or write policy.";

    /// <summary>The refusal of a host that has the module and no Wolverine.</summary>
    public const string NoWolverineRegistered =
        "The Wolverine module needs Wolverine in the host: call UseWolverine() on the host builder or AddWolverine() on its services (package WolverineFx).";

    /// <summary>The refusal of a host that enabled a capability with no policy to decide who may use it.</summary>
    /// <param name="capabilities">The capabilities enabled, comma separated.</param>
    /// <param name="readOnlyOption">The shell's master switch, as a host writes it.</param>
    public static string CapabilityWithoutPolicy(string capabilities, string readOnlyOption) =>
        $"Data Studio has {capabilities} enabled and no policy decides who may use them: every visitor admitted to the studio could replay or discard the dead letters of every message store. "
        + "Set WolverineModuleOptions.WriteAuthorizationPolicy (asked for each use of a capability) or WolverineModuleOptions.StoreAuthorizationPolicy (asked for every read and, "
        + $"without a write policy, for each write), or turn the capabilities off; {ReadOnlyOption} = true or {readOnlyOption} = true turns them all off.";

    /// <summary>The refusal of an application deployed without the shell the module needs.</summary>
    /// <param name="version">DataStudio.Wolverine's own release version.</param>
    /// <param name="required">The version of the shell the module needs.</param>
    public static string ShellNotDeployed(string version, string required) =>
        $"DataStudio.Wolverine {version} needs DataStudio {required} exactly, and this application was deployed " +
        $"without DataStudio. The usual cause is a central PackageVersion for DataStudio at another " +
        $"version under CentralPackageTransitivePinningEnabled: NuGet then drops DataStudio from the graph " +
        $"without a warning. The packages are released together: pin DataStudio to {required}, or remove " +
        $"its PackageVersion row and let DataStudio.Wolverine bring it.";

    /// <summary>The refusal of a shell that is not the module's own build.</summary>
    /// <param name="version">DataStudio.Wolverine's own version, as far as it was compared.</param>
    /// <param name="shown">The version of the shell the module needs, as far as it was compared.</param>
    /// <param name="found">The version of the shell that was found.</param>
    /// <param name="required">The release version of the shell the module needs.</param>
    public static string ShellVersionMismatch(string version, string shown, string found, string required) =>
        $"DataStudio.Wolverine {version} needs DataStudio {shown} exactly, and found DataStudio " +
        $"{found}. The packages are released together and must be upgraded together: a central " +
        $"PackageVersion or a PackageReference for DataStudio must say {required}, or be removed and let " +
        $"DataStudio.Wolverine bring it.";

    /// <summary>The refusal of a Wolverine below the module's floor or of another major version, naming the version found and the range accepted.</summary>
    /// <param name="version">DataStudio.Wolverine's own release version.</param>
    /// <param name="found">The version of Wolverine that was found.</param>
    /// <param name="range">The versions accepted, as a NuGet range.</param>
    /// <param name="floor">The lowest version accepted.</param>
    /// <param name="major">The major version accepted.</param>
    public static string WolverineRefusal(string version, string found, string range, string floor, string major) =>
        $"DataStudio.Wolverine {version} reads Wolverine's message stores with WolverineFx {range}, and this application uses Wolverine {found}. " +
        $"Use a WolverineFx {floor} or later of major version {major} for this Data Studio.";

    /// <summary>The startup problem of a build that carries no Wolverine floor: a defect of the package.</summary>
    /// <param name="metadataKey">The key of the assembly metadata the floor is written under.</param>
    /// <param name="shown">What the metadata says, quoted, or <c>missing</c>.</param>
    public static string FloorMissing(string metadataKey, string shown) =>
        $"DataStudio.Wolverine was built without its Wolverine floor ({metadataKey} is {shown}); this is a defect of the package.";
}
