# Wolverine

Data Studio's Wolverine module (`DataStudio.Wolverine`) shows the durable messaging of a [Wolverine](https://wolverinefx.net) 7 application: its message
stores' counts, dead letters, stuck and scheduled messages, and the handlers it knows. It is not the Kafka module's Wolverine adapter
(`DataStudio.Kafka.Wolverine`, D43), which lists a Wolverine application's Kafka clusters for the Kafka module. AGENTS.md states each rule; this
document holds its full text and wins where they differ. Hard rule 18 is the module's, and D57 its decision.

## D57

**D57 — The Wolverine module reads a message store only through Wolverine's own store API, on a resource of its own, and a read never sends, runs,
migrates or claims.**

*Why the API and not SQL.* The `wolverine_*` tables are Wolverine's to change, and several (`wolverine_dead_letter_history`, `wolverine_queues`) are newer
than the rest. Wolverine 7.0.0 has a public read for every page the module draws, so the module has no `Internal/Sql/` folder (hard rule 4 keeps its five),
references no driver, and works on any message store Wolverine has; only PostgreSQL is tested. It references the shell and `WolverineFx` and nothing else
(`WolverineFenceTests`): no `WolverineFx.Postgresql`, `WolverineFx.Marten` or transport package, no other module and no kit.

| Page | What it calls | Bound |
|---|---|---|
| Message stores | `IMessageStoreAdmin.FetchCountsAsync()` | one read per store per `RefreshInterval`, shared by every circuit (D10) |
| Dead letter queue | `IDeadLetters.QueryAsync`, `IDeadLetters.SummarizeAllAsync(string, DeadLetterSummaryOptions, CancellationToken)` (its service name only labels the result) | 50 a page; never a header, tenant or id filter. The three filter boxes' keys (3.1.2, #273) are the same summary three times, one a dimension with no filter in force, in one snapshot (`dead-letter-keys`) per store per `RefreshInterval` shared by every circuit, asked only of a visitor who may read the whole store; a circuit asks once per store, after its list is drawn and outside the page's lock, and again only on an explicit Refresh or a store change, never on a filter, page or back navigation |
| One dead letter | `IDeadLetters.DeadLetterEnvelopeByIdAsync` | one row |
| Stuck messages | `IDurabilityPassInboxSource.CountRecoverableIncomingAsync`, `LoadRecoverableIncomingAsync`, `CountDueScheduledAsync`, `LoadDueScheduledAsync`; `IStaleOutgoingSource.CountStaleOutgoingAsync`, `LoadStaleOutgoingAsync` | the count, and the first 50 of each |
| Scheduled messages | `IScheduledMessages.QueryAsync` | 50 a page |
| Message handlers, Message stores | `HandlerGraph.AllChains()` and each chain's plain members, `Transports.AllEndpoints()` and each endpoint's plain members; the host's `EndpointDataSource`, counting the endpoints whose metadata holds a Wolverine `IChain`; and, for this node's agents, `IWolverineRuntime.Endpoints.ActiveSendingAgents()` and `ActiveListeners()` with `ISendingAgent`'s `Destination`, `Latched` and `IsDurable`, `IListeningAgent`'s `Uri`, `LastQueueActivityAt` and `ReceiverHasFaulted`, and `IListenerCircuit`'s `Status` and `QueueCount` (never `LastMessageSentAt`); a sending agent that is also an `IListenerCircuit` is a local queue, told by a type test and never by a call, and is read as a listener from the circuit's two getters, its `Latched` never read | configuration and this node's memory only, no IO and no store; the shell's policy alone (the stores page keeps its own gate and reads no store for the latched-senders fact) |

A header filter is never sent, because Wolverine evaluates one in memory over every match. The same holds on the Scheduled messages page for a tenant (it only routes a query to a tenant's database), a saga id (applied in memory), a group id and message ids: none is sent. Nor is a message type filter: at 7.0.0 Wolverine applies it in memory too (a scheduled send held for an endpoint without native scheduling carries its real type only in its stored body, GH-6191), reading the rows of that stored type and every wrapper row, bodies included, before it pages the matches, which `QueryTimeout` bounds in time but not in memory. The page's counts per message type (`SummarizeAsync`) stand in for it. What the page shows of a scheduled message is the members of `ScheduledMessageSummary` the allow-list names: the table has the due time, message type, destination, attempts, tenant and source (`ScheduledTime`, `MessageType`, `Destination`, `Attempts`, `TenantId`, `Source`) and the opened row has the envelope id and the saga id and group id when set (`Id`, `SagaId`, `GroupId`). `SentAt` and `IsCancellable` are never read: a store's own query (`MessageDatabase.QueryAsync` at 7.0.0 and 7.2.0) selects no sent time and leaves `IsCancellable` at its default (only the bus's `QueryScheduledAsync` fills either), so neither is a fact of the message. The body and the headers are not shown, because that query returns neither and the reads that would (`IMessageInbox`, `IMessageStoreAdmin.AllIncomingAsync()`) are banned; the page's About says so. The Stuck messages page's scheduled finding is cut off at now less `DurabilitySettings.ScheduledJobPollingTime`, because a message that fell due within Wolverine's own poll has not been reached by its poller yet. The Stuck messages page asks each of its three questions on the store when the store implements the interface (a type test, never a call), counts first, and reads the first 50 rows of a finding that has any, in the same pass: the page lists a finding that has rows and says "none" in its status line for one that has not. `Load*` reads bodies too, so the page reads an envelope's facts and never its `Data`. A store that answers neither `IDurabilityPassInboxSource` nor
`IStaleOutgoingSource` says so on the Stuck messages page instead of showing zero. Every read runs under `WolverineModuleOptions.QueryTimeout` (30 seconds,
one second to ten minutes): a token cancelled at the timeout, and `WaitAsync` around a member that takes none. A timeout, an unreachable store and missing
tables are values on the page, and the studio never creates what is missing.

*A group's first and last failure* (#289). A dead letter recorded before Wolverine kept failure times has its sent time stood in for the failure time, and the list and the dead letter's own page mark that one by one ("(sent)", #274). The grouped views cannot: `DeadLetterGroupSummary.FirstFailedAt` and `LastFailedAt` are `min(coalesce(first_failed_at, failed_at, sent_at))` and `max(coalesce(failed_at, sent_at))` in Wolverine's SQL and carry no flag, and telling which bound fell back would need a read per group that the allow-list does not have. So the two headers carry one note, a button a keyboard reaches, that says such a dead letter counts with its sent time, and the values stay unmarked.

*The outbox has no list* (#293). No allowed member lists the outbox by destination or owner or reads a row's stored time: `IMessageOutbox` and `IMessageStoreAdmin.AllOutgoingAsync()` are banned, and `LoadOutgoingForScheduledChangesAsync` reads every row with its body. So the Message stores page's Outgoing count is a number and not a link (a link to Stuck messages, which lists only the rows no node owns, would read as the whole outbox), and it carries a note a keyboard reaches that says what the count is, that no list of the waiting messages by destination or node is shown, and, for a visitor who may read the store's counts (who may read its Stuck messages), where the unowned ones are. About says the same in one sentence. A latched durable sender's Sending tooltip already says its messages wait in the outbox, and no count is added to it.

*The look-alikes.* These members of Wolverine read and do something more, so the module calls none of them:

| Member | What else it does | Instead |
|---|---|---|
| `MessageStoreCollection.FindAllAsync()`, `FindDatabaseAsync`, `FindForTenantAsync` | refreshes a dynamic tenancy (`ITenantedSource.RefreshAsync()`), and that refresh migrates a newly found tenant database unless `AutoCreate` is `None` | the stores Wolverine already knows (below) |
| `MessageStoreCollection.FetchDeadLetterEnvelopesAsync` | deserializes every body with the host's serializer | `IDeadLetters.QueryAsync` on one store |
| `IMessageStoreAdmin.AllIncomingAsync()`, `AllOutgoingAsync()` | loads the whole table, bodies included | the bounded recoverable and stale reads |
| `ServiceCapabilities.ReadFrom` | also reads every event store, document store and `DbContext` | the chains' and endpoints' own plain members |
| `new MessageDescriptor(Type, IWolverineRuntime)` | builds the message's routing | the chain's plain members |
| `new MessageHandlerDescriptor(…)`, `new EndpointDescriptor(…)` | their base, JasperFx's `OptionsDescription(object)`, calls every public getter of the chain or endpoint it describes, by reflection | the plain members, read one by one, each a getter read in the 7.0.0 source |
| `IWolverineRuntime.RoutingFor`, `ExplainRoutingFor`, `FindInvoker`; `HandlerGraph.HandlerFor` | build routes, invokers and handlers, which compiles and generates code | the chain's own members |
| every member of `INodeAgentPersistence` and `IAgentRuntime` | persist, delete, assign, claim, lock, mark a health check, log a record, take the leadership lock; and a node of the application is no part of what the module shows | nothing |

*Message handlers.* The handlers page reads plain members: a chain's message type (a batch handler's is an array, `Item[]`: shown as the element's short name and the brackets, with a "batch" chip that says so, #290; nothing more is read to tell it), its handler calls' handler type and method name (a saga chain's calls are cleared by code generation, so its starting and existing calls are read too), its sticky endpoints' URIs and its saga type; an endpoint's URI, name, role, mode, listener flag, dead-letter storage mode, broker role and external system name, and its own runtime type name. It also counts the endpoints of the host's `EndpointDataSource` (resolved with `GetService`, none means 0) whose metadata holds a Wolverine `IChain`, which is what Wolverine.HTTP adds to every endpoint it maps: the chain itself is never read. `EndpointName` computes (`_name ?? Uri.ToString()`), and `BrokerRole` and `DeadLetterStorage` are virtual, which a transport overrides with a constant. `WolverineOptions.HandlerGraph` is internal, so the page resolves the `HandlerGraph` singleton of the container, and names `HandlerGraph.ExtensionAssemblies` and `ApplicationAssembly` when Wolverine found no handler. It asks the shell's policy alone, and draws for a host that has started Wolverine whatever stores the visitor may see. *This node's agents* (3.1.2, issue #267): the same page matches each endpoint, by its raw address, to this node's sending agent and listener, which Wolverine holds in memory (`IWolverineRuntime.Endpoints.ActiveSendingAgents()` and `ActiveListeners()`, each an enumeration of a concurrent map, read in 7.0.0 and 7.2.0), keeps only the cleaned address in its model, and gives an agent whose address matches no endpoint a row of its own. Three members of a sending agent (`Destination`, `Latched`, `IsDurable`), three of a listener (`Uri`, `LastQueueActivityAt`, `ReceiverHasFaulted`) and the two of `IListenerCircuit` that every listener has (`Status`, `QueueCount`) are read: eight getters and the two enumerations. `LastMessageSentAt` is never read (Wolverine starts it at the agent's build time, and a local queue answers now, so it is never what it says), and every other member of `ISendingAgent`, `IListenerCircuit`, `IListeningAgent` and `IEndpointCollection` is banned, so that no read pauses, starts, restarts, stops, drains, latches, enqueues, stores or forwards anything. **A local queue is a listener, not a sender**: in 7.0.0 and 7.2.0 a `DurableLocalQueue` or `BufferedLocalQueue` is among `ActiveSendingAgents()`, implements `IListenerCircuit` and no `ListeningAgent` owns it, and its `Latched` describes its receiving side (a pause, `LatchReceiver`, a faulted receiver), where what is sent to it goes to the inbox. The module tells it by a type test (`is IListenerCircuit`, never a call), reads its `Status` and `QueueCount`, shows it under Listening, and never reads its `Latched`, so it is never a latched sender on either page. Its row says what it is (#287): the Listener column reads yes whenever Wolverine says the endpoint listens or this node reports a listener for it (so it never disagrees with Listening), and the Sending cell of a local queue reads "not a sender: a local queue", not an empty cell that reads as an endpoint this node has not started. A latched sender's words follow `IsDurable`: a durable one's messages wait in the outbox, another's in this node's memory; the Message stores page counts only the durable ones, in a linked fact of its status line. What needs attention is a latched sender, a listener `ActiveListeners()` returns that is too busy or latched on every node, and a faulted receiver; a paused listener resumes by itself and a stopped one is often deliberate, so both are shown, muted, and neither is attention. **A local queue that is too busy is shown in the warning tone and not counted**: in 7.0.0 and 7.2.0 a node that gives up a global-partition slot latches that slot's companion durable local queue, Wolverine reports the latch as `TooBusy`, and it stays so until the node takes the slot back (a local queue that is latched on every node is attention). The Endpoints panel is drawn only after the page reads, so a link ending in `#ms-wm-endpoints` is brought into view by the page itself, once the panel is drawn, with the shell's `martenStudio.health.revealFinding` (opens the `details`, scrolls, marks it). It is the serving node's own view: another node of the application has its own agents, which this page cannot see. The Message stores page reads no store for its fact, and keeps its own gate.

*The stores.* The module lists what Wolverine already holds, and refreshes nothing: `Stores.Main` when it is neither a composite
(`MessageStoreRole.Composite`) nor Wolverine's empty `NullMessageStore`; for each `Stores.MultiTenanted` store, its `Main` and its
`Source.AllActive()`; the `Inner` of each `AncillaryMessageStore` the host's container holds; and each `IMessageStore` the container holds, because
a store registered directly is in none of the others when Wolverine demotes it (two stores that both claim to be the main one: Wolverine keeps one
and demotes the other to `Ancillary`, GH-3226). The container's registrations are Wolverine's singletons, built by the time the host has started.
They are told apart by their `Uri` (`wolverinedb://{engine}/{server}/{database}/{schema}`), and one `Uri` is one store. A tenant database appears once
Wolverine itself has found it. A store's `Describe()` is never shown, because its properties carry the user name. Before the host has started
(`IHostApplicationLifetime.ApplicationStarted`), the module resolves nothing of Wolverine, lists no store and says that Wolverine has not started; a
host with no Wolverine is told by its registrations (`IServiceProviderIsService`), never by building Wolverine's runtime.

*The allow-list.* `WolverineCallAllowListTests` reads the IL of `DataStudio.Wolverine.dll`, lambdas, closures and state machines included (a token it
cannot resolve is a failure, not a skip), and reports what can reach Wolverine:
- every call, virtual call, constructor call and method group whose target is declared in an assembly whose name starts with `Wolverine` or
  `JasperFx`, and every generic call one of whose type arguments is such a type (`GetService<IWolverineRuntime>()`, LINQ over `IMessageStore`);
- every load or store of a field declared on such a type, and every `typeof` of one (`ldtoken`: the non-generic `GetService(typeof(…))`);
- every call of a member of `IDisposable`, `IAsyncDisposable`, `IHostedService` or `IHostedLifecycleService` whose receiver, or whose argument passed
  to a parameter of one of those types (`await using (store.ConfigureAwait(false))`), may be a Wolverine or JasperFx object: a value of their type
  or of one that implements theirs, of an unsealed type or interface one of their public types derives from, or of a type the scan cannot know
  (`object`, the four interfaces themselves, a type parameter, a value it cannot trace back). An enumerator (`IEnumerator<T>`,
  `IAsyncEnumerator<T>`) and a value of a sealed .NET type are not: a page's `@foreach` and the module's own `using` need no entry.

Each entry is keyed by the full signature of what it allows, so one overload never allows another, and names the studio type that makes the call and
its gate (`read`, or the capability of a write). It is checked both ways: a call that is not on the list fails, and an entry that no call uses fails,
because a stale entry would let the next call through unseen. A ban list holds what may never be allowed — every member of `IMessageBus`,
`IMessageContext`, `IMessageInbox`, `IMessageOutbox` and `IMessageSerializer`, `ITenantedSource.RefreshAsync`, the look-alikes above, every member of
`IMessageStoreAdmin` but `FetchCountsAsync`, an `Envelope`'s message, serializer and constructors, a dead-letter query's header, tenant and id filters,
disposing or stopping a Wolverine object, `IStaleOutgoingSource.RestartStaleOutgoingAsync`, `IMessageStoreWithDurabilityPass`'s lock and steps, every member of `ISendingAgent`, `IListenerCircuit`, `IListeningAgent` and `IEndpointCollection` (`LastMessageSentAt` among them) but the eight getters and two enumerations above (`PauseAsync`, `StartAsync`, `RestartAsync`, `StopAndDrainAsync`, `MarkAsTooBusyAndStopReceivingAsync`, `LatchPermanently`, `EnqueueDirectlyAsync`, `EnqueueOutgoingAsync`, `StoreAndForwardAsync`, `TryStoreOutgoingAsync` among them), `IScheduledMessages`' cancel and reschedule members, a scheduled-message query's tenant, saga id, group id and message ids — and a member is banned on every type that implements or derives from the banned one
(`MultiTenantedMessageStore` is public and implements four of them). `WolverineReadsWriteNothingLiveTests`, on a real PostgreSQL, is what sees a read
the list misses: after every page's reads, no row of the message schema changed and no object was created, and a tenant database added after the host
started was neither listed nor migrated.

*How a read runs.* Every read of a store goes through one runner (`WolverineReads`), which applies `QueryTimeout` and turns a timeout, an unreachable
store, missing tables (a `DbException` whose `SqlState` is `42P01`, read without a driver) and any other failure into a value the page shows, never an
exception; the caller's own cancellation propagates. A store's counts and the dead letter queue's three keys (`dead-letter-keys`: one summary a dimension, no filter, read in turn as one read) are kept per `RefreshInterval` in the module's own snapshot cache, one read in
flight per store whatever the number of circuits, and the store policy is asked before a cached value is served, every time. The log-value rules of
hard rule 5 and the once-per-window helper are the database core's own files (`StudioLogValue`, `StudioLogThrottle`), compiled into the module as
linked sources, because the module may not reference the core.

*The host's own audit sink, replay gate, confirmation and write hook* (3.1.2, #254; 3.3.2, #313 to #316). A host that switches the writes on can register four services in its own container, as a host does the engine's `IPostgresPoolIdentitySource`
(`services.AddSingleton<IWolverineAuditSink, MySink>()`; `AddWolverine` and `WolverineModuleOptions` do not change): `IWolverineAuditSink` and `IWolverineReplayGate`, of which the module reads every registered one, and `IWolverineReplayConfirmation` and
`IWolverineWriteHook`, of which it takes one: `WolverineStartupGuard` refuses a second registration (`WolverineHostSeams` counts them in the service collection, so none is constructed at start). Every public type of them is extend-only (D31's rule, hard rule 7):
the records a host is handed (`WolverineAuditRecord`, `WolverineReplayQuestion`, `WolverineReplayConfirmationQuestion`, `WolverineWriteContext`, `WolverineWriteReceipt`) are sealed and non-positional, with `init` properties and no `required` member, the enums have
explicit values, and each interface has one method, so a property or a member added later breaks no host.
**The sink** is called once per moment that writes event 9700, 9701 or 9704 (`WolverineActionLog.RecordWrittenAsync` and `RecordDeadLetterOpenedAsync`: a replay or a discard that ran, failed, was not run, may have run, or that a gate refused, and every
opening), with the visitor's principal (`User`), the `Resource` (the store, the tenant the action named and the capability, none for an opening), the scope (`Target`: one or selected; the value 2 was a filtered set and is never reused), the ids (the rows the visitor named), their distinct message types,
the count affected, the text the visitor confirmed (`Confirmation`), the outcome and a `Reason`: a sentence for a person, never a contract: for `Refused` the gates' reasons naming each message type (what they refused, or asked to have confirmed when nobody had), for `NotRun`, `Failed` and `Unknown` what the ring says (the visitor left, archived rows,
nothing named, none of the named exists, the write hook skipped it or failed, the kind of failure), and none for `Succeeded` and an opening. Never a body, a header or a dead letter's exception message. It is not called for a refusal by a capability or a policy (9702, 9703). **Every sink is
called at the same time**, each in its own `try`, all under one `QueryTimeout` (`WolverineAuditSinks`), so an action waits at most one timeout and not one per sink; each gets its own copy of the record and of `Ids`; and the caller's token is never passed on (a write that ran
always reaches its audit record). The opening (9704) is awaited the same way, never fire-and-forget, because the sinks come from the circuit's scope. A sink that throws or runs out of time never undoes or hides the write or the opening: the page's one sentence says
the action ran and the application's audit record could not be written (the detail page says so once, on an opening), and **event 9705** (Error) names the sink's type, the action, the store and the tenant, with the exception.
**The message types and endpoints** (`WolverineReplaySubject`) of one dead letter are those of the row the service already loaded. For selected rows **each is read by its id first** (`IDeadLetters.DeadLetterEnvelopeByIdAsync`, the one-dead-letter read, at most a page of them one after the
other inside one runner under `QueryTimeout`; a read is never selected by message ids, so no query by ids is made), once, and only when something needs it: a gate for a replay, a sink or the hook for either write. A failed read stops the write only when a gate had to be asked; for the audit
record it leaves `MessageTypes` empty, because a missing detail is no reason to keep an operator from a write that was allowed.
**The gate** is asked before a replay runs, after the capability, the store from the catalog and both policies, and before Wolverine is called, once per distinct message type **and endpoint** the replay would touch (#315): whether a replay makes sense can depend on the listener a type came
from. A selected row that no longer exists adds no question, and a selection none of whose rows
exists is refused as not found before any gate is asked. Each question is a `WolverineReplayQuestion`: the message type, `ReceivedAt` (the address exactly as stored, since the host compares it with its own listeners; it may carry a secret, so no page, sentence or log event has it, and a
sentence that must tell two endpoints of one type apart names the cleaned address), the `Resource` (the store, the tenant the replay names and `ReplayDeadLetters`) and the `User`, the principal the policies judged, so a per-user policy needs no scoped gate.
Every registered gate must allow every question: one refusal refuses the whole replay, nothing is marked, the outcome is `Refused` (written to the ring, to 9700 and to the sinks, with the reasons), and the page's sentence names the refused types and their reasons. **One call has one time budget**, `QueryTimeout`, shared by every gate
and every question of that call (`WolverineReplayGates`): when it is spent, the question being asked and every one not yet asked are refused with the same reason, unasked. A gate that throws, returns nothing or runs out of time refuses, as a policy that throws does, and
**event 9706** (Error) names the gate's type, the message type and the store, with the exception. A gate never widens anything (with `ReplayDeadLetters` off, or `ReadOnly`, none is asked) and a discard is never asked of one.
The page asks the gates up front, once per page read and only when the page has rows and the visitor may replay, for its rows' message types and endpoints, and draws Replay disabled, with the reason as its title, for a refused row (a gate that throws reads as refused, and writes no 9706
there); the service's question before the replay is the real one. The host's text (a gate's reason, a sink's or gate's type name) is bounded: a reason to 300 characters on one line, the type names through `StudioLogValue`.
**The confirmation** (#314). A gate may answer `WolverineReplayVerdict.Confirm(reason)`: allowed, one dead letter at a time, once the visitor confirmed what the host shows. A refusal wins over a confirmation and a confirmation over an allowance; with no
`IWolverineReplayConfirmation` registered it is a refusal, because nobody could give it. The verdict stays cheap, since the pages ask for it on every read; the lines may be expensive, so `WolverineDeadLetterWrites.OfferConfirmationAsync` asks for them only when
the visitor presses Replay on that dead letter's page, after every check a replay passes (the capability, the store, both policies, the archive and the gates), under one `QueryTimeout`. No line, an exception or a timeout is no confirmation, and the last two are
**event 9707** (Error). The host's lines are text: one line each, at most 50 of 1,000 characters, with the count of what was left out as the last. **The service is the check, not the checkbox**: `WriteAsync` asks the gates again, and runs a replay one of them wants confirmed only
for one dead letter whose request carries the lines this circuit was shown for that store, id and endpoint (`WolverineReplayConfirmed`); otherwise nothing is marked and the outcome is `Refused`. What was confirmed is in the record's `Confirmation` and in the hook's context.
**The write hook** (#313) is called around the operation, once per replay or discard that everything before it allowed, so that a host can commit its audit record with the write. It runs **inside** the runner's callback (`WolverineWriteHooks`): the statement and the hook share one
`QueryTimeout`, and a statement that failed is reported as the exception it was even when the hook swallowed it. `next` runs the statement in the hook's own execution context, so that a `TransactionScope` it opened is the ambient one of the connection Wolverine opens (Npgsql enlists it;
`WriteHookLiveTests` proves the shared commit and the rollback on PostgreSQL), at most once, and never after the hook ended or the budget ran out. The outcome: no call of `next` is `NotRun`, a hook that throws before it is `Failed`, and one that throws, runs out of time or returns without
awaiting `next` after it had started is `Unknown`, because only the host's transaction knows whether the change was kept (the dead letter's own page then reads it again, an opening audited as one, and the list reloads). A hook that rolled back and returned is `Succeeded`: nothing tells the studio. A hook that threw or ran out of time is **event 9708** (Error). The sinks are called afterwards as without a hook, and a failure of the hook reaches them as the outcome.
The studio opens no transaction itself: an option that called the sinks inside one was rejected, because a sink's promise is that it cannot undo the write, and because sinks run at the same time and two open connections abort the scope.

*Writes.* Two capabilities, both `false` by default (D4): `ReplayDeadLetters` calls `IDeadLetters.ReplayMatchingAsync` and `DiscardDeadLetters`
`IDeadLetters.DiscardMatchingAsync`, always on one store's own `IDeadLetters`, never on a composite. The studio sends nothing and runs no handler: replay
marks rows replayable, and Wolverine's own durability agent moves them back to the inbox, so a host whose durability mode runs no agent sees them stay
marked. A write takes one dead letter or the rows selected on a page, always by their ids, and refuses an empty list, because a query with no ids
matches every dead letter. **An id names one row only by default**: with `MessageIdentity.IdAndDestination` the key is the id and `received_at`, and `DeadLetterEnvelopeByIdAsync` still reads by the id alone. There
(`IWolverineDurabilityParts.OneIdAtSeveralEndpoints`) a write on one dead letter, or on selected rows of one endpoint, also names that endpoint (`ReceivedAt`), and the page's request says which one it showed: a write, or a question for a confirmation, that reads another one is not run, so that nothing is changed that the visitor did not see or
the gates were not asked about. A gated replay of rows of several endpoints is not run, because one query cannot pair each id with its own endpoint; an ungated replay and a discard of such rows take every dead letter with those ids. A gated selection sends only the ids that were read, whatever the identity. A whole set is for the application's own code: [the module's page](../wolverine.md#replay-and-discard) shows the call. Each goes `WolverineCapabilityGuard.Require` → the store policy → the write
policy → the operation → the audit entry, written on a refusal and a failure as well (hard rule 5). **A write that ran always reaches its audit entry**: from the
moment the operation starts, the caller's token is not passed on (a page left, a closed tab and Back cancel it, and Npgsql's cancel request can lose the race, so the statement may have committed); its only
cancellation is the runner's own `QueryTimeout`. A timeout, an unreachable store, or any failure *during the operation* that is not a server's answer (a `DbException` with a SQLSTATE) is the outcome `Unknown` ("may have run": the sentence and the audit entry say so, and the list reloads), because nothing says the statement did not commit;
a server's refusal during the operation, and any failure before it, keeps its outcome. A caller whose token is cancelled after the authorization passed and before the operation starts leaves one audit entry, "not run: abandoned". Wolverine skips an archived dead letter by id as well, so a replay keys on the row: the dead letter's own page draws Replay disabled on an archived one (the service reads it back from the row it loaded), "Replay selected" counts and sends only the unarchived selected rows (the page's own rows say which are archived, sent with the request: the claim only narrows a replay) and says how many it skips, and a replay whose every row is archived is refused and audited as not run. A discard honours ids whatever their archived state. The confirmation is the shell's `ConfirmDialog`: a replay's button is its primary and its dialog a plain `dialog`
(`ConfirmPrimary`), and a discard's the only danger button.

The module registers no `TimeProvider` (registering Data Studio must not change the host): the services that need a clock take the host's when it registered one and the system's otherwise.

*Authorization* (D5's layers, on a resource of the module's own, never handed to another module's handler: D30):

```csharp
public sealed record WolverineStoreResource(string Store, string? TenantId, string? Capability);
```

`Store` is the store's `Uri` as Wolverine writes it. The shell's `AuthorizationPolicy` decides who gets in, and the Message handlers page, which shows
configuration, asks nothing more. `StoreAuthorizationPolicy` is asked on every data call. **Wolverine keeps no tenant filter inside one database**: a
query's `TenantId` only sends it to the tenant's own database when the store is a composite, and a single store's dead-letter, scheduled and count reads
filter on nothing of the tenant (read in 7.0.0's `MessageDatabase`). So every read of a store — its counts, its lists, its stuck messages — is a
whole-store read, asked `(Store, null, null)`, unless the store is exclusively one tenant's database, where `(Store, tenant, null)` opens it. A database is
exclusively one tenant's only when every store Wolverine has on its `Uri` is a tenant store (`MessageStoreRole.Tenant`) and their tenant ids, merged, are
exactly `[tenant]`: Wolverine's own tenancy builds one store per tenant even when tenants share a database, and lets a tenant point at the main database
(GH-5840), whose untenanted messages a tenant must never read. A message with no tenant in a database exclusively one tenant's is that tenant's too. Wolverine's default tenant is no tenant: an empty
or blank tenant id and `*DEFAULT*` (JasperFx's `IsDefaultTenant()`) are read as none wherever the module reads a tenant from Wolverine — a message's, a
store's tenant ids — before any policy question, column or audit entry, a tenant chosen or typed in the header's selector included. The header lists the tenants Wolverine holds for the store that the store policy lets the visitor address:
the policy is asked about each (at most 200), for one visitor fetched once, when the studio is loaded in the browser and when the store in scope, or the
tenant ids Wolverine holds for it, change; never on a navigation inside the studio or a page's refresh, timed or not. The list only names tenants: every
choice and every read asks the policy again. "Other…" takes any other. The header's tenant narrows the stores to that tenant's databases; it never filters the rows of a shared one, and a list of a
shared store says, in one line, that it shows every tenant's messages with each one's tenant. One opened message is asked with its own tenant (its
envelope's), and a refusal reads as "not found". `WriteAuthorizationPolicy` is asked with the capability's name and falls back to the store policy:
`WolverineAuthorization.MayWriteOneAsync` holds what is asked for one dead letter and `MayWriteRowsAsync` for selected rows. The service asks before it writes, which is the real check, and the two pages ask the same
members when they load, once for each capability that is on and only when there is a dead letter or a row to act on, to draw Replay and Discard disabled for a visitor the policy refuses. The note names the account and no store, tenant
or option, asking up front leaves no audit entry, and the replay gates are asked only for a visitor who may replay. The list keeps its checkboxes for a refused visitor, so the bar can say that it is their account and not the
application. The shell's `ReadOnly` and the module's own `ReadOnly` turn both capabilities off. A policy that throws has allowed nothing (D5), and a capability switched on
that no policy answers refuses the host at start (`WolverineStartupGuard`), as does a host with no Wolverine. A message body is opened under the store
policy, as a document is, with no capability of its own, and the opening is audited.

*Addresses carry secrets.* Wolverine 7.0.0's HTTP transport makes an endpoint's URI the outbound URL itself, writes that URL into its errors, and a host
may give any endpoint a URI with user info or a webhook whose token is a path segment (Slack, Discord, Telegram). So every address the module draws —
endpoint and sticky-endpoint URIs, an endpoint's name when it is its URI, a dead letter's received-at, source and destination, a reply URI,
the stuck and scheduled messages' addresses — and every text that may hold one — a dead letter's exception message and failure
title, a header's value — is shown cleaned (`WolverineDisplay`): without user info and fragment, and the value of every query parameter and of every
`;`-parameter of the path masked. An `http` or `https` address (a scheme that ends with either, so a URL glued to a word in text counts), or one with no scheme, also has every path segment of 16 characters or more, or holding `:`, `=` or
`%`, masked whole, which is where webhook tokens live, while a short meaningful path (`/api/orders`) stays readable; an address of any other scheme keeps
its path, because a queue's, a topic's or a projection's name is not a secret and a page that masked it would be useless. What the cleaning promises: no secret at a
glance, in a screenshot or in a link someone shares. It is not secrecy from a visitor the store policy already admits, who could probe the exception-message
filter (Wolverine matches it against the stored text) one guess at a time; such a visitor reads that store anyway. Its limits: a secret path segment short
enough to look like a word (under 16 characters, with none of `:`, `=` or `%`) and a secret carried in a host name are shown as they are. A cleaned address is not linked. The store's own `Uri` (`wolverinedb://engine/server/database/schema`) carries none of
these and is shown as it is.

*What is shown of a message.* The bytes decide how a body is drawn, not the content type (#317): one that parses as JSON by the shell's `JsonView`, one that is strict UTF-8 with no control character but tab, CR and LF as encoded text in a block that
scrolls, with a copy button (the second condition matters: a short binary body can be UTF-8 by accident), and anything else, or more than 1 MiB, as its size and content type. A malformed JSON body is a common reason for a dead letter, so a text body whose
content type says JSON names where the parser stopped. A body is never deserialized into the message's CLR type, and `JsonView`'s download stays off. The headers the Kafka module masks
(`authorization`, `proxy-authorization`, `cookie`, `set-cookie`, `x-api-key`, compared ignoring case) are masked here too. A value a visitor typed reaches
the log only through `StudioLogValue`.

*Addresses and events.* The pages are compiled at `/wolverine` and served at `{mount}/wolverine/…`; the store and tenant travel in the query string as
`mstore` and `mtenant`, which no other module reads. A host links to a page with `WolverinePage` and `GetStudioPath` (#318), which
give the path below the mount as the Postgres module's do ([architecture.md](architecture.md#d31)), so that no host writes a route out; `WolverinePageTests` holds each to a served address. Audit and log events are 9700 to 9749:

| Id | Name | Level | What |
|---|---|---|---|
| 9700 | `DeadLettersReplayed` | Information | audit: a replay ran, or failed, with the count affected |
| 9701 | `DeadLettersDiscarded` | Information | audit: a discard ran, or failed |
| 9702 | `WolverineCapabilityDenied` | Warning | audit: a write asked for a capability that is off |
| 9703 | `WolverineStoreDenied` | Warning | audit: a store, tenant or write policy refused a write or the opening of a message |
| 9704 | `DeadLetterOpened` | Information | audit: one dead letter, its headers and body, was shown |
| 9705 | `WolverineAuditSinkFailed` | Error | the host's audit sink threw or ran out of time; the action it was told about stands |
| 9706 | `WolverineReplayGateFailed` | Error | the host's replay gate threw or ran out of time while a replay was decided; the replay is refused |
| 9707 | `WolverineReplayConfirmationFailed` | Error | the host's replay confirmation threw or ran out of time; the dead letter is not replayed |
| 9708 | `WolverineWriteHookFailed` | Error | the host's write hook threw or ran out of time around a replay or a discard; `StatementRan` says whether Wolverine's statement had run |
| 9720 | `WolverinePolicyFailed` | Warning | a policy threw; once per ten minutes per policy and kind of failure, Debug in between |
| 9721 | `WolverineStoreReadFailed` | Warning | a read timed out or failed; once per ten minutes per store and kind, Debug in between |
| 9722 | `WolverinePageFailed` | Warning | a page could not draw what it read (the listing or a body threw); once per ten minutes per page and kind, Debug in between |

9723 to 9749 are held for the module.
