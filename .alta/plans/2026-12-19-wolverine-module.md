---
title: A Wolverine module, read through Wolverine's own store API
status: in-progress
created: 2026-12-19
summary: Add DataStudio.Wolverine, a fifteenth package, which shows a Wolverine 7 application's durable messaging (dead letters, stuck and scheduled messages, nodes and agents, handlers) through Wolverine's own store API, with no SQL and no driver, and replay and discard off by default. The work is cut into packets for the project's agents, which the orchestrator steers.
---

# A Wolverine module, read through Wolverine's own store API

Issue #220: a host whose Wolverine keeps its inbox, outbox and dead letters in a database has nothing to mount for it,
so "what failed, is anything stuck, which node owns what" go to hand-written SQL against `wolverine_*` tables.

When this is done, the host adds `AddWolverine()` and gets seven pages under `{mount}/wolverine`. Every page reads
through Wolverine 7's own store API, so the module needs **no SQL, no Npgsql and no Marten**, and works on any message
store Wolverine has (PostgreSQL first, because that is what is tested). Replay and discard of dead letters exist, off
by default.

## What changes

### One package, one fence

`DataStudio.Wolverine` is the fifteenth package and a module like the Kafka module (D34): it joins the shell, needs no
other module, and may stand beside any of them.

```csharp
builder.Services.AddDataStudio(o => o.AuthorizationPolicy = "Staff")
    .AddMarten(m => { /* optional: the Wolverine module needs no other module */ })
    .AddWolverine(w =>
    {
        w.StoreAuthorizationPolicy = "StaffMessageStores";   // asked on every data call
        w.Capabilities.ReplayDeadLetters = true;              // both capabilities default to false
        w.WriteAuthorizationPolicy = "Operators";
    });
```

- **References:** the shell (`DataStudio [x.y.z]`, exact) and `WolverineFx [7.0.0, 8.0.0)`, nothing else. No
  `WolverineFx.Postgresql`, `WolverineFx.Marten` or transport package, no driver, no kit, no other module
  (`WolverineFenceTests`, at the project file, the restore graph and the built references).
- **Public API:** one static class, two classes and one record: `AddWolverine`, `WolverineModuleOptions`,
  `WolverineCapabilities`, `WolverineStoreResource`. The options type cannot be `WolverineOptions`: that is Wolverine's own.
- **Floor 7.0.0, latest tested 7.2.0.** The members the module calls are identical in both (compared by decompiling).

### What each page reads

| Page | Wolverine member | Bound |
|---|---|---|
| Message stores (`/wolverine`): incoming, scheduled and due, outgoing and its oldest, dead-lettered, handled | `IMessageStoreAdmin.FetchCountsAsync()` | one read per store per `RefreshInterval`, shared by every circuit (D10) |
| Dead letter queue (`/wolverine/dead-letters`): list, filters, counts per message type, exception, endpoint | `IDeadLetters.QueryAsync(DeadLetterEnvelopeQuery, ct)`, `SummarizeAllAsync(serviceName, DeadLetterSummaryOptions, ct)` | 50 a page; never a header filter, which Wolverine evaluates in memory over every match |
| One dead letter (`/wolverine/dead-letters/message?id=`): exception, headers, body | `IDeadLetters.DeadLetterEnvelopeByIdAsync(id, tenantId)` | one row |
| Stuck messages (`/wolverine/stuck`) | `IDurabilityPassInboxSource.CountRecoverableIncomingAsync` and `LoadRecoverableIncomingAsync`, `CountDueScheduledAsync` and `LoadDueScheduledAsync`; `IStaleOutgoingSource.CountStaleOutgoingAsync` and `LoadStaleOutgoingAsync` | the count, and the first 50 of each |
| Scheduled messages (`/wolverine/scheduled`): type, due time, destination, attempts | `IScheduledMessages.QueryAsync(ScheduledMessageQuery, ct)` | 50 a page |
| Nodes and agents (`/wolverine/nodes`): nodes, last health check, leader, agents per node, pins and pauses, recent node records | `INodeAgentPersistence.LoadNodeAgentStateAsync(ct)`, `FetchRecentRecordsAsync(100)` | the main store; 100 records |
| Message handlers (`/wolverine/handlers`): message types, their handlers, the endpoints | `HandlerGraph.AllChains()` with `new MessageHandlerDescriptor(chain, graph)`; `Transports.AllEndpoints()` with `new EndpointDescriptor(endpoint)` | configuration only, no IO |

Every read runs under `WolverineModuleOptions.QueryTimeout` (30 seconds, one second to ten minutes, as the other
modules'): a token cancelled at the timeout, and `WaitAsync` for the three members that take none. A timeout, an
unreachable store and missing tables are values on the page. The studio never creates what is missing.

A body is shown as JSON when its content type says JSON and it parses (the shell's `JsonView`), otherwise as its size
and content type. It is never deserialized into the message's CLR type. The five header names the Kafka module masks
(`authorization`, `proxy-authorization`, `cookie`, `set-cookie`, `x-api-key`) are masked here too.

### A read never sends, runs, migrates or claims (hard rule 18, D57)

This is the module's rule, as hard rule 17 is the Kafka module's. Reading the assemblies found five calls that look
like reads and are not, so the rule is held by an **allow-list**, not a ban-list: `WolverineCallAllowListTests` scans
the module's IL, and every call into Wolverine's assembly must be one of the members in the table above, the
store-listing members below, or a gated write named with its gate.

| Looks like a read | What it does | The module uses |
|---|---|---|
| `MessageStoreCollection.FindAllAsync()`, `FindDatabaseAsync`, `FindForTenantAsync` | refreshes a dynamic tenancy, and that refresh **migrates** a newly found tenant database | `Stores.Main`, `MultiTenanted[i].ActiveDatabases()`, the registered `AncillaryMessageStore`s |
| `MessageStoreCollection.FetchDeadLetterEnvelopesAsync` | deserializes every body with the host's serializer | `IDeadLetters.QueryAsync` on one store |
| `IMessageStoreAdmin.AllIncomingAsync()`, `AllOutgoingAsync()` | loads the whole table, bodies included | the bounded recoverable and stale reads |
| `ServiceCapabilities.ReadFrom` | also reads event stores, document stores and `DbContext`s | the two descriptor constructors |
| `new MessageDescriptor(type, runtime)` | builds the message's routing | `MessageHandlerDescriptor`, which reads the chain |

The store list is therefore what Wolverine knows now: a tenant database appears once Wolverine itself has found it.
No `IMessageBus`, `IMessageInbox` or `IMessageOutbox` member is on the list at all.

### Stores, scope and authorization

The header's selector lists message stores: the main one, each tenant database, each ancillary store, by Wolverine's
own `Uri` (engine, server, database and schema; never a connection string, and never `Describe()`'s property bag,
which carries the user name). The store and an optional tenant travel in the query string under the module's own
names (`mstore`, `mtenant`), not the database modules'.

```csharp
/// <param name="Store">The message store's Uri as Wolverine writes it: wolverinedb://postgresql/{server}/{database}/{schema}.</param>
/// <param name="TenantId">The tenant the view is filtered to, or the opened message's own; null for a whole-store read.</param>
/// <param name="Capability">ReplayDeadLetters or DiscardDeadLetters; null for a read.</param>
public sealed record WolverineStoreResource(string Store, string? TenantId, string? Capability);
```

The layers are D5's, on a resource of the module's own (never handed to another module's handler, D30):

- **Who gets in:** the shell's `AuthorizationPolicy`. The handlers page shows configuration and asks nothing more.
- **Which store and tenant:** `StoreAuthorizationPolicy`, on every data call. Counts, stuck messages and nodes are
  whole-store reads and ask `(Store, null)`. A list filtered to a tenant asks `(Store, tenant)` and gives Wolverine the
  same tenant. One opened message is asked with **its own** tenant, and a refusal reads as "not found".
- **Each write:** `WriteAuthorizationPolicy` with the capability's name, falling back to the store policy.
- **Switches:** the shell's `ReadOnly`, the module's own `ReadOnly`, and `WolverineCapabilities`, all `false`.
- A policy that throws has allowed nothing. A capability switched on that no policy answers refuses the host at start.
- A message body is opened under the store policy, like a document, as the issue asks: no capability of its own.

### Replay and discard

The studio only marks or deletes rows through `IDeadLetters`. It sends nothing and runs no handler: Wolverine's own
durability agent moves a replayable message back to the inbox.

```mermaid
sequenceDiagram
  participant P as Page
  participant S as Module service
  participant W as IDeadLetters
  participant A as Wolverine's durability agent
  P->>S: Replay (filter or ids, the count the visitor confirmed)
  S->>S: capability on, write policy yes, count unchanged
  S->>W: ReplayMatchingAsync(query)
  W-->>S: Affected
  S->>S: audit entry, also on a refusal or a failure
  A->>W: moves the marked rows to the inbox
  A->>A: the application's handlers run again
```

One message, the selected rows, or the filtered set. For a set, the confirmation names the store, the filter and the
count, and the service counts again and refuses when the number changed. Audit and log events take the free block
9700 to 9749; filter text reaches the log through `StudioLogValue` (hard rule 5).

### Tests, sample and build

- `tests/DataStudio.Wolverine.Tests` (fast, no Docker): the fence, the allow-list, the public API and words
  baselines, the services against a hand-written fake store that counts every call, and the pages in bUnit.
- `tests/DataStudio.Wolverine.Integration.Tests` (Docker): a real Wolverine 7 on PostgreSQL, alone and with
  `IntegrateWithWolverine()`. It proves on the database that reads wrote nothing, that a tenant database is not
  migrated by a read, and that a replayed message is handled again.
- `samples/DataStudio.Sample.Wolverine`: Marten and Wolverine on a throwaway Postgres (D18), with a handler that
  fails, scheduled messages, and both modules mounted. That is the host of the issue.
- `Pack` and `Publish` gain the fifteenth package, and `--wolverine-version` follows the Dekaf scheme.

## How the work is carried out

By packets, as D21 routes them: the orchestrator writes each packet with its design decisions, sends it to a child
session running the named agent, and steers it. `studio-reviewer` reads every packet that touches `src/`, the
orchestrator reviews authorization code itself, and it integrates one packet at a time. Steps 5, 7, 8 and 9 are
independent once step 4 is in.

## Steps

- [x] 1. **Orchestrator.** Write the decisions down before any reference (hard rule 1): dated entries in
  `docs/maintainers/package-budget-changes.md` for `WolverineFx`, `WolverineFx.Postgresql` and `WolverineFx.Marten`
  (tests and sample only); hard rule 18 and D57 in `docs/maintainers/hard-rules.md` and a new
  `docs/maintainers/wolverine.md`.
- [x] 2. ~~**`studio-grunt`.** Scaffold~~ Done in step 3's packet (WM-3): a new project moves pinned lists and fence
  tests across the suites, which needs decisions a grunt may not make (hard rule 13), and the Fisher module's first
  packet (`bee483ee8`) did the same. The integration test project and the `wolverine` shard moved to step 4, whose
  live tests are the first; the shell's exact pin moved to step 11, with packing.
- [x] 3. **`studio-implementer`.** Registration and the fence (packet WM-3, `7ea12d744`; reviewed: accepted with follow-ups, fixed in WM-3 (review)): `AddWolverine` behind `WolverineVersionGuard` (the
  shell's build; a loaded Wolverine that is not 7.x), `WolverineModuleOptions`, `WolverineCapabilities`,
  `WolverineStoreResource`, `WolverineModule : IStudioModule` (key and segment `wolverine`, rail section "Wolverine"),
  the store source without `FindAllAsync`, `WolverineText`. Tests: `WolverineFenceTests`,
  `WolverineCallAllowListTests`, `PublicApiTest_DataStudioWolverine`, `WolverineWordsTests`, `WolverineNoAsyncVoidTests`.
- [x] 4. **`studio-implementer`.** Scope and authorization (WM-4 `78a180056`, review fixes `2faa10299` and, for a tenant on the main database, in WM-5): the state and store selector, `WolverineAuthorization`,
  `WolverineCapabilityGuard`, `WolverineActionLog`, `WolverineAuditGate`, `WolverineStartupGuard`, the snapshot
  cache, and the Message stores page. Live: the store list for one database, database per tenant and an ancillary
  store; a new tenant database is neither listed nor migrated by a read.
- [x] 5. **`studio-implementer`.** Dead letter queue and one dead letter (WM-5 `41b4bf00e`, its follow-ups in WM-6): filters by what `DeadLetterCapabilities`
  reports, grouped counts, headers masked, the body in `JsonView`. Live: reads change no row of any `wolverine_*` table.
- [x] 6. **`studio-implementer`.** (WM-6 `64759e4df`; its review fixes in WM-7 `bab730d72`, the shell's `ConfirmDialog` gaining `ConfirmPrimary`) Replay and discard: guard, write policy, the recount, the operation, the audit
  entry. Live: a replayed message is handled again by Wolverine and audited; a refusal is audited and changes nothing.
- [x] 7. **`studio-implementer`.** (WM-7 `bab730d72`; its follow-ups in WM-8) Stuck messages and Scheduled messages. A store that answers neither
  `IDurabilityPassInboxSource` nor `IStaleOutgoingSource` says so instead of showing zero.
- [x] 8. **`studio-implementer`.** (WM-8 `271323486`, with step 9; its follow-ups in WM-10) Nodes and agents: agents grouped by scheme, a stale health check flagged against
  Wolverine's own setting.
- [x] 9. **`studio-implementer`.** (WM-8 `271323486`) Message handlers, from the two descriptor constructors only.
- [x] 10. **`studio-implementer`.** (WM-10 `61c0b7849`, with the module's `Browser/` checks over the sample) `samples/DataStudio.Sample.Wolverine` and `docs/sample.md`. The sample and the
  live suite resolve Marten 10.0.1, which `WolverineFx.Marten` 7.0.0 declares, through a switch of their own; the
  Marten module's floor stays 10.0.0.
- [x] 11. **`studio-implementer`.** (WM-11 `b4ec972c4`; the new id's empty validation baseline goes with step 13's baseline move) Build and release: `build/Build.Publish.cs` (pack after the shell, the nuspec
  asserted line by line, the publish order), `--wolverine-version` with `DataStudioWolverineFloor` and
  `DataStudioWolverineLatest`, the regenerated workflows (hard rule 2), `PackReadinessTests`.
- [x] 12. **`studio-grunt`.** (WM-12 `57f11ecef`) The counts and lists every document repeats: fourteen packages to fifteen, ten test
  projects to twelve, in `AGENTS.md`, `build/AGENTS.md`, `tests/AGENTS.md`, `docs/maintainers/*`, `README.md`, from
  a table the orchestrator writes.
- [x] 13. **Orchestrator.** (Done: the docs in `0afc48f5a`; `v3.0.1` tagged and published on 2026-12-19, then the `# 3.1.0` section, `VersionPrefix` 3.1.0 and
  validation against 3.0.1 in `7b89e19ee`; the new id keeps its empty baseline until it has a release.) User documentation and the release note: `docs/wolverine.md`,
  `src/DataStudio.Wolverine/README.md`, `docs/authorization.md`, `docs/security.md`, `docs/screens.md`,
  `docs/limits.md`, `docs/stability.md` (the event ids), the root `AGENTS.md`, and a new `# 3.1.0` section at the
  top of `CHANGELOG.md`, written once `v3.0.1` is tagged, with `Directory.Build.props`'s `VersionPrefix` and
  `PackageValidationBaselineVersion` moved in the same change.
- [x] 14. **`studio-ui-verifier`, then the orchestrator.** (Done: the walk, then the orchestrator's three drives beside the Marten pages; every finding fixed in
  WM-14 `0d96f4965`, WM-15 `d98d63f33`, WM-16 `842a040ce` and its review `6658fd6e2`, each reviewed; the six `docs/screenshots/wolverine-*.png` taken.) Run the sample, walk the seven pages in a real browser beside
  the Marten module's, and take the screenshots for `docs/screenshots`. Then the orchestrator drives the same pages itself
  (the owner's request of 2026-12-19) and judges them against the studio's recent UI refresh: D55's page anatomy (each
  page's shape, one main content within 300 px at 1440×900, explanations in `About`, one primary button), D56's typeface,
  palette and mark, and the look of `.alta/plans/2026-12-12-ux-structure-first.md` (one level of box, accents only for
  severity, the code font only for identifiers and numbers, the stylesheet's row height, one button look). Every finding
  is fixed before the plan is done. Each page packet (steps 4 to 9) names its page's D55 shape and the shared parts it
  uses, so that the walk confirms the pages rather than redesigns them.

## How it is verified

- [x] `dotnet test tests\DataStudio.Wolverine.Tests` passes in `fi-FI`, with the fence, allow-list, public API and
  words baselines reviewed and accepted.
- [x] `dotnet test tests\DataStudio.Wolverine.Integration.Tests` with `MARTENSTUDIO_PG_REUSE=false` passes: no read
  changed a row or an object of the message schema, and a replay ended in a handled message.
- [x] `.\build.ps1 Test` and `.\build.ps1 Test --wolverine-version latest` are green: 7.0.0 and 7.2.0. (2026-12-19: 7.0.0 at `9431dda66`, 28,495 passed;
  7.2.0 at `3ecf89336`, 28,494 passed and one SQLite pack-readiness literal, fixed in `9431dda66` and passing alone.)
- [x] `.\build.ps1 Pack` writes fifteen packages, and `DataStudio.Wolverine`'s nuspec names `DataStudio [x.y.z]`,
  `WolverineFx [7.0.0, 8.0.0)` and the assets pack only.
- [x] `PublicApiTest` of every other package passes with no baseline edit, and `ModuleNeutralityTests` still passes.
- [x] The UI verifier's report shows the seven pages with no console error, in a host with the Marten module too.
- [x] Driven by the orchestrator, every Wolverine page reads as the Marten module's pages do: its D55 shape, its main
  content on the first screen, the studio's typeface and palette, no element of its own look.

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Where the data comes from | Wolverine's store API only, no SQL | The issue asks for it where an API exists, and 7.0.0 has one for every page. Hard rule 4 keeps its five folders. |
| "Owned by a node that no longer exists" | Wolverine's own definition of recoverable: released rows, and any owner's rows past the inbox stale time | There is no read by owner. A dead node's rows younger than the stale time appear once Wolverine releases them, and the page says what it lists. |
| Tied to the Marten module | No. It lists Wolverine's stores itself | A Wolverine host without Marten gets the module, and a Marten host mounts both. |
| Message bodies | Under the store policy, no capability | The issue: as a document, and no more freely. |
| Writes | Replay and discard only | What the issue asks. Archive, restore, edit-and-replay, cancel and reschedule exist in Wolverine and wait for a request. |
| Tenants | A typed tenant filter | Wolverine has no read that lists tenant ids of one database. |
| Names | `DataStudio.Wolverine`, `AddWolverine()`, `WolverineModuleOptions`, rail label "Dead letter queue" | `WolverineOptions` is taken; the store kit's rail already has "Dead letters", and labels are unique. |
| Snapshot cache | A small one in the module | The two existing ones live in engines the module may not reference. |
| Sample | A new host | The Kafka sample runs Wolverine without a durable store, and the Marten sample must stay at Marten's floor. |
| Release | **3.1.0, after 3.0.1 is tagged** (the owner, in the review of 2026-12-19) | A new package is a feature: 3.0.1 ships as the patch it is, and the module opens the `# 3.1.0` section. |

## Risks

- **A Wolverine minor moves a member the module calls.** The range stops at 8, the allow-list names each member, and
  the suites run at the floor and at the latest tested version.
- **`WolverineFx.Marten` 7.0.0 needs Marten 10.0.1** and the central pin is 10.0.0, which fails restore (NU1109). It
  touches the sample and the live suite only; step 10 measures it and records it in the budget.
- **A dead-letter page loads 50 bodies** before the list drops them. Bounded by the page size; a store with very large
  messages pays it on each page.
- **`count(*) OVER()` on a very large dead-letter table** is Wolverine's query, not ours. `QueryTimeout` ends the wait,
  and the page says so.
- **`DataStudio.Wolverine` is a new package id.** It is free on nuget.org today; the owner confirms it and the trusted
  publishing policy before the first tag.

## Out of scope

- The body of an inbox or outbox envelope: Wolverine has no read of one envelope by id, so those lists show metadata.
- Pausing or pinning agents, releasing ownership, and any change to scheduled messages.
- Sagas, recurring schedules, actors, and the transports' own queues.
- Links from the health pages' `wolverine_*` tables, or from the Marten projections page, to this module (D44).
- SQL Server, SQLite and other stores as tested targets: the module calls nothing PostgreSQL-specific, and only
  PostgreSQL is in the suites.

<details><summary>What was verified in Wolverine's assemblies</summary>

Decompiled from `WolverineFx` 7.0.0 and 7.2.0, and `WolverineFx.RDBMS`, `WolverineFx.Postgresql` and
`WolverineFx.Marten` 7.0.0:

- `IMessageStore`, `IMessageStoreAdmin`, `IDeadLetters`, `IScheduledMessages`, `INodeAgentPersistence`,
  `PersistedCounts`, `DeadLetterEnvelopeQuery`, `DeadLetterEnvelope` and `WolverineNode` are identical in 7.0.0 and 7.2.0.
- `IWolverineRuntime` is a singleton of the host's container and exposes `Stores` (`MessageStoreCollection`).
- `PostgresqlMessageStore` implements `IDurabilityPassInboxSource` and `IStaleOutgoingSource`. Their `Load` and
  `Count` members are plain `select` statements with a limit and a token; the claiming statements are other members.
- `MessageDatabase.QueryAsync` (dead letters) is a `select` with `count(*) OVER()` and paging, on the store's own data
  source. `ReplayMatchingAsync` is `update … set replayable = true`, and `DiscardMatchingAsync` is a `delete`.
- `MessageStoreCollection.FindAllAsync()` calls `ITenantedSource.RefreshAsync()` for a dynamic tenancy, and
  `TenantedMessageDatabaseSource.RefreshAsync()` calls `MigrateAsync()` on a new store unless `AutoCreate` is `None`.
- `HandlerDiscovery.FindAllMessages` is internal, and `MessageDescriptor(Type, IWolverineRuntime)` calls
  `runtime.RoutingFor`, which is why the handlers page reads the chains.
- `WolverineFx` 7.0.0 depends on JasperFx 3.24.1 and no Weasel; `WolverineFx.Marten` 7.0.0 on Marten 10.0.1.

</details>
