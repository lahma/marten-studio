# Build, packages and release

This is the full text of D3, D21, the *Package budget changes* and *Held deliberately* subsections, and the *Build* and *Release engineering* sections (their command blocks and the CHANGELOG paragraph stay in `build/AGENTS.md`, which also holds the *Package budget* table). The root `AGENTS.md` and `build/AGENTS.md` state each rule in brief; this document holds the detail and wins where they differ.

## D3

**D3 — Few dependencies a package, a floor on each, and an upper bound only at a next major known to break the build (Marten 11, WolverineFx 8, WolverineFx.Kafka 8, Confluent.Kafka 3 and later):** one build of the Marten module or the Wolverine adapter cannot run on both majors, and Confluent.Kafka 4 is another client. Fifteen packages, one version:

| Package | Takes |
|---|---|
| `DataStudio` (the shell) | `Microsoft.AspNetCore.App.Internal.Assets` (floor `10.0.0`, the lowest .NET 10 release: the SDK references the same pack at its own patch for a host with `.razor` files, and a floor above that patch fails the host's restore with NU1605) and `FrameworkReference Microsoft.AspNetCore.App` |
| `DataStudio.Database.Core` (the database core, D51) | `Microsoft.Extensions.Logging.Abstractions` (floor `10.0.0`, the engine's own conditional row, which brings `DependencyInjection.Abstractions` at the same floor); no framework reference, no driver and no project |
| `DataStudio.Postgres.Diagnostics` (the engine) | `DataStudio.Database.Core` at exactly its own version, `Npgsql` (floor `9.0.4`) and four `Microsoft.Extensions.*` abstractions (floor `10.0.0`); no framework reference at all |
| `DataStudio.Database` (the database kit, D51) | `DataStudio` and `DataStudio.Database.Core`, each at exactly its own version, and the framework reference; no package of its own |
| `DataStudio.Postgres` | `DataStudio`, `DataStudio.Database` and `DataStudio.Postgres.Diagnostics`, each at exactly its own version, and the framework reference |
| `DataStudio.JasperFx` (the store kit, D53) | `DataStudio`, `DataStudio.Database.Core` and `DataStudio.Database`, each at exactly its own version, `JasperFx.Events` (floor `3.23.0`, the lowest both Fisher 2.0.0 (3.23.0) and Marten 10.0.0 (3.24.0) declare, though the kit itself builds on 3.20.0; a conditional row, `DataStudioStoreKitPinsJasperFx`, that only the kit sees, because an unconditional row would pin Wolverine 7's JasperFx graph) and the framework reference; no store library, no Weasel and no driver |
| `DataStudio.Marten` | `Marten` (floor `10.0.0`, below `11.0.0`), `DataStudio.Postgres` and `DataStudio.JasperFx`, each of the last two at exactly its own version, and the framework reference |
| `DataStudio.Fisher` (the Fisher module; the fourteenth package, packed from 3.0.0-preview.6) | `DataStudio [x.y.z]`, `DataStudio.Database.Core [x.y.z]`, `DataStudio.Database [x.y.z]`, `DataStudio.Sqlite [x.y.z]` and `DataStudio.JasperFx [x.y.z]` (exact pins) and `Fisher` (`[2.0.0, 3.0.0)`: one build cannot run on two majors), which brings Weasel.Sqlite, Weasel.Storage, JasperFx, JasperFx.Events, `Microsoft.Data.Sqlite` and the e_sqlite3 bundle: allowed through Fisher alone, never through the SQLite module. Pack asserts its nuspec as the exact set, with the Fisher range and no bundle of the module's own |
| `DataStudio.Sqlite` (the SQLite module) | `DataStudio`, `DataStudio.Database.Core` and `DataStudio.Database`, each at exactly its own version, `Microsoft.Data.Sqlite.Core` (floor `8.0.0`; never `Microsoft.Data.Sqlite`, whose native bundle would replace the host's own SQLite) and the framework reference |
| `DataStudio.Kafka.Core` (the Kafka engine, which references no Kafka client) | three `Microsoft.Extensions.*` abstractions (floor `10.0.0`, the lowest Microsoft.Extensions 10, which the Postgres engine packs at too: nothing it takes raises it; `10.0.14` and then `10.0.15` from 2026-11-28 to 2026-12-03, when the rule for floors moved it back); no framework reference |
| `DataStudio.Kafka.Confluent` (the Confluent.Kafka driver) | `DataStudio.Kafka.Core` at exactly its own version and `Confluent.Kafka` (floor `2.14.0`, below `3.0.0`); no framework reference |
| `DataStudio.Kafka.Dekaf` (the Dekaf driver) | `DataStudio.Kafka.Core` at exactly its own version, `Dekaf` and its three `Dekaf.Compression.*` packages (floor `1.34.0`: Dekaf 1.34.0 is the first release whose consumer bounds the size of a decompressed batch (`MaxDecompressedBatchBytes`) and the first with a client-state listener (`ClientStateListener`); the driver sets both itself, which it can only do from that release on. A NuGet version is a minimum, so `KafkaDekafPackOnlyAtTheDekafFloor` refuses a pack off that floor) and the three `Microsoft.Extensions.*` abstractions at `10.0.16`, which Dekaf 1.34.0's net10.0 asset (1.35.0's the same) asks for (the driver's own rows, a dependency's raise under the rule for floors); no framework reference |
| `DataStudio.Kafka` | `DataStudio` and `DataStudio.Kafka.Core`, each at exactly its own version, and the framework reference |
| `DataStudio.Kafka.Wolverine` | `DataStudio.Kafka.Core` at exactly its own version and `WolverineFx.Kafka` (floor `7.0.0`, below `8.0.0`); its nuspec states the three `Microsoft.Extensions.*` abstractions at `10.0.15` (the Dekaf that WolverineFx.Kafka 7.0.0 brings, 1.32.1, asks for it) |
| `DataStudio.Wolverine` (the Wolverine module, D57; the fifteenth package, packed from 3.1.0) | `DataStudio [x.y.z]` (exact pin: `DataStudioWolverinePinsShellExactly`) and `WolverineFx` (`[7.0.0, 8.0.0)`: one build cannot run on two majors). Pack asserts its nuspec as the exact set, with the assets pack and no `WolverineFx.*`, JasperFx or `Microsoft.Extensions.*` line; packed at the WolverineFx floor only |

`DataStudio.Sqlite` (the SQLite module) is packed from `3.0.0-preview.6`, at the `Microsoft.Data.Sqlite.Core` floor and nowhere else, as the Postgres module is at Npgsql's: `build/Build.Sqlite.cs` resolves `--sqlite-version` (env `SQLITE_VERSION`; `floor`, `latest` or an exact version, never a range) from `DataStudioSqliteFloor` and `DataStudioSqliteLatest` (`11.0.1`, run by hand: no workflow asks for it) and passes `-p:DataStudioSqliteVersion=<resolved>` to Restore, Compile and Test, the floor included; `Pack` refuses anything but the floor (`AssertPackingAtTheSqliteFloor`, with the project's `SqlitePackOnlyAtTheSqliteFloor` as the second guard, by property and by `project.assets.json`). Its id is new, so package validation has no release to compare with: `PackageValidationBaselineVersion` is emptied in its project, as the kit's and the core's are, until the release after the first.

Everything else any of these needs (Blazor, SignalR, authorization, endpoint routing) is in the shared framework, so none pins an
ASP.NET Core patch onto its host; nor does the assets pack, three `.js` files and an MSBuild target with no `lib/`, no `ref/` and no
runtime assembly (D22); and the engines and the core, which a worker host takes alone, need no ASP.NET Core at all (hard rule 16). No
`Marten.AspNetCore`: its value is ETag'd HTTP JSON writers generic over `T`, and the studio only ever has a runtime `Type`. The Marten
module has no direct `Npgsql`, which arrives through `Weasel.Postgresql` and must not drift from it; the engine, with no Marten to bring it,
references `Npgsql` directly, and the Postgres module takes it through that reference (*Build*; *Package budget changes* 2026-11-01).
The Kafka module references no Postgres module, no engine of Postgres and no Npgsql, so a host with only Kafka gets none of them: the
nuspecs of the shell and of the five Kafka packages are asserted to name no database package, the core and the kit included (*Build*). Each floor is set by *The rule for floors* (*Package budget changes*, below), and tested and packed as *Build* says. The
Marten module compiles without the JasperFx source generator Marten bundles, so its public API is the same whichever Marten built it.

The three upper bounds are exclusive ranges in the nuspecs (`Marten [10.0.0, 11.0.0)`, `Confluent.Kafka [2.14.0, 3.0.0)`, `WolverineFx.Kafka [7.0.0, 8.0.0)`), `Pack` asserts them, and each is backed at startup, because a range only makes a restore warn (NU1608) and a host can still take a newer major: `MartenVersionGuard` (called by `AddMarten()` and `AddMartenDiagnostics()` right after `PostgresVersionGuard`; it refuses a Marten later than 10 with "Marten 11 and later need a later Data Studio."; a Marten 9 is refused earlier, at restore, by NU1605, and the binder refuses a Marten 9 assembly before any method naming a Marten type runs, so the guard has no sentence for it), `ConfluentClientGuard` (the first call of `AddKafka()`'s body) and, for Wolverine, a shape check in `WolverineClusterSource` that turns a Wolverine whose Kafka configuration is not Wolverine 7's (the three options types) into one note and no cluster (D43 holds: a note, never an exception; a Wolverine 6 is refused at restore, by NU1605, so the note is for a later Wolverine whose shape changed). Data Studio 3.0 is the line for Marten 10 and Wolverine 7 (issue 103), and 2.x for Marten 9 and Wolverine 6. No range on Npgsql, the ASP.NET Core assets or `Microsoft.Extensions.*`.

## D21

**D21 — Agent routing (revised 2026-10-31: Sonnet implements, Opus validates).** A packet goes to `studio-grunt`
(Sonnet, medium) only when it is mechanical *and* fully specified: verbatim copies and ports with listed renames, boilerplate emitted from a table in the packet,
scripted runs and artefact collection. Design-bearing packets go to `studio-implementer` (Sonnet, high), but the
design itself is not delegated: the orchestrator (Opus) writes every security, SQL, authorization and Marten-API
decision into the packet, and the implementer stops on one the packet leaves open. Final validation is Opus:
`studio-reviewer` (xhigh) reads every packet that touches `src/`, scoped to its diff, and the orchestrator reviews
authorization code itself. Agents read AGENTS.md from context (CLAUDE.md imports it), never with a fresh Read.

## Package budget changes

The dated entries are in `docs/maintainers/package-budget-changes.md`, oldest first. Each says what a package or a
floor move was, what it replaced, what was measured and its exit condition. A reference to "*Package budget changes*
<date>" names an entry there. Hard rule 1's decision is a new entry in that file, and so is every floor or
latest-tested move; read a package's entries before changing its row. What they settled:

- **Marten's floor is 10.0.0 since 2026-12-12 (10.0.0-rc.6 from 2026-12-07, 10.0.0-rc.5 from 2026-12-06, 10.0.0-rc.4 from 2026-12-01, 10.0.0-rc.3 from 2026-11-28, Data Studio 3.0; it was 9.57.0 from 2026-11-03).** 9.57.0 fixes JasperFx/marten#5797 (compacting a stream that folds to null replaced its whole history with an empty
  snapshot), which the studio's `CompactStreams` exposed on every host below it; every run-time light-up from 9.31 to 9.53
  became unconditional. History, all recorded in the entries: the 9.39.0 security floor (GHSA-q4xm-rhx9-xjm4 and
  GHSA-frqq-p5g3-8jq5, 2026-10-15), the code's own need of 9.31.0 (2026-09-19), and the walls below that
  (GHSA-rfx3-98h7-v3xp up to 9.12.0, `ShardFailure` from 9.20.0, `ShardName.HighWaterMarkFor` from 9.22.4, the
  generator's dispatcher from 9.24.0 and the extended progression columns from 9.31.0). Each latest-tested bump's entry
  records every behavioural difference and every light-up.
- **The Postgres module's Npgsql floor is 9.0.4**, re-measured under *The rule for floors* on 2026-12-03. Npgsql 8 fails the
  engine's reading of the connection settings, which follows Npgsql 9's defaults and environment variables; 9.0.0 and 9.0.1
  break `SSL Mode=VerifyFull`, the studio's own TLS remedy (npgsql/npgsql#5942); 9.0.2 and 9.0.3 can loop without end when a
  client-side timeout breaks a connection while a reader skips what it did not read (npgsql/npgsql#6160), and every statement
  of the studio has that timeout. A Marten host is never moved off Marten's own (`NpgsqlVersionTests`). It was 8.0.3
  (2026-10-26, PS-7: 7.x has no pool instruments, and 8.0.0–8.0.2 carry CVE-2024-32655), and 9.0.4 from 2026-11-03 as the
  Npgsql Marten 9.57.0 references.
- **The JasperFx source generator is removed from the Marten module's compilation by a target**, because `ExcludeAssets`
  does nothing for analyzers in SDK 10.0.402 (2026-10-15).
- **The assets pack is the shell's** (2026-11-17). `Microsoft.AspNetCore.App.Internal.Assets` moved from the Postgres module to the
  shell, which is where `blazor.web.js` is used, and the seven packages took their 2.0 ids. No package was added or removed and no
  version moved; every nuspec that listed the pack still does.
- **The rule for floors, since 2026-12-03 (the owner).** A floor is the lowest version that works correctly and has no
  known security issue. It rises when a version below it has a bug the studio hits (Marten 9.57.0, #5797), lacks a member
  the studio needs (Dekaf 1.31.0's public views, Dekaf 1.34.0's `MaxDecompressedBatchBytes` and `ClientStateListener`), or carries a published advisory, which makes restore at it fail
  (`NU1901`-`NU1904`; the 9.39.0 and 8.0.3 floors). A dependency raises it naturally: where a package the studio takes asks
  for a higher version of one the studio also references, that minimum is the floor of the package that takes it, and it is
  respected, never pinned under (`NU1109`, `NU1605`). A newer release alone moves no floor, with one exception: a release
  candidate gives way to the next one the owner takes, since a superseded candidate is not fixed, and 3.0.0 moves each to
  its stable release, the lowest a stable package may depend on (`NU5104`). It replaces the rule of 2026-11-03, under
  which floors followed the latest releases (the user, 2026-11-02). Say which reason in a new entry. Keep a Marten host on Marten's own Npgsql (`NpgsqlVersionTests`). Bump a latest-tested version in
  a pull request of its own, with the suites it covers green at it; between releases it equals the floor, and the
  `RuntimeFeature` table is empty until a bump past the floor puts a feature in it.

**Held deliberately, and not stale.**

- `xunit.v3` / `xunit.runner.visualstudio` stay at **3.2.2 / 3.1.5** because xunit.v3 4.0.0 drops
  VSTest-mode support, which is not incidental to Fallout's `ITest` — it *is* the interface. `ITest`
  passes `logger trx;LogFileName=`, probes each test project for a `GitHubActionsTestLogger` reference
  before adding `logger GitHubActions`, and parses the resulting TRX against the VSTest `TeamTest/2010`
  schema. Taking 4.x would silently degrade CI reporting to "the run passed or it did not". *Exit:* when
  Fallout's `ITest` speaks Microsoft.Testing.Platform natively.
- `Verify.XunitV3` stays at **32.0.0** because 33.x depends on `xunit.v3.extensibility.core` 4.0.1; 32.0.0
  is the last release that depends on 3.2.2. Moving it forward silently forces xunit.v3 4.x and breaks the
  line above. *Exit:* the same one.
- `Fallout.Common` / `Fallout.Components` (and the `fallout.globaltool` CLI) follow the *stable* channel, **10.5.1** since
  2026-12-23, never 11.0.x, which is the *edge* channel and sorts higher only as a versioning artifact — see *Build*.
  A new stable release is taken when it ships.
- `YamlDotNet` is pinned at **18.1.2** in `build/_build.csproj` (2026-12-23), the one pin there besides Fallout: Fallout 10.5.1 brings
  16.3.0, which has GHSA-r5w3-c3gf-w53h. *Exit:* a stable Fallout that asks for 18.1.2 or later.
- `NuGet.Frameworks` **is no longer pinned** (2026-11-12). Fallout evaluates project files in-process (`ITest` asks each test
  project whether it references `GitHubActionsTestLogger`), which runs the installed SDK's own targets inside the Fallout
  process; those targets bind `NuGet.Frameworks` by strong name, and SDK 10.0.4xx wants 7.9.0.0. Fallout 10.4.0 brought 6.14.3
  through `NuGet.Packaging`, which shadowed the SDK's copy and made every `Test` run die in
  `[MSBuild]::GetTargetFrameworkIdentifier(net10.0)`, so `build/` pinned 7.9.0 forward. Fallout 10.5.0 brings `NuGet.Packaging`
  and `NuGet.Frameworks` 7.9.0 itself, which was the pin's exit. If a later SDK wants a newer `NuGet.Frameworks` than Fallout
  brings, the same failure returns, and the fix is the same forward pin.

The trusted-publishing exchange uses `Fallout.Common.Utilities.Net` (`CreateRequest`,
`WithBearerAuthentication`, `WithJsonContent`, `GetResponse`, `AssertResponse`, `GetBodyAsJsonObject`),
which arrives with `Fallout.Common` — no new `PackageReference` anywhere.

## Build

**Follow the stable channel (10.x), and 11.0.x is not an upgrade.** Fallout runs two channels: `11.0.x` is *edge* and
`10.x` is *stable* (10.5.1 since 2026-12-23), which is newer and a feature superset despite sorting lower. The edge CLI ships under
a different package id (`Fallout.Cli`), which is why `fallout.globaltool` has no 11.x and nothing is
behind. Moving `build/` to 11.0.x would fail to compile — `GitHubActionsAttribute.Env`, which `NUGET_USER`
depends on, does not exist there — and would regenerate the workflows backwards to older action versions.
Do not "update" to it; move to a new stable release when one ships.

**The solution is `data-studio.slnx`, and `Test` runs its test projects as shards.** Without `--shard`, `ITest.TestProjects` is every project of it
that matches `*.Tests`, the twelve test projects, with no filter: that is `publish.yml`'s run and a local `.\build.ps1 Test`. With `--shard <name>` it is
that shard's projects, each with the shard's VSTest filter. The one table of shards is `build/TestShards.cs`: `fast` (the eight suites that need no
Docker), `marten-health`, `marten-browser` and `marten-rest`, `postgres-query` and `postgres-rest`, `kafka-wire` and `kafka-rest`, and `wolverine` (every integration suite but Wolverine's split by namespace: Marten in three, because its `Browser` namespace disables parallelization and ran alone for the last third of the longest job).
That file holds the pure functions over the table too (`ComputeTestPlan`, the filters, `Validate`) and uses nothing of Fallout, so that `DataStudio.Marten.Tests` compiles it and tests it (`TestShardPlanTests`); the build's own half is `build/Build.Shards.cs`.
A namespace entry is the filter `FullyQualifiedName~<namespace>.`, and the *rest* entry of a split project is computed, never written: the negation of every namespace
entry the table has for that project, so the split is exhaustive by construction. One pure function, `ComputeTestPlan`, turns the table into what a run
executes, and `ITest.TestProjects`, the per-project filter, `NpgsqlPass`, `Browsers`, `TestPlan` and the workflow generator all read it. `OnBuildInitialized`
validates the table on every run, shard or not (every solution test project is in it, a project is whole in one shard or split with exactly one rest entry, the names are
unique and lower-case, no namespace of a project lies inside another of the same project, and a `--shard` that is not in the table fails and lists the names). Because `dotnet test --filter` exits 0 when nothing matches, after the run
every project of the plan must have written a TRX with at least one result of any outcome, or the run fails naming the shard, the project and the filter. `NpgsqlPass`
tests only the shard's projects of `data-studio-postgres.slnf`, with the shard's filter, and is skipped whole for a shard with none; `Browsers` installs Chromium
only for a plan that holds a project referencing `Microsoft.Playwright`, from that project's script, and without `--with-deps`. `.\build.ps1 TestPlan` prints the plan
(`--shard` limits it to one shard) and runs nothing, which is how it is checked without Docker. `build.yml` and `marten-latest.yml` are `ShardedGitHubActions`: one job per
shard of the table, side by side, each `dotnet fallout Test --shard <name>` with its own artifact (`test-results-<name>`) and `timeout-minutes: 45`;
`build.yml` has one more, `pack` (the attribute's `TargetJobs`), which runs `dotnet fallout Pack`. That job has no cache step: every job of a workflow has one cache key, the first to finish on a miss saves it, and
`pack`, which restores no test project, would nearly always be first and leave every shard a cache without its test packages and Chromium.
`WorkflowGenerationTests` requires the table's names, its own pinned list and `build.yml`'s job ids (but for `pack`) to be equal, and compares each CI workflow's jobs with the generator's own answer (`VersionSwitches.ShardsWithWork` over the workflow's `env:`).

**The latest leg runs only what differs from the floor run.** A test project sees other packages in `marten-latest.yml` only if a version that run moves reaches it.
`build/VersionSwitches.cs` (pure, like `TestShards.cs`, and compiled into `DataStudio.Marten.Tests`, which pins the reach of the twelve test projects and checks it against each project's `project.assets.json`: `VersionSwitchReachTests`) holds the six version switches as one table (Marten, Confluent, Dekaf, Sqlite, Wolverine and Npgsql: the variable Fallout binds, the two
`Directory.Packages.props` properties and the package each moves); a switch is *moved* when the version a run resolved is not its floor. The first five reach a test
project when the project's transitive `ProjectReference` closure holds a project file with a direct `PackageReference` to the switch's package, derived from the project
files as text (every `ItemGroup`, whatever its `Condition`) and never written by hand; Npgsql reaches the test projects of `data-studio-postgres.slnf`, in the Npgsql pass only.
`--skip-floor-identical` (env `SKIP_FLOOR_IDENTICAL`) makes `ComputeTestPlan` drop a project's whole-solution pass unless a moved switch reaches it (the Npgsql pass is
unchanged), logging each project it left out; without the flag every plan is the one above. The flag applies only when some switch is moved (Npgsql counts): a run
that moves nothing is the floor run, runs everything and warns, and a workflow whose `Env` moves nothing has every shard. When something is moved and a shard (or the run) has
nothing a moved switch reaches, `OnBuildInitialized` refuses it, naming the shard and the versions: never a green run that ran nothing. Restore and Compile still run in every job. `marten-latest.yml` sets the
flag, and its jobs are generated by the same functions from its own `Env` and `Directory.Packages.props`: a shard with nothing to run has no job, so while
`DataStudioMartenLatest` equals `DataStudioMartenFloor` there is no Marten job, and a bump that moves it adds the jobs at the next build run (commit the regenerated file with the bump, hard rule 2: only
`WorkflowGenerationTests` fails a stale workflow, and it pins that list against `Directory.Packages.props`).

**The Marten version is `Directory.Packages.props`'s, and the build only chooses between two.**
`DataStudioMartenFloor` (what the package depends on) and `DataStudioMartenLatest` (the newest 10.x CI
tests, an exact version) are defined there once; `Marten`'s `PackageVersion` reads
`$(DataStudioMartenVersion)`, which defaults to the floor. `build/Build.Marten.cs` resolves
`--marten-version` (env `MARTEN_VERSION`) — `floor`, the default; `latest`; or an exact version such as
`9.57.0`, never a range — in `OnBuildInitialized`, and passes the result as
`-p:DataStudioMartenVersion=` to Restore, Compile and Test, the floor included, so an environment
variable of that name cannot change what a run tests. Without Fallout, `dotnet test …
-p:DataStudioMartenVersion=9.57.0` does the same. **`Pack` packs at the floor and refuses anything
else**, twice: the Fallout target asserts it, and `DataStudio.Marten.csproj` fails a bare `dotnet pack` before
the nuspec is written unless both `DataStudioMartenVersion` is the floor *and* `project.assets.json`
holds the `"Marten/<floor>"` library — because NuGet writes the dependency range from the assets file,
so `dotnet test … -p:DataStudioMartenVersion=9.57.0` followed by `dotnet pack --no-restore` would
otherwise pass a property check and still ship `Marten >= 9.57.0`. A missing assets file is a refusal,
not a pass (a package packed at a newer Marten would raise every host's floor). To bump the
latest-tested version: change `DataStudioMartenLatest`, run the suites with `--marten-version latest`,
and fix or record every difference in the same pull request. Read the release's "Action needed after upgrading" notes,
and turn each that leaves state a host may still carry into a health check or a page note (E09 is the first, from Marten
9.57.0). Raising the floor is a *Package budget changes* entry, never a side effect.

**The Postgres module's Npgsql is `Directory.Packages.props`'s too, and anything but its floor gets a pass of its own.**
`DataStudioNpgsqlFloor` (9.0.4, what the Postgres packages depend on; never above the Npgsql that Marten's
own packages already require at the Marten floor, which `NpgsqlVersionTests` reads from the Marten module's restore) and
`DataStudioNpgsqlLatest` (11.0.0) are defined there once, and the `Npgsql` row reads `$(DataStudioNpgsqlVersion)`
only for a project that sets `DataStudioPostgresPinsNpgsql`. `build/Build.Npgsql.cs` resolves `--npgsql-version` (env
`NPGSQL_VERSION`) - `floor`, the default; `latest`; or an exact version - but the whole-solution Restore, Compile and
Test always get `-p:DataStudioNpgsqlVersion=<floor>`: handed to the solution, a higher Npgsql reaches the Marten module
and its tests through the `ProjectReference` with no diagnostic (PS-0), and the Marten module on Npgsql 10 is not a tested
combination. Anything but the floor adds `NpgsqlPass`, which `Test` triggers: a separate restore, build and test over
`data-studio-postgres.slnf`, which holds exactly the projects that set the property and the shell they reference (which has
no Npgsql to pin), and reaches nothing outside itself (`PostgresSolutionFilterTests`); each test project's TRX is `<project>.npgsql-<version>.trx`, beside the floor
pass's; the pass also sets `DataStudioExtensionsVersion` to `DataStudioExtensionsLatest` (11.0.1), because Npgsql 11's net10.0 asset asks for 11.0.0 of that `Microsoft.Extensions.*`, and 11.0.0's `System.Text.Json` has CVE-2026-128145. `marten-latest.yml` sets `MARTEN_VERSION: latest` and `NPGSQL_VERSION: latest`, so one workflow runs both
latest legs. Without Fallout: `dotnet test data-studio-postgres.slnf -p:DataStudioNpgsqlVersion=11.0.0 -p:DataStudioExtensionsVersion=11.0.1` - never the
`.slnx`. A project that sets `DataStudioPostgresPinsNpgsql` goes into `data-studio-postgres.slnf` in the same pull request.

**The Kafka module's Confluent.Kafka and Dekaf are `Directory.Packages.props`'s too, and need no pass of their own.**
`DataStudioConfluentFloor` (2.14.0, what `DataStudio.Kafka.Confluent` depends on: the version WolverineFx.Kafka 6.61 pins, so a Wolverine
host is never raised) and `DataStudioConfluentLatest` (2.16.0) are defined there once, and the unconditional
`Confluent.Kafka` row reads `$(DataStudioConfluentVersion)`. `build/Build.Confluent.cs` resolves `--confluent-version` (env
`CONFLUENT_VERSION`) - `floor`, the default; `latest`; or an exact version, never a range - and passes
`-p:DataStudioConfluentVersion=<resolved>` to Restore, Compile and Test, the floor included, so an environment variable of
that name cannot change what a run tests. Unlike Npgsql's, the property may go to the whole solution: only the Kafka
projects reference the package, so the database modules never read it, and there is no second pass. `Pack`
refuses anything but the floor (this is the guard that keeps a latest-leg pack from raising a Wolverine host). `marten-latest.yml` sets `CONFLUENT_VERSION: latest` beside `MARTEN_VERSION` and `NPGSQL_VERSION`, so
one workflow runs all three latest legs; `build.yml` and `publish.yml` set none of them. Without Fallout: `dotnet test
tests/DataStudio.Kafka.Tests -p:DataStudioConfluentVersion=2.16.0`.

The Dekaf driver's Dekaf is resolved the same way: `DataStudioDekafFloor` (`1.34.0`: what `DataStudio.Kafka.Dekaf` depends on and is packed at) and `DataStudioDekafLatest` (`1.35.0`) are defined once, `build/Build.Dekaf.cs` resolves `--dekaf-version` (env `DEKAF_VERSION`; `floor`, `latest` or an exact version, never a range) and passes `-p:DataStudioDekafVersion=<resolved>` to Restore, Compile and Test, the floor included. The difference from Confluent's: the Dekaf rows are conditional (only the driver project, `DataStudioKafkaDekafDriver`, sees them: an unconditional row would write Dekaf into the Wolverine adapter's nuspec), and the packed nuspec carries a minimum, not a range; the property goes to the whole solution all the same, so an environment variable of that name cannot quietly change a run. `Pack` refuses anything but the floor (`AssertPackingAtTheDekafFloor`, with the driver project's `KafkaDekafPackOnlyAtTheDekafFloor` as the second guard). `marten-latest.yml` sets `DEKAF_VERSION: latest` beside the other three, so the Kafka suites run at the newest Dekaf too, which is the tripwire for a setting the driver has not classified (Dekaf 1.31.0's `Proxy`). Without Fallout: `dotnet test tests/DataStudio.Kafka.Tests -p:DataStudioDekafVersion=1.35.0`.

The Wolverine module's WolverineFx is resolved the same way: `DataStudioWolverineFloor` (`7.0.0`: what `DataStudio.Wolverine` depends on and is packed at) and `DataStudioWolverineLatest` (`7.2.0`) are defined once, `build/Build.Wolverine.cs` resolves `--wolverine-version` (env `WOLVERINE_VERSION`; `floor`, `latest` or an exact version, never a range) and passes `-p:DataStudioWolverineVersion=<resolved>` to Restore, Compile and Test, the floor included. The rows are conditional (only the projects that set `DataStudioWolverinePinsWolverine` - the module, its two test projects and its sample - see them: an unconditional `WolverineFx` row would write Wolverine into the nuspec of the Kafka adapter, which takes it through `WolverineFx.Kafka`), and four move together: `WolverineFx`, `WolverineFx.Postgresql`, `WolverineFx.Marten` and `WolverineFx.RuntimeCompilation` (the Kafka sample's own row stays at `7.0.0`). `WolverineFx.Marten` asks for a Marten above the Marten module's floor (10.0.1 at Wolverine 7.0.0, 10.3.1 and Weasel 10.2.0 at 7.2.0), so the live suite and the sample raise `DataStudioMartenVersion` to `DataStudioWolverineMartenMinimum` (`DataStudioWolverineMartenFloor` 10.0.1, or `DataStudioWolverineMartenLatest` 10.3.1 while the restored Wolverine is the latest tested), only when it is lower, and nowhere else. The switch reaches the Wolverine fast suite and the `wolverine` shard (`VersionSwitchReachTests`), `marten-latest.yml` sets `WOLVERINE_VERSION: latest`, and `Pack` refuses anything but the floor, with `WolverinePackOnlyAtTheWolverineFloor` in the module's project as the second guard for a bare `dotnet pack`.

**Fifteen packages, one version.** `Pack` packs `src/DataStudio.Database.Core`, then `src/DataStudio.Postgres.Diagnostics`, then
`src/DataStudio` (the shell), then `src/DataStudio.Database` (the kit), then `src/DataStudio.Postgres`, then `src/DataStudio.JasperFx` (the store kit, which needs the shell, the core and the database kit), then `src/DataStudio.Marten` (which needs the Postgres module and the store kit), then `src/DataStudio.Sqlite`, then `src/DataStudio.Fisher` (which needs the shell, the core, the database kit, the SQLite module and the store kit, each pinned exactly, and Fisher at its range), then `src/DataStudio.Kafka.Core`, then
`src/DataStudio.Kafka.Confluent`, then `src/DataStudio.Kafka.Dekaf`, then `src/DataStudio.Kafka`, then `src/DataStudio.Kafka.Wolverine`, then `src/DataStudio.Wolverine` (which needs the shell only, and nothing needs it), one after the other, all at the CHANGELOG version and all at the floors - it refuses a `--marten-version`, `--npgsql-version`, `--sqlite-version`, `--confluent-version`, `--dekaf-version` or `--wolverine-version` that is not the floor, and each
csproj refuses a bare `dotnet pack` off its floor, by property and by `project.assets.json` (the engine and the Postgres module for
Npgsql, the Marten module for Marten, the SQLite module for Microsoft.Data.Sqlite.Core, `DataStudio.Kafka.Confluent` for Confluent.Kafka, `DataStudio.Kafka.Dekaf` for Dekaf and `DataStudio.Wolverine` for WolverineFx) - and then asserts all fifteen nuspecs, each
dependency at exactly the range NuGet wrote:

| Package | Depends on, exactly | Floors written by pinning |
|---|---|---|
| `DataStudio.JasperFx` | `DataStudio [<version>]`, `DataStudio.Database.Core [<version>]`, `DataStudio.Database [<version>]` | `JasperFx.Events <floor>` (a minimum) and the assets pack (through the shell); no store library (Marten, Fisher), no Weasel, no driver, no Kafka client and no other module |
| `DataStudio.Marten` | `DataStudio.Postgres [<version>]`, `DataStudio.JasperFx [<version>]` | `Marten <floor>`, `Microsoft.AspNetCore.App.Internal.Assets`; not the engine, which a host gets through the Postgres module's pin |
| `DataStudio.Postgres` | `DataStudio.Postgres.Diagnostics [<version>]`, `DataStudio.Database [<version>]`, `DataStudio [<version>]` | `Npgsql <floor>` (it references Npgsql itself no longer, but sets `DataStudioPostgresPinsNpgsql`, so the central row pins the Npgsql that arrives through the engine and NuGet writes that pinned transitive package into the nuspec), `Microsoft.AspNetCore.App.Internal.Assets`; and nothing of the Marten family |
| `DataStudio` | nothing of the family | `Microsoft.AspNetCore.App.Internal.Assets`, its one declared dependency; no driver, no Marten, no Kafka client |
| `DataStudio.Database.Core` | nothing of the family | `Microsoft.Extensions.Logging.Abstractions` at its central floor and, as CPM's transitive pinning, the `DependencyInjection.Abstractions` it depends on; no ASP.NET Core package, no driver and no project of the family |
| `DataStudio.Database` | `DataStudio [<version>]`, `DataStudio.Database.Core [<version>]` | the assets pack (through the shell); no driver, no store library, no Kafka client and no other module |
| `DataStudio.Sqlite` | `DataStudio [<version>]`, `DataStudio.Database.Core [<version>]`, `DataStudio.Database [<version>]` | `Microsoft.Data.Sqlite.Core <floor>` (a minimum) and the assets pack (through the shell); no `Microsoft.Data.Sqlite`, no `SQLitePCLRaw` bundle, no Npgsql and no part of the Marten family |
| `DataStudio.Postgres.Diagnostics` | `DataStudio.Database.Core [<version>]` | `Npgsql <floor>` and the four `Microsoft.Extensions.*` abstractions at their central rows; no ASP.NET Core package and no part of the Marten family |
| `DataStudio.Kafka.Core` | nothing of the family | the three abstractions at `10.0.0`; no Kafka client and no ASP.NET Core |
| `DataStudio.Kafka.Confluent` | `DataStudio.Kafka.Core [<version>]` | `Confluent.Kafka` at `[<floor>, 3.0.0)` and the three abstractions at `10.0.0` (CPM's transitive pinning); no shell and no ASP.NET Core |
| `DataStudio.Kafka.Dekaf` | `DataStudio.Kafka.Core [<version>]` | `Dekaf` and `Dekaf.Compression.Lz4`, `.Zstd` and `.Snappy` at `<floor>` (a minimum) and the three abstractions at `10.0.16` (its own rows, CPM's transitive pinning); no shell, no Confluent and no ASP.NET Core |
| `DataStudio.Kafka` | `DataStudio [<version>]`, `DataStudio.Kafka.Core [<version>]` | the assets pack (through the shell); no driver and no Kafka client |
| `DataStudio.Kafka.Wolverine` | `DataStudio.Kafka.Core [<version>]` | `WolverineFx.Kafka <floor>`, and the rest of CPM's transitive pinning: the three abstractions at `10.0.15` (its own rows) and `Microsoft.Extensions.Hosting` at `10.0.0`; no Dekaf and no Confluent.Kafka |

A last assertion, with a sentence a maintainer reads when the Kafka module grows a database dependency: the shell's nuspec and the Kafka
nuspecs (the driver's included) name no `DataStudio.Postgres`, `DataStudio.Postgres.Diagnostics`, `DataStudio.Database.Core`, `DataStudio.Database`, `DataStudio.JasperFx`, `DataStudio.Marten`, `DataStudio.Sqlite`, `Npgsql`, `Marten`, `JasperFx`, `Weasel`, `Microsoft.Data.Sqlite` or `SQLitePCLRaw`, so a host with
only Kafka restores none of them (`KafkaOnlyHostTests` holds the same line on the built output).

Each exact range is a target that brackets NuGet-private item metadata: `DataStudioMartenPinsPostgresExactly` and `DataStudioMartenPinsStoreKitExactly` in `DataStudio.Marten.csproj`; `DataStudioStoreKitPinsShellExactly`, `DataStudioStoreKitPinsCoreExactly` and `DataStudioStoreKitPinsDatabaseKitExactly` in `DataStudio.JasperFx.csproj`;
`DataStudioPostgresPinsDiagnosticsExactly`, `DataStudioPostgresPinsDatabaseKitExactly` and `DataStudioPostgresPinsShellExactly` in `DataStudio.Postgres.csproj`;
`DataStudioDatabasePinsShellExactly` and `DataStudioDatabasePinsCoreExactly` in `DataStudio.Database.csproj`; `DataStudioSqlitePinsShellExactly`, `DataStudioSqlitePinsCoreExactly` and `DataStudioSqlitePinsDatabaseKitExactly` in `DataStudio.Sqlite.csproj`; `DataStudioPostgresDiagnosticsPinsDatabaseCoreExactly` in `DataStudio.Postgres.Diagnostics.csproj`;
`DataStudioKafkaPinsFamilyExactly` in `DataStudio.Kafka.csproj`; `DataStudioKafkaConfluentPinsCoreExactly` and `DataStudioKafkaDekafPinsCoreExactly` in the two drivers' projects; `DataStudioKafkaWolverinePinsCoreExactly` in `DataStudio.Kafka.Wolverine.csproj`
(the last ones take each range from the referenced project's `PackageVersion`). The nuspec assertion is what turns a NuGet that renamed
it into a red build rather than a shipped `>=`. NuGet enforces a pin everywhere but one place: with
`CentralPackageTransitivePinningEnabled` and a central `PackageVersion` for the pinned package at another version, the SDK
drops it from the graph without a warning (PS-0; NuGet/Home#14698). So `AddMarten` first runs
`PostgresVersionGuard` (D30), which throws an `InvalidOperationException` naming the central pin when the Postgres module,
the engine, the shell, the core or the kit is missing or its informational version (before the `+`) differs, and `AddPostgres`
first runs `PostgresDiagnosticsVersionGuard`, which does the same for the engine, the shell, the core and the kit - but only for a newer assembly or
another commit of the same version: `AddPostgres`'s parameter types derive from an engine type and name the shell's builder, so a missing or older
engine or shell fails in the loader when it is first called, with a `FileNotFoundException` that names the assembly and the version
(measured 2026-11-01). `AddKafka` first runs `KafkaCoreVersionGuard` (shell and engine), and `UseWolverineKafka` runs
`KafkaWolverineVersionGuard` (the engine). `AddPostgresDiagnostics` and every other public entry point of the engine run `DatabaseCoreVersionGuard` first, which
checks the core (the one package below the engine); the core itself needs none.

**One version, a prerelease of it included.** The version is one number from one file, CHANGELOG.md, and all fifteen packages take it as it
stands: no project sets a `PackageVersion` or an `InformationalVersion` of its own (`Version` is a global property that `Pack` passes, so
the projects read it and never set it; `AssemblyVersion` and `FileVersion` stay numeric), and `PackReadinessTests` holds that none does and that
no label exists. A prerelease of the family is the same: the CHANGELOG's header carries the suffix (`# 2.0.0-beta.1`), `ReleaseNotesParser` and
`SemVersion` accept it, and `Pack` names the fifteen files `<id>.2.0.0-beta.1.nupkg` and writes `[2.0.0-beta.1]` into every exact pin.
`Directory.Build.props`' `VersionPrefix` stays the numeric `2.0.0` (the fallback of a plain `dotnet build`; `VersionFallbackTests` compares it with the
CHANGELOG's top version without the suffix), so the suffix lives only in the CHANGELOG. `ICreateGitHubRelease.Prerelease` is true for any
version with a hyphen, so the GitHub Release of a beta is marked a prerelease, and the release body is the section's bullets as for any release.
The version guards compare informational versions up to the `+`, so the suffix is part of what must match:
`KafkaWolverineVersionGuard` compares the adapter with `DataStudio.Kafka.Core`, and `KafkaCoreVersionGuard` compares the shell and
`DataStudio.Kafka.Core` with the Kafka module's own. Package validation runs on all fifteen against the last release (below). The documentation of a
beta said so in marked places (the README's note and install lines, the package READMEs' and the Kafka and database pages' install lines, the notes of `docs/upgrading.md` and `docs/stability.md`, and `SECURITY.md`'s 1.3.x row), each carrying an HTML comment that one `git grep` found; 2.0.0 removed what each marked. A later prerelease marks its places the same way: in prose and tables an HTML comment, and for a command block the comment on the line directly above its fence, because inside the fence it would be shown and a `#` comment after a command breaks it when pasted into `cmd.exe`. 3.0's previews marked theirs the same way, with a comment that one `git grep` found; 3.0.0 removed what each marked.

`build/_build.csproj` restores with no warnings. Fallout 10.4.0 brought `System.Security.Cryptography.Xml` and `.Pkcs` 10.0.10
(NU1902/NU1903: GHSA-2fmv-rv2c-59x7, GHSA-846f-f764-76mx, GHSA-7hqp-7c5m-4vq6, GHSA-c399-9853-6jmj, GHSA-r955-8q5j-3h83);
10.5.0 brings 10.0.13, where all five are fixed, so neither needs a pin (*Package budget changes* 2026-11-12). `YamlDotNet` does
(2026-12-23).

The build needs at least one commit: `IHasGitRepository` injects `GitRepository` from the working tree and
fails with `Could not find commit information` on an empty repository.

## Release engineering

A release is cut by pushing a `v*.*.*` tag, which starts **two independent workflows**: `publish.yml`
(nuget.org) and `release.yml` (the GitHub Release). Neither depends on the other, deliberately — a
nuget.org outage must not hold up the release notes, and a release-API hiccup must not hold up the package.

They are separate files because of what each is allowed to hold. A nuget.org trusted publishing policy is
scoped by repository plus workflow **file name** (plus environment), and the nuget.org UI offers no branch
or tag filter — so whichever file the policy names can mint a publishing key on *every* run of that file.
`publish.yml` therefore runs only on a `v*.*.*` tag and holds `id-token: write` with `contents: read`;
`release.yml` holds `contents: write` and `GITHUB_TOKEN` and is not the file the policy names. **The one
workflow that can mint a key must not also hold repository write.** `WorkflowGenerationTests` asserts both
halves, in both directions.

`build.yml` and `marten-latest.yml` — every push and pull request to `main`, at the Marten floor and at
the latest-tested Marten — cannot mint anything, because neither is the file in the policy; both hold
`contents: read` and nothing else, and `WorkflowGenerationTests` asserts that no workflow but `publish.yml`
so much as mentions `id-token`. `build.yml` packs, to check what only `Pack` checks before a tag exists (*Package
validation*, the nuspecs' pins), and keeps none of the packages: `publish.yml` packs the ones it pushes itself.
`marten-latest.yml` never packs, because `Pack` packs at the floors and refuses any other Marten.

`CHANGELOG.md` stays the version authority here too. `CreateGitHubRelease` and `Publish` both refuse unless
`GITHUB_REF_NAME` equals `v{version parsed from CHANGELOG.md}`. To release: land the changelog entry first,
then tag that commit.

**Package validation.** Each shipped project has `EnablePackageValidation`, and `PackageValidationBaselineVersion` names the release the
packages are compared with at `Pack`: `Pack` restores that version of each package from nuget.org and fails on a breaking change to the
public surface (a removed or changed member, an interface member without a default body). `build.yml`'s `pack` job runs it on every push and pull request. `Directory.Build.props`' element is the same
for every package that had a release, and the pull request that lands a release's CHANGELOG section moves it to the release before it, so the next release is
compared with the last one shipped (2.0.0 had none: its ids were new, and restore refuses a baseline it cannot find, NU1101). A
deliberate break, which `docs/stability.md` lets a release of any size make (3.2.0 removed public members), is suppressed in the
project's `CompatibilitySuppressions.xml`, a reviewed file like a Verify baseline. A change to a Razor
component's members is not a break: components are public only because Razor makes them so, and no baseline lists them
(D20, `docs/stability.md`). Package validation still reports one, so suppress it in the project's
`CompatibilitySuppressions.xml` (generate it with `-p:ApiCompatGenerateSuppressionFile=true`, then make it LF without a
BOM and say why in its comment), reviewed the same way; a suppression that is no longer needed fails `Pack` (the SDK's default,
`ApiCompatPermitUnnecessarySuppressions` unset), so it goes when the baseline moves past it: the Postgres and the Marten modules' files, for the Razor components that moved into the database kit and
the store kit in 3.0.0-preview.6, went when the baseline moved to `3.0.0-preview.6`, and 3.0's break against 2.0.2 was suppressed until the baseline moved
to `3.0.0-preview.1`; the shell's, the database kit's, the Postgres module's and the store kit's, for the Razor components the 3.0 page-anatomy work removed or reshaped after `3.0.0-preview.9`, went when the baseline moved to `3.0.0`. The shell's, for `JsonRawView.ShowJsonbNote`, a parameter no caller set that 3.1.1 removed when the raw view stopped saying Postgres's jsonb sentence to every caller that gave no `StorageNote` (#259), went when the baseline moved to `3.1.1`. The Marten and the Fisher modules' and the store kit's, for what 3.2.0 removed with the Projections page's controls, went when the baseline moved to `3.2.0`, and those three and the Wolverine module's, for what 3.3.0 removed, when it moved to `3.3.0`.

The GitHub Release carries **no assets** (`ICreateGitHubRelease.AssetFiles => []`). All fifteen packages are consumed
by `PackageReference`; there is nothing a user could usefully download, and attaching a copy of a .nupkg
would only invite installing a file that never went through the trusted-publishing path. The release body
is written by `Build.WriteReleaseNotes` into `artifacts/release-notes.md`: `ICreateGitHubRelease` composes
bodies with `ChangelogTasks.ExtractChangelogSectionNotes`, which only recognises `## ` headings and ends a
section at the first non-bullet line, so pointed straight at our `#`-headed, wrap-bulleted CHANGELOG.md it
returns nothing and the release ships empty. Keep changelog entries as `- ` bullets with wrapped
continuation lines and this keeps working.

`Prerelease` follows the version string (`Version.Contains('-')`), so `0.1.0-rc.1` publishes as a
prerelease and never displaces a latest stable release.

### The NuGet leg

One Ubuntu job runs `dotnet fallout Compile Test Pack Publish` with
`permissions: { contents: read, id-token: write }`, `environment: nuget` and `env: NUGET_USER: lahma`.
One job, not several: more jobs would mean more OIDC exchanges racing the one-key-per-30-s rate limit. No
`paths:` filter: a path filter alongside `tags:` evaluates over the tag commit's diff and can silently skip
the release run.

`Publish` is `.OnlyWhenDynamic(() => ShouldPublish())` and refuses in ordered steps: a non-tag invocation is
a logged *skip* (there is no feed for untagged builds), and once past that gate it asserts, in order, that it is on
GitHub Actions, that `NUGET_USER` is set, and that `GITHUB_REF_NAME` matches the changelog version. Only
then does it mint the key, immediately before pushing — the key lives 15–60 minutes and one OIDC token
mints exactly one key. Before it mints the key, it asserts that `artifacts/packages` holds exactly
`DataStudio.Database.Core.<version>.nupkg`, `DataStudio.Postgres.Diagnostics.<version>.nupkg`, `DataStudio.<version>.nupkg`, `DataStudio.Database.<version>.nupkg`,
`DataStudio.Postgres.<version>.nupkg`, `DataStudio.JasperFx.<version>.nupkg`, `DataStudio.Marten.<version>.nupkg`, `DataStudio.Sqlite.<version>.nupkg`,
`DataStudio.Fisher.<version>.nupkg`, `DataStudio.Kafka.Core.<version>.nupkg`, `DataStudio.Kafka.Confluent.<version>.nupkg`,
`DataStudio.Kafka.Dekaf.<version>.nupkg`, `DataStudio.Kafka.<version>.nupkg`, `DataStudio.Kafka.Wolverine.<version>.nupkg` and `DataStudio.Wolverine.<version>.nupkg` (the fifteen of `ReleasePackages`), and it
pushes them with that one key one at a time in that order (the core first, `DataStudio.Wolverine` last, after the shell it needs), the first failure ending
the run, so a push that fails never lets a package that depends on exactly it reach nuget.org. `--skip-duplicate` keeps a re-run after a
partial failure safe. nuget.org still validates and indexes each package on its own, so for a few minutes after a release
`DataStudio.Postgres.Diagnostics` can be listed while its `DataStudio.Database.Core` is not, `DataStudio.Database` while its `DataStudio` or `DataStudio.Database.Core` is not,
`DataStudio.Postgres` while its `DataStudio.Postgres.Diagnostics`, `DataStudio.Database` or `DataStudio` is not yet restorable, `DataStudio.Marten` while its
`DataStudio.Postgres` or `DataStudio.JasperFx` is not, `DataStudio.Fisher` while its `DataStudio.Sqlite` or `DataStudio.JasperFx` is not, `DataStudio.Kafka.Confluent` and
`DataStudio.Kafka` while their `DataStudio.Kafka.Core` is not. `ReleasePushOrderTests` pins the order and the stop.

The whole ladder is exercisable locally, and should be before any tag:

```powershell
dotnet fallout Pack                                # the packages the next steps would push
dotnet fallout Publish --skip                      # skips, and says why
$env:GITHUB_ACTIONS='true'; $env:NUGET_USER='lahma'; $env:GITHUB_REF_NAME='v0.1.0'
dotnet fallout Publish --skip                      # must fail with "GitHub OIDC is unavailable"
```

`Pack` comes first because it is the only step that can fail for a reason the token exchange will never
tell you about: a missing README, a static web asset that did not make it into the nupkg, a package
validation error. Getting a minted key and *then* discovering the package is wrong wastes the one thing
in this path that expires.

That last failure is the success signal: it proves the tagged path routed all the way to the token
exchange. Clear the three variables afterwards.

Three things about the exchange are worth not rediscovering:

- **The POST to `https://www.nuget.org/api/v2/token` must carry a `User-Agent`.** The endpoint sits behind
  Azure Front Door, which answers `400 {"error":"A User-Agent header is required."}` to a request without
  one, *before* looking at the token or the policy — and a bare `HttpClient` sends none. So **a 400 means
  the request never reached the policy**; stop looking at nuget.org settings.
- The OIDC audience is `https://www.nuget.org` (not `nuget`) and the response field is `apiKey` (not
  `api_key`; the build accepts either). The minted key is `add-mask`ed.
- `NUGET_USER` is the nuget.org **profile name of whoever created the trusted publishing policy**
  (`lahma`) — not an email, not an organisation. It is public information and is deliberately a plain
  workflow-level `env:` value, not a secret: a secret would be masked out of exactly the error message that
  names it. Getting it wrong is the most common 401.

### Manual setup, done once, before the first tag

None of these can be done from this repository, and the first tag will fail without the first two:

1. **nuget.org → Trusted Publishing → one policy, which exists already.** Policy owner `lahma`; Repository Owner `lahma`;
   Repository `marten-studio`; Workflow File `publish.yml` (**filename only** — not `release.yml`, and not the
   `.github/workflows/` path); Environment `nuget`. The policy is not limited to one package id: the key it mints pushes
   every id of the repository, including one that does not exist yet (confirmed by the policy owner, 2026-10-26), so the
   seven 2.0 ids (`DataStudio`, `DataStudio.Postgres`, `DataStudio.Postgres.Diagnostics`, `DataStudio.Marten`,
   `DataStudio.Kafka`, `DataStudio.Kafka.Core`, `DataStudio.Kafka.Wolverine`), 3.0's eighth, `DataStudio.Kafka.Confluent`, its ninth, `DataStudio.Kafka.Dekaf`, and the store kit, `DataStudio.JasperFx`, need no policy of their own; `DataStudio.Fisher` needs none when it is packed, and neither does 3.1.0's `DataStudio.Wolverine`. Before
   the tag that first pushes an id, confirm that the id is unowned on nuget.org (search with `semVerLevel=2.0.0`, or a prerelease is not found): the 2.0 ids before 2.0.0's
   first tag, `DataStudio.Kafka.Confluent` before 3.0.0-preview.1 (whose push it then made under the policy) and `DataStudio.Kafka.Dekaf` before 3.0.0-preview.2 (unowned on 2026-11-30), and `DataStudio.Database.Core`, `DataStudio.Database`, `DataStudio.Sqlite` and `DataStudio.JasperFx` before 3.0.0-preview.6, whose
   push is their first: nuget.org's flat container answered 404 for each of the first three on 2026-12-05 (and 200 for `DataStudio.Postgres`), so they were unowned then; `DataStudio.JasperFx` was not looked up when this was written, and `DataStudio.Fisher` is checked before the release that first packs it; `DataStudio.Wolverine` was unowned on 2026-12-19 (its flat container answered 404, and 200 for `DataStudio`), before 3.1.0, whose push is its first. **Check that each new id is free
   (and that the trusted publishing policy covers it) before the tag that first publishes it**: `Publish` pushes in dependency order and stops at the first failure, so an id someone else owns
   leaves a partial release on nuget.org that no re-run can complete.
2. **GitHub → Settings → Environments → `nuget`**, with a deployment branch/tag policy of `v*`. This is the
   second claim the nuget.org policy matches on, and it is what keeps a workflow run from a branch out of
   the publishing path.
3. **After 2.0.0 is published (not a beta or another prerelease of it)**, deprecate the six 1.x ids (`MartenStudio`, `PostgresStudio`, `PostgresStudio.Diagnostics`, `KStudio`,
   `KStudio.Core`, `KStudio.Wolverine`) on nuget.org, each with its successor. Never push a release version by hand -
   `--skip-duplicate` would then pair packages built from different commits; if an id ever had to be claimed by hand, push a
   `0.0.1-reserve` and unlist it.

The package ids are names the code carries: a rename would touch the assembly names, the root namespaces,
`_content/DataStudio`, the `InternalsVisibleTo` entries and every README.
