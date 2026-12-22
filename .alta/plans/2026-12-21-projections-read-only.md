---
title: 3.2.0, the Projections page shows the daemon and no longer operates it
status: done
created: 2026-12-21
summary: The Marten and Fisher modules drop the daemon controls (pause and resume, start and stop agents, restart the high-water agent, rebuild, advance and correct progression, remove an orphaned row), their three capabilities and RebuildShardTimeout. The Projections page stays as a read-only view, and docs/upgrading.md shows the application's own calls instead.
---

# 3.2.0, the Projections page shows the daemon and no longer operates it

Today the Projections page of the Marten and Fisher modules can do the following:
- pause and resume the async daemon;
- start and stop agents, and restart the high-water agent;
- rebuild a projection;
- advance or correct progression, and remove an orphaned progression row.

Few hosts run the daemon in the process that mounts the studio. The ones that do already have each of these calls in their own code and in JasperFx's `projections` command. After 3.2.0 the page shows everything it shows today and leaves operating the daemon to the application. That removes roughly 4,000 lines of source across the store kit and both modules, before tests, along with three capabilities, one option and seven log events.

Dead-letter discard, skip and rewind (Marten) and dead-letter replay and discard (Wolverine) stay as they are.

## What changes

### The public API of the Marten and Fisher modules

```diff
 public sealed class MartenCapabilities            // and FisherCapabilities, the same three
 {
-    public bool ControlDaemon { get; set; }
-    public bool CorrectProgression { get; set; }
-    public bool RebuildProjections { get; set; }
 }
 public sealed class MartenOptions                 // and FisherOptions
 {
-    public System.TimeSpan RebuildShardTimeout { get; set; }
 }
```

`All()` turns on what is left. Nothing else public moves, and there is no `[Obsolete]` step (the owner, 2026-12-21).

A host that sets one of these members stops compiling, and `docs/upgrading.md` gives the call to write instead. A host that calls `All()` compiles and loses the controls quietly, so the upgrading note says that too.

`docs/stability.md` allows this in a minor release: public members and capability names may change in any release, and nothing that was off is turned on.

`Pack`'s package validation fails on a removed member. So the break is suppressed in the `CompatibilitySuppressions.xml` of each package that has it, reviewed like a baseline, and the suppressions go when the baseline moves past 3.2.0:
- `DataStudio.Marten` and `DataStudio.Fisher`: the six members.
- `DataStudio.JasperFx`: the Razor components removed or reshaped.

`docs/maintainers/build-and-release.md` says a deliberate break is a major version. That contradicts `docs/stability.md`, and it is rewritten to match it.

### The Projections page (store kit)

| Stays | Goes |
| --- | --- |
| Every projection and its shards, their state and progression against the high-water mark | Pause, Resume and Restart high-water agent on the daemon card |
| Live updates: the tracker where the daemon is hosted here, polling where it is not | Start and Stop on a shard |
| The lag chart, trend arrow, stall colouring, catch-up estimate and `ProjectionThresholds` | Rebuild, its dialog, the running-operations list and Cancel |
| The daemon card: hosting, mode and which agents this node runs | Advance high-water mark and Correct progression, with their confirmation |
| A rebuild in progress, as the daemon reports it | Remove on an orphaned row |
| Parked identities | The capability chips and write-refusal lines of the three capabilities |
| Orphaned progression rows, listed with the host's own call and statement | |
| D01's *Explain* | |

The seam `IProjectionDataService` keeps its five reads:
- `GetProjectionsAsync`
- `GetSummaryAsync`
- `DescribeRebuildAsync`, which the dead letters' rewind dialog reads (its shards, tables and events), without the rebuild dialog's timeout, floor wording and error policy
- `SubscribeToLiveStateAsync`
- `ExplainHighWaterAsync`

Every other member goes, with the models that only they return (`DaemonControlResult`, `OperationStart`, `OrphanRemoval`). (Changed while building R1: the plan had four reads, and the rewind dialog needs the fifth.)

These files are deleted whole:
- `StudioOperationTracker.cs`: only rebuilds use it.
- `DaemonControlState.cs`
- `StoreLog.cs`
- `RebuildDialog.razor` and `OperationStatus.razor`
- `FisherProjectionDataService.Control.cs`, `FisherProjectionControl.cs` and `FisherProgressionService.cs`

`DaemonStatusCard.razor` and `ProjectionRow.razor` lose their callbacks and buttons.

In the Marten module, `ProjectionDataService` keeps its read paths. Its control members go, with `RebuildAndHandBackAsync`, `ControlAsync`, `AgentControlAsync`, `CoordinatorControlAsync`, `RequireAgentReachAsync` and `AdvancedAsync`. In `ProjectionDataService.Orphans.cs`, `OrphanRowsOf` stays and the removal goes.

`DaemonAccessor` and `FisherDaemonAccessor` stay: the live state and Marten's dead-letter rewind read the daemon through them.

The database kit's internal `StudioCapability` enum loses the three members. Its `WritePolicyRefusal` sentences for them go too.

### Health findings

No check is retired and no code changes, so `docs/health/codes.md` and `HealthCodesTests.verified.txt` stay as they are. Three remedies point at buttons that no longer exist, and four checks read the studio's own pause, start refusals or rebuilds, which no longer exist:
- **D01 and D09**: the remedy names the application's call instead of *Correct progression* or *Rebuild* on the projections screen. Those calls are `AdvanceHighWaterMarkToLatestAsync`, `TryCorrectProgressInDatabaseAsync` and `RebuildProjectionAsync`, plus JasperFx's `projections` command.
- **D10**: the orphaned rows' remedy keeps Marten's `DeleteProjectionProgressByShardNameAsync` and the statement, without "the Remove button".
- **D02, D04, D05 and D08**: `DaemonCheckFacts` stops carrying the studio's pause, start refusals and rebuilds, so D02 no longer stands down for a studio pause, D04 judges no lag as paused by the studio, D05 loses its "last start from Data Studio" evidence, and D08 its "the studio's rebuild ended short" finding. These are in R1, because they read the types R1 deletes.

### Log events retired

Each id is never reused (`docs/stability.md`). The docs keep each row, marked "retired in 3.2.0", as `docs/health/codes.md` does for a check. A test holds the retired ids, so a new event cannot take one. 9209 (`DaemonControlRequested`) stays: the dead letters' rewind, which stays, logs it. (Changed while building R1: the plan retired it too.)

| Id | Event | Was in |
| --- | --- | --- |
| 9207 | `ProjectionRebuildStarted` | store kit, `StoreLog` |
| 9208 | `ProjectionRebuildFinished` | store kit, `StoreLog` |
| 9225 | `OrphanedProgressionRemovalRequested` | Marten, `MartenLog` |
| 9226 | `OrphanedProgressionRemovalRefused` | Marten, `MartenLog` |
| 9804 | daemon control requested | Fisher, `FisherLog.Projections` |
| 9805 | orphaned progression row removal requested | Fisher, `FisherLog.Projections` |
| 9806 | orphaned progression row removal refused | Fisher, `FisherLog.Projections` |

### What a host writes instead

`docs/upgrading.md` gets an *Upgrading to 3.2* section with the calls. Each one is compiled against the floor (Marten 10.0.0, Fisher 2.0.0) before it is written down:

```csharp
// The coordinator and daemon this process hosts for the main store (Marten.Events.Daemon.Coordination).
var coordinator = app.Services.GetRequiredService<IProjectionCoordinator>();
IProjectionDaemon daemon = coordinator.DaemonForMainDatabase();

await coordinator.PauseAsync();                                            // was Pause
await coordinator.ResumeAsync();                                           // was Resume
await daemon.RestartHighWaterAgentAsync(ct);                               // was Restart high-water agent
await daemon.RebuildProjectionAsync("Trip", TimeSpan.FromHours(1), ct);   // was Rebuild

await store.Advanced.AdvanceHighWaterMarkToLatestAsync(ct);                // was Advance high-water mark
await store.Advanced.TryCorrectProgressInDatabaseAsync(ct);                // was Correct progression
await database.DeleteProjectionProgressByShardNameAsync("Trip:V2:All", ct); // was Remove (an orphaned row)
```

The section also quotes JasperFx's `projections` command (`rebuild`, `advance`, `list`) as its `--help` prints it in the sample.

### The docs, quietly

The pages that describe the controls lose them, in place:
- `README.md`: "watch and control projections" becomes "watch projections", in the Marten and Fisher paragraphs. The link in *Where it fits* goes to the page of the product it names rather than the company's home page.
- The root `AGENTS.md`: "inspecting and steering event streams, projections and the async daemon".
- The package readmes: `src/DataStudio.Fisher/README.md` and `src/DataStudio.JasperFx/README.md`.
- The user docs: `docs/setup.md` (the `RebuildShardTimeout` row and its warning), `docs/screens.md`, `docs/authorization.md`, `docs/security.md`, `docs/limits.md`, `docs/fisher.md` and `docs/health/daemon.md`.
- The rules: `docs/maintainers/hard-rules.md` (rule 5's list of wrappers), `architecture.md` (`StoreLog`), `layout.md` (the store kit's projection services line), `sql-and-catalog.md` and `src/DataStudio.JasperFx/AGENTS.md`.

No page gains a sentence about why. The CHANGELOG stays as plain:

```markdown
# 3.2.0

3.2.0 removes features of the Marten and Fisher modules that few hosts needed. The fifteen packages are at 3.2.0.

- **Removed, Marten and Fisher modules:** the Projections page no longer pauses, resumes, starts or stops the daemon's
  agents, rebuilds a projection, or advances, corrects or removes progression; it shows what it showed before.
  `MartenCapabilities` and `FisherCapabilities` lose `ControlDaemon`, `RebuildProjections` and `CorrectProgression`,
  and `MartenOptions` and `FisherOptions` lose `RebuildShardTimeout`. [docs/upgrading.md](docs/upgrading.md) has the
  calls to use instead. Log events 9207, 9208, 9225, 9226 and 9804 to 9806 are retired.
```

## Steps

Each packet runs in a worktree of its own and is reviewed by `studio-reviewer`. Each then goes through a pull request, green CI and a rebase merge, one at a time, each rebased on the ones before.

The machine is shared with profiling and benchmark runs. A build, a test suite, a Docker suite, `Pack` and a browser check wait while one holds it (`D:\Work\.bench.lock`), and post `BUSY` and `box free` to `D:\Work\.bench.queue` around themselves. Nothing here stops another process.

- [x] 0. Open 3.2.0 (the orchestrator), once `v3.1.3` is tagged:
  - *Done:* the `# 3.2.0` section, `VersionPrefix` 3.2.0 and, with 3.1.3 on nuget.org, `PackageValidationBaselineVersion` 3.1.3. The branch is rebased on main at 3.1.3.
  - `# 3.2.0` at the top of `CHANGELOG.md`
  - `VersionPrefix` 3.2.0
  - `PackageValidationBaselineVersion` 3.1.3
  - all three in R1's pull request, with the CHANGELOG entry below: hard rule 7 puts the entry beside the public API change
- [x] 1. **R1: remove the controls.** Done in this session on branch `alta/lunar-orion-d6jx`, as the owner asked, rather than by a `studio-implementer` in a worktree of its own.
  - **Code:** the store kit, the database kit's `StudioCapability` and `WritePolicyRefusal`, the Marten and Fisher modules (services, settings, words, logs, and the startup validation of `RebuildShardTimeout`) and the Fisher sample's policies, as in *What changes*.
  - **Release files:** the CHANGELOG entry; the `CompatibilitySuppressions.xml` of `DataStudio.Marten`, `DataStudio.Fisher` and `DataStudio.JasperFx`, generated with `-p:ApiCompatGenerateSuppressionFile=true`, LF without a BOM, each with a comment saying why; the sentence of `build-and-release.md` on breaks.
  - **Tests deleted:**
    - In `DataStudio.Marten.Tests`: `DaemonControlPageTests`, `OrphanProgressionRemovalTests`, `OrphanRemovalPageTests`, `ProgressionCorrectionReachTests`, `ProjectionsWritePolicyTests`, `RebuildHandBackTests` and `StudioOperationTrackerTests`.
    - In `DataStudio.Marten.Integration.Tests`: `OrphanedProgressionRemovalLiveTests`, `OrphanedProgressionRemovalPartitionedLiveTests` and `TenantScopedCorrectionLiveTests`.
  - **Tests adjusted:** the rest that `git grep -E "ControlDaemon|RebuildProjections|CorrectProgression|RebuildShardTimeout|StudioOperationTracker|9207|9209|9225|980[456]" -- tests` finds. Among them are the conventions (`CapabilityGatingMatrixTests`, `RefusalLogValuesTests`, `StudioActionLogTest`, `NoSchemaBuildingCallTests`, `StorageEnsuringCallTests`, `FisherAllowedCalls.Projections`), `FisherProjectionDataServiceTests` and the projections page tests.
  - **Tests added:**
    - The Projections page with `All()` and the daemon hosted renders no control, for Marten and Fisher.
    - `IProjectionDataService` declares only the five reads (`DescribeRebuildAsync` stays for the dead letters' rewind dialog).
    - The retired ids are never declared again.
  - **Baselines re-accepted after a deliberate read:**
    - `PublicApiTest_DataStudioMarten` and `PublicApiTest_DataStudioFisher`
    - `WordsTests_DataStudioJasperFx`, `WordsTests_DataStudioMartenStore`, `WordsTests_DataStudioFisherStore` and `WordsTests_DataStudioFisher`
    - the five `ShellGoldenTests` files whose capability chip lists the three
    - any other the build names, said in the pull request
  - *Progress:* everything compiles, the Marten integration suite included (not run: Docker). The fast suites pass: `DataStudio.Tests` 235, `DataStudio.Postgres.Tests` 8,627, `DataStudio.Fisher.Tests` 726, `DataStudio.Marten.Tests` 10,780 (3 skipped as before). Thirteen baselines moved and were accepted after reading: both `PublicApiTest` files, `WordsTests_DataStudioJasperFx`, `_MartenStore`, `_FisherStore` and `_Fisher`, `StandingProseTests`, and the capability chip and four chrome files of `ShellGoldenTests`. `CompatibilitySuppressions.xml` is generated for `DataStudio.Marten`, `DataStudio.Fisher` and `DataStudio.JasperFx` (the store kit's Razor components are public, D20), LF without a BOM, each with its comment. `.\build.ps1 Pack` builds the fifteen packages at 3.2.0 against the 3.1.2 baseline with no error or warning of its own (it rewrote the generated workflows with CRLF only, restored). `studio-reviewer` is reading the diff.
  - *Also dead once the controls went (removed, with their tests):* `DaemonAccessor.CoordinatorForScope` (pause and resume were its only callers); `DaemonHosting.Databases` with the `HeldDatabases` listing `ForScopeAsync` ran to fill it (the pause dialog's names); `ProjectionDataService`'s unread `reach`; `EventFlowModel.ReadsOf`, `FlowReads` and `StoreText.OwnEventsPrefix` (the Rebuild dialog's "Event types read" row); `DatabaseReach.FindTenantDatabaseAsync` (the tenant correction's lookup) and its helpers; `DatabaseReachAuthorization.RequireEveryDatabaseOfTheStoreAsync` (pause and the store-wide corrections); the store overload of `DatabaseReach.TenantOfShard`; and the stylesheet's rules for the removed controls (twelve classes). Two browser tests drove the Rebuild dialog: `UxFixBrowserTests` now opens Compact, and `DialogFocusBrowserTests` confirms a dead letter's Rewind and waits for the replay to write the dead letter again. `MartenApiSurfaceTest` now pins what the screens read and the calls `docs/upgrading.md` and the remedies name.
  - *Rebased* on main's 4120f4913 (#288's `RefusedBy`) after the child was done, cleanly; the refusal paragraph of `docs/maintainers/authorization.md` no longer gives a daemon's declined start or "already being rebuilt" as examples.
- [x] 2. **R2: the health remedies.** *Progress:* the remedies are reworded and their tests pass, with R1's.
  - **Remedies:** D01, D09 and D10 in `src/DataStudio.Marten/Services/Health/Checks/`, as in *What changes*, with their tests (`ProgressionAheadOfSequenceCheckTests`, `OrphanedProgressionCheckTests`) and `docs/health/daemon.md`.
  - **Link:** `ProgressionAheadOfSequenceCheck`'s link no longer keys on `Capabilities.RebuildProjections`.
  - **Baseline:** `WordsTests_DataStudioMarten` moves if a remedy's words are pinned there.
- [x] 3. **R3: the docs.** *Progress:* every page listed is updated, the upgrading snippet compiles against Marten 10.0.0, and the CHANGELOG section is written. R1 to R3 are one commit; `studio-reviewer` accepted them with follow-ups, all made before the commit (the suppressions staged, the snippet's ambiguous `IProjectionCoordinator`, the tenant-scope orphan-names live test restored, a `RebuildFloor` test, the `Silent` banner layout removed and `OnFindings` narrowed to codes, stale wording).
  - The pages listed in *The docs, quietly*.
  - The *Upgrading to 3.2* section, with every call compiled against the floor.
  - The retired rows in `docs/security.md`, `docs/limits.md` and `docs/fisher.md`.
  - `git grep` finds the three capabilities and `RebuildShardTimeout` only in `CHANGELOG.md`'s older sections, `docs/upgrading.md` and the retired rows.
- [x] 4. **`studio-ui-verifier`.** The Projections page of the Marten sample (daemon `Solo`) and of the Fisher sample, with `All()`:
  - no control is drawn;
  - state, lag, parked identities and orphaned rows render;
  - no console error.
  It also regenerates `docs/screenshots/projections.png`.
  *Done:* both samples render with no control, as admin and viewer, both themes, 1440 and 390 px, no console error or failed request; Marten's dead-letter Rewind dialog opens with its replay scope. The samples have no parked identities, orphaned rows or lag, so those were not seen in the browser. `projections.png` is retaken through `ScreenshotCaptureTests` (the other nine kept). The Marten integration suite passes (1,647, 11 opt-in skips) after one test of the floors was reordered: it described the replay before dropping the table, and the column catalog had cached the table.
- [x] 5. **Release (the orchestrator).** `.\build.ps1 Test` and `.\build.ps1 Pack`, main's CI green on the last commit, then the tag `v3.2.0` on the owner's word.

## How it is verified

- [x] `dotnet test tests\DataStudio.Marten.Tests`, `tests\DataStudio.Fisher.Tests` and `tests\DataStudio.Tests` pass after R1 and after R2 (and `tests\DataStudio.Postgres.Tests`).
- [x] Every suite passes, Docker ones included, at the floors and at the latest versions (CI, on the pull request, on main and in the publish run).
- [x] `.\build.ps1 Pack` builds the fifteen packages at 3.2.0 against the 3.1.3 baseline, with no break left unsuppressed and no suppression unused (after `HealthBanner.OnFindings`, narrowed by a review follow-up, got its entry), and the publish dry run stops at the OIDC exchange.
- [x] `git grep -E "ControlDaemon|RebuildProjections|CorrectProgression|RebuildShardTimeout|StudioOperationTracker|DaemonControlState" -- src samples` is empty, but for the suppression files that name the removed members.
- [x] The browser check of step 4 passes for both samples.

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Version | 3.2.0 | The owner, 2026-12-21. `docs/stability.md` lets a minor change the public API. |
| Removed members | Removed outright, no `[Obsolete]` | The owner, 2026-12-21. |
| A break in a minor | Suppressed in `CompatibilitySuppressions.xml`, and `build-and-release.md`'s "a deliberate break is a major version" rewritten | `docs/stability.md` already says any release may break, and the owner chose 3.2.0. |
| The Fisher module | Loses the same three capabilities and `RebuildShardTimeout` | The owner, 2026-12-21. The page is the store kit's and is shared, and Fisher's daemon is run the same way. Fisher's dead letters were already read-only. |
| Marten's rewind of a subscription | Stays under `ManageDeadLetters`, on Dead letters | The owner, 2026-12-21. It is how a Marten dead letter is replayed, and dead-letter replay stays. It needs the daemon hosted here, as today. |
| `CompactStreams` | Stays | The owner, 2026-12-21. It is a stream operation on Stream detail, not the daemon's. |
| Wolverine module | Unchanged | Replay and discard of dead letters stay. |
| Orphaned progression rows | Still listed, with Marten's call and the statement | Telling the host what to run is a read. Running it is not. |
| Wording | No sentence anywhere says why | The CHANGELOG names what moved and where the replacement is, and nothing more. |

## Risks

- **A read path loses a guard.** `ProjectionDataService` is 2,287 lines where reads and controls share helpers: scope resolution, the store policy and tenant reach. R1's reviewer checks that every read still resolves its scope as before, and the read tests stay untouched.
- **`All()` hides the removal.** A host that called `All()` sees no compile error. The upgrading note and the CHANGELOG name the change.
- **The integration suites shrink.** Three live test classes go, and the read-side live tests (`ProjectionsLiveTests`, `MultiDatabaseDaemonLiveTests`, `DaemonNotHostedLiveTests`) keep their read assertions.

## Out of scope

- The Wolverine, Postgres, SQLite and Kafka modules.
- Dead letters in either module, parked identities, the lag chart and `ProjectionThresholds`.
- `ApplySchemaChanges`, `EditDocuments`, `DeleteDocuments` and `ArchiveStreams`.
