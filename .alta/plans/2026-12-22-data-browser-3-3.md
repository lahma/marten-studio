---
title: 3.3.0, the Marten, Fisher and Wolverine modules read everything and write one thing at a time
status: in-progress
created: 2026-12-22
summary: The Marten and Fisher modules drop stream compaction and archiving, applying schema changes, and the lag charts, trends and configurable thresholds, with health checks D03, D04, D06 and D08. The Wolverine module drops the Nodes and agents page and the "all matching" replay and discard. Every other read stays, and so do document edit and delete and the repair of dead letters.
---

# 3.3.0, the Marten, Fisher and Wolverine modules read everything and write one thing at a time

One rule decides what these three modules do: **they read everything, and they write only to fix what the visitor is looking at.** A document can be edited or deleted, and a dead letter replayed, discarded, skipped or rewound. Events and schema are read.

The work starts when 3.2.0 is released, on main at 3.2.0.

## What goes

| Feature | Modules | What stays in its place |
| --- | --- | --- |
| **Compact a stream** | Marten, Fisher | A compacted stream still shows its snapshot and says so. Health checks E06 and E09 still name Marten's own call. |
| **Archive a stream** | Marten, Fisher | The archived flag, the filter and the badge. |
| **Apply schema changes** | Marten, Fisher | *Check*, *Preview*, *DDL*, the drift, tables, indexes and functions. |
| **Lag charts, trends, catch-up and rebuild estimates** | Marten, Fisher | Each shard's position, lag, status, last progress and failure. |
| **Configurable lag thresholds** | Marten (option), both (a progression row's own columns) | The studio's fixed colouring: amber above 1,000 events behind, red above 100,000. |
| **Health checks D03, D04, D06, D08** | Marten | D01, D02, D05, D07, D09, D10 and D11. |
| **Nodes and agents page** | Wolverine | Message stores, dead letters, stuck, scheduled and handlers. |
| **"Replay all matching", "Discard all matching"** | Wolverine | One dead letter, and the selected ones (at most a page of 50). |

### Public API

- `MartenCapabilities` loses `CompactStreams`, `ArchiveStreams` and `ApplySchemaChanges`: eight are left of eleven.
- `FisherCapabilities` loses the same three: five are left of eight.
- `MartenOptions` loses `ProjectionThresholds`, and the record `ProjectionLagThreshold` goes.
- `WolverineAuditTarget` loses `Filter`, and `WolverineAuditRecord` loses `Filter` and `Confirmed`: only "all matching" set them. **An audit sink that reads them stops compiling.** `One` and `Selected` keep their numbers.
- `docs/stability.md` allows a break in any release. Each is suppressed in its project's `CompatibilitySuppressions.xml`, after the files of 3.2.0 go with the baseline's move to 3.2.0.

### Log events and health codes

- 9206 (Marten, schema applied) and 9802 (Fisher, schema applied) are retired: marked in the docs, held by the tests that hold 3.2.0's retired ids, never reused.
- The rows of D03, D04, D06 and D08 in `docs/health/codes.md` stay, marked "retired in 3.3.0" (hard rule 7).

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Scope | The table above | The owner, 2026-12-22, on the recommendation. |
| Kept: the audit sink and the replay gate | Yes | Their removal depended on whether an application uses them, which is not known. |
| Kept: LINQ mode, the Tenants overview, the live sender and listener status | Yes | Not part of what was recommended for removal. |
| Lag colouring without thresholds | The fixed 1,000 and 100,000, for every shard | They are today's defaults, so a host that set nothing sees no change. |
| `HealthHistory` | Stays | The Postgres checks, Maintenance, Replication and D01, D05 read it. Only the daemon's own series go. |
| D05's memory of a failing shard | Must be kept, and tested before D03 goes | Its remarks say D03's position samples used to renew it (`ShardFailedOrPausedCheck`, line 74). |
| Compaction in the application's code | `docs/upgrading.md` shows Marten's and Fisher's `CompactStreamAsync`, archiving and the schema apply; `docs/compaction.md` is removed and its links with it | One place says what to write instead. |
| Wording | The CHANGELOG and the docs say what moved and where, and give no reason | The owner, 2026-12-21. |

## Steps

One pull request each, in this order, each rebased on the one before, reviewed by `studio-reviewer`, with green CI. `Pack` runs locally before each pull request is merged.

- [x] 0. **Open 3.3.0.** `# 3.3.0` in `CHANGELOG.md`, `VersionPrefix`, `PackageValidationBaselineVersion` 3.2.0, and 3.2.0's three suppression files removed.
- [x] 1. **W: Wolverine.** The Nodes page (`WolverineNodesService`, `WolverineNodesBody`, its route, rail item, words) and "all matching" (the page's `⋯` menu, whose only two items they are, the filter path of `WolverineDeadLetterWrites`, the recount, the typed count).
  - Kept: the list's filters and groupings, which find what to select; the gate's question per message type for one and for selected.
  - `docs/wolverine.md`'s sample sink stops reading `Filter` and `Confirmed`.
- [x] 2. **E: events are read-only.** Compaction and archiving in both modules.
  - Removed: `StreamCompaction`, `StreamCompactionInvoker`, `FisherCompactionPlan`, the event half of `FisherEventWriter`, the seam's members, the stream page's *More actions* menu (these are its only two items) and both dialogs.
  - `StreamCompactionRules` also holds rules that stay, and they move out first, with their tests: the rewind's (`RewindNeedsTenantAgentHere`, `RewindTenantNotAddressable`, `SubscriptionNotRecognised`), a read's (`ReadNeedsTenant`) and `IsWholeLogId`, which keeps a read from spanning the whole event log.
  - Two browser tests that need a typed confirmation (`UxFixBrowserTests`, `DialogFocusBrowserTests`) use Compact today and move to the dead letters' Rewind.
- [x] 3. **S: the schema is read-only.** `ApplyAsync` in both modules, its panel and dialog, `FisherSchemaApplier`.
  - Kept: *Check* and *Preview* with their warnings about what an apply would drop, since the host runs one elsewhere.
  - Hard rule 14 and D54 lose their sentences about the studio's own apply. The rule that nothing calls `CreateOrUpdate` additive stays.
  - `FisherStorageEnsuringCallTests`' allow-list shrinks to the document writes.
- [x] 4. **P: projections without history.** Lag charts, trends, estimates and thresholds, and the four checks.
  - Removed: `ShardLagHistory`, `ProjectionLagHistory`, `LagChart`, `ShardLagChart`, `ProjectionTrend`, `LagThresholdResolver`, `ProjectionThresholdsValidator`, and the page's "Thresholds that apply".
  - Kept: `DaemonThresholds` only as far as D01 reads it.
- [ ] 5. **Release.** The screenshots of the Marten sample retaken once, after the last capability went (the chip counts them, `projections.png` and `schema-drift.png` still show what was removed, and `stream-detail.png` was taken while the page was loading), the browser check of the Marten, Fisher and Wolverine samples (`studio-ui-verifier`), the full suites, `Pack`, the publish dry run, and the tag `v3.3.0` on the owner's word.

## How it is verified

- [ ] Each step: the fast suites of the modules it touches, their live tests, and `.\build.ps1 Pack`.
- [ ] Every moved baseline is read before it is accepted: `PublicApiTest` (Marten, Fisher, Wolverine), the word baselines, `HealthCodesTests` (the four retired rows), the shell goldens (the capability chip).
- [ ] New tests hold that a stream's page and the Schema page draw no control with every capability on, that the four codes and the two event ids are never declared again, and that the Wolverine writes take ids only.
- [ ] A scan against main finds nothing in `src/` that these removals left unused, stylesheet classes included.
- [ ] Every call `docs/upgrading.md` names compiles against the floors (Marten 10.0.0, Fisher 2.0.0).

## Risks

- **Two releases in a row remove public members.** A host that calls `All()` sees no compile error; the upgrading note says what changed.
- **Large outages.** Clearing thousands of Wolverine dead letters needs the application's own code or Wolverine's command line. The page says so where "all matching" was, in one sentence.
- **`EventDataService` is 2,882 lines** where reads, the rewind and compaction share helpers. The review of step 2 checks that every read and the rewind resolve and authorize their scope as before.
