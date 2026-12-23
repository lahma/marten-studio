# The Wolverine module

The Wolverine module (the `DataStudio.Wolverine` package) is Data Studio for an ASP.NET Core application whose [Wolverine](https://wolverinefx.net) 7
keeps its durable messaging in a database. It runs inside the application, against the message stores *that application's* Wolverine already holds, and
shows what is in them: the counts of each store, the dead letters with their exceptions, headers and bodies, the messages no node is moving, the
scheduled messages and when each is due, and the message types and handlers Wolverine found. Its package
readme ([`src/DataStudio.Wolverine/README.md`](../src/DataStudio.Wolverine/README.md)) is the short form; this page is the long one.

It reads every store through Wolverine's own API, never through SQL of its own, so it works on any message store Wolverine has; PostgreSQL is the one
its suites run on. **A read never sends a message, runs a handler, migrates a database or claims an envelope.** Its only writes are replaying and
discarding dead letters, both off until you turn them on.

## Install and register

```shell
dotnet add package DataStudio.Wolverine
```

The package references `DataStudio` (the shell) at exactly its own version and `WolverineFx` at `[7.0.0, 8.0.0)`, and nothing else: no database module,
no driver, no Kafka package and no other `WolverineFx.*` package. It targets `net10.0`.

```csharp
builder.Host.UseWolverine(opts => { /* your own Wolverine, as it is */ });

builder.Services
    .AddDataStudio(studio => studio.AuthorizationPolicy = "Staff")
    .AddWolverine(wolverine =>
    {
        wolverine.StoreAuthorizationPolicy = "MessageStores";   // asked on every read of a store
    });

app.MapDataStudio();   // the Wolverine pages at /studio/wolverine
```

- The shell's `AuthorizationPolicy` decides who gets in, as for every module; a mapping that says nothing about who may enter refuses to start
  ([authorization.md](authorization.md#the-startup-guard)).
- Call `AddWolverine()` alone or beside `.AddMarten()`, `.AddPostgres()`, `.AddSqlite()`, `.AddFisher()` or `.AddKafka()`; its pages sit on the rail
  in the order you registered the modules.
- A host with no Wolverine is refused at start: *"The Wolverine module needs Wolverine in the host: call UseWolverine() on the host builder or
  AddWolverine() on its services (package WolverineFx)."*
- Registering connects to nothing, starts nothing, adds no hosted service of its own but its startup guard, and registers no `TimeProvider` or other
  service of your application's; nothing of Wolverine is resolved before the host has started.

## The message stores it shows

The module lists the stores Wolverine already holds and refreshes nothing:

- the main store (unless Wolverine's main is a composite of tenant databases, whose parts are listed instead);
- each tenant database of a multi-tenanted store, as Wolverine knows them now;
- each ancillary store (a Marten store integrated with Wolverine with `AddMartenStore<T>().IntegrateWithWolverine()`, for one);
- each store registered directly, including one Wolverine demoted when two claimed to be the main one.

A store is named by Wolverine's own address, `wolverinedb://{engine}/{server}/{database}/{schema}`, never by a connection string. **A tenant database
Wolverine finds after the host started appears once Wolverine itself has found it**: the module never asks Wolverine to look, because that lookup
migrates a newly found database. Before the host has started, the pages say that Wolverine has not started yet.

The header's selector picks a store and a tenant: its tenant list holds the tenants Wolverine knows for the store that you may read (at most 200), and "Other…"
opens a box for any other. Both travel in the address (`mstore`, `mtenant`), so a link reproduces the view.

## Authorization

Three layers, as in every module ([authorization.md](authorization.md)):

| Layer | Option | Asked |
|---|---|---|
| Who gets in | `DataStudioOptions.AuthorizationPolicy` (the shell's) | on every page; the Message handlers page, which shows configuration only, asks nothing more |
| Which store and tenant | `WolverineModuleOptions.StoreAuthorizationPolicy` | on every read of a store, about a `WolverineStoreResource` |
| Each write | `WolverineModuleOptions.WriteAuthorizationPolicy` (falls back to the store policy) | on each replay or discard, with the capability's name |

```csharp
public sealed record WolverineStoreResource(string Store, string? TenantId, string? Capability);
```

`Store` is the store's address as above; `TenantId` is null for a read of the whole store; `Capability` is `ReplayDeadLetters` or `DiscardDeadLetters`
for a write and null for a read. A handler for it is unrelated to the other modules' resources, and is never handed one of theirs:

```csharp
internal sealed class MessageStoresHandler : AuthorizationHandler<StaffRequirement, WolverineStoreResource>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, StaffRequirement requirement, WolverineStoreResource resource)
    {
        // A whole-store read has no tenant; a visitor allowed only one tenant is refused it.
        if (resource.TenantId is null ? context.User.HasClaim("scope", "messages:all") : context.User.HasClaim("tenant", resource.TenantId))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
```

**The tenant rule.** Wolverine keeps no tenant filter inside one database: a query's tenant only routes it to the tenant's own database. So every read of a
store — its counts, its lists, its stuck messages — is a whole-store read, asked with no tenant, **unless the store is exclusively one tenant's
database**: every store Wolverine has on that address is that tenant's, and no other tenant's ids are on it. There the read is asked with that tenant.
A tenant pointed at the main database, or one sharing a database with another tenant, does not make that database theirs. A visitor allowed only a tenant
sees, in place of what needs the whole store, one line that says so. **One dead letter is asked with its own tenant**, so a visitor of one tenant can open
their own tenant's dead letter by its address even in a shared database; a refused, missing or malformed id reads the same "not found". Wolverine's
default tenant (`*DEFAULT*`, or none) is no tenant.

A policy whose handler throws has allowed nothing, and the fault is logged (9720) once per ten minutes per policy and kind.

## Capabilities

Both are off by default, and `WolverineCapabilities.All()` is the one-line opt-in:

```csharp
.AddWolverine(wolverine =>
{
    wolverine.StoreAuthorizationPolicy = "MessageStores";
    wolverine.WriteAuthorizationPolicy = "Operators";
    wolverine.Capabilities = WolverineCapabilities.All();   // ReplayDeadLetters and DiscardDeadLetters
});
```

| Capability | What it does |
|---|---|
| `ReplayDeadLetters` | marks dead letters replayable; Wolverine's own durability agent then moves them back to the inbox, where your handlers run them again |
| `DiscardDeadLetters` | deletes dead letters |

`WolverineModuleOptions.ReadOnly` turns both off for this module, and the shell's `DataStudioOptions.ReadOnly` for every module. A capability switched
on that no policy answers refuses the host at start. A control whose capability is off is drawn disabled, and its note names the option that turns it on.

*Replay* and *Discard* are drawn disabled, too, for a visitor your write policy refuses, with a note that says it is their account. The pages ask your
policies when they load, about the same resource as the write itself and once for each capability that is on. That question is no attempt, so it is
not audited, and the check before the write is the real one.

## A read never sends, runs, migrates or claims

The module calls a short list of Wolverine's members and nothing else; a test reads the module's compiled code and fails on any call into Wolverine or
JasperFx that is not on that list. It never calls Wolverine's message bus, inbox or outbox; never the lookup of all stores (`FindAllAsync`), which
refreshes a dynamic tenancy and migrates a database it newly finds; never a read that deserializes a message body with your serializer; never a read of a
whole table; and never a member that claims, reassigns, releases, restarts, locks or disposes anything of Wolverine. Every read is bounded (50 rows a page)
and runs under `QueryTimeout`; a timeout, an unreachable store and missing tables are shown on the page, and nothing is created to fill
them. A live test on PostgreSQL renders every page and checks that no row and no object of the message schema changed.

## The pages

### Message stores

The home of the section: one row per store you may read whole, with its incoming, scheduled (and how many are due), outgoing (and the age of the oldest),
dead-lettered and handled messages, as Wolverine counts them (`IMessageStoreAdmin.FetchCountsAsync`, one query per store per refresh). A
number that has a page links to it. The counts are Wolverine's own and are not always exact: in Wolverine 7.0.0 and 7.2.0 its PostgreSQL store counts the outbox and the dead letters (and, with
inbox partitioning, each inbox partition) from `pg_class` estimates once the estimate reaches `ExactCountThreshold`, 10,000 rows, and exactly below it. The page cannot tell which numbers are
estimates, so it marks none, and its About says so.

*Oldest outgoing* is `PersistedCounts.OldestOutgoing`: *none* for an empty outbox, *not reported* (with its reason in a note a keyboard reaches) when the outbox holds messages and Wolverine gave no
time. Wolverine measures it only where the store supports it and `Durability.OutboxStaleTime` is set. Before Wolverine 7.4.0 it also drops the time in an application whose Npgsql maps
`timestamptz` to NodaTime's `Instant` (Marten.NodaTime), and the column reads *not reported* whatever the outbox holds
([JasperFx/wolverine#6806](https://github.com/JasperFx/wolverine/issues/6806), fixed in 7.4.0). The note says "or Wolverine could not read the time it stored" for it.

When this node holds a latched durable sender, the status line has a linked fact (*2 latched senders*) to the Endpoints panel of Message handlers, where each is
named. Its note says what it explains of the table: a durable sender that stopped sending (a broker that is down, say) leaves what it would send in the outbox until
it recovers, so Outgoing counts it and grows. Only durable senders are counted, since only they wait in the outbox, and only senders: a local queue is a listener (see
Message handlers) and is never one. The fact is this node's own view, read from its memory (no store is read for it); a node with no latched durable sender draws nothing.

### Dead letter queue

A store's dead letters, 50 to a page, in the order Wolverine's own query returns them: when it failed, the message type, the exception type and the first line of its message, the
endpoint it was received on (shortened to its ending in the table, the whole address on hover), its tenant when it has one, and how many times it was replayed when the store keeps that,
with a *marked for replay* chip on a dead letter that Wolverine's replay has marked (Wolverine's own flag is called replayable; a dead letter that is not marked wears no chip).
A message type is shown by its short name, the last dotted segment, except that a name ending in a version keeps the segment before it too (`com.example.session.reserved.v1` reads `reserved.v1`); the full name is the cell's title, and
the short name is looked up as below. A dead letter recorded before Wolverine kept failure times has no failure time: the list shows the time it was sent, marked *(sent)* with a hover that says why, its page reads *Failed at Not recorded (sent …)*,
and a group's first and last failure count the sent time of such a dead letter, which Wolverine's own summary does not tell apart.
Filters: message type, exception type, the exception message (where the store can match it), the endpoint, a failure time window in your time zone,
whether it is marked for replay, and archived (where the store archives); the less used ones fold under *More filters*, which opens by itself while one of them is in force.
*Group by* shows counts per message type, exception type, endpoint or failure group instead, each a link that filters the list. The filters are
Wolverine's own query; a header filter is never offered, because Wolverine evaluates one in memory over every match.

Wolverine matches the message type, the exception type and the endpoint exactly, while the list shows a type by its short name and an endpoint by its ending. So when a view with one of them set
lists no dead letter, the page reads that dimension's grouping once (the same read as *Group by*, under your other filters) and looks the text up: a message or exception type matches a full name that ends with
it after a `.` or a `+`, and an endpoint matches an address that contains it, ignoring case. One key that is not what you typed replaces it, in the box and the address (the back button does not return to the short name);
several are listed under the empty state as links, at most 20 each; none leaves the empty state as it was. A text that already is a key is never replaced. The three boxes suggest from the first load, whatever the grouping: the keys of each dimension with no filter in force (at most 100 a box; an endpoint whose address carries user info, a query or a fragment is not suggested), read once
per store and shared by every circuit, after the list is drawn, and again on *Refresh* or when the store changes; a visitor who may not read the whole store gets none. Each of the three has a note beside it that says what it matches.
Two short names set at once in a hand-written address are not looked up together: each narrows the other's keys, so that view keeps its empty state; typed one at a time in the boxes, each is replaced before the next is typed.

On a store shared by several tenants, one line says that the list shows every tenant's dead letters, each with its tenant.

### One dead letter

It is at `/studio/wolverine/dead-letters/message`, under its list, so the rail lights the Dead letter queue. Its head is a document's: the way back to the queue and the message type (a link to the queue filtered
to that type) beside the title, the id in the title, and one line of what it is (the message type in full, when it failed, its tenant, and whether it is marked for replay); then the body (below); and beside it, as a document's metadata panel, the exception (type, the whole message, failure, failure group),
the envelope's facts (source, destination, the endpoint it was received on, sent and execution times, correlation and conversation ids, saga id, attempts, replays) and its headers. The values of `authorization`, `proxy-authorization`, `cookie`, `set-cookie` and `x-api-key` are masked. Opening one is audited (9704).

The body is never deserialized into your message type. What it is decides how it is drawn, whatever its content type says:

- **JSON** is drawn by the studio's JSON viewer. Its raw view says the body is as Wolverine serialized it, re-indented for reading.
- **Text that is not JSON** (UTF-8 with no control characters but tabs and line breaks) is drawn as it is, with a button to copy it. When the content type says JSON, the line above it says where the parser stopped, in the words of .NET's own
  exception (`LineNumber: 0 | BytePositionInLine: 2`), so a truncated or malformed body can be compared with the exception beside it.
- **Anything else** (MessagePack, Protobuf, MemoryPack) is its size and content type, and so is a body above 1 MiB.

### Replay and discard

With the capabilities on: *Replay* and *Discard* on a dead letter's page, and *Replay selected* and *Discard selected* for the rows you tick (at most a page).
Each opens a confirmation that says what it does. Archived dead letters are never replayed (Wolverine skips them): restore them first. *Replay* is off on a dead
letter that is already marked for replay (it says so), since marking it again changes nothing.

Replay only marks the rows. **Wolverine's own durability agent moves them back to the inbox**, so in a durability mode that runs no agent
(`MediatorOnly`, the serverless modes) they stay marked, and the confirmation says so. Every write is audited (9700, 9701) whatever its outcome: done,
refused, not run, failed, or — for a timeout during the statement — "may have run", because the database may have committed it.

**A whole set** is one call of Wolverine's own, which your application makes behind its own authorization. To replay one:

```csharp
using Wolverine.Persistence.Durability.DeadLetterManagement;
using Wolverine.Runtime;

var deadLetters = app.Services.GetRequiredService<IWolverineRuntime>().Storage.DeadLetters;
var query = new DeadLetterEnvelopeQuery { MessageType = "Orders.PlaceOrder", ExceptionType = "System.TimeoutException" };

DeadLetterOperationResult replayed = await deadLetters.ReplayMatchingAsync(query, ct); // Affected: how many were marked
```

To delete one, `DiscardMatchingAsync` takes the same query. It is the other choice, never the next line: it deletes every dead letter the query matches, those
just marked for replay and not yet moved included, unless the query says `Replayable = false`.

> [!WARNING]
> A query with no filter is every dead letter that is not archived. With a database per tenant it reaches every tenant's database too, unless it names one with `TenantId`.

In an application with one message database, a replay is also a command of Wolverine's command line, `dotnet run -- storage replay`, for one exception type with
`--exception-type`. With a database per tenant Wolverine refuses that command: use the call above.

### Your own audit record and replay policy

Four services let a host switch `ReplayDeadLetters` and `DiscardDeadLetters` on and still keep its own audit store and its own replay policy. Register the ones you need in your own
container; `AddWolverine` and `WolverineModuleOptions` do not change, and a host that registers none sees nothing different.

| Service | What it does | How many |
|---|---|---|
| `IWolverineAuditSink` | is told of every replay, discard and opening, after it happened | any number |
| `IWolverineReplayGate` | allows a replay, refuses it, or asks the visitor to confirm it first | any number |
| `IWolverineReplayConfirmation` | says what the visitor must read and confirm | one |
| `IWolverineWriteHook` | runs around the statement, so that your audit record can share its transaction | one |

A second confirmation or a second write hook refuses the application at start.

**An audit sink** is called once per replay, discard and opening of a dead letter, in every outcome: it ran, it failed, it was not run, it may have run, or your replay gate refused it.
It is not called for a refusal by a capability or a policy. The `WolverineAuditRecord` names the visitor (`User`, the principal of the circuit), the `Resource` (the store, the tenant and the capability), the scope (`Target`: one or
selected), the ids it named and their distinct `MessageTypes`, how many Wolverine affected, what the visitor confirmed (`Confirmation`, below), the `Outcome` and a `Reason`: a sentence for a person (for a refusal, your gates' reasons; for a
visitor who left or a failure, what the log says; none for a success). The reason is text to read and to keep beside the record, not a contract, so never match on it. A record never carries a body, a header or an exception message.
The message types are what still says something after a discard, when the ids lead nowhere. For selected rows the module reads each one by its id before the write to learn them, only when a sink, a write hook or (for a replay) a gate is
registered. When that read fails and no gate needs it, the write goes on and `MessageTypes` is empty.
Every registered sink is called at the same time, each on its own, and together they get `QueryTimeout` to answer, so an action waits for them no longer than that however many there are. Each is given its own copy of the record.
A sink that throws or runs out of time cannot undo the write or hide the opening: the page says "The application's audit record could not be written." (after what was done, for a write; once, for an opening), and the log gets event 9705 (Error) with the sink's type and the exception.

Register a sink that keeps a database as a **singleton that holds a factory**, never a scoped one that holds a `DbContext`: in Blazor Server a scoped service lives as long as the circuit, so a context injected into the sink would
outlive every action of a long tab, keep its tracked entities and fail for good after its first connection error.

```csharp
public sealed class AuditTrailSink(IDbContextFactory<AuditDb> contexts) : IWolverineAuditSink
{
    public async Task RecordAsync(WolverineAuditRecord record, CancellationToken cancellationToken)
    {
        await using AuditDb db = await contexts.CreateDbContextAsync(cancellationToken);

        db.Entries.Add(new AuditEntry(
            record.User.Identity?.Name, $"wolverine.{record.Action}", record.Resource.Store, record.Resource.TenantId,
            record.Target.ToString(), record.Ids, record.MessageTypes, record.Affected, record.Confirmation,
            record.Outcome.ToString(), record.Reason, record.At));

        await db.SaveChangesAsync(cancellationToken);
    }
}

services.AddDbContextFactory<AuditDb>(options => options.UseNpgsql(auditConnectionString));
services.AddSingleton<IWolverineAuditSink, AuditTrailSink>();
```

**A replay gate** is asked before a replay runs, once for each distinct pair of message type and endpoint the replay would touch, and can refuse with a reason the visitor reads. Every registered gate must allow every pair; one
refusal refuses the whole replay, nothing is marked, and the page names the refused types and your reasons, with the endpoint where the same type is allowed from another one. The question is a `WolverineReplayQuestion`: the message type,
`ReceivedAt` (the address of the endpoint the dead letter was received at, as Wolverine stored it: `unknown://none` for a message that failed before it had one, and null only when none was stored), the `Resource` (store, tenant and capability) and the `User`
whose replay it is, so a policy that depends on who asks needs no scoped service. A gate that throws, returns nothing or runs out of time refuses (event 9706, Error); one call of the module has one time budget, `QueryTimeout`, for all its
gates and questions, so a gate that never answers holds a replay for one timeout and not for one per question. A discard is never asked of a gate, and a
gate can only narrow what is on: with `ReplayDeadLetters` off, or `ReadOnly`, nothing changes.
The page asks your gates up front for the rows it shows, when it shows any and the visitor may replay, and draws *Replay* disabled, with your reason as its title, for a row one refuses, so a visitor does not have to find out by clicking. The
check before the replay is the real one.

```csharp
public sealed class ReplayPolicy(IHandlerCatalog handlers) : IWolverineReplayGate
{
    public ValueTask<WolverineReplayVerdict> CanReplayAsync(WolverineReplayQuestion question, CancellationToken cancellationToken) =>
        ValueTask.FromResult(question switch
        {
            // Its handler tells a device to cancel, and the device does not notice a repeated cancel.
            { MessageType: "Devices.CancelJob" } => WolverineReplayVerdict.Confirm("The device may be running another job by now."),

            _ when handlers.Handles(question.MessageType) => WolverineReplayVerdict.Allow(),

            // A listener that still runs reads it again, now with the corrected mapping.
            { ReceivedAt: { } endpoint } when handlers.ListensAt(endpoint) => WolverineReplayVerdict.Allow(),

            _ => WolverineReplayVerdict.Refuse("No handler in this build takes it any more."),
        });
}

services.AddSingleton<IWolverineReplayGate, ReplayPolicy>();
```

**A replay the visitor confirms first.** A gate that answers `WolverineReplayVerdict.Confirm(reason)` allows the replay of one dead letter at a time, once the visitor has confirmed what your `IWolverineReplayConfirmation` says about it. Among several
gates a refusal wins over a confirmation, and a confirmation over an allowance.

*Replay* on that dead letter's page then opens its dialog with the gate's reason, your lines and a checkbox, and replays nothing until the box is ticked. The lines are asked for only then, so they may cost a query or a call to another system. They are
plain text, one per line (at most 50 of 1,000 characters), and what was shown is in the audit record's `Confirmation`. No line, an exception or no answer within `QueryTimeout` (event 9707) means nothing can be confirmed, so the dead letter is not replayed;
a gate that asks for a confirmation when the application registers no `IWolverineReplayConfirmation` refuses. On the list, *Replay selected* is disabled while such a row is selected, and says to open that dead letter.

```csharp
public sealed class DeviceCheck(IDeviceClient devices, IDeadLetterReader deadLetters) : IWolverineReplayConfirmation
{
    public async Task<IReadOnlyList<string>> DescribeAsync(WolverineReplayConfirmationQuestion question, CancellationToken cancellationToken)
    {
        // The module hands over the id and never deserializes a message: read what you need of it yourself.
        CancelJob message = await deadLetters.ReadAsync<CancelJob>(question.Id, cancellationToken);
        DeviceState state = await devices.StateAsync(message.DeviceId, cancellationToken);

        return [$"Device {message.DeviceId} is running job {state.CurrentJob}.", $"The message cancels job {message.JobId}."];
    }
}

services.AddSingleton<IWolverineReplayConfirmation, DeviceCheck>();
```

**A write hook** is called around the one statement a replay or a discard runs, after the capability, the policies and the gates allowed it. An audit sink is told after Wolverine has committed, so a sink that fails leaves a change with no record of it.
A hook can put both in one transaction, so that either both commit or neither does: Npgsql enlists the connection Wolverine opens in the ambient `TransactionScope`.

```csharp
public sealed class AuditedWrite(IDocumentStore store) : IWolverineWriteHook
{
    public async Task<WolverineWriteReceipt> RunAsync(
        WolverineWriteContext write, Func<CancellationToken, Task<WolverineWriteReceipt>> next, CancellationToken cancellationToken)
    {
        using TransactionScope scope = new(
            TransactionScopeOption.Required,
            new TransactionOptions { IsolationLevel = IsolationLevel.ReadCommitted },
            TransactionScopeAsyncFlowOption.Enabled);

        WolverineWriteReceipt receipt = await next(cancellationToken); // Wolverine's statement; it throws when that failed

        await using (IDocumentSession session = store.LightweightSession(Marten.Services.SessionOptions.ForCurrentTransaction()))
        {
            session.Store(AuditEntry.For(write, receipt.Affected));
            await session.SaveChangesAsync(cancellationToken);
        }

        scope.Complete();

        return receipt;
    }
}

services.AddSingleton<IWolverineWriteHook, AuditedWrite>();
```

- **Write first and audit second, on the same `NpgsqlDataSource`** as the message store. A second connection open while the statement runs, or one of another data source, aborts the transaction, and nothing is written. An audit store in
  another database cannot share the commit; its hook can record the intent before it calls `next` instead.
- **Create the audit table before the first write** (with Marten, at start). A table Marten creates on first use inside the scope goes with a rollback, Marten remembers it as created, and every later write of that process then fails and is rolled back.
- **`Enlist=false` in the connection string turns this off**, and the statement then commits alone.
- **The hook and the statement share one `QueryTimeout`**, and neither is cancelled because the visitor left.
- **What is reported follows what the hook did.** One that returns without calling `next` wrote nothing (`NotRun`), and one that throws before it wrote nothing either (`Failed`). One that throws, or runs out of time, after `next` returned is `Unknown`:
  only your transaction knows whether the change was kept, so the page says that it is not known and reads what is there again. A hook that throws or runs out of time is event 9708.
- **To take the write back, throw.** A hook that rolls its transaction back and returns is reported as having succeeded.
- **The sinks are still called afterwards.** With both, have the sink leave out a replay or a discard that `Succeeded`, which the hook has recorded, and keep the other outcomes and the openings.

### Stuck messages

One row per kind of message no node is moving, each opening to its first 50: incoming messages released by their node, or held by one longer than your
`InboxStaleTime`; outgoing messages owned by no node; and scheduled messages past due by more than Wolverine's scheduler polling interval. The page names
the stale times in force. A store that cannot answer one of these says so rather than showing zero.

### Scheduled messages

A store's scheduled messages, 50 to a page: when each is due (in your time zone), its type, destination, attempts and tenant, with the ones past due
marked; a due-time window; and counts per message type. There is no message-type filter: Wolverine applies it in memory over every scheduled row of that
type, bodies included, so the counts per type stand in for it.

A row opens in place (the Details button) to its envelope id (copyable) and, when Wolverine returned them, its saga id and group id; a message that has neither
says so. **A scheduled message's body, its headers and the time it was scheduled are not shown**: Wolverine's scheduled-message query (`IScheduledMessages.QueryAsync`)
returns none of them (a store's own query selects no sent time, so it would read "not recorded" for every row), and the studio makes none of Wolverine's reads
that would: those load whole rows with their bodies. Nothing here cancels or
reschedules a message.

### Message handlers

The message types Wolverine handles and the handler methods for each (with the saga type, and sticky endpoints), and the endpoints it knows, read from
Wolverine's configuration with no database call. When Wolverine found no handler, the page says which assemblies it searched — the answer to a
"Wolverine found no handlers" warning. A host that uses Wolverine for its HTTP endpoints only (Wolverine.HTTP) is told how many it maps and that it handles no
messages, instead: the studio counts the endpoints of the application's own route table whose metadata holds a Wolverine chain, with no reference to
WolverineFx.Http, and reads nothing else of them.

The Endpoints panel adds two columns, **Sending** and **Listening**: what this node's sending agent and listener for each endpoint are doing, read from
Wolverine's runtime in memory (`IWolverineRuntime.Endpoints`). **Sending** says *sending*, or *latched*, in the warning tone, when the agent stopped sending: on
hover, for a durable agent, *what it would send waits in the outbox until it recovers*, and for one that is not durable, *what it would send waits in this node's
memory*. No time of a last send is shown, because Wolverine has none that is true. **Listening** says *accepting*, *too busy*, *paused*, *stopped*, *globally latched*
or *unknown*, adds *faulted* when the receiver faulted for good (it looks alive and handles nothing), and the number of messages it holds.

A **local queue is a listener, not a sender**: Wolverine lists a durable or buffered local queue among its sending agents, no listener owns it, and its latch is its
receiving side's (a pause, a latched receiver, a faulted one). While it is latched, what is sent to it goes to the inbox, which Stuck messages lists. The panel
therefore draws a local queue under Listening, from the status of its circuit, and never counts its latch as a latched sender, here or on Message stores.

What needs attention is a latched sender, a listener Wolverine started for a transport that is *too busy* or *globally latched*, and a receiver that *faulted*
(a local queue that is *globally latched* counts too). The panel's summary names them
(*1 sender latched · 2 listeners need attention*) and the panel opens by itself when there is one; a visitor who closes it is not asked again until the next visit.
A *paused* listener resumes by itself and a *stopped* one is often deliberate (an exclusive listener another node holds): both are shown in their words, muted, and
are not attention, and neither is *unknown*. A local queue that is *too busy* is drawn in the warning tone and is **not** counted, and does not open the panel: when a
node gives up a global-partition slot, Wolverine latches that slot's companion durable local queue, reports the latch as *too busy*, and the queue stays so until the
node takes the slot back. An agent whose address matches no endpoint Wolverine lists has a row of its own (its address and its state, no name), so that this page and
Message stores count the same agents; Message stores counts only the durable latched senders among them.

The link of Message stores ends in `#ms-wm-endpoints`. The panel is drawn only after the page has read, so the page opens it and brings it into view once it is
drawn (the shell's function for a Health finding's card), and does so once: a later refresh does not scroll you back.

**This is the serving node's own view**: another node of the application has its own senders and listeners, which this page cannot see, so a broker outage that
latches a sender on one node says nothing of the others, and an endpoint this node has not started shows nothing. Like the rest of the page, it asks only the shell's
policy, and reads no message store. The studio only reads: it never pauses, restarts, unlatches or drains an agent. Addresses in the table are cut to their ending
(the whole address is the cell's hover), and the Name column is drawn only when a name is not its address or the last segment of it, so that the two new columns fit
beside the others at 1440 px.

## Linking to a page

`WolverinePage` names the pages, and `GetStudioPath` gives the path of one, for a link in your own menu or dashboard:

```csharp
string deadLetters = $"{studioOptions.Path}/{WolverinePage.DeadLetters.GetStudioPath()}"; // /studio/wolverine/dead-letters
```

The pages are `MessageStores`, `DeadLetters`, `StuckMessages`, `ScheduledMessages` and `MessageHandlers`. A path is relative to where you mapped the studio (`DataStudioOptions.Path`) and has no leading slash. With several message stores, name one, and a tenant if you
like: `GetStudioPath(store, tenantId)`, where the store is its address as Wolverine writes it. Without them the page picks the store itself. Take the path from here rather than writing it out: the studio's routes and query parameters are its own
and may change between releases, and an address the studio has no page for is still answered with status 200. A link opens the page for whoever follows it, under that visitor's own policies.

## Addresses carry secrets

Wolverine's HTTP transport uses an endpoint's outbound URL as its address, and an address may carry a user and password, a token in its query, or a
webhook token in its path. So every address the module shows — and an exception message, failure title or header value that holds one — is shown without
its user info and fragment, with every query value masked, and, for `http`, `https` and addresses with no scheme, with every path segment of 16 characters or
more (or holding `:`, `=` or `%`) masked. Queue, topic and projection names in other schemes keep their path. A cleaned address is not a link.

## Options

| Option | Default | |
|---|---|---|
| `StoreAuthorizationPolicy` | none | the policy asked about a `WolverineStoreResource` on every read |
| `WriteAuthorizationPolicy` | none (the store policy) | the policy asked for each replay and discard |
| `Capabilities` | none | `ReplayDeadLetters`, `DiscardDeadLetters`; `WolverineCapabilities.All()` |
| `ReadOnly` | `false` | turns both capabilities off for this module |
| `QueryTimeout` | 30 seconds | the longest any one read runs (one second to ten minutes) |

## Logging and audit

| Id | Event | Level |
|---|---|---|
| 9700 | dead letters replayed (audited, whatever the outcome) | Information |
| 9701 | dead letters discarded (audited, whatever the outcome) | Information |
| 9702 | a write asked for a capability that is off (audited) | Warning |
| 9703 | a store, tenant or write policy refused a write or an opening (audited) | Warning |
| 9704 | a dead letter was opened (audited) | Information |
| 9705 | your audit sink threw or ran out of time; the action it was told about stands | Error |
| 9706 | your replay gate threw or ran out of time; the replay was refused | Error |
| 9707 | your replay confirmation threw or ran out of time; the dead letter was not replayed | Error |
| 9708 | your write hook threw or ran out of time; the property `StatementRan` says whether Wolverine's statement had run | Error |
| 9720 | a policy threw (once per ten minutes per policy and kind) | Warning |
| 9721 | a read timed out or failed (once per ten minutes per store and kind) | Warning |
| 9722 | a page could not draw what it read (once per ten minutes per page and kind) | Warning |

An audit entry names the visitor, the store and tenant, and what was done or refused, never a message's body, headers or exception text. The Activity page
shows each entry to the visitors your store policy allows for its store and tenant.

## Limits

- Wolverine 7 (7.0.0 and later, below 8); tested at 7.0.0 and 7.2.0, on PostgreSQL. Another message store Wolverine supports is read through the same API,
  untested.
- The body of an inbox or outbox message is not shown: Wolverine has no read of one envelope by id.
- With Wolverine's `MessageIdentity.IdAndDestination`, one message can be a dead letter at several endpoints under one id. Wolverine reads a dead letter by its id alone, so its page shows one of them, and a replay or a discard from that page
  touches only that one: when Wolverine answers with another one by then, nothing is changed and the page says so. Selected rows of one endpoint are
  changed at that endpoint only. Selected rows of several endpoints cannot be replayed together when a replay gate is registered; without one, a replay marks every dead letter with the ids selected, and a discard always deletes every one of them.
- No message is sent, rescheduled or cancelled, no agent paused or pinned, no ownership released: the module's only writes are replay and discard.
- Sagas, recurring schedules, actors and the transports' own queues have no page.
- The lists are pages of 50; a header filter and a scheduled message-type filter are never sent (see above).

## The sample

```shell
dotnet run --project samples/DataStudio.Sample.Wolverine
```

Marten and Wolverine 7 in one host on a throwaway PostgreSQL (Docker), with handlers that fail, scheduled traffic, a paused queue whose messages get
stuck, and three users: `staff` reads everything, `operator` may also replay and discard, and `acme` may read one tenant only. See
[sample.md](sample.md#wolverine-sample).
