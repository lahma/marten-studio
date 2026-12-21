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

    /// <summary>The tenant select's last entry, which opens a box for a tenant the list does not hold (a tenant past the list's cap, or one Wolverine does not list).</summary>
    public const string OtherTenant = "Other…";

    /// <summary>The accessible name of the box the "Other…" entry opens.</summary>
    public const string OtherTenantLabel = "Other tenant";

    /// <summary>The placeholder of the box the "Other…" entry opens.</summary>
    public const string OtherTenantPlaceholder = "Tenant id";

    /// <summary>The hint of the box the "Other…" entry opens: a typed tenant applies on Enter.</summary>
    public const string OtherTenantHint = "Type the tenant id and press Enter";

    /// <summary>What the header's selector says in place of a store when the visitor has none to choose.</summary>
    public const string NoStoreSelector = "No message store";

    /// <summary>A store in the header's picker when it is not the main one: its database and schema, then what it is.</summary>
    /// <param name="name">The database and schema.</param>
    /// <param name="kind">The words for its kind.</param>
    public static string StoreOption(string name, string kind) => $"{name} · {kind}";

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

    /// <summary>The noun of a latched sender in the status line of Message stores (3.1.2, issue #267).</summary>
    public const string LatchedSenderNoun = "latched sender";

    /// <summary>The plural of <see cref="LatchedSenderNoun" />.</summary>
    public const string LatchedSendersNoun = "latched senders";

    /// <summary>The note of the latched-senders fact: what it explains of the Outgoing column, whose view it is, and where the senders are named.</summary>
    public const string LatchedSendersNote =
        "On this node, these durable senders stopped sending, so what they would send waits in the outbox until they recover, and the Outgoing counts include it. This is this node's own view: another node of the application has its own senders. "
        + "The Endpoints panel of Message handlers names them.";

    /// <summary>The accessible name of the note of the latched-senders fact.</summary>
    public const string LatchedSendersNoteLabel = "About latched senders";

    /// <summary>What the first page's About says: what the numbers are and how often they are read.</summary>
    public const string MessageStoresAbout =
        "Each row is one message store of this application's Wolverine: the main store, the databases of a tenant-per-database setup that Wolverine has already found, "
        + "and the ancillary stores. The numbers are Wolverine's own counts of its durable inbox, scheduled messages, outbox and dead letters "
        + "(IMessageStoreAdmin.FetchCountsAsync), one query per store at each refresh, however many people are watching; its PostgreSQL store counts the outbox and the dead letters (and, with inbox partitioning, the incoming, scheduled and handled messages) "
        + "from the planner's statistics once a table holds about 10,000 rows, and exactly below that; the page cannot tell which numbers those are. Oldest outgoing is when Wolverine stored its oldest outgoing message: none means the outbox is empty, and not reported that it holds messages and Wolverine gave no time. A tenant database Wolverine finds after "
        + "the application started appears once Wolverine knows it; the studio never searches for one, and creates and migrates nothing. "
        + "Outgoing counts the messages waiting in a store's outbox, and Wolverine's store API has no list of them by destination or by node, so this page shows no list of them: Stuck messages lists only those no node owns.";

    /// <summary>What the note beside a store's Outgoing count says it is and what cannot be shown (#293); the link to Stuck messages follows it, for a visitor who may read the store.</summary>
    public const string OutgoingNote = "Wolverine's count of the messages waiting in this store's outbox. Its store API has no list of them by destination or by node, so which messages wait, and for which destination, is not shown here.";

    /// <summary>The words before the link to Stuck messages in the note of <see cref="OutgoingNote" />.</summary>
    public const string OutgoingNoteUnownedBefore = "Messages no node owns are on";

    /// <summary>The accessible name of the note beside a store's Outgoing count.</summary>
    public const string OutgoingNoteLabel = "About the outgoing count";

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

    /// <summary>What the oldest outgoing message says when the outbox holds none: an empty outbox has no oldest message.</summary>
    public const string OldestOutgoingNone = "none";

    /// <summary>What the oldest outgoing message says when the outbox holds messages and Wolverine did not report when the oldest was stored.</summary>
    public const string OldestOutgoingNotReported = "not reported";

    /// <summary>The note beside <see cref="OldestOutgoingNotReported" />: Wolverine fills the time only for a store that measures it (the relational stores, from 7.0.0 to 7.2.0), while the outbox stale time is set (by default since 7.0, unless the application removed it), and when it could read what it stored.</summary>
    public const string OldestOutgoingNotReportedWhy = "Wolverine did not report when the oldest outgoing message was stored: it measures that only where the message store supports it and Durability.OutboxStaleTime is set (Wolverine 7 sets it by default, unless the application removed it), the outbox emptied between Wolverine's count and its read of the oldest, or Wolverine could not read the time it stored.";

    /// <summary>The accessible name of the note beside <see cref="OldestOutgoingNotReported" />.</summary>
    public const string OldestOutgoingNotReportedWhyLabel = "Why the oldest outgoing message is not reported";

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

    // ------------------------------------------------------------------------------------------------
    // The Dead letter queue and one dead letter (WM-5)
    // ------------------------------------------------------------------------------------------------

    /// <summary>The label of the rail's second entry, the dead letter queue.</summary>
    public const string DeadLettersLabel = "Dead letter queue";

    /// <summary>The title of the Dead letter queue.</summary>
    public const string DeadLettersTitle = "Dead letter queue";

    /// <summary>The title of the page of one dead letter, before its message type is known.</summary>
    public const string DeadLetterTitle = "Dead letter";

    /// <summary>What the queue's About says: what a dead letter is in Wolverine, what the list is and what the studio does not do.</summary>
    public const string DeadLettersAbout =
        "A dead letter is a message Wolverine gave up on after its error handling ran out: it moved the envelope, with its exception, from the inbox to the message store's dead letter table. "
        + "This list is Wolverine's own query of one message store (IDeadLetters.QueryAsync), 50 to a page, and its counts are exact. Wolverine keeps no tenant filter inside one database, so a store its tenants "
        + "share lists every tenant's dead letters, each with its tenant. A dead letter recorded before Wolverine kept failure times shows its sent time as the failure time, marked (sent), and counts it in a group's first and last failure. Replay and discard change dead letters only where a host turned them on: replaying marks a dead letter for replay, and Wolverine's own durability agent, if the application runs one, moves it back to the inbox.";

    /// <summary>The accessible name of the queue's table of dead letters.</summary>
    public const string DeadLettersTableLabel = "Dead letters";

    /// <summary>The accessible name of the queue's table of groups.</summary>
    public const string DeadLetterGroupsTableLabel = "Dead letter groups";

    /// <summary>The accessible name of the queue's status line.</summary>
    public const string DeadLettersStatusLabel = "Dead letters at a glance";

    /// <summary>The line above the table of a store its tenants share: the list is every tenant's.</summary>
    public const string SharedStoreList =
        "Wolverine keeps no tenant filter inside one database: this store's dead letters are every tenant's, each with its tenant, and the tenant chosen does not filter them.";

    /// <summary>What the page says in place of a store's dead letters when the visitor may not read the whole store.</summary>
    public const string WholeStoreNeededForList = "These dead letters are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.";

    /// <summary>What the table says when no dead letter matches.</summary>
    public const string NoDeadLettersMatch = "No dead letters match";

    /// <summary>The empty state's sentence when a filter is set.</summary>
    public const string NoDeadLettersMatchFilter = "No dead letter matches these filters.";

    /// <summary>The empty state's sentence when none is.</summary>
    public const string NoDeadLettersInStore = "This message store has no dead letters.";

    /// <summary>What the page says when the read of the dead letters failed, in place of its table.</summary>
    public const string DeadLettersReadFailed = "Could not read the dead letters of this store.";

    /// <summary>The label of the refresh button.</summary>
    public const string Refresh = "Refresh";

    /// <summary>The label of the button that clears the filters.</summary>
    public const string ClearFilters = "Clear";

    /// <summary>The accessible name of the filter row.</summary>
    public const string FiltersLabel = "Dead letter filters";

    /// <summary>The message type filter's label.</summary>
    public const string FilterMessageType = "Message type";

    /// <summary>The exception type filter's label.</summary>
    public const string FilterExceptionType = "Exception type";

    /// <summary>The exception message filter's label.</summary>
    public const string FilterExceptionMessage = "Exception message contains";

    /// <summary>The endpoint filter's label.</summary>
    public const string FilterEndpoint = "Endpoint";

    /// <summary>The lower time bound's label: the failure time, in UTC.</summary>
    public const string FilterFrom = "Failed from";

    /// <summary>The upper time bound's label.</summary>
    public const string FilterTo = "Failed until";

    /// <summary>The label of the filter on whether a dead letter is marked for replay (Wolverine's own flag is called replayable).</summary>
    public const string FilterReplayable = "Marked for replay";

    /// <summary>The archived filter's label.</summary>
    public const string FilterArchived = "Archived";

    /// <summary>The group-by select's label.</summary>
    public const string FilterGroupBy = "Group by";

    /// <summary>The accessible name of the note beside a filter's box.</summary>
    /// <param name="filter">The filter's label.</param>
    public static string FilterHintLabel(string filter) => $"About the {filter} filter";

    /// <summary>The note beside the message type and exception type boxes: what they match.</summary>
    public const string FilterTypeHint = "The full name; the short name the list shows is looked up.";

    /// <summary>The note beside the endpoint box: what it matches.</summary>
    public const string FilterEndpointHint = "The whole address; part of one is looked up.";

    /// <summary>The start of the empty state's sentence when no dead letter has the message type typed exactly (the type follows, in code).</summary>
    public const string NoExactMessageType = "No dead letter has the message type";

    /// <summary>The start of the empty state's sentence when no dead letter has the exception type typed exactly (the type follows, in code).</summary>
    public const string NoExactExceptionType = "No dead letter has the exception type";

    /// <summary>The start of the empty state's sentence when no dead letter was received on the endpoint typed exactly (the address follows, in code).</summary>
    public const string NoExactEndpoint = "No dead letter was received on";

    /// <summary>The end of those sentences, which the links of the keys that may have been meant follow.</summary>
    public const string ExactlyDidYouMean = "exactly. Did you mean:";

    /// <summary>The failure group filter's label, drawn only while a group's link set it.</summary>
    public const string FilterFailureGroup = "Failure group";

    /// <summary>The link that removes the failure group filter.</summary>
    public const string RemoveFilter = "Remove";

    /// <summary>The option that applies no filter.</summary>
    public const string AnyOption = "any";

    /// <summary>The option of a yes.</summary>
    public const string YesOption = "yes";

    /// <summary>The option of a no.</summary>
    public const string NoOption = "no";

    /// <summary>The archived filter's option for the dead letters that are not archived.</summary>
    public const string ArchivedNo = "not archived";

    /// <summary>The archived filter's option for the archived ones only.</summary>
    public const string ArchivedOnly = "archived only";

    /// <summary>The group-by select's option for no grouping.</summary>
    public const string GroupByNone = "none";

    /// <summary>The group-by select's option for the message type.</summary>
    public const string GroupByMessageType = "message type";

    /// <summary>The group-by select's option for the exception type.</summary>
    public const string GroupByExceptionType = "exception type";

    /// <summary>The group-by select's option for the endpoint.</summary>
    public const string GroupByEndpoint = "endpoint";

    /// <summary>The group-by select's option for the failure group.</summary>
    public const string GroupByFailureGroup = "failure group";

    /// <summary>The header of the failure time.</summary>
    public const string ColumnFailedAt = "Failed at";

    /// <summary>The header of the message type.</summary>
    public const string ColumnMessageType = "Message type";

    /// <summary>The header of the exception.</summary>
    public const string ColumnException = "Exception";

    /// <summary>The header of the endpoint.</summary>
    public const string ColumnEndpoint = "Endpoint";

    /// <summary>The header of the tenant.</summary>
    public const string ColumnTenant = "Tenant";

    /// <summary>The header of the last column of the queue when the store counts replays: the count, and the chips of a row.</summary>
    public const string ColumnReplays = "Replays";

    /// <summary>The header of the last column of the queue when the store counts no replays and the column only carries the chips of a row (marked for replay, archived).</summary>
    public const string ColumnStatus = "Status";

    /// <summary>The header of a group's key.</summary>
    public const string ColumnGroupKey = "Group";

    /// <summary>The header of a group's count.</summary>
    public const string ColumnCount = "Dead letters";

    /// <summary>The header of a group's first failure.</summary>
    public const string ColumnFirstFailure = "First failure";

    /// <summary>The header of a group's last failure.</summary>
    public const string ColumnLastFailure = "Last failure";

    /// <summary>The note beside a group's first-failure and last-failure headers: Wolverine's summary falls back to the sent time in SQL and says which bounds did, so no single time is marked (#289).</summary>
    public const string GroupFailureNote = "A dead letter recorded before Wolverine kept failure times counts here with its sent time.";

    /// <summary>The accessible name of the note beside <see cref="ColumnFirstFailure" />.</summary>
    public const string GroupFirstFailureNoteLabel = "About the first failure of a group";

    /// <summary>The accessible name of the note beside <see cref="ColumnLastFailure" />.</summary>
    public const string GroupLastFailureNoteLabel = "About the last failure of a group";

    /// <summary>The chip of a dead letter that is marked for replay, which Wolverine's durability agent then moves back to the inbox. A dead letter that is not marked wears no chip.</summary>
    public const string ChipReplayable = "marked for replay";

    /// <summary>The chip of an archived dead letter.</summary>
    public const string ChipArchived = "archived";

    /// <summary>The status line's label, after a count, for the dead letters that are marked for replay.</summary>
    public const string ReplayableNoun = "marked for replay";

    /// <summary>The text of a failure group's key that the store gave no title for.</summary>
    public const string UntitledGroup = "(no title)";

    /// <summary>The title of the link back to the queue.</summary>
    public const string BackToQueue = "Dead letter queue";

    /// <summary>What the page of one dead letter says for an id that is malformed, missing or refused: one sentence for the three.</summary>
    public const string DeadLetterNotFound = "That dead letter was not found.";

    /// <summary>What the page of one dead letter says when the store could not be read.</summary>
    public const string DeadLetterReadFailed = "Could not read this dead letter. The application's log has the reason.";

    /// <summary>The label of the body's viewer.</summary>
    public const string BodyLabel = "Message body";

    /// <summary>The note under the body's raw view: a dead letter's body is the bytes Wolverine serialized, not a jsonb copy of them.</summary>
    public const string BodyStorageNote = "The message body as Wolverine serialized it, re-indented for reading.";

    /// <summary>What the body says when the envelope stored none.</summary>
    public const string NoBodyStored = "No body is stored for this dead letter.";

    /// <summary>What the body says when it is not JSON: its size and its content type.</summary>
    /// <param name="size">The size, formatted.</param>
    /// <param name="contentType">The content type, or the word for none.</param>
    public static string OpaqueBody(string size, string contentType) => $"{size} bytes of {contentType}. The studio shows a body only when it is JSON.";

    /// <summary>What the body says when it is over the bound.</summary>
    /// <param name="size">The size, formatted.</param>
    public static string BodyTooLarge(string size) => $"The body is {size} bytes, too large to show here.";

    /// <summary>The word for a content type the envelope did not say.</summary>
    public const string NoContentType = "unknown content type";

    /// <summary>The replacement of a credential header's value.</summary>
    public const string MaskedHeader = "masked";

    /// <summary>The fold of the Dead letter queue's less used filters.</summary>
    public const string MoreFilters = "More filters";

    /// <summary>The replacement of the value of a query parameter in an address the module shows (<c>?code=•••</c>): an address can carry a secret there, and the module never shows one.</summary>
    public const string MaskedQueryValue = "•••";

    /// <summary>The heading of the exception's facts.</summary>
    public const string SectionException = "Exception";

    /// <summary>The heading and the scroll region's label of the exception's stack trace, drawn from the <c>exception-stack</c> header.</summary>
    public const string SectionStackTrace = "Stack trace";

    /// <summary>The line that opens the rest of a stack trace whose first lines are drawn.</summary>
    /// <param name="count">How many lines are folded.</param>
    /// <param name="noun">"line" or "lines" for the count (<see cref="WolverineDisplay.Noun" />).</param>
    public static string StackMoreLines(string count, string noun) => $"{count} more {noun}";

    /// <summary>The heading of the envelope's facts.</summary>
    public const string SectionEnvelope = "Envelope";

    /// <summary>The heading of the headers.</summary>
    public const string SectionHeaders = "Headers";

    /// <summary>The accessible name of the side of the page.</summary>
    public const string FactsLabel = "Facts of this dead letter";

    /// <summary>The label of the exception type.</summary>
    public const string FactExceptionType = "Type";

    /// <summary>The label of the exception message.</summary>
    public const string FactExceptionMessage = "Message";

    /// <summary>The label of a failure group's title.</summary>
    public const string FactFailureTitle = "Failure";

    /// <summary>The label of a failure group's key.</summary>
    public const string FactFailureGroup = "Failure group";

    /// <summary>The label of the source.</summary>
    public const string FactSource = "Source";

    /// <summary>The label of the destination.</summary>
    public const string FactDestination = "Destination";

    /// <summary>The label of the endpoint that received the message.</summary>
    public const string FactReceivedOn = "Received on";

    /// <summary>The label of the reply address.</summary>
    public const string FactReplyUri = "Reply to";

    /// <summary>What a time says when Wolverine recorded none (a message that failed before its time was read).</summary>
    public const string TimeNotRecorded = "Not recorded";

    /// <summary>The muted marker after a failure time that is really the time the dead letter was sent (#274).</summary>
    public const string SentMarker = "(sent)";

    /// <summary>The title of a failure time that is the sent time: the exact time first, then why it stands there.</summary>
    /// <param name="time">The exact time, in the circuit's zone.</param>
    public static string SentTimeTitle(string time) => $"{time}. The time it was sent: this dead letter was recorded before Wolverine kept failure times.";

    /// <summary>What the detail page says in place of a failure time Wolverine did not keep, beside the time it was sent.</summary>
    /// <param name="sent">The sent time, in the circuit's zone.</param>
    public static string FailedAtNotRecordedSent(string sent) => $"Not recorded (sent {sent})";

    /// <summary>The label of the time the message was sent.</summary>
    public const string FactSentAt = "Sent at";

    /// <summary>The label of the execution time.</summary>
    public const string FactExecutionTime = "Execution time";

    /// <summary>The label of the correlation id.</summary>
    public const string FactCorrelationId = "Correlation id";

    /// <summary>The label of the conversation id.</summary>
    public const string FactConversationId = "Conversation id";

    /// <summary>The label of the saga id.</summary>
    public const string FactSagaId = "Saga id";

    /// <summary>The label of the tenant.</summary>
    public const string FactTenant = "Tenant";

    /// <summary>The label of the attempts.</summary>
    public const string FactAttempts = "Attempts";

    /// <summary>The label of the replay count.</summary>
    public const string FactReplayCount = "Replays";

    /// <summary>The label of the time of the last replay.</summary>
    public const string FactLastReplayedAt = "Last replayed";

    /// <summary>The label of the time the dead letter was archived.</summary>
    public const string FactArchivedAt = "Archived";

    /// <summary>The header of the headers table's names.</summary>
    public const string ColumnHeaderName = "Name";

    /// <summary>The header of the headers table's values.</summary>
    public const string ColumnHeaderValue = "Value";

    /// <summary>What the headers section says when the envelope has none.</summary>
    public const string NoHeaders = "No headers.";

    /// <summary>The status line's attempts: <c>3 attempts</c>.</summary>
    public const string AttemptNoun = "attempt";

    /// <summary>The plural of <see cref="AttemptNoun" />.</summary>
    public const string AttemptsNoun = "attempts";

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

    // ------------------------------------------------------------------------------------------------
    // Replay and discard (WM-6)
    // ------------------------------------------------------------------------------------------------

    /// <summary>The label of the control that replays one dead letter or the selected ones, and of the confirming button of its dialog.</summary>
    public const string ReplayButton = "Replay";

    /// <summary>The label of the control that discards one dead letter or the selected ones, and of the confirming button of its dialog.</summary>
    public const string DiscardButton = "Discard";

    /// <summary>The cancelling button of a write's dialog.</summary>
    public const string CancelButton = "Cancel";

    /// <summary>The bar's button that replays the rows selected on the page.</summary>
    /// <param name="count">How many rows are selected.</param>
    public static string ReplaySelected(string count) => $"Replay selected ({count})";

    /// <summary>The bar's button that discards the rows selected on the page.</summary>
    /// <param name="count">How many rows are selected.</param>
    public static string DiscardSelected(string count) => $"Discard selected ({count})";

    /// <summary>The menu item that replays every dead letter the view matches.</summary>
    public const string ReplayAllMatching = "Replay all matching…";

    /// <summary>The menu item that discards every dead letter the view matches.</summary>
    public const string DiscardAllMatching = "Discard all matching…";

    /// <summary>The text of the button that opens the page's menu of rare actions.</summary>
    public const string MoreActionsText = "⋯";

    /// <summary>The accessible name of the page's menu of rare actions.</summary>
    public const string MoreActionsLabel = "More dead letter actions";

    /// <summary>The accessible name of the note beside a disabled action.</summary>
    /// <param name="action">The action, as its button says it.</param>
    public static string ActionHintLabel(string action) => $"About {action}";

    /// <summary>The note beside an action whose capability is off: the option a host sets (D4).</summary>
    /// <param name="option">The option, as a host writes it.</param>
    public static string CapabilityOffHint(string option) => $"Not enabled. A host turns it on with {option} = true.";

    /// <summary>The note beside an action that a master switch turned off.</summary>
    /// <param name="option">The master switch that is on, as a host writes it.</param>
    public static string ReadOnlyHint(string option) => $"Read-only: {option} is true, which turns every action that changes dead letters off.";

    /// <summary>The label of the checkbox that selects every row of the page.</summary>
    public const string SelectAllRows = "Select every dead letter on this page";

    /// <summary>The label of the checkbox that selects one row.</summary>
    /// <param name="messageType">The row's message type.</param>
    public static string SelectRow(string messageType) => $"Select dead letter {messageType}";

    /// <summary>The accessible name of the bar that holds the actions on the selected rows.</summary>
    public const string SelectionBarLabel = "Actions on the selected dead letters";

    /// <summary>The title of the dialog that replays one dead letter.</summary>
    public const string ReplayOneTitle = "Replay this dead letter?";

    /// <summary>The title of the dialog that replays the selected dead letters.</summary>
    /// <param name="count">How many are selected.</param>
    public static string ReplaySelectedTitle(string count) => $"Replay {count} selected dead letters?";

    /// <summary>The title of the dialog that replays every matching dead letter.</summary>
    public const string ReplayMatchingTitle = "Replay all matching dead letters?";

    /// <summary>The title of the dialog that discards one dead letter.</summary>
    public const string DiscardOneTitle = "Discard this dead letter?";

    /// <summary>The title of the dialog that discards the selected dead letters.</summary>
    /// <param name="count">How many are selected.</param>
    public static string DiscardSelectedTitle(string count) => $"Discard {count} selected dead letters?";

    /// <summary>The title of the dialog that discards every matching dead letter.</summary>
    public const string DiscardMatchingTitle = "Discard all matching dead letters?";

    /// <summary>What a replay is, in the words of the dialog that confirms it.</summary>
    public const string ReplayExplanation =
        "Replay marks the dead letters for replay. Wolverine's durability agent then moves them back to the inbox, where the application's handlers run them again. "
        + "The studio sends nothing and runs no handler.";

    /// <summary>What a replay of one dead letter is, in the words of the dialog that confirms it.</summary>
    public const string ReplayExplanationOne =
        "Replay marks this dead letter for replay. Wolverine's durability agent then moves it back to the inbox, where the application's handlers run it again. "
        + "The studio sends nothing and runs no handler.";

    /// <summary>The sentence a replay's dialog adds when the application's durability mode runs no durability agent.</summary>
    public const string NoDurabilityAgent =
        "This application's durability mode runs no durability agent, so the dead letters stay marked for replay until an agent runs.";

    /// <summary>The sentence the dialog of a replay of one dead letter adds when the application's durability mode runs no durability agent.</summary>
    public const string NoDurabilityAgentOne =
        "This application's durability mode runs no durability agent, so the dead letter stays marked for replay until an agent runs.";

    /// <summary>What a discard is, in the words of the dialog that confirms it.</summary>
    public const string DiscardExplanation = "Discarding deletes the dead letters from the message store. It cannot be undone.";

    /// <summary>What a discard of one dead letter is, in the words of the dialog that confirms it.</summary>
    public const string DiscardExplanationOne = "Discarding deletes this dead letter from the message store. It cannot be undone.";

    /// <summary>The line of a dialog that names the store it acts on.</summary>
    /// <param name="store">The store, as the page names it.</param>
    public static string DialogStore(string store) => $"Message store: {store}.";

    /// <summary>The line of a dialog that names the filter of a set.</summary>
    /// <param name="filter">The filter in words.</param>
    public static string DialogFilter(string filter) => $"Filter: {filter}.";

    /// <summary>The line of a dialog that names how many dead letters a set held when the visitor opened it.</summary>
    /// <param name="count">The count, formatted.</param>
    /// <param name="noun">The noun for it.</param>
    public static string DialogCount(string count, string noun) => $"Matching when you opened this: {count} {noun}.";

    /// <summary>What a filter says when none is set.</summary>
    public const string NoFilterWords = "none, so every dead letter of the store";

    /// <summary>The filter's words: its message type.</summary>
    /// <param name="value">The value.</param>
    public static string FilterWordType(string value) => $"message type {value}";

    /// <summary>The filter's words: its exception type.</summary>
    /// <param name="value">The value.</param>
    public static string FilterWordException(string value) => $"exception type {value}";

    /// <summary>The filter's words: the text of its exception message.</summary>
    /// <param name="value">The value.</param>
    public static string FilterWordMessage(string value) => $"exception message contains {value}";

    /// <summary>The filter's words: its endpoint.</summary>
    /// <param name="value">The value.</param>
    public static string FilterWordEndpoint(string value) => $"received on {value}";

    /// <summary>The filter's words: the earliest failure time.</summary>
    /// <param name="value">The time, as the address writes it.</param>
    public static string FilterWordFrom(string value) => $"failed from {value} UTC";

    /// <summary>The filter's words: the latest failure time.</summary>
    /// <param name="value">The time, as the address writes it.</param>
    public static string FilterWordTo(string value) => $"failed until {value} UTC";

    /// <summary>The filter's words: marked for replay or not.</summary>
    /// <param name="replayable">Whether it selects the dead letters that are marked for replay.</param>
    public static string FilterWordReplayable(bool replayable) => replayable ? "marked for replay" : "not marked for replay";

    /// <summary>The filter's words: the archived state.</summary>
    /// <param name="only">Whether it selects the archived ones only, and every dead letter otherwise.</param>
    public static string FilterWordArchived(bool only) => only ? "archived only" : "archived or not";

    /// <summary>The filter's words: its failure group.</summary>
    /// <param name="value">The group's key.</param>
    public static string FilterWordFailureGroup(string value) => $"failure group {value}";

    /// <summary>The audit's name for a write that was aimed at one dead letter.</summary>
    public const string ScopeOne = "one";

    /// <summary>The audit's name for a write that was aimed at the rows selected on a page.</summary>
    public const string ScopeSelected = "selected";

    /// <summary>The audit's name for a write that was aimed at everything a filter matches.</summary>
    public const string ScopeFilter = "filter";

    /// <summary>The audit's name for the store of a write whose store the catalog does not hold: the visitor's own spelling is never written.</summary>
    public const string UnknownStore = "(unknown store)";

    /// <summary>The audit's target of a write on the selected rows.</summary>
    /// <param name="count">How many.</param>
    public static string AuditSelected(string count) => $"{count} selected";

    /// <summary>The audit's target of a write on everything a filter matches.</summary>
    /// <param name="count">How many the visitor confirmed.</param>
    /// <param name="filter">The filter in words.</param>
    public static string AuditFilter(string count, string filter) => $"all matching ({count} confirmed): {filter}";

    /// <summary>The audit's word for a count that Wolverine did not report.</summary>
    public const string NotReported = "not reported";

    /// <summary>The audit's message of a write that was not run because the count had changed.</summary>
    public const string AuditCountChanged = "Not run: the count of matching dead letters changed since it was confirmed.";

    /// <summary>The audit's message of a write whose visitor left (a page left, a closed tab) after the authorization passed and before the operation started.</summary>
    public const string AuditAbandoned = "Not run: abandoned. The visitor left before the operation started.";

    /// <summary>The audit's message of a write that was not run because nothing was selected or too much was.</summary>
    public const string AuditNothingRun = "Not run: no dead letter, or too many, were named.";

    /// <summary>The audit's message of a write that succeeded.</summary>
    /// <param name="action">What was done, in the past tense.</param>
    /// <param name="affected">How many Wolverine affected, or the word for not reported.</param>
    public static string AuditDone(string action, string affected) => $"{action}: {affected} affected.";

    /// <summary>The audit's message of a write that failed.</summary>
    /// <param name="action">What was tried.</param>
    /// <param name="kind">The kind of failure.</param>
    public static string AuditFailed(string action, string kind) => $"{action} failed: {kind}.";

    /// <summary>The audit's past tense of a replay.</summary>
    public const string AuditReplayed = "Replayed";

    /// <summary>The audit's past tense of a discard.</summary>
    public const string AuditDiscarded = "Discarded";

    /// <summary>The audit's gerund of a replay.</summary>
    public const string AuditReplaying = "Replaying";

    /// <summary>The audit's gerund of a discard.</summary>
    public const string AuditDiscarding = "Discarding";

    /// <summary>The sentence after a replay, in the place the action was.</summary>
    /// <param name="count">How many dead letters Wolverine marked.</param>
    /// <param name="noun">The noun for it.</param>
    public static string MarkedReplayable(string count, string noun) => $"Marked {count} {noun} for replay.";

    /// <summary>The sentence after a replay that Wolverine did not count.</summary>
    public const string MarkedReplayableUnreported = "Marked the dead letters for replay. Wolverine did not report how many.";

    /// <summary>The sentence after a discard.</summary>
    /// <param name="count">How many dead letters Wolverine deleted.</param>
    /// <param name="noun">The noun for it.</param>
    public static string DiscardedCount(string count, string noun) => $"Discarded {count} {noun}.";

    /// <summary>The sentence after a discard that Wolverine did not count.</summary>
    public const string DiscardedUnreported = "Discarded the dead letters. Wolverine did not report how many.";

    /// <summary>The refusal of a set whose count changed between its confirmation and the write; nothing was written.</summary>
    /// <param name="now">The count now.</param>
    /// <param name="confirmed">The count the visitor confirmed.</param>
    public static string CountChanged(string now, string confirmed) =>
        $"The matching dead letters changed since you confirmed: {now} now, {confirmed} confirmed. Review them and confirm again.";

    /// <summary>The sentence after a write that did not finish: it is one statement, so it changed either nothing or everything it named.</summary>
    /// <param name="action">What was tried, as a gerund.</param>
    /// <param name="reason">Why, in the words of a failed read.</param>
    public static string WriteFailed(string action, string reason) =>
        $"{action} did not finish. {reason} Wolverine runs it as one statement, so it changed either none or all of the dead letters it named: reload the list to see.";

    /// <summary>The audit's message of a write whose operation did not answer in time, or whose store could not be reached while it ran: the statement may have run.</summary>
    /// <param name="action">What was tried, as a gerund.</param>
    /// <param name="kind">The kind of failure.</param>
    public static string AuditMayHaveRun(string action, string kind) => $"{action} may have run: the operation did not answer ({kind}).";

    /// <summary>The sentence after a write that did not answer: it is one statement, and it may have run.</summary>
    /// <param name="action">What was tried, as a gerund.</param>
    public static string WriteMayHaveRun(string action) =>
        $"{action} may have run: the store did not answer, so it is not known whether it changed the dead letters.";

    /// <summary>What a menu item says about why a replay of a set is not offered under the archived-only filter: Wolverine's replay leaves archived dead letters out.</summary>
    public const string ReplayArchivedFirst = "Archived dead letters are left out of a replay: restore them first, or view the dead letters that are not archived.";

    /// <summary>The audit's message of a replay of a set that was refused because the filter selects archived dead letters only.</summary>
    public const string AuditArchivedNotReplayed = "Not run: Wolverine's replay leaves archived dead letters out, and the filter selects only archived ones.";

    /// <summary>The audit's message of a replay of one dead letter, or of selected rows, that was refused because every one named is archived.</summary>
    public const string AuditArchivedRowsNotReplayed = "Not run: Wolverine's replay leaves archived dead letters out, and every dead letter named is archived.";

    /// <summary>What Replay says about why it is not offered on a dead letter that is already marked for replay: marking again changes nothing.</summary>
    public const string ReplayAlreadyMarked = "This dead letter is already marked for replay.";

    /// <summary>What an archived dead letter's Replay says about why it is not offered.</summary>
    public const string ReplayArchivedOneFirst = "This dead letter is archived, and Wolverine's replay leaves archived dead letters out: restore it first.";

    /// <summary>The line a replay of selected rows adds when some of them are archived: those are left out.</summary>
    /// <param name="count">How many selected rows are archived.</param>
    public static string ReplaySkipsArchivedRows(string count) => count == "1"
        ? "1 selected dead letter is archived and is left out: Wolverine's replay skips archived dead letters."
        : $"{count} selected dead letters are archived and are left out: Wolverine's replay skips archived dead letters.";

    /// <summary>The line a replay's dialog adds under the archived-any filter: the count and the replay are of the dead letters that are not archived.</summary>
    public const string ReplaySkipsArchived = "Archived dead letters are left out of a replay: the count is of the dead letters that are not archived.";

    // Your own audit record and replay policy (#254)

    /// <summary>One message type a replay gate refused, with its reason.</summary>
    /// <param name="name">The type's short name.</param>
    /// <param name="reason">Why, as the gate said.</param>
    public static string ReplayRefusedType(string name, string reason) => $"{name} ({reason})";

    /// <summary>The count of refused types a sentence does not name.</summary>
    /// <param name="count">How many.</param>
    public static string AndMore(string count) => $"and {count} more";

    /// <summary>The sentence of a replay that a gate refused: nothing was marked.</summary>
    /// <param name="described">The refused types and their reasons.</param>
    public static string ReplayRefused(string described) => $"Nothing was replayed: the application's replay policy refuses {described}.";

    /// <summary>What a disabled Replay says about a type a gate refuses.</summary>
    /// <param name="described">The refused types and their reasons.</param>
    public static string ReplayRefusedHint(string described) => $"The application's replay policy refuses {described}.";

    /// <summary>The audit's message of a replay that a gate refused.</summary>
    /// <param name="names">The refused types' short names.</param>
    public static string AuditReplayRefused(string names) => $"Not run: the application's replay policy refused {names}.";

    /// <summary>The reason given for a type when its gate threw or did not answer in time: it refuses.</summary>
    public const string ReplayGateFailedReason = "The application's replay policy could not be asked.";

    /// <summary>The message of the exception written as event 9706 when a replay gate answers nothing: it reaches the host's log, so it is the module's word.</summary>
    public const string ReplayGateNoVerdict = "The replay gate returned no verdict.";

    /// <summary>The reason given for a refusal that carried none.</summary>
    public const string ReplayRefusedNoReason = "no reason was given";

    /// <summary>What a page says after a write that ran when the application's audit sink did not take its record.</summary>
    public const string AuditRecordFailed = "The application's audit record could not be written.";

    /// <summary>The audit's message of a replay of selected rows when none of them exists any more.</summary>
    public const string AuditNoneNamedExists = "Not run: none of the dead letters named exists.";

    /// <summary>The refusal of a write that names no dead letter.</summary>
    public const string NothingSelected = "Select at least one dead letter first.";

    /// <summary>The refusal of a write that names more dead letters than a page holds.</summary>
    /// <param name="max">The most a write on selected rows takes.</param>
    public static string TooManySelected(string max) => $"A write on selected dead letters takes at most {max}: a page.";

    /// <summary>The sentence for a write that was refused or whose target is missing: they read alike, so that a refusal does not say that a dead letter exists.</summary>
    public const string WriteNotFound = "That dead letter or message store was not found, or changing it is not allowed here.";

    /// <summary>The sentence on the page of a dead letter that was discarded.</summary>
    public const string DeadLetterDiscarded = "This dead letter was discarded.";

    /// <summary>The accessible name of the region that holds the outcome of an action.</summary>
    public const string OutcomeLabel = "Outcome of the last action";

    /// <summary>The sentence after a write that threw instead of answering: a fault of the studio, not of the store.</summary>
    public const string WriteThrew = "The action failed unexpectedly. The application's log has the reason.";

    /// <summary>The line of a dialog that names the dead letter it acts on.</summary>
    /// <param name="messageType">The message type's name.</param>
    /// <param name="id">The dead letter's id.</param>
    public static string DialogDeadLetter(string messageType, string id) => $"Dead letter: {messageType} {id}.";

    /// <summary>The label of a time box, with the zone it is read in.</summary>
    /// <param name="label">The box's own label.</param>
    /// <param name="zone">The circuit's zone, as the studio names it.</param>
    public static string ZonedLabel(string label, string zone) => $"{label} ({zone})";

    /// <summary>The phrase a visitor types to confirm discarding a set: the count it was confirmed at, with no separator.</summary>
    /// <param name="count">The count of dead letters.</param>
    public static string DiscardPhrase(string count) => $"discard {count}";

    /// <summary>The label of the busy button of a dialog whose write is running.</summary>
    public const string Working = "Working…";

    // ------------------------------------------------------------------------------------------------
    // Stuck messages and Scheduled messages (WM-7)
    // ------------------------------------------------------------------------------------------------

    /// <summary>The label of the rail's entry for stuck messages.</summary>
    public const string StuckLabel = "Stuck messages";

    /// <summary>The title of the Stuck messages page.</summary>
    public const string StuckTitle = "Stuck messages";

    /// <summary>The label of the rail's entry for scheduled messages.</summary>
    public const string ScheduledLabel = "Scheduled messages";

    /// <summary>The title of the Scheduled messages page.</summary>
    public const string ScheduledTitle = "Scheduled messages";

    /// <summary>What a stale time says when the application did not set one.</summary>
    public const string StaleTimeNotSet = "not set";

    /// <summary>What the Stuck messages page's About says: what each finding is in Wolverine's words, what the stale times in force are, and what the studio does not do.</summary>
    /// <param name="inbox">The inbox stale time in force, or the word for none.</param>
    /// <param name="outbox">The outbox stale time in force, or the word for none.</param>
    public static string StuckAbout(string inbox, string outbox) =>
        "These are the messages of one message store that no node is moving: Wolverine's durability agent recovers them, so a row here waits for an agent that is not running, or that has not got to it yet. "
        + $"Incoming: the inbox rows a node released (owner none) and, when the application set an inbox stale time, the rows any node has held for longer than it (inbox stale time: {inbox}). "
        + $"Outgoing: the outbox rows no node owns, oldest first, written before the outbox stale time (outbox stale time: {outbox}). "
        + "Scheduled: the scheduled messages whose time passed longer ago than Wolverine's poll for them (its scheduled job polling time) and that have still not been released. Each count is Wolverine's own (IDurabilityPassInboxSource and IStaleOutgoingSource), and each list shows the first 50 rows, "
        + "never a message body. The studio claims, restarts, reassigns and releases nothing.";

    /// <summary>The line above the findings when the application's durability mode runs no durability agent.</summary>
    public const string StuckNoAgent = "This application's durability mode runs no durability agent, so nothing moves these rows but an external durability pass.";

    /// <summary>What the page says in place of its findings when the store answers neither question, instead of a zero it did not read.</summary>
    public const string StuckNoSource = "This message store does not report stuck messages: it answers neither IDurabilityPassInboxSource nor IStaleOutgoingSource, so nothing is shown here, and no count is zero.";

    /// <summary>What the page says in place of its findings when the visitor may not read the whole store.</summary>
    public const string WholeStoreNeededForMessages = "These messages are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.";

    /// <summary>The line above the findings or the table of a store its tenants share: the rows are every tenant's.</summary>
    public const string SharedStoreMessages =
        "Wolverine keeps no tenant filter inside one database: this store's messages are every tenant's, each with its tenant, and the tenant chosen does not filter them.";

    /// <summary>The accessible name of the status line of the Stuck messages page.</summary>
    public const string StuckStatusLabel = "Stuck messages at a glance";

    /// <summary>The word of a finding's severity, which colour never says alone.</summary>
    public const string SeverityWarning = "Warning";

    /// <summary>The finding of incoming rows no node is handling.</summary>
    public const string StuckIncoming = "Incoming messages no node is handling";

    /// <summary>The finding of outgoing rows no node is sending.</summary>
    public const string StuckOutgoing = "Outgoing messages no node is sending";

    /// <summary>The finding of scheduled messages whose time has passed.</summary>
    public const string StuckScheduled = "Scheduled messages past due";

    /// <summary>The short label of the incoming finding, for the status line.</summary>
    public const string StuckIncomingShort = "incoming, no node handling";

    /// <summary>The short label of the outgoing finding, for the status line.</summary>
    public const string StuckOutgoingShort = "outgoing, no node sending";

    /// <summary>The short label of the scheduled finding, for the status line.</summary>
    public const string StuckScheduledShort = "scheduled, past due";

    /// <summary>What a finding's body says about incoming rows: what Wolverine means.</summary>
    public const string StuckIncomingMeaning =
        "Inbox rows that no live node is handling: released by their node (owner none), or, with an inbox stale time, held by a node for longer than it.";

    /// <summary>What a finding's body says about outgoing rows: what Wolverine means.</summary>
    public const string StuckOutgoingMeaning = "Outbox rows owned by no node, oldest first, which no sending agent has taken.";

    /// <summary>What a finding's body says about scheduled messages: what Wolverine means.</summary>
    public const string StuckScheduledMeaning =
        "Scheduled inbox rows whose execution time passed longer ago than Wolverine's poll for scheduled messages (its scheduled job polling time) and that have not been released to a handler: a message that fell due a moment ago is not stuck yet.";

    /// <summary>What a status line's fact says for a question the store does not answer.</summary>
    public const string StuckNotReported = "not reported";

    /// <summary>What a status line's fact says for a finding with no rows.</summary>
    public const string StuckNone = "none";

    /// <summary>The empty state's title when nothing is stuck.</summary>
    public const string NothingStuck = "Nothing is stuck";

    /// <summary>The empty state's sentence when nothing is stuck.</summary>
    public const string NothingStuckDescription = "No node-less message is waiting in this message store.";

    /// <summary>The summary line of a finding that has rows.</summary>
    /// <param name="count">The count, formatted.</param>
    /// <param name="noun">The noun for it.</param>
    public static string StuckCount(string count, string noun) => $"{count} {noun}";

    /// <summary>The summary line of a finding that could not be read.</summary>
    /// <param name="reason">Why, in the words of a failed read.</param>
    public static string StuckReadFailed(string reason) => $"could not be read. {reason}";

    /// <summary>The line above a finding's table when it shows the first rows of more.</summary>
    /// <param name="shown">How many rows are listed.</param>
    /// <param name="total">How many there are.</param>
    public static string StuckFirst(string shown, string total) => $"The first {shown} of {total}, as Wolverine returns them.";

    /// <summary>The line above a finding's table when the rows could not be read though the count was.</summary>
    public const string StuckRowsNotRead = "The rows could not be read.";

    /// <summary>The accessible name of a finding's table.</summary>
    /// <param name="finding">The finding's title.</param>
    public static string StuckTableLabel(string finding) => finding;

    /// <summary>The noun of a message.</summary>
    public const string MessageNoun = "message";

    /// <summary>The plural of <see cref="MessageNoun" />.</summary>
    public const string MessagesNoun = "messages";

    /// <summary>The header of the id column.</summary>
    public const string ColumnId = "Id";

    /// <summary>The header of the address column of an incoming row (where it was received) and an outgoing one (where it goes).</summary>
    public const string ColumnAddress = "Address";

    /// <summary>The header of the owner node column.</summary>
    public const string ColumnOwner = "Owner node";

    /// <summary>The header of the attempts column.</summary>
    public const string ColumnAttempts = "Attempts";

    /// <summary>The header of the time a row has been waiting since (sent for an inbox or outbox row).</summary>
    public const string ColumnSent = "Sent";

    /// <summary>The header of the time a scheduled message was due.</summary>
    public const string ColumnDueSince = "Due since";

    /// <summary>The word for a row no node owns.</summary>
    public const string OwnerNone = "none";

    /// <summary>The label of the owner node's number.</summary>
    /// <param name="owner">The node number.</param>
    public static string OwnerNumber(string owner) => $"node {owner}";

    // ---- Scheduled messages

    /// <summary>What the Scheduled messages page's About says: what the list is, where it comes from and what the studio does not do.</summary>
    public const string ScheduledAbout =
        "These are the messages Wolverine holds in one message store's inbox until their time: Wolverine's own query of its scheduled messages (IScheduledMessages.QueryAsync), 50 to a page, ordered by their due time, and its count is exact. "
        + "There is no filter by message type: Wolverine applies one in memory over every scheduled message of that type and every wrapper row, bodies included, before it pages the matches, so group the list by message type to count them instead. "
        + "Wolverine keeps no tenant filter inside one database, so a store its tenants share lists every tenant's scheduled messages, each with its tenant. The studio cancels and reschedules nothing. "
        + "Open a row for its envelope id and its saga and group ids; Wolverine's scheduled-message query returns no body, no headers and no sent time, and the studio makes none of Wolverine's reads that would, so they are not shown.";

    /// <summary>The accessible name of the filter row of the Scheduled messages page.</summary>
    public const string ScheduledFiltersLabel = "Scheduled message filters";

    /// <summary>The accessible name of the status line of the Scheduled messages page.</summary>
    public const string ScheduledStatusLabel = "Scheduled messages at a glance";

    /// <summary>The accessible name of the table of scheduled messages.</summary>
    public const string ScheduledTableLabel = "Scheduled messages";

    /// <summary>The accessible name of the table of scheduled messages per message type.</summary>
    public const string ScheduledGroupsTableLabel = "Scheduled messages per message type";

    /// <summary>The lower time bound's label: the due time.</summary>
    public const string FilterDueFrom = "Due from";

    /// <summary>The upper time bound's label.</summary>
    public const string FilterDueTo = "Due until";

    /// <summary>The noun of a scheduled message.</summary>
    public const string ScheduledNoun = "scheduled message";

    /// <summary>The plural of <see cref="ScheduledNoun" />.</summary>
    public const string ScheduledNouns = "scheduled messages";

    /// <summary>The label of the fact that counts the scheduled messages whose time has passed.</summary>
    public const string DueNowLabel = "due now";

    /// <summary>The label of the status line's count of message types.</summary>
    public const string MessageTypeNoun = "message type";

    /// <summary>The plural of <see cref="MessageTypeNoun" />.</summary>
    public const string MessageTypesNoun = "message types";

    /// <summary>The header of the due time.</summary>
    public const string ColumnDue = "Due";

    /// <summary>The header of the column that opens a scheduled message.</summary>
    public const string ColumnScheduledDetails = "Details";

    /// <summary>The label of a scheduled message's envelope id.</summary>
    public const string FactEnvelopeId = "Envelope id";

    /// <summary>The label of a scheduled message's group id.</summary>
    public const string FactGroupId = "Group id";

    /// <summary>The accessible name of the opened details of a scheduled message.</summary>
    /// <param name="type">The message type's short name.</param>
    public static string ScheduledDetailsOf(string type) => $"Details of the scheduled {type}";

    /// <summary>The text of the button that opens and closes a scheduled message's details: it never changes, the button's expanded state says which it is.</summary>
    public const string ScheduledDetailsButton = "Details";

    /// <summary>The accessible name of that button: the message it belongs to, so that the rows tell apart.</summary>
    /// <param name="type">The message type's short name.</param>
    /// <param name="due">The due time as the page shows it, or <see langword="null" /> when Wolverine returned none.</param>
    public static string ScheduledDetailsButtonName(string type, string? due) => due is null ? $"Details of {type}" : $"Details of {type}, due {due}";

    /// <summary>What an opened scheduled message says when Wolverine's query returned neither a saga id nor a group id for it.</summary>
    public const string NoSagaNoGroup = "Wolverine's query returns no saga id and no group id for this message.";

    /// <summary>The label of the button that copies a scheduled message's envelope id.</summary>
    public const string CopyEnvelopeId = "Copy envelope id";

    /// <summary>The header of the count of scheduled messages in a group.</summary>
    public const string ColumnScheduledCount = "Scheduled messages";

    /// <summary>The header of where Wolverine holds the message.</summary>
    public const string ColumnSource = "Source";

    /// <summary>The chip of a scheduled message whose time has passed.</summary>
    public const string ChipPastDue = "past due";

    /// <summary>The empty state's title when no scheduled message matches.</summary>
    public const string NoScheduledMatch = "No scheduled messages match";

    /// <summary>The empty state's sentence when a filter is set.</summary>
    public const string NoScheduledMatchFilter = "No scheduled message matches these filters.";

    /// <summary>The empty state's sentence when none is.</summary>
    public const string NoScheduledInStore = "This message store has no scheduled messages.";

    /// <summary>What the page says when the read of the scheduled messages failed, in place of its table.</summary>
    public const string ScheduledReadFailed = "Could not read the scheduled messages of this store.";

    /// <summary>The word for a scheduled message held in a message store.</summary>
    public const string SourceStore = "store";

    /// <summary>The word for a scheduled message held in a process's memory.</summary>
    public const string SourceInMemory = "in memory";

    /// <summary>The word for a scheduled message held as an outbox row.</summary>
    public const string SourceOutbox = "outbox";

    /// <summary>The word for a scheduled message handed to a broker to schedule.</summary>
    public const string SourceNative = "native";

    // ---- Time relative to now, both ways

    /// <summary>The duration of less than a minute.</summary>
    public const string LessThanAMinute = "less than a minute";

    /// <summary>A duration in minutes.</summary>
    /// <param name="count">The number of minutes.</param>
    public static string Minutes(string count) => count == "1" ? "1 minute" : $"{count} minutes";

    /// <summary>A duration in hours.</summary>
    /// <param name="count">The number of hours.</param>
    public static string Hours(string count) => count == "1" ? "1 hour" : $"{count} hours";

    /// <summary>A duration in days.</summary>
    /// <param name="count">The number of days.</param>
    public static string Days(string count) => count == "1" ? "1 day" : $"{count} days";

    /// <summary>A time that has not come.</summary>
    /// <param name="duration">How long until it.</param>
    public static string InTime(string duration) => $"in {duration}";

    /// <summary>A time that has passed.</summary>
    /// <param name="duration">How long since it.</param>
    public static string TimeAgo(string duration) => $"{duration} ago";

    // ---- Nodes and agents (WM-8)

    /// <summary>The label of the rail's entry for nodes and agents.</summary>
    public const string NodesLabel = "Nodes and agents";

    /// <summary>The title of the Nodes and agents page.</summary>
    public const string NodesTitle = "Nodes and agents";

    /// <summary>What the Nodes and agents page's About says: what it shows, where Wolverine keeps it and what the studio does not do.</summary>
    public const string NodesAbout =
        "These are the nodes Wolverine has registered in the application's main message store, which agents each one runs, the last time each one checked in, the restrictions that pin or pause an agent, and the most recent node records. "
        + "Wolverine keeps them in its node tables (wolverine_nodes, wolverine_node_assignments, wolverine_agent_restrictions and wolverine_node_records) and the studio reads them with two of its own reads (INodeAgentPersistence.LoadNodeAgentStateAsync and FetchRecentRecordsAsync): plain selects. "
        + "A health check is stale when it is older than the application's stale node timeout (DurabilitySettings.StaleNodeTimeout), after which Wolverine's leader may eject the node. The studio assigns, claims, locks and ejects nothing.";

    /// <summary>The accessible name of the status line of the Nodes and agents page.</summary>
    public const string NodesStatusLabel = "Nodes at a glance";

    /// <summary>The accessible name of the table of nodes.</summary>
    public const string NodesTableLabel = "Nodes";

    /// <summary>The noun of a node.</summary>
    public const string NodeNoun = "node";

    /// <summary>The plural of <see cref="NodeNoun" />.</summary>
    public const string NodesNoun = "nodes";

    /// <summary>The label of the status line's leader.</summary>
    public const string LeaderLabel = "leader";

    /// <summary>The leader's value when the nodes name none.</summary>
    public const string LeaderNone = "none";

    /// <summary>A node, by its assigned number.</summary>
    /// <param name="number">The assigned number.</param>
    public static string NodeNumber(string number) => $"node {number}";

    /// <summary>The noun of a stale health check.</summary>
    public const string StaleHealthCheckNoun = "stale health check";

    /// <summary>The plural of <see cref="StaleHealthCheckNoun" />.</summary>
    public const string StaleHealthChecksNoun = "stale health checks";

    /// <summary>The header of a node's assigned number.</summary>
    public const string ColumnNodeNumber = "Node";

    /// <summary>The header of a node's description, the machine name Wolverine stores.</summary>
    public const string ColumnNodeDescription = "Description";

    /// <summary>The header of when a node started.</summary>
    public const string ColumnStarted = "Started";

    /// <summary>The header of a node's last health check.</summary>
    public const string ColumnLastHealthCheck = "Last health check";

    /// <summary>The header of a node's application version.</summary>
    public const string ColumnVersion = "Version";

    /// <summary>The header of how many agents a node runs.</summary>
    public const string ColumnAgents = "Agents";

    /// <summary>The chip of the node that holds the leader agent.</summary>
    public const string ChipLeader = "leader";

    /// <summary>The chip of a node whose health check is older than the stale node timeout.</summary>
    public const string ChipStale = "stale";

    /// <summary>The button that opens and closes a node's agents: its text never changes, the button's expanded state says which it is.</summary>
    /// <param name="count">How many agents the node runs.</param>
    public static string AgentsButton(string count) => $"Agents ({count})";

    /// <summary>The accessible name of that button: its text, and the node it belongs to so that the rows tell apart.</summary>
    /// <param name="count">How many agents the node runs.</param>
    /// <param name="node">The node, as <see cref="NodeNumber" /> writes it.</param>
    public static string AgentsButtonName(string count, string node) => $"Agents ({count}) of {node}";

    /// <summary>The accessible name of a node's list of agents.</summary>
    /// <param name="node">The node, as <see cref="NodeNumber" /> writes it.</param>
    public static string AgentsOf(string node) => $"Agents of {node}";

    /// <summary>What a node with no agent says.</summary>
    public const string NodeRunsNoAgent = "This node runs no agent.";

    /// <summary>The heading of the agents that keep the message store durable: the scheme <c>wolverinedb</c>.</summary>
    public const string AgentGroupDurability = "Durability";

    /// <summary>The heading of the agents that run event subscriptions: the scheme <c>event-subscriptions</c>.</summary>
    public const string AgentGroupEventSubscriptions = "Event subscriptions";

    /// <summary>The heading of the leader agent: the scheme <c>wolverine</c>.</summary>
    public const string AgentGroupLeader = "Leader";

    /// <summary>The heading of the agents of any other scheme (listeners and the rest), which names the scheme.</summary>
    /// <param name="scheme">The URI scheme.</param>
    public static string AgentGroupOther(string scheme) => $"Other agents ({scheme})";

    /// <summary>The title of the folded panel of agent restrictions.</summary>
    public const string RestrictionsTitle = "Agent restrictions";

    /// <summary>The accessible name of the table of agent restrictions.</summary>
    public const string RestrictionsTableLabel = "Agent restrictions";

    /// <summary>The summary beside the title of the restrictions' panel.</summary>
    /// <param name="count">How many restrictions.</param>
    public static string RestrictionsSummary(string count) => count == "1" ? "1 restriction" : $"{count} restrictions";

    /// <summary>The header of a restriction's agent.</summary>
    public const string ColumnAgent = "Agent";

    /// <summary>The header of a restriction's kind.</summary>
    public const string ColumnRestriction = "Restriction";

    /// <summary>A restriction that pins an agent to one node.</summary>
    /// <param name="node">The node, as <see cref="NodeNumber" /> writes it.</param>
    public static string RestrictionPinned(string node) => $"pinned to {node}";

    /// <summary>A restriction that pauses an agent.</summary>
    public const string RestrictionPaused = "paused";

    /// <summary>What the panel of restrictions says when there are none.</summary>
    public const string NoRestrictions = "No agent is pinned or paused.";

    /// <summary>The title of the folded panel of node records.</summary>
    public const string NodeRecordsTitle = "Recent node records";

    /// <summary>The accessible name of the table of node records.</summary>
    public const string NodeRecordsTableLabel = "Recent node records";

    /// <summary>The summary beside the title of the node records' panel.</summary>
    /// <param name="count">How many records.</param>
    public static string NodeRecordsSummary(string count) => count == "1" ? "1 record" : $"{count} records";

    /// <summary>The header of a node record's time.</summary>
    public const string ColumnTime = "Time";

    /// <summary>The header of a node record's type.</summary>
    public const string ColumnRecordType = "Record";

    /// <summary>What the panel of node records says when there are none.</summary>
    public const string NoNodeRecords = "Wolverine has recorded no node events yet.";

    /// <summary>The words that follow the agent in a node record that assigned it to a node.</summary>
    /// <param name="node">The node, as the node table names it (its number).</param>
    public static string AssignedTo(string node) => $" assigned to {NodeNumber(node)}";

    /// <summary>The words that follow the agent in a node record that stopped it on a node.</summary>
    /// <param name="node">The node, as the node table names it.</param>
    public static string StoppedOn(string node) => $" stopped on {NodeNumber(node)}";

    /// <summary>The words that follow the agent in a node record that moved it from one node to another.</summary>
    /// <param name="from">The node it leaves, as the node table names it.</param>
    /// <param name="to">The node it moves to, as the node table names it.</param>
    public static string MovedBetween(string from, string to) => $" moved from {NodeNumber(from)} to {NodeNumber(to)}";

    /// <summary>The sentence of an application whose durability mode registers no node.</summary>
    /// <param name="mode">The durability mode's name.</param>
    public static string NodesKeepsNone(string mode) =>
        $"This application keeps no node records: its durability mode is {mode}, which registers no nodes and runs no agents, so Wolverine writes no node table row.";

    /// <summary>The sentence of a message store that keeps no node records at all (Wolverine's null node persistence).</summary>
    /// <param name="mode">The durability mode's name, or the word for one that could not be read.</param>
    public static string NodesStoreKeepsNone(string mode) =>
        $"This application keeps no node records: its main message store keeps no node tables (durability mode: {mode}).";

    /// <summary>The sentence of a message store whose node tables hold no node.</summary>
    /// <param name="mode">The durability mode's name, or the word for one that could not be read.</param>
    public static string NodesNone(string mode) =>
        $"Wolverine has registered no node in the main message store (durability mode: {mode}).";

    /// <summary>The word for a durability mode that could not be read.</summary>
    public const string ModeUnknown = "unknown";

    /// <summary>What the page says when Wolverine holds no main message store, which is where nodes are kept.</summary>
    public const string NodesNoMainStore = "This application has no main message store, which is where Wolverine keeps its node records.";

    /// <summary>What the page says when the visitor may not read the main store as a whole.</summary>
    public const string NodesWholeStoreNeeded = "Node records belong to the main message store as a whole. Reading them needs access to the whole store and no tenant filter.";

    /// <summary>What the page says when the nodes could not be read, in place of the table.</summary>
    public const string NodesReadFailed = "Could not read the nodes of the main message store.";

    /// <summary>What the folded records panel says when they could not be read.</summary>
    public const string NodeRecordsReadFailed = "Could not read the node records.";

    // ---- Message handlers (WM-8)

    /// <summary>The label of the rail's entry for message handlers.</summary>
    public const string HandlersLabel = "Message handlers";

    /// <summary>The title of the Message handlers page.</summary>
    public const string HandlersTitle = "Message handlers";

    /// <summary>What the Message handlers page's About says: what it shows, where it comes from and what the studio does not do.</summary>
    public const string HandlersAbout =
        "These are the message types Wolverine handles, the handler methods that handle each, the sticky endpoints a handler is bound to and, below, the endpoints Wolverine knows. "
        + "It is the application's Wolverine configuration, read from memory: no message store is read, nothing is routed, compiled or generated, and no handler runs. "
        + "When Wolverine found no handler, the page names the assemblies it searched, which is where to look for a handler it should have found.";

    /// <summary>The accessible name of the filter row of the Message handlers page.</summary>
    public const string HandlersFiltersLabel = "Message handler filters";

    /// <summary>The accessible name of the status line of the Message handlers page.</summary>
    public const string HandlersStatusLabel = "Message handlers at a glance";

    /// <summary>The accessible name of the table of handled message types.</summary>
    public const string HandlersTableLabel = "Handled message types";

    /// <summary>The label of the message type filter.</summary>
    public const string FilterMessageTypeContains = "Message type contains";

    /// <summary>The label of the handler type filter.</summary>
    public const string FilterHandlerTypeContains = "Handler type contains";

    /// <summary>The noun of a handler method.</summary>
    public const string HandlerMethodNoun = "handler method";

    /// <summary>The plural of <see cref="HandlerMethodNoun" />.</summary>
    public const string HandlerMethodsNoun = "handler methods";

    /// <summary>The noun of an endpoint.</summary>
    public const string EndpointNoun = "endpoint";

    /// <summary>The plural of <see cref="EndpointNoun" />.</summary>
    public const string EndpointsNoun = "endpoints";

    /// <summary>The header of a message type's handler methods.</summary>
    public const string ColumnHandlerMethods = "Handler methods";

    /// <summary>The header of the saga a message type is handled by.</summary>
    public const string ColumnSaga = "Saga";

    /// <summary>The header of the endpoints a handler is bound to.</summary>
    public const string ColumnStickyEndpoints = "Sticky endpoints";

    /// <summary>The empty state's title when Wolverine has no handler.</summary>
    public const string NoHandlersTitle = "Wolverine found no message handlers";

    /// <summary>The empty state's sentence when Wolverine has no handler.</summary>
    public const string NoHandlersDescription =
        "If this application should handle messages, include the assembly that holds them with IncludeAssembly or by setting the application assembly: a handler is found by its type name (it ends in Handler or Consumer) "
        + "or by its attribute, in the assemblies below.";

    /// <summary>The empty state's title when Wolverine has no handler and the host maps Wolverine.HTTP endpoints.</summary>
    public const string NoHandlersHttpTitle = "This application handles no messages";

    /// <summary>The empty state's sentence when Wolverine has no handler and the host maps Wolverine.HTTP endpoints.</summary>
    /// <param name="count">How many HTTP endpoints, as the page writes a count.</param>
    public static string NoHandlersHttpDescription(string count) =>
        $"Wolverine runs {count} HTTP {(count == "1" ? "endpoint" : "endpoints")} here and found no message handler. If the application should also handle messages, include the assembly that holds them with IncludeAssembly or by setting the application assembly: "
        + "a handler is found by its type name (it ends in Handler or Consumer) or by its attribute.";

    /// <summary>The line that introduces the assemblies Wolverine searched.</summary>
    public const string SearchedAssembliesLabel = "Assemblies searched";

    /// <summary>What the page says when it searched no assembly at all.</summary>
    public const string SearchedNoAssembly = "Wolverine searched no assembly.";

    /// <summary>The empty state's title when a filter matches no message type.</summary>
    public const string NoHandlerMatches = "No message type matches";

    /// <summary>The empty state's sentence when a filter matches no message type.</summary>
    public const string NoHandlerMatchesFilter = "No message type matches these filters.";

    /// <summary>The title of the folded panel of endpoints.</summary>
    public const string EndpointsTitle = "Endpoints";

    /// <summary>The summary beside the title of the endpoints' panel.</summary>
    /// <param name="count">How many endpoints.</param>
    public static string EndpointsSummary(string count) => count == "1" ? "1 endpoint" : $"{count} endpoints";

    /// <summary>The accessible name of the table of endpoints.</summary>
    public const string EndpointsTableLabel = "Endpoints";

    /// <summary>The label of the box that shows Wolverine's own endpoints, which the table folds away.</summary>
    /// <param name="count">How many of Wolverine's own endpoints there are.</param>
    public static string ShowSystemEndpoints(string count) => $"Show Wolverine's own endpoints ({count})";

    /// <summary>The header of an endpoint's address.</summary>
    public const string ColumnEndpointUri = "Address";

    /// <summary>The header of an endpoint's name.</summary>
    public const string ColumnEndpointName = "Name";

    /// <summary>The header of an endpoint's transport, the type that implements it.</summary>
    public const string ColumnTransport = "Transport";

    /// <summary>The header of an endpoint's role at its broker.</summary>
    public const string ColumnBrokerRole = "Kind";

    /// <summary>The header of whether an endpoint listens.</summary>
    public const string ColumnListener = "Listener";

    /// <summary>The header of an endpoint's mode.</summary>
    public const string ColumnMode = "Mode";

    /// <summary>The header of where an endpoint's dead letters go.</summary>
    public const string ColumnDeadLetterStorage = "Dead letters";

    /// <summary>The header of the external system an endpoint names.</summary>
    public const string ColumnExternalSystem = "System";

    /// <summary>What the endpoints panel says when Wolverine has no endpoint of the application's.</summary>
    public const string NoEndpoints = "Wolverine has no endpoint of its own or of the application's.";

    /// <summary>What the page says when the configuration could not be read.</summary>
    public const string HandlersReadFailed = "Could not read the handlers Wolverine holds.";

    // ---- Message handlers: this node's sending agents and listeners (3.1.2, issue #267)

    /// <summary>The chip after the message type of a batch handler: Wolverine hands it the messages in arrays (#290).</summary>
    public const string BatchChip = "batch";

    /// <summary>The tooltip and accessible name of <see cref="BatchChip" />.</summary>
    /// <param name="elementType">The short name of what is batched: the message type with one <c>[]</c> removed.</param>
    public static string BatchTitle(string elementType) => $"Wolverine hands this handler the messages of type {elementType} in batches.";

    /// <summary>The header of what this node's sending agent for an endpoint is doing.</summary>
    public const string ColumnSending = "Sending";

    /// <summary>The header of what this node's listener on an endpoint is doing.</summary>
    public const string ColumnListening = "Listening";

    /// <summary>The sentence under the endpoints' title that says whose view the Sending and Listening columns are.</summary>
    public const string AgentsNote =
        "Sending and Listening are the view of the node that serves this page, read from its memory. Another node of the application sees its own senders and listeners, and an endpoint this node has not started shows nothing. "
        + "A local queue is a listener and never a sender, so its Sending says so. "
        + "A local queue that is too busy is shown but not counted: a node that gives up a global-partition slot latches that slot's queue until it takes the slot back.";

    /// <summary>What the Sending cell of a local queue says: it is read as a listener, and has no sending agent of its own to describe.</summary>
    public const string SenderLocalQueue = "not a sender: a local queue";

    /// <summary>The title of <see cref="SenderLocalQueue" />: why the cell is not a state.</summary>
    public const string SenderLocalQueueTitle = "A local queue is read as a listener, so it has no sending agent. Its state is under Listening.";

    /// <summary>The word for a sending agent that sends.</summary>
    public const string SenderSending = "sending";

    /// <summary>The word for a sending agent that stopped sending: what it would send waits until it recovers.</summary>
    public const string SenderLatched = "latched";

    /// <summary>The title of a latched sending agent that is durable: what a latch means for what it would send.</summary>
    public const string SenderLatchedDurable = "Latched: what it would send waits in the outbox until it recovers.";

    /// <summary>The title of a latched sending agent that is not durable: what it would send is in this node's memory.</summary>
    public const string SenderLatchedInMemory = "Latched: what it would send waits in this node's memory.";

    /// <summary>The word for a listener that takes messages.</summary>
    public const string ListenerAccepting = "accepting";

    /// <summary>The word for a listener that stopped taking messages until its queue has drained.</summary>
    public const string ListenerTooBusy = "too busy";

    /// <summary>The word for a listener paused for a fixed time.</summary>
    public const string ListenerPaused = "paused";

    /// <summary>The word for a listener that is stopped.</summary>
    public const string ListenerStopped = "stopped";

    /// <summary>The word for a listener latched for good, on every node.</summary>
    public const string ListenerGloballyLatched = "globally latched";

    /// <summary>The word for a listener whose status is not known.</summary>
    public const string ListenerUnknown = "unknown";

    /// <summary>The word for a listener whose receiver faulted: it looks alive and handles nothing.</summary>
    public const string ListenerFaulted = "faulted";

    /// <summary>The queue a listener holds.</summary>
    /// <param name="count">How many messages, as the page writes a count.</param>
    public static string ListenerQueued(string count) => $"{count} queued";

    /// <summary>The title of a listener: when its queue last moved.</summary>
    /// <param name="ago">How long ago, as the page tells a time.</param>
    public static string ListenerLastActivity(string ago) => $"Its queue last moved {ago}";

    /// <summary>What the endpoints' summary says when senders are latched.</summary>
    /// <param name="count">How many, as the page writes a count.</param>
    public static string SendersLatched(string count) => count == "1" ? "1 sender latched" : $"{count} senders latched";

    /// <summary>What the endpoints' summary says when listeners need attention: too busy, latched on every node, or a faulted receiver. A paused or stopped listener is shown in its words and is not counted.</summary>
    /// <param name="count">How many, as the page writes a count.</param>
    public static string ListenersNeedingAttention(string count) => count == "1" ? "1 listener needs attention" : $"{count} listeners need attention";

    /// <summary>What separates the parts of the endpoints' summary.</summary>
    public const string AgentsSummarySeparator = " · ";
}
